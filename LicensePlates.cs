using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using DX = SharpDX;

namespace SentinelViewer
{
    sealed class PlateStyle
    {
        public string Name, NormalName;
        public Color FontColor;
        public Rect FontExtents;
        public override string ToString() { return Name; }

        internal static uint Hash(string name)
        {
            uint hash;
            return name != null && name.StartsWith("hash_", StringComparison.OrdinalIgnoreCase) &&
                UInt32.TryParse(name.Substring(5), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hash)
                ? hash : JenkHash.GenHash((name ?? "").ToLowerInvariant());
        }

        internal static PlateStyle FromXml(XElement item)
        {
            if (item == null) return null;
            var name = (string)item.Element("DiffuseMapName");
            if (String.IsNullOrWhiteSpace(name)) return null;
            var extents = item.Element("FontExtents");
            double x = Number(extents, "x", 0.08), y = Number(extents, "y", 0.355);
            double z = Number(extents, "z", 0.92), w = Number(extents, "w", 0.816);
            uint color;
            var text = (string)(item.Element("FontColor") ?? new XElement("FontColor")).Attribute("value") ?? "FF000000";
            if (!UInt32.TryParse(text.Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out color)) color = 0xFF000000;
            return new PlateStyle { Name = name, NormalName = (string)item.Element("NormalMapName"),
                FontColor = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color),
                FontExtents = x >= 0 && y >= 0 && z <= 1 && w <= 1 && z > x && w > y
                    ? new Rect(x, y, z - x, w - y) : DefaultExtents };
        }

        static double Number(XElement node, string name, double fallback)
        {
            double value;
            return node != null && Double.TryParse((string)node.Attribute(name), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value) && !Double.IsNaN(value) && !Double.IsInfinity(value) ? value : fallback;
        }

        internal static readonly Rect DefaultExtents = new Rect(0.08, 0.355, 0.84, 0.461);
    }

    sealed partial class GameTextures
    {
        PlateStyle[] plateStyles;
        internal PlateStyle[] ReadPlateStyles()
        {
            if (plateStyles != null) return plateStyles;
            foreach (var entry in metadata.Where(item => item.Name.Equals("carcols.ymt", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(Priority))
            {
                var xml = DecodeMetadata(entry, "carcols");
                if (String.IsNullOrWhiteSpace(xml)) continue;
                var plates = XElement.Parse(xml).Descendants("VehiclePlates").FirstOrDefault();
                if (plates == null || plates.Element("Textures") == null) continue;
                return plateStyles = plates.Element("Textures").Elements("Item").Select(PlateStyle.FromXml).Where(style => style != null).ToArray();
            }
            return plateStyles = new PlateStyle[0];
        }
    }

    // GTA's FontSampler is a distance-field atlas, not an ordinary alpha bitmap.
    // Compose it once when the settings change, leaving camera motion allocation-free.
    sealed class PlatePixels
    {
        public readonly int Width, Height;
        public readonly byte[] Pixels;
        public PlatePixels(BitmapSource bitmap)
        {
            if (bitmap.Format != PixelFormats.Bgra32) bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            Width = bitmap.PixelWidth; Height = bitmap.PixelHeight;
            Pixels = new byte[checked(Width * Height * 4)];
            bitmap.CopyPixels(Pixels, Width * 4, 0);
        }

        public double Sample(double u, double v, int channel)
        {
            double x = Math.Max(0, Math.Min(Width - 1, u * Width - 0.5));
            double y = Math.Max(0, Math.Min(Height - 1, v * Height - 0.5));
            int x0 = (int)x, y0 = (int)y, x1 = Math.Min(Width - 1, x0 + 1), y1 = Math.Min(Height - 1, y0 + 1);
            double tx = x - x0, ty = y - y0;
            double top = Pixels[(y0 * Width + x0) * 4 + channel] * (1 - tx) + Pixels[(y0 * Width + x1) * 4 + channel] * tx;
            double bottom = Pixels[(y1 * Width + x0) * 4 + channel] * (1 - tx) + Pixels[(y1 * Width + x1) * 4 + channel] * tx;
            return (top * (1 - ty) + bottom * ty) / 255.0;
        }
    }

    sealed partial class Vehicle
    {
        public sealed class PlateSurface
        {
            internal PlateStyle OriginalStyle;
            internal PlatePixels Background, Font;
            internal int[] Letters;
            internal int Columns, Rows;
            internal double DistanceCenter, EdgeScale;
            public Material Material { get; private set; }
            public BitmapSource Image { get; private set; }
            internal void Update(PlateStyle style, PlatePixels background, PlatePixels custom, string text)
            {
                style = style ?? OriginalStyle;
                Image = ComposePlate(background ?? Background, custom, Font, style, text == null ? Letters : PlateIndices(text),
                    Columns, Rows, DistanceCenter, EdgeScale);
                var brush = new ImageBrush(Image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, 1, 1) };
                Material = new DiffuseMaterial(brush);
                Material.Freeze();
            }
        }

        readonly Dictionary<ShaderFX, PlateSurface> plateSurfaces = new Dictionary<ShaderFX, PlateSurface>();
        readonly Dictionary<Texture, PlatePixels> platePixels = new Dictionary<Texture, PlatePixels>();
        PlateStyle[] knownPlateStyles;
        PlateStyle activePlateStyle;
        PlatePixels customPlatePixels;
        string activePlateText;
        internal bool HasPlates { get { return plateSurfaces.Values.Any(surface => surface != null); } }
        internal BitmapSource PlateImage { get { var plate = plateSurfaces.Values.FirstOrDefault(surface => surface != null); return plate == null ? null : plate.Image; } }
        internal string OriginalPlateText
        {
            get
            {
                var plate = plateSurfaces.Values.FirstOrDefault(surface => surface != null);
                return plate == null ? "" : new string(plate.Letters.Select(index => index < 10 ? (char)('0' + index) :
                    index < 36 ? (char)('A' + index - 10) : ' ').ToArray());
            }
        }

        internal static string NormalizePlateText(string text)
        {
            var result = new StringBuilder(8);
            foreach (char ch in (text ?? "").ToUpperInvariant())
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == ' ')
                {
                    result.Append(ch);
                    if (result.Length == 8) break;
                }
            return result.ToString();
        }

        internal static int[] PlateIndices(string text)
        {
            return NormalizePlateText(text).PadRight(8).Select(ch => ch == ' ' ? 63 : ch <= '9' ? ch - '0' : ch - 'A' + 10).ToArray();
        }

        Texture PlateTexture(string name)
        {
            if (String.IsNullOrEmpty(name)) return null;
            return ResolvePlateTexture(new TextureBase { Name = name, NameHash = PlateStyle.Hash(name) });
        }

        Texture ResolvePlateTexture(TextureBase reference)
        {
            if (reference == null) return null;
            var texture = reference as Texture;
            if (texture == null) textures.TryGetValue(reference.NameHash, out texture);
            return texture ?? (sourceTextures == null ? null : sourceTextures.Find(reference.Name, reference.NameHash)) ??
                (gameTextures == null ? null : gameTextures.Find(reference.Name, reference.NameHash)) ?? SharedVehicleTextures.Find(reference.Name, reference.NameHash);
        }

        PlatePixels PixelsForPlate(Texture texture)
        {
            if (texture == null) return null;
            PlatePixels pixels;
            if (!platePixels.TryGetValue(texture, out pixels))
                platePixels[texture] = pixels = new PlatePixels(TextureBitmap(texture, DDSIO.GetPixels(texture, 0)));
            return pixels;
        }

        PlateStyle[] KnownPlateStyles()
        {
            if (knownPlateStyles == null)
            {
                try { knownPlateStyles = (sourceTextures ?? gameTextures) == null ? new PlateStyle[0] : (sourceTextures ?? gameTextures).ReadPlateStyles(); }
                catch (Exception ex) { TextureErrors.Add("VehiclePlates: " + ex.Message); knownPlateStyles = new PlateStyle[0]; }
                if (knownPlateStyles.Length == 0 && gameTextures != null && sourceTextures != null)
                    knownPlateStyles = gameTextures.ReadPlateStyles();
            }
            return knownPlateStyles;
        }

        internal PlateStyle[] PlateStyles()
        {
            var result = new Dictionary<uint, PlateStyle>();
            foreach (var style in KnownPlateStyles())
            {
                var texture = PlateTexture(style.Name);
                if (texture == null) continue;
                result[texture.NameHash] = new PlateStyle { Name = texture.Name, NormalName = style.NormalName,
                    FontColor = style.FontColor, FontExtents = style.FontExtents };
            }
            foreach (var texture in textures.Values.Where(texture => Regex.IsMatch(texture.Name ?? "",
                @"^(?:plate\d+|plate_mod_\d+|yankton_plate)$", RegexOptions.IgnoreCase)))
                if (!result.ContainsKey(texture.NameHash))
                    result[texture.NameHash] = FallbackPlateStyle(texture.Name);
            return result.Values.OrderBy(style => style.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal BitmapSource PlateBackgroundPreview(PlateStyle style)
        {
            var surface = plateSurfaces.Values.FirstOrDefault(item => item != null);
            var pixels = style == null ? (surface == null ? null : surface.Background) : PixelsForPlate(PlateTexture(style.Name));
            if (pixels == null) return null;
            var image = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null, pixels.Pixels, pixels.Width * 4);
            image.Freeze();
            return image;
        }

        static PlateStyle FallbackPlateStyle(string name)
        {
            // Fallback for standalone YFT/YTD bundles without the game's global carcols.ymt.
            Color tint = name.Equals("plate02", StringComparison.OrdinalIgnoreCase) ? Color.FromRgb(207, 158, 0) :
                name.Equals("plate03", StringComparison.OrdinalIgnoreCase) ? Color.FromRgb(189, 113, 33) :
                Regex.IsMatch(name, @"^plate0[145]$", RegexOptions.IgnoreCase) ? Color.FromRgb(15, 35, 82) : Colors.Black;
            return new PlateStyle { Name = name, NormalName = name + "_n", FontColor = tint, FontExtents = PlateStyle.DefaultExtents };
        }

        PlateSurface PlateFor(ShaderFX shader)
        {
            if (shader == null || (shader.Name.Hash != JenkHash.GenHash("vehicle_licenseplate") &&
                shader.FileName.Hash != JenkHash.GenHash("vehicle_licenseplate.sps"))) return null;
            PlateSurface surface;
            if (plateSurfaces.TryGetValue(shader, out surface)) return surface;
            try
            {
                var background = ResolvePlateTexture(ShaderParameter(shader, "platebgsampler") as TextureBase);
                var font = ResolvePlateTexture(ShaderParameter(shader, "fontsampler") as TextureBase);
                if (background == null || font == null)
                {
                    foreach (string slot in new[] { "platebgsampler", "fontsampler" })
                    {
                        var missing = ShaderParameter(shader, slot) as TextureBase;
                        if (missing != null && ResolvePlateTexture(missing) == null) MissingTextures.Add(missing.Name);
                    }
                    plateSurfaces[shader] = null;
                    return null;
                }
                var preset = KnownPlateStyles().FirstOrDefault(item => PlateStyle.Hash(item.Name) == background.NameHash) ?? FallbackPlateStyle(background.Name);
                var style = new PlateStyle { Name = preset.Name, NormalName = preset.NormalName,
                    FontColor = preset.FontColor, FontExtents = preset.FontExtents };
                if (!Regex.IsMatch(background.Name ?? "", @"^(?:plate\d+|plate_mod_\d+|yankton_plate)$", RegexOptions.IgnoreCase))
                {
                    var bounds = ShaderParameter(shader, "licenseplatefontextents") as DX.Vector4?;
                    if (bounds.HasValue && bounds.Value.X >= 0 && bounds.Value.Y >= 0 && bounds.Value.Z <= 1 && bounds.Value.W <= 1 &&
                        bounds.Value.Z > bounds.Value.X && bounds.Value.W > bounds.Value.Y)
                        style.FontExtents = new Rect(bounds.Value.X, bounds.Value.Y, bounds.Value.Z - bounds.Value.X, bounds.Value.W - bounds.Value.Y);
                    var tint = ShaderParameter(shader, "licenseplatefonttint") as DX.Vector4?;
                    if (tint.HasValue)
                    {
                        var color = tint.Value * tint.Value.W;
                        if (!Single.IsNaN(color.X) && !Single.IsNaN(color.Y) && !Single.IsNaN(color.Z))
                            style.FontColor = Color.FromRgb((byte)(255 * Math.Max(0, Math.Min(1, color.X))),
                                (byte)(255 * Math.Max(0, Math.Min(1, color.Y))), (byte)(255 * Math.Max(0, Math.Min(1, color.Z))));
                    }
                }
                var grid = ShaderParameter(shader, "numletters") as DX.Vector4? ?? new DX.Vector4(16, 4, 0, 0);
                var first = ShaderParameter(shader, "letterindex1") as DX.Vector4? ?? new DX.Vector4(63);
                var last = ShaderParameter(shader, "letterindex2") as DX.Vector4? ?? new DX.Vector4(63);
                int columns = grid.X >= 1 && grid.X <= 64 ? (int)grid.X : 16;
                int rows = grid.Y >= 1 && grid.Y <= 64 ? (int)grid.Y : 4;
                var letters = new[] { first.X, first.Y, first.Z, first.W, last.X, last.Y, last.Z, last.W }
                    .Select(value => !Single.IsNaN(value) && value >= 0 && value < columns * rows ? (int)value : 63).ToArray();
                var center = ShaderParameter(shader, "distmapcenterval") as DX.Vector4? ?? new DX.Vector4(0.5f);
                surface = new PlateSurface { OriginalStyle = style, Background = PixelsForPlate(background), Font = PixelsForPlate(font),
                    Letters = letters, Columns = columns, Rows = rows, DistanceCenter = center.X > 0 && center.X < 1 ? center.X : 0.5, EdgeScale = 10 };
                surface.Update(activePlateStyle, activePlateStyle == null ? null : PixelsForPlate(PlateTexture(activePlateStyle.Name)), customPlatePixels, activePlateText);
                plateSurfaces[shader] = surface;
                return surface;
            }
            catch (Exception ex) { TextureErrors.Add("vehicle_licenseplate: " + ex.Message); plateSurfaces[shader] = null; return null; }
        }

        internal void SetPlatePreview(PlateStyle style, string text, BitmapSource custom)
        {
            var background = style == null ? null : PixelsForPlate(PlateTexture(style.Name));
            if (style != null && background == null) throw new InvalidDataException(Ui.Text("Текстура номера не найдена: ", "Plate texture not found: ") + style.Name);
            var pixels = custom == null ? null : new PlatePixels(custom);
            foreach (var surface in plateSurfaces.Values.Where(surface => surface != null)) surface.Update(style, background, pixels, text);
            activePlateStyle = style; activePlateText = text; customPlatePixels = pixels;
        }

        internal static BitmapSource ComposePlate(PlatePixels background, PlatePixels custom, PlatePixels font, PlateStyle style,
            int[] letters, int columns, int rows, double center, double edgeScale)
        {
            const int width = 512, height = 256;
            var output = new byte[width * height * 4];
            var tint = new[] { style.FontColor.B / 255.0, style.FontColor.G / 255.0, style.FontColor.R / 255.0 };
            Rect rect = style.FontExtents;
            double epsilon = Math.Max(1.0 / 255, edgeScale / (2 * height));
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double u = (x + 0.5) / width, v = (y + 0.5) / height, ink = 0;
                    if (u >= rect.Left && u < rect.Right && v >= rect.Top && v < rect.Bottom)
                    {
                        double cellX = (u - rect.Left) / rect.Width * 8;
                        int cell = Math.Min(7, (int)cellX), glyph = Math.Max(0, Math.Min(columns * rows - 1, letters[cell]));
                        double glyphU = (glyph % columns + cellX - cell) / columns;
                        double glyphV = (glyph / columns + (v - rect.Top) / rect.Height) / rows;
                        ink = Math.Max(0, Math.Min(1, (font.Sample(glyphU, glyphV, 2) - center + epsilon) / (2 * epsilon)));
                        ink = ink * ink * (3 - 2 * ink);
                    }
                    double alpha = custom == null ? 0 : custom.Sample(u, v, 3);
                    int offset = (y * width + x) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        double color = background.Sample(u, v, c);
                        if (custom != null) color += (custom.Sample(u, v, c) - color) * alpha;
                        output[offset + c] = (byte)Math.Round(255 * (color + (tint[c] - color) * ink));
                    }
                    // A license plate is a solid surface. Transparent PNG texels reveal its existing background.
                    output[offset + 3] = 255;
                }
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, output, width * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
