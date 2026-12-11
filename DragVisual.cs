using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace SentinelViewer
{
    interface IDragLabel { string DragLabel { get; } }
    static partial class DragFeedback
    {
        [StructLayout(LayoutKind.Sequential)] struct CursorPoint { internal int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr handle, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr handle, int index, int value);
        internal static bool IsDragging { get; private set; }
        static Image FindDragImage(DependencyObject source)
        {
            var image = source as Image; if (image != null && image.Source != null) return image;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(source); i++) { var found = FindDragImage(VisualTreeHelper.GetChild(source, i)); if (found != null) return found; }
            return null;
        }
        internal static FrameworkElement CreateDragVisual(FrameworkElement source, object data)
        {
            var block = source as TextBlock; string title = block == null ? null : block.Text;
            var transfer = data as IDataObject;
            if (data is TuningEditor.Part) title = ((TuningEditor.Part)data).Model;
            var named = data as IDragLabel; if (named != null) title = named.DragLabel;
            if (transfer != null)
            {
                title = transfer.GetData("Egorika.WheelAsset") as string ?? title;
                var part = transfer.GetData(typeof(TuningEditor.Part)) as TuningEditor.Part; if (part != null) title = part.Model;
            }
            var content = new StackPanel { IsHitTestVisible = false, Background = null };
            var thumbnail = FindDragImage(source);
            if (!(data is TuningEditor.Part) && thumbnail != null) content.Children.Add(new Image { Source = thumbnail.Source, Width = 82, Height = 82, Opacity = 0.85, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left });
            content.Children.Add(new TextBlock { Text = title ?? Ui.Text("Перемещение", "Moving"), Foreground = Brushes.White, FontFamily = StudioTheme.UiFont, FontSize = 13,
                MaxWidth = 250, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2) });
            return content;
        }
        internal static DragDropEffects Drag(FrameworkElement source, object data, DragDropEffects effects)
        {
            var content = CreateDragVisual(source, data);
            bool image = ((StackPanel)content).Children.Count > 1;
            var ghost = new Popup { AllowsTransparency = true, StaysOpen = true, Focusable = false, IsHitTestVisible = false, Placement = PlacementMode.Relative, PlacementTarget = source, Child = content };
            ghost.Opened += (s, e) => { var host = PresentationSource.FromVisual(content) as HwndSource; if (host != null) SetWindowLong(host.Handle, -20, GetWindowLong(host.Handle, -20) | 0x20 | 0x08000000); };
            int previousX = Int32.MinValue, previousY = Int32.MinValue;
            Action move = () =>
            {
                if (PresentationSource.FromVisual(source) == null) { ghost.IsOpen = false; return; }
                CursorPoint point; if (!GetCursorPos(out point)) return;
                if (point.X == previousX && point.Y == previousY) return; previousX = point.X; previousY = point.Y;
                var local = source.PointFromScreen(new Point(point.X, point.Y));
                ghost.HorizontalOffset = local.X + (image ? -30 : 8); ghost.VerticalOffset = local.Y + (image ? -28 : 8);
            };
            var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) }; timer.Tick += (s, e) => move();
            GiveFeedbackEventHandler feedback = (s, e) => move(); source.GiveFeedback += feedback;
            double opacity = source.Opacity;
            try { IsDragging = true; move(); ghost.IsOpen = true; source.Opacity = opacity * 0.45; timer.Start(); return DragDrop.DoDragDrop(source, data, effects); }
            finally { timer.Stop(); source.GiveFeedback -= feedback; ghost.IsOpen = false; source.Opacity = opacity; IsDragging = false; ClearAll(); }
        }
    }
}
