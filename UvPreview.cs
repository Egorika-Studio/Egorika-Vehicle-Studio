using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class UvCanvas : FrameworkElement
        {
            internal MeshGeometry3D[] Meshes = new MeshGeometry3D[0];
            MeshGeometry3D[] renderedMeshes; StreamGeometry[] cachedGeometries;
            internal double Zoom = 1, FillOpacity = 0.25, LineWidth = 0.65;
            internal Color Ink = Color.FromRgb(224, 168, 83);
            internal Vector Pan; Point drag; bool dragging;
            internal UvCanvas()
            {
                ClipToBounds = true; Focusable = true;
                MouseWheel += (s, e) => { Zoom = Math.Max(0.2, Math.Min(20, Zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15))); InvalidateVisual(); e.Handled = true; };
                MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { dragging = true; drag = e.GetPosition(this); CaptureMouse(); } };
                MouseMove += (s, e) => { if (!dragging) return; var next = e.GetPosition(this); Pan += next - drag; drag = next; InvalidateVisual(); };
                MouseUp += (s, e) => { if (dragging) { dragging = false; ReleaseMouseCapture(); } };
            }
            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawRectangle(StudioTheme.Panel, null, new Rect(RenderSize));
                double size = Math.Max(1, Math.Min(ActualWidth, ActualHeight) - 42) * Zoom;
                var origin = new Point((ActualWidth - size) / 2 + Pan.X, (ActualHeight - size) / 2 + Pan.Y);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(37, 37, 37)), new Pen(Brushes.Gray, 1), new Rect(origin, new Size(size, size)));
                DrawUv(dc, origin, size);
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
            internal void DrawUv(DrawingContext dc, Point origin, double size)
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
                    foreach (var triangle in Triangles()) { points.AddRange(triangle); if (points.Count >= 768) flush(); }
                    flush(); cachedGeometries = batches.ToArray(); renderedMeshes = Meshes;
                }
                dc.PushTransform(new MatrixTransform(new Matrix(size, 0, 0, size, origin.X, origin.Y)));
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
            var materials = new ComboBox { MinWidth = 110, MaxWidth = 250, Height = 24, ToolTip = Ui.Text("Материал", "Material") };
            var meshes = new ComboBox { MinWidth = 90, MaxWidth = 200, Height = 24, ToolTip = Ui.Text("Меш", "Mesh") };
            bar.Children.Add(channel); bar.Children.Add(materials); bar.Children.Add(meshes);
            bar.Children.Add(Button(Ui.Text("Вписать", "Fit"), () => { canvas.Zoom = 1; canvas.Pan = new Vector(); canvas.InvalidateVisual(); }));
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
            var current = new List<Vehicle.Piece>(); Vehicle last = null; string lod = null; bool updating = false;
            Action draw = () =>
            {
                if (updating) return; string material = materials.SelectedIndex <= 0 ? null : materials.SelectedItem as string; int selected = meshes.SelectedIndex;
                var chosen=current.Where((piece,index)=>(selected<=0||index==selected-1)&&(material==null||piece.MaterialName==material)).ToArray();
                canvas.Meshes = chosen.Where(piece=>channel.SelectedIndex!=0||piece.TemplateUv>=0).Select(piece=>UvMesh(piece,channel.SelectedIndex==0?piece.TemplateUv:channel.SelectedIndex-1)).Where(mesh=>mesh!=null).ToArray();
                status.ToolTip=String.Join(Environment.NewLine,chosen.Where(p=>p.TemplateUv>=0).Select(p=>p.MaterialName+" → "+p.TemplateReason).Distinct());
                status.Text = canvas.Meshes.Length == 0 && channel.SelectedIndex==0 ? Ui.Text("UV ливреи не определён. Выберите материал и UV вручную.","Livery UV not detected. Select the material and UV manually.") : canvas.Meshes.Length == 0 ? Ui.Text("У выбранных мешей нет этого UV-канала.", "The selected meshes have no data in this UV channel.") : String.Format(Ui.Text("Мешей: {0} · Экспортируется квадрат 0–1, без сдвига и масштаба вида", "Meshes: {0} · Export uses the 0–1 tile, independent of view pan/zoom"), canvas.Meshes.Length);
                canvas.InvalidateVisual();
            };
            meshes.SelectionChanged += (s, e) => draw(); materials.SelectionChanged += (s, e) => draw(); channel.SelectionChanged += (s, e) => draw();
            ObserveArea(root, () =>
            {
                string level = levels.SelectedItem as string; if (vehicle == last && level == lod) return; last = vehicle; lod = level; updating = true;
                current = vehicle == null || level == null ? new List<Vehicle.Piece>() : vehicle.Levels[level].Where(piece => piece.Uv1 != null || piece.Uv2 != null).ToList();
                materials.ItemsSource = new[] { Ui.Text("Все материалы", "All materials") }.Concat(current.Select(piece => piece.MaterialName).Distinct().OrderBy(name => name)).ToArray(); materials.SelectedIndex = 0;
                meshes.ItemsSource = new[] { Ui.Text("Все меши", "All meshes") }.Concat(current.Select((piece, i) => (i + 1) + " · " + (vehicle.Bones.ContainsKey(piece.Bone) ? vehicle.Bones[piece.Bone].Name : "mesh"))).ToArray(); meshes.SelectedIndex = 0; updating = false; draw();
            }); return root;
        }
    }
}
