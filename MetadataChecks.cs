using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        static void RenderPreviewCheck(Viewer view, string path)
        {
            var viewport = new Viewport3D { Camera = view.camera, Width = 1000, Height = 700 }; viewport.Children.Add(new ModelVisual3D { Content = view.scene });
            var root = new Border { Width = 1000, Height = 700, Background = new SolidColorBrush(Color.FromRgb(28, 29, 33)), Child = viewport };
            root.Measure(new Size(1000, 700)); root.Arrange(new Rect(0, 0, 1000, 700)); root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32); bitmap.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var stream = File.Create(path)) encoder.Save(stream);
            viewport.Children.Clear();
        }

        static void CheckMetadataFeatures(Viewer view, Vehicle model, List<string> lines)
        {
            CheckMetadataImport(lines);
            var doc = XDocument.Parse("<CVehicleModelInfoVariation><unknownRoot value='keep'/><variationData><Item><modelName>SENTINEL5</modelName><colors><Item><indices content='char_array'>1 2 3 4 5 6</indices><liveries><Item value='false'/></liveries></Item></colors><kits><Item>606_sentinel5_modkit</Item></kits><unknown value='keep'/><lightSettings value='018'/><sirenSettings value='0'/></Item><Item><modelName>other</modelName><lightSettings value='18'/></Item></variationData></CVehicleModelInfoVariation>");
            var data = new VehicleMetadata("sentinel5", doc, new XElement("Lights", VehicleMetadata.DefaultLight(18), VehicleMetadata.DefaultLight(22)));
            if (data.LightId != 18 || data.References != 2 || data.Light == null || data.VariationExport(false).Descendants("modelName").Count() != 1) throw new InvalidOperationException("Metadata selection, case handling or shared light reference resolution failed.");
            var indices = data.Fields(false, "colors").Single(field => field.Node.Name == "indices"); indices.Value = "7 8 9 10 11 12";
            if (data.Variation.Element("colors").Element("Item").Element("indices").Value != indices.Value) throw new InvalidOperationException("Color arrays are not editable.");
            bool rejected = false; try { indices.Value = "256"; } catch (ArgumentException) { rejected = true; }
            if (!rejected || !indices.Value.StartsWith("7 ")) throw new InvalidOperationException("Invalid color index changed metadata.");
            var lightId = data.Fields(false, "All").Single(field => field.Node.Name == "lightSettings");
            rejected = false; try { lightId.Value = "256"; } catch (ArgumentException) { rejected = true; }
            if (!rejected || data.LightId != 18) throw new InvalidOperationException("Byte-sized light ID validation failed.");
            rejected = false; try { data.Fields(true, "id").Single().Value = "20"; } catch (ArgumentException) { rejected = true; }
            if (!rejected || data.LightId != 18) throw new InvalidOperationException("Renaming a shared light setting changed another vehicle.");
            data.CreateLight(true);
            if (data.LightId == 18 || data.Light == null || data.References != 1 || data.Lights.Elements("Item").Count() != 3 || (string)data.Variations.Descendants("Item").First(item => (string)item.Element("modelName") == "other").Element("lightSettings").Attribute("value") != "18") throw new InvalidOperationException("Duplicating shared lights did not isolate the current vehicle.");
            data.Fields(true, "id").Single().Value = "20";
            data.ReservedLightIds.UnionWith(Enumerable.Range(0, 256)); int settingsBefore = data.Lights.Elements("Item").Count();
            rejected = false; try { data.CreateLight(true); } catch (InvalidOperationException) { rejected = true; }
            if (!rejected || data.LightId != 20 || data.Lights.Elements("Item").Count() != settingsBefore) throw new InvalidOperationException("Exhausted game light IDs modified the existing settings.");
            data.ReservedLightIds.Clear();
            var combination = data.Variation.Element("colors").Element("Item");
            combination.SetElementValue("customExtension", "keep"); data.SetCombinationColor(combination, 5, "156"); data.SetCombinationLivery(combination, 0, true);
            if (combination.Element("indices").Value != "7 8 9 10 11 156" || (string)combination.Element("liveries").Element("Item").Attribute("value") != "true" || combination.Element("customExtension").Value != "keep") throw new InvalidOperationException("Color block editing lost another channel, livery flags or extension fields.");
            data.AddVariationRow("plateProbabilities"); data.AddVariationRow("colors"); data.RemoveRow(data.Fields(false, "colors").Last());
            if (data.Variation.Element("colors").Elements("Item").Count() != 1 || data.Variation.Element("plateProbabilities").Element("Probabilities").Elements("Item").Count() != 1 || data.VariationExport(true).Root.Element("unknownRoot") == null || data.Variation.Element("unknown") == null || data.LightExport(false).Descendants("id").Count() != 1 || data.LightExport(true).Descendants("id").Count() != 3) throw new InvalidOperationException("Metadata list edits, lossless fields or current/all exports failed.");
            var editor = new TuningEditor("sentinel5", new[] { "chassis" }, (part, parts, path) => { });
            try
            {
                editor.SetLightLibrary(data.Lights, data.LightId);
                if (editor.ExportDocument(606, "606_sentinel5_modkit").Root.Element("Lights").Elements("Item").Count() != 3 || editor.ExportVehicleDocument(606, "606_sentinel5_modkit").Root.Element("Lights").Elements("Item").Count() != 1) throw new InvalidOperationException("Carcols exports omitted edited light settings.");
            }
            finally { editor.Close(); }
            lines.Add("Metadata: case-insensitive vehicle selection, all scalar fields and color arrays, byte IDs, shared-light duplication, validation, list edits, unknown fields and current/all exports passed.");
            CheckPairedMetaExport(data, lines);

            var carcols = view.workspaceLayouts.First(item => item.Role == "carcols");
            foreach (var target in view.workspaceLayouts.Where(item => item.Role == "carvariations").ToArray())
            {
                view.SwitchWorkspace(target); var originalPanes = view.panes.ToArray(); var contents = view.panes.Select(pane => pane.Content).ToArray();
                view.SwitchWorkspace(carcols); var watch = Stopwatch.StartNew(); view.SwitchWorkspace(target); watch.Stop();
                if (!view.panes.SequenceEqual(originalPanes) || !view.panes.Select(pane => pane.Content).SequenceEqual(contents)) throw new InvalidOperationException("Switching workspaces recreated a cached editor.");
                lines.Add("Warm workspace switch " + target.Name + ": " + watch.Elapsed.TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms; existing panes/editors reused.");
            }
            view.SwitchWorkspace(carcols);
            var legacy = view.CaptureWorkspaceLibrary(); legacy.SetAttributeValue("format", 1); legacy.Elements("workspacePresets").Remove(); legacy.Elements("workspace").Where(item => (string)item.Attribute("role") != "carcols").Remove();
            legacy.Element("workspace").SetAttributeValue("name", "Preview"); legacy.Element("workspace").Attribute("role").Remove(); legacy.SetAttributeValue("active", (string)legacy.Element("workspace").Attribute("id"));
            var migrated = new Viewer();
            try { migrated.RestoreWorkspaceLibrary(legacy); if (migrated.workspaceLayouts.Count != 3 || migrated.activeWorkspace.Name != "Preview" || migrated.activeWorkspace.Role != "carcols") throw new InvalidOperationException("Old Preview workspace preferences did not migrate while retaining their name."); }
            finally { migrated.Close(); }
            var upgrade = new Viewer();
            var previousVersion = upgrade.CaptureWorkspaceLibrary(); previousVersion.Elements("workspacePresets").Remove(); previousVersion.Attribute("wheelPacks").Remove(); previousVersion.Elements("workspace").Where(item => (string)item.Attribute("role") == "wheelPacks").Remove();
            try { upgrade.RestoreWorkspaceLibrary(previousVersion); if (upgrade.workspaceLayouts.Count != 3 || upgrade.workspaceLayouts.Last().Role != "wheelPacks" || upgrade.activeWorkspace.Role != "carcols" || !upgrade.workspaceLayouts.Take(2).Select(item=>item.Id).SequenceEqual(previousVersion.Elements("workspace").Select(item=>(string)item.Attribute("id")))) throw new InvalidOperationException("Existing preferences were not upgraded by appending wheels without reordering user tabs."); }
            finally { upgrade.Close(); }
            if (view.WindowStyle != WindowStyle.SingleBorderWindow || System.Windows.Shell.WindowChrome.GetWindowChrome(view) != null) throw new InvalidOperationException("Native Windows caption buttons were not restored.");

            view.vehicle = model; view.currentNormal = "sentinel5.yft"; view.metadataVehicle = model; view.vehicleMetadata = data; data.Changed = view.MetadataEdited;
            view.levels.ItemsSource = model.Levels.Keys.ToArray(); view.levels.SelectedIndex = 0; view.renderMode.SelectedIndex = 3;
            view.ResetMetadataSession();
            CheckWorkflowRefinements(view, model, lines);
        }

        static void CheckMetadataImport(List<string> lines)
        {
            string good = "<CVehicleModelInfoVariation><!--keep--><variationData><Item><modelName>comet7</modelName><colors/><kits/><unknown value='keep'/><lightSettings value='93'/><sirenSettings value='0'/></Item></variationData></CVehicleModelInfoVariation>";
            var pristine = MetadataImport.Parse(good, "valid.meta");
            if (pristine.HasNotes || !XNode.DeepEquals(XDocument.Parse(good, LoadOptions.PreserveWhitespace), pristine.Document)) throw new InvalidDataException("Valid metadata was changed by the import checker.");
            var emptyLists = XDocument.Parse("<CVehicleModelInfoVarGlobal><Kits><Item><kitName>516_panthere_modkit</kitName><id value='516'/><visibleMods><Item><modelName>panth_seat7</modelName><linkedModels/><linkedModels> </linkedModels><turnOffBones/><turnOffBones/></Item></visibleMods></Item></Kits></CVehicleModelInfoVarGlobal>", LoadOptions.PreserveWhitespace);
            var emptyListsResult = MetadataImport.Repair(emptyLists, "stock-empty-lists.meta");
            if (emptyListsResult.HasNotes || !XNode.DeepEquals(emptyLists, emptyListsResult.Document)) throw new InvalidDataException("Repeated empty stock linkedModels/turnOffBones were changed or reported as a repair.");
            string broken = "<CVehicleModelInfoVariation><variationData><Item><modelName>comet7</modelName><colors><Item><indices>1 2 3 4 5 6</indices><liveries><Item value='1'/></liveries></Item></colors><colors><Item><indices>7 8 9 10 11 12</indices></Item></colors><kits><Item>0_default_modkit</Item><Item>0_default_modkit</Item></kits><lightSettings>93</lightSettings><sirenSettings value='0'/><unknown>A & B</unknown><!--legal &--><![CDATA[legal &]]></Item></variationData></CVehicleModelInfoVariation>";
            var repaired = MetadataImport.Parse(broken, "broken.meta");
            var item = repaired.Document.Root.Element("variationData").Element("Item");
            if (repaired.Corrections.Count < 5 || repaired.Warnings.Count != 0 || item.Elements("colors").Count() != 1 || item.Element("colors").Elements("Item").Count() != 2 || item.Element("kits").Elements("Item").Count() != 1 || (string)item.Element("lightSettings").Attribute("value") != "93" || (string)item.Descendants("liveries").Elements("Item").Single().Attribute("value") != "true" || item.Element("unknown").Value != "A & B" || !repaired.Document.DescendantNodes().OfType<XCData>().Any(node => node.Value == "legal &")) throw new InvalidDataException("Safe import repairs lost values, order or XML extension data.");
            if (MetadataImport.Repair(repaired.Document, "again.meta").Corrections.Count != 0) throw new InvalidDataException("Metadata repairs are not idempotent.");
            var duplicate = XDocument.Parse(good); var second = new XElement(duplicate.Root.Element("variationData").Element("Item")); second.Element("lightSettings").SetAttributeValue("value", "0"); duplicate.Root.Element("variationData").Add(second);
            var stock = MetadataImport.Repair(duplicate, "mpsecurity/carvariations.meta");
            if (stock.Corrections.Count != 0 || stock.Warnings.Count == 0 || !XNode.DeepEquals(stock.Document, duplicate)) throw new InvalidDataException("Different stock comet7 entries were discarded on import.");
            var data = new VehicleMetadata("comet7", stock.Document, null);
            if (data.LightId != 93 || MetadataConflicts.ExportWarnings(data, null, null, null, false, true, false).Any(issue => issue.Location == "modelName") || MetadataConflicts.ExportWarnings(data, null, null, null, true, false, true).Any(issue => issue.Variation)) throw new InvalidDataException("Export warnings included metadata that is not exported.");
            var warnings = MetadataConflicts.ExportWarnings(data, null, null, null, false, true, true);
            if (!warnings.Any(issue => issue.Location == "modelName") || warnings.Any(issue => issue.Error)) throw new InvalidDataException("Full export duplicate did not become a nonblocking warning.");
            var fiveM = MetadataConflicts.Check(data, null, null, null, null, true);
            if (!fiveM.Any(issue => issue.Info && issue.Location == "FiveM") || !fiveM.Any(issue => issue.Error && issue.Location == "modelName")) throw new InvalidDataException("FiveM scope hid an internal error or claimed full server compatibility.");
            var unknown = MetadataImport.Parse("<CustomServerMetadata><value>anything</value></CustomServerMetadata>", "custom.meta");
            if (unknown.Infos.Count != 1 || unknown.Corrections.Count != 0) throw new InvalidDataException("Unsupported FiveM metadata was silently marked as fully validated.");
            second.Element("lightSettings").SetAttributeValue("value", "999"); duplicate.Root.Element("variationData").Elements("Item").Last().ReplaceWith(second);
            var invalid = MetadataImport.Repair(duplicate, "invalid-id.meta");
            if (invalid.Warnings.Count == 0 || (string)invalid.Document.Descendants("lightSettings").Last().Attribute("value") != "999") throw new InvalidDataException("Ambiguous invalid IDs were silently replaced.");
            var identical = XDocument.Parse(good); identical.Root.Element("variationData").Add(new XElement(identical.Root.Element("variationData").Element("Item")));
            if (MetadataImport.Repair(identical, "identical.meta").Document.Descendants("modelName").Count() != 1) throw new InvalidDataException("Identical vehicle records were not repaired.");
            var cols = XDocument.Parse("<CVehicleModelInfoVarGlobal><Kits><Item><kitName>one</kitName><id>25</id><visibleMods><Item><modelName>part</modelName><linkedModels><Item>rail</Item><Item>rail</Item></linkedModels><turnOffBones><Item>bonnet</Item><Item>bonnet</Item></turnOffBones></Item></visibleMods></Item><Item><kitName>two</kitName><id value='25'/></Item></Kits><Wheels><Item/><Item><Item><wheelName>rim</wheelName><rear>1</rear><rimRadius>0.398</rimRadius></Item></Item><Item/></Wheels></CVehicleModelInfoVarGlobal>");
            var wheel = MetadataImport.Repair(cols, "wheel.meta");
            if (wheel.Warnings.Count == 0 || wheel.Document.Descendants("linkedModels").Elements("Item").Count() != 2 || wheel.Document.Descendants("turnOffBones").Elements("Item").Count() != 2 || wheel.Document.Root.Element("Wheels").Elements("Item").Count() != 3) throw new InvalidDataException("Import repair lost repeated linked instances or positional wheel categories.");
            var row = WheelCatalog.Read(wheel.Document, "wheel.meta").Single();
            if (row.CategoryIndex != 1 || !row.Rear || row.RimRadius != "0.398") throw new InvalidDataException("Repaired wheel values were not applied to the editor.");
            string folder = Path.Combine(Path.GetTempPath(), "EgorikaMetaImport-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            try
            {
                string path = Path.Combine(folder, "carvariations.meta");
                string encoded = "<?xml version='1.0' encoding='windows-1251'?>" + broken.Replace("A & B", "Номер & цвет");
                byte[] original = System.Text.Encoding.GetEncoding(1251).GetBytes(encoded); File.WriteAllBytes(path, original);
                var imported = MetadataImport.Read(path);
                if (imported.Document.Descendants("unknown").Single().Value != "Номер & цвет" || !File.ReadAllBytes(path).SequenceEqual(original)) throw new InvalidDataException("Recovery changed source bytes or its text encoding.");
                foreach (var encoding in new[] { System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode, System.Text.Encoding.UTF32 })
                {
                    File.WriteAllText(path, broken, encoding);
                    if (MetadataImport.Read(path).Document.Descendants("unknown").Single().Value != "A & B") throw new InvalidDataException("XML recovery did not respect a Unicode BOM.");
                }
                var invalidBytes = System.Text.Encoding.UTF8.GetBytes(broken); invalidBytes[Array.IndexOf(invalidBytes, (byte)'B')] = 255; File.WriteAllBytes(path, invalidBytes);
                bool badEncodingRejected = false; try { MetadataImport.Read(path); } catch (InvalidDataException) { badEncodingRejected = true; }
                if (!badEncodingRejected || !File.ReadAllBytes(path).SequenceEqual(invalidBytes)) throw new InvalidDataException("XML recovery silently replaced invalid bytes.");
                foreach (string text in new[] { good.Substring(0, good.Length - 15), "<!DOCTYPE x [<!ENTITY a 'test'>]><CVehicleModelInfoVariation>&a;</CVehicleModelInfoVariation>", good.Replace("comet7", "&unknown;") })
                {
                    bool rejected = false; try { MetadataImport.Parse(text, "unrecoverable.meta"); } catch (InvalidDataException) { rejected = true; }
                    if (!rejected) throw new InvalidDataException("Unrecoverable or unsafe XML was guessed during recovery.");
                }
                string kitPath = Path.Combine(folder, "carcols.meta"); File.WriteAllText(kitPath, cols.ToString());
                var editor = new TuningEditor("comet7", new[] { "chassis", "bonnet" }, (part, parts, file) => { });
                try
                {
                    MetadataImport.Result notice = null; editor.MetadataImported = report => notice = report;
                    editor.LoadCarcols(kitPath, false, "one");
                    var saved = editor.CaptureProject();
                    if (notice == null || notice.Corrections.Count == 0 || (string)saved.Attribute("id") != "25" || saved.Descendants("linkedModels").Elements("Item").Count() != 2 || !File.ReadAllText(kitPath).Contains("<id>25</id>")) throw new InvalidDataException("The carcols import did not apply/report repairs without rewriting its source.");
                    File.WriteAllText(path, "<CVehicleModelInfoVarGlobal><Kits>");
                    bool rejected = false; try { editor.LoadCarcols(path, false); } catch (InvalidDataException) { rejected = true; }
                    if (!rejected || !XNode.DeepEquals(saved, editor.CaptureProject())) throw new InvalidDataException("An unrecoverable import changed the open carcols editor.");
                }
                finally { editor.Close(); }
            }
            finally { foreach (string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
            lines.Add("Metadata import: valid-file identity, safe XML/section/value repairs, Windows-1251, immutable source, idempotence, ambiguous comet7/IDs, repeated linked models, wheel category positions and scoped nonblocking export warnings passed.");
        }


        static void CheckPairedMetaExport(VehicleMetadata data, List<string> lines)
        {
            string folder = Path.Combine(Path.GetTempPath(), "EgorikaPairedMeta-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            string cols = Path.Combine(folder, "carcols.meta"), vars = Path.Combine(folder, "carvariations.meta");
            try
            {
                var unrelated = new XElement("Item", new XElement("modelName", "destination_other"), new XElement("privateData", "keep"));
                new XDocument(new XElement("CVehicleModelInfoVariation", new XElement("variationData", unrelated,
                    new XElement("Item", new XElement("modelName", data.Model), new XElement("stale", "first")),
                    new XElement("Item", new XElement("modelName", data.Model.ToUpperInvariant()), new XElement("stale", "second"))))).Save(vars);
                data.UpdateKitReference("606_sentinel5_modkit", "777_sentinel5_modkit");
                var kit = new XDocument(new XElement("CVehicleModelInfoVarGlobal", new XElement("Kits", new XElement("Item", new XElement("kitName", "777_sentinel5_modkit")))));
                MetaExport.WriteCarcolsBundle(cols, kit, data.VariationExport(false), true, data.Model);
                var result = VehicleMetadata.Read(vars);
                if (!result.Descendants("Item").Any(item => (string)item.Element("modelName") == "destination_other" && (string)item.Element("privateData") == "keep") || !result.Descendants("kits").Elements("Item").Any(item => item.Value == "777_sentinel5_modkit") || result.Descendants("modelName").Count(node => node.Value.Equals(data.Model, StringComparison.OrdinalIgnoreCase)) != 1 || result.Descendants("stale").Any()) throw new InvalidOperationException("Paired export lost another vehicle, retained stale duplicates or used the old kit reference: " + result);
                byte[] original = File.ReadAllBytes(cols); bool failed = false;
                using (var held = new FileStream(vars, FileMode.Open, FileAccess.Read, FileShare.Read))
                    try { MetaExport.WriteCarcolsBundle(cols, new XDocument(new XElement("changed")), data.VariationExport(false), true, data.Model); } catch (IOException) { failed = true; }
                if (!failed || !original.SequenceEqual(File.ReadAllBytes(cols)) || Directory.GetFiles(folder).Length != 2) throw new InvalidOperationException("Failed companion export did not restore carcols or clean temporary files.");
                lines.Add("Color blocks: individual color IDs and spawn-livery flags preserve unknown data. Paired carcols/carvariations export updates modkit, preserves other models and rolls back on failure.");
            }
            finally { foreach (var file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
        }
    }
}
