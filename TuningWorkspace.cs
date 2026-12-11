using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        readonly ListBox pendingTuning = new ListBox();
        TuningEditor.Part selectedTuningPart;
        TuningEditor.Part hoveredTuningPart;
        TuningChoice highlightedTuning;
        readonly Dictionary<TuningEditor.Part, TuningChoice> hoverTuningCache = new Dictionary<TuningEditor.Part, TuningChoice>();
        System.Windows.Threading.DispatcherTimer hoverTuningDelay;
        Point tuningDragStart;
        readonly Border tuningTableSize = new Border();
        ScrollViewer tuningTableScroll;
        readonly Dictionary<TuningEditor.Part, TreeViewItem> tuningRowNodes = new Dictionary<TuningEditor.Part, TreeViewItem>();
        readonly Dictionary<TuningEditor.Part, string> tuningRowSignatures = new Dictionary<TuningEditor.Part, string>();
        TuningEditor tuningRowsEditor;
        bool tuningCategoryScrollQueued;
        ScrollViewer tuningCategoryScrollOwner;
        double tuningCategoryScrollOffset;

        static Button EditorActionButton(string icon, string label, Action action)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) { var image = StudioIcons.Image(icon, 14); image.Margin = new Thickness(0, 0, 6, 0); content.Children.Add(image); }
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var button = Button("", action); button.Content = content; button.ToolTip = label;
            button.Padding = new Thickness(7, 4, 7, 4); button.Margin = new Thickness(2); return button;
        }

        static CheckBox EditorEye(string tooltip, bool selected)
        {
            var check = new CheckBox { IsChecked = selected, Width = 22, Height = 22, ToolTip = tooltip,
                VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(check, tooltip);
            var border = new FrameworkElementFactory(typeof(Border)); border.Name = "EyeBorder";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var image = new FrameworkElementFactory(typeof(Image)); image.Name = "EyeImage";
            image.SetValue(Image.SourceProperty, StudioIcons.Source("VisibilityOff", Color.FromRgb(119, 119, 119)));
            image.SetValue(FrameworkElement.WidthProperty, 15.0); image.SetValue(FrameworkElement.HeightProperty, 15.0);
            border.AppendChild(image);
            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = border };
            var active = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            active.Setters.Add(new Setter(Image.SourceProperty, StudioIcons.Source("Visibility", Color.FromRgb(221, 221, 221)), "EyeImage")); template.Triggers.Add(active);
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.Gray, "EyeBorder"));
            hover.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "EyeBorder")); template.Triggers.Add(hover);
            check.Template = template; return check;
        }

        static ScrollViewer EditorHeaderTools(WrapPanel toolbar)
        {
            foreach (var button in toolbar.Children.OfType<Button>()) { button.Padding = new Thickness(5, 1, 5, 1); button.Margin = new Thickness(1, 0, 1, 0); }
            toolbar.Margin = new Thickness(0); toolbar.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Background = Brushes.Transparent;
            var host = new ScrollViewer { Content = toolbar, Background = Brushes.Transparent, Tag = "AreaHeader", Height = 23, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
            host.SizeChanged += (s, e) => { foreach (var button in toolbar.Children.OfType<Button>()) { var content = button.Content as StackPanel; if (content == null) continue; foreach (var label in content.Children.OfType<TextBlock>()) label.Visibility = e.NewSize.Width < 430 ? Visibility.Collapsed : Visibility.Visible; } };
            return host;
        }

        static readonly DependencyProperty NestedWheelTargetProperty = DependencyProperty.RegisterAttached("NestedWheelTarget", typeof(ScrollViewer), typeof(Viewer));
        static void ForwardNestedWheel(FrameworkElement scope, ScrollViewer target)
        {
            scope.SetValue(NestedWheelTargetProperty, target);
            scope.RemoveHandler(Mouse.PreviewMouseWheelEvent, new MouseWheelEventHandler(ForwardNestedWheelEvent));
            scope.AddHandler(Mouse.PreviewMouseWheelEvent, new MouseWheelEventHandler(ForwardNestedWheelEvent), true);
        }
        static void ForwardNestedWheelEvent(object sender, MouseWheelEventArgs e)
        {
                var scope = (FrameworkElement)sender; var target = scope.GetValue(NestedWheelTargetProperty) as ScrollViewer;
                if (target == null || !target.IsAncestorOf(scope)) return;
                // Open popup lists consume their own wheel. Ordinary text/bone fields scroll the table.
                var source = e.OriginalSource as DependencyObject;
                while (source != null && source != scope) { if (source is System.Windows.Controls.Primitives.Popup || source is ComboBox || source is ListBox && Equals(((ListBox)source).Tag, "PopupChoices")) return; source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source); }
                if (target.ScrollableHeight <= 0) return;
                target.ScrollToVerticalOffset(Math.Max(0, Math.Min(target.ScrollableHeight, target.VerticalOffset - e.Delta / 120.0 * Math.Max(1, SystemParameters.WheelScrollLines) * 18)));
                e.Handled = true;
        }

        static Style EditorSectionStyle()
        {
            return (Style)System.Windows.Markup.XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Expander'>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Expander'><DockPanel>
                <ToggleButton DockPanel.Dock='Top' Content='{TemplateBinding Header}' HorizontalContentAlignment='Left' Padding='3,6' Foreground='{TemplateBinding Foreground}' Background='Transparent'
                    IsChecked='{Binding IsExpanded,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}'>
                  <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><DockPanel>
                    <TextBlock x:Name='Arrow' Text='▸' Width='18' VerticalAlignment='Center'/><ContentPresenter Content='{TemplateBinding Content}' VerticalAlignment='Center'/>
                  </DockPanel></Border><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Arrow' Property='Text' Value='▾'/></Trigger>
                    <Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='#383838'/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
                </ToggleButton><ContentPresenter x:Name='Body' Content='{TemplateBinding Content}' Visibility='Collapsed'/>
              </DockPanel><ControlTemplate.Triggers><Trigger Property='IsExpanded' Value='True'><Setter TargetName='Body' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter></Style>");
        }
        static readonly Brush TuningDropBrush = new SolidColorBrush(Color.FromRgb(56, 100, 153));
        readonly List<GeometryModel3D> outlineModels = new List<GeometryModel3D>();
        readonly System.Windows.Shapes.Path outlineHalo = new System.Windows.Shapes.Path
            { Stroke = Brushes.Black, StrokeThickness = 1.6, IsHitTestVisible = false, Stretch = Stretch.None };
        readonly System.Windows.Shapes.Path outlineStroke = new System.Windows.Shapes.Path
            { Stroke = Brushes.Orange, StrokeThickness = 0.8, IsHitTestVisible = false, Stretch = Stretch.None };
        readonly Dictionary<MeshGeometry3D, OutlineMesh> outlineMeshes = new Dictionary<MeshGeometry3D, OutlineMesh>();

        Grid CreateTuningWorkspace()
        {
            var root = new Grid(); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition());
            var toolbar = new WrapPanel { Background = StudioTheme.Background, Margin = new Thickness(3) };
            toolbar.Children.Add(new TextBlock { Text = Ui.Text("Редактор carcols", "Carcols editor"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
            toolbar.Children.Add(EditorActionButton("Import", Ui.Text("Импорт YFT", "Import YFT"), () => { if (ReadyEditor()) tuningEditor.Import(); }));
            toolbar.Children.Add(EditorActionButton("FolderOpen", Ui.Text("Открыть meta", "Open meta"), () => { if (ReadyEditor()) tuningEditor.OpenCarcols(); }));
            toolbar.Children.Add(EditorActionButton("Database", Ui.Text("Из игры", "From game"), () => OpenGameMetadata("carcols.meta")));
            var export = EditorActionButton("Export", Ui.Text("Экспорт", "Export"), () => { });
            export.Click += (s, e) => { var menu = StudioTheme.PopupMenu(export);
                AddMenu(menu, Ui.Text("Текущая модель…", "Current vehicle…"), () => { if (ReadyEditor() && CommitMetadataEdits()) { EnsureVehicleMetadata(); tuningEditor.Export(true); } });
                AddMenu(menu, Ui.Text("Весь файл…", "Entire file…"), () => { if (ReadyEditor() && CommitMetadataEdits()) { EnsureVehicleMetadata(); tuningEditor.Export(false); } });
                menu.IsOpen = true; }; toolbar.Children.Add(export); var headerTools = EditorHeaderTools(toolbar); MarkTutorialAnchor(headerTools, "carcolsToolbar"); root.Children.Add(headerTools);
            var kitbar = new WrapPanel { Background = StudioTheme.Header, Margin = new Thickness(3, 0, 3, 3) };
            var kit = EditorActionButton("Settings", "", () => { if (ReadyEditor()) tuningEditor.EditKitSettings(); });
            Action updateKit = () => { var label = ((StackPanel)kit.Content).Children.OfType<TextBlock>().Single();
                label.Text = Ui.Text("Комплект тюнинга", "Mod kit") + (tuningEditor == null ? "" : " · " + tuningEditor.CurrentKitName); label.TextTrimming = TextTrimming.CharacterEllipsis; kit.ToolTip = label.Text; };
            root.SizeChanged += (s, e) => { var label = ((StackPanel)kit.Content).Children.OfType<TextBlock>().Single(); label.MaxWidth = Math.Max(50, e.NewSize.Width - 65); };
            updateKit(); var owner = tuningEditor; if (owner != null) owner.PartsChanged += updateKit;
            kitbar.Children.Add(kit); kitbar.Children.Add(EditorActionButton("Properties", Ui.Text("Дополнительно", "Advanced"), OpenAdvancedTuning));
            Grid.SetRow(kitbar, 1); root.Children.Add(kitbar);
            var columns = new Grid { Margin = new Thickness(5, 0, 5, 4) };
            ScalePanel(columns, 9.5, 12, 380, 1050, font => { });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.55, GridUnitType.Star), MinWidth = 75 });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.5, GridUnitType.Star) });
            AddTuningColumn(columns, 0, Ui.Text("Без категории", "Unassigned"), pendingTuning);
            AddTuningColumn(columns, 2, Ui.Text("Категории VMT", "VMT categories"), tuningTree);
            var split = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, Background = StudioTheme.Background };
            Grid.SetColumn(split, 1);
            columns.Children.Add(split);
            pendingTuning.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var pendingTemplate = new FrameworkElementFactory(typeof(Border));
            pendingTemplate.SetValue(Border.BackgroundProperty, Brushes.Transparent); pendingTemplate.SetValue(Border.PaddingProperty, new Thickness(4, 2, 4, 2));
            pendingTemplate.SetValue(FrameworkElement.CursorProperty, Cursors.SizeAll); pendingTemplate.SetValue(FrameworkElement.TagProperty, "TuningDragName");
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new Binding("Model"));
            name.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Model"));
            name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            name.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            pendingTemplate.AppendChild(name); pendingTuning.ItemTemplate = new DataTemplate { VisualTree = pendingTemplate };
            ScrollViewer.SetHorizontalScrollBarVisibility(pendingTuning, ScrollBarVisibility.Disabled);
            pendingTuning.PreviewMouseLeftButtonDown -= BeginTuningDrag;
            pendingTuning.PreviewMouseLeftButtonDown += BeginTuningDrag;
            pendingTuning.PreviewMouseLeftButtonUp -= EndPendingTuningDrag;
            pendingTuning.PreviewMouseLeftButtonUp += EndPendingTuningDrag;
            pendingTuning.PreviewMouseMove -= DragPendingTuning;
            pendingTuning.PreviewMouseMove += DragPendingTuning;
            pendingTuning.SelectionChanged -= SelectPendingTuning;
            pendingTuning.SelectionChanged += SelectPendingTuning;
            pendingTuning.MouseMove -= HoverPendingTuning;
            pendingTuning.MouseMove += HoverPendingTuning;
            pendingTuning.MouseLeave -= LeaveTuning;
            pendingTuning.MouseLeave += LeaveTuning;
            pendingTuning.PreviewMouseRightButtonDown += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(pendingTuning, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (item != null) item.IsSelected = true;
            };
            pendingTuning.ContextMenu = TuningPartMenu(() => pendingTuning.SelectedItem as TuningEditor.Part);
            pendingTuning.PreviewKeyDown -= DeleteTuningKey; pendingTuning.PreviewKeyDown += DeleteTuningKey;
            tuningTree.PreviewKeyDown -= DeleteTuningKey; tuningTree.PreviewKeyDown += DeleteTuningKey;
            tuningTree.RemoveHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(TuningBringIntoView));
            tuningTree.AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(TuningBringIntoView));
            tuningTree.PreviewMouseLeftButtonDown -= TuningCategoryMouseDown; tuningTree.PreviewMouseLeftButtonDown += TuningCategoryMouseDown;
            tuningTree.RemoveHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(TuningCategoryExpanded)); tuningTree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(TuningCategoryExpanded));
            tuningTree.RemoveHandler(TreeViewItem.CollapsedEvent, new RoutedEventHandler(TuningCategoryExpanded)); tuningTree.AddHandler(TreeViewItem.CollapsedEvent, new RoutedEventHandler(TuningCategoryExpanded));
            Grid.SetRow(columns, 2); root.Children.Add(columns); return root;
        }

        void TuningBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            if (tuningCategoryScrollQueued || changingWorkspace || renderingAreas || !tuningTree.IsKeyboardFocusWithin) e.Handled = true;
        }

        void PreserveTuningCategoryScroll()
        {
            if (tuningCategoryScrollQueued || tuningTableScroll == null || !tuningTree.IsLoaded || loading || changingWorkspace || renderingAreas || applyingHistory) return;
            tuningCategoryScrollOffset = tuningTableScroll.VerticalOffset; tuningCategoryScrollOwner = tuningTableScroll; tuningCategoryScrollQueued = true;
            Dispatcher.BeginInvoke(new Action(() => {
                var owner = tuningCategoryScrollOwner; double offset = tuningCategoryScrollOffset; tuningCategoryScrollQueued = false; tuningCategoryScrollOwner = null;
                if (owner == tuningTableScroll && tuningTree.IsLoaded && !loading && !changingWorkspace && !applyingHistory) owner.ScrollToVerticalOffset(Math.Min(offset, owner.ScrollableHeight));
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        void TuningCategoryMouseDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source != tuningTree && !(source is TreeViewItem)) source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            var node = source as TreeViewItem; if (node != null && node.Tag is string) PreserveTuningCategoryScroll();
        }

        void TuningCategoryExpanded(object sender, RoutedEventArgs e)
        {
            var category = e.OriginalSource as TreeViewItem; if (category != null && category.Tag is string) PreserveTuningCategoryScroll();
        }

        void AddTuningColumn(Grid columns, int index, string title, FrameworkElement content)
        {
            var column = new DockPanel { Margin = new Thickness(2, 0, 2, 0) };
            var label = new TextBlock { Text = title, Margin = new Thickness(3, 2, 3, 5) };
            DockPanel.SetDock(label, Dock.Top);
            column.Children.Add(label);
            if (content is TreeView)
            {
                var headings = TuningTableRow();
                var titles = new[] { Ui.Text("Деталь", "Part"), Ui.Text("Метка в меню", "Shop label"), Ui.Text("Кость крепления", "Attachment bone"), Ui.Text("Кость коллизии", "Collision bone"), Ui.Text("Скрываемые кости", "Hidden bones") };
                var names = new[] { "YFT", "modShopLabel", "bone", "collisionBone", "turnOffBones" };
                for (int i = 0; i < names.Length; i++) AddTuningCell(headings, EditorColumnHeading(titles[i], names[i]));
                var linkHead = LinkedColumns();
                linkHead.Children.Add(EditorColumnHeading(Ui.Text("Связанные модели", "Linked models"), "linkedModels"));
                var boneHead = EditorColumnHeading(Ui.Text("Кость связи", "Link bone"), "linkMods · bone");
                Grid.SetColumn(boneHead, 1); linkHead.Children.Add(boneHead);
                AddTuningCell(headings, linkHead);
                var previewHead = StudioIcons.Image("Visibility", 14); previewHead.ToolTip = Ui.Text("Примерить / вернуть сток", "Fit / restore stock"); AddTuningCell(headings, previewHead);
                headings.Tag = "TuningColumnHeaders";
                MarkTutorialAnchor(headings, "carcolsColumns");
                headings.HorizontalAlignment = HorizontalAlignment.Left;
                headings.Margin = new Thickness(38, 0, 0, 3);
                DockPanel.SetDock(headings, Dock.Top); column.Children.Add(headings);
                tuningTableScroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                ForwardNestedWheel(content, tuningTableScroll);
                ScrollViewer.SetVerticalScrollBarVisibility(content, ScrollBarVisibility.Disabled);
                ScrollViewer.SetHorizontalScrollBarVisibility(content, ScrollBarVisibility.Disabled);
                column.Children.Add(tuningTableScroll);
            }
            column.ClipToBounds = true;
            column.SizeChanged += (s, e) =>
            {
                double width = e.NewSize.Width;
                if (content is TreeView) tuningTableSize.Width = Math.Max(0, width - 60);
            };
            if (!(content is TreeView)) column.Children.Add(content);
            Grid.SetColumn(column, index);
            columns.Children.Add(column);
        }

        void BeginTuningDrag(object sender, MouseButtonEventArgs e)
        {
            pendingDragPart = null;
            tuningDragStart = e.GetPosition(pendingTuning);
            var row = ItemsControl.ContainerFromElement(pendingTuning, e.OriginalSource as DependencyObject) as ListBoxItem;
            pendingDragPart = row == null ? null : row.Content as TuningEditor.Part;
        }

        TuningEditor.Part pendingDragPart;
        void EndPendingTuningDrag(object sender, MouseButtonEventArgs e) { pendingDragPart = null; }
        void DragPendingTuning(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || pendingDragPart == null) return;
            Vector delta = e.GetPosition(pendingTuning) - tuningDragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var part = pendingDragPart;
            pendingDragPart = null;
            var row = pendingTuning.ItemContainerGenerator.ContainerFromItem(part) as FrameworkElement;
            try { DragFeedback.Drag(row ?? pendingTuning, part, DragDropEffects.Move | DragDropEffects.Link); } finally { DragFeedback.ClearAll(); }
        }

        void SelectPendingTuning(object sender, SelectionChangedEventArgs e)
        {
            var part = pendingTuning.SelectedItem as TuningEditor.Part;
            if (part != null) SelectTuningPart(part);
        }

        void SelectTuningTreeItem(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            var node = e.NewValue as TreeViewItem;
            var part = node == null ? null : node.Tag as TuningEditor.Part;
            if (part != null) SelectTuningPart(part);
        }

        void SelectTuningPart(TuningEditor.Part part)
        {
            isolationTreeIsTuning = true;
            selectedTuningPart = part;
            SelectTuningXml();
        }

        void HoverPendingTuning(object sender, MouseEventArgs e)
        {
            var row = ItemsControl.ContainerFromElement(pendingTuning, e.OriginalSource as DependencyObject) as ListBoxItem;
            HoverTuning(row == null ? null : row.Content as TuningEditor.Part);
        }

        void LeaveTuning(object sender, MouseEventArgs e) { HoverTuning(null); }

        void HoverTuning(TuningEditor.Part part)
        {
            if (DragFeedback.IsDragging || Mouse.LeftButton == MouseButtonState.Pressed) return;
            if (hoveredTuningPart == part) return;
            hoveredTuningPart = part;
            highlightedTuning = null;
            outlineModels.Clear(); outlineHalo.Data = outlineStroke.Data = null;
            if (hoverTuningDelay == null)
            {
                hoverTuningDelay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
                hoverTuningDelay.Tick += (s, e) =>
                {
                    hoverTuningDelay.Stop(); var target = hoveredTuningPart; if (target == null || tuningEditor == null || loading || DragFeedback.IsDragging) return;
                    try { if (!hoverTuningCache.TryGetValue(target, out highlightedTuning)) { highlightedTuning = PrepareTuning(target, tuningEditor.PreviewParts, tuningEditor.ImportedPath); if (hoverTuningCache.Count >= 64) hoverTuningCache.Clear(); hoverTuningCache[target] = highlightedTuning; } RefreshScene(); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
            }
            hoverTuningDelay.Stop(); if (part != null) hoverTuningDelay.Start();
        }

        void SelectTuningXml()
        {
            if (selectedTuningPart == null || String.IsNullOrEmpty(selectedTuningPart.Model)) return;
            string xml = xmlPreview.Text;
            string name = new System.Xml.Linq.XElement("modelName", selectedTuningPart.Model).ToString();
            int sectionStart = xml.IndexOf("<visibleMods>", StringComparison.Ordinal);
            int sectionEnd = xml.IndexOf("</visibleMods>", StringComparison.Ordinal);
            int index = sectionStart < 0 ? -1 : xml.IndexOf(name, sectionStart, StringComparison.Ordinal);
            if (index < 0 || index >= sectionEnd)
            {
                sectionStart = xml.IndexOf("<linkMods>", StringComparison.Ordinal);
                sectionEnd = xml.IndexOf("</linkMods>", StringComparison.Ordinal);
                index = sectionStart < 0 ? -1 : xml.IndexOf(name, sectionStart, StringComparison.Ordinal);
                if (index < 0 || index >= sectionEnd)
                {
                    xmlPreview.Select(0, 0);
                    return;
                }
            }
            int start = xml.LastIndexOf("<Item>", index, StringComparison.Ordinal);
            int end = xml.IndexOf(Environment.NewLine + "        </Item>", index, StringComparison.Ordinal);
            if (start < sectionStart || end < 0 || end >= sectionEnd) return;
            end += Environment.NewLine.Length + "        </Item>".Length;
            SelectXmlRange(xmlPreview, start, end - start);
        }

        void UpdateTuningTree()
        {
            if (TryUpdateTuningOrder()) return;
            hoverTuningCache.Clear(); if (hoverTuningDelay != null) hoverTuningDelay.Stop();
            var scroll = tuningTableScroll; double offset = scroll == null ? 0 : scroll.VerticalOffset;
            var categories = tuningTree.Items.OfType<TreeViewItem>().ToArray();
            var expanded = new HashSet<string>(categories.Where(node => node.IsExpanded).Select(node => (string)node.Tag));

            tuningTree.Items.Clear();
            tuningRowsEditor = tuningEditor;
            tuningRowNodes.Clear(); tuningRowSignatures.Clear();
            hoveredTuningPart = null;
            highlightedTuning = null;
            tuningChecks.Clear();
            var parts = tuningEditor == null ? new TuningEditor.Part[0] : tuningEditor.PreviewParts;
            if (!parts.Contains(selectedTuningPart)) { selectedTuningPart = null; highlightedTuning = null; }
            foreach (string key in tuningChoices.Keys.Where(key =>
                !parts.Contains(tuningChoices[key].Part) || Category(tuningChoices[key].Part) != key).ToArray())
                tuningChoices.Remove(key);
            pendingTuning.ItemsSource = tuningEditor == null ? null : parts.Where(tuningEditor.Unassigned).ToArray();
            if (tuningEditor != null)
            {
                foreach (string type in TuningEditor.Types.Concat(parts.Select(part => part.Type))
                    .Where(type => !String.IsNullOrWhiteSpace(type)).Distinct().OrderBy(type => type))
                {
                    TuningChoice choice;
                    tuningChoices.TryGetValue(type, out choice);
                    var header = new TextBlock { Text = type, Padding = new Thickness(2, 1, 12, 1) };
                    MarkTutorialAnchor(header, "practice-category-" + type);
                    DropTuning(header, false, part =>
                    {
                        var categoryNode = tuningTree.Items.OfType<TreeViewItem>().First(node => Equals(node.Tag, type));
                        categoryNode.IsExpanded = true;
                        tuningEditor.Assign(part, type);
                        SelectTuningPart(part);
                        TutorialPerformed("assign", part.Model);
                    });
                    var category = new TreeViewItem { Header = header, Tag = type, IsExpanded = expanded.Contains(type) };
                    foreach (var part in parts.Where(part => part.Type == type))
                    {
                        category.Items.Add(BuildTuningPartNode(part));
                    }
                    tuningTree.Items.Add(category);
                }
            }
            if (scroll != null) Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToVerticalOffset(offset)), System.Windows.Threading.DispatcherPriority.Loaded);
            RefreshScene();
        }

        TreeViewItem BuildTuningPartNode(TuningEditor.Part part)
        {
            TuningChoice choice; tuningChoices.TryGetValue(Category(part), out choice);
                        var row = TuningTableRow();
                        var check = EditorEye(Ui.Text("Примерить / вернуть сток", "Fit / restore stock"), choice != null && choice.Enabled && choice.Part == part);
                        tuningChecks[part] = check;
                        MarkTutorialAnchor(check, "practice-fit-" + part.Model);
                        var label = new TextBlock { Text = part.Model,
                            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                            ToolTip = Ui.Text("Тяните имя детали для перестановки. Верх/низ строки — вставка, середина имени — привязка с удержанием.", "Drag the model name to reorder. Row edges insert; hold over the middle of a name to link.") };
                        var nameSurface = new Border { Background = Brushes.Transparent, Padding = new Thickness(4, 1, 12, 1), Child = label, Cursor = Cursors.SizeAll, Tag = "TuningDragName", ToolTip = label.ToolTip };
                        StartAssignedPartDrag(nameSurface, part);
                        MarkTutorialAnchor(nameSurface, "practice-model-" + part.Model);
                        MarkTutorialAnchor(label, "practice-name-" + part.Model);
                        var modelCell = new DockPanel();
                        var removePart = Button("×", () => UnassignTuningPart(part));
                        removePart.Padding = new Thickness(3, 0, 3, 0);
                        removePart.ToolTip = Ui.Text("Переместить в «Без категории»", "Move to Unassigned");
                        DockPanel.SetDock(removePart, Dock.Right); modelCell.Children.Add(removePart);
                        modelCell.Children.Add(nameSurface);
                        AddTuningCell(row, modelCell);
                        var shopLabel = new TextBox { Text = part.Label ?? "" };
                        shopLabel.TextChanged += (s, e) => { part.Label = shopLabel.Text; RefreshCarcolsPreview(); };
                        AddTuningCell(row, shopLabel);
                        AddTuningCell(row, BonePicker(part.Bone, bone => { part.Bone = bone; TuningGeometryEdited(part); }));
                        AddTuningCell(row, BonePicker(part.CollisionBone, bone => { part.CollisionBone = bone; RefreshCarcolsPreview(); }, ShowCollisionBone));
                        row.MouseEnter += (s, e) => HoverTuning(part);
                        row.MouseLeave += LeaveTuning;
                        var node = new TreeViewItem { Header = row, Tag = part };
                        node.ContextMenu = TuningPartMenu(() => part);
                        check.PreviewMouseLeftButtonDown += (s, e) => node.IsSelected = true;
                        check.Checked += (s, e) => { SetTuningPart(part, true); TutorialPerformed("fit", part.Model); };
                        check.Unchecked += (s, e) => SetTuningPart(part, false);
                        nameSurface.MouseLeftButtonDown += (s, e) => SelectTuningPart(part);
                        AddPartLists(row, part);
                        AddTuningCell(row, check);
                        AttachTuningRowDrop(row, part);
                        MarkTutorialAnchor(row, "practice-row-" + part.Model);
            tuningRowNodes[part] = node; tuningRowSignatures[part] = TuningRowSignature(part); return node;
        }

        string TuningRowSignature(TuningEditor.Part part)
        {
            return String.Join("\u001f", new[] { part.Model, part.FilePath, part.Label, part.Bone, part.CollisionBone, part.TurnOff, part.Linked }) + "\u001e" +
                String.Join("\u001f", TuningEditor.Names(part.Linked).Select(name => tuningEditor.LinkedBone(name) ?? ""));
        }

        bool TryUpdateTuningOrder()
        {
            if (tuningEditor == null || tuningRowsEditor != tuningEditor || tuningRowNodes.Count == 0) return false;
            var parts = tuningEditor.PreviewParts;
            var assigned = parts.Where(p => !String.IsNullOrWhiteSpace(p.Type)).ToArray();
            var categories = tuningTree.Items.OfType<TreeViewItem>().ToDictionary(c => (string)c.Tag);
            if (assigned.Any(p => !categories.ContainsKey(p.Type))) return false;
            foreach (var old in tuningRowNodes.Keys.Where(p => !parts.Contains(p)).ToArray()) { foreach (var c in categories.Values) c.Items.Remove(tuningRowNodes[old]); tuningRowNodes.Remove(old); tuningRowSignatures.Remove(old); tuningChecks.Remove(old); hoverTuningCache.Remove(old); }
            foreach (var part in assigned)
            {
                if (tuningRowNodes.ContainsKey(part) && tuningRowSignatures[part] == TuningRowSignature(part)) continue;
                TreeViewItem old; if (tuningRowNodes.TryGetValue(part, out old)) foreach (var c in categories.Values) c.Items.Remove(old);
                BuildTuningPartNode(part); hoverTuningCache.Remove(part);
            }
            if (hoverTuningDelay != null) hoverTuningDelay.Stop();
            hoveredTuningPart = null; highlightedTuning = null; outlineModels.Clear(); outlineHalo.Data = outlineStroke.Data = null;
            bool geometryChanged = false;
            foreach (string key in tuningChoices.Keys.Where(k => !parts.Contains(tuningChoices[k].Part) || Category(tuningChoices[k].Part) != k).ToArray()) { tuningChoices.Remove(key); geometryChanged = true; }
            foreach (var category in categories.Values)
            {
                var desired = assigned.Where(p => p.Type == (string)category.Tag).Select(p => tuningRowNodes[p]).ToArray();
                for (int i = 0; i < desired.Length; i++)
                {
                    var node = desired[i]; if (i < category.Items.Count && category.Items[i] == node) continue;
                    var old = categories.Values.FirstOrDefault(c => c.Items.Contains(node)); if (old != null) old.Items.Remove(node);
                    category.Items.Insert(i, node);
                }
            }
            // Moves to another category leave no orphan items in their former parent.
            foreach (var category in categories.Values) foreach (var node in category.Items.OfType<TreeViewItem>().Where(n => ((TuningEditor.Part)n.Tag).Type != (string)category.Tag).ToArray()) category.Items.Remove(node);
            foreach (var part in assigned) { TuningChoice choice; SetTuningCheck(part, tuningChoices.TryGetValue(Category(part), out choice) && choice.Enabled && choice.Part == part); }
            var pending = parts.Where(tuningEditor.Unassigned).ToArray();
            if (!pendingTuning.Items.Cast<TuningEditor.Part>().SequenceEqual(pending)) pendingTuning.ItemsSource = pending;
            if (geometryChanged) RefreshScene();
            return true;
        }

        static void DropTuning(FrameworkElement target, bool hold, Action<TuningEditor.Part> drop)
        {
            target.AllowDrop = true;
            var text = target as TextBlock;
            var panel = target as Panel;
            Brush normal = text != null ? text.Background : panel.Background;
            Action<Brush> setBackground = brush => {
                Window host = Window.GetWindow(target); while (host != null && !(host is Viewer)) host = host.Owner;
                var viewer = host as Viewer;
                if (brush == TuningDropBrush && viewer != null && viewer.tutorialSandbox) brush = TutorialAccent;
                if (text != null) text.Background = brush; else panel.Background = brush;
            };
            bool ready = false;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            timer.Tick += (s, e) => { timer.Stop(); ready = true; setBackground(TuningDropBrush); };
            target.DragEnter += (s, e) =>
            {
                if (!e.Data.GetDataPresent(typeof(TuningEditor.Part))) return;
                if (hold) timer.Start(); else { ready = true; setBackground(TuningDropBrush); }
                DragFeedback.Show(target, hold ? DropVisual.Waiting : DropVisual.Link, hold ? Ui.Text("Удерживайте для привязки linkedModels", "Hold to link in linkedModels") : Ui.Text("Перенести в ", "Move into ") + (text == null ? "VMT" : text.Text));
            };
            target.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(typeof(TuningEditor.Part)) && ready
                    ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            target.DragLeave += (s, e) => { timer.Stop(); ready = false; setBackground(normal); DragFeedback.Hide(target); };
            target.Drop += (s, e) =>
            {
                timer.Stop();
                var part = e.Data.GetData(typeof(TuningEditor.Part)) as TuningEditor.Part;
                if (ready && part != null) drop(part);
                ready = false; setBackground(normal);
                DragFeedback.ClearAll();
                e.Handled = true;
            };
            target.Unloaded += (s, e) => { timer.Stop(); DragFeedback.Hide(target); };
        }

        void AddPartLists(Grid row, TuningEditor.Part part)
        {
            var turnOff = new StackPanel();
            var linked = new StackPanel { Background = Brushes.Transparent, MinHeight = 22,
                ToolTip = Ui.Text("Перетащите сюда связанную деталь", "Drop a linked part here") };
            AddTuningCell(row, turnOff);
            AddTuningCell(row, linked);
            AttachTuningLinkDrop(linked, part);
            MarkTutorialAnchor(linked, "practice-link-" + part.Model);
            var bones = new StackPanel();
            turnOff.Children.Add(bones);
            Action updateBones = null;
            updateBones = () =>
            {
                bones.Children.Clear();
                foreach (string bone in TuningEditor.Names(part.TurnOff))
                    bones.Children.Add(Removable(bone, null, () =>
                    {
                        part.TurnOff = String.Join(", ", TuningEditor.Names(part.TurnOff).Where(value => value != bone));
                        updateBones();
                        TuningGeometryEdited(part);
                    }));
            };
            updateBones();
            DockPanel addBone = null;
            addBone = BonePicker(null, bone =>
            {
                if (bone.Length == 0) return;
                part.TurnOff = String.Join(", ", TuningEditor.Names(part.TurnOff).Concat(new[] { bone }).Distinct(StringComparer.OrdinalIgnoreCase));
                var input = addBone.Children.OfType<TextBox>().Single(); input.Clear(); input.Tag = "";
                updateBones();
                TuningGeometryEdited(part);
            });
            addBone.ToolTip = Ui.Text("Выберите кость для отключения; она добавится сразу. Ввод вручную — Enter.", "Choose a bone to hide; it is added immediately. For manual input press Enter.");
            turnOff.Children.Add(addBone);

            foreach (string model in TuningEditor.Names(part.Linked))
            {
                var linkedRow = LinkedColumns();
                var removeLink = Button("×", () =>
                    {
                        tuningEditor.Unlink(part, model);
                        TuningGeometryEdited(part);
                        TutorialPerformed("unlink", model);
                    });
                removeLink.Padding = new Thickness(3, 0, 3, 0);
                removeLink.ToolTip = Ui.Text("Убрать связь с моделью", "Unlink model");
                Grid.SetColumn(removeLink, 2); linkedRow.Children.Add(removeLink);
                var linkedBone = BonePicker(tuningEditor.LinkedBone(model) ?? part.Bone, bone => { tuningEditor.SetLinkBone(model, bone); TutorialPerformed("mirrorBone", bone); });
                MarkTutorialAnchor(linkedBone.Children.OfType<TextBox>().Single(), "practice-linkBone-" + model);
                Grid.SetColumn(linkedBone, 1); linkedRow.Children.Add(linkedBone);
                if (removeLink != null) MarkTutorialAnchor(removeLink, "practice-unlink-" + model);
                var label = new TextBlock { Text = model, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                var linkedName = new Border { Background = Brushes.Transparent, Child = label, Padding = new Thickness(4, 1, 4, 1), Cursor = Cursors.SizeAll, Tag = "TuningDragName" }; linkedRow.Children.Add(linkedName);
                label.ToolTip = Ui.Text("Перетащите к другой детали, чтобы добавить общую ссылку",
                    "Drag to another part to add a shared reference");
                Point? dragStart = null;
                linkedName.ToolTip = label.ToolTip;
                linkedName.PreviewMouseLeftButtonUp += (s, e) => { dragStart = null; if (linkedName.IsMouseCaptured) linkedName.ReleaseMouseCapture(); };
                linkedName.LostMouseCapture += (s, e) => { if (!linkedName.IsMouseCaptured) dragStart = null; };
                linkedName.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    dragStart = e.GetPosition(label);
                    if (!linkedName.CaptureMouse()) { dragStart = null; return; }
                    var importedPart = tuningEditor.PreviewParts.FirstOrDefault(item =>
                        String.Equals(item.Model, model, StringComparison.OrdinalIgnoreCase));
                    SelectTuningPart(new TuningEditor.Part
                    {
                        Model = model,
                        FilePath = importedPart == null ? null : importedPart.FilePath,
                        Bone = tuningEditor.LinkedBone(model) ?? part.Bone
                    });
                };
                linkedName.PreviewMouseMove += (s, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed || !dragStart.HasValue) return;
                    Vector delta = e.GetPosition(label) - dragStart.Value;
                    if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    var child = tuningEditor.PreviewParts.FirstOrDefault(item =>
                        String.Equals(item.Model, model, StringComparison.OrdinalIgnoreCase)) ??
                        new TuningEditor.Part { Model = model, Bone = tuningEditor.LinkedBone(model) ?? part.Bone };
                    dragStart = null;
                    if (linkedName.IsMouseCaptured) linkedName.ReleaseMouseCapture();
                    try { DragFeedback.Drag(linkedName, child, DragDropEffects.Move | DragDropEffects.Link); } finally { DragFeedback.ClearAll(); }
                };
                linked.Children.Add(linkedRow);
            }

        }

        Grid TuningTableRow()
        {
            var row = new Grid { Background = Brushes.Transparent };
            row.SetBinding(FrameworkElement.WidthProperty, new Binding("Width") { Source = tuningTableSize });
            foreach (double width in new[] { 235.0, 145, 120, 122, 135, 270 })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            return row;
        }

        static FrameworkElement EditorColumnHeading(string title, string xml)
        {
            var panel = new StackPanel { ToolTip = title + " · " + xml, Margin = new Thickness(1, 4, 1, 6) };
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = xml, FontSize = 11, Foreground = Brushes.DarkGray, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) }); return panel;
        }

        static void AddTuningCell(Grid row, FrameworkElement cell)
        {
            cell.Margin = new Thickness(2, 0, 2, 1);
            cell.VerticalAlignment = VerticalAlignment.Center;
            var text = cell as TextBlock;
            if (text != null) { text.TextTrimming = TextTrimming.CharacterEllipsis; text.ToolTip = text.Text; }
            var field = cell as TextBox;
            if (field != null) { field.VerticalContentAlignment = VerticalAlignment.Center; field.Padding = new Thickness(3, 1, 3, 1); }
            Grid.SetColumn(cell, row.Children.Count);
            row.Children.Add(cell);
        }

        static Grid LinkedColumns()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return grid;
        }

        ContextMenu TuningPartMenu(Func<TuningEditor.Part> selected)
        {
            var menu = StudioTheme.PopupMenu(null);
            AddMenu(menu, Ui.Text("Переместить в «Без категории»", "Move to Unassigned"), () => UnassignTuningPart(selected()));
            return menu;
        }

        void DeleteTuningKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || Keyboard.FocusedElement is TextBox || Keyboard.Modifiers != ModifierKeys.None) return;
            var part = sender == pendingTuning ? pendingTuning.SelectedItem as TuningEditor.Part :
                (tuningTree.SelectedItem as TreeViewItem) == null ? null : ((TreeViewItem)tuningTree.SelectedItem).Tag as TuningEditor.Part;
            if (part == null) return;
            UnassignTuningPart(part); e.Handled = true;
        }

        void UnassignTuningPart(TuningEditor.Part part)
        {
            if (part == null || tuningEditor == null) return;
            if (isolatedTuning != null && isolatedTuning.Part == part) ToggleIsolation();
            EnsureEditBaseline();
            tuningEditor.UnassignPart(part);
            RefreshCarcolsPreview();
        }

        DockPanel BonePicker(string selected, Action<string> changed, Action<string> highlight = null)
        {
            bool teachingField = tutorialSandbox;
            var panel = new DockPanel();
            var field = new TextBox { Text = selected ?? "", Tag = selected ?? "", VerticalContentAlignment = VerticalAlignment.Center };
            var arrow = new Button { Content = "▾", Width = 18, Padding = new Thickness(0), Focusable = false,
                ToolTip = Ui.Text("Выбрать кость модели", "Choose a model bone") };
            DockPanel.SetDock(arrow, Dock.Right); panel.Children.Add(arrow);
            var matches = new ListBox { Background = StudioTheme.Panel, Foreground = Brushes.WhiteSmoke,
                MaxHeight = 190, MinWidth = 165, Focusable = false };
            StudioTheme.PopupListWheel(matches);
            var itemStyle = new Style(typeof(ListBoxItem)); itemStyle.Setters.Add(new Setter(Control.FocusableProperty, false));
            matches.ItemContainerStyle = itemStyle;
            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = panel, StaysOpen = false,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, Child = matches
            };
            panel.Children.Add(popup); panel.Children.Add(field);
            popup.Closed += (s, e) => { if (highlight != null) highlight(panel.IsKeyboardFocusWithin ? field.Text.Trim() : null); };
            Action<bool> filter = all =>
            {
                string query = all ? "" : field.Text.Trim();
                matches.ItemsSource = tuningEditor.bones
                    .Where(bone => bone.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(bone => bone.StartsWith(query, StringComparison.OrdinalIgnoreCase)).ToArray();
                matches.SelectedIndex = -1;
                popup.IsOpen = matches.Items.Count > 0;
            };
            Action commit = () =>
            {
                if (tutorialSandbox && !teachingField) return;
                popup.IsOpen = false;
                string value = field.Text.Trim();
                if (value != (string)field.Tag) { field.Tag = value; if (changed != null) changed(value); }
                popup.IsOpen = false;
                if (highlight != null) highlight(value);
            };
            bool picking = false;
            Action pick = () =>
            {
                var choice = matches.SelectedItem as string;
                if (choice == null) return;
                picking = true;
                try { field.Text = choice; } finally { picking = false; }
                commit();
            };
            arrow.Click += (s, e) => { if (popup.IsOpen) popup.IsOpen = false; else { field.Focus(); filter(true); } };
            field.GotKeyboardFocus += (s, e) => { if (highlight != null) highlight(field.Text.Trim()); };
            field.TextChanged += (s, e) => { if (!picking && field.IsKeyboardFocusWithin) filter(false); };
            field.LostKeyboardFocus += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
            { if (!(tutorialSandbox && !teachingField) && panel.IsLoaded && !panel.IsKeyboardFocusWithin && !matches.IsKeyboardFocusWithin && !matches.IsMouseOver) { commit(); if (highlight != null) highlight(null); } }));
            panel.MouseEnter += (s, e) => { if (highlight != null) highlight(field.Text.Trim()); };
            panel.MouseLeave += (s, e) => { if (highlight != null && !field.IsKeyboardFocused && !matches.IsMouseOver) highlight(null); };
            matches.MouseMove += (s, e) =>
            { if (highlight == null) return; var item = ItemsControl.ContainerFromElement(matches, e.OriginalSource as DependencyObject) as ListBoxItem; if (item != null) highlight(item.Content as string); };
            matches.PreviewMouseLeftButtonDown += (s, e) =>
            {
                var row = ItemsControl.ContainerFromElement(matches, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (row == null) return;
                matches.SelectedItem = row.Content;
                pick();
                e.Handled = true;
            };
            field.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
                else if (e.Key == Key.Enter) { if (popup.IsOpen && matches.SelectedItem != null) pick(); else commit(); e.Handled = true; }
                else if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    if (!popup.IsOpen) filter(true);
                    matches.SelectedIndex = Math.Max(0, Math.Min(matches.Items.Count - 1, matches.SelectedIndex + (e.Key == Key.Down ? 1 : -1)));
                    matches.ScrollIntoView(matches.SelectedItem);
                    if (highlight != null) highlight(matches.SelectedItem as string);
                    e.Handled = true;
                }
            };
            matches.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                if (e.Key == Key.Enter) pick(); else popup.IsOpen = false;
                e.Handled = true;
            };
            panel.Unloaded += (s, e) => { popup.IsOpen = false; if (highlight != null) highlight(null); };
            return panel;
        }

        static DockPanel Field(string label, UIElement editor, Button action = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            if (action != null)
            {
                action.Margin = new Thickness(3, 0, 0, 0);
                action.Padding = new Thickness(4, 0, 4, 0);
                DockPanel.SetDock(action, Dock.Right);
                row.Children.Add(action);
            }
            if (label != null)
                row.Children.Add(new TextBlock { Text = label, MaxWidth = 112, Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            if (editor != null) row.Children.Add(editor);
            return row;
        }

        static DockPanel Removable(string label, UIElement editor, Action remove)
        {
            var close = Button("×", remove);
            close.ToolTip = Ui.Text("Удалить из списка", "Remove from list");
            return Field(label, editor, close);
        }

        void TuningGeometryEdited(TuningEditor.Part part)
        {
            hoverTuningCache.Remove(part);
            highlightedTuning = null;
            RefreshCarcolsPreview();
            TuningChoice choice;
            if (tuningChoices.TryGetValue(Category(part), out choice) && choice.Part == part && choice.Enabled)
                SetTuningPart(part, true);
            else RefreshScene();
        }

        void AddTuningHighlight(string level, List<Vehicle.Piece> visible, List<Vehicle.Piece> attachments)
        {
            outlineModels.Clear();
            if (collisionOwner == vehicle && !String.IsNullOrWhiteSpace(collisionBone))
            { outlineModels.AddRange(collisionModels); return; }
            var part = hoveredTuningPart;
            if (part == null || tuningEditor == null || loading || hideUnboundGeometry || showHoverOutline.IsChecked != true) return;
            TuningChoice choice;
            bool active = tuningChoices.TryGetValue(Category(part), out choice) &&
                choice.Part == part && choice.Enabled;
            if (IsIsolated && isolatedTuning != null && isolatedTuning.Part == part) choice = isolatedTuning;
            else if (!active)
            {
                if (highlightedTuning == null)
                {
                    return;
                }
                choice = highlightedTuning;
            }
            if (choice.Livery != null)
            {
                foreach (var piece in visible.Concat(attachments).Where(piece => piece.LiveryMesh != null))
                    outlineModels.Add(StanceModel(new GeometryModel3D(piece.LiveryMesh, null), piece));
                return;
            }
            List<Vehicle.Piece> pieces;
            if (!choice.Pieces.TryGetValue(level, out pieces) || pieces.Count == 0)
            {
                if (active || IsIsolated) return;
                pieces = choice.Pieces.Values.FirstOrDefault(items => items.Count > 0);
                if (pieces == null) return;
            }
            foreach (var piece in pieces)
            {
                if (active && !IsIsolated && IsBoneHidden(piece.Bone)) continue;
                if (IsIsolated && !visible.Contains(piece)) continue;
                outlineModels.Add(StanceModel(piece.Model, piece));
            }
        }
        sealed class OutlineMesh
        {
            internal readonly Point3D[] Points;
            internal readonly int[] Triangles;
            internal readonly Dictionary<Tuple<int, int>, List<int>> Edges = new Dictionary<Tuple<int, int>, List<int>>();

            internal OutlineMesh(MeshGeometry3D mesh)
            {
                // Merge coincident vertices so UV seams do not become outlines.
                var pointIds = new Dictionary<Point3D, int>();
                var ids = new int[mesh.Positions.Count];
                for (int i = 0; i < ids.Length; i++)
                {
                    Point3D p = mesh.Positions[i];
                    int id;
                    if (!pointIds.TryGetValue(p, out id)) pointIds.Add(p, id = pointIds.Count);
                    ids[i] = id;
                }
                Points = new Point3D[pointIds.Count];
                foreach (var point in pointIds) Points[point.Value] = point.Key;
                Triangles = mesh.TriangleIndices.Select(index => ids[index]).ToArray();
                for (int i = 0; i < Triangles.Length; i += 3)
                    for (int side = 0; side < 3; side++)
                    {
                        int a = Triangles[i + side], b = Triangles[i + (side + 1) % 3];
                        if (a == b) continue;
                        var key = Tuple.Create(Math.Min(a, b), Math.Max(a, b));
                        List<int> faces;
                        if (!Edges.TryGetValue(key, out faces)) Edges.Add(key, faces = new List<int>(2));
                        faces.Add(i / 3);
                    }
            }
        }

        void DrawTuningOutline()
        {
            if (outlineModels.Count == 0 || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0)
            {
                outlineHalo.Data = outlineStroke.Data = null;
                return;
            }
            var forward = camera.LookDirection;
            forward.Normalize();
            var right = Vector3D.CrossProduct(forward, camera.UpDirection);
            right.Normalize();
            var up = Vector3D.CrossProduct(right, forward);
            double width = viewport.ActualWidth, height = viewport.ActualHeight;
            bool ortho = viewport.Camera == orthographic;
            double scale = width / (ortho ? orthographic.Width : 2 * Math.Tan(camera.FieldOfView * Math.PI / 360));
            var geometry = new StreamGeometry();
            using (var draw = geometry.Open())
                foreach (var model in outlineModels)
                {
                    var source = (MeshGeometry3D)model.Geometry;
                    OutlineMesh mesh;
                    if (!outlineMeshes.TryGetValue(source, out mesh))
                        outlineMeshes.Add(source, mesh = new OutlineMesh(source));
                    var world = mesh.Points.Select(p => model.Transform.Transform(p)).ToArray();
                    var screen = new Point[world.Length];
                    var depth = new double[world.Length];
                    for (int i = 0; i < world.Length; i++)
                    {
                        var offset = world[i] - camera.Position;
                        depth[i] = Vector3D.DotProduct(offset, forward);
                        double factor = ortho ? scale : scale / Math.Max(camera.NearPlaneDistance, depth[i]);
                        screen[i] = new Point(width / 2 + Vector3D.DotProduct(offset, right) * factor,
                            height / 2 - Vector3D.DotProduct(offset, up) * factor);
                    }
                    var front = new bool[mesh.Triangles.Length / 3];
                    for (int i = 0; i < front.Length; i++)
                    {
                        var a = world[mesh.Triangles[3 * i]];
                        var b = world[mesh.Triangles[3 * i + 1]];
                        var c = world[mesh.Triangles[3 * i + 2]];
                        front[i] = Vector3D.DotProduct(Vector3D.CrossProduct(b - a, c - a),
                            ortho ? -forward : camera.Position - a) > 0;
                    }
                    foreach (var edge in mesh.Edges)
                    {
                        int a = edge.Key.Item1, b = edge.Key.Item2;
                        if (depth[a] < camera.NearPlaneDistance || depth[b] < camera.NearPlaneDistance ||
                            !edge.Value.Any(face => front[face]) ||
                            (edge.Value.Count > 1 && edge.Value.All(face => front[face]))) continue;
                        draw.BeginFigure(screen[a], false, false);
                        draw.LineTo(screen[b], true, false);
                    }
                }
            geometry.Freeze();
            outlineHalo.Data = outlineStroke.Data = geometry;
        }

    }
}
