using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace SentinelViewer
{
    sealed class WheelPreviewViewport : DockPanel
    {
        readonly Viewport3D viewport = new Viewport3D();
        readonly Model3DGroup scene = new Model3DGroup();
        readonly Image frame = new Image { IsHitTestVisible = false, Stretch = Stretch.Fill };
        readonly Grid surface;
        readonly DispatcherTimer renderDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        WheelRasterScene raster;
        bool rendering;
        int renderVersion;
        internal BitmapSource RenderedFrame { get { return frame.Source as BitmapSource; } }
        readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = 34, NearPlaneDistance = 0.001, FarPlaneDistance = 10000 };
        readonly TextBlock caption = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0) };
        readonly TextBlock hint = new TextBlock { Text = Ui.Text("Перетаскивание — вращение · Shift — сдвиг · колесо — масштаб", "Drag to orbit · Shift to pan · scroll to zoom"), Foreground = Brushes.Gray, FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
        Point3D center;
        double radius = 0.5, yaw = Math.PI, pitch = 0.12, zoom = 1;
        Vector3D pan;
        Point last;
        bool dragging, panning;
        string selectionKey;
        internal int Revision { get; private set; }
        internal List<Vehicle.Piece> Pieces { get; private set; }
        internal Camera Camera { get { return camera; } }

        internal WheelPreviewViewport()
        {
            Background = new SolidColorBrush(Color.FromRgb(38, 38, 38)); ClipToBounds = true;
            var bar = new DockPanel { Margin = new Thickness(3) }; SetDock(bar, Dock.Top); Children.Add(bar);
            foreach (var option in new[] { new[] { "3D", "3D" }, new[] { Ui.Text("Спереди", "Front"), "front" }, new[] { Ui.Text("Сбоку", "Side"), "side" }, new[] { Ui.Text("Сброс", "Reset"), "reset" } })
            {
                string action = option[1]; var button = new Button { Content = option[0], Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(1), ToolTip = option[0], FontSize = 11 };
                SetDock(button, Dock.Right); bar.Children.Add(button);
                button.Click += (s, e) => { if (action == "reset") Reset(); else { yaw = action == "side" ? Math.PI / 2 : Math.PI; pitch = action == "3D" ? 0.18 : 0; UpdateCamera(); } };
            }
            bar.Children.Add(caption);
            SetDock(hint, Dock.Bottom); Children.Add(hint);
            surface = new Grid { Background = Brushes.Transparent, ClipToBounds = true, Focusable = true }; Children.Add(surface);
            viewport.Camera = camera; viewport.Children.Add(new ModelVisual3D { Content = scene }); surface.Children.Add(viewport);
            surface.Children.Add(frame); surface.SizeChanged += (s, e) => RequestRender();
            renderDelay.Tick += (s, e) => { renderDelay.Stop(); RenderFrame(); };
            Loaded += (s, e) => RequestRender(); Unloaded += (s, e) => { renderDelay.Stop(); renderVersion++; };
            surface.MouseDown += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle && e.ChangedButton != MouseButton.Right) return;
                surface.Focus(); if (e.ClickCount == 2) { Reset(); e.Handled = true; return; }
                dragging = true; panning = e.ChangedButton == MouseButton.Right || (Keyboard.Modifiers & ModifierKeys.Shift) != 0; last = e.GetPosition(surface); surface.CaptureMouse(); e.Handled = true;
            };
            surface.MouseMove += (s, e) =>
            {
                if (!dragging) return; var next = e.GetPosition(surface); var delta = next - last; last = next;
                if (panning) Pan(delta.X, delta.Y, Math.Max(1, surface.ActualHeight)); else Orbit(delta.X, delta.Y); e.Handled = true;
            };
            surface.MouseUp += (s, e) => { if (!dragging) return; dragging = false; surface.ReleaseMouseCapture(); RequestRender(); e.Handled = true; };
            surface.LostMouseCapture += (s, e) => dragging = false;
            surface.MouseWheel += (s, e) => { Zoom(e.Delta); e.Handled = true; };
            Reset();
        }

        internal void BeginSelection(string key)
        {
            if (selectionKey == key) return;
            selectionKey = key; Pieces = null; raster = null; frame.Source = null; viewport.Visibility = Visibility.Visible; scene.Children.Clear(); caption.Text = Ui.Text("Загрузка колеса…", "Loading wheel…");
            Reset();
        }

        internal void SetPieces(List<Vehicle.Piece> pieces, string label, WheelRasterScene prepared = null)
        {
            var bounds = Rect3D.Empty; foreach (var piece in pieces) bounds.Union(piece.Model.Bounds);
            if (bounds.IsEmpty) throw new InvalidOperationException("The wheel preview contains no geometry.");
            if (Pieces == null)
            {
                center = new Point3D(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ / 2);
                radius = Math.Max(0.001, Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ)) / 2);
            }
            Pieces = pieces; scene.Children.Clear();
            WheelPresentation.Add(scene, pieces);
            raster = prepared ?? new WheelRasterScene(pieces);
            caption.Text = label; caption.ToolTip = label; Revision++; UpdateCamera();
        }

        internal void Orbit(double dx, double dy)
        { yaw -= dx * 0.009; pitch = Math.Max(-1.52, Math.Min(1.52, pitch + dy * 0.009)); UpdateCamera(); }
        internal void Zoom(int delta)
        { zoom = Math.Max(0.15, Math.Min(15, zoom * Math.Exp(-delta / 1000.0))); UpdateCamera(); }
        internal void Pan(double dx, double dy, double height)
        {
            var look = camera.LookDirection; look.Normalize(); var right = Vector3D.CrossProduct(look, new Vector3D(0, 0, 1)); right.Normalize();
            var up = Vector3D.CrossProduct(right, look); up.Normalize();
            pan += (-right * dx + up * dy) * (radius * 3.5 * zoom / height); UpdateCamera();
        }
        internal void Reset() { yaw = Math.PI; pitch = 0.12; zoom = 1; pan = new Vector3D(); UpdateCamera(); }
        void UpdateCamera()
        {
            var direction = new Vector3D(Math.Cos(yaw) * Math.Cos(pitch), Math.Sin(yaw) * Math.Cos(pitch), Math.Sin(pitch));
            var target = center + pan; double distance = radius * 4.3 * zoom;
            camera.Position = target + direction * distance; camera.LookDirection = -direction * distance; camera.UpDirection = new Vector3D(0, 0, 1);
            RequestRender();
        }
        void RequestRender() { renderVersion++; if (IsLoaded && raster != null && !renderDelay.IsEnabled) renderDelay.Start(); }
        async void RenderFrame()
        {
            if (rendering || raster == null || !IsLoaded || surface.ActualWidth < 1 || surface.ActualHeight < 1) return;
            rendering = true; var snapshot = raster; int version = renderVersion;
            var position = camera.Position; var look = camera.LookDirection; var up = camera.UpDirection; double fov = camera.FieldOfView;
            bool hardware = WheelGpuRenderer.Backend == "Direct3D11 hardware";
            double scale = Math.Min(1, (dragging && !hardware ? 300.0 : 760.0) / Math.Max(surface.ActualWidth, surface.ActualHeight));
            int width = Math.Max(16, (int)Math.Round(surface.ActualWidth * scale)), height = Math.Max(16, (int)Math.Round(surface.ActualHeight * scale));
            try
            {
                var result = await Task.Run(() => snapshot.Render(position, look, up, fov, width, height));
                if (IsLoaded && snapshot == raster) { frame.Source = result; viewport.Visibility = Visibility.Hidden; }
            }
            catch (Exception ex) { hint.ToolTip = ex.Message; viewport.Visibility = Visibility.Visible; }
            finally { rendering = false; if (IsLoaded && version != renderVersion && raster != null) renderDelay.Start(); }
        }
    }
}
