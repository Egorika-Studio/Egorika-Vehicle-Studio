using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        internal static readonly string[][] EditorGroups = { new[] { "viewport", "uv", "objects" }, new[] { "tuning", "variations", "wheelEditor" }, new[] { "xml", "variationsXml", "wheelXml" }, new[] { "wheels", "stance" } };

        void OpenEditorSelector(FrameworkElement anchor, WorkspacePane pane)
        {
            var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
            var columns = CreateEditorSelector(pane, () => popup.IsOpen = false);
            popup.Child = new Border { Background = StudioTheme.Background, CornerRadius = new CornerRadius(5), Child = columns }; popup.IsOpen = true;
        }

        FrameworkElement CreateEditorSelector(WorkspacePane pane, Action close)
        {
            var columns = new Grid { Margin = new Thickness(8) }; columns.Resources.MergedDictionaries.Add(Resources);
            System.Windows.Documents.TextElement.SetFontFamily(columns, FontFamily); System.Windows.Documents.TextElement.SetForeground(columns, Foreground); System.Windows.Documents.TextElement.SetFontSize(columns, FontSize);
            string[] names = { Ui.Text("Общее", "General"), Ui.Text("Редакторы meta", "Meta editor"), Ui.Text("Данные", "Data"), Ui.Text("Тюнинг", "Tune") };
            for (int i = 0; i < EditorGroups.Length; i++)
            {
                columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); var panel = new StackPanel { Width = 185, Margin = new Thickness(3) }; Grid.SetColumn(panel, i); columns.Children.Add(panel);
                panel.Children.Add(new TextBlock { Text = names[i], Foreground = Brushes.Gray, Margin = new Thickness(7, 1, 7, 9), FontSize = 12 });
                foreach (string kind in EditorGroups[i].Where(ReleaseFeatures.EditorAvailable))
                {
                    string target = kind; var content = new DockPanel(); var icon = AreaEditorGlyph(kind, false); icon.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(icon, Dock.Left); content.Children.Add(icon); content.Children.Add(new TextBlock { Text = AreaName(kind), VerticalAlignment = VerticalAlignment.Center });
                    var button = new Button { Content = content, Height = 28, Padding = new Thickness(7, 3, 7, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch, Focusable = true, Background = kind == pane.Kind ? new SolidColorBrush(Color.FromRgb(49, 86, 118)) : Brushes.Transparent };
                    var frame = new FrameworkElementFactory(typeof(Border)); frame.Name = "Face"; frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty)); frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty)); frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
                    var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch); presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); frame.AppendChild(presenter);
                    var template = new ControlTemplate(typeof(Button)) { VisualTree = frame }; var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(65, 65, 65)), "Face")); template.Triggers.Add(hover); button.Template = template;
                    button.Click += (s, e) => { if (!CommitMetadataEdits()) return; ChangeAreaEditor(pane, target); close(); }; panel.Children.Add(button);
                }
            }
            columns.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { close(); e.Handled = true; } }; return columns;
        }

        FrameworkElement CreateWheelArea()
        {
            var root = new DockPanel { Margin = new Thickness(6) };
            var bar = new DockPanel { Tag = "AreaHeader" }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var edit = HeaderIcon(StudioIcons.Image("Properties"), Ui.Text("Редактор паков…", "Pack editor…"), ShowWheelPackEditor); DockPanel.SetDock(edit, Dock.Right); bar.Children.Add(edit);
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; bar.Children.Add(name);
            var browser = new DockPanel(); root.Children.Add(browser); Vehicle last = null; int version = -1, catalog = -1;
            ObserveArea(root, () =>
            {
                name.Text = PathLabel(currentNormal);
                if (last == vehicle && version == wheelContextVersion && catalog == wheelCatalogRevision) return;
                last = vehicle; version = wheelContextVersion; catalog = wheelCatalogRevision;
                PopulateWheelBrowser(browser, () => root.IsLoaded && last == vehicle && version == wheelContextVersion, true);
            });
            return root;
        }

        static string PathLabel(string path) { return String.IsNullOrEmpty(path) ? "" : System.IO.Path.GetFileNameWithoutExtension(path); }
    }
}
