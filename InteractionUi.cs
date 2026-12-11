using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        FrameworkElement VariationExtraBlocks(VehicleMetadata data)
        {
            var blocks = new WrapPanel { Margin = new Thickness(3) };
            Func<string, StackPanel> card = title =>
            {
                var body = new StackPanel(); body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 2, 7) });
                blocks.Children.Add(new Border { Child = body, Background = StudioTheme.Header, Padding = new Thickness(8), Margin = new Thickness(4), MinWidth = 245, MaxWidth = 430, CornerRadius = new CornerRadius(4) }); return body;
            };
            var plates = data.Variation.Element("plateProbabilities"); var probabilities = plates == null ? null : plates.Element("Probabilities");
            foreach (var item in probabilities == null ? Enumerable.Empty<XElement>() : probabilities.Elements("Item"))
            {
                var node = item; var body = card(Ui.Text("Номерной знак", "License plate"));
                var name = data.Fields(false, "plateProbabilities").FirstOrDefault(field => field.Node == item.Element("Name"));
                var chance = data.Fields(false, "plateProbabilities").FirstOrDefault(field => field.Node == item.Element("Value"));
                if (name != null) { var input = MetadataInput(name); input.ToolTip = Ui.Text("Тип фона номерного знака при появлении автомобиля в игре.", "Plate background type used when the vehicle spawns."); body.Children.Add(input); }
                if (chance != null) { body.Children.Add(new TextBlock { Text = Ui.Text("Вес выбора", "Selection weight"), Margin = new Thickness(3, 6, 3, 2) }); var input = MetadataInput(chance, 90); input.HorizontalAlignment = HorizontalAlignment.Left; input.ToolTip = chance.Description; body.Children.Add(input); if (!VisualDescendants(blocks).OfType<FrameworkElement>().Any(e => (string)e.GetValue(TutorialAnchorProperty) == "variationPlate")) MarkTutorialAnchor(input, "variationPlate"); input.LostKeyboardFocus += (s, e) => Dispatcher.BeginInvoke(new Action(() => TutorialPerformed("variationPlate", chance.Value))); }
                var actions = new WrapPanel(); body.Children.Add(actions); actions.Children.Add(Button(Ui.Text("Предпросмотр номеров", "Plate preview"), ShowLicensePlates));
                actions.Children.Add(Button(Ui.Text("Удалить", "Remove"), () => { if (!CommitMetadataEdits()) return; node.Remove(); MetadataEdited(true); }));
            }
            var addPlate = card(Ui.Text("Типы номеров", "Plate types")); addPlate.Children.Add(Button("+ " + Ui.Text("Добавить тип номера", "Add plate type"), () => { if (CommitMetadataEdits()) data.AddVariationRow("plateProbabilities"); }));
            foreach (var input in VisualDescendants(blocks).OfType<TextBox>().Where(b => (string)b.GetValue(TutorialAnchorProperty) == "variationPlate"))
                input.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { input.GetBindingExpression(TextBox.TextProperty).UpdateSource(); TutorialPerformed("variationPlate", input.Text); e.Handled = true; } };
            var windows = card(Ui.Text("Окна с открытыми краями", "Windows with exposed edges"));
            foreach (var field in data.Fields(false, "windowsWithExposedEdges").Where(field => field.Node.Name == "Item"))
            {
                var saved = field; var row = new DockPanel(); var remove = AreaButton("×", Ui.Text("Удалить только это окно", "Remove only this window"), () => { if (CommitMetadataEdits()) data.RemoveRow(saved); }); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
                var input = MetadataInput(field); input.ToolTip = Ui.Text("Имя окна/детали, для которого игра обрабатывает открытые края.", "Window or part name whose exposed edges are handled by the game."); row.Children.Add(input); windows.Children.Add(row);
            }
            windows.Children.Add(Button("+ " + Ui.Text("Добавить окно", "Add window"), () => { if (CommitMetadataEdits()) data.AddVariationRow("windowsWithExposedEdges"); })); return blocks;
        }

        void CompleteTooltips(DependencyObject root)
        {
            foreach (var element in VisualDescendants(root).OfType<FrameworkElement>())
            {
                if (element.ToolTip != null) continue;
                var button = element as Button; var check = element as CheckBox; var label = button == null ? check == null ? null : check.Content as string : button.Content as string;
                if (!String.IsNullOrWhiteSpace(label)) element.ToolTip = label;
            }
        }
    }
}
