using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckCatalogMetadata(List<string> lines)
        {
            var original = XDocument.Parse("<CVehicleModelInfoVarGlobal><Kits><Item><kitName>keep_me</kitName></Item></Kits><Wheels><Item /><Item><Item><wheelName>custom_rim</wheelName><wheelVariation>custom_chrome</wheelVariation><modShopLabel>RIM_1</modShopLabel><rimRadius value='0.398000'/><rear value='false'/><futureField value='42'/></Item></Item></Wheels><Lights keep='yes'/></CVehicleModelInfoVarGlobal>");
            var rows = WheelCatalog.Read(original, "fixture").ToArray();
            if (rows.Length != 1 || rows[0].CategoryIndex != 1 || rows[0].WheelVariation != "custom_chrome") throw new InvalidOperationException("Wheel category positions or variations were lost.");
            rows[0].ModShopLabel = "CUSTOM_LABEL"; rows[0].RimRadius = "0,42"; rows[0].Rear = true;
            var exported = WheelCatalog.Export(rows, original);
            if (!XNode.DeepEquals(original.Root.Element("Kits"), exported.Root.Element("Kits")) || !XNode.DeepEquals(original.Root.Element("Lights"), exported.Root.Element("Lights")))
                throw new InvalidOperationException("Wheel export changed unrelated carcols sections.");
            var item = exported.Root.Element("Wheels").Elements("Item").ElementAt(1).Element("Item");
            if ((string)item.Element("modShopLabel") != "CUSTOM_LABEL" || (string)item.Element("rear").Attribute("value") != "true" ||
                (string)item.Element("rimRadius").Attribute("value") != "0.42" || (string)item.Element("futureField").Attribute("value") != "42")
                throw new InvalidOperationException("Wheel editing did not preserve fields or unknown values.");
            rows[0].RimRadius = "NaN";
            bool rejected = false; try { WheelCatalog.Export(rows); } catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("Invalid wheel radius was exported.");
            var duplicate = new XDocument(original);
            var group = duplicate.Root.Element("Wheels").Elements("Item").ElementAt(1);
            group.SetAttributeValue("itemType", "CVehicleWheel");
            var second = new XElement(group.Element("Item")); second.SetElementValue("modShopLabel", "KEEP_SECOND"); group.Add(second);
            var edited = WheelCatalog.Read(duplicate, "duplicates").First().Copy(); edited.ModShopLabel = "EDIT_FIRST";
            var full = WheelCatalog.UpdateSource(duplicate, "duplicates", new[] { edited });
            var saved = full.Root.Element("Wheels").Elements("Item").ElementAt(1);
            if ((string)saved.Attribute("itemType") != "CVehicleWheel" || saved.Elements("Item").Count() != 2 ||
                (string)saved.Elements("Item").First().Element("modShopLabel") != "EDIT_FIRST" ||
                (string)saved.Elements("Item").Last().Element("modShopLabel") != "KEEP_SECOND")
                throw new InvalidOperationException("Full-source export changed hidden or repeated wheel records.");
            var entries = new[] {
                new VehicleSourceEntry { FilePath = "one.yft", Dlc = "packA", Info = new VehicleInfo { Class = "VC_SUV", Type = "VEHICLE_TYPE_CAR", Make = "TEST", Seats = 4 } },
                new VehicleSourceEntry { FilePath = "two.yft", Dlc = "packB", Info = new VehicleInfo { Class = "VC_SUPER", Type = "VEHICLE_TYPE_CAR", Make = "OTHER", Seats = 2 } },
                new VehicleSourceEntry { FilePath = "unknown.yft", Dlc = "packA", Info = new VehicleInfo() } };
            if (FilterVehicles(entries, "one", "packA", "VC_SUV", "VEHICLE_TYPE_CAR", "TEST", 4, false).Length != 1 ||
                FilterVehicles(entries, "", null, null, null, null, -1, false).Single().Name != "unknown" ||
                FilterVehicles(entries, "", "packB", "VC_SUV", null, null, null, false).Length != 0)
                throw new InvalidOperationException("Combined source filters or unknown seat counts failed.");
            lines.Add("Wheel XML: category positions, editable definitions, unknown fields, unrelated sections and radius validation passed. Combined vehicle filters passed.");
            entries[0].Info.Make = "LAMPADA"; entries[0].MakeLabel = "Lampadati";
            entries[1].Info.Make = "LAMPADATI"; entries[1].MakeLabel = "LAMPADATI";
            if (FilterVehicles(entries, "", null, null, null, "Lampadati", null, false).Length != 2 || entries[0].Info.Make != "LAMPADA" ||
                FilterVehicles(entries, "LAMPADA", null, null, null, null, null, false).Length != 2 ||
                PackVehicles(entries, "one.yft", false).Length != 2 || PackVehicles(entries, "one.yft", true).Length != 3 ||
                PackVehicles(entries, "missing.yft", false).Length != 0)
                throw new InvalidOperationException("Manufacturer aliases, raw make keys or current-pack isolation failed.");
            lines.Add("Manufacturer aliases preserve raw metadata; archive menus stay within the selected DLC and folder menus within the source folder.");
        }

        static Rect3D WheelBounds(IEnumerable<Vehicle.Piece> pieces)
        {
            var result = Rect3D.Empty; foreach (var piece in pieces) result.Union(piece.Model.Bounds); return result;
        }

        static void CheckAxleWheelSelection(Viewer viewer, GameTextures archives, GameTextures.ModelVersion[] models, WheelRow[] rows, string folder, List<string> lines)
        {
            if (archives.VehicleInfo("peyote2").WheelType != "VWT_MUSCLE") throw new InvalidOperationException("Peyote Gasser wheel type was not read.");
            var muscle = rows.Where(row => row.CategoryIndex == 1 && !row.Rear && !row.WheelName.StartsWith("hash_")).Take(2).ToArray();
            var bikeFront = rows.First(row => row.CategoryIndex == 6 && !row.Rear && !row.WheelName.StartsWith("hash_"));
            var bikeRear = rows.First(row => row.CategoryIndex == 6 && row.Rear && !row.WheelName.StartsWith("hash_"));
            if (WheelCompatible(bikeFront, false, 1) || WheelCompatible(muscle[0], true, 1) || WheelCompatible(bikeFront, true, 2) || !WheelCompatible(bikeRear, true, 2))
                throw new InvalidOperationException("Car, motorcycle and front/rear wheel compatibility failed.");
            foreach (string name in new[] { "peyote2", "bati" })
            {
                string directory = Path.Combine(folder, name), normal = Path.Combine(directory, name + ".yft"), high = Path.Combine(directory, name + "_hi.yft");
                viewer.Load(normal, File.Exists(high) ? high : null, Directory.GetFiles(directory, "*.ytd"));
                var front = name == "bati" ? bikeFront : muscle[0]; var rear = name == "bati" ? bikeRear : muscle[1];
                CompleteProjectCheck(() => viewer.PreviewWheel(front.Copy(), 1, false));
                CompleteProjectCheck(() => viewer.PreviewWheel(rear.Copy(), 2, false));
                if (viewer.wheelFits.Count != 2 || viewer.wheelFits[1].Name != front.WheelName || viewer.wheelFits[2].Name != rear.WheelName ||
                    viewer.WheelsAt(viewer.vehicle.Levels.Keys.First()).Select(piece => Vehicle.FrontWheel(viewer.vehicle.Bones[piece.Bone].Name)).Distinct().Count() != 2)
                    throw new InvalidOperationException(name + " did not retain distinct wheel selections on both axles.");
                var bitmap = DrawWheelThumbnail(viewer.vehicle.WheelThumbnailPieces(viewer.wheelFits[1].Asset.File, viewer.wheelFits[1].Asset.Textures));
                var bytes = new byte[160 * 160 * 4]; bitmap.CopyPixels(bytes, 160 * 4, 0);
                if (bytes.Where((value, index) => index % 4 == 3 && value > 0).Count() < 200) throw new InvalidOperationException("Wheel thumbnail is empty: " + name);
                string thumbnail = Path.Combine(folder, name + "-wheel.png"); SaveWheelThumbnail(thumbnail, bitmap);
                if (ReadWheelThumbnail(thumbnail) == null) throw new InvalidOperationException("Wheel PNG cache did not round-trip.");
                string project = Path.Combine(folder, name + "-axles.egvehicle");
                var originals = viewer.wheelFits.Values.Select(fit => fit.Asset.File).Distinct().ToArray();
                bool saved = false; CompleteProjectCheck(async () => saved = await viewer.SaveProjectAsync(false, project, true));
                if (!saved) throw new InvalidOperationException("Axle project could not be saved: " + viewer.status.Text);
                foreach (var path in originals) File.Delete(path);
                bool reopened = false; CompleteProjectCheck(async () => reopened = await viewer.OpenProjectAsync(project, false, true));
                if (!reopened || viewer.wheelFits.Count != 2 || viewer.wheelFits[1].Name != front.WheelName || viewer.wheelFits[2].Name != rear.WheelName ||
                    viewer.wheelFits.Values.Any(fit => !File.Exists(fit.Asset.File))) throw new InvalidOperationException("Embedded two-axle wheels did not restore: " + viewer.status.Text);
                if (name == "peyote2")
                {
                    CompleteProjectCheck(() => viewer.PreviewWheel(rows.First(row => row.CategoryIndex == 0 && !row.Rear).Copy(), 1, false));
                    if (viewer.wheelFits.Count != 1 || viewer.wheelFits.ContainsKey(2)) throw new InvalidOperationException("Changing the category retained an incompatible rear rim.");
                }
                else
                {
                    bool rejected = false;
                    try { CompleteProjectCheck(() => viewer.PreviewWheel(muscle[0], 1, false)); } catch (InvalidDataException) { rejected = true; }
                    if (!rejected || viewer.wheelFits.Count != 2) throw new InvalidOperationException("Car wheels were accepted on a motorcycle.");
                }
                viewer.RestoreStockWheels(1);
                if (viewer.wheelFits.ContainsKey(1)) throw new InvalidOperationException("Stock front wheels did not restore independently.");
                viewer.RestoreStockWheels(0);
                lines.Add(name + ": independent front/rear rims, compatibility, PNG thumbnails and embedded two-axle project recovery passed.");
            }
        }

        static void CheckWheelsAndSources(GameTextures archives, List<string> lines)
        {
            if (archives == null) return;
            var brandLabels = archives.ReadCategoryLabels("en", new[] { "LAMPADA" });
            if (!brandLabels.ContainsKey("LAMPADA") || !brandLabels["LAMPADA"].Equals("Lampadati", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Manufacturer GXT key LAMPADA was not resolved to Lampadati.");
            lines.Add("Manufacturer label from game GXT: LAMPADA = " + brandLabels["LAMPADA"]);
            if (archives.VehicleInfo("adder").Seats != 2 || archives.VehicleInfo("baller7").Seats != 4 || archives.VehicleInfo("bmx").Seats != 1)
                throw new InvalidOperationException("Seat counts were not read from vehiclelayouts.meta.");
            var wheels = archives.ReadWheels();
            var wheel = wheels.FirstOrDefault(row => row.CategoryIndex == 0 && row.WheelName.Equals("wheel_spt_01", StringComparison.OrdinalIgnoreCase)) ??
                wheels.First(row => row.CategoryIndex == 0 && !row.WheelName.StartsWith("hash_"));
            var folder = Path.Combine(Path.GetTempPath(), "EgorikaWheelCheck-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var navigator = new Viewer { gameTextures = archives };
            navigator.previewFolders.Add(folder);
            var package = Path.Combine(folder, "pack"); Directory.CreateDirectory(package);
            try
            {
                var models = archives.Models().ToArray();
                string asset = archives.ExportWheel(wheel.WheelName, Path.Combine(folder, "wheel"));
                foreach (string name in new[] { "comet3", "baller7", "bati", "dubsta3", "peyote2" })
                {
                    var entry = models.First(item => item.Name == name);
                    var directory = Path.Combine(folder, name); Directory.CreateDirectory(directory);
                    string normal = archives.ExportPreview(entry, directory), high = Path.Combine(directory, name + "_hi.yft");
                    var model = new Vehicle(normal, File.Exists(high) ? high : null, Directory.GetFiles(directory, "*.ytd"), archives);
                    var fitted = model.BuildWheelPreview(asset, Directory.GetFiles(Path.GetDirectoryName(asset), "*.ytd"), 0);
                    string images = Environment.GetEnvironmentVariable("SENTINEL_WHEEL_QA_PATH");
                    if (!String.IsNullOrEmpty(images))
                    {
                        Directory.CreateDirectory(images);
                        var key = fitted.Keys.First();
                        var wheelTags = new HashSet<int>(fitted[key].Select(piece => piece.Bone));
                        var visual = VehicleCatalogRow.Draw(model.Levels[key].Where(piece => !wheelTags.Contains(piece.Bone)).Concat(fitted[key]).ToList(), 800, 450);
                        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(visual));
                        using (var stream = File.Create(Path.Combine(images, name + ".png"))) encoder.Save(stream);
                    }
                    int count = 0;
                    foreach (var level in fitted)
                        foreach (var group in level.Value.GroupBy(piece => piece.Bone))
                        {
                            var stock = WheelBounds(model.Levels[level.Key].Where(piece => piece.Bone == group.Key));
                            var replacement = WheelBounds(group);
                            if (Math.Abs(stock.X - replacement.X) > 0.035 || Math.Abs(stock.Y - replacement.Y) > 0.035 || Math.Abs(stock.Z - replacement.Z) > 0.035 ||
                                Math.Abs(stock.SizeX - replacement.SizeX) > 0.035 || Math.Abs(stock.SizeY - replacement.SizeY) > 0.035 || Math.Abs(stock.SizeZ - replacement.SizeZ) > 0.035)
                                throw new InvalidOperationException(name + " wheel size/position changed at " + level.Key + ": " + model.Bones[group.Key].Name);
                            count++;
                        }
                    var frontOnly = model.BuildWheelPreview(asset, new string[0], 1);
                    if (frontOnly.Values.SelectMany(pieces => pieces).Any(piece => !Vehicle.FrontWheel(model.Bones[piece.Bone].Name)))
                        throw new InvalidOperationException("Front-axle preview replaced a rear wheel.");
                    lines.Add(name + ": wheel placement, independent dimensions and LODs passed (" + count + " wheel/LOD combinations).");
                }
                foreach (string name in new[] { "adder", "futo" })
                {
                    var directory = Path.Combine(package, name); Directory.CreateDirectory(directory);
                    archives.ExportPreview(models.First(item => item.Name == name), directory);
                }
                CheckAxleWheelSelection(navigator, archives, models, wheels, folder, lines);
                var paths = PackageVehicles(package);
                var entries = navigator.FolderVehicles(package, paths);
                if (entries.Length != 2) throw new InvalidOperationException("The package browser did not find both vehicles.");
                navigator.sourceScope = new SourceScope { Folder = package, Entries = entries };
                CompleteProjectCheck(() => navigator.NavigateSource(entries[0], false));
                navigator.paintFields[1].Text = "#A13529"; navigator.ApplyPaint(); navigator.clock.Value = 470;
                CompleteProjectCheck(() => navigator.PreviewWheel(wheel.Copy(), 0, false));
                navigator.activeWheel.ModShopLabel = "EVS_WHEEL_EDIT";
                string first = navigator.currentNormal;
                CompleteProjectCheck(() => navigator.NavigateSource(entries[1]));
                if (navigator.currentNormal == first || navigator.activeWheel != null) throw new InvalidOperationException("Switching vehicles retained the previous wheel fit.");
                navigator.paintFields[1].Text = "#287B91"; navigator.ApplyPaint();
                CompleteProjectCheck(() => navigator.NavigateSource(entries[0]));
                if (navigator.paintFields[1].Text != "#A13529" || navigator.clock.Value != 470 || navigator.activeWheel == null ||
                    navigator.activeWheel.ModShopLabel != "EVS_WHEEL_EDIT" || navigator.WheelsAt((string)navigator.levels.SelectedItem).Count() == 0 || !File.Exists(navigator.wheelFile))
                    throw new InvalidOperationException("Source switching lost the car's draft, embedded wheel asset or wheel definitions: " + navigator.status.Text);
                navigator.SetAllBones(false);
                if (navigator.scene.Children.OfType<GeometryModel3D>().Any() || navigator.visibleWindows.Any() || navigator.visibleDecals.Any())
                    throw new InvalidOperationException("Hide all left fitted wheels visible.");
                navigator.SetAllBones(true);
                var manager = (RpfManager)typeof(GameTextures).GetField("archives", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(archives);
                var wheelArchive = manager.AllNoModRpfs.SelectMany(archive => archive.AllEntries.OfType<RpfFileEntry>()).First(item => item.Name.Equals("wheels_mods.rpf", StringComparison.OrdinalIgnoreCase));
                // GTA NG-encrypted RPF headers derive their key from the archive's original filename.
                string externalPath = Path.Combine(folder, wheelArchive.Name);
                File.WriteAllBytes(externalPath, wheelArchive.File.ExtractFile(wheelArchive));
                var external = GameTextures.OpenRpf(externalPath);
                if (!external.ReadWheels(true).Any(row => row.WheelName == wheel.WheelName)) throw new InvalidOperationException("The standalone wheel RPF was not indexed.");
                navigator.extraWheelArchives.Add(external);
                var importedRow = wheel.Copy(); importedRow.Archive = null; importedRow.ArchivePath = null;
                importedRow.Imported = true; importedRow.SourceName = Path.Combine(folder, "custom_wheels.meta");
                importedRow.OriginKey = "external-wheel-fixture"; importedRow.Folder = Path.Combine(folder, "metadata"); Directory.CreateDirectory(importedRow.Folder);
                navigator.wheelEdits.Add(importedRow);
                CompleteProjectCheck(() => navigator.PreviewWheel(importedRow, 0, false));
                if (navigator.WheelBoundSource(navigator.activeWheel, navigator.fittedWheelName).Archive != external) throw new InvalidOperationException("Imported wheel metadata did not resolve its separate RPF model.");
                foreach (bool pinnedArchive in new[] { false, true })
                {
                    var missing = LooseWheel(Path.Combine(folder, "missing", wheel.WheelName + ".ydr")).Copy();
                    if (pinnedArchive) { missing.SourceName = importedRow.SourceName; missing.ArchivePath = Path.Combine(folder, "missing.rpf"); }
                    bool rejected = false;
                    CompleteProjectCheck(async () => { try { await navigator.ResolveWheelAssetCore(missing, wheel.WheelName); } catch (FileNotFoundException) { rejected = true; } });
                    if (!rejected) throw new InvalidOperationException("A missing explicit wheel source silently used a different same-named archive model.");
                }
                lines.Add("Missing explicit YDR/RPF wheel sources stay pinned; metadata-only records resolve separately imported RPF models.");
                CompleteProjectCheck(() => navigator.NavigateSource(entries[1]));
                File.Delete(externalPath);
                CompleteProjectCheck(() => navigator.NavigateSource(entries[0]));
                if (navigator.activeWheel == null || navigator.activeWheel.OriginKey != "external-wheel-fixture" || !File.Exists(navigator.wheelFile) ||
                    navigator.WheelsAt((string)navigator.levels.SelectedItem).Count() == 0)
                    throw new InvalidOperationException("The embedded wheel could not be restored without its original RPF. " + navigator.status.Text +
                        " key=" + (navigator.activeWheel == null ? "null" : navigator.activeWheel.OriginKey) + " fits=" + navigator.wheelFits.Count);
                CompleteProjectCheck(() => navigator.NavigateSource(entries[0], false, true));
                if (navigator.activeWheel != null || navigator.paintFields[1].Text != "") throw new InvalidOperationException("Reloading the source did not clear the vehicle draft.");
                foreach (var entry in entries) { string path = navigator.sourceScope.Draft(entry.Key); if (File.Exists(path)) File.Delete(path); }
                lines.Add("Source switching: both cars kept separate drafts; wheel definitions/assets, paint and time restored; Hide/Show all includes wheels.");
                lines.Add("Wheel catalog entries: " + wheels.Length + "; vehicle layouts supplied exact 2/4/1-seat fixture counts.");
                lines.Add("Standalone wheel RPF, separate wheel metadata, embedded asset recovery without the original RPF and source reload passed.");
            }
            finally { navigator.Close(); }
        }
    }
}
