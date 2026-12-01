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
                set { if (value != Value) { Data.SetCombinationColor(Combination, Channel, value); if (Owner != null) Owner.QueueVariationPreview(Combination); } }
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
            var node = item.Element("indices"); var ids = node == null ? new string[0] : node.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < SpawnLayers.Length; i++) { var row = i >= ids.Length ? null : palette.FirstOrDefault(color => color[0] == ids[i]); SetPaletteChannel(SpawnLayers[i], row); }
            ApplyPaint(); RevealMetadataNode(false, item);
        }

        FrameworkElement CreateVariationsCards()
        {
            var root = new DockPanel(); var bar = new StackPanel { Orientation = Orientation.Horizontal, Tag = "AreaHeader" }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            bar.Children.Add(new TextBlock { Text = "Carvariations", Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(CreateVariationTools());
            bar.Children.Add(AreaButton("✓", Ui.Text("Проверить конфликты", "Check conflicts"), ShowMetadataConflicts));
            var export = AreaButton("↑", Ui.Text("Экспортировать carvariations", "Export carvariations"), () => { }); bar.Children.Add(export);
            export.Click += (s, e) => { var menu = StudioTheme.PopupMenu(export); AddMenu(menu, Ui.Text("Текущая модель…", "Current vehicle…"), () => ExportMetadata(false)); AddMenu(menu, Ui.Text("Весь файл…", "Entire file…"), () => ExportMetadata(true)); export.ContextMenu = menu; menu.IsOpen = true; };
            bar.Children.Add(AreaButton("+", Ui.Text("Добавить набор цветов", "Add color combination"), () => { if (!CommitMetadataEdits()) return; var data = EnsureVehicleMetadata(); if (data != null) data.AddVariationRow("colors"); }));
            var content = new StackPanel { Margin = new Thickness(6) }; var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; root.Children.Add(scroll);
            VehicleMetadata current = null; int structure = -1; var refresh = new List<Action>(); var cards = new List<Border>(); bool syncing = false;
            Action update = () =>
            {
                var data = EnsureVehicleMetadata();
                if (data == current && structure == metadataStructure)
                { syncing = true; RefreshMetadataInputs(content); foreach (var action in refresh) action(); syncing = false; return; }
                current = data; structure = metadataStructure; syncing = true; refresh.Clear(); cards.Clear(); content.Children.Clear();
                if (data == null) { content.Children.Add(new TextBlock { Text = Ui.Text("Импортируйте автомобиль для редактирования meta.", "Import a vehicle to edit metadata."), Margin = new Thickness(4) }); syncing = false; return; }
                var common = new WrapPanel { Margin = new Thickness(2, 2, 2, 8) };
                common.Children.Add(new TextBlock { Text = data.Model, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
                content.Children.Add(common);
                var blocks = new WrapPanel(); content.Children.Add(blocks);
                var colors = data.Variation.Element("colors"); int number = 0;
                foreach (var combination in colors == null ? Enumerable.Empty<XElement>() : colors.Elements("Item"))
                {
                    var item = combination; int index = ++number; var panel = new StackPanel();
                    double areaWidth = root.ActualWidth > 0 ? Math.Max(300, root.ActualWidth - 38) : 580;
                    var card = new Border { Background = new SolidColorBrush(Color.FromRgb(45, 45, 45)), CornerRadius = new CornerRadius(4), Padding = new Thickness(8), Margin = new Thickness(3), Child = panel, Width = Math.Max(285, areaWidth / Math.Max(1, (int)(areaWidth / 550)) - 6) }; cards.Add(card); blocks.Children.Add(card);
                    var header = new DockPanel(); panel.Children.Add(header);
                    var actions = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(actions, Dock.Right); header.Children.Add(actions);
                    actions.Children.Add(AreaButton("▷", Ui.Text("Примерить цвета", "Preview colors"), () => { if (CommitMetadataEdits()) PreviewCombination(item); }));
                    actions.Children.Add(AreaButton("⧉", Ui.Text("Дублировать набор", "Duplicate combination"), () => { if (!CommitMetadataEdits()) return; item.AddAfterSelf(new XElement(item)); MetadataEdited(true); }));
                    actions.Children.Add(AreaButton("×", Ui.Text("Удалить набор", "Delete combination"), () => { if (!CommitMetadataEdits()) return; item.Remove(); MetadataEdited(true); }));
                    header.Children.Add(new TextBlock { Text = Ui.Text("Набор цветов", "Color combination") + " " + index, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 6) });
                    var channels = new UniformGrid { Columns = 6 }; panel.Children.Add(channels);
                    var labels = new[] { Ui.Text("Основной", "Primary"), Ui.Text("Вторичный", "Secondary"), Ui.Text("Перламутр", "Pearl"), Ui.Text("Колёса", "Wheels"), Ui.Text("Салон", "Interior"), Ui.Text("Приборка", "Dashboard") };
                    for (int channel = 0; channel < 6; channel++)
                    {
                        var cell = new CombinationColor { Data = data, Combination = item, Channel = channel, Owner = this }; var field = new StackPanel { Margin = new Thickness(2) }; channels.Children.Add(field);
                        var input = MetadataInput(cell); input.ToolTip = labels[channel] + " · GTA color ID: 0–255"; field.Children.Add(input);
                        input.SetBinding(TextBox.TextProperty, new Binding("Value") { Source = cell, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true });
                        var swatch = new Border { Height = 12, Margin = new Thickness(3, 1, 3, 3), CornerRadius = new CornerRadius(2), Cursor = Cursors.Hand }; field.Children.Add(swatch);
                        swatch.MouseLeftButtonUp += (s, e) => { OpenVariationPalette(swatch, cell, input); e.Handled = true; };
                        field.Children.Add(new TextBlock { Text = labels[channel], FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = labels[channel] });
                        Action paint = () => { var row = palette.FirstOrDefault(color => color[0] == cell.Value); swatch.Background = row == null ? Brushes.DimGray : new SolidColorBrush((Color)ColorConverter.ConvertFromString(row[2])); swatch.ToolTip = row == null ? cell.Value : row[1]; }; refresh.Add(paint); paint();
                        input.GotKeyboardFocus += (s, e) => RevealMetadataNode(false, item);
                    }
                    var liveries = item.Element("liveries");
                    var liveryHeader = new DockPanel { Margin = new Thickness(3, 9, 3, 2) }; panel.Children.Add(liveryHeader);
                    var liveryTools = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(liveryTools, Dock.Right); liveryHeader.Children.Add(liveryTools);
                    liveryTools.Children.Add(AreaButton("+", Ui.Text("Добавить флаг ливреи", "Add livery flag"), () => { var list = item.Element("liveries"); if (list == null) { list = new XElement("liveries"); item.Add(list); } list.Add(VehicleMetadata.Value("Item", false)); MetadataEdited(true); }));
                    liveryTools.Children.Add(AreaButton("−", Ui.Text("Удалить последний флаг ливреи", "Remove last livery flag"), () => { var list = item.Element("liveries"); if (list != null && list.HasElements) { list.Elements("Item").Last().Remove(); MetadataEdited(true); } }));
                    string explanation = Ui.Text("Разрешённые ливреи при спавне с этим набором цветов. Порядок флагов соответствует порядку ливрей модели; true — разрешена, false — не выбрана для спавна.", "Liveries allowed when spawning with this color combination. Flags follow the model's livery order: true enables a livery for spawning, false leaves it disabled for spawning.");
                    liveryHeader.Children.Add(new TextBlock { Text = Ui.Text("Ливреи при спавне ⓘ", "Spawn liveries ⓘ"), FontSize = 11, ToolTip = explanation, VerticalAlignment = VerticalAlignment.Center });
                    var choices = new WrapPanel { Margin = new Thickness(3, 2, 3, 3), ToolTip = explanation }; panel.Children.Add(choices);
                    int liveryIndex = 0;
                    foreach (var flag in liveries == null ? Enumerable.Empty<XElement>() : liveries.Elements("Item"))
                    {
                        int slot = liveryIndex++; var node = flag; var check = new CheckBox { Content = "№" + (slot + 1), Margin = new Thickness(3, 2, 12, 2), ToolTip = explanation }; choices.Children.Add(check);
                        Action read = () => check.IsChecked = String.Equals((string)node.Attribute("value"), "true", StringComparison.OrdinalIgnoreCase); refresh.Add(read); read();
                        RoutedEventHandler write = (s, e) => { if (!syncing) { data.SetCombinationLivery(item, slot, check.IsChecked == true); RevealMetadataNode(false, item); } }; check.Checked += write; check.Unchecked += write;
                    }
                    if (liveryIndex == 0) choices.Children.Add(new TextBlock { Text = Ui.Text("Флаги не заданы", "No livery flags"), Foreground = Brushes.Gray, FontSize = 11 });
                }
                var kits = data.Variation.Element("kits"); var kitPanel = new StackPanel { Margin = new Thickness(6, 10, 6, 4) };
                kitPanel.Children.Add(new TextBlock { Text = Ui.Text("Комплекты тюнинга · kits", "Mod kits · kits"), FontWeight = FontWeights.SemiBold });
                foreach (var field in data.Fields(false, "kits").Where(field => field.Node.Name == "Item"))
                {
                    var row = new DockPanel(); var remove = AreaButton("×", Ui.Text("Удалить", "Remove"), () => { field.Node.Remove(); MetadataEdited(true); }); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove); row.Children.Add(MetadataInput(field)); kitPanel.Children.Add(row);
                }
                kitPanel.Children.Add(Button(Ui.Text("Добавить modkit", "Add mod kit"), () => data.AddVariationRow("kits"))); content.Children.Add(kitPanel);
                var other = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, MaxHeight = 240, HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = data.Fields(false, "All").Where(field => !new[] { "windowsWithExposedEdges", "plateProbabilities", "Probabilities" }.Contains(field.Node.Name.LocalName) && !new[] { "modelName", "colors", "kits", "lightSettings", "sirenSettings", "plateProbabilities", "windowsWithExposedEdges" }.Any(section => field.Path == section || field.Path.StartsWith(section + "/"))).ToArray() };
                other.Columns.Add(new DataGridTextColumn { Header = Ui.Text("Параметр", "Parameter"), Binding = new Binding("Path"), IsReadOnly = true, Width = 260 }); other.Columns.Add(new DataGridTextColumn { Header = Ui.Text("Значение", "Value"), Binding = new Binding("Value") { ValidatesOnExceptions = true }, Width = 200 }); metadataGrids.Add(new WeakReference(other));
                content.Children.Add(VariationExtraBlocks(data)); content.Children.Add(other);
                syncing = false;
            };
            root.SizeChanged += (s, e) => { double available = Math.Max(300, e.NewSize.Width - 38); int columns = Math.Max(1, (int)(available / 550)); foreach (var card in cards) card.Width = Math.Max(285, available / columns - 6); };
            ObserveMetadata(root, update); update(); return root;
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
