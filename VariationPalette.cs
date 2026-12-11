using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        DispatcherTimer variationPreviewTimer;
        XElement variationPreviewItem;
        Vehicle variationPreviewVehicle;
        Popup variationPalette;

        bool CurrentVariationCombination(XElement combination)
        {
            return vehicle != null && vehicleMetadata != null && metadataVehicle == vehicle && combination != null && combination.Parent == vehicleMetadata.Variation.Element("colors");
        }

        void QueueVariationPreview(XElement combination)
        {
            if (!CurrentVariationCombination(combination)) return;
            variationPreviewItem = combination; variationPreviewVehicle = vehicle;
            if (variationPreviewTimer == null)
            {
                variationPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                variationPreviewTimer.Tick += (s, e) => { variationPreviewTimer.Stop(); if (vehicle == variationPreviewVehicle && CurrentVariationCombination(variationPreviewItem)) PreviewCombination(variationPreviewItem); };
                Closed += (s, e) => variationPreviewTimer.Stop();
            }
            variationPreviewTimer.Stop(); variationPreviewTimer.Start();
        }

        FrameworkElement CreateVariationTools()
        {
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            tools.Children.Add(HeaderIcon(StudioIcons.Image("Import"), Ui.Text("Загрузить carvariations.meta", "Load carvariations.meta"), OpenVariations));
            tools.Children.Add(HeaderIcon(StudioIcons.Image("Code"), Ui.Text("Выбрать carvariations из GTA V", "Choose carvariations from GTA V"), () => OpenGameMetadata("carvariations.meta")));
            var picker = HeaderIcon(StudioIcons.Image("ChevronDown", 10), Ui.Text("Цвета спавна", "Spawn colors"), () => { }); tools.Children.Add(picker);
            picker.Click += (s, e) =>
            {
                var menu = StudioTheme.PopupMenu(picker);
                foreach (var item in spawnColors.Items) { object preset = item; var choice = AddMenu(menu, item.ToString(), () => spawnColors.SelectedItem = preset); if (Object.Equals(spawnColors.SelectedItem, preset)) choice.Background = StudioTheme.Header; }
                if (menu.Items.Count == 0) AddMenu(menu, Ui.Text("Сначала загрузите carvariations.meta", "Load carvariations.meta first")).IsEnabled = false;
                picker.ContextMenu = menu; menu.IsOpen = true;
            };
            return tools;
        }

        void OpenVariationPalette(FrameworkElement anchor, CombinationColor cell, TextBox input)
        {
            if (variationPalette != null) variationPalette.IsOpen = false;
            var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true }; TextBox search;
            variationPalette = popup;
            popup.Closed += (s, e) => { if (ReferenceEquals(variationPalette, popup)) variationPalette = null; };
            var root = CreateVariationPalette(cell, input, () => popup.IsOpen = false, out search);
            popup.Child = new Border { Background = StudioTheme.Panel, Child = root, CornerRadius = new CornerRadius(4) }; popup.Opened += (s, e) => search.Dispatcher.BeginInvoke(new Action(() => { if (popup.IsOpen) search.Focus(); }), DispatcherPriority.Input); popup.IsOpen = true;
        }

        FrameworkElement CreateVariationPalette(CombinationColor cell, TextBox input, Action close, out TextBox focus)
        {
            return CreateColorPalette(id => { cell.Value = id; input.GetBindingExpression(TextBox.TextProperty).UpdateTarget(); }, close, out focus);
        }

        FrameworkElement CreateColorPalette(Action<string> apply, Action close, out TextBox focus, bool rgbOnly = false)
        {
            var root = new DockPanel { Width = 295, Margin = new Thickness(7) }; root.Resources.MergedDictionaries.Add(Resources);
            System.Windows.Documents.TextElement.SetFontFamily(root, FontFamily); System.Windows.Documents.TextElement.SetForeground(root, Foreground); System.Windows.Documents.TextElement.SetFontSize(root, FontSize);
            var finishes = new ComboBox { Height = 26, Margin = new Thickness(0, 0, 0, 5), ItemsSource = new[] { Ui.Text("Все материалы", "All finishes") }.Concat(Enum.GetValues(typeof(PaintFinish)).Cast<PaintFinish>().Select(PaintFinishes.Label)).ToArray(), SelectedIndex = 0,
                ToolTip = rgbOnly ? Ui.Text("Фильтр образцов GTA V. ID применяет свой цвет и материал; материал также можно менять отдельной кнопкой рядом с RGB.", "GTA V sample filter. Selecting an ID applies its color and finish; the finish can also be changed beside the RGB color.") : Ui.Text("В carvariations покрытие задаётся ID цвета. Выберите цвет нужного материала.", "In carvariations, the color ID defines its finish. Choose a color from the desired finish.") };
            DockPanel.SetDock(finishes, Dock.Top); root.Children.Add(finishes);
            var search = new TextBox { Height = 26, ToolTip = Ui.Text("Название цвета или ID. Ввод ID сразу меняет цвет машины.", "Color name or ID. Entering an ID updates the vehicle immediately."), Margin = new Thickness(0, 0, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };
            var searchHost = AreaSearchBox(search, Ui.Text("Название цвета или ID", "Color name or ID")); DockPanel.SetDock(searchHost, Dock.Top); root.Children.Add(searchHost);
            var list = new ListBox { Height = 275, BorderThickness = new Thickness(0), Background = StudioTheme.Panel }; root.Children.Add(list);
            Action filter = () =>
            {
                string term = search.Text.Trim(); list.Items.Clear();
                foreach (var color in palette.Where(row => (finishes.SelectedIndex <= 0 || (int)PaintFinishes.ForPalette(row) == finishes.SelectedIndex - 1) && (term.Length == 0 || row[0].StartsWith(term, StringComparison.OrdinalIgnoreCase) || row[1].IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    var row = new DockPanel(); var swatch = new Border { Width = 24, Height = 16, Margin = new Thickness(2, 2, 8, 2), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color[2])) }; DockPanel.SetDock(swatch, Dock.Left); row.Children.Add(swatch);
                    row.Children.Add(new TextBlock { Text = color[0] + " · " + color[1], VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                    list.Items.Add(new ListBoxItem { Content = row, Tag = color[0], Foreground = Foreground, Padding = new Thickness(3), HorizontalContentAlignment = HorizontalAlignment.Stretch });
                }
            };
            finishes.SelectionChanged += (s, e) => filter();
            search.TextChanged += (s, e) => { byte id; if (Byte.TryParse(search.Text.Trim(), out id)) { var row = palette.FirstOrDefault(color => color[0] == id.ToString()); if (row != null && finishes.SelectedIndex > 0) finishes.SelectedIndex = (int)PaintFinishes.ForPalette(row) + 1; apply(id.ToString()); } filter(); };
            list.SelectionChanged += (s, e) => { var selected = list.SelectedItem as ListBoxItem; if (selected != null) apply((string)selected.Tag); };
            list.PreviewMouseLeftButtonUp += (s, e) => { if (list.SelectedItem != null) close(); };
            root.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape || e.Key == Key.Enter) { close(); e.Handled = true; } };
            search.PreviewKeyDown += (s, e) => { if (e.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = 0; list.Focus(); e.Handled = true; } };
            filter(); focus = search; return root;
        }
    }
}
