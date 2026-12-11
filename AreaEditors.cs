using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        FrameworkElement CreateAreaEditorCopy(string kind)
        {
            switch (kind)
            {
                case "viewport": return CopyViewportArea();
                case "objects": return CopyObjectArea();
                case "tuning": return CopyTuningArea();
                case "xml": return CopyXmlArea();
                case "stance": return new ScrollViewer { Content = CreateStancePanel(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
                case "variations": return CreateVariationsCards();
                case "variationsXml": return CreateMetadataPreview();
                case "uv": return CreateUvPreview();
                case "wheels": return CreateWheelArea();
                case "wheelEditor": return CreateWheelPackEditorArea();
                case "wheelXml": return CreateWheelMetaPreview();
                default: throw new InvalidOperationException("Unknown editor type.");
            }
        }

        void ObserveArea(FrameworkElement control, Action update)
        {
            control.Loaded += (s, e) => { AreaStateChanged += update; update(); };
            control.Unloaded += (s, e) => AreaStateChanged -= update;
        }

        FrameworkElement CopyXmlArea()
        {
            var root = new DockPanel(); var bar = new DockPanel { Margin = new Thickness(4, 1, 4, 1), Tag = "AreaHeader" }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var search = new TextBox { ToolTip = Ui.Text("Поиск по XML", "Search XML") };
            var next = AreaButton("↓", Ui.Text("Следующий", "Next"), () => { }); DockPanel.SetDock(next, Dock.Right); bar.Children.Add(next); bar.Children.Add(AreaSearchBox(search, Ui.Text("Поиск XML", "Search XML")));
            var text = new TextBox { IsReadOnly = true, IsInactiveSelectionHighlightEnabled = true, FontFamily = new FontFamily("Consolas"), FontSize = 11,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            text.SetBinding(TextBox.TextProperty, new Binding("Text") { Source = xmlPreview, Mode = BindingMode.OneWay }); root.Children.Add(text);
            Action<bool> find = advance =>
            {
                if (String.IsNullOrWhiteSpace(search.Text)) return;
                int index = text.Text.IndexOf(search.Text, advance ? Math.Min(text.Text.Length, text.SelectionStart + text.SelectionLength) : 0, StringComparison.OrdinalIgnoreCase);
                if (index < 0 && advance) index = text.Text.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase);
                if (index >= 0) { SelectXmlRange(text, index, search.Text.Length); }
            };
            search.TextChanged += (s, e) => find(false); next.Click += (s, e) => find(true);
            return root;
        }

        FrameworkElement CopyObjectArea()
        {
            var root = new DockPanel(); var bar = new WrapPanel { Margin = new Thickness(3) }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            foreach (string level in new[] { "_hi.yft", "High", "Medium", "Low", "Very Low" })
            {
                string key = level; var button = AreaButton("L" + bar.Children.Count, key, () => { if (levels.Items.Contains(key)) levels.SelectedItem = key; }); bar.Children.Add(button);
            }
            bar.Children.Add(Button(Ui.Text("Скрыть все", "Hide all"), () => SetAllBones(false))); bar.Children.Add(Button(Ui.Text("Показать все", "Show all"), () => SetAllBones(true)));
            var bones = new TreeView { BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch }; ScrollViewer.SetHorizontalScrollBarVisibility(bones, ScrollBarVisibility.Disabled); bones.Resources[typeof(TreeViewItem)] = StudioTheme.ObjectRowStyle(); bones.Resources[typeof(CheckBox)] = StudioTheme.ObjectVisibilityStyle(); root.Children.Add(bones); bool syncing = false;
            ObserveArea(root, () =>
            {
                syncing = true; var expanded = new HashSet<int>();
                Action<ItemsControl> remember = null; remember = parent => { foreach (var item in parent.Items.OfType<TreeViewItem>()) { if (item.IsExpanded) expanded.Add((int)item.Tag); remember(item); } }; remember(bones);
                bones.Items.Clear();
                if (vehicle != null)
                {
                    var nodes = new Dictionary<int, TreeViewItem>();
                    foreach (var pair in vehicle.Bones)
                    {
                        int tag = pair.Key; CheckBox primary; controls.TryGetValue(tag, out primary);
                        var check = new CheckBox { Content = pair.Value.Name, Tag = primary == null ? null : primary.Tag, IsChecked = !hidden.Contains(tag), IsEnabled = primary != null && primary.IsEnabled };
                        var item = new TreeViewItem { Header = check, Tag = tag, IsExpanded = expanded.Contains(tag) || pair.Value.ParentIndex < 0 }; nodes[tag] = item;
                        check.Checked += (s, e) => { if (!syncing && controls.ContainsKey(tag)) controls[tag].IsChecked = true; };
                        check.Unchecked += (s, e) => { if (!syncing && controls.ContainsKey(tag)) controls[tag].IsChecked = false; };
                    }
                    foreach (var pair in nodes)
                    {
                        int parent; if (boneParents.TryGetValue(pair.Key, out parent) && nodes.ContainsKey(parent) && parent != pair.Key) nodes[parent].Items.Add(pair.Value); else bones.Items.Add(pair.Value);
                    }
                }
                syncing = false;
            });
            bones.SelectedItemChanged += (s, e) =>
            {
                if (syncing) return; var selected = bones.SelectedItem as TreeViewItem; if (selected == null) return;
                Action<ItemsControl> select = null; select = parent => { foreach (var item in parent.Items.OfType<TreeViewItem>()) { if (Equals(item.Tag, selected.Tag)) { item.IsSelected = true; return; } select(item); } }; select(tree);
            };
            return root;
        }

        public sealed class AreaTuningRow
        {
            internal Viewer Owner;
            internal TuningEditor.Part Part;
            public string Model { get { return Part.Model; } }
            public string Label { get { return Part.Label; } set { Part.Label = value; } }
            public string Type { get { return Part.Type; } set { if (Part.Type != value) { Owner.SetTuningPart(Part, false); Part.Type = value; } } }
            public string Bone { get { return Part.Bone; } set { Part.Bone = value; } }
            public string Collision { get { return Part.CollisionBone; } set { Part.CollisionBone = value; } }
            public bool Enabled
            {
                get { TuningChoice choice; return Owner.tuningChoices.TryGetValue(Category(Part), out choice) && choice.Part == Part && choice.Enabled; }
                set { Owner.SetTuningPart(Part, value); }
            }
            public FrameworkElement Details
            {
                get
                {
                    var root = new StackPanel(); var names = new Grid(); names.ColumnDefinitions.Add(new ColumnDefinition()); names.ColumnDefinitions.Add(new ColumnDefinition());
                    names.Children.Add(new TextBlock { Text = "turnOffBones", Margin = new Thickness(3) }); var label = new TextBlock { Text = "linkedModels", Margin = new Thickness(3) }; Grid.SetColumn(label, 1); names.Children.Add(label); root.Children.Add(names);
                    var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition()); Owner.AddPartLists(grid, Part); root.Children.Add(grid); return root;
                }
            }
        }

        FrameworkElement CopyTuningArea()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
                RowDetailsVisibilityMode = DataGridRowDetailsVisibilityMode.VisibleWhenSelected, FontSize = 11 };
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = "✓", Binding = new Binding("Enabled") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 30 });
            grid.Columns.Add(new DataGridTextColumn { Header = "YFT", Binding = new Binding("Model"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            foreach (var field in new[] { new[] { "modShopLabel", "Label" }, new[] { "VMT", "Type" }, new[] { "bone", "Bone" }, new[] { "collisionBone", "Collision" } })
                grid.Columns.Add(new DataGridTextColumn { Header = field[0], Binding = new Binding(field[1]), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetBinding(ContentPresenter.ContentProperty, new Binding("Details")); grid.RowDetailsTemplate = new DataTemplate { VisualTree = presenter };
            var rowHandlers = new Dictionary<DataGridRow, Action>();
            grid.UnloadingRow += (s, e) => { Action detach; if (rowHandlers.TryGetValue(e.Row, out detach)) { detach(); rowHandlers.Remove(e.Row); } };
            grid.LoadingRow += (s, e) =>
            {
                Action old; if (rowHandlers.TryGetValue(e.Row, out old)) old();
                var item = e.Row.Item as AreaTuningRow; if (item == null) return;
                var row = e.Row;
                var stopDrag = StartAssignedPartDrag(row, item.Part, point => point.X >= grid.Columns[0].ActualWidth && point.X < grid.Columns.Take(2).Sum(column => column.ActualWidth));
                var stopDrop = AttachTuningDrop(row, item.Part, point => TuningDropZone(point.X, point.Y, row.ActualHeight,
                    grid.Columns.Take(2).Sum(column => column.ActualWidth), Double.PositiveInfinity));
                rowHandlers[row] = () => { stopDrag(); stopDrop(); };
            };
            TuningEditor current = null; TuningEditor.Part[] parts = null;
            ObserveArea(grid, () =>
            {
                var available = tuningEditor == null ? new TuningEditor.Part[0] : tuningEditor.PreviewParts;
                if (current != tuningEditor || parts == null || !parts.SequenceEqual(available)) { current = tuningEditor; parts = available; grid.ItemsSource = available.Select(part => new AreaTuningRow { Owner = this, Part = part }).ToArray(); }
                else if (!grid.IsKeyboardFocusWithin) grid.Items.Refresh();
            });
            grid.SelectionChanged += (s, e) => { var row = grid.SelectedItem as AreaTuningRow; if (row != null) SelectTuningPart(row.Part); };
            grid.CellEditEnding += (s, e) =>
            {
                var row = e.Row.Item as AreaTuningRow;
                if (row != null && e.EditAction == DataGridEditAction.Commit) Dispatcher.BeginInvoke(new Action(() => { TuningGeometryEdited(row.Part); UpdateTuningTree(); }), DispatcherPriority.Background);
            };
            return grid;
        }

        FrameworkElement CopyViewportArea()
        {
            var root = new DockPanel(); var tools = new WrapPanel { Background = StudioTheme.Header, Tag = "AreaHeader" }; DockPanel.SetDock(tools, Dock.Top); root.Children.Add(tools);
            var view = new Viewport3D { IsHitTestVisible = false }; view.Children.Add(new ModelVisual3D { Content = scene });
            var layers = new Grid(); layers.Children.Add(view);
            var copyWire = new GpuWireLayer(); layers.Children.Add(copyWire.Image); int wireRevision = -1;
            var surface = new Border { Background = ViewportBackground, Child = layers, Focusable = true, ClipToBounds = true }; root.Children.Add(surface);
            double localYaw = yaw, localPitch = pitch, localDistance = distance; Vector3D pan = new Vector3D(); bool ortho = false; Vehicle current = vehicle;
            Action move = () =>
            {
                var center = (vehicle == null ? new Point3D() : vehicle.Center) + pan;
                var offset = new Vector3D(Math.Cos(localYaw) * Math.Cos(localPitch), Math.Sin(localYaw) * Math.Cos(localPitch), Math.Sin(localPitch)) * Math.Max(0.1, localDistance);
                view.Camera = ortho ? (Camera)new OrthographicCamera(center + offset, -offset, new Vector3D(0, 0, 1), Math.Max(0.1, localDistance * 0.8)) : new PerspectiveCamera(center + offset, -offset, new Vector3D(0, 0, 1), 42);
                copyWire.Update(gpuWireModels, gpuWireVersion, view.Camera as ProjectionCamera, view.ActualWidth, view.ActualHeight, gpuWireActive); wireRevision = gpuWireVersion;
            };
            var reset = AreaButton("", Ui.Text("Сбросить вид", "Reset view"), () => { localYaw = 0.85; localPitch = 0.28; localDistance = vehicle == null ? 8 : vehicle.Radius * 2.9; pan = new Vector3D(); move(); }); reset.Content = StudioIcons.Image("Revert"); tools.Children.Add(reset);
            var project = AreaButton("", Ui.Text("Ортографическая / перспективная проекция", "Orthographic / perspective"), () => { ortho = !ortho; move(); }); project.Content = StudioIcons.Image("ViewGrid"); tools.Children.Add(project);
            foreach (int mode in Enumerable.Range(0, 4)) { int selected = mode; var button = AreaButton("", new[] { "Wireframe", "Solid", "Material", "Rendered" }[mode], () => renderMode.SelectedIndex = selected); button.Content = ShadingGlyph(mode); tools.Children.Add(button); }
            Point? drag = null;
            surface.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Left) { drag = e.GetPosition(surface); surface.Focus(); surface.CaptureMouse(); e.Handled = true; } };
            surface.MouseUp += (s, e) => { drag = null; surface.ReleaseMouseCapture(); };
            surface.MouseMove += (s, e) =>
            {
                if (!drag.HasValue) return; var point = e.GetPosition(surface); var delta = point - drag.Value; drag = point;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) pan += new Vector3D(-Math.Sin(localYaw) * delta.X, Math.Cos(localYaw) * delta.X, delta.Y) * (-localDistance * 0.0015);
                else { localYaw -= delta.X * 0.008; localPitch = Math.Max(-1.54, Math.Min(1.54, localPitch + delta.Y * 0.008)); } move();
            };
            surface.MouseWheel += (s, e) => { localDistance = Math.Max(0.15, localDistance * (e.Delta > 0 ? 0.88 : 1.14)); move(); e.Handled = true; };
            ObserveArea(root, () => { if (current != vehicle) { current = vehicle; localDistance = vehicle == null ? 8 : vehicle.Radius * 2.9; pan = new Vector3D(); move(); } else if (wireRevision != gpuWireVersion) move(); });
            root.Unloaded += (s, e) => copyWire.Dispose(); root.Loaded += (s, e) => move(); view.SizeChanged += (s, e) => move();
            move(); return root;
        }
    }
}
