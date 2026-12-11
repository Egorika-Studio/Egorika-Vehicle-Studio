using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class CombinationColor
        {
            internal VehicleMetadata Data; internal XElement Combination; internal int Channel;
            internal Viewer Owner;
            public string Value
            {
                get { var node = Combination.Element("indices"); var values = node == null ? new string[0] : node.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); return Channel < values.Length ? values[Channel] : "0"; }
                set { if (value != Value) { Data.SetCombinationColor(Combination, Channel, value); if (Owner != null) { Owner.QueueVariationPreview(Combination); Owner.TutorialPerformed("variationColor", value); } } }
            }
        }

        TextBox MetadataInput(object source, double width = Double.NaN)
        {
            var field = source as VehicleMetadata.Field;
            var box = new TextBox { MinWidth = 45, Width = width, Height = 25, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(2), ToolTip = field == null ? null : field.Description };
            box.SetBinding(TextBox.TextProperty, new Binding("Value") { Source = source, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, ValidatesOnExceptions = true });
            metadataTextInputs.Add(new WeakReference(box)); return box;
        }

        void RefreshMetadataInputs(FrameworkElement root)
        {
            foreach (var input in VisualDescendants(root).OfType<TextBox>().Where(box => !box.IsKeyboardFocusWithin))
            { var binding = input.GetBindingExpression(TextBox.TextProperty); if (binding != null && !Validation.GetHasError(input)) binding.UpdateTarget(); }
        }

        static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in VisualDescendants(child)) yield return nested; }
        }

        void PreviewCombination(XElement item)
        {
            if (!CurrentVariationCombination(item)) return;
            variationPreviewItem = item; variationPreviewVehicle = vehicle;
            var node = item.Element("indices"); var ids = node == null ? new string[0] : node.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < SpawnLayers.Length; i++) { var row = i >= ids.Length ? null : palette.FirstOrDefault(color => color[0] == ids[i]); SetPaletteChannel(SpawnLayers[i], row); }
            ApplyPaint(); RevealMetadataNode(false, item);
        }

        FrameworkElement CreateVariationsCards()
        {
            var root = new DockPanel { Background = StudioTheme.Panel };
            var bar = new WrapPanel { Margin = new Thickness(3), Background = StudioTheme.Background };
            bar.Children.Add(new TextBlock { Text = Ui.Text("Редактор carvariations", "Carvariations editor"), Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(EditorActionButton("Import", Ui.Text("Импорт", "Import"), OpenVariations));
            bar.Children.Add(EditorActionButton("Database", Ui.Text("Из игры", "From game"), () => OpenGameMetadata("carvariations.meta")));
            bar.Children.Add(EditorActionButton("Properties", Ui.Text("Проверить", "Check"), ShowMetadataConflicts));
            var export = EditorActionButton("Export", Ui.Text("Экспорт", "Export"), () => { }); bar.Children.Add(export);
            export.Click += (s, e) => { var menu = StudioTheme.PopupMenu(export); AddMenu(menu, Ui.Text("Текущая модель…", "Current vehicle…"), () => ExportMetadata(false)); AddMenu(menu, Ui.Text("Весь файл…", "Entire file…"), () => ExportMetadata(true)); export.ContextMenu = menu; menu.IsOpen = true; };
            var tools = EditorHeaderTools(bar); DockPanel.SetDock(tools, Dock.Top); root.Children.Add(tools);
            var content = new StackPanel { Margin = new Thickness(6) }; var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; root.Children.Add(scroll);
            ForwardNestedWheel(content, scroll);
            ScalePanel(content, 9.5, 12, 340, 900, font => { });
            MarkTutorialAnchor(content, "variationBody");
            VehicleMetadata current = null; int structure = -1; var refresh = new List<Action>(); bool syncing = false;
            var opened = new Dictionary<XElement, bool>();
            StackPanel colorBlocks = null; string restSignature = null;
            var colorRows = new Dictionary<XElement, FrameworkElement>(); var colorHeadings = new Dictionary<XElement, Action>(); var flagCounts = new Dictionary<XElement, int>();
            Func<VehicleMetadata, string> restState = data => String.Join("", data.Variation.Elements().Where(e => e.Name != "colors").Select(e => e.ToString(SaveOptions.DisableFormatting)));
            var eyes = new Dictionary<XElement, CheckBox>(); bool syncingEyes = false;
            var previewStatus = new TextBlock { Foreground = Brushes.DarkGray, Margin = new Thickness(7, 5, 7, 5), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(previewStatus, Dock.Bottom); root.Children.Insert(1, previewStatus);
            Action updateEyes = () => { bool active = variationPreviewVehicle == vehicle && CurrentVariationCombination(variationPreviewItem);
                if (!active && variationPreviewItem != null) { variationPreviewItem = null; if (variationPreviewTimer != null) variationPreviewTimer.Stop(); }
                syncingEyes = true; try { foreach (var pair in eyes) pair.Value.IsChecked = active && pair.Key == variationPreviewItem; }
                finally { syncingEyes = false; }
                previewStatus.Text = active ? Ui.Text("Предпросмотр: набор цветов ", "Preview: color combination ") + (variationPreviewItem.ElementsBeforeSelf("Item").Count() + 1) : ""; };
            Action update = () =>
            {
                var data = EnsureVehicleMetadata();
                if (data == current && structure == metadataStructure)
                { syncing = true; RefreshMetadataInputs(content); foreach (var action in refresh) action(); updateEyes(); syncing = false; return; }
                if (data == current && data != null && colorBlocks != null && restState(data) == restSignature)
                {
                    var list = data.Variation.Elements("colors").Elements("Item").ToArray();
                    if (list.Length == colorRows.Count && list.All(item => colorRows.ContainsKey(item) && item.Elements("liveries").Elements("Item").Count() == flagCounts[item]))
                    {
                        for (int i = 0; i < list.Length; i++) { var row = colorRows[list[i]]; if (colorBlocks.Children[i] != row) { colorBlocks.Children.Remove(row); colorBlocks.Children.Insert(i, row); } colorHeadings[list[i]](); }
                        structure = metadataStructure; syncing = true; RefreshMetadataInputs(content); foreach (var action in refresh) action(); updateEyes(); syncing = false; return;
                    }
                }
                double oldOffset = scroll.VerticalOffset;
                if (variationPalette != null) variationPalette.IsOpen = false;
                current = data; structure = metadataStructure; syncing = true; refresh.Clear(); eyes.Clear(); colorRows.Clear(); colorHeadings.Clear(); flagCounts.Clear(); content.Children.Clear();
                if (data == null) { previewStatus.Text = ""; content.Children.Add(new TextBlock { Text = Ui.Text("Импортируйте автомобиль для редактирования meta.", "Import a vehicle to edit metadata."), Margin = new Thickness(4) }); syncing = false; return; }
                var common = new WrapPanel { Margin = new Thickness(2, 2, 2, 8) };
                common.Children.Add(new TextBlock { Text = data.Model, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
                content.Children.Add(common);
                content.Children.Add(new TextBlock { Text = Ui.Text("Наборы цветов", "Color combinations"), Margin = new Thickness(4), FontWeight = FontWeights.SemiBold });
                var blocks = new StackPanel(); colorBlocks = blocks; restSignature = restState(data); content.Children.Add(blocks);
                var colors = data.Variation.Element("colors"); int number = 0;
                foreach (var stale in opened.Keys.Where(item => item.Parent != colors).ToArray()) opened.Remove(stale);
                foreach (var combination in colors == null ? Enumerable.Empty<XElement>() : colors.Elements("Item"))
                {
                    var item = combination; int index = ++number; var panel = new StackPanel();
                    var itemRow = new DockPanel { Margin = new Thickness(0, 3, 0, 4) }; blocks.Children.Add(itemRow);
                    colorRows[item] = itemRow; flagCounts[item] = item.Elements("liveries").Elements("Item").Count();
                    var eye = EditorEye(Ui.Text("Показать набор на автомобиле", "Preview this combination on the vehicle"), false); eye.Margin = new Thickness(12, 0, 0, 0); eyes.Add(item, eye);
                    RoutedEventHandler fitColors = (s, e) => { if (syncingEyes) return; if (!CommitMetadataEdits()) { updateEyes(); return; } PreviewCombination(item); updateEyes(); };
                    eye.Checked += fitColors; eye.Unchecked += fitColors;
                    var card = new Border { Background = StudioTheme.Header, CornerRadius = new CornerRadius(3), Padding = new Thickness(5), Child = panel }; itemRow.Children.Add(card);
                    var header = new DockPanel(); panel.Children.Add(header);
                    if (index == 1) MarkTutorialAnchor(header, "variationCombinationHeader");
                    DockPanel.SetDock(eye, Dock.Right); header.Children.Add(eye);
                    var body = new StackPanel { Margin = new Thickness(6, 3, 6, 5) };
                    bool expanded; if (!opened.TryGetValue(item, out expanded)) expanded = index == 1; if (tutorialSandbox) expanded = true;
                    body.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                    var actions = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(actions, Dock.Right); header.Children.Add(actions);
                    var up = AreaButton("↑", Ui.Text("Переместить выше", "Move up"), () => MoveVariationCombination(data, item, false)); up.IsEnabled = item.ElementsBeforeSelf("Item").Any(); actions.Children.Add(up);
                    var down = AreaButton("↓", Ui.Text("Переместить ниже", "Move down"), () => MoveVariationCombination(data, item, true)); down.IsEnabled = item.ElementsAfterSelf("Item").Any(); actions.Children.Add(down);
                    actions.Children.Add(AreaButton("⧉", Ui.Text("Дублировать набор", "Duplicate combination"), () => { if (!CommitMetadataEdits()) return; item.AddAfterSelf(new XElement(item)); MetadataEdited(true); }));
                    var removeCombination = AreaButton("×", Ui.Text("Удалить набор", "Delete combination"), () => { if (!CommitMetadataEdits()) return; item.Remove(); if (variationPreviewItem == item) { variationPreviewItem = null; if (variationPreviewTimer != null) variationPreviewTimer.Stop(); previewStatus.Text = ""; } MetadataEdited(true); });
                    bool titleDragged = false;
                    var title = Button("", () => { if (titleDragged) return; opened[item] = body.Visibility != Visibility.Visible; body.Visibility = opened[item] ? Visibility.Visible : Visibility.Collapsed; });
                    title.Cursor = Cursors.SizeAll; title.Tag = "VariationDragName"; title.PreviewMouseLeftButtonDown += (s, e) => titleDragged = false;
                    title.HorizontalContentAlignment = HorizontalAlignment.Left; title.HorizontalAlignment = HorizontalAlignment.Left; title.Background = Brushes.Transparent; title.Padding = new Thickness(3); title.BorderThickness = new Thickness(0);
                    var titleRow = new WrapPanel(); var titleText = new TextBlock { Text = (expanded ? "▾ " : "▸ ") + Ui.Text("Набор цветов", "Color combination") + " " + index, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; title.Content = titleText;
                    var titleActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; titleActions.Children.Add(title); titleRow.Children.Add(titleActions);
                    var mini = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var swatchActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; swatchActions.Children.Add(mini); titleRow.Children.Add(swatchActions);
                    title.Click += (s, e) => titleText.Text = (body.Visibility == Visibility.Visible ? "▾ " : "▸ ") + Ui.Text("Набор цветов", "Color combination") + " " + (item.ElementsBeforeSelf("Item").Count() + 1);
                    swatchActions.Children.Add(removeCombination);
                    titleRow.SizeChanged += (s, e) => { var target = e.NewSize.Width < 300 ? titleActions : swatchActions; var previousParent = removeCombination.Parent as Panel; if (previousParent != target) { if (previousParent != null) previousParent.Children.Remove(removeCombination); target.Children.Add(removeCombination); } };
                    title.ToolTip = Ui.Text("Раскрыть или свернуть набор", "Expand or collapse combination"); header.Children.Add(titleRow); panel.Children.Add(body);
                    colorHeadings[item] = () => { titleText.Text = (body.Visibility == Visibility.Visible ? "▾ " : "▸ ") + Ui.Text("Набор цветов", "Color combination") + " " + (item.ElementsBeforeSelf("Item").Count() + 1); up.IsEnabled = item.ElementsBeforeSelf("Item").Any(); down.IsEnabled = item.ElementsAfterSelf("Item").Any(); };
                    AttachVariationDrag(title, card, data, item, () => titleDragged = true);
                    var channels = new UniformGrid { Columns = 6 }; body.Children.Add(channels);
                    card.SizeChanged += (s, e) => channels.Columns = e.NewSize.Width < 360 ? 2 : e.NewSize.Width < 620 ? 3 : 6;
                    var labels = new[] { Ui.Text("Основной", "Primary"), Ui.Text("Вторичный", "Secondary"), Ui.Text("Перламутр", "Pearl"), Ui.Text("Колёса", "Wheels"), Ui.Text("Салон", "Interior"), Ui.Text("Приборка", "Dashboard") };
                    for (int channel = 0; channel < 6; channel++)
                    {
                        var cell = new CombinationColor { Data = data, Combination = item, Channel = channel, Owner = this }; var field = new StackPanel { Margin = new Thickness(2) }; channels.Children.Add(field);
                        field.Children.Add(new TextBlock { Text = labels[channel], FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = labels[channel] });
                        var input = MetadataInput(cell); input.ToolTip = labels[channel] + " · GTA color ID: 0–255"; field.Children.Add(input);
                        if (index == 1) MarkTutorialAnchor(input, "variationColor" + channel);
                        input.SetBinding(TextBox.TextProperty, new Binding("Value") { Source = cell, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true });
                        var swatch = new Border { Height = 12, Margin = new Thickness(3, 1, 3, 3), CornerRadius = new CornerRadius(2), Cursor = Cursors.Hand }; field.Children.Add(swatch);
                        swatch.MouseLeftButtonUp += (s, e) => { OpenVariationPalette(swatch, cell, input); e.Handled = true; };
                        var small = new Border { Width = 14, Height = 10, CornerRadius = new CornerRadius(1), Margin = new Thickness(1) }; mini.Children.Add(small);
                        Action paint = () => { var row = palette.FirstOrDefault(color => color[0] == cell.Value); swatch.Background = small.Background = row == null ? Brushes.DimGray : new SolidColorBrush((Color)ColorConverter.ConvertFromString(row[2])); swatch.ToolTip = labels[cell.Channel] + " · " + cell.Value + (row == null ? "" : " · " + row[1]); small.ToolTip = swatch.ToolTip; }; refresh.Add(paint); paint();
                        input.GotKeyboardFocus += (s, e) => RevealMetadataNode(false, item);
                    }
                    var liveries = item.Element("liveries");
                    var liveryHeader = new DockPanel { Margin = new Thickness(3, 9, 3, 2) }; body.Children.Add(liveryHeader);
                    var liveryTools = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(liveryTools, Dock.Right); liveryHeader.Children.Add(liveryTools);
                    liveryTools.Children.Add(AreaButton("+", Ui.Text("Добавить флаг ливреи", "Add livery flag"), () => { if (!CommitMetadataEdits()) return; var list = item.Element("liveries"); if (list == null) { list = new XElement("liveries"); item.Add(list); } list.Add(VehicleMetadata.Value("Item", false)); MetadataEdited(true); }));
                    liveryTools.Children.Add(AreaButton("−", Ui.Text("Удалить последний флаг ливреи", "Remove last livery flag"), () => { if (!CommitMetadataEdits()) return; var list = item.Element("liveries"); if (list != null && list.HasElements) { list.Elements("Item").Last().Remove(); MetadataEdited(true); } }));
                    string explanation = Ui.Text("Разрешённые ливреи при спавне с этим набором цветов. Порядок флагов соответствует порядку ливрей модели; true — разрешена, false — не выбрана для спавна.", "Liveries allowed when spawning with this color combination. Flags follow the model's livery order: true enables a livery for spawning, false leaves it disabled for spawning.");
                    liveryHeader.Children.Add(new TextBlock { Text = Ui.Text("Ливреи при спавне ⓘ", "Spawn liveries ⓘ"), FontSize = 11, ToolTip = explanation, VerticalAlignment = VerticalAlignment.Center });
                    var choices = new WrapPanel { Margin = new Thickness(3, 2, 3, 3), ToolTip = explanation }; body.Children.Add(choices);
                    int liveryIndex = 0;
                    foreach (var flag in liveries == null ? Enumerable.Empty<XElement>() : liveries.Elements("Item"))
                    {
                        int slot = liveryIndex++; var node = flag; var check = new CheckBox { Content = "№" + (slot + 1), Margin = new Thickness(3, 2, 12, 2), ToolTip = explanation }; choices.Children.Add(check);
                        Action read = () => check.IsChecked = String.Equals((string)node.Attribute("value"), "true", StringComparison.OrdinalIgnoreCase); refresh.Add(read); read();
                        if (index == 1 && slot == 0) MarkTutorialAnchor(check, "variationLivery");
                        RoutedEventHandler write = (s, e) => { if (!syncing) { data.SetCombinationLivery(item, slot, check.IsChecked == true); RevealMetadataNode(false, item); TutorialPerformed("variationLivery", check.IsChecked == true ? "true" : "false"); } }; check.Checked += write; check.Unchecked += write;
                    }
                    if (liveryIndex == 0) choices.Children.Add(new TextBlock { Text = Ui.Text("Флаги не заданы", "No livery flags"), Foreground = Brushes.Gray, FontSize = 11 });
                }
                blocks.Children.Add(EditorActionButton("Add", Ui.Text("Добавить набор цветов", "Add color combination"), () => { if (CommitMetadataEdits()) data.AddVariationRow("colors"); }));
                var kits = data.Variation.Element("kits"); var kitPanel = new StackPanel { Margin = new Thickness(6, 10, 6, 4) };
                MarkTutorialAnchor(kitPanel, "variationKits");
                kitPanel.Children.Add(new TextBlock { Text = Ui.Text("Комплекты тюнинга · kits", "Mod kits · kits"), FontWeight = FontWeights.SemiBold });
                foreach (var field in data.Fields(false, "kits").Where(field => field.Node.Name == "Item"))
                {
                    var row = new DockPanel(); var remove = AreaButton("×", Ui.Text("Удалить", "Remove"), () => { if (!CommitMetadataEdits()) return; field.Node.Remove(); MetadataEdited(true); }); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove); row.Children.Add(MetadataInput(field)); kitPanel.Children.Add(row);
                }
                kitPanel.Children.Add(Button(Ui.Text("Добавить modkit", "Add mod kit"), () => { if (CommitMetadataEdits()) data.AddVariationRow("kits"); })); content.Children.Add(kitPanel);
                var other = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, MaxHeight = 240, HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = data.Fields(false, "All").Where(field => !new[] { "windowsWithExposedEdges", "plateProbabilities", "Probabilities" }.Contains(field.Node.Name.LocalName) && !new[] { "modelName", "colors", "kits", "lightSettings", "sirenSettings", "plateProbabilities", "windowsWithExposedEdges" }.Any(section => field.Path == section || field.Path.StartsWith(section + "/"))).ToArray() };
                other.Columns.Add(new DataGridTextColumn { Header = Ui.Text("Параметр", "Parameter"), Binding = new Binding("Path"), IsReadOnly = true, Width = 260 }); other.Columns.Add(new DataGridTextColumn { Header = Ui.Text("Значение", "Value"), Binding = new Binding("Value") { ValidatesOnExceptions = true }, Width = 200 }); metadataGrids.Add(new WeakReference(other));
                content.Children.Add(VariationExtraBlocks(data)); if (((Array)other.ItemsSource).Length > 0) content.Children.Add(other);
                updateEyes();
                syncing = false;
                scroll.Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToVerticalOffset(oldOffset)), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            ObserveMetadata(root, update); update(); return root;
        }

        bool MoveVariationCombination(VehicleMetadata data, XElement item, bool after, XElement target = null)
        {
            if (!CommitMetadataEdits() || data != EnsureVehicleMetadata() || item.Parent == null || item.Parent != data.Variation.Element("colors")) return false;
            if (target == null) target = after ? item.ElementsAfterSelf("Item").FirstOrDefault() : item.ElementsBeforeSelf("Item").LastOrDefault();
            if (target == null || item == target || target.Parent != item.Parent) return false;
            EnsureEditBaseline(); item.Remove(); if (after) target.AddAfterSelf(item); else target.AddBeforeSelf(item); MetadataEdited(true); TutorialPerformed("variationReorder", ""); return true;
        }

        sealed class VariationDrag : IDragLabel
        {
            internal VehicleMetadata Data; internal XElement Item;
            public override string ToString() { return Ui.Text("Набор цветов ", "Color combination ") + (Item.ElementsBeforeSelf("Item").Count() + 1); }
            public string DragLabel { get { return ToString(); } }
        }

        void AttachVariationDrag(FrameworkElement handle, FrameworkElement card, VehicleMetadata data, XElement item, Action starting = null)
        {
            Point? start = null;
            handle.PreviewMouseLeftButtonDown += (s, e) => start = e.GetPosition(handle);
            handle.PreviewMouseLeftButtonUp += (s, e) => start = null;
            handle.PreviewMouseMove += (s, e) => {
                if (!start.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(handle) - start.Value).Length < SystemParameters.MinimumHorizontalDragDistance) return;
                start = null; if (!CommitMetadataEdits()) return; if (starting != null) starting(); handle.ReleaseMouseCapture();
                try { DragFeedback.Drag(handle, new VariationDrag { Data = data, Item = item }, DragDropEffects.Move); }
                finally { DragFeedback.ClearAll(); } e.Handled = true;
            };
            card.AllowDrop = true;
            card.PreviewDragOver += (s, e) => {
                var source = e.Data.GetData(typeof(VariationDrag)) as VariationDrag;
                if (source == null) return;
                bool valid = source.Data == data && data == vehicleMetadata && source.Item != item && source.Item.Parent == item.Parent && item.Parent != null;
                bool after = e.GetPosition(card).Y > card.ActualHeight / 2;
                if (valid) DragFeedback.Show(card, after ? DropVisual.After : DropVisual.Before, Ui.Text("Переместить набор ", "Move combination ") + (after ? Ui.Text("после ", "after ") : Ui.Text("перед ", "before ")) + (item.ElementsBeforeSelf("Item").Count() + 1));
                else DragFeedback.Hide(card);
                e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
            };
            card.PreviewDrop += (s, e) => {
                var source = e.Data.GetData(typeof(VariationDrag)) as VariationDrag; if (source == null) return;
                if (source.Data == data) MoveVariationCombination(data, source.Item, e.GetPosition(card).Y > card.ActualHeight / 2, item);
                DragFeedback.ClearAll(); e.Handled = true;
            };
            card.DragLeave += (s, e) => { if (!new Rect(card.RenderSize).Contains(e.GetPosition(card))) DragFeedback.Hide(card); };
            card.Unloaded += (s, e) => DragFeedback.Hide(card);
        }

        void RevealMetadataNode(bool light, XElement node)
        {
            string needle = node.ToString();
            foreach (var entry in metadataPreviews.Where(item => item.Item1 == light && item.Item2.IsLoaded))
            {
                var text = entry.Item2; int index = text.Text.IndexOf(needle, StringComparison.Ordinal); if (index < 0) index = text.Text.IndexOf("<" + node.Name, StringComparison.Ordinal);
                if (index >= 0) { SelectXmlRange(text, index, Math.Min(needle.Length, text.Text.Length - index)); }
            }
        }
    }
}
