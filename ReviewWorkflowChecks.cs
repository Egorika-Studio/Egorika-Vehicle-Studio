using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckReviewWorkflow(Vehicle model, List<string> lines)
        {
            var original = XDocument.Parse("<Root><Items><Item><modelName>alpha</modelName><indices content='char_array'>0 1 2</indices><extra keep='yes'/></Item><Item><modelName>beta</modelName><value value='2'/></Item></Items></Root>");
            var edited = XDocument.Parse(original.ToString()); edited.Descendants("indices").Single().Value = "\n 0  1\t2 \n";
            if (MetadataDiff.Compare(original, edited, "test.meta").Count != 0) throw new Exception("Formatting-only array changes were reported.");
            var list = edited.Root.Element("Items"); var first = list.Elements().First(); first.Remove(); list.Add(first);
            var changes = MetadataDiff.Compare(original, edited, "test.meta");
            if (changes.Count != 1 || changes[0].Kind != "Order") throw new Exception("Reordering vehicles produced incorrect value changes.");
            edited.Descendants("value").Single().SetAttributeValue("value", "7");
            changes = MetadataDiff.Compare(original, edited, "test.meta");
            var valueChange = changes.Single(change => change.Path.EndsWith("/@value"));
            if (valueChange.Before != "2" || valueChange.After != "7" || !valueChange.Path.Contains("beta")) throw new Exception("Diff did not identify owner and original/new values.");
            valueChange.Restore(); MetadataDiff.Compare(original, edited, "test.meta").Single().Restore();
            if (MetadataDiff.Compare(original, edited, "test.meta").Count != 0 || !edited.Descendants("extra").Any(node => (string)node.Attribute("keep") == "yes")) throw new Exception("Selective restoration lost original values or unknown fields.");
            var added = new XElement("Added", new XAttribute("custom", "retained")); edited.Root.Add(added); var removed = edited.Root.Element("Items"); removed.Remove();
            changes = MetadataDiff.Compare(original, edited, "test.meta");
            if (!changes.Any(change => change.Kind == "Added") || !changes.Any(change => change.Kind == "Removed")) throw new Exception("Added/removed sections are not visible.");
            foreach (var change in changes) change.Restore(); if (MetadataDiff.Compare(original, edited, "test.meta").Count != 0) throw new Exception("Section restoration failed.");
            var malformed = XDocument.Parse("<CVehicleModelInfoVariation><variationData><Item><modelName>alpha</modelName><kits><Item>a</Item><Item>a</Item></kits><lightSettings>12</lightSettings><sirenSettings value=' 0 '/></Item></variationData></CVehicleModelInfoVariation>");
            var repair = MetadataImport.Repair(malformed, "repair.meta");
            if (repair.OriginalDocument == null || !XNode.DeepEquals(malformed, repair.OriginalDocument) || repair.Corrections.Count < 2) throw new Exception("Import baseline was changed or lost.");
            for (int count = 0; count < 20; count++) { changes = MetadataDiff.Compare(repair.OriginalDocument, repair.Document, repair.Source); if (changes.Count == 0) break; changes[0].Restore(); }
            if (MetadataDiff.Compare(malformed, repair.Document, "repair.meta").Count != 0) throw new Exception("Individual import repairs cannot be undone.");
            var scalarSource = XDocument.Parse("<Root><value>12</value></Root>"); var scalarTarget = XDocument.Parse("<Root><value value='12'/></Root>");
            var scalarChange = MetadataDiff.Compare(scalarSource, scalarTarget, "test.meta"); if (scalarChange.Count != 1) throw new Exception("Scalar text/@value conversion is not atomic."); scalarChange[0].Restore(); if (!XNode.DeepEquals(scalarSource, scalarTarget)) throw new Exception("Scalar representation restore left ambiguous data.");
            var recovered = MetadataImport.Parse("<CVehicleModelInfoVariation><variationData><Item><modelName>A & B</modelName></Item></variationData></CVehicleModelInfoVariation>", "syntax.meta");
            var syntax = MetadataReview.ImportChanges(recovered).First();
            if (syntax.Restore != null || !syntax.Before.Contains("A & B") || !syntax.After.Contains("A &amp; B")) throw new Exception("Recovered XML source is not shown or an unsafe syntax reversal is offered.");
            lines.Add("PASS metadata comparison: formatting ignored, keyed reorder, exact owner/values, unknown fields, added/removed sections and individually reversible import repairs.");
            var materialsBefore = model.Levels.Values.SelectMany(pieces => pieces).Select(piece => piece.Model.Material).ToArray();
            var materialRows = model.InspectMaterials(model.Levels.Values.SelectMany(pieces => pieces));
            if (!materialRows.Any(row => row.Status == "Found" && !String.IsNullOrEmpty(row.Source)) || !materialRows.Any(row => row.Slot == "BumpSampler")) throw new Exception("Sampler diagnostics are incomplete.");
            if (!materialsBefore.SequenceEqual(model.Levels.Values.SelectMany(pieces => pieces).Select(piece => piece.Model.Material))) throw new Exception("Diagnostics changed rendered materials.");
            if (materialRows.Any(row => row.Status == "Sampler not assigned" && row.Problem) || materialRows.Any(row => row.Texture.StartsWith("script_rt_") && row.Status == "Missing")) throw new Exception("Diagnostics misclassified optional or generated samplers.");
            lines.Add("PASS material diagnostics: actual shader samplers and provenance, normal/spec slots, generated-texture distinction; rendered material objects unchanged.");
            var viewer = new Viewer();
            try
            {
                var a = new VehiclePackItem { Id = "review-alpha", Name = "alpha", Project = "alpha.egvehicle", SourceKey = "folder|pack-a", OriginalMetaCaptured = true };
                var b = new VehiclePackItem { Id = "review-beta", Name = "beta", Project = "beta.egvehicle", SourceKey = "folder|pack-b", OriginalMetaCaptured = true };
                foreach (var item in new[] { a, b })
                {
                    item.Meta["vehicles.meta"] = XDocument.Parse("<CVehicleModelInfo__InitDataList><InitDatas><Item><modelName>" + item.Name + "</modelName><vehicleMakeName>TEST_MAKE</vehicleMakeName><vehicleClass>VC_SPORT</vehicleClass><layout>LAYOUT_TEST</layout></Item></InitDatas></CVehicleModelInfo__InitDataList>");
                    item.Meta["carvariations.meta"] = XDocument.Parse("<CVehicleModelInfoVariation><variationData><Item><modelName>" + item.Name + "</modelName><kits><Item>777_test_modkit</Item></kits></Item></variationData></CVehicleModelInfoVariation>");
                    foreach (var pair in item.Meta) item.OriginalMeta[pair.Key] = new XDocument(pair.Value);
                    viewer.vehiclePack.Add(item);
                }
                var panel = viewer.CreatePackOverview(); panel.Measure(new Size(1100, 500)); panel.Arrange(new Rect(0, 0, 1100, 500)); panel.UpdateLayout();
                if (viewer.vehiclePackList.Items.Count != 2 || a.Make != "TEST_MAKE" || a.Kit != "777_test_modkit") throw new Exception("Pack overview lost metadata ownership.");
                viewer.vehiclePackList.SelectedItem = a; viewer.RefreshPackOverview(); if (viewer.vehiclePackList.SelectedItem != a) throw new Exception("Pack overview refresh lost selection.");
                viewer.packSearch.Text = "pack-b"; if (viewer.vehiclePackList.Items.Count != 1 || viewer.vehiclePackList.Items[0] != b) throw new Exception("Pack source filtering failed.");
                viewer.packSearch.Text = "777"; if (viewer.vehiclePackList.Items.Count != 2) throw new Exception("Pack modkit filtering failed.");
                a.Meta["carvariations.meta"].Descendants("kits").Elements().Single().Value = "778_changed";
                var snapshot = VehiclePackConflicts.Snapshot(viewer.vehiclePack); changes = viewer.PackChanges(snapshot);
                if (changes.Count != 1 || changes[0].File != "alpha/carvariations.meta" || !changes[0].Before.Contains("777") || !changes[0].After.Contains("778")) throw new Exception("Pack comparison is not scoped to the edited owner.");
                snapshot[0].OriginalMeta["vehicles.meta"].Root.Add(new XElement("isolated")); if (a.OriginalMeta["vehicles.meta"].Root.Element("isolated") != null) throw new Exception("Pack export snapshot shares a mutable baseline.");
                string packPath = Path.Combine(viewer.VehiclePackFolder, "pack.xml"); byte[] previous = File.Exists(packPath) ? File.ReadAllBytes(packPath) : null;
                try
                {
                    var fresh = new VehiclePackItem { Id = "review-new", Name = "new_vehicle", Project = "new.egvehicle", OriginalMetaCaptured = true }; fresh.Meta["carvariations.meta"] = new XDocument(a.Meta["carvariations.meta"]); viewer.vehiclePack.Add(fresh); viewer.SaveVehiclePack();
                    var persisted = XDocument.Load(packPath); if (persisted.Descendants("originalMeta").Count() != 4) throw new Exception("Pack source snapshots were not saved.");
                    viewer.vehiclePack.Clear(); viewer.LoadVehiclePack();
                    var restored = viewer.vehiclePack.Single(item => item.Id == a.Id); var restoredNew = viewer.vehiclePack.Single(item => item.Id == fresh.Id);
                    if (viewer.PackChanges(new[] { restored }).Count != 1 || restoredNew.OriginalMeta.Count != 0 || viewer.PackChanges(new[] { restoredNew }).Count != 1) throw new Exception("Pack restart lost original/new-file distinction.");
                }
                finally { if (viewer.packCheckTimer != null) viewer.packCheckTimer.Stop(); if (previous == null) File.Delete(packPath); else File.WriteAllBytes(packPath, previous); }
                lines.Add("PASS pack overview: metadata columns, source/modkit filters, selection retention, owner-scoped changes and isolated export baselines.");
            }
            finally { viewer.Close(); }
        }
    }
}
