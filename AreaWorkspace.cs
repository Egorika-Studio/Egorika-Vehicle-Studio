using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class WorkspacePane
        {
            internal string Id, Kind, Name, ContentKind;
            internal int Position;
            internal Border Frame;
            internal Grid Surface;
            internal ContentControl Body;
            internal FrameworkElement Content;
            internal TextBlock Caption;
            internal Button EditorButton;
            internal ContentControl HeaderTools;
            internal Window Floating;
            internal readonly Dictionary<string, FrameworkElement> Editors = new Dictionary<string, FrameworkElement>();
        }

        sealed class AreaNode
        {
            internal string Pane;
            internal bool Vertical;
            internal double Ratio = 0.5;
            internal AreaNode First, Second;
            internal bool Leaf { get { return Pane != null; } }
        }

        sealed class AreaHost
        {
            internal Window Window;
            internal Grid Canvas;
            internal AreaNode Root;
            internal string Maximized;
            internal bool SuppressClose;
            internal WindowState LastWindowState = WindowState.Normal;
        }

        sealed class AreaDivider { internal AreaNode Node; internal Grid Grid; }
        readonly Dictionary<string, FrameworkElement> mainAreaEditors = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<FrameworkElement, FrameworkElement> areaHeaderTools = new Dictionary<FrameworkElement, FrameworkElement>();
        readonly List<AreaHost> areaHosts = new List<AreaHost>();
        readonly List<AreaDivider> areaDividers = new List<AreaDivider>();
        AreaHost mainAreaHost;
        bool renderingAreas, restoringAreas, closingAreaOwner;
        event Action AreaStateChanged;
        internal static readonly string[] AreaKinds = { "viewport", "objects", "tuning", "xml", "stance", "variations", "variationsXml", "uv", "wheels", "wheelEditor", "wheelXml" };

        static string AreaName(string kind)
        {
            switch (kind)
            {
                case "viewport": return Ui.Text("3D-вид", "3D Viewport");
                case "objects": return Ui.Text("Объекты", "Objects");
                case "tuning": return Ui.Text("Редактор carcols", "Carcols editor");
                case "xml": return Ui.Text("Предпросмотр carcols", "Carcols preview");
                case "stance": return Ui.Text("Подвеска", "Suspension");
                case "variations": return "Carvariations editor";
                case "variationsXml": return "Carvariations preview";
                case "uv": return Ui.Text("Шаблон ливреи", "Livery Template");
                case "wheels": return Ui.Text("Колёса", "Wheels");
                case "wheelEditor": return Ui.Text("Редактор паков", "Pack editor");
                case "wheelXml": return Ui.Text("Предпросмотр meta пака", "Pack meta preview");
                default: throw new InvalidDataException("Unknown area editor.");
            }
        }

        static Button AreaButton(string text, string tip, Action action)
        {
            var button = new Button { Content = text, ToolTip = tip, Width = 22, Height = 22, Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(0) };
            var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(65, 65, 65)))); template.Triggers.Add(hover);
            button.Template = template; button.Click += (s, e) => action(); return button;
        }

        static FrameworkElement AreaEditorGlyph(string kind, bool dropdown = true)
        {
            string icon = kind == "viewport" ? "3D" : kind == "uv" ? "ViewGrid" : kind == "wheels" || kind == "wheelEditor" ? "wheel" : kind == "objects" ? "ViewList" : kind == "tuning" || kind == "variations" ? "Properties" : kind == "stance" ? "suspension" : "Code";
            if (!dropdown) return StudioIcons.Image(icon);
            var content = new DockPanel(); var arrow = StudioIcons.Image("ChevronDown", 8); arrow.Margin = new Thickness(3, 0, 0, 0); arrow.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(arrow, Dock.Right); content.Children.Add(arrow); content.Children.Add(StudioIcons.Image(icon)); return content;
        }

        void AddPane(string title, FrameworkElement content, int position)
        {
            string kind = AreaKinds[position]; mainAreaEditors[kind] = content;
            CreateArea(kind, position, null);
        }

        WorkspacePane CreateArea(string kind, int position, string id)
        {
            kind = ReleaseFeatures.Editor(kind);
            var pane = new WorkspacePane { Id = id ?? Guid.NewGuid().ToString("N"), Kind = kind, Name = AreaName(kind), Position = position };
            var layout = new DockPanel { Background = StudioTheme.Panel };
            var header = new DockPanel { Background = StudioTheme.Header, Height = 27, LastChildFill = true };
            DockPanel.SetDock(header, Dock.Top); layout.Children.Add(header);
            Button chooser = null, options = null;
            chooser = AreaButton("▣", Ui.Text("Тип редактора", "Editor type"), () =>
            {
                OpenEditorSelector(chooser, pane);
            });
            chooser.Width = 33; chooser.Height = 23; chooser.Margin = new Thickness(3, 2, 2, 2); chooser.Content = AreaEditorGlyph(kind); pane.EditorButton = chooser;
            DockPanel.SetDock(chooser, Dock.Left); header.Children.Add(chooser);
            options = AreaButton("≡", Ui.Text("Параметры области", "Area options"), () => OpenAreaMenu(pane, options));
            options.Content = StudioIcons.Image("More", 14);
            MarkTutorialAnchor(options, "areaMenu");
            options.Margin = new Thickness(0, 2, 2, 2);
            DockPanel.SetDock(options, Dock.Right); header.Children.Add(options);
            var tutorial = AreaButton("?", TutorialText.Get("menu"), () => OpenPaneTutorial(pane.Kind));
            MarkTutorialAnchor(tutorial, "areaHelp");
            DockPanel.SetDock(tutorial, Dock.Right); header.Children.Add(tutorial);
            pane.Caption = new TextBlock { Text = pane.Name, Margin = new Thickness(3, 0, 7, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            DockPanel.SetDock(pane.Caption, Dock.Left);
            header.Children.Add(pane.Caption);
            pane.HeaderTools = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
            header.Children.Add(pane.HeaderTools);
            pane.Body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            layout.Children.Add(pane.Body);
            pane.Surface = new Grid { ClipToBounds = true }; pane.Surface.Children.Add(layout);
            pane.Frame = new Border { Child = pane.Surface, Background = StudioTheme.Panel, BorderBrush = new SolidColorBrush(Color.FromRgb(24, 24, 24)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), MinWidth = 64, MinHeight = 48 };
            pane.Frame.MouseRightButtonUp += (s, e) =>
            {
                var point = e.GetPosition(pane.Frame);
                if (point.Y <= 27 || point.X < 4 || point.Y > pane.Frame.ActualHeight - 4 || point.X > pane.Frame.ActualWidth - 4) { OpenAreaMenu(pane, pane.Frame); e.Handled = true; }
            };
            Point? start = null;
            pane.Caption.MouseLeftButtonDown += (s, e) => start = e.GetPosition(pane.Caption);
            pane.Caption.MouseLeftButtonUp += (s, e) => start = null;
            pane.Caption.MouseMove += (s, e) =>
            {
                if (!start.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(pane.Caption) - start.Value).Length < 6) return;
                start = null; DragFeedback.Drag(pane.Caption, new DataObject(typeof(WorkspacePane), pane), DragDropEffects.Move);
            };
            header.AllowDrop = true;
            header.Drop += (s, e) => { var source = e.Data.GetData(typeof(WorkspacePane)) as WorkspacePane; if (source != null && source != pane && panes.Contains(source)) SwapPanes(source, pane); };
            foreach (bool right in new[] { false, true }) AddAreaCorner(pane, right);
            panes.Add(pane); return pane;
        }

        void AddAreaCorner(WorkspacePane pane, bool right)
        {
            var corner = new Border { Width = 9, Height = 9, Background = Brushes.Transparent, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.Cross, ToolTip = Ui.Text("Перетащите: разделить или объединить · Ctrl: обмен · Shift: отдельное окно", "Drag: split or join · Ctrl: swap · Shift: new window") };
            pane.Surface.Children.Add(corner);
            Point? start = null; Line guide = null;
            Action cancel = () => { start = null; if (guide != null) pane.Surface.Children.Remove(guide); guide = null; if (corner.IsMouseCaptured) corner.ReleaseMouseCapture(); };
            corner.MouseLeftButtonDown += (s, e) => { start = e.GetPosition(pane.Frame); corner.CaptureMouse(); e.Handled = true; };
            corner.MouseMove += (s, e) =>
            {
                if (!start.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
                var point = e.GetPosition(pane.Frame); var delta = point - start.Value;
                if (delta.Length < 8) return;
                if (guide == null) { guide = new Line { Stroke = Brushes.CornflowerBlue, StrokeThickness = 1, IsHitTestVisible = false }; pane.Surface.Children.Add(guide); }
                bool vertical = Math.Abs(delta.X) > Math.Abs(delta.Y);
                guide.X1 = vertical ? point.X : 0; guide.X2 = vertical ? point.X : pane.Frame.ActualWidth;
                guide.Y1 = vertical ? 23 : point.Y; guide.Y2 = vertical ? pane.Frame.ActualHeight : point.Y;
            };
            corner.MouseLeftButtonUp += (s, e) =>
            {
                if (!start.HasValue) return;
                var point = e.GetPosition(pane.Frame); var delta = point - start.Value;
                var screen = pane.Frame.PointToScreen(point); cancel(); e.Handled = true;
                if (delta.Length < 8) return;
                var target = AreaAtScreen(screen);
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) { FloatPane(pane); return; }
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { if (target != null && target != pane) SwapPanes(pane, target); return; }
                if (target != null && target != pane)
                {
                    JoinAreas(pane, target);
                    return;
                }
                if (point.X >= 0 && point.Y >= 23 && point.X <= pane.Frame.ActualWidth && point.Y <= pane.Frame.ActualHeight)
                {
                    bool vertical = Math.Abs(delta.X) > Math.Abs(delta.Y);
                    SplitArea(pane, vertical, vertical ? point.X / pane.Frame.ActualWidth : point.Y / pane.Frame.ActualHeight);
                }
            };
            corner.LostMouseCapture += (s, e) => { if (start.HasValue) cancel(); };
        }

        void InitializeAreaWorkspace()
        {
            mainAreaHost = new AreaHost { Canvas = workspace }; areaHosts.Add(mainAreaHost); SetDefaultAreaTree(0.75, 2.0 / 3);
            PreviewKeyDown += (s, e) =>
            {
                if (!TutorialActive && e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
                { var pane = AreaUnderMouse(); if (pane != null) { MaximizeArea(pane); e.Handled = true; } }
            };
            try
            {
                string path = tutorialSandbox ? null : StudioPaths.Setting("area-layout.xml");
                if (!tutorialSandbox && !Environment.GetCommandLineArgs().Contains("--check") && File.Exists(path)) using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) RestoreAreaLayout(XElement.Load(reader));
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); ResetWorkspace(); }
            InitializeWorkspaceTabs();
            Loaded += (s, e) => { foreach (var host in areaHosts.Where(host => host.Window != null).ToArray()) if (!host.Window.IsVisible) { host.Window.Owner = this; host.Window.Show(); } };
        }

        static AreaNode LeafArea(WorkspacePane pane) { return new AreaNode { Pane = pane.Id }; }
        static IEnumerable<string> AreaIds(AreaNode node) { return node == null ? Enumerable.Empty<string>() : node.Leaf ? new[] { node.Pane } : AreaIds(node.First).Concat(AreaIds(node.Second)); }
        static AreaNode FindArea(AreaNode node, string id) { return node == null ? null : node.Leaf ? node.Pane == id ? node : null : FindArea(node.First, id) ?? FindArea(node.Second, id); }
        static AreaNode ParentArea(AreaNode node, string id) { return node == null || node.Leaf ? null : node.First.Pane == id || node.Second.Pane == id ? node : ParentArea(node.First, id) ?? ParentArea(node.Second, id); }
        AreaHost HostOf(WorkspacePane pane) { return areaHosts.FirstOrDefault(host => FindArea(host.Root, pane.Id) != null); }
        WorkspacePane AreaAtScreen(Point point)
        {
            return panes.FirstOrDefault(pane => pane.Frame.IsVisible && pane.Frame.ActualWidth > 0 && new Rect(pane.Frame.PointToScreen(new Point()), pane.Frame.RenderSize).Contains(point));
        }
        WorkspacePane AreaUnderMouse() { return panes.FirstOrDefault(pane => pane.Frame.IsMouseOver); }

        void SetDefaultAreaTree(double column, double row)
        {
            var ordered = panes.Take(4).OrderBy(pane => pane.Position).ToArray();
            mainAreaHost.Root = new AreaNode { Vertical = true, Ratio = column,
                First = new AreaNode { Vertical = false, Ratio = row, First = LeafArea(ordered[0]), Second = LeafArea(ordered[2]) },
                Second = new AreaNode { Vertical = false, Ratio = row, First = LeafArea(ordered[1]), Second = LeafArea(ordered[3]) } };
            RenderAreas();
        }

        void SyncAreaRatios()
        {
            // The tutorial rail temporarily reduces content space; never persist those constrained measurements.
            if (TutorialActive) return;
            foreach (var divider in areaDividers)
            {
                double first = divider.Node.Vertical ? divider.Grid.ColumnDefinitions[0].ActualWidth : divider.Grid.RowDefinitions[0].ActualHeight;
                double last = divider.Node.Vertical ? divider.Grid.ColumnDefinitions[2].ActualWidth : divider.Grid.RowDefinitions[2].ActualHeight;
                if (first + last > 1) divider.Node.Ratio = Math.Max(0.001, Math.Min(0.999, first / (first + last)));
            }
        }

        void RenderAreas()
        {
            if (renderingAreas) return;
            renderingAreas = true;
            try
            {
                foreach (var pane in panes) { pane.Body.Content = null; pane.HeaderTools.Content = null; }
                foreach (var tools in areaHeaderTools.Values) { var parent = tools.Parent as ContentControl; if (parent != null) parent.Content = null; }
                foreach (var editor in areaHeaderTools.Keys.Where(editor => !mainAreaEditors.Values.Contains(editor) && !panes.Any(pane => pane.Content == editor || pane.Editors.Values.Contains(editor)) && !CachedWorkspaceEditor(editor)).ToArray()) areaHeaderTools.Remove(editor);
                foreach (var pane in panes) { var parent = pane.Frame.Parent as Panel; if (parent != null) parent.Children.Remove(pane.Frame); }
                foreach (var host in areaHosts) host.Canvas.Children.Clear();
                areaDividers.Clear(); var used = new HashSet<string>();
                foreach (var host in areaHosts)
                {
                    var root = host.Maximized != null && FindArea(host.Root, host.Maximized) != null ? new AreaNode { Pane = host.Maximized } : host.Root;
                    if (root != null) host.Canvas.Children.Add(BuildAreaNode(root, host, used));
                }
            }
            finally { renderingAreas = false; }
            UpdateAreaCopies();
        }

        void RefreshAreaHeader(WorkspacePane pane)
        {
            FrameworkElement tools;
            if (!areaHeaderTools.TryGetValue(pane.Content, out tools))
            {
                FrameworkElement current = pane.Content;
                while (current is ContentControl && ((ContentControl)current).Content is FrameworkElement) current = (FrameworkElement)((ContentControl)current).Content;
                var panel = current as Panel;
                tools = panel == null ? null : panel.Children.OfType<FrameworkElement>().FirstOrDefault(child => Object.Equals(child.Tag, "AreaHeader"));
                if (tools != null) { panel.Children.Remove(tools); areaHeaderTools[pane.Content] = tools; }
            }
            pane.HeaderTools.Content = tools; pane.Caption.Visibility = tools == null ? Visibility.Visible : Visibility.Collapsed;
        }

        void RefreshTuningAreaHeader()
        {
            areaHeaderTools.Remove(editorSlot);
            foreach (var pane in panes.Where(p => p.Content == editorSlot)) { pane.HeaderTools.Content = null; RefreshAreaHeader(pane); }
        }

        FrameworkElement BuildAreaNode(AreaNode node, AreaHost host, HashSet<string> used)
        {
            if (node.Leaf)
            {
                var pane = panes.First(item => item.Id == node.Pane); pane.Name = AreaName(pane.Kind); pane.Caption.Text = pane.Name; pane.EditorButton.Content = AreaEditorGlyph(pane.Kind); pane.Floating = host.Window;
                FrameworkElement primary;
                if (!used.Contains(pane.Kind) && mainAreaEditors.TryGetValue(pane.Kind, out primary)) { pane.Content = primary; used.Add(pane.Kind); }
                else if (pane.Content == null || pane.ContentKind != pane.Kind || mainAreaEditors.Values.Contains(pane.Content))
                {
                    FrameworkElement cached;
                    pane.Content = pane.Editors.TryGetValue(pane.Kind, out cached) ? cached : CreateAreaEditorCopy(pane.Kind);
                    pane.Editors[pane.Kind] = pane.Content;
                }
                pane.ContentKind = pane.Kind;
                RefreshAreaHeader(pane);
                pane.Body.Content = pane.Content; return pane.Frame;
            }
            var grid = new Grid();
            if (node.Vertical)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(node.Ratio, GridUnitType.Star), MinWidth = 64 });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - node.Ratio, GridUnitType.Star), MinWidth = 64 });
            }
            else
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(node.Ratio, GridUnitType.Star), MinHeight = 48 });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3) });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - node.Ratio, GridUnitType.Star), MinHeight = 48 });
            }
            var first = BuildAreaNode(node.First, host, used); var second = BuildAreaNode(node.Second, host, used); grid.Children.Add(first); grid.Children.Add(second);
            var splitter = new GridSplitter { Background = StudioTheme.Background, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                ResizeDirection = node.Vertical ? GridResizeDirection.Columns : GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            if (node.Vertical) { Grid.SetColumn(second, 2); Grid.SetColumn(splitter, 1); splitter.Width = 3; }
            else { Grid.SetRow(second, 2); Grid.SetRow(splitter, 1); splitter.Height = 3; }
            grid.Children.Add(splitter); areaDividers.Add(new AreaDivider { Node = node, Grid = grid });
            splitter.DragCompleted += (s, e) => { SyncAreaRatios(); PersistAreaLayout(); };
            splitter.MouseRightButtonUp += (s, e) =>
            {
                string id = AreaIds(node.First).First(); var pane = panes.First(item => item.Id == id); OpenAreaMenu(pane, splitter); e.Handled = true;
            };
            return grid;
        }

        void ChangeAreaEditor(WorkspacePane pane, string kind)
        {
            if (!AreaKinds.Contains(kind) || !ReleaseFeatures.EditorAvailable(kind)) return;
            if (pane.Content != null && pane.ContentKind != null && !mainAreaEditors.Values.Contains(pane.Content)) pane.Editors[pane.ContentKind] = pane.Content;
            SyncAreaRatios(); pane.Kind = kind; RenderAreas(); PersistAreaLayout();
        }

        void SplitArea(WorkspacePane pane, bool vertical, double ratio)
        {
            if (panes.Count >= 32) return;
            if (vertical && pane.Frame.ActualWidth > 0 && pane.Frame.ActualWidth < 160 || !vertical && pane.Frame.ActualHeight > 0 && pane.Frame.ActualHeight < 120) return;
            SyncAreaRatios(); var host = HostOf(pane); if (host == null) return; host.Maximized = null;
            var leaf = FindArea(host.Root, pane.Id); var copy = CreateArea(pane.Kind, panes.Count, null);
            leaf.Pane = null; leaf.Vertical = vertical; leaf.Ratio = Math.Max(0.1, Math.Min(0.9, ratio)); leaf.First = LeafArea(pane); leaf.Second = LeafArea(copy);
            RenderAreas(); PersistAreaLayout();
        }

        void BeginAreaSplit(WorkspacePane pane, bool vertical)
        {
            var overlay = new Canvas { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Focusable = true, Cursor = Cursors.Cross };
            var line = new Line { Stroke = Brushes.CornflowerBlue, StrokeThickness = 1, IsHitTestVisible = false }; overlay.Children.Add(line);
            var hint = new TextBlock { Text = Ui.Text("Щелчок: разделить · Tab: направление · Esc: отмена", "Click: split · Tab: direction · Esc: cancel"), Background = StudioTheme.Background, Margin = new Thickness(5), FontSize = 10, IsHitTestVisible = false }; overlay.Children.Add(hint);
            pane.Surface.Children.Add(overlay); Point point = new Point(pane.Frame.ActualWidth / 2, pane.Frame.ActualHeight / 2);
            Action draw = () => { line.X1 = vertical ? point.X : 0; line.X2 = vertical ? point.X : pane.Frame.ActualWidth; line.Y1 = vertical ? 23 : point.Y; line.Y2 = vertical ? pane.Frame.ActualHeight : point.Y; };
            bool finished = false;
            Action cancel = () => { if (finished) return; finished = true; if (overlay.IsMouseCaptured) overlay.ReleaseMouseCapture(); pane.Surface.Children.Remove(overlay); };
            overlay.LostMouseCapture += (s, e) => cancel();
            overlay.MouseMove += (s, e) => { point = e.GetPosition(pane.Frame); draw(); };
            overlay.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { cancel(); e.Handled = true; } else if (e.Key == Key.Tab) { vertical = !vertical; draw(); e.Handled = true; } };
            overlay.MouseLeftButtonDown += (s, e) =>
            {
                point = e.GetPosition(pane.Frame); cancel(); e.Handled = true;
                if (point.X >= 0 && point.Y >= 23 && point.X <= pane.Frame.ActualWidth && point.Y <= pane.Frame.ActualHeight)
                    SplitArea(pane, vertical, vertical ? point.X / pane.Frame.ActualWidth : point.Y / pane.Frame.ActualHeight);
            };
            overlay.MouseRightButtonDown += (s, e) => { cancel(); e.Handled = true; };
            Dispatcher.BeginInvoke(new Action(() => { overlay.Focus(); overlay.CaptureMouse(); draw(); }));
        }

        sealed class AreaRect { internal string Id; internal Rect Bounds; }

        static List<AreaRect> AreaRects(AreaNode node, Rect bounds)
        {
            if (node.Leaf) return new List<AreaRect> { new AreaRect { Id = node.Pane, Bounds = bounds } };
            var first = bounds; var second = bounds;
            if (node.Vertical) { first.Width *= node.Ratio; second.X += first.Width; second.Width -= first.Width; }
            else { first.Height *= node.Ratio; second.Y += first.Height; second.Height -= first.Height; }
            return AreaRects(node.First, first).Concat(AreaRects(node.Second, second)).ToList();
        }

        static bool TouchingAreas(Rect a, Rect b)
        {
            const double epsilon = 0.00001;
            return Math.Abs(a.Y - b.Y) < epsilon && Math.Abs(a.Height - b.Height) < epsilon && (Math.Abs(a.Right - b.Left) < epsilon || Math.Abs(a.Left - b.Right) < epsilon) ||
                Math.Abs(a.X - b.X) < epsilon && Math.Abs(a.Width - b.Width) < epsilon && (Math.Abs(a.Bottom - b.Top) < epsilon || Math.Abs(a.Top - b.Bottom) < epsilon);
        }

        static AreaNode RectAreaTree(List<AreaRect> areas, Rect bounds)
        {
            if (areas.Count == 1) return new AreaNode { Pane = areas[0].Id };
            const double epsilon = 0.00001;
            foreach (bool vertical in new[] { true, false })
            {
                var cuts = areas.SelectMany(area => vertical ? new[] { area.Bounds.Left, area.Bounds.Right } : new[] { area.Bounds.Top, area.Bounds.Bottom })
                    .Where(value => value > (vertical ? bounds.Left : bounds.Top) + epsilon && value < (vertical ? bounds.Right : bounds.Bottom) - epsilon).Distinct()
                    .OrderBy(value => Math.Abs(value - (vertical ? bounds.X + bounds.Width / 2 : bounds.Y + bounds.Height / 2)));
                foreach (double cut in cuts)
                {
                    if (areas.Any(area => (vertical ? area.Bounds.Left : area.Bounds.Top) < cut - epsilon && (vertical ? area.Bounds.Right : area.Bounds.Bottom) > cut + epsilon)) continue;
                    var first = areas.Where(area => (vertical ? area.Bounds.Right : area.Bounds.Bottom) <= cut + epsilon).ToList();
                    var second = areas.Except(first).ToList(); if (first.Count == 0 || second.Count == 0) continue;
                    var firstBounds = bounds; var secondBounds = bounds;
                    if (vertical) { firstBounds.Width = cut - bounds.X; secondBounds.X = cut; secondBounds.Width = bounds.Right - cut; }
                    else { firstBounds.Height = cut - bounds.Y; secondBounds.Y = cut; secondBounds.Height = bounds.Bottom - cut; }
                    var left = RectAreaTree(first, firstBounds); var right = RectAreaTree(second, secondBounds);
                    if (left != null && right != null) return new AreaNode { Vertical = vertical, Ratio = vertical ? firstBounds.Width / bounds.Width : firstBounds.Height / bounds.Height, First = left, Second = right };
                }
            }
            return null;
        }

        bool JoinAreas(WorkspacePane keep, WorkspacePane remove)
        {
            var host = HostOf(keep); if (host == null || keep == remove || HostOf(remove) != host) return false;
            SyncAreaRatios(); var rectangles = AreaRects(host.Root, new Rect(0, 0, 1, 1));
            var a = rectangles.First(item => item.Id == keep.Id); var b = rectangles.First(item => item.Id == remove.Id);
            if (!TouchingAreas(a.Bounds, b.Bounds)) return false;
            a.Bounds.Union(b.Bounds); rectangles.Remove(b); var replacement = RectAreaTree(rectangles, new Rect(0, 0, 1, 1));
            if (replacement == null) return false;
            remove.Body.Content = null; var parent = remove.Frame.Parent as Panel; if (parent != null) parent.Children.Remove(remove.Frame);
            panes.Remove(remove); host.Root = replacement; host.Maximized = null; RenderAreas(); PersistAreaLayout(); return true;
        }

        static AreaNode RemoveAreaNode(AreaNode root, string id)
        {
            if (root == null) return null;
            if (root.Leaf) return root.Pane == id ? null : root;
            root.First = RemoveAreaNode(root.First, id); root.Second = RemoveAreaNode(root.Second, id);
            return root.First == null ? root.Second : root.Second == null ? root.First : root;
        }

        void CloseArea(WorkspacePane pane)
        {
            var host = HostOf(pane); if (host == null || host == mainAreaHost && host.Root.Leaf) return;
            SyncAreaRatios(); pane.Body.Content = null; host.Root = RemoveAreaNode(host.Root, pane.Id); host.Maximized = null; panes.Remove(pane);
            var parent = pane.Frame.Parent as Panel; if (parent != null) parent.Children.Remove(pane.Frame);
            if (host.Root == null && host.Window != null) { host.SuppressClose = true; areaHosts.Remove(host); floatingPanes.Remove(host.Window); host.Window.Close(); }
            RenderAreas(); PersistAreaLayout();
        }

        void SwapPanes(WorkspacePane first, WorkspacePane second)
        {
            if (first == second) return;
            SyncAreaRatios(); var a = HostOf(first); var b = HostOf(second); if (a == null || b == null) return;
            var leafA = FindArea(a.Root, first.Id); var leafB = FindArea(b.Root, second.Id); leafA.Pane = second.Id; leafB.Pane = first.Id;
            int position = first.Position; first.Position = second.Position; second.Position = position; a.Maximized = b.Maximized = null;
            RenderAreas(); PersistAreaLayout();
        }

        void MaximizeArea(WorkspacePane pane)
        {
            SyncAreaRatios(); var host = HostOf(pane); if (host == null) return;
            host.Maximized = host.Maximized == pane.Id ? null : pane.Id; RenderAreas();
        }

        void OpenAreaMenu(WorkspacePane pane, FrameworkElement target)
        {
            var menu = StudioTheme.PopupMenu(target);
            AddMenu(menu, Ui.Text("Разделить вертикально", "Split vertically"), () => BeginAreaSplit(pane, true));
            AddMenu(menu, Ui.Text("Разделить горизонтально", "Split horizontally"), () => BeginAreaSplit(pane, false));
            AddMenu(menu, Ui.Text("Закрыть область", "Close area"), () => CloseArea(pane)).IsEnabled = HostOf(pane) != mainAreaHost || !mainAreaHost.Root.Leaf;
            SyncAreaRatios(); var host = HostOf(pane); var rectangles = AreaRects(host.Root, new Rect(0, 0, 1, 1)); var source = rectangles.First(item => item.Id == pane.Id);
            var neighbors = rectangles.Where(item => item.Id != pane.Id && TouchingAreas(source.Bounds, item.Bounds)).ToArray();
            if (neighbors.Length > 0)
            {
                var join = AddMenu(menu, Ui.Text("Объединить с соседней", "Join adjacent area")); join.ItemContainerStyle = StudioTheme.MainMenuItemStyle();
                var swap = AddMenu(menu, Ui.Text("Обмен с соседней", "Swap adjacent areas")); swap.ItemContainerStyle = StudioTheme.MainMenuItemStyle();
                foreach (var area in neighbors)
                {
                    var neighbor = panes.First(item => item.Id == area.Id);
                    string direction = area.Bounds.Right <= source.Bounds.Left + 0.00001 ? "← " : area.Bounds.Left >= source.Bounds.Right - 0.00001 ? "→ " : area.Bounds.Bottom <= source.Bounds.Top + 0.00001 ? "↑ " : "↓ ";
                    AddMenu(join, direction + neighbor.Name, () => JoinAreas(pane, neighbor)); AddMenu(swap, direction + neighbor.Name, () => SwapPanes(pane, neighbor));
                }
            }
            AddMenu(menu, Ui.Text("Развернуть / восстановить · Ctrl+Space", "Maximize / restore · Ctrl+Space"), () => MaximizeArea(pane));
            if (HostOf(pane) == mainAreaHost) AddMenu(menu, Ui.Text("В отдельное окно", "Detach window"), () => FloatPane(pane)).IsEnabled = !mainAreaHost.Root.Leaf;
            else AddMenu(menu, Ui.Text("Вернуть в рабочую область", "Dock window"), () => DockArea(pane));
            target.ContextMenu = menu; menu.IsOpen = true;
        }

        AreaHost CreateFloatingHost(AreaNode root)
        {
            var host = new AreaHost { Root = root, Canvas = new Grid { Margin = new Thickness(2) } };
            var window = new Window { Owner = IsLoaded ? this : null, Title = AppName, Icon = Icon, Width = 790, Height = 510, MinWidth = 180, MinHeight = 120,
                Content = new System.Windows.Documents.AdornerDecorator { Child = host.Canvas } };
            host.Window = window; areaHosts.Add(host); floatingPanes.Add(window); StudioTheme.Apply(window);
            window.StateChanged += (s, e) => window.Dispatcher.BeginInvoke(new System.Action(() =>
            {
                if (window.WindowState != WindowState.Minimized) host.LastWindowState = window.WindowState;
            }), System.Windows.Threading.DispatcherPriority.Background);
            window.Closed += (s, e) =>
            {
                if (host.SuppressClose || closingAreaOwner) return;
                foreach (var pane in panes.Where(pane => AreaIds(host.Root).Contains(pane.Id)).ToArray()) { pane.Body.Content = null; panes.Remove(pane); }
                areaHosts.Remove(host); floatingPanes.Remove(window); RenderAreas(); PersistAreaLayout();
            };
            window.PreviewKeyDown += (s, e) => { if (!TutorialActive && e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control) { var pane = AreaUnderMouse(); if (pane != null) { MaximizeArea(pane); e.Handled = true; } } };
            window.SourceInitialized += (s, e) =>
            {
                var source = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).Handle); if (source != null) source.AddHook(NumpadHook);
            };
            return host;
        }

        void FloatPane(WorkspacePane pane)
        {
            var source = HostOf(pane); if (source != mainAreaHost || source.Root.Leaf) return;
            SyncAreaRatios(); source.Root = RemoveAreaNode(source.Root, pane.Id); source.Maximized = null;
            var host = CreateFloatingHost(LeafArea(pane)); RenderAreas(); if (IsVisible) host.Window.Show(); PersistAreaLayout();
        }

        void DockArea(WorkspacePane pane)
        {
            var source = HostOf(pane); if (source == null || source == mainAreaHost) return;
            SyncAreaRatios(); source.Root = RemoveAreaNode(source.Root, pane.Id); source.Maximized = null;
            mainAreaHost.Root = new AreaNode { Vertical = true, Ratio = 0.75, First = mainAreaHost.Root, Second = LeafArea(pane) };
            if (source.Root == null) { source.SuppressClose = true; areaHosts.Remove(source); floatingPanes.Remove(source.Window); source.Window.Close(); }
            RenderAreas(); PersistAreaLayout();
        }

        void ResetWorkspace()
        {
            restoringAreas = true;
            try
            {
                foreach (var host in areaHosts.Where(item => item.Window != null).ToArray()) { host.SuppressClose = true; host.Window.Close(); }
                foreach (var pane in panes) pane.Body.Content = null;
                areaHosts.Clear(); areaHosts.Add(mainAreaHost); panes.Clear(); floatingPanes.Clear();
                for (int i = 0; i < 4; i++) CreateArea(AreaKinds[i], i, null);
                mainAreaHost.Maximized = null; SetDefaultAreaTree(0.75, 2.0 / 3);
            }
            finally { restoringAreas = false; }
            PersistAreaLayout();
        }

        static XElement AreaTreeXml(AreaNode node)
        {
            return node.Leaf ? new XElement("area", new XAttribute("id", node.Pane)) : new XElement("split", new XAttribute("axis", node.Vertical ? "vertical" : "horizontal"),
                new XAttribute("ratio", node.Ratio), AreaTreeXml(node.First), AreaTreeXml(node.Second));
        }

        XElement CaptureAreaLayout()
        {
            SyncAreaRatios();
            var result = new XElement("layout", new XAttribute("format", 2), new XAttribute("column", 0.75), new XAttribute("row", 2.0 / 3),
                panes.Select(pane => new XElement("pane", new XAttribute("id", pane.Id), new XAttribute("kind", pane.Kind), new XAttribute("floating", pane.Floating != null), pane.Position)),
                new XElement("main", AreaTreeXml(mainAreaHost.Root)));
            foreach (var host in areaHosts.Where(host => host.Window != null))
            {
                var window = host.Window; var bounds = window.RestoreBounds;
                if (window.WindowState != WindowState.Minimized) host.LastWindowState = window.WindowState;
                double width = bounds.IsEmpty ? window.Width : bounds.Width, height = bounds.IsEmpty ? window.Height : bounds.Height;
                double x = bounds.IsEmpty ? window.Left : bounds.Left, y = bounds.IsEmpty ? window.Top : bounds.Top;
                result.Add(new XElement("window", new XAttribute("width", Math.Max(180, width)), new XAttribute("height", Math.Max(120, height)),
                    new XAttribute("x", Double.IsNaN(x) ? 40 : x), new XAttribute("y", Double.IsNaN(y) ? 40 : y),
                    new XAttribute("state", host.LastWindowState == WindowState.Maximized ? "Maximized" : "Normal"), AreaTreeXml(host.Root)));
            }
            return result;
        }

        // Layout numbers are XML attributes; project values use child elements instead.
        static double AreaLayoutNumber(XElement element, string name, double fallback)
        {
            double value;
            return double.TryParse((string)element.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value) ? value : fallback;
        }

        static AreaNode ReadAreaTree(XElement xml, HashSet<string> ids, HashSet<string> used, int depth = 0)
        {
            if (xml == null || depth > 32) throw new InvalidDataException("Invalid area tree.");
            if (xml.Name == "area")
            {
                string id = (string)xml.Attribute("id"); if (id == null || !ids.Contains(id) || !used.Add(id)) throw new InvalidDataException("Invalid or duplicate area identifier.");
                return new AreaNode { Pane = id };
            }
            double ratio = (double?)xml.Attribute("ratio") ?? 0.5; var children = xml.Elements().ToArray(); string axis = (string)xml.Attribute("axis");
            if (xml.Name != "split" || children.Length != 2 || Double.IsNaN(ratio) || Double.IsInfinity(ratio) || ratio < 0.001 || ratio > 0.999 || axis != "vertical" && axis != "horizontal") throw new InvalidDataException("Invalid split settings.");
            return new AreaNode { Vertical = axis == "vertical", Ratio = ratio, First = ReadAreaTree(children[0], ids, used, depth + 1), Second = ReadAreaTree(children[1], ids, used, depth + 1) };
        }

        void RestoreAreaLayout(XElement xml)
        {
            if (xml == null) return;
            if ((int?)xml.Attribute("format") != 2)
            {
                ResetWorkspace(); var values = xml.Elements("pane").ToArray(); var positions = values.Select(value => (int)value).ToArray();
                if (positions.Length == 4 && positions.OrderBy(value => value).SequenceEqual(Enumerable.Range(0, 4))) for (int i = 0; i < 4; i++) panes[i].Position = positions[i];
                SetDefaultAreaTree(Math.Max(0.15, Math.Min(0.85, AreaLayoutNumber(xml, "column", 0.75))), Math.Max(0.2, Math.Min(0.85, AreaLayoutNumber(xml, "row", 0.66))));
                if (IsVisible && values.Length == 4) for (int i = 0; i < 4; i++) if ((bool?)values[i].Attribute("floating") == true) FloatPane(panes[i]);
                return;
            }
            ValidateWorkspaceLayout(xml);
            var records = xml.Elements("pane").ToArray(); if (records.Length == 0 || records.Length > 32) throw new InvalidDataException("Invalid area count.");
            var ids = new HashSet<string>(); foreach (var record in records) if (!AreaKinds.Contains((string)record.Attribute("kind")) || String.IsNullOrWhiteSpace((string)record.Attribute("id")) || !ids.Add((string)record.Attribute("id"))) throw new InvalidDataException("Invalid area record.");
            var used = new HashSet<string>(); var main = ReadAreaTree(xml.Element("main") == null ? null : xml.Element("main").Elements().SingleOrDefault(), ids, used);
            var windows = xml.Elements("window").Select(value => new { Xml = value, Root = ReadAreaTree(value.Elements().SingleOrDefault(), ids, used) }).ToArray();
            if (!used.SetEquals(ids)) throw new InvalidDataException("Unplaced area in layout.");
            restoringAreas = true;
            try
            {
                foreach (var host in areaHosts.Where(host => host.Window != null).ToArray()) { host.SuppressClose = true; host.Window.Close(); }
                foreach (var pane in panes) pane.Body.Content = null;
                areaHosts.Clear(); areaHosts.Add(mainAreaHost); floatingPanes.Clear(); panes.Clear(); mainAreaHost.Root = main; mainAreaHost.Maximized = null;
                foreach (var record in records) CreateArea((string)record.Attribute("kind"), (int)record, (string)record.Attribute("id"));
                foreach (var saved in windows)
                {
                    var host = CreateFloatingHost(saved.Root);
                    host.Window.Width = Math.Max(180, Math.Min(3000, AreaLayoutNumber(saved.Xml, "width", 790))); host.Window.Height = Math.Max(120, Math.Min(2000, AreaLayoutNumber(saved.Xml, "height", 510)));
                    host.Window.Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 120, AreaLayoutNumber(saved.Xml, "x", 40)));
                    host.Window.Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80, AreaLayoutNumber(saved.Xml, "y", 40)));
                    host.LastWindowState = (string)saved.Xml.Attribute("state") == "Maximized" ? WindowState.Maximized : WindowState.Normal;
                    host.Window.WindowState = host.LastWindowState;
                }
                RenderAreas(); if (IsVisible) foreach (var host in areaHosts.Where(host => host.Window != null)) host.Window.Show();
            }
            finally { restoringAreas = false; }
        }

        System.Windows.Threading.DispatcherTimer areaSaveTimer;
        void PersistAreaLayout()
        {
            if (tutorialSandbox) return;
            if (projectSwitching || restoringAreas || changingWorkspace || Environment.GetCommandLineArgs().Contains("--check")) return;
            if (areaSaveTimer == null) { areaSaveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) }; areaSaveTimer.Tick += (s, e) => PersistAreaLayoutNow(); }
            areaSaveTimer.Stop(); areaSaveTimer.Start();
        }

        void PersistAreaLayoutNow()
        {
            if (tutorialSandbox) return;
            if (areaSaveTimer != null) areaSaveTimer.Stop();
            if (projectSwitching || restoringAreas || Environment.GetCommandLineArgs().Contains("--check") || mainAreaHost == null || mainAreaHost.Root == null) return;
            string path = StudioPaths.Setting("area-layout.xml"), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)); CaptureAreaLayout().Save(temporary); if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            PersistWorkspaces();
        }

        void UpdateAreaCopies() { if (AreaStateChanged != null) AreaStateChanged(); }
    }
}
