using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Diagnostics;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckWorkflowRefinements(Viewer view, Vehicle model, List<string> lines)
        {
            CheckMaterialRegressions(lines);
            CheckGameConnection(lines);
            var data = new VehicleMetadata("sentinel5", null, new XElement("Lights", VehicleMetadata.DefaultLight(0)));
            data.AddVariationRow("colors"); data.AddVariationRow("plateProbabilities"); data.AddVariationRow("plateProbabilities");
            var names = data.Variation.Descendants("Probabilities").Elements("Item").Select(item => (string)item.Element("Name")).ToArray();
            if (names.Length != 2 || names.Distinct().Count() != 2) throw new InvalidOperationException("Adding a plate type created a duplicate.");
            var plateName = data.Fields(false, "plateProbabilities").First(field => field.Node.Name == "Name"); bool rejected = false;
            try { plateName.Value = names[1]; } catch (ArgumentException) { rejected = true; }
            if (!rejected || plateName.Value != names[0]) throw new InvalidOperationException("Renaming a plate type allowed a duplicate.");
            rejected = false; try { data.AddListItem(plateName); } catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("A keyed metadata row could still be cloned.");
            var duplicate = new XElement(data.Variation.Descendants("Probabilities").Elements("Item").First()); data.Variation.Descendants("Probabilities").Single().Add(duplicate);
            if (!MetadataConflicts.Check(data, null, null, null).Any(issue => issue.Error && issue.Location.Contains("plateProbabilities"))) throw new InvalidOperationException("Imported duplicate plate rows were not reported.");
            duplicate.Remove();
            data.Light.Element("headLight").Element("innerConeAngle").SetAttributeValue("value", "90");
            if (!MetadataConflicts.Check(data, null, null, null).Any(issue => issue.Error && issue.Light)) throw new InvalidOperationException("Conflicting light cone angles were not reported.");
            data.Light.Element("headLight").Element("innerConeAngle").SetAttributeValue("value", "20");
            if (data.Fields(true, "All").Any(field => String.IsNullOrWhiteSpace(field.Description))) throw new InvalidOperationException("A light row has no tooltip.");
            rejected = false; try { data.Fields(true, "headLightCorona").First(field => field.Node.Name == "numCoronas").Value = "1.5"; } catch (ArgumentException) { rejected = true; }
            uint parsedLightColor;
            if (!rejected || !VehicleMetadata.TryLightColor("16777215", out parsedLightColor) || parsedLightColor != 16777215) throw new InvalidOperationException("Byte validation or decimal colors in preserved metadata are incorrect.");
            var game = new MetadataGameIndex(); game.Kits[606] = new Dictionary<uint, string> { { MetadataConflicts.Hash("other_modkit"), "other_modkit" } }; game.KitNames.Add(MetadataConflicts.Hash("other_modkit")); game.LightUsers[0] = new HashSet<string> { "other", "sentinel5" }; game.LightIds.Add(0);
            var cols = new XDocument(new XElement("CVehicleModelInfoVarGlobal", new XElement("Kits", new XElement("Item", new XElement("kitName", "606_sentinel5_modkit"), VehicleMetadata.Value("id", 606)))));
            var conflicts = MetadataConflicts.Check(data, cols, "606_sentinel5_modkit", null, game);
            if (!conflicts.Any(issue => issue.Location == "Kits/id 606") || conflicts.Any(issue => issue.Location == "lightSettings 0")) throw new InvalidOperationException("Kit collisions must be reported, but sharing a valid light ID must not be a conflict.");
            data.Lights.Add(new XElement(data.Light));
            if (!MetadataConflicts.Check(data, null, null, null, game).Any(issue => issue.Error && issue.Location == "Lights/id 0")) throw new InvalidOperationException("Duplicate light definitions within the same file were not reported.");
            data.Lights.Elements("Item").Last().Remove();
            var report = CreateMetadataConflictGrid(); report.Resources.MergedDictionaries.Add(view.Resources);
            string longMessage = String.Join(" ", Enumerable.Repeat("An installed-game kit has a conflicting identifier; check the complete source name before export.", 4));
            report.ItemsSource = new[] { new MetadataIssue { Location = "example_vehicle_with_a_long_name/colors", Message = longMessage } };
            double wideHeight = 0;
            var reportHost = new Window { Content = report, Width = 1000, Height = 400, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                reportHost.Show();
                foreach (int width in new[] { 1000, 500 })
                {
                    reportHost.Width = width;
                    CompleteProjectCheck(async () => { await Task.Delay(40); }); report.UpdateLayout();
                    var description = VisualDescendants(report).OfType<TextBlock>().FirstOrDefault(text => text.Text == longMessage);
                    if (description == null) throw new InvalidOperationException("Conflict report description did not generate its visual row.");
                    if (description.ActualHeight < 30 || description.TextWrapping != TextWrapping.Wrap || !Object.Equals(description.ToolTip, longMessage)) throw new InvalidOperationException("Conflict descriptions are clipped or lack the full tooltip.");
                    if (width == 1000) wideHeight = description.ActualHeight;
                    else if (description.ActualHeight <= wideHeight) throw new InvalidOperationException("Conflict rows do not grow when the report is narrowed.");
                }
                reportHost.Content = null;
                if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") != "1") RenderWorkflowPanel(report, view, "workflow-conflicts.png", 500, 400);
            }
            finally { reportHost.Close(); }
            lines.Add("Conflict report: wrapped descriptions and locations, auto-height rows at 500/1000 px, full-text tooltips, shared light references allowed, duplicate definitions still rejected.");

            view.vehicle = model; view.currentNormal = "sentinel5.yft"; view.vehicleMetadata = data; view.metadataVehicle = model; data.Changed = view.MetadataEdited;
            var cards = view.CreateVariationsCards(); cards.Resources.MergedDictionaries.Add(view.Resources); cards.Measure(new Size(900, 600)); cards.Arrange(new Rect(0, 0, 900, 600)); cards.UpdateLayout();
            var input = VisualDescendants(cards).OfType<TextBox>().First(box => box.GetBindingExpression(TextBox.TextProperty) != null && box.GetBindingExpression(TextBox.TextProperty).DataItem is CombinationColor);
            input.Text = "112"; CompleteProjectCheck(async () => { await Task.Delay(70); });
            var expected = view.palette.First(row => row[0] == "112");
            if (!data.Variation.Element("colors").Element("Item").Element("indices").Value.StartsWith("112 ") || view.paintFields[1].Text != PaletteValue(expected)) throw new InvalidOperationException("Typing a color ID did not update the vehicle immediately.");
            if (VisualDescendants(cards).OfType<Border>().Count(border => border.Cursor == Cursors.Hand) != 6) throw new InvalidOperationException("Color swatches are not interactive.");
            var cell = (CombinationColor)input.GetBindingExpression(TextBox.TextProperty).DataItem; TextBox search;
            var palette = view.CreateVariationPalette(cell, input, () => { }, out search);
            search.Text = "Metallic Black"; var colorList = VisualDescendants(palette).OfType<ListBox>().FirstOrDefault();
            // Logical children exist before a disconnected control gets its visual template.
            if (colorList == null) colorList = ((DockPanel)palette).Children.OfType<ListBox>().Single();
            if (colorList.Items.Count == 0) { search.Text = "Black"; }
            if (colorList.Items.Count == 0) throw new InvalidOperationException("Color-name filtering returned no palette entries.");
            colorList.SelectedIndex = 0; string id = (string)((ListBoxItem)colorList.SelectedItem).Tag;
            if (cell.Value != id) throw new InvalidOperationException("Selecting a palette entry did not update the color ID.");
            search.Text = "111"; if (cell.Value != "111") throw new InvalidOperationException("Typing an ID in the palette did not update the color.");
            search.Clear();
            var clickableSwatch = VisualDescendants(cards).OfType<Border>().First(border => border.Cursor == Cursors.Hand);
            clickableSwatch.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            if (view.variationPalette != null && view.variationPalette.IsOpen) throw new InvalidOperationException("Color palette opened before releasing the mouse.");
            clickableSwatch.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            if (view.variationPalette == null || !view.variationPalette.IsOpen) throw new InvalidOperationException("A simple released click did not open the color palette.");
            view.variationPalette.IsOpen = false;
            if (EditorGroups.Length != 4 || EditorGroups.SelectMany(group => group).Distinct().Count() != AreaKinds.Length || EditorGroups.SelectMany(group => group).Any(kind => !AreaKinds.Contains(kind))) throw new InvalidOperationException("Editor categories lost an editor or duplicated it.");
            var uv = view.CreateUvPreview(); uv.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)); uv.Measure(new Size(400, 300)); uv.Arrange(new Rect(0, 0, 400, 300));
            if (!VisualDescendants(uv).OfType<UvCanvas>().Any(canvas => canvas.Meshes.Length > 0)) throw new InvalidOperationException("UV preview did not load UV geometry."); uv.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            var uvCanvas = VisualDescendants(uv).OfType<UvCanvas>().Single();
            var uvChannel = VisualDescendants(uv).OfType<ComboBox>().First(box => box.Items.Count == 3 && Object.Equals(box.Items[1], "UV1"));
            uvChannel.SelectedIndex = 2;
            if (uvCanvas.Meshes.Length != model.Levels[(string)view.levels.SelectedItem].Count(piece => piece.TemplateUv >= 0 && piece.Uv2 != null)) throw new InvalidOperationException("Livery UV2 did not include all eligible paint sections with a second source channel.");
            if (uvCanvas.Meshes.Length == 0) throw new InvalidOperationException("Source model UV2 was discarded.");
            var materialFilter = VisualDescendants(uv).OfType<UvMultiPicker>().First(box => Object.Equals(box.ToolTip, "Material") || Object.Equals(box.ToolTip, "Материал"));
            materialFilter.Choices.UnselectAll();
            var selectedMaterials = materialFilter.Choices.Items.Cast<UvChoice>().Take(2).ToArray();
            foreach (var item in selectedMaterials) materialFilter.Choices.SelectedItems.Add(item);
            if (uvCanvas.Meshes.Length != model.Levels[(string)view.levels.SelectedItem].Count(piece => piece.TemplateUv >= 0 && selectedMaterials.Any(item => item.Key == piece.MaterialName) && piece.Uv2 != null)) throw new InvalidOperationException("UV multiple-material filtering leaked or lost a material.");
            var meshFilter = VisualDescendants(uv).OfType<UvMultiPicker>().First(box => box != materialFilter);
            var sourcePieces = model.Levels[(string)view.levels.SelectedItem].Where(piece => piece.TemplateUv >= 0 && (piece.Uv1 != null || piece.Uv2 != null)).ToArray();
            if (meshFilter.Choices.Items.Count != sourcePieces.Select(piece => piece.Bone).Distinct().Count()) throw new InvalidOperationException("Livery mesh selector repeats sections instead of grouping whole objects.");
            var matchingMeshes = meshFilter.Choices.Items.Cast<UvChoice>().Where(item => sourcePieces.Any(piece => piece.Bone == Int32.Parse(item.Key) && selectedMaterials.Any(material => material.Key == piece.MaterialName) && piece.Uv2 != null)).Take(2).ToArray();
            meshFilter.Choices.UnselectAll(); foreach (var item in matchingMeshes) meshFilter.Choices.SelectedItems.Add(item);
            if (uvCanvas.Meshes.Length != sourcePieces.Count(piece => matchingMeshes.Any(item => Int32.Parse(item.Key) == piece.Bone) && selectedMaterials.Any(item => item.Key == piece.MaterialName) && piece.Uv2 != null)) throw new InvalidOperationException("UV grouped-object/material selection dropped sections or leaked another object.");
            string filteredFolder = Path.Combine(StudioPaths.Root, "settings", "test-profile"); Directory.CreateDirectory(filteredFolder);
            string filteredSvg = Path.Combine(filteredFolder, "uv-multi-selection.svg"); uvCanvas.Export(filteredSvg, 512, false);
            var pathData = (string)XDocument.Load(filteredSvg).Descendants().First(node => node.Name.LocalName == "path").Attribute("d");
            if (System.Text.RegularExpressions.Regex.Matches(pathData, "M").Count != uvCanvas.Meshes.Sum(mesh => mesh.TriangleIndices.Count / 3)) throw new InvalidOperationException("UV export does not match multi-selection preview.");
            materialFilter.Choices.UnselectAll(); if (uvCanvas.Meshes.Length != 0) throw new InvalidOperationException("Empty UV selection unexpectedly includes all materials.");
            materialFilter.Choices.SelectAll(); meshFilter.Choices.SelectAll(); uvChannel.SelectedIndex = 0;
            CheckUvTemplateExport(lines);
            CheckXmlNavigation(view, lines);
            CheckPaintFinishes(view, data, input, cell, lines);
            CheckWheelPackCards(view, model, lines);
            CheckTuningOrder(lines);
            CheckDragFeedback(view, lines);
            CheckWheelPackFeatures(view, lines);
            CheckWheelMaterialRendering(lines);
            var savedWheelLibrary = view.wheelLibrary;
            view.wheelLibrary = Enumerable.Range(0, 4).Select(index => new WheelRow { CategoryIndex = 0, WheelName = "workflow_rim_" + index, ModShopLabel = "Workflow rim", SourceName = "memory" }).ToList();
            try
            {
                var browser = new DockPanel();
                CompleteProjectCheck(async () => { view.PopulateWheelBrowser(browser, () => true, true); for (int wait = 0; wait < 50 && !browser.Children.OfType<ListBox>().Any(); wait++) await Task.Delay(20); });
                var wheelList = browser.Children.OfType<ListBox>().Single();
                if (wheelList.Items.Count != 4 || !Double.IsPositiveInfinity(wheelList.MaxHeight)) throw new InvalidOperationException("Embedded wheels did not populate a catalog filling the editor area.");
                browser.Measure(new Size(450, 360)); browser.Arrange(new Rect(0, 0, 450, 360)); browser.UpdateLayout();
                if (VisualDescendants(browser).OfType<TextBlock>().Any(label => label.Text == "Choose wheels…" || label.Text == "Reset wheels")) throw new InvalidOperationException("Embedded wheel browser retained the duplicate chooser/reset actions.");
                foreach (int width in new[] { 310, 470, 750 })
                {
                    browser.Measure(new Size(width, 480)); browser.Arrange(new Rect(0, 0, width, 480)); browser.UpdateLayout();
                    var a = ((ListBoxItem)wheelList.Items[0]).TranslatePoint(new Point(), browser); var b = ((ListBoxItem)wheelList.Items[1]).TranslatePoint(new Point(), browser); var c = ((ListBoxItem)wheelList.Items[2]).TranslatePoint(new Point(), browser);
                    if (Math.Abs(a.Y - b.Y) > 0.1 || b.X <= a.X || c.Y <= a.Y || Math.Abs(a.X - c.X) > 0.1) throw new InvalidOperationException("Wheel catalog does not retain exactly two columns on resize.");
                }
                lines.Add("Embedded wheels: direct catalog, exactly two columns at 310/470/750 px, available height and a single stock/reset action passed.");
                view.WindowState = WindowState.Normal; view.Left = -20000; view.Top = -20000; view.ShowInTaskbar = false; view.ShowActivated = false;
                CompleteProjectCheck(async () => { view.Show(); view.ShowWheelPicker(); for (int wait = 0; wait < 50 && !VisualDescendants(view.wheelPicker.Child).OfType<ListBox>().Any(); wait++) await Task.Delay(20); });
                var importButton = VisualDescendants(view.wheelPicker.Child).OfType<Button>().FirstOrDefault(button => Object.Equals(button.ToolTip, "Import wheels…"));
                if (importButton == null) throw new InvalidOperationException("Wheel import button did not populate its popup.");
                view.WheelImportMenu(importButton, 0, false, 0);
                var importMenu = view.wheelImportMenu;
                if (!importMenu.IsOpen || view.wheelPicker == null || !view.wheelPicker.IsOpen) throw new InvalidOperationException("Wheel import closed immediately when opening.");
                CompleteProjectCheck(async () => { await Task.Delay(450); });
                view.CheckWheelPickerLeave(); view.DeactivateWheelPicker();
                if (!importMenu.IsOpen || view.wheelPicker == null || !view.wheelPicker.IsOpen || importMenu.Items.Count != 4) throw new InvalidOperationException("The import submenu closed with its parent on pointer leave or focus change: menu=" + importMenu.IsOpen + ", picker=" + (view.wheelPicker != null && view.wheelPicker.IsOpen));
                view.CloseWheelPicker();
                var previousWorkspace = view.activeWorkspace;
                CompleteProjectCheck(async () => { view.ShowWheelPackEditor(); await Task.Delay(80); });
                if (view.activeWorkspace.Role != "wheelPacks" || !view.panes.Select(pane => pane.Kind).SequenceEqual(new[] { "wheelEditor", "wheelXml" })) throw new InvalidOperationException("The pack workspace did not open its two editor/meta panes.");
                var packWorkspace = view.activeWorkspace; view.ShowWheelPackEditor();
                if (view.activeWorkspace != packWorkspace) throw new InvalidOperationException("Opening the pack editor again created a duplicate workspace.");
                view.SwitchWorkspace(previousWorkspace);
                view.Hide();
                if (importMenu.IsOpen || view.wheelPicker != null && view.wheelPicker.IsOpen) throw new InvalidOperationException("Closing the wheel picker left an orphan import menu.");
                lines.Add("Wheel import: nested menu remains available past the hover timeout and focus change; explicit close dismisses both popup levels.");
                lines.Add("Pack editor: fourth workspace, exactly two panes, editor/meta preview, reused workspace and return to previous layout passed.");
            }
            finally { view.wheelLibrary = savedWheelLibrary; }
            var selector = view.CreateEditorSelector(view.panes[0], () => { });
            if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") != "1")
            {
                RenderWorkflowPanel(palette, view, "workflow-palette.png", 310, 330);
                RenderWorkflowPanel(selector, view, "workflow-editors.png", 790, 150);
                var watch = Stopwatch.StartNew(); RenderWorkflowPanel(uv, view, "workflow-uv.png", 600, 420); watch.Stop(); lines.Add("UV full-mesh preview raster: " + watch.ElapsedMilliseconds + " ms.");
                uvChannel.SelectedIndex = 2;
                var liveryPiece = model.Levels[(string)view.levels.SelectedItem].FirstOrDefault(piece => piece.LiveryMesh != null);
                if (liveryPiece != null) { materialFilter.Choices.UnselectAll(); materialFilter.Choices.SelectedItems.Add(materialFilter.Choices.Items.Cast<UvChoice>().First(item => item.Key == liveryPiece.MaterialName)); }
                RenderWorkflowPanel(uv, view, "workflow-uv2.png", 700, 500);
            }
            CheckObjectTreeIndent(view);
            CheckInteractionChanges(view, model, lines);
            view.ResetMetadataSession();
            lines.Add("Workflow: live color-ID preview, clickable swatches, unique plate rows, conflict reports, per-light tooltips, four editor groups/UV view, stable tree indentation passed.");
        }

        static void CheckObjectTreeIndent(Viewer owner)
        {
            var tree = new TreeView { Width = 330, Height = 250, HorizontalContentAlignment = HorizontalAlignment.Stretch }; tree.Resources.MergedDictionaries.Add(owner.Resources); ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);
            Func<string, TreeViewItem> node = text => new TreeViewItem { Header = new CheckBox { Content = text, Style = StudioTheme.ObjectVisibilityStyle() }, Style = StudioTheme.ObjectRowStyle() };
            TreeViewItem chassis = node("chassis"), body = node("bodyshell"), door = node("door_dside_f"), child = node(new string('x', 120)); door.Items.Add(child); chassis.Items.Add(body); chassis.Items.Add(door); tree.Items.Add(chassis); chassis.IsExpanded = true;
            Action arrange = () => { tree.Measure(new Size(330, 250)); tree.Arrange(new Rect(0, 0, 330, 250)); tree.UpdateLayout(); };
            Func<TreeViewItem, double> left = item => ((CheckBox)item.Header).TranslatePoint(new Point(), tree).X;
            arrange(); double x = left(body); door.IsExpanded = true; arrange();
            if (Math.Abs(x - left(body)) > 0.1 || Math.Abs(left(body) - left(door)) > 0.1 || left(body) <= left(chassis) || left(child) <= left(door)) throw new InvalidOperationException("Expanding a tree node shifted its siblings or reversed indentation.");
            door.IsExpanded = false; arrange(); if (Math.Abs(x - left(body)) > 0.1) throw new InvalidOperationException("Collapsing a tree node changed sibling alignment.");
        }

        static void CheckXmlNavigation(Viewer view, List<string> lines)
        {
            string previous = view.xmlPreview.Text; var part = view.selectedTuningPart;
            try
            {
                view.xmlPreview.Text = "<visibleMods>" + Environment.NewLine + "        <Item>" + Environment.NewLine + "          <modelName>crash_repro</modelName>" + Environment.NewLine + "        </Item>" + Environment.NewLine + "</visibleMods>";
                view.selectedTuningPart = new TuningEditor.Part { Model = "crash_repro" };
                // Exact WER call path, with the XML editor disconnected and not laid out.
                view.SelectTuningXml();
                if (!view.xmlPreview.SelectedText.Contains("crash_repro")) throw new InvalidOperationException("Hidden tuning XML lost its selection.");
                view.FindXml("crash_repro", false);
            }
            finally { view.xmlPreview.Text = previous; view.selectedTuningPart = part; }
            var text = new TextBox { Text = String.Join(Environment.NewLine, Enumerable.Range(0, 1200).Select(index => "<Item>line " + index + "</Item>")), AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            int start = text.Text.IndexOf("<Item>line 1100", StringComparison.Ordinal); SelectXmlRange(text, start, 20);
            var window = new Window { Content = text, Width = 350, Height = 180, Left = -30000, Top = -30000, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow };
            try
            {
                window.Show(); text.Visibility = Visibility.Visible;
                CompleteProjectCheck(async () => { await text.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); });
                if (text.GetFirstVisibleLineIndex() < 1000 || text.SelectionStart != start) throw new InvalidOperationException("Hidden XML did not scroll to its retained selection after becoming visible.");
                text.Visibility = Visibility.Collapsed; for (int i = 0; i < 100; i++) SelectXmlRange(text, start + i, 1);
                text.Visibility = Visibility.Visible; CompleteProjectCheck(async () => { await text.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); });
                if (text.SelectionStart != start + 99) throw new InvalidOperationException("Coalesced XML navigation lost the final selection.");
            }
            finally { window.Close(); }
            lines.Add("Crash regression: exact SelectTuningXml path on an unlaid-out editor, hidden preview reopening, retained selection, deferred scroll and 100 rapid selections passed.");
        }

        static void CheckPaintFinishes(Viewer view, VehicleMetadata data, TextBox input, CombinationColor cell, List<string> lines)
        {
            CheckPaintShaderDetection(lines);
            var expected = new Dictionary<string, PaintFinish> { { "0", PaintFinish.Classic }, { "12", PaintFinish.Matte }, { "21", PaintFinish.Worn }, { "117", PaintFinish.Metal }, { "120", PaintFinish.Chrome }, { "159", PaintFinish.Metal } };
            foreach (var pair in expected) if (PaintFinishes.ForPalette(view.palette.First(row => row[0] == pair.Key)) != pair.Value) throw new InvalidOperationException("Wrong GTA paint finish for ID " + pair.Key);
            TextBox search; var palette = (DockPanel)view.CreateVariationPalette(cell, input, () => { }, out search);
            var choice = palette.Children.OfType<ComboBox>().Single(); var list = palette.Children.OfType<ListBox>().Single(); string original = cell.Value;
            choice.SelectedIndex = (int)PaintFinish.Matte + 1;
            if (cell.Value != original || list.Items.Count == 0 || list.Items.OfType<ListBoxItem>().Any(item => PaintFinishes.ForPalette(view.palette.First(row => row[0] == (string)item.Tag)) != PaintFinish.Matte)) throw new InvalidOperationException("Finish filtering altered the color ID or included another finish.");
            list.SelectedItem = list.Items.OfType<ListBoxItem>().First(item => (string)item.Tag == "12");
            CompleteProjectCheck(async () => { await Task.Delay(60); });
            if (cell.Value != "12" || view.ChannelFinish(1) != PaintFinish.Matte) throw new InvalidOperationException("Selecting matte color ID did not propagate its finish to the vehicle.");
            cell.Value = original; CompleteProjectCheck(async () => { await Task.Delay(60); });
            var values = view.paintFields.ToDictionary(pair => pair.Key, pair => pair.Value.Text); var finishes = new Dictionary<int, PaintFinish>(view.paintFinishes); int mode = view.renderMode.SelectedIndex; double time = view.clock.Value, reflect = view.reflect.Value;
            try
            {
                view.renderMode.SelectedIndex = 3; view.clock.Value = 780; view.reflect.Value = 1;
                var variationBefore = new XElement(data.Variation);
                view.paintFields[1].Text = "#284C72";
                PaintFinish secondaryBefore = view.ChannelFinish(2);
                var finishButton = view.paintFinishButtons[1]; finishButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var finishMenu = finishButton.ContextMenu; finishMenu.IsOpen = false;
                if (finishMenu.Items.Count != 5 || view.paintFinishButtons.Count != 2 || !view.paintFinishButtons.ContainsKey(2)) throw new InvalidOperationException("Paint-finish controls do not match the surface channels.");
                foreach (PaintFinish finish in new[] { PaintFinish.Matte, PaintFinish.Chrome, PaintFinish.Classic })
                {
                    ((MenuItem)finishMenu.Items[(int)finish]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    if (view.paintFields[1].Text != "#284C72" || view.ChannelFinish(1) != finish || view.ChannelFinish(2) != secondaryBefore || !XNode.DeepEquals(variationBefore, data.Variation)) throw new InvalidOperationException("Top RGB material selection altered RGB, another channel or carvariations.");
                }
                view.SetPreviewFinish(1, PaintFinish.Metal); view.ApplyRgbSample(1, view.palette.First(row => row[0] == "12")); view.ApplyPaint();
                if (view.ChannelFinish(1) != PaintFinish.Matte || view.paintFields[1].Text != view.palette.First(row => row[0] == "12")[2] || !XNode.DeepEquals(variationBefore, data.Variation)) throw new InvalidOperationException("Picking an ID sample did not apply its associated finish or edited lower meta IDs.");
                lines.Add("Top RGB controls: primary/secondary material menus only, preserved RGB across Matte/Chrome/Classic, ID sample color/finish pairing, channel isolation and unchanged carvariations passed.");
                var source = view.vehicle.Levels[(string)view.levels.SelectedItem].First(piece => piece.PaintLayer == 1 && piece.SupportsPaintFinish);
                foreach (PaintFinish finish in Enum.GetValues(typeof(PaintFinish)))
                {
                    view.paintFields[1].Text = view.paintFields[2].Text = "#9FA5AF"; view.paintFinishes[1] = view.paintFinishes[2] = finish; view.ApplyPaint();
                    var material = view.vehicle.Preview(source, true).Material; var group = material as System.Windows.Media.Media3D.MaterialGroup;
                    var highlights = group == null ? new System.Windows.Media.Media3D.SpecularMaterial[0] : group.Children.OfType<System.Windows.Media.Media3D.SpecularMaterial>().ToArray();
                    if (finish == PaintFinish.Matte && highlights.Length != 0 || finish != PaintFinish.Matte && highlights.Length == 0) throw new InvalidOperationException("Paint finish did not change specular behavior: " + finish);
                    if (finish == PaintFinish.Worn && highlights.Max(item => item.SpecularPower) != 8 || finish == PaintFinish.Metal && highlights.Max(item => item.SpecularPower) != 72 || finish == PaintFinish.Chrome && highlights.Max(item => item.SpecularPower) < 80) throw new InvalidOperationException("Wrong material response: " + finish);
                    if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") != "1") RenderPreviewCheck(view, Path.Combine(StudioPaths.Root, "paint-finish-" + finish + ".png"));
                }
                var shared = new System.Windows.Media.Media3D.GeometryModel3D(source.Model.Geometry, new System.Windows.Media.Media3D.DiffuseMaterial(Brushes.White));
                var a = new Vehicle.Piece { Model = shared, PaintLayer = 1, SupportsPaintFinish = true }; var b = new Vehicle.Piece { Model = shared, PaintLayer = 2, SupportsPaintFinish = true };
                view.vehicle.SetPaint(1, Colors.Red, false, PaintFinish.Matte); view.vehicle.SetPaint(2, Colors.Blue, false, PaintFinish.Classic);
                if (view.vehicle.Preview(a).Material is System.Windows.Media.Media3D.MaterialGroup || !(view.vehicle.Preview(b).Material is System.Windows.Media.Media3D.MaterialGroup)) throw new InvalidOperationException("Shared mesh material cache mixed paint layers or finishes.");
                var unsupported = new Vehicle.Piece { Model = shared, PaintLayer = 1 };
                foreach (PaintFinish finish in new[] { PaintFinish.Matte, PaintFinish.Chrome, PaintFinish.Metal })
                {
                    view.vehicle.SetPaint(1, Colors.Red, false, finish);
                    var unchanged = (System.Windows.Media.Media3D.MaterialGroup)view.vehicle.Preview(unsupported).Material;
                    var specs = unchanged.Children.OfType<System.Windows.Media.Media3D.SpecularMaterial>().ToArray();
                    if (!specs.Any(spec => spec.SpecularPower == 46) || specs.Any(spec => spec.SpecularPower == 8 || spec.SpecularPower == 72 || spec.SpecularPower >= 80)) throw new InvalidOperationException("Coating was applied to an incompatible material.");
                    foreach (int layer in new[] { 4, 6, 7 })
                    {
                        view.vehicle.SetPaint(layer, Colors.Red, false, finish);
                        var piece = new Vehicle.Piece { Model = shared, PaintLayer = layer, SupportsPaintFinish = true };
                        if (!(view.vehicle.Preview(piece).Material is System.Windows.Media.Media3D.DiffuseMaterial)) throw new InvalidOperationException("Wheel/interior/dashboard accepted a body coating.");
                    }
                }
                if (PaletteChannelValue(4, view.palette.First(row => row[0] == "120")) == "Chrome") throw new InvalidOperationException("A non-body color ID was converted into a chrome shader override.");
                lines.Add("Coating scope: compatible paint shaders on primary/secondary only; incompatible body surfaces and wheels/interior/dashboard keep their baseline material, with RGB preserved.");
                lines.Add("Paint: Classic/Matte/Chrome/Worn/Metal palette filters, unchanged meta IDs while browsing, immediate material preview, distinct highlights and per-layer cache isolation passed.");
            }
            finally
            {
                foreach (var pair in values) view.paintFields[pair.Key].Text = pair.Value; view.paintFinishes.Clear(); foreach (var pair in finishes) view.paintFinishes[pair.Key] = pair.Value;
                view.clock.Value = time; view.reflect.Value = reflect; view.renderMode.SelectedIndex = mode; view.ApplyPaint();
            }
        }

        static void CheckPaintShaderDetection(List<string> lines)
        {
            Func<string, string, int, string, ShaderFX> material = (program, file, layer, texture) => new ShaderFX
            {
                Name = JenkHash.GenHash(program), FileName = JenkHash.GenHash(file),
                ParametersList = new ShaderParametersBlock
                {
                    Count = 2, Hashes = new[] { (MetaName)JenkHash.GenHash("matdiffusecolor"), (MetaName)JenkHash.GenHash("diffusesampler") },
                    Parameters = new[] { new ShaderParameter { DataType = 1, Data = new SharpDX.Vector4(2, layer, layer, 0) }, new ShaderParameter { DataType = 0, Data = new TextureBase { Name = texture } } }
                }
            };
            foreach (string program in new[] { "vehicle_paint1", "vehicle_paint2", "vehicle_paint3_lvr", "vehicle_paint4_enveff", "vehicle_paint5_enveff", "vehicle_paint8", "vehicle_paint9" })
                foreach (int layer in new[] { 1, 2 })
                {
                    var shader = material(program, program + ".sps", layer, "vehicle_generic_smallspecmap");
                    if (!Vehicle.SupportsBodyCoating(shader)) throw new InvalidOperationException("A compatible paint shader was not recognized: " + program);
                    ((TextureBase)shader.ParametersList.Parameters[1].Data).Name = "modded_body_mask_custom_name";
                    if (!Vehicle.SupportsBodyCoating(shader)) throw new InvalidOperationException("Renaming a mod's paint texture disabled coating support.");
                }
            if (!Vehicle.SupportsBodyCoating(material("unknown_program_alias", "vehicle_paint1.sps", 2, "custom_diffuse"))) throw new InvalidOperationException("The shader preset/file identity was ignored.");
            if (Vehicle.SupportsBodyCoating(material("vehicle_mesh", "vehicle_mesh.sps", 1, "vehicle_generic_smallspecmap"))) throw new InvalidOperationException("A texture name incorrectly enabled coating on a non-paint shader.");
            foreach (int layer in new[] { 0, 3, 4, 6, 7 }) if (Vehicle.SupportsBodyCoating(material("vehicle_paint1", "vehicle_paint1.sps", layer, "custom_mask"))) throw new InvalidOperationException("A non-body color channel enabled a body coating.");
            var fixedColor = material("vehicle_paint1", "vehicle_paint1.sps", 1, "custom_mask"); fixedColor.ParametersList.Parameters[0].Data = SharpDX.Vector4.One;
            if (Vehicle.SupportsBodyCoating(fixedColor)) throw new InvalidOperationException("A fixed-color material was treated as primary/secondary paint.");
            lines.Add("Paint shader detection: renamed texture references, paint/livery/enveff variants, shader-file identity, fixed RGB, non-paint shaders and non-body channels passed.");
        }

        static void CheckUvTemplateExport(List<string> lines)
        {
            var mesh = new System.Windows.Media.Media3D.MeshGeometry3D { TextureCoordinates = new PointCollection { new Point(0.1, 0.1), new Point(0.9, 0.1), new Point(0.1, 0.9) }, TriangleIndices = new Int32Collection { 0, 1, 2 } };
            var canvas = new UvCanvas { Meshes = new[] { mesh }, LineWidth = 1, FillOpacity = 0.25, Ink = Colors.White, Zoom = 3, Pan = new Vector(100, 50) };
            string png = Path.Combine(StudioPaths.Root, "uv-export-check.png"), svg = Path.Combine(StudioPaths.Root, "uv-export-check.svg");
            try
            {
                canvas.Export(png, 512, false); BitmapSource bitmap;
                using (var input = File.OpenRead(png)) bitmap = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var pixels = new byte[512 * 512 * 4]; bitmap.CopyPixels(pixels, 2048, 0);
                int inside = (100 * 512 + 100) * 4 + 3, outside = (500 * 512 + 500) * 4 + 3;
                if (bitmap.PixelWidth != 512 || pixels[inside] < 60 || pixels[inside] > 66 || pixels[outside] != 0) throw new InvalidOperationException("UV PNG lost fill opacity, transparency or ignored the 0–1 tile.");
                canvas.Meshes = Enumerable.Repeat(mesh, 257).ToArray(); canvas.Export(png, 512, false); using (var input = File.OpenRead(png)) bitmap = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); bitmap.CopyPixels(pixels, 2048, 0);
                if (pixels[inside] < 60 || pixels[inside] > 66) throw new InvalidOperationException("Overlapping UVs changed the selected fill opacity.");
                canvas.Meshes = new[] { mesh };
                canvas.FillOpacity = 0; canvas.Export(png, 512, false); using (var input = File.OpenRead(png)) bitmap = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); bitmap.CopyPixels(pixels, 2048, 0);
                if (pixels[inside] != 0) throw new InvalidOperationException("Outline-only UV template still has a fill.");
                canvas.Export(svg, 2048, false); var document = XDocument.Load(svg); XNamespace ns = "http://www.w3.org/2000/svg";
                if (document.Root.Attribute("viewBox").Value != "0 0 1 1" || document.Descendants(ns + "path").Count() != 1) throw new InvalidOperationException("SVG export altered UV geometry.");
                lines.Add("UV template exports: transparent PNG, exact fill alpha, outline-only fill=0, SVG geometry, resolution and independence from viewport pan/zoom passed.");
            }
            finally { if (File.Exists(png)) File.Delete(png); if (File.Exists(svg)) File.Delete(svg); }
        }

        static void CheckDragFeedback(Viewer owner, List<string> lines)
        {
            var part = new TuningEditor.Part { Model = "youga3_hood_c" };
            var ghost = DragFeedback.CreateDragVisual(new TextBlock { Text = part.Model },part);
            if(VisualDescendants(ghost).OfType<Border>().Any() || VisualDescendants(ghost).OfType<TextBlock>().Count(text=>text.Text==part.Model)!=1 || ghost.IsHitTestVisible) throw new InvalidOperationException("Dragged part is framed, duplicated or intercepts the pointer.");
            if(Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE")!="1")RenderWorkflowPanel(ghost,owner,"drag-ghost-borderless.png",280,64);
            var target = new Border { Height = 58, Margin = new Thickness(10, 65, 10, 65), Background = StudioTheme.Header, Child = new TextBlock { Text = "part_b   ·   VMT_BONNET   ·   linkedModels", Margin = new Thickness(8), Foreground = Brushes.White } };
            var decorator = new System.Windows.Documents.AdornerDecorator { Child = target, Width = 600, Height = 188 };
            var host = new Window { Content = decorator, Width = 620, Height = 230, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, Background = StudioTheme.Panel };
            try
            {
                host.Show(); host.UpdateLayout();
                foreach (DropVisual mode in new[] { DropVisual.Before, DropVisual.After, DropVisual.Waiting, DropVisual.Link })
                {
                    string label = mode == DropVisual.Link || mode == DropVisual.Waiting ? "Link part_a → part_b · linkedModels" : InsertionLabel("part_a", "part_c", "part_b");
                    DragFeedback.Show(target, mode, label);
                    var adorners = decorator.AdornerLayer.GetAdorners(target);
                    if (adorners == null || adorners.Length != 1 || DragFeedback.Description(target) != label || adorners[0].IsHitTestVisible) throw new InvalidOperationException("Drag feedback is absent, duplicated or blocks dropping.");
                    decorator.UpdateLayout();
                    if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") != "1")
                    {
                        var bitmap = new RenderTargetBitmap(600, 188, 96, 96, PixelFormats.Pbgra32); bitmap.Render(decorator);
                        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(Path.Combine(StudioPaths.Root, "drag-feedback-" + mode + ".png"))) png.Save(output);
                    }
                }
                DragFeedback.ClearAll();
                if (decorator.AdornerLayer.GetAdorners(target) != null || DragFeedback.Description(target) != null) throw new InvalidOperationException("Drag feedback remained after cancellation.");
                lines.Add("Drag feedback: distinct before/after lines and waiting/link targets, exact adjacent/parent names, one non-interactive adorner and cancellation cleanup passed.");
            }
            finally { DragFeedback.ClearAll(); host.Close(); }
        }

        static void RenderWorkflowPanel(FrameworkElement content, Viewer owner, string file, int width, int height)
        {
            var border = new Border { Background = StudioTheme.Panel, Width = width, Height = height, Child = content }; border.Resources.MergedDictionaries.Add(owner.Resources);
            border.Measure(new Size(width, height)); border.Arrange(new Rect(0, 0, width, height)); border.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(border);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(Path.Combine(StudioPaths.Root, file))) encoder.Save(output); border.Child = null;
        }
    }
}
