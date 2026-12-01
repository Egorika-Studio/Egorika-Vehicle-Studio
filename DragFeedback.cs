using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace SentinelViewer
{
    enum DropVisual { Before, After, Link, Waiting }

    static partial class DragFeedback
    {
        sealed class Hint : Adorner
        {
            internal DropVisual Mode;
            internal string Description;
            internal Hint(UIElement target) : base(target) { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext drawing)
            {
                double width = Math.Max(12, AdornedElement.RenderSize.Width), height = Math.Max(8, AdornedElement.RenderSize.Height);
                var color = Mode == DropVisual.Before || Mode == DropVisual.After ? Color.FromRgb(255, 177, 55) : Mode == DropVisual.Waiting ? Color.FromRgb(160, 165, 170) : Color.FromRgb(98, 196, 156);
                var brush = new SolidColorBrush(color);
                if (Mode == DropVisual.Before || Mode == DropVisual.After)
                {
                    double y = Mode == DropVisual.Before ? 1 : height - 1;
                    drawing.DrawLine(new Pen(brush, 2), new Point(0, y), new Point(width, y));
                    drawing.DrawEllipse(brush, null, new Point(3, y), 3, 3);
                }
                else drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B)), new Pen(brush, 1.5), new Rect(0.75, 0.75, width - 1.5, height - 1.5), 2, 2);
                var text = new FormattedText(Description ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(TextElement.GetFontFamily(AdornedElement), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                text.MaxTextWidth = Math.Max(40, width - 16); text.MaxLineCount = 2; text.Trimming = TextTrimming.CharacterEllipsis;
                double yText = Mode == DropVisual.Before || height > 90 ? 4 : Math.Max(0, height - text.Height - 4);
                drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(235, 35, 35, 35)), null, new Rect(6, yText, Math.Min(width - 8, text.Width + 8), text.Height + 3), 2, 2);
                drawing.DrawText(text, new Point(10, yText + 1));
            }
        }
        static readonly Dictionary<FrameworkElement, Hint> hints = new Dictionary<FrameworkElement, Hint>();
        internal static void Show(FrameworkElement target, DropVisual mode, string description)
        {
            Hint hint;
            if (!hints.TryGetValue(target, out hint))
            {
                var layer = AdornerLayer.GetAdornerLayer(target); if (layer == null) return;
                hint = new Hint(target); hints[target] = hint; layer.Add(hint);
            }
            if (hint.Mode == mode && hint.Description == description) return;
            hint.Mode = mode; hint.Description = description; hint.InvalidateVisual();
        }
        internal static string Description(FrameworkElement target) { Hint hint; return hints.TryGetValue(target, out hint) ? hint.Description : null; }
        internal static void Hide(FrameworkElement target)
        {
            Hint hint; if (!hints.TryGetValue(target, out hint)) return;
            var layer = VisualTreeHelper.GetParent(hint) as AdornerLayer; if (layer != null) layer.Remove(hint); hints.Remove(target);
        }
        internal static void ClearAll() { foreach (var target in hints.Keys.ToArray()) Hide(target); }
    }
}
