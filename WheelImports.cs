using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        async Task<Dictionary<string, string>> ReadWheelTitles(IEnumerable<WheelRow> rows)
        {
            var definitions = rows.ToArray();
            var keys = definitions.Select(row => row.ModShopLabel).Where(value => !String.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (keys.Length == 0) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var folders = definitions.Where(row => Directory.Exists(row.Folder)).Select(row => row.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var sources = new[] { gameTextures, sourceArchives }.Concat(extraWheelArchives).Where(source => source != null).Distinct().ToArray();
            return await Task.Run(() =>
            {
                var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var source in sources)
                    foreach (var pair in source.ReadCategoryLabels(Ui.Language, keys)) result[pair.Key] = pair.Value;
                var hashes = keys.GroupBy(PlateStyle.Hash).ToDictionary(group => group.Key, group => group.ToArray());
                foreach (var folder in folders)
                {
                    foreach (var path in WheelCatalog.ResourceFiles(folder, "*.gxt2"))
                        try
                        {
                            var gxt = new Gxt2File(); gxt.Load(File.ReadAllBytes(path), null);
                            if (gxt.TextEntries != null) foreach (var text in gxt.TextEntries)
                            { string[] aliases; if (text != null && hashes.TryGetValue(text.Hash, out aliases)) foreach (var key in aliases) result[key] = text.Text; }
                        }
                        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(path + ": " + ex.Message); }
                    foreach (var path in WheelCatalog.ResourceFiles(folder, "*.lua"))
                        try
                        {
                            if (new FileInfo(path).Length > 8 * 1024 * 1024) continue;
                            foreach (Match match in Regex.Matches(File.ReadAllText(path), @"AddTextEntry\s*\(\s*['""](?<key>[^'""]+)['""]\s*,\s*['""](?<text>[^'""]+)['""]\s*\)", RegexOptions.IgnoreCase))
                            { string[] aliases; if (hashes.TryGetValue(PlateStyle.Hash(match.Groups["key"].Value), out aliases)) foreach (var key in aliases) result[key] = match.Groups["text"].Value; }
                        }
                        catch (IOException ex) { System.Diagnostics.Trace.TraceWarning(path + ": " + ex.Message); }
                        catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.TraceWarning(path + ": " + ex.Message); }
                }
                return result;
            });
        }

        void WheelImportMenu(Button target, int category, bool motorcycle, int axle, bool embedded = false)
        {
            if (wheelImportMenu != null) wheelImportMenu.IsOpen = false;
            var menu = StudioTheme.PopupMenu(target);
            AddMenu(menu, Ui.Text("Модели YDR / YFT…", "YDR / YFT models…"), () => ImportWheelPreview("models", category, motorcycle, axle, embedded));
            AddMenu(menu, Ui.Text("Архив RPF…", "RPF archive…"), () => ImportWheelPreview("rpf", category, motorcycle, axle, embedded));
            AddMenu(menu, Ui.Text("Папка пака…", "Pack folder…"), () => ImportWheelPreview("folder", category, motorcycle, axle, embedded));
            AddMenu(menu, Ui.Text("carcols с колёсами…", "Wheel carcols…"), () => ImportWheelPreview("meta", category, motorcycle, axle, embedded));
            wheelImportMenu = menu;
            menu.Closed += (s, e) =>
            {
                if (ReferenceEquals(wheelImportMenu, menu)) wheelImportMenu = null;
                if (wheelPicker != null && wheelPicker.IsOpen) wheelPickerLeave.Start();
            };
            wheelPickerLeave.Stop();
            target.ContextMenu = menu; menu.IsOpen = true;
        }

        async void ImportWheelPreview(string kind, int category, bool motorcycle, int axle, bool embedded = false)
        {
            if (loading || vehicle == null) return;
            var owner = vehicle; int context = wheelContextVersion;
            CloseWheelPicker();
            string[] paths = new string[0]; string stage = "Choose wheel source";
            try
            {
                if (kind == "folder")
                {
                    using (var picker = new System.Windows.Forms.FolderBrowserDialog { Description = Ui.Text("Папка пака колёс", "Wheel pack folder") })
                    {
                        if (picker.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                        paths = new[] { picker.SelectedPath };
                    }
                }
                else
                {
                    var picker = new Microsoft.Win32.OpenFileDialog { Title = Ui.Text("Импорт колёс", "Import wheels"), Multiselect = kind == "models",
                        Filter = kind == "rpf" ? "RPF (*.rpf)|*.rpf" : kind == "meta" ? "carcols (*.meta;*.xml)|*.meta;*.xml" : "YDR / YFT (*.ydr;*.yft)|*.ydr;*.yft" };
                    if (picker.ShowDialog(this) != true) return;
                    paths = picker.FileNames;
                }
                loading = true;
                stage = "Read wheel definitions and models";
                var imported = new List<WheelRow>();
                var importReports = new List<MetadataImport.Result>();
                if (kind == "rpf")
                {
                    var source = await Task.Run(() => GameTextures.OpenRpf(paths[0]));
                    var definitions = await Task.Run(() => source.ReadWheels(true));
                    if (context != wheelContextVersion) return;
                    extraWheelArchives.Add(source); imported.AddRange(definitions);
                    importReports.AddRange(source.TakeMetadataImportReports());
                }
                else if (kind == "meta")
                {
                    var report = MetadataImport.Read(paths[0]); var document = report.Document;
                    wheelDocuments[paths[0]] = document;
                    imported.AddRange(WheelCatalog.Read(document, paths[0]));
                    foreach (var row in imported) row.Folder = WheelCatalog.ResourceFolder(paths[0]);
                    importReports.Add(report);
                }
                else if (kind == "folder")
                {
                    imported.AddRange(await Task.Run(() => WheelCatalog.FromFolder(paths[0], report => importReports.Add(report))));
                    var names = new HashSet<string>(imported.SelectMany(row => new[] { row.WheelName, row.WheelVariation }), StringComparer.OrdinalIgnoreCase);
                    foreach (var path in WheelCatalog.ResourceFiles(paths[0], "*.ydr"))
                        if (names.Add(Path.GetFileNameWithoutExtension(path))) imported.Add(LooseWheel(path));
                }
                else imported.AddRange(paths.Select(LooseWheel));
                if (vehicle != owner || context != wheelContextVersion) return;
                if (imported.Count == 0) throw new InvalidDataException(Ui.Text("В источнике не найдены модели колёс.", "No wheel models were found in this source."));
                stage = "Apply imported wheel records";
                foreach (var original in imported)
                {
                    var row = PrepareImportedWheel(original, category, motorcycle, axle);
                    wheelEdits.RemoveAll(previous => String.Equals(previous.OriginKey, row.OriginKey, StringComparison.OrdinalIgnoreCase));
                    wheelEdits.Add(row);
                }
                wheelLibrary = null; wheelLibraryLoading = null; wheelCatalogRevision++;
                QueueWheelAutosave();
                stage = "Refresh fitted wheel sources";
                await RefreshFittedWheelSources();
                status.Text = Ui.Text("Импортировано колёс: ", "Imported wheels: ") + imported.Count;
                foreach (var report in importReports) ReportMetadataImport(report);
            }
            catch (Exception ex) { StudioDiagnostics.WheelImport(kind, paths, stage, ex); MessageBox.Show(this, ex.Message, Ui.Text("Ошибка колеса", "Wheel error")); }
            finally { loading = false; if (vehicle == owner && context == wheelContextVersion) { if (embedded) UpdateAreaCopies(); else ShowWheelPicker(); } }
        }

        static WheelRow LooseWheel(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            return new WheelRow { CategoryIndex = -1, WheelName = name, WheelVariation = "", ModShopLabel = name,
                RimRadius = "0.5", Folder = WheelCatalog.ResourceFolder(path), SourceName = path, Imported = true };
        }

        static WheelRow PrepareImportedWheel(WheelRow original, int category, bool motorcycle, int axle)
        {
            var row = original.Copy(); row.Imported = true;
            if (row.CategoryIndex < 0)
            {
                row.CategoryIndex = motorcycle ? 6 : category; row.Rear = motorcycle && axle == 2;
                row.OriginKey = (row.Archive == null ? row.ArchivePath ?? "" : row.Archive.OriginRpf ?? "GTA") + "|" + row.SourceName + "|" + row.CategoryIndex + "|" + row.WheelName + "|" + row.Rear;
            }
            return row;
        }
    }
}
