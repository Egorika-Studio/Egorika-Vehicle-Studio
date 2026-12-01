using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckWheelPackFeatures(Viewer view, List<string> lines)
        {
            var library = view.wheelLibrary; var selection = view.wheelEditorSelection;
            string folder = Path.Combine(StudioPaths.Root, "wheel-pack-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            string meta = Path.Combine(folder, "carcols.meta");
            try
            {
                var doc = XDocument.Parse("<CVehicleModelInfoVarGlobal><Kits><Item>keep</Item></Kits><Wheels><Item><Item><wheelName>check_rim</wheelName><wheelVariation/><modShopLabel>RIM</modShopLabel><rimRadius value='0.398'/><rear value='false'/><future value='42'/></Item></Item></Wheels></CVehicleModelInfoVarGlobal>"); doc.Save(meta);
                view.wheelLibrary = WheelCatalog.Read(doc, meta).ToList(); var row = view.wheelLibrary[0]; row.Folder = folder; row.OriginKey = "archive|" + row.OriginKey; row.RimRadius = "0.41"; view.wheelEditorSelection = row;
                var edited = view.WheelPackDocument(row, false);
                if (edited.Descendants("wheelName").Count() != 1 || (string)edited.Descendants("rimRadius").Single().Attribute("value") != "0.41" || edited.Root.Element("Kits").Value.Trim() != "keep" || edited.Descendants("future").Count() != 1) throw new InvalidDataException("Wheel source meta preview duplicated archive-prefixed rows or lost unrelated fields: " + edited);
                var panel = view.CreateWheelMetaPreview(); var host = new Window { Content = panel, Width = 440, Height = 450, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
                try
                {
                    host.Show(); panel.UpdateLayout(); var xml = VisualDescendants(panel).OfType<TextBox>().Single(box => box.IsReadOnly);
                    if (!xml.Text.Contains("0.41") || !xml.SelectedText.Contains("check_rim")) throw new InvalidDataException("Wheel meta preview did not select its edited record.");
                    row.RimRadius = "0.43"; view.wheelMetaRevision++; view.UpdateAreaCopies();
                    if (!xml.Text.Contains("0.43")) throw new InvalidDataException("Wheel meta preview does not update after an edit.");
                }
                finally { host.Close(); }
                string models = Path.Combine(folder, "stream", "models"), textures = Path.Combine(folder, "stream", "textures"); Directory.CreateDirectory(models); Directory.CreateDirectory(textures);
                string shared = Path.Combine(textures, "shared.ytd"), specific = Path.Combine(models, "check_rim.ytd"); File.WriteAllBytes(shared, new byte[0]); File.WriteAllBytes(specific, new byte[0]);
                var paths = view.WheelTexturePaths(row, Path.Combine(models, "check_rim.ydr"), "check_rim");
                if (!paths.Contains(shared) || paths.Last() != specific) throw new InvalidDataException("Separate stream texture folders or model-specific texture priority were ignored.");
                lines.Add("Wheel packs: source meta/live edits/selected XML block, archive-prefix identity, unknown fields and other sections, separate model/texture folders and specific dictionary priority passed.");
            }
            finally { view.wheelLibrary = library; view.wheelEditorSelection = selection; view.wheelDocuments.Remove(meta); view.wheelTextureFolders.Clear(); Directory.Delete(folder, true); }
            string pack = Environment.GetEnvironmentVariable("SENTINEL_CHECK_WHEEL_PACK");
            if (!File.Exists(pack)) return;
            var archive = GameTextures.OpenRpf(pack); var rows = archive.ReadWheels(true); var assigned = rows.Where(row => row.CategoryIndex >= 0).ToArray();
            lines.Add("Imported pack " + pack + ": " + assigned.Length + " assigned, " + rows.Count(row => row.CategoryIndex < 0) + " unassigned.");
            string assets = Path.Combine(StudioPaths.Root, "pack-research"); Directory.CreateDirectory(assets);
            var game = view.gameTextures;
            string gameFolder = Environment.GetEnvironmentVariable("SENTINEL_CHECK_PACK_GAME");
            if (game == null && Directory.Exists(gameFolder)) game = GameTextures.OpenWheelShared(gameFolder);
            foreach (var row in rows.Where(row => row.CategoryIndex < 0).Concat(assigned.Take(3)))
            {
                string target = Path.Combine(assets, row.WheelName); Directory.CreateDirectory(target);
                string path = archive.ExportWheel(row.WheelName, target); var builder = new Vehicle(game);
                var pieces = builder.WheelThumbnailPieces(path, Directory.GetFiles(target, "*.ytd"));
                if (pieces.Count == 0) throw new InvalidDataException("Imported wheel has no preview geometry: " + row.WheelName);
                if (!pieces.Any(piece => piece.WheelSurface != null && piece.WheelSurface.Normal != null && piece.WheelSurface.Specular != null)) throw new InvalidDataException("Normal/specular maps were not loaded from the wheel's material: " + row.WheelName);
                lines.Add(row.WheelName + " · " + row.CategoryIndex + " · " + pieces.Count + " meshes · missing=" + String.Join(",", builder.WheelMissingTextures) + " · materials=" + String.Join(";", pieces.Select(piece => piece.MaterialName)) + " · AO=" + String.Join(";", pieces.Select(piece => piece.Ao == null ? "none" : piece.Ao.Min() + ".." + piece.Ao.Max())));
                var image = DrawWheelThumbnail(pieces); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image)); using (var output = File.Create(Path.Combine(target, "preview.png"))) png.Save(output);
                var scene = new System.Windows.Media.Media3D.Model3DGroup(); WheelPresentation.Add(scene, pieces);
                if (!scene.Children.OfType<System.Windows.Media.Media3D.GeometryModel3D>().Any(model => model.Material is System.Windows.Media.Media3D.MaterialGroup)) throw new InvalidDataException("Wheel presentation lost specular highlights.");
                if (row == assigned.FirstOrDefault())
                {
                    var bounds = pieces.Select(piece => piece.Model.Bounds).Aggregate(System.Windows.Media.Media3D.Rect3D.Empty, (box, next) => { box.Union(next); return box; });
                    var center = new System.Windows.Media.Media3D.Point3D(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ / 2);
                    var direction = new System.Windows.Media.Media3D.Vector3D(-1, 0.12, 0.08); direction.Normalize();
                    var raster = new WheelRasterScene(pieces); var camera = center + direction * Math.Max(bounds.SizeY, bounds.SizeZ) * 2.3;
                    var watch = System.Diagnostics.Stopwatch.StartNew(); var detailed = raster.Render(camera, -direction, new System.Windows.Media.Media3D.Vector3D(0, 0, 1), 28, 640, 640); watch.Stop();
                    var flat = raster.Render(camera, -direction, new System.Windows.Media.Media3D.Vector3D(0, 0, 1), 28, 640, 640, false, true);
                    if (WheelPixelDifference(detailed, flat) < 100) throw new InvalidDataException("The imported wheel's real normal map did not affect the image.");
                    lines.Add("Real LFMWP normal/spec rendering: 640px frame in " + watch.ElapsedMilliseconds + " ms; normal-map toggling changes " + WheelPixelDifference(detailed, flat) + " pixels.");
                    view.wheelLibrary = rows.ToList();
                    try { var source = view.WheelPackDocument(row, false); if (source.Descendants("wheelName").Count() != assigned.Count(item => item.SourceName == row.SourceName)) throw new InvalidDataException("Archive source meta preview duplicated or lost wheel records."); }
                    finally { view.wheelLibrary = library; }
                }
            }
            if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") == "1") return;
            var previousVehicle = view.vehicle; var previousGame = view.gameTextures;
            view.wheelLibrary = rows.ToList(); view.vehicle = null; view.gameTextures = game;
            var root = new Grid(); root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.77, GridUnitType.Star) }); root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.23, GridUnitType.Star) });
            var editor = new WheelPackPanel(view); root.Children.Add(editor.Root); var preview = view.CreateWheelMetaPreview(); Grid.SetColumn(preview, 1); root.Children.Add(preview);
            var window = new Window { Content = root, Width = 1500, Height = 850, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false }; StudioTheme.Apply(window);
            try
            {
                CompleteProjectCheck(async () =>
                {
                    window.Show(); Button button = null;
                    for (int wait = 0; wait < 240 && button == null; wait++) { await Task.Delay(50); button = VisualDescendants(editor.Root).OfType<Button>().FirstOrDefault(item => Object.Equals(item.ToolTip, assigned[0].WheelName)); }
                    if (button == null) throw new InvalidDataException("The imported wheel card is absent.");
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    var viewport = VisualDescendants(editor.Root).OfType<WheelPreviewViewport>().Single();
                    for (int wait = 0; wait < 200 && viewport.Pieces == null; wait++) await Task.Delay(40);
                    if (viewport.Pieces == null) throw new InvalidDataException("The imported pack's interactive 3D preview did not load.");
                    for (int wait = 0; wait < 200 && viewport.RenderedFrame == null; wait++) await Task.Delay(40);
                    if (viewport.RenderedFrame == null) throw new InvalidDataException("The per-pixel wheel normal/specular frame did not render.");
                    await Task.Delay(250); root.UpdateLayout();
                    var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(root);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(Path.Combine(StudioPaths.Root, "wheel-pack-workspace.png"))) png.Save(output);
                });
            }
            finally { window.Close(); view.wheelLibrary = library; view.wheelEditorSelection = selection; view.vehicle = previousVehicle; view.gameTextures = previousGame; }
        }
    }
}
