using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Media;

namespace SentinelViewer
{
    enum PaintFinish { Classic, Matte, Chrome, Worn, Metal }

    static class PaintFinishes
    {
        internal static PaintFinish ForPalette(string[] row)
        {
            if (row == null) return PaintFinish.Classic;
            int id; Int32.TryParse(row[0], out id);
            if (id == 120) return PaintFinish.Chrome;
            if (id >= 117 && id <= 119 || id == 158 || id == 159) return PaintFinish.Metal;
            if (row[1].StartsWith("Matte ", StringComparison.OrdinalIgnoreCase)) return PaintFinish.Matte;
            if (row[1].StartsWith("Worn ", StringComparison.OrdinalIgnoreCase)) return PaintFinish.Worn;
            return PaintFinish.Classic;
        }
        internal static string Label(PaintFinish finish)
        {
            switch (finish)
            {
                case PaintFinish.Matte: return Ui.Text("Матовый", "Matte");
                case PaintFinish.Chrome: return Ui.Text("Хром", "Chrome");
                case PaintFinish.Worn: return Ui.Text("Worn · изношенный", "Worn");
                case PaintFinish.Metal: return Ui.Text("Металл", "Metal");
                default: return Ui.Text("Классический", "Classic");
            }
        }
    }

    sealed partial class Viewer
    {
        readonly Dictionary<int, PaintFinish> paintFinishes = new Dictionary<int, PaintFinish>();
        readonly Dictionary<int, Button> paintFinishButtons = new Dictionary<int, Button>();
        PaintFinish ChannelFinish(int layer)
        {
            if (layer != 1 && layer != 2) return PaintFinish.Classic;
            PaintFinish finish; if (paintFinishes.TryGetValue(layer, out finish)) return finish;
            TextBox field; return paintFields.TryGetValue(layer, out field) && String.Equals(field.Text, "Chrome", StringComparison.OrdinalIgnoreCase) ? PaintFinish.Chrome : PaintFinish.Classic;
        }
        void SetPreviewFinish(int layer, PaintFinish finish)
        {
            if ((layer != 1 && layer != 2) || !Enum.IsDefined(typeof(PaintFinish), finish)) return;
            paintFinishes[layer] = finish;
            // Old projects stored Chrome in place of RGB. New controls keep RGB and finish independent.
            if (String.Equals(paintFields[layer].Text, "Chrome", StringComparison.OrdinalIgnoreCase)) paintFields[layer].Text = "#C6D1DC";
            ApplyPaint();
        }
        Button CreatePaintFinishButton(int layer, string channel)
        {
            var button = new Button { Width = 29, Padding = new Thickness(1, 0, 1, 0), Margin = new Thickness(0, 0, 4, 0), Tag = "PaintFinish" };
            paintFinishButtons[layer] = button;
            button.Click += (s, e) =>
            {
                var menu = StudioTheme.PopupMenu(button);
                foreach (PaintFinish value in Enum.GetValues(typeof(PaintFinish)))
                {
                    PaintFinish finish = value;
                    var item = AddMenu(menu, PaintFinishes.Label(finish), () => SetPreviewFinish(layer, finish));
                    if (ChannelFinish(layer) == finish) item.Background = StudioTheme.Header;
                }
                button.ContextMenu = menu; menu.IsOpen = true;
            };
            button.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, channel + " " + Ui.Text("материал", "finish"));
            UpdatePaintFinishButtons(); return button;
        }
        void UpdatePaintFinishButtons()
        {
            foreach (var pair in paintFinishButtons)
            {
                var finish = ChannelFinish(pair.Key);
                string text = finish == PaintFinish.Matte ? "Mt" : finish == PaintFinish.Chrome ? "Cr" : finish == PaintFinish.Worn ? "Wr" : finish == PaintFinish.Metal ? "Me" : "Cl";
                pair.Value.Content = new TextBlock { Text = text + " ▾", FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
                pair.Value.ToolTip = Ui.Text("Материал RGB: ", "RGB finish: ") + PaintFinishes.Label(finish);
            }
        }
        void SetPaletteChannel(int layer, string[] row)
        {
            paintFields[layer].Text = PaletteChannelValue(layer, row);
            if (layer == 1 || layer == 2) paintFinishes[layer] = PaintFinishes.ForPalette(row); else paintFinishes.Remove(layer);
        }
        static string PaletteChannelValue(int layer, string[] row) { return row == null ? "" : layer == 1 || layer == 2 ? PaletteValue(row) : row[2]; }
        void OpenPaintPalette(System.Windows.FrameworkElement anchor, int layer, TextBox field)
        {
            if (variationPalette != null) variationPalette.IsOpen = false;
            var popup = new System.Windows.Controls.Primitives.Popup { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
            variationPalette = popup; TextBox search;
            var body = CreateColorPalette(id =>
            {
                var row = palette.FirstOrDefault(color => color[0] == id); if (row == null) return; ApplyRgbSample(layer, row); ApplyPaint();
            }, () => popup.IsOpen = false, out search, true);
            var reset = Button(Ui.Text("Исходный цвет", "Original color"), () => { field.Clear(); paintFinishes.Remove(layer); ApplyPaint(); popup.IsOpen = false; });
            DockPanel.SetDock(reset, Dock.Top); ((DockPanel)body).Children.Insert(0, reset);
            popup.Child = new Border { Background = StudioTheme.Panel, Child = body, CornerRadius = new System.Windows.CornerRadius(4) };
            popup.Closed += (s, e) => { if (ReferenceEquals(variationPalette, popup)) variationPalette = null; };
            popup.Opened += (s, e) => search.Dispatcher.BeginInvoke(new Action(() => { if (popup.IsOpen) search.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
            popup.IsOpen = true;
        }
        void ApplyRgbSample(int layer, string[] row) { paintFields[layer].Text = row[2]; if (layer == 1 || layer == 2) paintFinishes[layer] = PaintFinishes.ForPalette(row); }
    }
}
