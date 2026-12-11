using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        public sealed class UvChoice
        {
            public string Key { get; set; }
            public string Label { get; set; }
        }
        sealed class UvMultiPicker : DockPanel
        {
            internal readonly ListBox Choices = new ListBox { SelectionMode = SelectionMode.Multiple, MaxHeight = 230, Background = StudioTheme.Panel, Foreground = Brushes.WhiteSmoke };
            internal readonly Popup Menu;
            readonly ToggleButton heading = new ToggleButton { Height = 24, Padding = new Thickness(6, 1, 6, 1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            readonly string allTitle, title;
            bool changing;
            internal event Action Changed;
            internal HashSet<string> SelectedKeys { get { return new HashSet<string>(Choices.SelectedItems.Cast<UvChoice>().Select(item => item.Key), StringComparer.Ordinal); } }
            internal UvMultiPicker(string title, string allTitle)
            {
                this.title = title; this.allTitle = allTitle; ToolTip = title; heading.Style = StudioTheme.PopupToggleStyle(); Children.Add(heading);
                var body = new DockPanel { MinWidth = 270, MaxWidth = 480 };
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(actions, Dock.Top); body.Children.Add(actions); body.Children.Add(Choices);
                foreach (bool all in new[] { true, false })
                {
                    bool selectAll = all;
                    var button = new Button { Content = all ? Ui.Text("Все", "All") : Ui.Text("Снять выбор", "Clear selection"), Margin = new Thickness(3), Padding = new Thickness(6, 3, 6, 3) };
                    button.Click += (s, e) => { changing = true; if (selectAll) Choices.SelectAll(); else Choices.UnselectAll(); changing = false; Update(); };
                    actions.Children.Add(button);
                }
                var item = new FrameworkElementFactory(typeof(CheckBox));
                item.SetBinding(CheckBox.IsCheckedProperty, new Binding("IsSelected") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1), Mode = BindingMode.TwoWay });
                item.SetBinding(ContentControl.ContentProperty, new Binding("Label"));
                item.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Label"));
                item.SetValue(FrameworkElement.MarginProperty, new Thickness(2));
                Choices.ItemTemplate = new DataTemplate { VisualTree = item };
                StudioTheme.PopupListWheel(Choices);
                Menu = new Popup { PlacementTarget = heading, Placement = PlacementMode.Bottom, Child = new Border { Child = body, Background = StudioTheme.Panel, BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(1), Padding = new Thickness(4) } };
                Children.Add(Menu); StudioTheme.DismissPopupOutside(this, Menu);
                heading.Click += (s, e) => Menu.IsOpen = heading.IsChecked == true;
                Menu.Opened += (s, e) => heading.IsChecked = true;
                Menu.Closed += (s, e) => heading.IsChecked = false;
                PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && Menu.IsOpen) { Menu.IsOpen = false; e.Handled = true; } };
                Choices.SelectionChanged += (s, e) => { if (!changing) Update(); };
            }
            internal void SetItems(IEnumerable<KeyValuePair<string, string>> items)
            {
                Menu.IsOpen = false; changing = true;
                Choices.ItemsSource = items.Select(pair => new UvChoice { Key = pair.Key, Label = pair.Value }).ToArray(); Choices.SelectAll();
                changing = false; Update();
            }
            void Update()
            {
                int count = Choices.SelectedItems.Count;
                heading.Content = new TextBlock { Text = (count == Choices.Items.Count ? allTitle : title + " (" + count + ")") + " ▾", TextTrimming = TextTrimming.CharacterEllipsis };
                heading.ToolTip = title + Environment.NewLine + String.Join(Environment.NewLine, Choices.SelectedItems.Cast<UvChoice>().Select(item => item.Label));
                if (Changed != null) Changed();
            }
        }
        sealed class UvCanvas : FrameworkElement
        {
            internal ImageSource BackgroundImage;
            internal double Aspect=1;internal bool AutoFrame;
            internal void FrameAll(){AutoFrame=true;Zoom=1;Pan=new Vector();InvalidateVisual();}
            internal MeshGeometry3D[] Meshes = new MeshGeometry3D[0];
            MeshGeometry3D[] renderedMeshes; StreamGeometry[] cachedGeometries;
            Rect uvBounds = new Rect(0, 0, 1, 1);
            Point3D[] gpuPoints; int[] gpuTriangles; WireGpuRenderer gpu;
            bool gpuFailed; MeshGeometry3D[] uploadedMeshes; double uploadedAspect;
            Point gpuOrigin; double gpuSize, gpuAspect, gpuOpacity, gpuWidth; Color gpuInk; int gpuWidthPixels, gpuHeightPixels;
            BitmapSource gpuBitmap;
            internal double Zoom = 1, FillOpacity = 0.25, LineWidth = 0.65;
            internal Color Ink = Color.FromRgb(224, 168, 83);
            internal Vector Pan; Point drag; bool dragging;
            internal UvCanvas()
            {
                ClipToBounds = true; Focusable = true;
                MouseWheel += (s, e) => { Zoom = Math.Max(0.2, Math.Min(20, Zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15))); InvalidateVisual(); e.Handled = true; };
                KeyDown += (s,e)=>{double step=(Keyboard.Modifiers&ModifierKeys.Shift)!=0?60:20;if(e.Key==Key.F||e.Key==Key.Home){FrameAll();e.Handled=true;}else if(e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Up||e.Key==Key.Down){Pan+=new Vector(e.Key==Key.Left?step:e.Key==Key.Right?-step:0,e.Key==Key.Up?step:e.Key==Key.Down?-step:0);InvalidateVisual();e.Handled=true;}};
                MouseDown += (s, e) => { Focus();if (e.ChangedButton == MouseButton.Middle) { dragging = true; drag = e.GetPosition(this); CaptureMouse(); } };
                MouseMove += (s, e) => { if (!dragging) return; var next = e.GetPosition(this); Pan += next - drag; drag = next; InvalidateVisual(); };
                MouseUp += (s, e) => { if (dragging) { dragging = false; ReleaseMouseCapture(); } };
                LostMouseCapture += (s, e) => dragging = false;
                Unloaded += (s, e) => { if (gpu != null) gpu.Dispose(); gpu = null; gpuBitmap = null; uploadedMeshes = null; };
            }
            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawRectangle(StudioTheme.Panel, null, new Rect(RenderSize));
                EnsureGeometry(); var bounds = AutoFrame ? uvBounds : new Rect(0, 0, 1, 1);
                double size=Math.Max(1,Math.Min(Math.Max(1,ActualWidth-42)/(bounds.Width*Aspect),Math.Max(1,ActualHeight-42)/bounds.Height))*Zoom;
                var origin=new Point(ActualWidth/2-(bounds.X+bounds.Width/2)*size*Aspect+Pan.X,ActualHeight/2-(bounds.Y+bounds.Height/2)*size+Pan.Y);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(37,37,37)),new Pen(Brushes.Gray,1),new Rect(origin,new Size(size*Aspect,size)));
                if(BackgroundImage!=null)dc.DrawImage(BackgroundImage,new Rect(origin,new Size(size*Aspect,size)));
                if (!DrawGpu(dc, origin, size, Aspect)) DrawUv(dc,origin,size,Aspect);
            }
            internal IEnumerable<Point[]> Triangles()
            {
                foreach (var mesh in Meshes)
                    for (int i = 0; i + 2 < mesh.TriangleIndices.Count; i += 3)
                    {
                        int a = mesh.TriangleIndices[i], b = mesh.TriangleIndices[i + 1], c = mesh.TriangleIndices[i + 2];
                        if (Math.Min(a, Math.Min(b, c)) < 0 || Math.Max(a, Math.Max(b, c)) >= mesh.TextureCoordinates.Count) continue;
                        var p = mesh.TextureCoordinates[a]; var q = mesh.TextureCoordinates[b]; var r = mesh.TextureCoordinates[c];
                        if (!Good(p) || !Good(q) || !Good(r)) continue;
                        // Keep a consistent winding so overlapping UV islands retain their fill.
                        if (Vector.CrossProduct(q - p, r - p) < 0) { var t = q; q = r; r = t; }
                        yield return new[] { p, q, r };
                    }
            }
            void EnsureGeometry()
            {
                if (cachedGeometries == null || !Object.ReferenceEquals(renderedMeshes, Meshes))
                {
                    var batches = new List<StreamGeometry>(); var points = new List<Point>(768);
                    Action flush = () =>
                    {
                        if (points.Count == 0) return; var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
                        using (var context = geometry.Open()) for (int i = 0; i < points.Count; i += 3) { context.BeginFigure(points[i], true, true); context.LineTo(points[i + 1], true, false); context.LineTo(points[i + 2], true, false); }
                        geometry.Freeze(); batches.Add(geometry); points.Clear();
                    };
                    uvBounds = new Rect(0, 0, 1, 1);
                    var positions = new List<Point3D>(); var indices = new List<int>(); var vertices = new Dictionary<Point, int>();
                    foreach (var triangle in Triangles())
                    {
                        points.AddRange(triangle);
                        foreach (var point in triangle)
                        {
                            uvBounds.Union(point); int index;
                            if (!vertices.TryGetValue(point, out index)) { vertices[point] = index = positions.Count; positions.Add(new Point3D(point.X, point.Y, 0)); }
                            indices.Add(index);
                        }
                        if (points.Count >= 768) flush();
                    }
                    gpuPoints = positions.ToArray(); gpuTriangles = indices.ToArray(); gpuBitmap = null;
                    flush(); cachedGeometries = batches.ToArray(); renderedMeshes = Meshes;
                }
            }
            bool DrawGpu(DrawingContext dc, Point origin, double size, double aspect)
            {
                if (gpuFailed || Environment.GetEnvironmentVariable("SENTINEL_UV_CPU") == "1" || Meshes.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0) return false;
                try
                {
                    if (gpu == null) { gpu = new WireGpuRenderer(); if (!gpu.Initialize()) { gpuFailed = true; gpu.Dispose(); gpu = null; return false; } }
                    bool upload = !Object.ReferenceEquals(uploadedMeshes, Meshes) || uploadedAspect != aspect;
                    if (upload)
                    {
                        var mesh = new MeshGeometry3D { Positions = new Point3DCollection(gpuPoints.Select(point => new Point3D(point.X * aspect, point.Y, 0))), TriangleIndices = new Int32Collection(gpuTriangles) };
                        gpu.SetScene(new[] { new GeometryModel3D(mesh, null) }); uploadedMeshes = Meshes; uploadedAspect = aspect;
                    }
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double factor = Math.Min(1, 4096 / Math.Max(ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY));
                    int w = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX * factor)), h = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY * factor));
                    if (gpuBitmap == null || upload || origin != gpuOrigin || size != gpuSize || aspect != gpuAspect || FillOpacity != gpuOpacity || LineWidth != gpuWidth || Ink != gpuInk || w != gpuWidthPixels || h != gpuHeightPixels)
                    {
                        var camera = new OrthographicCamera(new Point3D((ActualWidth / 2 - origin.X) / size, (ActualHeight / 2 - origin.Y) / size, -1), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0), ActualWidth / size) { NearPlaneDistance = .01, FarPlaneDistance = 10 };
                        gpuBitmap = gpu.Render(camera, w, h, Ink, FillOpacity, LineWidth * dpi.DpiScaleX * factor);
                        gpuOrigin = origin; gpuSize = size; gpuAspect = aspect; gpuOpacity = FillOpacity; gpuWidth = LineWidth; gpuInk = Ink; gpuWidthPixels = w; gpuHeightPixels = h;
                    }
                    dc.DrawImage(gpuBitmap, new Rect(RenderSize)); return true;
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("UV GPU fallback: " + ex.Message); gpuFailed = true; if (gpu != null) gpu.Dispose(); gpu = null; gpuBitmap = null; uploadedMeshes = null; return false; }
            }
            internal void DrawUv(DrawingContext dc, Point origin, double size,double aspect=1)
            {
                EnsureGeometry();
                dc.PushTransform(new MatrixTransform(new Matrix(size*aspect, 0, 0, size, origin.X, origin.Y)));
                var pen = LineWidth > 0 ? new Pen(new SolidColorBrush(Ink), LineWidth / size) { LineJoin = PenLineJoin.Bevel } : null;
                if (FillOpacity > 0)
                {
                    dc.PushOpacity(FillOpacity);
                    var fill = new SolidColorBrush(Ink); foreach (var geometry in cachedGeometries) dc.DrawGeometry(fill, null, geometry);
                    dc.Pop();
                }
                if (pen != null) foreach (var geometry in cachedGeometries) dc.DrawGeometry(null, pen, geometry); dc.Pop();
            }
            internal void Export(string path, int pixels, bool opaque)
            {
                string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), ".uv-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
                try
                {
                    WriteTemplate(temporary, pixels, opaque);
                    if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            void WriteTemplate(string path, int pixels, bool opaque)
            {
                if (pixels < 256 || pixels > 8192) throw new ArgumentOutOfRangeException("pixels");
                if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    string color = "#" + Ink.R.ToString("X2") + Ink.G.ToString("X2") + Ink.B.ToString("X2");
                    var svg = new StringBuilder(); svg.AppendFormat(CultureInfo.InvariantCulture, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{0}\" height=\"{0}\" viewBox=\"0 0 1 1\">\n<defs><clipPath id=\"tile\"><rect width=\"1\" height=\"1\"/></clipPath></defs>\n", pixels);
                    if (opaque) svg.Append("<rect width=\"1\" height=\"1\" fill=\"#252525\"/>\n");
                    svg.AppendFormat(CultureInfo.InvariantCulture, "<path clip-path=\"url(#tile)\" stroke=\"{0}\" stroke-width=\"{1}\" stroke-linejoin=\"bevel\" fill=\"{0}\" fill-opacity=\"{2}\" fill-rule=\"nonzero\" d=\"", color, LineWidth / pixels, FillOpacity);
                    foreach (var tri in Triangles()) svg.AppendFormat(CultureInfo.InvariantCulture, "M{0:R},{1:R} L{2:R},{3:R} L{4:R},{5:R} Z ", tri[0].X, tri[0].Y, tri[1].X, tri[1].Y, tri[2].X, tri[2].Y);
                    svg.Append("\"/></svg>"); File.WriteAllText(path, svg.ToString(), new UTF8Encoding(false)); return;
                }
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.PushClip(new RectangleGeometry(new Rect(0, 0, pixels, pixels)));
                    if (opaque) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(37, 37, 37)), null, new Rect(0, 0, pixels, pixels));
                    DrawUv(dc, new Point(), pixels); dc.Pop();
                }
                var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(path)) encoder.Save(output);
            }
            static bool Good(Point p) { return !Double.IsNaN(p.X) && !Double.IsNaN(p.Y) && Math.Abs(p.X) < 1000000 && Math.Abs(p.Y) < 1000000; }
        }

        static MeshGeometry3D UvMesh(Vehicle.Piece piece, int channel)
        {
            var coordinates = channel == 1 ? piece.Uv2 : piece.Uv1;
            if (coordinates == null || coordinates.Count == 0) return null;
            return new MeshGeometry3D { TextureCoordinates = coordinates, TriangleIndices = ((MeshGeometry3D)piece.Model.Geometry).TriangleIndices };
        }

        FrameworkElement CreateUvPreview()
        {
            var root = new DockPanel(); var bar = new WrapPanel { Tag = "AreaHeader", Margin = new Thickness(3) }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var canvas = new UvCanvas();
            var channel = new ComboBox { Width = 78, Height = 24, ItemsSource = new[] { Ui.Text("Авто", "Auto"), "UV1", "UV2" }, SelectedIndex = 0 };
            var materials = new UvMultiPicker(Ui.Text("Материал", "Material"), Ui.Text("Все материалы", "All materials")) { MinWidth = 110, MaxWidth = 250 };
            var meshes = new UvMultiPicker(Ui.Text("Меш", "Mesh"), Ui.Text("Все меши", "All meshes")) { MinWidth = 90, MaxWidth = 200 };
            bar.Children.Add(channel); bar.Children.Add(materials); bar.Children.Add(meshes);
            var sources = new UvMultiPicker(Ui.Text("Модель / тюнинг", "Model / tuning"), Ui.Text("Все модели", "All models")) { MinWidth = 120, MaxWidth = 250 }; bar.Children.Add(sources);
            bar.Children.Add(Button(Ui.Text("Вписать", "Fit"), canvas.FrameAll));
            var options = new WrapPanel { Tag = "AreaHeader", Margin = new Thickness(3) }; DockPanel.SetDock(options, Dock.Top); root.Children.Add(options);
            options.Children.Add(new TextBlock { Text = Ui.Text("Заливка", "Fill Opacity"), Foreground = Foreground, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
            var opacity = new TextBox { Width = 43, Height = 23, Text = "0.25", VerticalContentAlignment = VerticalAlignment.Center }; options.Children.Add(opacity);
            var slider = new Slider { Width = 80, Minimum = 0, Maximum = 1, Value = 0.25, VerticalAlignment = VerticalAlignment.Center }; options.Children.Add(slider);
            slider.ValueChanged += (s, e) => { canvas.FillOpacity = slider.Value; opacity.Text = slider.Value.ToString("0.##", CultureInfo.InvariantCulture); canvas.InvalidateVisual(); };
            opacity.TextChanged += (s, e) => { double v; if (Double.TryParse(opacity.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 1) { canvas.FillOpacity = v; slider.Value = v; canvas.InvalidateVisual(); } };
            var ink = new ComboBox { Width = 85, Height = 23, ItemsSource = new[] { Ui.Text("Оранжевый", "Orange"), Ui.Text("Белый", "White"), Ui.Text("Чёрный", "Black") }, SelectedIndex = 0 }; options.Children.Add(ink);
            ink.SelectionChanged += (s, e) => { canvas.Ink = ink.SelectedIndex == 1 ? Colors.White : ink.SelectedIndex == 2 ? Colors.Black : Color.FromRgb(224, 168, 83); canvas.InvalidateVisual(); };
            var lines = new ComboBox { Width = 58, Height = 23, ItemsSource = new[] { "0 px", "0.5 px", "1 px", "2 px" }, SelectedIndex = 2, ToolTip = Ui.Text("Толщина линий", "Line width") }; options.Children.Add(lines);
            lines.SelectionChanged += (s, e) => { canvas.LineWidth = new[] { 0.0, 0.5, 1, 2 }[lines.SelectedIndex]; canvas.InvalidateVisual(); }; canvas.LineWidth = 1;
            var resolution = new ComboBox { Width = 75, Height = 23, ItemsSource = new[] { 512, 1024, 2048, 4096, 8192 }, SelectedIndex = 2 }; options.Children.Add(resolution);
            var background = new CheckBox { Content = Ui.Text("Фон", "Background"), IsChecked = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4), ToolTip = Ui.Text("Без галочки — прозрачный PNG/SVG", "Unchecked: transparent PNG/SVG") }; options.Children.Add(background);
            var status = new TextBlock { Margin = new Thickness(5), Foreground = Brushes.Gray, TextTrimming = TextTrimming.CharacterEllipsis }; DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
            options.Children.Add(Button(Ui.Text("Экспорт…", "Export…"), () =>
            {
                if (canvas.Meshes.Length == 0) return;
                var dialog = new SaveFileDialog { Filter = "PNG template|*.png|SVG template|*.svg", FileName = PathLabel(currentNormal) + "_" + (channel.SelectedIndex == 0 ? "livery_template" : channel.SelectedIndex == 2 ? "uv2" : "uv1") + ".png" };
                if (dialog.ShowDialog(this) != true) return;
                try { canvas.Export(dialog.FileName, (int)resolution.SelectedItem, background.IsChecked == true); status.Text = Ui.Text("Сохранено: ", "Saved: ") + dialog.FileName; }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Ui.Text("Экспорт UV", "UV export")); }
            }));
            root.Children.Add(canvas);
            var current = new List<Vehicle.Piece>(); Vehicle last = null; GameTextures lastArchives = null; TuningEditor lastEditor = null; string lod = null, partStamp = null; bool updating = false; int generation = 0;
            var owners = new Dictionary<Vehicle.Piece, string>(); var cache = new Dictionary<string, List<Vehicle.Piece>>();
            Func<Vehicle.Piece, string> meshKey = piece => (owners[piece] == "" ? "" : owners[piece] + ":") + piece.Bone.ToString(CultureInfo.InvariantCulture);
            Func<Vehicle.Piece, string> materialKey = piece => (owners[piece] == "" ? "" : owners[piece] + " · ") + piece.MaterialName;
            Action draw = () =>
            {
                if (updating) return; var selectedMaterials = materials.SelectedKeys; var selectedMeshes = meshes.SelectedKeys;
                var chosen=current.Where(piece=>selectedMeshes.Contains(meshKey(piece))&&selectedMaterials.Contains(materialKey(piece))).ToArray();
                canvas.Meshes = chosen.Where(piece=>channel.SelectedIndex!=0||piece.TemplateUv>=0).Select(piece=>UvMesh(piece,channel.SelectedIndex==0?piece.TemplateUv:channel.SelectedIndex-1)).Where(mesh=>mesh!=null).ToArray();
                status.ToolTip=String.Join(Environment.NewLine,chosen.Where(p=>p.TemplateUv>=0).Select(p=>p.MaterialName+" → "+p.TemplateReason).Distinct());
                status.Text = chosen.Length == 0 ? Ui.Text("Нет мешей, соответствующих выбранным материалам и фильтру мешей.", "No meshes match the selected materials and mesh filter.") : canvas.Meshes.Length == 0 && channel.SelectedIndex==0 ? Ui.Text("UV ливреи не определён. Выберите материал и UV вручную.","Livery UV not detected. Select the material and UV manually.") : canvas.Meshes.Length == 0 ? Ui.Text("У выбранных мешей нет этого UV-канала.", "The selected meshes have no data in this UV channel.") : String.Format(Ui.Text("Мешей: {0} · Экспортируется квадрат 0–1, без сдвига и масштаба вида", "Meshes: {0} · Export uses the 0–1 tile, independent of view pan/zoom"), canvas.Meshes.Length);
                canvas.InvalidateVisual();
            };
            meshes.Changed += draw; materials.Changed += draw; channel.SelectionChanged += (s, e) => draw();
            Func<System.Threading.Tasks.Task> refresh = async () =>
            {
                int version = ++generation; var model = vehicle; var editor = tuningEditor; var archives = sourceArchives; string level = levels.SelectedItem as string;
                var selected = sources.SelectedKeys; var next = new List<Vehicle.Piece>(); var nextOwners = new Dictionary<Vehicle.Piece, string>(); var errors = new List<string>();
                if (model == null || level == null) { updating = true; current.Clear(); owners.Clear(); materials.SetItems(new KeyValuePair<string, string>[0]); meshes.SetItems(new KeyValuePair<string, string>[0]); updating = false; draw(); return; }
                if (selected.Contains("$vehicle")) foreach (var piece in model.Levels[level].Where(piece => piece.TemplateUv >= 0 && (piece.Uv1 != null || piece.Uv2 != null))) { next.Add(piece); nextOwners[piece] = ""; }
                var parts = tuningEditor == null ? new TuningEditor.Part[0] : tuningEditor.PreviewParts;
                foreach (var part in parts.Where(part => selected.Contains(part.Model)).GroupBy(part => part.Model, StringComparer.OrdinalIgnoreCase).Select(group => group.First()))
                {
                    status.Text = Ui.Text("Загрузка UV:", "Loading UV:") + " " + part.Model;
                    await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                    if (generation != version || vehicle != model || tuningEditor != editor || sourceArchives != archives) return;
                    try
                    {
                        string key = part.Model + "|" + part.FilePath + "|" + part.Bone + "|" + level;
                        List<Vehicle.Piece> pieces;
                        if (!cache.TryGetValue(key, out pieces))
                        {
                            var file = FindTuningModel(part.Model, part.FilePath, tuningEditor == null ? null : tuningEditor.ImportedPath);
                            var bone = model.Bones.Values.FirstOrDefault(b => String.Equals(b.Name, part.Bone, StringComparison.OrdinalIgnoreCase));
                            pieces = await System.Threading.Tasks.Task.Run(() => Vehicle.TuningTemplatePieces(file, level, bone == null ? -1 : bone.Tag));
                            if (generation != version || vehicle != model || tuningEditor != editor || sourceArchives != archives) return;
                            if (cache.Count >= 32) cache.Clear(); cache[key] = pieces;
                        }
                        foreach (var piece in pieces) { next.Add(piece); nextOwners[piece] = part.Model; }
                    }
                    catch (Exception ex) { errors.Add(part.Model + ": " + ex.Message); }
                }
                if (version != generation || vehicle != model || tuningEditor != editor || sourceArchives != archives) return;
                updating = true; current = next; owners.Clear(); foreach (var pair in nextOwners) owners[pair.Key] = pair.Value;
                materials.SetItems(current.Select(materialKey).Distinct().OrderBy(name => name).Select(name => new KeyValuePair<string, string>(name, name)));
                var groups = current.GroupBy(meshKey).ToArray();
                Func<Vehicle.Piece, string> label = piece => (owners[piece] == "" ? "" : owners[piece] + " · ") + (model.Bones.ContainsKey(piece.Bone) ? model.Bones[piece.Bone].Name : "mesh");
                meshes.SetItems(groups.Select(group => new KeyValuePair<string, string>(group.Key, label(group.First()) + (groups.Count(other => label(other.First()) == label(group.First())) > 1 ? " · " + group.First().Bone : ""))));
                updating = false; canvas.AutoFrame = false; canvas.Zoom = 1; canvas.Pan = new Vector(); draw();
                if (errors.Count > 0) { status.Text += " · " + String.Join("; ", errors); status.ToolTip = String.Join(Environment.NewLine, errors); }
            };
            sources.Changed += async () => { if (!updating) await refresh(); };
            root.Unloaded += (s, e) => { generation++; cache.Clear(); };
            ObserveArea(root, () =>
            {
                string level = levels.SelectedItem as string;
                var parts = tuningEditor == null ? new TuningEditor.Part[0] : tuningEditor.PreviewParts;
                string stamp = (tuningEditor == null ? "" : tuningEditor.ImportedPath) + ":" + String.Join(";", parts.Select(part => part.Model + "|" + part.FilePath + "|" + part.Bone));
                if (vehicle == last && level == lod && stamp == partStamp && sourceArchives == lastArchives && tuningEditor == lastEditor) return;
                var keep = vehicle == last ? sources.SelectedKeys : new HashSet<string>(new[] { "$vehicle" });
                generation++; if (vehicle != last || sourceArchives != lastArchives || tuningEditor != lastEditor || stamp != partStamp) cache.Clear(); last = vehicle; lastArchives = sourceArchives; lastEditor = tuningEditor; lod = level; partStamp = stamp; updating = true;
                sources.SetItems(new[] { new KeyValuePair<string, string>("$vehicle", Ui.Text("Автомобиль", "Vehicle")) }.Concat(parts.Where(part => !String.IsNullOrWhiteSpace(part.Model)).Select(part => part.Model).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name).Select(name => new KeyValuePair<string, string>(name, name))));
                sources.Choices.UnselectAll(); foreach (UvChoice item in sources.Choices.Items) if (keep.Contains(item.Key)) sources.Choices.SelectedItems.Add(item);
                updating = false; var ignored = refresh();
            }); return root;
        }
    }
}
