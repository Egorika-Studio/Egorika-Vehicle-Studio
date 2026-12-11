using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed class MetadataChange
    {
        public string File { get; set; }
        public string Kind { get; set; }
        public string Path { get; set; }
        public string Before { get; set; }
        public string After { get; set; }
        internal Action Restore;
    }
    static class MetadataDiff
    {
        internal static XDocument ReadBaseline(XElement element)
        { if (element.HasElements) return new XDocument(new XElement(element.Elements().Single())); using (var reader = System.Xml.XmlReader.Create(new StringReader(element.Value), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null })) return XDocument.Load(reader); }
        static string Value(XElement element) { return element == null ? "" : element.HasElements ? element.ToString() : element.Value; }
        static string Key(XElement element)
        {
            foreach (string field in new[] { "modelName", "kitName", "handlingName", "Name", "wheelName", "name", "slot" })
            {
                var node = element.Element(field);
                if (node != null && !node.HasElements && !String.IsNullOrWhiteSpace(node.Value)) return element.Name + "[" + field + "=" + node.Value + "]";
            }
            var id = element.Element("id");
            return element.Name + (id != null && id.Attribute("value") != null ? "[id=" + (string)id.Attribute("value") + "]" : "");
        }
        static Dictionary<string, XElement> Children(XElement element)
        {
            var result = new Dictionary<string, XElement>(); var counts = new Dictionary<string, int>();
            foreach (var child in element.Elements()) { string key = Key(child); int count; counts.TryGetValue(key, out count); counts[key] = count + 1; result.Add(key + "#" + (count + 1), child); }
            return result;
        }
        internal static List<MetadataChange> Compare(XDocument before, XDocument after, string file)
        {
            var result = new List<MetadataChange>();
            if (before == null || before.Root == null) { if (after != null && after.Root != null) result.Add(new MetadataChange { File = file, Kind = Ui.Text("Добавлено", "Added"), Path = "/" + after.Root.Name, Before = "", After = after.ToString() }); return result; }
            if (after == null || after.Root == null) { result.Add(new MetadataChange { File = file, Kind = Ui.Text("Удалено", "Removed"), Path = "/" + before.Root.Name, Before = before.ToString(), After = "" }); return result; }
            Walk(before.Root, after.Root, "/" + before.Root.Name, file, result);
            return result;
        }
        static void Walk(XElement before, XElement after, string path, string file, List<MetadataChange> changes)
        {
            Action<string, string, string, string, Action> add = (kind, suffix, left, right, restore) => changes.Add(new MetadataChange { File = file, Kind = kind, Path = path + suffix, Before = left, After = right, Restore = restore });
            if (before.Name != after.Name) { add(Ui.Text("Изменено", "Changed"), "", before.ToString(), after.ToString(), () => after.ReplaceWith(new XElement(before))); return; }
            // Moving a scalar from text to @value is one repair. Restoring half of it
            // would leave an empty value or simultaneous text and attribute values.
            bool scalarRepresentation = !before.HasElements && !after.HasElements && before.Value != after.Value &&
                !before.Attributes().Select(attr => attr.ToString()).SequenceEqual(after.Attributes().Select(attr => attr.ToString()));
            bool repeatedSections = before.Elements().Concat(after.Elements()).Select(node => node.Name).Distinct().Any(name => name.LocalName != "Item" &&
                (before.Elements(name).Count() > 1 || after.Elements(name).Count() > 1) && before.Elements(name).Count() != after.Elements(name).Count());
            if (scalarRepresentation || repeatedSections)
            {
                add(Ui.Text("Структура", "Structure"), "", before.ToString(), after.ToString(), () => { after.ReplaceAttributes(before.Attributes().Select(attr => new XAttribute(attr))); after.ReplaceNodes(before.Nodes().Select(CloneNode)); }); return;
            }
            foreach (var name in before.Attributes().Select(attr => attr.Name).Union(after.Attributes().Select(attr => attr.Name)).Where(name => !name.NamespaceName.Equals(XNamespace.Xmlns.NamespaceName)))
            {
                string left = (string)before.Attribute(name), right = (string)after.Attribute(name); if (left == right) continue;
                var capturedName = name; var capturedValue = left;
                add(Ui.Text("Изменено", "Changed"), "/@" + name, left ?? "∅", right ?? "∅", () => after.SetAttributeValue(capturedName, capturedValue));
            }
            if (!before.HasElements && !after.HasElements)
            {
                string left = before.Value, right = after.Value;
                if ((string)before.Attribute("content") == "char_array" && (string)after.Attribute("content") == "char_array") { left = String.Join(" ", left.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)); right = String.Join(" ", right.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)); }
                if (left != right) add(Ui.Text("Изменено", "Changed"), "", before.Value, after.Value, () => after.Value = before.Value);
                return;
            }
            if (before.HasElements != after.HasElements)
            {
                add(Ui.Text("Структура", "Structure"), "", before.ToString(), after.ToString(), () => after.ReplaceNodes(before.Nodes().Select(CloneNode))); return;
            }
            var old = Children(before); var current = Children(after);
            foreach (var pair in old)
            {
                XElement node;
                if (current.TryGetValue(pair.Key, out node)) Walk(pair.Value, node, path + "/" + pair.Key, file, changes);
                else
                {
                    var missing = pair.Value; int index = missing.ElementsBeforeSelf().Count();
                    add(Ui.Text("Удалено", "Removed"), "/" + pair.Key, Value(missing), "", () => { var next = after.Elements().ElementAtOrDefault(index); if (next == null) after.Add(new XElement(missing)); else next.AddBeforeSelf(new XElement(missing)); });
                }
            }
            foreach (var pair in current.Where(pair => !old.ContainsKey(pair.Key)))
            { var added = pair.Value; add(Ui.Text("Добавлено", "Added"), "/" + pair.Key, "", Value(added), () => added.Remove()); }
            var oldOrder = old.Keys.Where(current.ContainsKey).ToArray(); var newOrder = current.Keys.Where(old.ContainsKey).ToArray();
            if (!oldOrder.SequenceEqual(newOrder))
                add(Ui.Text("Порядок", "Order"), "/@order", String.Join(" → ", oldOrder), String.Join(" → ", newOrder), () => { var nodes = current.Values.ToArray(); foreach (var node in nodes) node.Remove(); foreach (string key in old.Keys.Concat(current.Keys.Where(key => !old.ContainsKey(key)))) { XElement node; if (current.TryGetValue(key, out node)) after.Add(node); } });
        }
        static XNode CloneNode(XNode node)
        { var element = node as XElement; if (element != null) return new XElement(element); var text = node as XText; if (text != null) return new XText(text.Value); var comment = node as XComment; return comment == null ? new XText(node.ToString()) : (XNode)new XComment(comment.Value); }
    }

    static class MetadataReview
    {
        internal static List<MetadataChange> ImportChanges(MetadataImport.Result report)
        {
            var changes = MetadataDiff.Compare(report.OriginalDocument, report.Document, report.Source);
            if (report.OriginalText != null) changes.Insert(0, new MetadataChange { File = report.Source, Kind = Ui.Text("Исправление XML", "XML repair"), Path = "XML", Before = report.OriginalText, After = report.OriginalDocument.ToString() });
            return changes;
        }
        internal static bool Show(Window owner, Func<List<MetadataChange>> changes, string title, bool export, bool restore = false, string note = null)
        {
            var window = new Window { Owner = owner, Icon = owner.Icon, Title = title, Width = 1100, Height = 680, MinWidth = 680, MinHeight = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            StudioTheme.Apply(window); var root = new DockPanel { Margin = new Thickness(10) }; window.Content = root;
            Viewer.PrepareTutorialOwnedWindow(window);
            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 5, 3, 8) }; DockPanel.SetDock(summary, Dock.Top); root.Children.Add(summary);
            var bar = new DockPanel { Margin = new Thickness(3) }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var search = new TextBox { ToolTip = Ui.Text("Поиск файла, поля или значения", "Search file, field or value") }; bar.Children.Add(Viewer.AreaSearchBox(search, Ui.Text("Поиск файла, поля или значения", "Search file, field or value")));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 7, 0, 0) }; DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
            var accept = new Button { Content = export ? Ui.Text("Экспортировать", "Export") : Ui.Text("Продолжить", "Continue"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(3), IsDefault = true }; accept.Click += (s, e) => window.DialogResult = true; actions.Children.Add(accept);
            var cancel = new Button { Content = Ui.Text("Отмена", "Cancel"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(3), IsCancel = true }; actions.Children.Add(cancel);
            var details = new Grid { Height = 175, Margin = new Thickness(0, 8, 0, 0) }; details.ColumnDefinitions.Add(new ColumnDefinition()); details.ColumnDefinitions.Add(new ColumnDefinition()); DockPanel.SetDock(details, Dock.Bottom); root.Children.Add(details);
            TextBox[] values = new TextBox[2];
            for (int i = 0; i < 2; i++) { var panel = new DockPanel { Margin = new Thickness(3) }; Grid.SetColumn(panel, i); details.Children.Add(panel); var label = new TextBlock { Text = i == 0 ? Ui.Text("Исходное", "Original") : Ui.Text("Текущее / экспорт", "Current / export") }; DockPanel.SetDock(label, Dock.Top); panel.Children.Add(label); values[i] = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 11 }; panel.Children.Add(values[i]); }
            var grid = Viewer.ReviewGrid(new[] { "File", "Kind", "Path", "Before", "After" }, new[] { Ui.Text("Файл", "File"), Ui.Text("Изменение", "Change"), Ui.Text("Поле", "Field"), Ui.Text("Исходное", "Original"), Ui.Text("Текущее", "Current") }); root.Children.Add(grid);
            List<MetadataChange> rows = changes();
            Action refresh = () => { rows = changes(); string query = search.Text.Trim(); grid.ItemsSource = rows.Where(row => String.Join(" ", row.File, row.Path, row.Before, row.After).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray(); summary.Text = Ui.Text("Изменений: ", "Changes: ") + rows.Count + ". " + (note ?? Ui.Text("Сравнение с исходными данными. Пробелы форматирования XML не учитываются. Исходные файлы не изменяются.", "Compared with source data. XML formatting whitespace is ignored. Source files are not changed.")); if (grid.Items.Count > 0) grid.SelectedIndex = 0; else { values[0].Text = ""; values[1].Text = ""; } };
            grid.SelectionChanged += (s, e) => { var row = grid.SelectedItem as MetadataChange; values[0].Text = row == null ? "" : row.Before; values[1].Text = row == null ? "" : row.After; };
            if (restore)
            {
                var undo = new Button { Content = Ui.Text("Отменить выбранное исправление", "Undo selected repair"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(3), IsEnabled = false }; actions.Children.Insert(0, undo);
                grid.SelectionChanged += (s, e) => { var row = grid.SelectedItem as MetadataChange; undo.IsEnabled = row != null && row.Restore != null; };
                undo.Click += (s, e) => { var row = grid.SelectedItem as MetadataChange; if (row != null && row.Restore != null) { row.Restore(); refresh(); } };
            }
            search.TextChanged += (s, e) => refresh(); refresh();
            return window.ShowDialog() == true;
        }
        internal static bool Repairs(Window owner, MetadataImport.Result report)
        {
            if (report.OriginalDocument == null || report.Corrections.Count == 0) return true;
            var accepted = new XDocument(report.Document);
            bool result = Show(owner, () => ImportChanges(report), Ui.Text("Исправления импорта", "Import repairs"), false, true,
                Ui.Text("Можно отменить отдельное исправление до загрузки. Отмена окна отменяет импорт. Исходный файл не изменяется.", "Undo individual repairs before loading. Cancel cancels the import. The source file is not changed."));
            if (!result) { report.Document = accepted; return false; }
            var remaining = ImportChanges(report);
            report.Corrections.Clear(); report.Corrections.AddRange(remaining.Select(change => change.Path + ": " + change.Before + " → " + change.After));
            report.Infos.Add(Ui.Text("Исправления просмотрены пользователем; выбранные отмены сохранены в рабочей копии.", "Repairs reviewed by the user; selected reversions were kept in the working copy.")); return true;
        }
    }
}
