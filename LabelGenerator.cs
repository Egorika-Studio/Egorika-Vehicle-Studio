using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed class LabelHashIndex
    {
        internal readonly HashSet<uint> Hashes = new HashSet<uint>();
        internal int Files, Skipped;
    }

    sealed partial class GameTextures
    {
        LabelHashIndex labelHashIndex;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
        internal LabelHashIndex ReadLabelHashIndex(Action<int, int> progress = null)
        {
            if (labelHashIndex != null) return labelHashIndex;
            var index = new LabelHashIndex();
            var metas = metadata.Where(entry => entry.Name.StartsWith("carcols.", StringComparison.OrdinalIgnoreCase) ||
                entry.Name.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0 && entry.Name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)).ToArray();
            int total = textTables.Count + metas.Length;
            foreach (var entry in textTables)
            {
                try
                {
                    var data = entry.File.ExtractFile(entry); if (data == null) throw new InvalidDataException();
                    uint count = data.Length >= 16 ? BitConverter.ToUInt32(data, 4) : UInt32.MaxValue;
                    if (data.Length >= 16 && BitConverter.ToUInt32(data, 0) == 0x59454B54 && count <= (data.Length - 16) / 8 &&
                        BitConverter.ToUInt32(data, 8 + (int)count * 8) == 0x54414454)
                    {
                        // TKEY already contains every occupied key. Text decoding is unnecessary for collision checks.
                        for (int i = 0; i < count; i++) index.Hashes.Add(BitConverter.ToUInt32(data, 8 + i * 8));
                    }
                    else
                    {
                        var file = new Gxt2File(); file.Load(data, entry);
                        if (file.TextEntries != null) foreach (var text in file.TextEntries) if (text != null) index.Hashes.Add(text.Hash);
                    }
                }
                catch (Exception ex) { index.Skipped++; System.Diagnostics.Trace.TraceWarning(entry.Path + ": " + ex.Message); }
                index.Files++; if (progress != null && (index.Files % 32 == 0 || index.Files == total)) progress(index.Files, total);
            }
            foreach (var entry in metas)
            {
                try
                {
                    string xml = DecodeMetadata(entry, "carcols");
                    if (!String.IsNullOrWhiteSpace(xml))
                        foreach (var node in XDocument.Parse(xml).Descendants().Where(node => node.Name.LocalName == "modShopLabel" ||
                            node.Name.LocalName == "name" && node.Parent != null && node.Parent.Parent != null && node.Parent.Parent.Name.LocalName == "slotNames"))
                            if (!String.IsNullOrWhiteSpace(node.Value)) index.Hashes.Add(PlateStyle.Hash(node.Value.Trim()));
                }
                catch (Exception ex) { index.Skipped++; System.Diagnostics.Trace.TraceWarning(entry.Path + ": " + ex.Message); }
                index.Files++; if (progress != null && (index.Files % 32 == 0 || index.Files == total)) progress(index.Files, total);
            }
            return labelHashIndex = index;
        }
    }

    public sealed class GeneratedLabel
    {
        public string Key { get; set; }
        public string Text { get; set; }
        public uint Hash { get { return PlateStyle.Hash(Key); } }
        public string HashHex { get { return "0x" + Hash.ToString("X8", CultureInfo.InvariantCulture); } }
    }

    static class LabelAllocator
    {
        internal static GeneratedLabel[] Generate(string prefix, int count, HashSet<uint> occupied)
        {
            prefix = new string((prefix ?? "").ToUpperInvariant().Select(ch => ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9' || ch == '_' ? ch : '_').ToArray()).Trim('_');
            if (prefix.Length == 0) prefix = "EVS";
            if (prefix == "HASH" || prefix.StartsWith("HASH_", StringComparison.Ordinal)) prefix = "EVS_" + prefix;
            if (prefix.Length > 40) prefix = prefix.Substring(0, 40);
            if (count < 1 || count > 5000) throw new InvalidDataException("Label count must be between 1 and 5000.");
            var result = new List<GeneratedLabel>();
            for (int number = 1; result.Count < count; number++)
            {
                string key = prefix + "_" + number.ToString("D4", CultureInfo.InvariantCulture); uint hash = PlateStyle.Hash(key);
                if (hash != 0 && occupied.Add(hash)) result.Add(new GeneratedLabel { Key = key, Text = key });
            }
            return result.ToArray();
        }
    }

    sealed partial class Viewer
    {
        static XDocument ReadLabelReservations()
        {
            string path = StudioPaths.Setting("reserved-labels.xml");
            if (!File.Exists(path)) return new XDocument(new XElement("labels"));
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) return XDocument.Load(reader);
        }

        static void WriteLabelReservations(XDocument document)
        {
            string path = StudioPaths.Setting("reserved-labels.xml"), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try { document.Save(temporary); if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        FrameworkElement CreateLabelGenerator(Window owner)
        {
            var root = new DockPanel { Margin = new Thickness(8) };
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) }; DockPanel.SetDock(tools, Dock.Top); root.Children.Add(tools);
            var prefix = new TextBox { Width = 210, Height = 26, Text = "EVS_" + Path.GetFileNameWithoutExtension(currentNormal ?? "MOD"), ToolTip = Ui.Text("Префикс ключа", "Key prefix") };
            var count = new TextBox { Width = 55, Height = 26, Margin = new Thickness(5, 0, 5, 0), Text = Math.Max(1, tuningEditor.PreviewParts.Length).ToString(CultureInfo.InvariantCulture) };
            var generate = Button(Ui.Text("Сканировать и создать", "Scan and generate"), () => { }); tools.Children.Add(prefix); tools.Children.Add(count); tools.Children.Add(generate);
            var footer = new StackPanel { Margin = new Thickness(0, 7, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
            var message = new TextBlock { Text = Ui.Text("Ключи проверяются по установленной игре и текущему проекту. Для отображения названий в игре экспортируйте таблицу GXT2.",
                "Keys are checked against the installed game and current project. Export a GXT2 table to provide in-game text."), TextWrapping = TextWrapping.Wrap }; footer.Children.Add(message);
            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; footer.Children.Add(actions);
            var applyOne = Button(Ui.Text("Назначить текущей детали", "Assign to current part"), () => { }); actions.Children.Add(applyOne);
            var applyAll = Button(Ui.Text("Назначить всем деталям", "Assign to all parts"), () => { }); actions.Children.Add(applyAll);
            var export = Button(Ui.Text("Экспорт GXT2…", "Export GXT2…"), () => { }); actions.Children.Add(export);
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single };
            grid.Columns.Add(new DataGridTextColumn { Header = "modShopLabel", Binding = new Binding("Key"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "JOAAT", Binding = new Binding("HashHex"), IsReadOnly = true, Width = 110 });
            grid.Columns.Add(new DataGridTextColumn { Header = Ui.Text("Название в игре", "In-game name"), Binding = new Binding("Text"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) }); root.Children.Add(grid);
            GeneratedLabel[] values = new GeneratedLabel[0];
            applyOne.IsEnabled = applyAll.IsEnabled = export.IsEnabled = false;
            generate.Click += async (s, e) =>
            {
                int number; if (!Int32.TryParse(count.Text, out number) || number < 1 || number > 5000) { message.Text = Ui.Text("Количество: от 1 до 5000.", "Count: 1 to 5000."); return; }
                generate.IsEnabled = false;
                try
                {
                    if (!await EnsureArchives() || gameTextures == null) return;
                    var hashes = new HashSet<uint>(); int files = 0, skipped = 0;
                    foreach (var source in new[] { gameTextures, sourceArchives }.Concat(extraWheelArchives).Where(source => source != null).Distinct())
                    {
                        var index = await Task.Run(() => source.ReadLabelHashIndex((done, total) => Dispatcher.BeginInvoke(new Action(() =>
                        { if (owner.IsVisible) message.Text = Ui.Text("Читаю таблицы игры:", "Reading game tables:") + " " + done + " / " + total; }))));
                        hashes.UnionWith(index.Hashes); files += index.Files; skipped += index.Skipped;
                    }
                    var reserved = ReadLabelReservations();
                    foreach (var key in reserved.Root.Elements("label").Select(node => (string)node.Attribute("key"))
                        .Concat(tuningEditor.UsedLabelKeys()).Concat((wheelLibrary ?? wheelEdits).Select(row => row.ModShopLabel)))
                        if (!String.IsNullOrWhiteSpace(key)) hashes.Add(PlateStyle.Hash(key));
                    values = LabelAllocator.Generate(prefix.Text, number, hashes);
                    foreach (var label in values) reserved.Root.Add(new XElement("label", new XAttribute("key", label.Key)));
                    WriteLabelReservations(reserved); grid.ItemsSource = values; grid.SelectedIndex = 0;
                    applyOne.IsEnabled = selectedTuningPart != null; applyAll.IsEnabled = values.Length == tuningEditor.PreviewParts.Length; export.IsEnabled = true;
                    message.Text = Ui.Text("Создано ключей:", "Generated keys:") + " " + values.Length + Ui.Text(" · файлов проверено:", " · files checked:") + " " + files +
                        (skipped == 0 ? "" : Ui.Text(" · не прочитано:", " · unreadable:") + " " + skipped);
                }
                catch (Exception ex) { message.Text = ex.Message; }
                finally { generate.IsEnabled = true; }
            };
            applyOne.Click += (s, e) => { var label = grid.SelectedItem as GeneratedLabel; if (selectedTuningPart == null || label == null) return; selectedTuningPart.Label = label.Key; UpdateTuningTree(); RefreshCarcolsPreview(); };
            applyAll.Click += (s, e) => { var parts = tuningEditor.PreviewParts; if (parts.Length != values.Length) return; for (int i = 0; i < parts.Length; i++) parts[i].Label = values[i].Key; UpdateTuningTree(); RefreshCarcolsPreview(); };
            export.Click += (s, e) =>
            {
                if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true) || values.Length == 0) return;
                var picker = new Microsoft.Win32.SaveFileDialog { FileName = "egorika_labels.gxt2", Filter = "GXT2 (*.gxt2)|*.gxt2" };
                if (picker.ShowDialog(owner) != true) return;
                try
                {
                    var entries = values.OrderBy(label => label.Hash).Select(label => new Gxt2Entry { Hash = label.Hash, Text = label.Text ?? "" }).ToArray();
                    File.WriteAllBytes(picker.FileName, new Gxt2File { EntryCount = (uint)entries.Length, TextEntries = entries }.Save());
                }
                catch (Exception ex) { message.Text = ex.Message; }
            };
            return root;
        }
    }
}
