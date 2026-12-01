using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace SentinelViewer
{
    sealed class WheelImage
    {
        internal readonly int Width, Height;
        internal readonly byte[] Pixels;
        internal WheelImage(int width, int height, byte[] pixels) { Width = width; Height = height; Pixels = pixels; }
        internal WheelImage(BitmapSource bitmap)
        {
            if (bitmap.Format != PixelFormats.Bgra32) bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            Width = bitmap.PixelWidth; Height = bitmap.PixelHeight; Pixels = new byte[Width * Height * 4]; bitmap.CopyPixels(Pixels, Width * 4, 0);
        }
        internal void Sample(double u, double v, out double r, out double g, out double b, out double a)
        {
            double x = (u - Math.Floor(u)) * Width - 0.5, y = (v - Math.Floor(v)) * Height - 0.5;
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y); double fx = x - ix, fy = y - iy;
            int x0 = (ix % Width + Width) % Width, y0 = (iy % Height + Height) % Height, x1 = (x0 + 1) % Width, y1 = (y0 + 1) % Height;
            int p00 = (y0 * Width + x0) * 4, p10 = (y0 * Width + x1) * 4, p01 = (y1 * Width + x0) * 4, p11 = (y1 * Width + x1) * 4;
            double w00 = (1 - fx) * (1 - fy) / 255, w10 = fx * (1 - fy) / 255, w01 = (1 - fx) * fy / 255, w11 = fx * fy / 255;
            b = Pixels[p00] * w00 + Pixels[p10] * w10 + Pixels[p01] * w01 + Pixels[p11] * w11;
            g = Pixels[p00 + 1] * w00 + Pixels[p10 + 1] * w10 + Pixels[p01 + 1] * w01 + Pixels[p11 + 1] * w11;
            r = Pixels[p00 + 2] * w00 + Pixels[p10 + 2] * w10 + Pixels[p01 + 2] * w01 + Pixels[p11 + 2] * w11;
            a = Pixels[p00 + 3] * w00 + Pixels[p10 + 3] * w10 + Pixels[p01 + 3] * w01 + Pixels[p11 + 3] * w11;
        }
    }

    sealed class WheelSurface
    {
        internal WheelImage Normal, Specular;
        internal string NormalName, SpecularName;
        internal double Reflectivity = 0.45;
    }

    // A dedicated per-pixel wheel preview. WPF's native 3D materials cannot sample a tangent-space normal map.
    // Scene data are immutable; rendering runs off the UI thread and does not alter source model geometry.
    sealed class WheelRasterScene
    {
        internal sealed class Part
        {
            internal Point3D[] Positions;
            internal Vector3D[] Normals;
            internal Vector3D[] Tangents;
            internal double[] TangentSigns;
            internal Point[] Uv;
            internal int[] Indices;
            internal WheelImage Diffuse;
            internal Color Color;
            internal WheelSurface Surface;
            internal bool Alpha;
        }
        struct Projected { internal double X, Y, InvZ; }
        readonly Part[] parts;
        internal Part[] Parts { get { return parts; } }
        static readonly Vector3D Key = Unit(new Vector3D(-2, -3, 4)), Fill = Unit(new Vector3D(2, 3, 1));
        internal WheelRasterScene(IEnumerable<Vehicle.Piece> pieces)
        {
            var images = new Dictionary<ImageSource, WheelImage>();
            parts = pieces.OrderBy(piece => piece.Alpha ? 1 : 0).Select(piece =>
            {
                var mesh = (MeshGeometry3D)piece.Model.Geometry; var diffuse = piece.Model.Material as DiffuseMaterial;
                var image = diffuse == null ? null : diffuse.Brush as ImageBrush; WheelImage map = null;
                if (image != null && image.ImageSource is BitmapSource && !images.TryGetValue(image.ImageSource, out map)) { map = new WheelImage((BitmapSource)image.ImageSource); images[image.ImageSource] = map; }
                var solid = diffuse == null ? null : diffuse.Brush as SolidColorBrush;
                return new Part { Positions = mesh.Positions.Select(point => piece.Model.Transform.Transform(point)).ToArray(), Normals = mesh.Normals.Select(normal => Unit(piece.Model.Transform.Transform(normal))).ToArray(),
                    Uv = mesh.TextureCoordinates.ToArray(), Indices = mesh.TriangleIndices.ToArray(), Tangents = piece.WheelTangents == null ? null : piece.WheelTangents.Select(tangent => piece.Model.Transform.Transform(tangent)).ToArray(), TangentSigns = piece.WheelTangentSigns,
                    Diffuse = map, Color = solid == null ? Color.FromRgb(160, 160, 160) : solid.Color, Surface = piece.WheelSurface, Alpha = piece.Alpha };
            }).ToArray();
        }
        static Vector3D Unit(Vector3D value) { double length = value.Length; return length > 1e-12 ? value / length : new Vector3D(0, 0, 1); }
        static double Dot(Vector3D a, Vector3D b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        static double Edge(Projected a, Projected b, double x, double y) { return (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X); }
        static byte Encode(double value) { return (byte)Math.Round(255 * Math.Pow(Math.Max(0, Math.Min(1, value)), 1 / 2.2)); }

        internal BitmapSource Render(Point3D camera, Vector3D look, Vector3D up, double fieldOfView, int width, int height, bool normalMaps = true, bool specularMaps = true, bool transparent = false)
        {
            width = Math.Max(16, Math.Min(1200, width)); height = Math.Max(16, Math.Min(1200, height));
            BitmapSource accelerated;
            try { if (WheelGpuRenderer.TryRender(this, camera, look, up, fieldOfView, width, height, normalMaps, specularMaps, transparent, out accelerated)) return accelerated; }
            catch (System.IO.FileNotFoundException) { }
            var pixels = new byte[width * height * 4]; var depth = Enumerable.Repeat(Double.PositiveInfinity, width * height).ToArray();
            if (!transparent) for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = pixels[i + 1] = pixels[i + 2] = 38; pixels[i + 3] = 255; }
            var forward = Unit(look); var right = Unit(Vector3D.CrossProduct(forward, up)); up = Unit(Vector3D.CrossProduct(right, forward));
            double scale = width * 0.5 / Math.Tan(fieldOfView * Math.PI / 360);
            foreach (var part in parts)
            {
                var projected = part.Positions.Select(point => { var relative = point - camera; double z = Dot(relative, forward); return new Projected { X = width * 0.5 + Dot(relative, right) * scale / z, Y = height * 0.5 - Dot(relative, up) * scale / z, InvZ = z > 0.001 ? 1 / z : -1 }; }).ToArray();
                for (int triangle = 0; triangle + 2 < part.Indices.Length; triangle += 3)
                {
                    int ia = part.Indices[triangle], ib = part.Indices[triangle + 1], ic = part.Indices[triangle + 2];
                    var a = projected[ia]; var b = projected[ib]; var c = projected[ic]; if (a.InvZ <= 0 || b.InvZ <= 0 || c.InvZ <= 0) continue;
                    var pa = part.Positions[ia]; var pb = part.Positions[ib]; var pc = part.Positions[ic];
                    var e1 = pb - pa; var e2 = pc - pa; var face = Vector3D.CrossProduct(e1, e2);
                    if (Dot(face, camera - pa) <= 0) continue;
                    double area = Edge(a, b, c.X, c.Y); if (Math.Abs(area) < 1e-10) continue;
                    int minX = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)))), maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
                    int minY = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)))), maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
                    if (maxX < minX || maxY < minY) continue;
                    var uvA = part.Uv.Length > ia ? part.Uv[ia] : new Point(); var uvB = part.Uv.Length > ib ? part.Uv[ib] : new Point(); var uvC = part.Uv.Length > ic ? part.Uv[ic] : new Point();
                    var duv1 = uvB - uvA; var duv2 = uvC - uvA; double determinant = duv1.X * duv2.Y - duv1.Y * duv2.X;
                    var tangent = Math.Abs(determinant) > 1e-12 ? (e1 * duv2.Y - e2 * duv1.Y) / determinant : Unit(e1);
                    var bitangent = Math.Abs(determinant) > 1e-12 ? (e2 * duv1.X - e1 * duv2.X) / determinant : Vector3D.CrossProduct(Unit(face), tangent);
                    var na = part.Normals.Length > ia ? part.Normals[ia] : Unit(face); var nb = part.Normals.Length > ib ? part.Normals[ib] : na; var nc = part.Normals.Length > ic ? part.Normals[ic] : na;
                    double handedness = Dot(Vector3D.CrossProduct(Unit(face), tangent), bitangent) < 0 ? -1 : 1;
                    for (int y = minY; y <= maxY; y++) for (int x = minX; x <= maxX; x++)
                    {
                        double wa = Edge(b, c, x + 0.5, y + 0.5) / area, wb = Edge(c, a, x + 0.5, y + 0.5) / area, wc = 1 - wa - wb;
                        if (wa < -1e-8 || wb < -1e-8 || wc < -1e-8) continue;
                        double inverseZ = wa * a.InvZ + wb * b.InvZ + wc * c.InvZ, z = 1 / inverseZ; int pixel = y * width + x;
                        if (z >= depth[pixel]) continue;
                        wa *= a.InvZ * z; wb *= b.InvZ * z; wc *= c.InvZ * z;
                        double u = uvA.X * wa + uvB.X * wb + uvC.X * wc, v = uvA.Y * wa + uvB.Y * wb + uvC.Y * wc;
                        double r = part.Color.R / 255.0, g = part.Color.G / 255.0, blue = part.Color.B / 255.0, alpha = part.Color.A / 255.0;
                        if (part.Diffuse != null) part.Diffuse.Sample(u, v, out r, out g, out blue, out alpha);
                        if (!part.Alpha) alpha = 1; if (alpha < 0.01) continue;
                        var n = Unit(na * wa + nb * wb + nc * wc); var surface = part.Surface;
                        if (normalMaps && surface != null && surface.Normal != null && Math.Abs(determinant) > 1e-12)
                        {
                            double nx, ny, nz, unused; surface.Normal.Sample(u, v, out nx, out ny, out nz, out unused);
                            nx = nx * 2 - 1; ny = ny * 2 - 1; nz = Math.Sqrt(Math.Abs(1 - nx * nx - ny * ny));
                            var authored = part.Tangents != null && part.Tangents.Length > Math.Max(ia, Math.Max(ib, ic));
                            var direction = authored ? part.Tangents[ia] * wa + part.Tangents[ib] * wb + part.Tangents[ic] * wc : tangent;
                            double sign = authored && part.TangentSigns != null ? (part.TangentSigns[ia] * wa + part.TangentSigns[ib] * wb + part.TangentSigns[ic] * wc < 0 ? -1 : 1) : handedness;
                            var t = Unit(direction - n * Dot(n, direction)); var bt = Unit(Vector3D.CrossProduct(n, t)) * sign;
                            n = Unit(t * nx + bt * ny + n * nz);
                        }
                        double sr = 0.38, sg = 0.6, sb = 0, sa;
                        if (surface != null && surface.Specular != null) surface.Specular.Sample(u, v, out sr, out sg, out sb, out sa);
                        double light = 0.25 + 0.7 * Math.Max(0, Dot(n, Key)) + 0.25 * Math.Max(0, Dot(n, Fill));
                        double spec = 0;
                        if (specularMaps)
                        {
                            var world = new Point3D(pa.X * wa + pb.X * wb + pc.X * wc, pa.Y * wa + pb.Y * wb + pc.Y * wc, pa.Z * wa + pb.Z * wb + pc.Z * wc);
                            var half = Unit(Key + Unit(camera - world)); double strength = surface == null ? 0.45 : surface.Reflectivity;
                            spec = sr * sr * strength * Math.Pow(Math.Max(0, Dot(n, half)), Math.Max(1, sg * sg * 7));
                        }
                        int offset = pixel * 4; double inverseAlpha = 1 - alpha;
                        pixels[offset] = (byte)Math.Round(Encode(Math.Pow(blue, 2.2) * light + spec) * alpha + pixels[offset] * inverseAlpha);
                        pixels[offset + 1] = (byte)Math.Round(Encode(Math.Pow(g, 2.2) * light + spec) * alpha + pixels[offset + 1] * inverseAlpha);
                        pixels[offset + 2] = (byte)Math.Round(Encode(Math.Pow(r, 2.2) * light + spec) * alpha + pixels[offset + 2] * inverseAlpha);
                        pixels[offset + 3] = (byte)Math.Round(255 * alpha + pixels[offset + 3] * inverseAlpha); if (alpha > 0.98) depth[pixel] = z;
                    }
                }
            }
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4); bitmap.Freeze(); return bitmap;
        }
    }
}
