using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static int CheckWheelSession(string phase, string report)
        {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Ui.UseEnglishForCheck(); var view = new Viewer(); var lines = new List<string>();
            try
            {
                view.StartSessionTracking();
                if (phase == "write")
                {
                    string fixture = StudioPaths.Setting("wheel-session-fixture"), models = Environment.GetEnvironmentVariable("SENTINEL_CHECK_WHEEL_ASSETS");
                    string mod = Path.Combine(fixture, "mod"); Directory.CreateDirectory(mod);
                    if (!File.Exists(Path.Combine(models, "wheel2_spt_01w.ydr"))) throw new FileNotFoundException("Set SENTINEL_CHECK_WHEEL_ASSETS.");
                    File.Copy(Path.Combine(models, "wheel2_spt_01w.ydr"), Path.Combine(mod, "wheel2_spt_01.ydr"), true);
                    foreach (string texture in Directory.GetFiles(models, "*.ytd")) File.Copy(texture, Path.Combine(mod, Path.GetFileName(texture)), true);
                    var stock = new WheelRow { CategoryIndex = 0, Order = 0, WheelName = "wheel2_spt_01", WheelVariation = "", ModShopLabel = "STOCK_LABEL", RimRadius = "0.4", SourceName = "fixture-carcols", ArchivePath = "GTA", OriginKey = "GTA|fixture|0|0", Original = new XElement("Item", new XElement("future", "keep")) }.Copy();
                    view.wheelLibrary = new List<WheelRow> { stock }; view.wheelCatalogRevision++;
                    string originalIcon = view.WheelThumbnailPath(stock, stock.WheelName); Directory.CreateDirectory(Path.GetDirectoryName(originalIcon)); File.WriteAllText(originalIcon, "stock icon sentinel");
                    var imported = LooseWheel(Path.Combine(mod, "wheel2_spt_01.ydr")).Copy(); view.wheelEdits.Add(imported); view.wheelLibrary.Add(imported); view.wheelCatalogRevision++;
                    MoveWheelRecord(view.wheelLibrary, stock, 3); view.wheelEdits.Add(stock); view.wheelCatalogRevision++;
                    string localIcon = view.WheelThumbnailPath(stock, stock.WheelName);
                    if (!localIcon.StartsWith(Path.Combine(StudioPaths.Root, "settings", "wheel-thumbs"), StringComparison.OrdinalIgnoreCase) || localIcon == originalIcon) throw new InvalidDataException("A replacement thumbnail escaped project scope.");
                    CompleteProjectCheck(async () =>
                    {
                        var asset = await view.ResolveWheelAsset(stock, stock.WheelName);
                        if (!String.Equals(asset.File, imported.SourceName, StringComparison.OrdinalIgnoreCase) || view.gameTextures != null) throw new InvalidDataException("The stock wheel used GTA instead of the mod replacement.");
                        var pieces = await Task.Run(() => new Vehicle(null).WheelThumbnailPieces(asset.File, asset.Textures));
                        var bitmap = await Task.Run(() => DrawWheelThumbnail(pieces)); SaveWheelThumbnail(localIcon, bitmap);
                        if (!File.Exists(localIcon) || ReadWheelThumbnail(localIcon) == null) throw new IOException("The project thumbnail was not cached.");
                        view.QueueWheelAutosave();
                        for (int i = 0; i < 120 && view.wheelAutosaveSaved != view.wheelAutosaveRevision; i++) await Task.Delay(25);
                        if (view.wheelAutosaveSaved != view.wheelAutosaveRevision || !File.Exists(view.WheelAutosavePath)) throw new InvalidDataException("Debounced autosave did not run without a vehicle.");
                    });
                    if (view.vehicle != null || File.ReadAllText(originalIcon) != "stock icon sentinel") throw new InvalidDataException("Autosave needs a vehicle or overwrote stock thumbnails.");
                    stock.ModShopLabel = "SAVED_LABEL"; view.QueueWheelAutosave();
                    CompleteProjectCheck(async () => { if (!await view.SaveWheelAutosave()) throw new IOException("Autosave failed."); });
                    bool pending = true;
                    view.wheelPendingCommits.Add(() => { if (pending) { pending = false; stock.ModShopLabel = "PENDING_LABEL"; view.QueueWheelAutosave(); } });
                    CompleteProjectCheck(async () => { if (!await view.SaveWheelAutosave()) throw new IOException("Pending picker text was not saved on flush."); });
                    File.WriteAllText(Path.Combine(fixture, "project-icon.txt"), localIcon); File.WriteAllText(Path.Combine(fixture, "stock-icon.txt"), originalIcon);
                    lines.Add("PASS no-vehicle debounce and flush, category/order/label, actual mod geometry, project-only PNG and unchanged stock cache");
                }
                else if (phase == "rpf")
                {
                    string pack = Environment.GetEnvironmentVariable("SENTINEL_CHECK_WHEEL_PACK");
                    if (!File.Exists(pack)) throw new FileNotFoundException("Set SENTINEL_CHECK_WHEEL_PACK.");
                    var archive = GameTextures.OpenRpf(pack); var mod = archive.ReadWheels(true).First(row => row.CategoryIndex >= 0).Copy(); mod.Imported = true;
                    var stock = mod.Copy(); stock.Archive = null; stock.ArchivePath = "GTA"; stock.Imported = false; stock.OriginKey = "GTA|replacement-test";
                    view.wheelLibrary = new List<WheelRow> { stock, mod }; view.wheelEdits.Add(mod); view.wheelCatalogRevision++;
                    if (view.WheelBoundSource(stock, stock.WheelName).Archive != archive) throw new InvalidDataException("An RPF replacement lost to the base game.");
                    CompleteProjectCheck(async () => { var asset = await view.ResolveWheelAsset(stock, stock.WheelName); if (!File.Exists(asset.File) || view.gameTextures != null) throw new InvalidDataException("RPF replacement did not resolve independently of the game."); });
                    if (!view.WheelThumbnailPath(stock, stock.WheelName).Contains(Path.Combine("settings", "wheel-thumbs"))) throw new InvalidDataException("RPF replacement thumbnail is global.");
                    var missing = LooseWheel(Path.Combine(StudioPaths.Root, "missing", stock.WheelName + ".ydr")).Copy();
                    view.gameTextures = archive; view.wheelEdits.Add(missing); view.wheelLibrary.Add(missing); view.wheelCatalogRevision++;
                    bool rejected = false;
                    CompleteProjectCheck(async () => { try { await view.ResolveWheelAsset(stock, stock.WheelName); } catch (FileNotFoundException) { rejected = true; } });
                    if (!rejected) throw new InvalidDataException("A missing mod replacement silently fell back to a same-named base asset.");
                    lines.Add("PASS actual imported RPF overrides a same-named game wheel, resolves its model and keeps a project-local icon");
                    lines.Add("PASS missing replacement is reported instead of silently previewing a different source");
                }
                else if (phase == "invalid")
                {
                    byte[] previous = File.ReadAllBytes(view.WheelAutosavePath);
                    view.wheelLibrary = new List<WheelRow> { new WheelRow { CategoryIndex = 2, WheelName = "invalid_draft", WheelVariation = "", ModShopLabel = "bad\u0001text", RimRadius = "0.4", Imported = true }.Copy() };
                    view.QueueWheelAutosave(); CompleteProjectCheck(async () => { if (await view.SaveWheelAutosave()) throw new InvalidDataException("Invalid XML draft was accepted."); });
                    if (!previous.SequenceEqual(File.ReadAllBytes(view.WheelAutosavePath))) throw new InvalidDataException("Invalid draft overwrote the valid session.");
                    lines.Add("PASS invalid XML draft is reported without crashing or overwriting the last valid wheel session"); File.WriteAllLines(report, lines); return 0;
                }
                else if (phase == "close")
                {
                    view.RememberWindowPlacement(); view.Left = view.Top = -20000; view.ShowInTaskbar = view.ShowActivated = false; view.Show();
                    view.wheelLibrary = new List<WheelRow> { new WheelRow { CategoryIndex = 5, WheelName = "close_fixture", WheelVariation = "", ModShopLabel = "CLOSE", RimRadius = "0.4", Imported = true, OriginKey = "close-fixture" }.Copy() };
                    view.QueueWheelAutosave(); view.Close();
                    CompleteProjectCheck(async () => { for (int i = 0; i < 200 && !view.sessionSavedForClose; i++) await Task.Delay(25); });
                    if (!view.sessionSavedForClose || view.vehicle != null || ReadWheelAutosave(view.WheelAutosavePath).Element("wheelSettings").Elements("row").Single().Element("Item").Element("wheelName").Value != "close_fixture") throw new InvalidDataException("Closing without a vehicle did not flush the wheel pack.");
                    lines.Add("PASS normal window closing flushes pending wheel changes without a vehicle before the session lock closes"); File.WriteAllLines(report, lines); return 0;
                }
                else
                {
                    if (phase == "backup") File.WriteAllText(view.WheelAutosavePath, "<broken");
                    CompleteProjectCheck(async () => { if (!await view.RestoreWheelAutosave()) throw new InvalidDataException("Standalone wheel workspace was not restored."); });
                    var rows = view.LoadWheelLibrary().GetAwaiter().GetResult();
                    var stock = rows.Single(row => IsGameWheel(row) && row.WheelName == "wheel2_spt_01");
                    if (view.vehicle != null || stock.CategoryIndex != 3 || stock.Order != 0 || phase != "backup" && stock.ModShopLabel != "PENDING_LABEL" || stock.Original.Element("future").Value != "keep") throw new InvalidDataException("Wheel session lost category/order/label or original XML.");
                    string fixture = StudioPaths.Setting("wheel-session-fixture");
                    string localIcon = view.WheelThumbnailPath(stock, stock.WheelName);
                    if (localIcon != File.ReadAllText(Path.Combine(fixture, "project-icon.txt"))) throw new InvalidDataException("Project icon path changed. Expected " + File.ReadAllText(Path.Combine(fixture, "project-icon.txt")) + " but got " + localIcon);
                    if (!File.Exists(localIcon) || ReadWheelThumbnail(localIcon) == null || File.ReadAllText(File.ReadAllText(Path.Combine(fixture, "stock-icon.txt"))) != "stock icon sentinel") throw new InvalidDataException("Project image is missing or stock cache was replaced.");
                    CompleteProjectCheck(async () => { var asset = await view.ResolveWheelAsset(stock, stock.WheelName); if (!asset.File.Contains("wheel-session-fixture")) throw new InvalidDataException("Restored mod precedence was lost."); });
                    if (phase == "backup")
                    {
                        stock.ModShopLabel = "RECOVERED"; view.QueueWheelAutosave();
                        CompleteProjectCheck(async () => { if (!await view.SaveWheelAutosave()) throw new IOException("Recovery autosave failed."); });
                        ReadWheelAutosave(view.WheelAutosavePath + ".bak");
                    }
                    var snapshot = view.CaptureWheelSettings(true, true); var scope = view.wheelPreviewScope;
                    view.ResetWheelSettings();
                    if (scope == view.wheelPreviewScope) throw new InvalidDataException("New projects share the old thumbnail namespace.");
                    CompleteProjectCheck(() => view.RestoreWheelSettings(new XElement("project", snapshot), null, new string[0], new string[0], new Dictionary<string, string>()));
                    if (view.wheelPreviewScope != scope) throw new InvalidDataException("An egvehicle project lost its thumbnail scope.");
                    lines.Add(phase == "backup" ? "PASS corrupt primary recovered from backup without a vehicle" : "PASS second-process restore: all categories, original XML, mod source, thumbnail namespace and existing PNG");
                }
                CheckWheelCategoryComments(lines);
                CheckInitialGrid(view, lines);
                File.WriteAllLines(report, lines); return 0;
            }
            catch (Exception ex) { lines.Add(ex.ToString()); File.WriteAllLines(report, lines); return 1; }
            finally { if (!view.sessionSavedForClose) { view.sessionSavedForClose = true; view.Close(); } }
        }

        static void CheckWheelCategoryComments(List<string> lines)
        {
            var row = new WheelRow { CategoryIndex = 12, Order = 0, WheelName = "track_rim", WheelVariation = "", ModShopLabel = "TRACK", RimRadius = "0.4" };
            var doc = WheelCatalog.Export(new[] { row }); var wheels = doc.Root.Element("Wheels");
            if (wheels.Elements("Item").Count() != 13 || wheels.Nodes().OfType<XComment>().Count() != 13 || !wheels.Nodes().OfType<XComment>().Last().Value.Contains("VWT_SUPERMOD5 | Track") || WheelCatalog.Read(doc, "out").Single().CategoryIndex != 12) throw new InvalidDataException("Category comments changed positional indices.");
            var again = WheelCatalog.Export(WheelCatalog.Read(doc, "out"), doc);
            if (!XNode.DeepEquals(doc, again)) throw new InvalidDataException("Repeated export duplicates comments or changes records.");
            lines.Add("PASS XML category hints for 0..12, empty positional categories, schema-compatible read and idempotent export");
        }

        static void CheckInitialGrid(Viewer view, List<string> lines)
        {
            if (!view.scene.Children.Contains(view.viewportGuides) || view.viewportGuides.Children.Count == 0) throw new InvalidDataException("The empty startup viewport has no guides.");
            view.NewProject(); CompleteProjectCheck(async () => { await Task.Delay(30); });
            if (!view.scene.Children.Contains(view.viewportGuides) || view.viewportGuides.Children.Count == 0) throw new InvalidDataException("New Project cleared the startup grid.");
            view.showFloorGrid.IsChecked = true; view.showSceneAxes.IsChecked = view.showOrigin.IsChecked = false; view.RefreshScene();
            foreach (double z in new[] { 8.0, -8.0 })
            {
                var position = new Point3D(4, -4, z); var viewport = new Viewport3D { Camera = new PerspectiveCamera(position, new Point3D() - position, new Vector3D(0, 0, 1), 45) };
                viewport.Children.Add(new ModelVisual3D { Content = view.scene });
                var surface = new Border { Background = Brushes.Black, Child = viewport, Width = 400, Height = 300 };
                var host = new Window { Content = surface, Width = 420, Height = 340, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    host.Show(); CompleteProjectCheck(async () => { await Task.Delay(100); });
                    viewport.Measure(new Size(400, 300)); viewport.Arrange(new Rect(0, 0, 400, 300)); viewport.UpdateLayout();
                    surface.Measure(new Size(400, 300)); surface.Arrange(new Rect(0, 0, 400, 300)); surface.UpdateLayout();
                    var image = new RenderTargetBitmap(400, 300, 96, 96, PixelFormats.Pbgra32); image.Render(surface); var pixels = new byte[400 * 300 * 4]; image.CopyPixels(pixels, 1600, 0);
                    string imagePath = Path.Combine(StudioPaths.Root, z > 0 ? "grid-above.png" : "grid-below.png");
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image)); using (var output = File.Create(imagePath)) png.Save(output);
                    var decoded = new FormatConvertedBitmap(ReadWheelThumbnail(imagePath), PixelFormats.Bgra32, null, 0); decoded.CopyPixels(pixels, 1600, 0);
                    int count = Enumerable.Range(0, 400 * 300).Count(index => pixels[index * 4 + 3] > 0 && (pixels[index * 4] > 0 || pixels[index * 4 + 1] > 0 || pixels[index * 4 + 2] > 0));
                    lines.Add("Grid z=" + z + " visible pixels=" + count);
                    if (count < 20) throw new InvalidDataException("Grid is invisible from z=" + z);
                }
                finally { host.Close(); viewport.Children.Clear(); }
            }
            lines.Add("PASS empty startup guides and visible grid pixels both above and below the floor");
        }
    }
}
