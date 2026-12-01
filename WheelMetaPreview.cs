using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        XDocument WheelPackDocument(WheelRow selected, bool all)
        {
            var rows = wheelLibrary ?? wheelEdits;
            if (!all && selected != null)
            {
                var sourceRow = selected.Original != null ? selected : rows.FirstOrDefault(row => row.Original != null &&
                    String.Equals(row.Archive == null ? row.ArchivePath : row.Archive.OriginRpf, selected.Archive == null ? selected.ArchivePath : selected.Archive.OriginRpf, StringComparison.OrdinalIgnoreCase) &&
                    (selected.Archive != null || String.Equals(row.Folder, selected.Folder, StringComparison.OrdinalIgnoreCase)));
                if (sourceRow != null)
                {
                    XDocument original;
                    string documentKey = sourceRow.Archive == null ? sourceRow.SourceName : (sourceRow.Archive.OriginRpf ?? "GTA") + "|" + sourceRow.SourceName;
                    if (!wheelDocuments.TryGetValue(documentKey, out original))
                    {
                        if (sourceRow.Archive != null) original = sourceRow.Archive.WheelDocument(sourceRow.SourceName);
                        else if (File.Exists(sourceRow.SourceName)) using (var reader = XmlReader.Create(sourceRow.SourceName, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) original = XDocument.Load(reader);
                        if (original != null && sourceRow.Archive == null) wheelDocuments[documentKey] = original;
                    }
                    if (original != null)
                    {
                        var edits = rows.Where(row => String.Equals(row.SourceName, sourceRow.SourceName, StringComparison.OrdinalIgnoreCase) &&
                            String.Equals(row.Archive == null ? row.ArchivePath : row.Archive.OriginRpf, sourceRow.Archive == null ? sourceRow.ArchivePath : sourceRow.Archive.OriginRpf, StringComparison.OrdinalIgnoreCase)).Select(row => row.Copy()).ToArray();
                        foreach (var row in edits)
                        {
                            int index = row.OriginKey == null ? -1 : row.OriginKey.IndexOf(row.SourceName + "|", StringComparison.OrdinalIgnoreCase);
                            if (index >= 0) row.OriginKey = row.OriginKey.Substring(index);
                        }
                        return WheelCatalog.UpdateSource(original, sourceRow.SourceName, edits);
                    }
                }
            }
            return WheelCatalog.Export(rows.Where(row => row.CategoryIndex >= 0), new XDocument(new XElement("CVehicleModelInfoVarGlobal", new XElement("Wheels"))));
        }

        FrameworkElement CreateWheelMetaPreview()
        {
            var root = new DockPanel(); var bar = new DockPanel { Tag = "AreaHeader", Margin = new Thickness(4, 1, 4, 1) }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var scope = new ComboBox { ItemsSource = new[] { Ui.Text("Исходный meta", "Source meta"), Ui.Text("Все распределённые", "All assigned") }, SelectedIndex = 0, MinWidth = 90, MaxWidth = 170 };
            DockPanel.SetDock(scope, Dock.Left); bar.Children.Add(scope);
            var search = new TextBox { MinWidth = 30 }; var next = AreaButton("↓", Ui.Text("Следующее совпадение", "Next match"), () => { }); DockPanel.SetDock(next, Dock.Right); bar.Children.Add(next); bar.Children.Add(AreaSearchBox(search, Ui.Text("Поиск по XML", "Search XML")));
            var note = new TextBlock { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5), FontSize = 11 }; DockPanel.SetDock(note, Dock.Top); root.Children.Add(note);
            var text = new TextBox { IsReadOnly = true, IsInactiveSelectionHighlightEnabled = true, FontFamily = new FontFamily("Consolas"), FontSize = 11, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(text); int version = -1, catalog = -1, context = -1; WheelRow selection = null;
            Action<bool> find = advance =>
            {
                if (String.IsNullOrWhiteSpace(search.Text)) return;
                int index = text.Text.IndexOf(search.Text, advance ? Math.Min(text.Text.Length, text.SelectionStart + text.SelectionLength) : 0, StringComparison.OrdinalIgnoreCase);
                if (index < 0 && advance) index = text.Text.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase);
                if (index >= 0) SelectXmlRange(text, index, search.Text.Length);
            };
            Action refresh = () =>
            {
                if (version == wheelMetaRevision && catalog == wheelCatalogRevision && context == wheelContextVersion && selection == wheelEditorSelection) return;
                version = wheelMetaRevision; catalog = wheelCatalogRevision; context = wheelContextVersion; selection = wheelEditorSelection;
                try
                {
                    text.Text = WheelPackDocument(selection, scope.SelectedIndex == 1).ToString();
                    note.Text = selection == null ? Ui.Text("Выберите колесо в редакторе паков.", "Select a wheel in the pack editor.") : selection.WheelName + (selection.CategoryIndex < 0 ? Ui.Text(" · не распределено, записи в meta пока нет", " · unassigned; no meta record yet") : " · " + selection.SourceName);
                    if (selection != null && selection.CategoryIndex >= 0)
                    {
                        string name = new XElement("wheelName", selection.WheelName).ToString(); int at = text.Text.IndexOf(name, StringComparison.Ordinal);
                        if (at >= 0) { int start = text.Text.LastIndexOf("<Item>", at, StringComparison.Ordinal), end = text.Text.IndexOf("</Item>", at, StringComparison.Ordinal); if (start >= 0 && end > start) SelectXmlRange(text, start, end + 7 - start); }
                    }
                    find(false);
                }
                catch (Exception ex) { note.Text = ex.Message; }
            };
            search.TextChanged += (s, e) => find(false); next.Click += (s, e) => find(true); scope.SelectionChanged += (s, e) => { version = -1; refresh(); };
            root.SizeChanged += (s, e) => text.FontSize = Math.Max(9, Math.Min(12, e.NewSize.Width / 35));
            ObserveArea(root, refresh); return root;
        }
    }

    sealed partial class GameTextures
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
        internal XDocument WheelDocument(string path)
        {
            var entry = metadata.FirstOrDefault(item => String.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return null; string xml;
            if (!metaCache.TryGetValue(entry, out xml)) { xml = DecodeMetadata(entry, "carcols"); metaCache[entry] = xml; }
            return String.IsNullOrEmpty(xml) ? null : XDocument.Parse(xml);
        }
    }
}
