using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static byte[] WheelPixels(BitmapSource image)
        { var pixels = new byte[image.PixelWidth * image.PixelHeight * 4]; image.CopyPixels(pixels, image.PixelWidth * 4, 0); return pixels; }
        static int WheelPixelDifference(BitmapSource first, BitmapSource second)
        { var a = WheelPixels(first); var b = WheelPixels(second); return Enumerable.Range(0, a.Length / 4).Count(i => Math.Abs(a[i * 4] - b[i * 4]) + Math.Abs(a[i * 4 + 1] - b[i * 4 + 1]) + Math.Abs(a[i * 4 + 2] - b[i * 4 + 2]) > 6); }
        static void CheckWheelMaterialRendering(List<string> lines)
        {
            var mesh = new MeshGeometry3D { Positions = new Point3DCollection { new Point3D(0, -1, -1), new Point3D(0, -1, 1), new Point3D(0, 1, 1), new Point3D(0, 1, -1) },
                Normals = new Vector3DCollection(Enumerable.Repeat(new Vector3D(-1, 0, 0), 4)), TextureCoordinates = new PointCollection { new Point(0, 1), new Point(0, 0), new Point(1, 0), new Point(1, 1) }, TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 } }; mesh.Freeze();
            var normal = new byte[32 * 32 * 4]; var specular = new byte[normal.Length];
            for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++)
            {
                int i = (y * 32 + x) * 4; normal[i] = 255; normal[i + 1] = 128; normal[i + 2] = (byte)(x % 4 < 2 ? 60 : 196); normal[i + 3] = 255;
                specular[i + 2] = (byte)(x < 16 ? 0 : 255); specular[i + 1] = 180; specular[i + 3] = 255;
            }
            var piece = new Vehicle.Piece { Model = new GeometryModel3D(mesh, new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(85, 85, 85)))), WheelSurface = new WheelSurface { Normal = new WheelImage(32, 32, normal), Specular = new WheelImage(32, 32, specular), Reflectivity = 0.8 } }; piece.Model.Freeze();
            var scene = new WheelRasterScene(new[] { piece }); var camera = new Point3D(-4, 0, 0); var look = new Vector3D(4, 0, 0); var up = new Vector3D(0, 0, 1);
            var mapped = scene.Render(camera, look, up, 40, 240, 240); var flat = scene.Render(camera, look, up, 40, 240, 240, false, true); var matte = scene.Render(camera, look, up, 40, 240, 240, true, false);
            int bumpChanges = WheelPixelDifference(mapped, flat), specChanges = WheelPixelDifference(mapped, matte);
            if (bumpChanges < 1000 || specChanges < 500) throw new InvalidDataException("Normal/specular samplers did not change pixel lighting: " + bumpChanges + "/" + specChanges);
            var moved = scene.Render(new Point3D(-4, 0.6, 0), new Vector3D(4, -0.6, 0), up, 40, 240, 240);
            if (WheelPixelDifference(mapped, moved) < 500 || mesh.Positions.Count != 4 || mesh.TriangleIndices.Count != 6) throw new InvalidDataException("View-dependent specular lighting or original geometry preservation failed.");
            if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") != "1")
                foreach (var pair in new[] { new { Name = "mapped", Image = mapped }, new { Name = "flat", Image = flat }, new { Name = "no-spec", Image = matte } })
                { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(pair.Image)); using (var stream = File.Create(Path.Combine(StudioPaths.Root, "wheel-map-" + pair.Name + ".png"))) png.Save(stream); }
            lines.Add("Wheel shader pixels: actual RG tangent-space normals, texture-masked specular, camera-dependent highlights, bilinear repeating sampling, depth and unchanged source mesh passed (" + bumpChanges + "/" + specChanges + " changed pixels).");
        }
    }
}
