using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckWorkspacePresetUpgrades(List<string> lines)
        {
            var windowNumbers = new XElement("window", new XAttribute("width", 520), new XAttribute("height", 380), new XAttribute("x", 80), new XAttribute("y", 100));
            if (AreaLayoutNumber(windowNumbers,"width",790)!=520 || AreaLayoutNumber(windowNumbers,"height",510)!=380 || AreaLayoutNumber(windowNumbers,"x",40)!=80 || AreaLayoutNumber(windowNumbers,"y",40)!=100) throw new InvalidOperationException("Area layout numbers were read as project child elements.");
            foreach (var preset in BuiltInWorkspacePresets) ValidateWorkspaceLayout(preset.Create());
            var original = new WorkspaceLayout { Id="user-id", Name="My layout", Role="carcols", Layout=MetadataWorkspaceLayout("tuning","xml") };
            var layout = new XElement(original.Layout);
            var items = new List<WorkspaceLayout> { original };
            var known = new HashSet<string>(BuiltInWorkspacePresets.Select(item => item.Id), StringComparer.Ordinal);
            var future = new WorkspacePreset { Id="check.future", Name="My layout", Editors=new string[0], Create=()=>MetadataWorkspaceLayout("variations","variationsXml") };
            var catalog = BuiltInWorkspacePresets.Concat(new[] { future }).ToArray();
            UpgradeWorkspacePresets(items, known, catalog);
            if (items.Count!=2 || items[0]!=original || items[1].Name!="My layout 2" || !XNode.DeepEquals(original.Layout,layout) || !known.Contains(future.Id)) throw new InvalidOperationException("A future workspace replaced or reordered a user layout.");
            var added=items[1]; added.Name="My renamed preset";
            UpgradeWorkspacePresets(items,known,catalog);
            if(items.Count!=2 || items[1]!=added || added.Name!="My renamed preset")throw new InvalidOperationException("A renamed workspace was reset or duplicated.");
            items.Remove(added); UpgradeWorkspacePresets(items,known,catalog);
            if(items.Count!=1)throw new InvalidOperationException("A deleted workspace was reintroduced.");
            var capped=Enumerable.Range(0,32).Select(index=>new WorkspaceLayout{Id="user-"+index,Name="User "+index,Layout=new XElement(layout)}).ToList();
            var pending=new HashSet<string>(BuiltInWorkspacePresets.Select(item=>item.Id),StringComparer.Ordinal);
            UpgradeWorkspacePresets(capped,pending,catalog);
            if(capped.Count!=32 || pending.Contains(future.Id))throw new InvalidOperationException("Workspace capacity lost a pending preset or a user layout.");
            capped.RemoveAt(31); UpgradeWorkspacePresets(capped,pending,catalog);
            if(capped.Count!=32 || !pending.Contains(future.Id) || capped.Last().Role!=future.Id)throw new InvalidOperationException("Pending workspace did not retry after capacity became available.");
            lines.Add("Workspace preset upgrades: registered layouts valid, future preset appended once, user ordering/layouts and renames retained, deletion respected, capacity deferred/retried.");
        }
        static int CheckWorkspaceRestart(string phase, string output)
        {
            Viewer viewer = null;
            try
            {
                if (phase != "write" && phase != "read") throw new ArgumentException("Expected write or read phase.");
                if (phase == "write" && File.Exists(StudioPaths.Setting("workspaces.xml"))) throw new InvalidOperationException("Use a clean isolated test directory; existing workspace preferences will not be overwritten.");
                if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                viewer = new Viewer();
                if (phase == "write")
                {
                    if (viewer.workspaceLayouts.Count != 3 || viewer.activeWorkspace.Name != "Carcols") throw new InvalidOperationException("First launch did not contain Carcols, Carvariations and Wheel packs.");
                    var custom = viewer.AddWorkspace("Detail", viewer.activeWorkspace);
                    viewer.SplitArea(viewer.panes[0], false, 0.4); viewer.ChangeAreaEditor(viewer.panes.Last(), "stance"); viewer.SetWorkspaceName(custom, "Suspension layout");
                    viewer.PersistAreaLayoutNow();
                }
                else
                {
                    if (viewer.workspaceLayouts.Count != 4 || viewer.activeWorkspace.Name != "Suspension layout" || viewer.panes.Count != 5 || !viewer.panes.Any(item => item.Kind == "stance")) throw new InvalidOperationException("A second process did not restore the tab names, active tab and area layout.");
                    viewer.SwitchWorkspace(viewer.workspaceLayouts.First(item => item.Name == "Carcols"));
                    if (viewer.panes.Count != 4) throw new InvalidOperationException("The original Preview layout was changed by another workspace.");
                    viewer.SwitchWorkspace(viewer.workspaceLayouts.Single(item => item.Role == "wheelPacks"));
                    if (!viewer.panes.Select(pane => pane.Kind).SequenceEqual(new[] { "wheelEditor", "wheelXml" })) throw new InvalidOperationException("The wheel pack workspace did not retain its two panes after restart.");
                }
                if (viewer.vehicle != null || viewer.gameTextures != null || viewer.sourceArchives != null) throw new InvalidOperationException("Restoring tabs loaded vehicle or game archives without a user selection.");
                File.WriteAllText(output, phase + ": workspace preferences and startup without model/archive loading passed."); return 0;
            }
            catch (Exception ex) { File.WriteAllText(output, ex.ToString()); return 1; }
            finally { if (viewer != null) viewer.Close(); }
        }

        static void CheckStudioFeatures(GameTextures game, Vehicle model, List<string> lines)
        {
            CheckWorkspacePresetUpgrades(lines);
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var before = new Viewer(); var after = new Viewer();
            try
            {
                before.ResetWorkspace(); var original = before.panes[0];
                before.SplitArea(original, true, 0.35);
                var added = before.panes.Last(); before.ChangeAreaEditor(added, "xml");
                before.SplitArea(added, false, 0.6); before.ChangeAreaEditor(before.panes.Last(), "stance");
                if (before.panes.Count != 6 || AreaIds(before.mainAreaHost.Root).Distinct().Count() != 6) throw new InvalidOperationException("Area splits lost editors.");
                before.SwapPanes(original, added); before.MaximizeArea(original);
                if (before.mainAreaHost.Maximized != original.Id) throw new InvalidOperationException("Area maximization failed.");
                before.MaximizeArea(original); before.FloatPane(added);
                if (before.areaHosts.Count != 2 || added.Floating == null) throw new InvalidOperationException("Area detachment failed.");
                var saved = before.CaptureAreaLayout(); after.RestoreAreaLayout(new XElement(saved));
                if (after.panes.Count != 6 || after.areaHosts.Count != 2 || after.panes.Count(pane => pane.Kind == "xml") != 2 || after.panes.Count(pane => pane.Kind == "stance") != 1)
                    throw new InvalidOperationException("Nested and floating areas did not restore.");
                var floating = after.panes.First(pane => pane.Floating != null); after.DockArea(floating);
                if (after.areaHosts.Count != 1 || after.panes.Count != 6) throw new InvalidOperationException("Area docking changed the editor count.");
                after.CloseArea(after.panes.Last());
                if (after.panes.Count != 5) throw new InvalidOperationException("Closing an area did not collapse its split.");
                var invalid = new XElement(saved); invalid.Descendants("area").Last().SetAttributeValue("id", (string)invalid.Descendants("area").First().Attribute("id"));
                bool rejected = false; try { after.RestoreAreaLayout(invalid); } catch (InvalidDataException) { rejected = true; }
                if (!rejected || after.panes.Count != 5) throw new InvalidOperationException("Invalid area layout changed the live workspace.");
                after.RestoreAreaLayout(new XElement("layout", new XAttribute("column", 0.7), new XAttribute("row", 0.6), Enumerable.Range(0, 4).Select(value => new XElement("pane", value))));
                if (after.panes.Count != 4) throw new InvalidOperationException("Legacy four-pane layout was not restored.");
                if (!after.JoinAreas(after.panes[0], after.panes[1]) || after.panes.Count != 3 ||
                    Math.Abs(AreaRects(after.mainAreaHost.Root, new Rect(0, 0, 1, 1)).First(item => item.Id == after.panes[0].Id).Bounds.Width - 1) > 0.00001)
                    throw new InvalidOperationException("Joining adjacent areas across separate split branches failed.");
                lines.Add("Areas: nested splits, editor replacement, swap, maximize, detach/dock, close, project layout and legacy layout passed.");

                before.ResetWorkspace();
                if (before.workspaceLayouts.Count != 3 || before.activeWorkspace.Name != "Carcols") throw new InvalidOperationException("A new installation has extra workspace tabs.");
                var standard = before.activeWorkspace;
                var customWorkspace = before.AddWorkspace("Detail", standard);
                before.SplitArea(before.panes[0], false, 0.4); before.ChangeAreaEditor(before.panes.Last(), "stance");
                before.SetWorkspaceName(customWorkspace, "Custom layout"); before.SwitchWorkspace(standard);
                if (before.panes.Count != 4) throw new InvalidOperationException("Workspace editing changed another layout.");
                before.SwitchWorkspace(customWorkspace);
                if (before.panes.Count != 5 || before.panes.Last().Kind != "stance") throw new InvalidOperationException("Workspace switching lost its editors.");
                var workspaceFile = Path.Combine(Path.GetTempPath(), "evs-workspaces-" + Guid.NewGuid().ToString("N") + ".xml");
                try
                {
                    before.CaptureWorkspaceLibrary().Save(workspaceFile);
                    using (var reader = System.Xml.XmlReader.Create(workspaceFile, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit })) after.RestoreWorkspaceLibrary(XElement.Load(reader));
                }
                finally { File.Delete(workspaceFile); }
                if (after.workspaceLayouts.Count != 4 || after.activeWorkspace.Name != "Custom layout" || after.panes.Count != 5) throw new InvalidOperationException("Saved workspace tabs or active layout did not restore.");
                var badWorkspaces = after.CaptureWorkspaceLibrary(); badWorkspaces.Elements("workspace").First().Element("layout").Element("pane").Value = "invalid";
                rejected = false; try { after.RestoreWorkspaceLibrary(badWorkspaces); } catch (InvalidDataException) { rejected = true; }
                if (!rejected || after.activeWorkspace.Name != "Custom layout" || after.panes.Count != 5) throw new InvalidOperationException("Invalid inactive workspace changed the live layout.");
                after.DeleteWorkspace(after.activeWorkspace);
                if (after.workspaceLayouts.Count != 3 || after.panes.Count != 4) throw new InvalidOperationException("Deleting a workspace did not restore its neighbor.");
                while (after.workspaceLayouts.Count > 1) after.DeleteWorkspace(after.workspaceLayouts.Last());
                after.DeleteWorkspace(after.activeWorkspace);
                if (after.workspaceLayouts.Count != 1) throw new InvalidOperationException("The last workspace could be deleted.");
                lines.Add("Workspace tabs: Carcols/Carvariations/Wheel packs defaults, duplicate, rename, independent edits, switching, XML persistence, active tab restoration, deletion and invalid-file protection passed.");
                CheckMetadataFeatures(before, model, lines);

                GlyphTypeface face;
                if (!new Typeface(StudioTheme.UiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out face) || face.FontUri.LocalPath.Replace('\\', '/').IndexOf("/assets/fonts/", StringComparison.OrdinalIgnoreCase) < 0 || !face.CharacterToGlyphMap.ContainsKey('Я')) throw new InvalidOperationException("The portable Source Sans 3 font was not loaded with Cyrillic support.");
                foreach (string file in Directory.GetFiles(Path.Combine(StudioPaths.Root, "assets", "ui-icons"), "*.svg")) StudioIcons.Source(Path.GetFileNameWithoutExtension(file), Colors.White);
                before.showFloorGrid.IsChecked = true; before.showSceneAxes.IsChecked = false; before.showOrigin.IsChecked = false; before.UpdateViewportGuides();
                var floorGuide = (GeometryModel3D)before.viewportGuides.Children.Single(); var gridMesh = (MeshGeometry3D)floorGuide.Geometry;
                if (floorGuide.BackMaterial == null || !(floorGuide.Material is EmissiveMaterial)) throw new InvalidOperationException("The floor grid is not visible from both sides independently of scene lighting.");
                for (int i = 0; i < gridMesh.TriangleIndices.Count; i += 3)
                {
                    var a = gridMesh.Positions[gridMesh.TriangleIndices[i]]; var b = gridMesh.Positions[gridMesh.TriangleIndices[i + 1]]; var c = gridMesh.Positions[gridMesh.TriangleIndices[i + 2]];
                    if (Vector3D.CrossProduct(b - a, c - a).Z <= 0) throw new InvalidOperationException("The floor grid has reversed faces.");
                }
                lines.Add("UI assets: portable Source Sans 3/Cyrillic, all SVG geometries and a correctly wound, unlit two-sided floor grid passed.");

                var profile = new AxleStance { Camber = 0, Offset = 0.04 };
                var bounds = new Rect3D(-1.1, 1, 0.2, 0.2, 0.8, 0.8);
                var transformed = new MatrixTransform3D(StanceMatrix(bounds, -1, profile, 1.2, 1.4)).TransformBounds(bounds);
                if (Math.Abs(transformed.SizeX - 0.28) > 1e-8 || Math.Abs(transformed.SizeY - 0.96) > 1e-8 || Math.Abs(transformed.SizeZ - 0.96) > 1e-8 ||
                    Math.Abs(transformed.X + transformed.SizeX / 2 + 1.04) > 1e-8 || Math.Abs(transformed.Z - bounds.Z) > 1e-8) throw new InvalidOperationException("Wheel width, diameter, ground contact or offset changed incorrectly.");
                profile.Camber = -7; profile.Offset = 0;
                var center = new Point3D(-1, 1.4, 0.6); var top = center + new Vector3D(0, 0, 0.4);
                if (StanceMatrix(bounds, -1, profile).Transform(top).X <= center.X) throw new InvalidOperationException("Negative left-wheel camber tilted outwards.");
                before.frontStance = profile; before.rearStance = new AxleStance { Camber = -2, Offset = 0.03 };
                before.wheelDiameter = 1.2; before.wheelWidth = 1.4; before.suspensionHeight = 0.08;
                after.RestoreStanceSettings(before.CaptureStanceSettings());
                if (after.frontStance.Camber != -7 || after.rearStance.Camber != -2 || after.rearStance.Offset != 0.03 || after.wheelWidth != 1.4 || after.wheelDiameter != 1.2 || after.suspensionHeight != 0.08) throw new InvalidOperationException("Shared wheel size, ride height or independent axle settings did not round-trip.");
                after.RestoreStanceSettings(XElement.Parse("<stance><front camber='-4' diameter='1.1' width='1.5'/><rear camber='-2' diameter='1.3' width='2'/></stance>"));
                if (after.wheelDiameter != 1.1 || after.wheelWidth != 1.5 || after.suspensionHeight != 0 || after.frontStance.Camber != -4 || after.rearStance.Camber != -2) throw new InvalidOperationException("Legacy axle presets did not migrate to shared dimensions.");
                after.RestoreStanceSettings(XElement.Parse("<stance><front diameter='1' width='1'/><rear diameter='1.3' width='1.6'/></stance>"));
                if (after.wheelDiameter != 1.3 || after.wheelWidth != 1.6) throw new InvalidOperationException("Legacy rear-only dimensions were lost.");
                bool invalidStance = false; try { after.RestoreStanceSettings(XElement.Parse("<stance height='NaN'/>")); } catch (InvalidDataException) { invalidStance = true; }
                if (!invalidStance || after.wheelDiameter != 1.3 || after.wheelWidth != 1.6) throw new InvalidOperationException("Invalid suspension data changed the last valid configuration.");
                before.vehicle = model; before.levels.ItemsSource = model.Levels.Keys.ToArray(); before.levels.SelectedIndex = 0;
                var wheel = model.Levels.Values.First().First(piece => model.Bones.ContainsKey(piece.Bone) && model.Bones[piece.Bone].Name.StartsWith("wheel_"));
                var originalBounds = wheel.Model.Bounds; var preview = before.StanceModel(wheel.Model, wheel);
                if (preview == wheel.Model || wheel.Model.Bounds != originalBounds || !Object.ReferenceEquals(preview.Geometry, wheel.Model.Geometry)) throw new InvalidOperationException("Suspension changed or copied the source mesh, or did not affect the preview.");
                before.RestoreStanceSettings(null); before.suspensionHeight = 0.12;
                var bodyPiece = model.Levels.Values.First().First(piece => before.StanceWheelBone(piece.Bone) == null);
                var bodyBounds = bodyPiece.Model.Bounds; var raisedBody = before.StanceModel(bodyPiece.Model, bodyPiece);
                if (Math.Abs(raisedBody.Bounds.Z - bodyBounds.Z - 0.12) > 1e-8 || before.StanceModel(wheel.Model, wheel).Bounds != originalBounds || bodyPiece.Model.Bounds != bodyBounds) throw new InvalidOperationException("Ride height moved the wheels or changed source geometry.");
                before.suspensionHeight = -0.1;
                if (Math.Abs(before.StanceModel(bodyPiece.Model, bodyPiece).Bounds.Z - bodyBounds.Z + 0.1) > 1e-8) throw new InvalidOperationException("Negative ride height did not lower the body.");
                var largeRear = new Rect3D(1, -1, 0.2, 0.3, 1.2, 1.2);
                var sharedRear = new MatrixTransform3D(StanceMatrix(largeRear, 1, new AxleStance(), 1.2, 1.4)).TransformBounds(largeRear);
                if (Math.Abs(sharedRear.SizeZ / transformed.SizeZ - largeRear.SizeZ / bounds.SizeZ) > 1e-8 || Math.Abs(sharedRear.SizeX / transformed.SizeX - largeRear.SizeX / bounds.SizeX) > 1e-8 || Math.Abs(sharedRear.Z - largeRear.Z) > 1e-8) throw new InvalidOperationException("Shared multipliers lost the vehicle's original front/rear wheel proportions or ground contact.");
                lines.Add("Suspension: shared size/width, original staggered-wheel proportions, ground contact, body-only ride height, independent camber, legacy presets and unchanged shared geometry passed.");

                if (ParseStanceValue("0,035", "", -0.5, 0.5) != 0.035 || ParseStanceValue("-0.04", "", -0.5, 0.5) != -0.04 ||
                    ParseStanceValue("-5,5°", "°", -30, 30) != -5.5 || ParseStanceValue("1.2×", "×", 0.5, 2) != 1.2 ||
                    ParseStanceValue("0.51", "", -0.5, 0.5).HasValue || ParseStanceValue("NaN", "", -0.5, 0.5).HasValue ||
                    ParseStanceValue("Infinity", "", -0.5, 0.5).HasValue || ParseStanceValue("", "", -0.5, 0.5).HasValue)
                    throw new InvalidOperationException("Suspension numeric parsing accepted invalid input or rejected supported units/decimal separators.");
                var stancePanel = before.CreateStancePanel();
                var numericFields = stancePanel.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<DockPanel>()).ToArray();
                if (numericFields.Length != 7) throw new InvalidOperationException("Suspension panel must have three common fields and two fields per axle.");
                Action<int, string> commitStance = (index, text) =>
                {
                    var entry = numericFields[index].Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
                    entry.Visibility = Visibility.Visible; entry.Text = text;
                    entry.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, entry, stancePanel) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                    if (entry.Visibility != Visibility.Collapsed) throw new InvalidOperationException("Suspension input did not finish on focus loss.");
                };
                string[] inputs = { "0,075", "1,2×", "1.4×", "-5,5°", "2.25", "0,035", "-0.04" };
                for (int i = 0; i < inputs.Length; i++) commitStance(i, inputs[i]);
                if (before.frontStance.Camber != -5.5 || before.rearStance.Camber != 2.25 || before.wheelDiameter != 1.2 || before.wheelWidth != 1.4 || before.suspensionHeight != 0.075 || before.frontStance.Offset != 0.035 || before.rearStance.Offset != -0.04)
                    throw new InvalidOperationException("Manual suspension input did not update shared values and independent axle settings.");
                foreach (string invalidInput in new[] { "", "NaN", "Infinity", "0.501", "invalid" }) { commitStance(5, invalidInput); commitStance(0, invalidInput); }
                if (before.frontStance.Offset != 0.035) throw new InvalidOperationException("Invalid offset input changed the last valid setting.");
                if (before.suspensionHeight != 0.075) throw new InvalidOperationException("Invalid height input changed the last valid setting.");
                foreach (var wheelGroup in model.Levels[before.levels.SelectedItem.ToString()].Where(piece => model.Bones[piece.Bone].Name.StartsWith("wheel_", StringComparison.OrdinalIgnoreCase)).GroupBy(piece => piece.Bone))
                {
                    before.StanceModel(wheelGroup.First().Model, wheelGroup.First());
                    var matrix = before.stanceTransforms[wheelGroup.Key].Matrix;
                    if (Math.Abs(matrix.Transform(new Vector3D(1, 0, 0)).Length - 1.4) > 1e-8 || Math.Abs(matrix.Transform(new Vector3D(0, 1, 0)).Length - 1.2) > 1e-8)
                        throw new InvalidOperationException("Common wheel dimensions were not applied to every axle.");
                    var axis = matrix.Transform(new Vector3D(0, 0, 1));
                    double angle = Math.Atan2(axis.X, axis.Z) * 180 / Math.PI;
                    var wheelBounds = before.stanceWheelBounds[wheelGroup.Key]; double side = wheelBounds.X + wheelBounds.SizeX / 2 < model.Center.X ? -1 : 1;
                    double expected = (Vehicle.FrontWheel(model.Bones[wheelGroup.Key].Name) ? -5.5 : 2.25) * side;
                    if (Math.Abs(angle - expected) > 1e-8) throw new InvalidOperationException("Camber from one axle leaked to another axle.");
                }
                lines.Add("Suspension input: all seven fields committed on focus loss, shared height/diameter/width, independent axle camber/offset, comma/dot decimals and invalid-value preservation passed.");

                string sentinelKey = StancePresetModelKey(@"C:\Pack A\stream\SENTINEL5.yft"), astronKey = StancePresetModelKey(@"C:\Pack A\astron.yft");
                if (sentinelKey != "sentinel5" || sentinelKey != StancePresetModelKey(@"D:\Another pack\sentinel5_hi.yft") || sentinelKey == astronKey || StancePresetModelKey(null) != "") throw new InvalidOperationException("Suspension preset identity must depend only on the case-insensitive base model name.");
                var library = new XDocument(new XElement("presets")); var sentinelSetup = before.CaptureStanceSettings();
                var astronSetup = new XElement(sentinelSetup); astronSetup.SetAttributeValue("height", -0.15);
                StoreModelStancePreset(library, sentinelKey, "Low", sentinelSetup); StoreModelStancePreset(library, astronKey, "Low", astronSetup);
                var replacement = new XElement(sentinelSetup); replacement.SetAttributeValue("height", 0.05);
                StoreModelStancePreset(library, "SENTINEL5", "LOW", replacement);
                if (ModelStancePresets(library, sentinelKey).Count() != 1 || (double)ModelStancePresets(library, sentinelKey).Single().Element("stance").Attribute("height") != 0.05 ||
                    (double)ModelStancePresets(library, astronKey).Single().Element("stance").Attribute("height") != -0.15) throw new InvalidOperationException("Replacing a model preset changed a different model or created a case duplicate.");
                RemoveModelStancePreset(library, sentinelKey, "low");
                if (ModelStancePresets(library, sentinelKey).Any() || ModelStancePresets(library, astronKey).Count() != 1) throw new InvalidOperationException("Deleting a model preset affected another model.");
                StoreModelStancePreset(library, sentinelKey, "Low", replacement);
                library.Root.Add(new XElement("preset", new XAttribute("name", "Low"), new XElement(astronSetup)), new XElement("preset", new XAttribute("name", "Previous"), new XElement(sentinelSetup)));
                if (ModelStancePresets(library, sentinelKey).Any(item => (string)item.Attribute("name") == "Previous") || ImportLegacyStancePresets(library, sentinelKey) != 1 ||
                    ImportLegacyStancePresets(library, sentinelKey) != 0 || library.Root.Elements("preset").Count() != 2 || ModelStancePresets(library, astronKey).Count() != 1 ||
                    (double)ModelStancePresets(library, sentinelKey).First(item => (string)item.Attribute("name") == "Low").Element("stance").Attribute("height") != 0.05)
                    throw new InvalidOperationException("Legacy import exposed global presets automatically, overwrote current data or removed originals.");
                string libraryPath = Path.Combine(Path.GetTempPath(), "evs-model-presets-" + Guid.NewGuid().ToString("N") + ".xml");
                try
                {
                    library.Save(libraryPath); XDocument reloaded;
                    using (var reader = System.Xml.XmlReader.Create(libraryPath, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit })) reloaded = XDocument.Load(reader);
                    if (ModelStancePresets(reloaded, StancePresetModelKey(@"E:\RPF export\sentinel5.yft")).Count() != 2 || ModelStancePresets(reloaded, astronKey).Count() != 1 || ModelStancePresets(reloaded, "").Any())
                        throw new InvalidOperationException("Stored model presets did not survive XML reload or leaked into an unrelated model.");
                }
                finally { File.Delete(libraryPath); }
                lines.Add("Model presets: shared by matching model name across packs/case/hi LOD, isolated between models, scoped replace/delete, persistent XML and non-destructive legacy import passed.");

                var occupied = new HashSet<uint> { PlateStyle.Hash("EVS_TEST_0001") };
                var generated = LabelAllocator.Generate("evs_test", 12, occupied);
                var second = LabelAllocator.Generate("EVS_TEST", 12, occupied);
                if (generated.Any(label => label.Key == "EVS_TEST_0001") || generated.Concat(second).Select(label => label.Hash).Distinct().Count() != 24)
                    throw new InvalidOperationException("Generated labels collided by case or hash.");
                var gxt = new Gxt2File { EntryCount = (uint)generated.Length, TextEntries = generated.OrderBy(label => label.Hash).Select(label => new Gxt2Entry { Hash = label.Hash, Text = "Name " + label.Key }).ToArray() };
                var restored = new Gxt2File(); restored.Load(gxt.Save(), null);
                if (restored.TextEntries.Length != 12 || restored.TextEntries.Any(entry => entry.Text != "Name " + generated.First(label => label.Hash == entry.Hash).Key)) throw new InvalidOperationException("Generated GXT2 text table did not round-trip.");
                if (game != null)
                {
                    var index = game.ReadLabelHashIndex();
                    if (!index.Hashes.Contains(PlateStyle.Hash("LAMPADA")) || index.Files == 0) throw new InvalidOperationException("Installed game text hashes were not indexed.");
                    var test = LabelAllocator.Generate("EVS_TEST", 50, new HashSet<uint>(index.Hashes));
                    if (test.Any(label => index.Hashes.Contains(label.Hash))) throw new InvalidOperationException("A generated key collided with the game.");
                    lines.Add("Game label index: " + index.Hashes.Count + " occupied hashes, " + index.Files + " files checked, " + index.Skipped + " unreadable.");
                    var fixture = Path.Combine(Path.GetTempPath(), "EgorikaModWheel-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(fixture); before.previewFolders.Add(fixture);
                    var sourceWheel = game.ReadWheels().First(row => row.CategoryIndex == 0 && !row.Rear);
                    var sharedTexture = game.ForVehicle("adder").Where(dictionary => dictionary != null && dictionary.Dict != null).SelectMany(dictionary => dictionary.Dict.Values).First();
                    var textureDictionary = new TextureDictionary(); textureDictionary.BuildFromTextureList(new List<Texture> { sharedTexture });
                    var baked = new YtdFile(); baked.Load(new YtdFile { TextureDict = textureDictionary }.Save());
                    if (baked.TextureDict == null || baked.TextureDict.Dict == null || !baked.TextureDict.Dict.ContainsKey(sharedTexture.NameHash)) throw new InvalidOperationException("Shared mod-wheel textures could not be embedded in YTD.");
                    string exported = game.ExportWheel(sourceWheel.WheelName, fixture), custom = Path.Combine(fixture, "custom_rim.ydr"); File.Copy(exported, custom);
                    var definition = LooseWheel(custom); definition.CategoryIndex = 0; definition.ModShopLabel = "EVS_MOD_RIM";
                    WheelCatalog.Export(new[] { definition }).Save(Path.Combine(fixture, "carcols.meta"));
                    File.WriteAllBytes(Path.Combine(fixture, "labels.gxt2"), new Gxt2File { EntryCount = 1, TextEntries = new[] { new Gxt2Entry { Hash = PlateStyle.Hash("EVS_MOD_RIM"), Text = "Custom bright rim" } } }.Save());
                    File.WriteAllText(Path.Combine(fixture, "client.lua"), "AddTextEntry('EVS_LUA_RIM', 'Lua wheel name')");
                    var definitions = WheelCatalog.FromFolder(fixture); var lua = definition.Copy(); lua.ModShopLabel = "EVS_LUA_RIM"; definitions.Add(lua);
                    Dictionary<string, string> titles = null;
                    CompleteProjectCheck(async () => titles = await before.ReadWheelTitles(definitions));
                    if (titles["EVS_MOD_RIM"] != "Custom bright rim" || titles["EVS_LUA_RIM"] != "Lua wheel name") throw new InvalidOperationException("Custom GXT2/Lua wheel names were not resolved.");
                    CompleteProjectCheck(() => before.PreviewWheel(definitions.First(row => row.WheelName == "custom_rim"), 0, false));
                    if (before.wheelFits.Count != 2 || before.wheelFits.Values.Any(fit => fit.Name != "custom_rim")) throw new InvalidOperationException("A custom loose wheel did not preview on both axles.");
                    lines.Add("Mod wheels: loose renamed YDR, custom carcols, GXT2/Lua in-game titles and immediate preview on both axles passed.");
                }
                lines.Add("Labels: case-insensitive JOAAT collision avoidance, batch uniqueness and GXT2 export/reload passed.");
                var loose = LooseWheel(Path.Combine(Path.GetTempPath(), "same-rim.ydr"));
                var frontImport = PrepareImportedWheel(loose, 6, true, 1); var rearImport = PrepareImportedWheel(loose, 6, true, 2);
                if (frontImport.OriginKey == rearImport.OriginKey || frontImport.Rear || !rearImport.Rear || frontImport.CategoryIndex != 6 || rearImport.CategoryIndex != 6)
                    throw new InvalidOperationException("Importing a shared motorcycle rim for both axles overwrote a definition.");
            }
            finally { before.Close(); after.Close(); }
        }
    }
}
