using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static readonly DependencyProperty XmlNavigationReadyProperty = DependencyProperty.RegisterAttached("XmlNavigationReady", typeof(bool), typeof(Viewer), new PropertyMetadata(false));
        static readonly DependencyProperty XmlScrollQueuedProperty = DependencyProperty.RegisterAttached("XmlScrollQueued", typeof(bool), typeof(Viewer), new PropertyMetadata(false));

        static void SelectXmlRange(TextBox text, int start, int length)
        {
            start = Math.Max(0, Math.Min(text.Text.Length, start)); length = Math.Max(0, Math.Min(text.Text.Length - start, length));
            text.Select(start, length);
            if (!(bool)text.GetValue(XmlNavigationReadyProperty))
            {
                text.SetValue(XmlNavigationReadyProperty, true);
                text.Loaded += (s, e) => QueueXmlScroll(text);
                text.IsVisibleChanged += (s, e) => { if (text.IsVisible) QueueXmlScroll(text); };
            }
            QueueXmlScroll(text);
        }

        static void QueueXmlScroll(TextBox text)
        {
            if (!text.IsLoaded || !text.IsVisible || (bool)text.GetValue(XmlScrollQueuedProperty)) return;
            text.SetValue(XmlScrollQueuedProperty, true);
            text.Dispatcher.BeginInvoke(new Action(() =>
            {
                text.SetValue(XmlScrollQueuedProperty, false);
                if (!text.IsLoaded || !text.IsVisible) return;
                // WPF returns -1 until the TextBox view has laid out this character.
                // Keep the selection while hidden; scroll only after a valid line exists.
                int line = text.GetLineIndexFromCharacterIndex(Math.Min(text.SelectionStart, text.Text.Length));
                if (line >= 0 && line < text.LineCount) text.ScrollToLine(line);
            }), DispatcherPriority.Loaded);
        }
    }
}
