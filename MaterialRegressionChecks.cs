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
        static void CheckMaterialRegressions(List<string> lines)
        {
            string root = Environment.GetEnvironmentVariable("SENTINEL_CHECK_MATERIAL_PACK");
            if (!Directory.Exists(root)) return;
            var view = new Viewer { packageFolder = root };
            try
            {
                string stream = Path.Combine(root, "stream"), meta = Path.Combine(root, "data", "carcols.meta");
                view.Load(Path.Combine(stream, "astron.yft"), Path.Combine(stream, "astron_hi.yft"), Directory.GetFiles(stream, "*.ytd"), null, meta, Path.Combine(root, "data", "carvariations.meta"));
                if (view.vehicle == null) throw new InvalidDataException("FiveM Astron fixture failed to load.");
                view.renderMode.SelectedIndex = 3;
                var pieces = view.vehicle.Levels["_hi.yft"];
                var panel = pieces.First(piece => piece.LiveryMesh != null && piece.LiveryMultiplier.W == 0);
                var parts = view.tuningEditor.PreviewParts.Where(part => part.Type == "VMT_LIVERY_MOD").ToArray();
                int tested = 0;
                foreach (var part in parts)
                {
                    view.PreviewTuning(part, view.tuningEditor.PreviewParts, meta);
                    var choice = view.tuningChoices[Category(part)];
                    if (choice.Livery == null || !choice.LiveryColor.HasValue || choice.LiveryColor.Value.W <= 0 || view.vehicle.PreviewLivery(panel) == null || view.visibleDecals.Count == 0) throw new InvalidOperationException("FiveM livery inherited base alpha=0: " + part.Model);
                    tested++;
                }
                if (tested < 8) throw new InvalidOperationException("FiveM Astron fixture lost its livery choices.");
                var saved = new System.Xml.Linq.XElement(view.EnsureVehicleMetadata().Variation);
                foreach (var pair in new[] { Tuple.Create("47", PaintFinish.Worn), Tuple.Create("119", PaintFinish.Metal), Tuple.Create("120", PaintFinish.Chrome) })
                {
                    var row = view.palette.First(color => color[0] == pair.Item1);
                    view.ApplyRgbSample(1, row); view.ApplyPaint();
                    if (view.ChannelFinish(1) != pair.Item2 || view.paintFields[1].Text != row[2]) throw new InvalidOperationException("ID sample did not keep RGB and apply finish: " + pair.Item1);
                }
                if (!System.Xml.Linq.XNode.DeepEquals(saved, view.EnsureVehicleMetadata().Variation)) throw new InvalidOperationException("Upper palette sampling changed exported color IDs.");
                foreach (var row in view.palette)
                {
                    view.SetPaletteChannel(1, row); var expected = view.ChannelFinish(1);
                    view.SetPreviewFinish(1, PaintFinish.Classic); view.ApplyRgbSample(1, row);
                    if (view.ChannelFinish(1) != expected || view.paintFields[1].Text != row[2]) throw new InvalidOperationException("Upper/lower palette material disagreement for ID " + row[0]);
                }
                var atlas = pieces.Where(piece => piece.PaintLayer == 0 && !piece.Glass && piece.Plate == null && piece.Model.Material is DiffuseMaterial && ((DiffuseMaterial)piece.Model.Material).Brush is ImageBrush).ToArray();
                if (atlas.Length == 0) throw new InvalidOperationException("Atlas fixture surfaces were not found.");
                foreach (var finish in new[] { PaintFinish.Classic, PaintFinish.Matte, PaintFinish.Chrome, PaintFinish.Metal, PaintFinish.Worn })
                {
                    view.paintFields[1].Text = "#050505"; view.paintFields[2].Text = "#050505";
                    view.paintFinishes[1] = view.paintFinishes[2] = finish; view.ApplyPaint();
                    foreach (var piece in atlas)
                        if (!Object.ReferenceEquals(view.vehicle.Preview(piece), piece.Model)) throw new InvalidOperationException("Body finish replaced a shared atlas surface/UV: " + piece.MaterialName);
                }
                view.ApplyRgbSample(1, view.palette.First(color => color[0] == "0")); view.ApplyRgbSample(2, view.palette.First(color => color[0] == "0")); view.ApplyPaint();
                view.PreviewTuning(parts.First(part => part.Model == "astrone_liv4"), view.tuningEditor.PreviewParts, meta);
                var content = (FrameworkElement)view.Content; content.Measure(new Size(1100, 720)); content.Arrange(new Rect(0, 0, 1100, 720)); content.UpdateLayout(); view.MoveCamera(); view.RefreshScene();
                var bitmap = new RenderTargetBitmap(1100, 720, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var output = File.Create(Path.Combine(StudioPaths.Root, "astron-materials.png"))) encoder.Save(output);
                lines.Add("FiveM Astron: " + tested + " real tuning liveries transfer material alpha/color from their YFT over base alpha=0; non-body atlas textures/UVs preserved across all five body finishes; IDs 47/119/120 apply Worn/Metal/Chrome, RGB preserved and lower meta unchanged. Missing textures: " + String.Join(", ", view.vehicle.MissingTextures));
                string infernus = Environment.GetEnvironmentVariable("SENTINEL_CHECK_WHEEL_PLACEMENT");
                if (File.Exists(infernus))
                {
                    var car = new Vehicle(infernus, null, new string[0]);
                    foreach (var level in car.Levels)
                        foreach (var group in level.Value.Where(p => car.Bones.ContainsKey(p.Bone) && car.Bones[p.Bone].Name.StartsWith("wheel_", StringComparison.Ordinal)).GroupBy(p => p.Bone))
                        {
                            var bounds = Rect3D.Empty; foreach (var piece in group) bounds.Union(piece.Model.Bounds);
                            var mount = car.BonePosition(group.Key, level.Key);
                            if (Math.Abs(bounds.Y + bounds.SizeY / 2 - mount.Y) > 0.015 || Math.Abs(bounds.Z + bounds.SizeZ / 2 - mount.Z) > 0.015) throw new InvalidOperationException("Wheel inherited fragment COM displacement: " + car.Bones[group.Key].Name + " / " + level.Key);
                        }
                    lines.Add("Infernus wheel placement: all available LODs use suspension bone positions; fragment COM offsets do not move the axles; axle-specific source wheels retained.");
                }
            }
            finally { view.Close(); }
        }
    }
}
