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
    sealed class MetadataIssue
    {
        public string Severity { get { return Info ? Ui.Text("Информация", "Information") : GameOverride ? Ui.Text("Замена / streaming", "Override / streaming") : Repaired ? Ui.Text("Исправлено", "Fixed") : Error ? Ui.Text("Ошибка", "Error") : Ui.Text("Внимание", "Warning"); } }
        public string Location { get; internal set; }
        public string Message { get; internal set; }
        public string Vehicles { get; internal set; }
        internal string[] OwnerIds;
        internal bool Error, Current = true, Light, Variation, Repaired, Info, GameOverride;
        internal XElement Node;
    }

    sealed class MetadataGameIndex
    {
        internal readonly Dictionary<int, Dictionary<uint, string>> Kits = new Dictionary<int, Dictionary<uint, string>>();
        internal readonly HashSet<uint> KitNames = new HashSet<uint>();
        internal readonly HashSet<int> LightIds = new HashSet<int>();
        internal readonly Dictionary<int, HashSet<string>> LightUsers = new Dictionary<int, HashSet<string>>();
        internal int Files, Skipped;
    }

    static class MetadataConflicts
    {
        internal static string KitIdKey(XElement item)
        {
            string text = (string)(item.Element("id") == null ? null : item.Element("id").Attribute("value")); ushort id;
            return UInt16.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) ? id.ToString(CultureInfo.InvariantCulture) : "invalid:" + text;
        }
        internal static uint Hash(string name)
        {
            uint value; name = (name ?? "").Trim();
            return name.StartsWith("hash_", StringComparison.OrdinalIgnoreCase) && UInt32.TryParse(name.Substring(5), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value) ? value : JenkHash.GenHash(name.ToLowerInvariant());
        }

        internal static List<MetadataIssue> Check(VehicleMetadata data, XDocument carcols, string currentKit, string originalKit, MetadataGameIndex game = null, bool fiveM = false)
        {
            var result = new List<MetadataIssue>();
            if (fiveM)
            {
                result.Add(new MetadataIssue { Info = true, Current = false, Location = "FiveM", Message = Ui.Text("Проверены только загруженные meta ресурса. Серверные скрипты и другие ресурсы недоступны: совместимость с сервером не подтверждена. Сверка с установленной GTA V доступна; совпадения могут быть намеренными заменами через streaming.", "Only the loaded resource metadata was checked. Server scripts and other resources are unavailable, so server compatibility is not verified. Installed GTA V comparison is available; matches may be intentional streaming replacements.") });
            }
            bool variation = true;
            Action<bool, string, string, XElement, bool> add = (error, path, text, node, current) => result.Add(new MetadataIssue { Error = error, Location = path, Message = text, Node = node, Current = current, Variation = variation });
            var entries = data.Variations.Root.Element("variationData").Elements("Item").ToArray();
            foreach (var group in entries.GroupBy(item => ((string)item.Element("modelName") ?? "").Trim(), StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1)) add(true, "modelName", Ui.Text("Повтор модели: ", "Duplicate vehicle: ") + group.Key, group.First(), group.Key.Equals(data.Model, StringComparison.OrdinalIgnoreCase));
            foreach (var entry in entries)
            {
                bool current = String.Equals((string)entry.Element("modelName"), data.Model, StringComparison.OrdinalIgnoreCase); string prefix = ((string)entry.Element("modelName") ?? "?") + "/";
                foreach (var group in entry.Elements().Where(item => new[] { "modelName", "colors", "kits", "windowsWithExposedEdges", "plateProbabilities", "lightSettings", "sirenSettings" }.Contains(item.Name.LocalName)).GroupBy(item => item.Name).Where(group => group.Count() > 1)) add(true, prefix + group.Key, Ui.Text("Повтор одиночного раздела XML.", "Duplicate singleton XML section."), group.First(), current);
                foreach (string section in new[] { "kits", "windowsWithExposedEdges" })
                {
                    var list = entry.Element(section); if (list == null) continue;
                    foreach (var group in list.Elements("Item").GroupBy(item => Hash(item.Value)).Where(group => group.Count() > 1)) add(true, prefix + section, Ui.Text("Повтор ссылки/имени: ", "Duplicate reference/name: ") + group.First().Value, group.First(), current);
                }
                var plates = entry.Element("plateProbabilities"); var probabilities = plates == null ? null : plates.Element("Probabilities");
                if (probabilities != null)
                {
                    foreach (var group in probabilities.Elements("Item").GroupBy(item => Hash((string)item.Element("Name"))).Where(group => group.Count() > 1)) add(true, prefix + "plateProbabilities", Ui.Text("Один тип номера указан несколько раз: ", "Plate type is listed more than once: ") + (string)group.First().Element("Name"), group.First(), current);
                    foreach (var plate in probabilities.Elements("Item")) { uint weight; if (String.IsNullOrWhiteSpace((string)plate.Element("Name")) || !UInt32.TryParse((string)(plate.Element("Value") == null ? null : plate.Element("Value").Attribute("value")), out weight)) add(true, prefix + "plateProbabilities", Ui.Text("Укажите имя и неотрицательный целый вес.", "Provide a name and a non-negative integer weight."), plate, current); }
                }
                foreach (string key in new[] { "lightSettings", "sirenSettings" }) { var node = entry.Element(key); byte value; if (node != null && !Byte.TryParse((string)node.Attribute("value"), out value)) add(true, prefix + key, Ui.Text("ID должен быть от 0 до 255.", "ID must be between 0 and 255."), node, current); }
                var colors = entry.Element("colors");
                if (colors != null) foreach (var combination in colors.Elements("Item"))
                {
                    var indices = combination.Element("indices"); byte id;
                    if (indices == null || indices.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Any(value => !Byte.TryParse(value, out id))) add(true, prefix + "colors/indices", Ui.Text("Некорректные ID цветов.", "Invalid color IDs."), combination, current);
                    var liveries = combination.Element("liveries"); bool flag;
                    if (liveries != null && liveries.Elements("Item").Any(item => !Boolean.TryParse((string)item.Attribute("value"), out flag))) add(true, prefix + "colors/liveries", Ui.Text("Флаг ливреи должен быть true или false.", "Livery flags must be true or false."), combination, current);
                }
            }
            variation = false;
            foreach (var group in data.Lights.Elements("Item").GroupBy(VehicleMetadata.Id).Where(group => group.Count() > 1))
                result.Add(new MetadataIssue { Error = true, Current = group.Key == data.LightId, Light = true, Node = group.First(), Location = "Lights/id " + group.Key, Message = Ui.Text("Повтор ID света в одном файле.", "Duplicate light ID in one file.") });
            if (data.Light == null && (game == null || !game.LightIds.Contains(data.LightId))) result.Add(new MetadataIssue { Info = fiveM, Light = true, Variation = true, Location = "lightSettings " + data.LightId, Message = Ui.Text("Определение света отсутствует в загруженных данных. Оно может находиться в другом игровом файле.", "The light definition is not in the loaded data. It may be in another game file."), Node = data.Variation.Element("lightSettings") });
            if (data.Light != null)
            {
                foreach (var node in data.Light.Descendants().Where(node => node.Attribute("value") != null))
                {
                    string name = node.Name.LocalName, raw = (string)node.Attribute("value"); bool bad = false; byte value; uint color; double number;
                    if (new[] { "numCoronas", "distBetweenCoronas", "distBetweenCoronas_far" }.Contains(name)) bad = !Byte.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
                    else if (name == "color") bad = !VehicleMetadata.TryLightColor(raw, out color);
                    else if (new[] { "intensity", "intensity_far", "size", "size_far", "falloffMax", "falloffExponent" }.Contains(name)) bad = !Double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out number) || Double.IsNaN(number) || Double.IsInfinity(number) || number < 0;
                    if (bad) result.Add(new MetadataIssue { Error = true, Light = true, Node = node, Location = "Lights/" + name, Message = Ui.Text("Некорректное значение параметра света.", "Invalid light parameter value.") });
                }
                foreach (var section in data.Light.Elements())
                {
                    double inner, outer; var a = section.Element("innerConeAngle"); var b = section.Element("outerConeAngle");
                    if (a != null && b != null && Double.TryParse((string)a.Attribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out inner) && Double.TryParse((string)b.Attribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out outer) && inner > outer) result.Add(new MetadataIssue { Error = true, Light = true, Node = section, Location = "Lights/" + section.Name, Message = Ui.Text("Внутренний угол конуса больше внешнего.", "The inner cone angle exceeds the outer angle.") });
                }
            }
            var kits = carcols == null || carcols.Root == null ? null : carcols.Root.Element("Kits"); var kitRows = kits == null ? new XElement[0] : kits.Elements("Item").ToArray();
            foreach (string key in new[] { "id", "kitName" })
                foreach (var group in kitRows.GroupBy(item => key == "id" ? KitIdKey(item) : Hash((string)item.Element("kitName")).ToString()).Where(group => group.Count() > 1))
                    add(true, "Kits/" + key, Ui.Text("Повтор ID или имени комплекта: ", "Duplicate kit ID or name: ") + group.Key, group.First(), group.Any(item => String.Equals((string)item.Element("kitName"), currentKit, StringComparison.OrdinalIgnoreCase)));
            if (carcols != null) foreach (var group in carcols.Descendants("modShopLabel").Where(node => !node.Value.StartsWith("hash_", StringComparison.OrdinalIgnoreCase)).GroupBy(node => Hash(node.Value)).Where(group => group.Select(node => node.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
                add(true, "modShopLabel", Ui.Text("Разные метки дают один JOAAT-хеш: ", "Different labels produce the same JOAAT hash: ") + String.Join(", ", group.Select(node => node.Value).Distinct()), group.First(), group.Any(node => node.Ancestors("Item").Any(item => (string)item.Element("kitName") == currentKit)));
            var known = new HashSet<uint>(kitRows.Select(item => Hash((string)item.Element("kitName")))); if (game != null) known.UnionWith(game.KitNames);
            var references = data.Variation.Element("kits");
            variation = true;
            if (references != null) foreach (var item in references.Elements("Item")) if (!known.Contains(Hash(item.Value)) && item.Value != "0_default_modkit" && item.Value != "0_defaultspraypatch")
                result.Add(new MetadataIssue { Info = fiveM, Variation = true, Location = data.Model + "/kits", Message = (fiveM ? Ui.Text("kitName не найден в загруженном ресурсе; он может предоставляться другим ресурсом сервера: ", "kitName is not in the loaded resource; another server resource may provide it: ") : Ui.Text("Не найдена настройка kitName: ", "Kit definition not found: ")) + item.Value, Node = item });
            variation = false;
            if (game != null)
            {
                var current = kitRows.FirstOrDefault(item => String.Equals((string)item.Element("kitName"), currentKit, StringComparison.OrdinalIgnoreCase)); int id;
                if (current != null && Int32.TryParse((string)(current.Element("id") == null ? null : current.Element("id").Attribute("value")), out id) && game.Kits.ContainsKey(id))
                    foreach (var existing in game.Kits[id].Where(pair => pair.Key != Hash(currentKit) && pair.Key != Hash(originalKit))) add(false, "Kits/id " + id, Ui.Text("ID совпадает с другим игровым комплектом; проверьте, намеренна ли замена: ", "ID matches another installed-game kit; check whether this override is intentional: ") + existing.Value, current, true);
                if (game.Skipped > 0) add(false, Ui.Text("Игровые архивы", "Game archives"), Ui.Text("Не удалось прочитать файлов: ", "Unreadable files: ") + game.Skipped, null, false);
            }
            return result;
        }

        internal static List<MetadataIssue> ExportWarnings(VehicleMetadata data, XDocument carcols, string currentKit, string originalKit, bool includeCarcols, bool includeVariations, bool entire, MetadataGameIndex game = null, bool fiveM = false)
        {
            var scoped = new VehicleMetadata(data.Model, data.VariationExport(entire), data.Lights);
            if (!entire && carcols != null)
            {
                carcols = new XDocument(carcols); var kits = carcols.Root.Element("Kits");
                if (kits != null)
                {
                    var selected = kits.Elements("Item").FirstOrDefault(item => String.Equals((string)item.Element("kitName"), currentKit, StringComparison.OrdinalIgnoreCase));
                    foreach (var item in kits.Elements("Item").Where(item => item != selected).ToArray()) item.Remove();
                }
            }
            return Check(scoped, carcols, currentKit, originalKit, game, fiveM)
                .Where(issue => !issue.Light && !issue.Info && (entire || issue.Current) && (issue.Variation ? includeVariations : includeCarcols))
                .Select(issue => new MetadataIssue { Location = issue.Location, Message = issue.Message, Node = issue.Node, Variation = issue.Variation, Current = issue.Current }).ToList();
        }
    }

    sealed partial class GameTextures
    {
        MetadataGameIndex metadataConflictIndex;
        readonly object metadataConflictLock = new object();
        internal MetadataGameIndex ReadMetadataConflictIndex()
        {
            lock (metadataConflictLock)
            {
                if (metadataConflictIndex != null) return metadataConflictIndex;
                var result = new MetadataGameIndex(); var kitNames = new HashSet<uint>(); var models = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in metadata.Where(item => item.Name.StartsWith("carcols.", StringComparison.OrdinalIgnoreCase) || item.Name.StartsWith("carvariations.", StringComparison.OrdinalIgnoreCase)).OrderByDescending(Priority))
                {
                    try
                    {
                        bool cols = file.Name.StartsWith("carcols.", StringComparison.OrdinalIgnoreCase); string xml = DecodeMetadata(file, cols ? "carcols" : "carvariations"); if (String.IsNullOrWhiteSpace(xml)) continue;
                        XElement root; using (var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) root = XElement.Load(reader);
                        result.Files++;
                        if (cols)
                        {
                            var kits = root.Element("Kits"); if (kits != null) foreach (var kit in kits.Elements("Item"))
                            {
                                string name = (string)kit.Element("kitName"); uint hash = MetadataConflicts.Hash(name); int id;
                                if (!kitNames.Add(hash) || !Int32.TryParse((string)(kit.Element("id") == null ? null : kit.Element("id").Attribute("value")), out id)) continue;
                                Dictionary<uint, string> bucket; if (!result.Kits.TryGetValue(id, out bucket)) result.Kits[id] = bucket = new Dictionary<uint, string>(); bucket[hash] = name; result.KitNames.Add(hash);
                            }
                            var lights = root.Element("Lights"); if (lights != null) result.LightIds.UnionWith(lights.Elements("Item").Select(VehicleMetadata.Id));
                        }
                        else
                        {
                            var variations = root.Element("variationData"); if (variations == null) continue;
                            foreach (var row in variations.Elements("Item"))
                            {
                                string model = ((string)row.Element("modelName") ?? "").Trim(); int id;
                                if (model.Length == 0 || !models.Add(model) || !Int32.TryParse((string)(row.Element("lightSettings") == null ? null : row.Element("lightSettings").Attribute("value")), out id)) continue;
                                HashSet<string> users; if (!result.LightUsers.TryGetValue(id, out users)) result.LightUsers[id] = users = new HashSet<string>(StringComparer.OrdinalIgnoreCase); users.Add(model);
                            }
                        }
                    }
                    catch (OutOfMemoryException) { throw; }
                    catch (Exception) { result.Skipped++; }
                }
                metadataConflictIndex = result; return result;
            }
        }
    }

    sealed partial class Viewer
    {
        MetadataGameIndex conflictGameIndex;
        bool metadataFiveM;
        bool IsFiveMMetadata { get { return metadataFiveM || packageFolder != null || IsFiveMFolder(sourceScope == null ? null : sourceScope.Folder); } }
        static bool IsFiveMFolder(string folder)
        {
            for (int depth = 0; !String.IsNullOrEmpty(folder) && depth < 8; depth++)
            {
                if (File.Exists(Path.Combine(folder, "fxmanifest.lua")) || File.Exists(Path.Combine(folder, "__resource.lua"))) return true;
                var parent = Directory.GetParent(folder); folder = parent == null ? null : parent.FullName;
            }
            return false;
        }
        XDocument ConflictCarcols()
        {
            if (tuningEditor == null) return null; var state = tuningEditor.CaptureProject(); return state == null ? null : new XDocument(new XElement(state.Element("CVehicleModelInfoVarGlobal")));
        }
        List<MetadataIssue> CurrentMetadataIssues()
        {
            var data = EnsureVehicleMetadata(); return data == null ? new List<MetadataIssue>() : MetadataConflicts.Check(data, ConflictCarcols(), tuningEditor == null ? null : tuningEditor.CurrentKitName, tuningEditor == null ? null : tuningEditor.OriginalKitName, conflictGameIndex, IsFiveMMetadata);
        }
        void WarnMetadataExport(bool includeCarcols, bool includeVariations, bool entire)
        {
            var data = EnsureVehicleMetadata(); if (data == null) return;
            var warnings = MetadataConflicts.ExportWarnings(data, ConflictCarcols(), tuningEditor == null ? null : tuningEditor.CurrentKitName,
                tuningEditor == null ? null : tuningEditor.OriginalKitName, includeCarcols, includeVariations, entire, conflictGameIndex, IsFiveMMetadata);
            if (warnings.Count == 0) return;
            status.Text += Ui.Text(" · предупреждений: ", " · warnings: ") + warnings.Count;
            ShowMetadataNotes(Ui.Text("Экспорт завершён — предупреждения", "Export completed — warnings"), Ui.Text("Файлы экспортированы. Эти предупреждения не блокируют экспорт.", "The files have been exported. These warnings do not block export."), warnings);
        }

        readonly List<MetadataImport.Result> pendingMetadataImports = new List<MetadataImport.Result>();
        bool metadataImportNoticeQueued;
        void ReportMetadataImportFailure(string path, Exception error)
        {
            var report = new MetadataImport.Result { Source = path };
            report.Warnings.Add(error.Message); ReportMetadataImport(report);
        }
        void ReportMetadataImport(MetadataImport.Result report)
        {
            if (!report.HasNotes) return;
            StudioDiagnostics.MetadataImport(report);
            pendingMetadataImports.Add(report);
            if (metadataImportNoticeQueued) return;
            metadataImportNoticeQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                metadataImportNoticeQueued = false;
                var reports = pendingMetadataImports.ToArray(); pendingMetadataImports.Clear();
                var rows = reports.SelectMany(item => item.Corrections.Select(text => new MetadataIssue { Repaired = true, Location = item.Source, Message = text })
                    .Concat(item.Warnings.Select(text => new MetadataIssue { Location = item.Source, Message = text }))
                    .Concat(item.Infos.Select(text => new MetadataIssue { Info = true, Location = item.Source, Message = text }))).ToList();
                ShowMetadataNotes(Ui.Text("Проверка импорта meta", "Metadata import check"),
                    Ui.Text("Исправлено: ", "Fixed: ") + rows.Count(row => row.Repaired) + " · " + Ui.Text("Предупреждений: ", "Warnings: ") + rows.Count(row => !row.Repaired && !row.Info) + " · " + Ui.Text("Информация: ", "Information: ") + rows.Count(row => row.Info) + "\n" +
                    Ui.Text("Исправления рабочей копии сохранятся в проекте и при экспорте. Исходные файлы не изменены. Неоднозначные значения сохранены для ручной проверки.", "Working-copy repairs will be saved in the project and exported files. Source files were not changed. Ambiguous values were preserved for review."), rows);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
        void ShowMetadataNotes(string title, string summary, List<MetadataIssue> rows)
        {
            if (!IsVisible) return;
            var dialog = new Window { Owner = this, Icon = Icon, Title = title, Width = 940, Height = 470, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            StudioTheme.Apply(dialog);
            var layout = new DockPanel { Margin = new Thickness(10) }; dialog.Content = layout;
            var heading = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 10) };
            DockPanel.SetDock(heading, Dock.Top); layout.Children.Add(heading);
            var grid = CreateMetadataConflictGrid(rows.Any(row => !String.IsNullOrEmpty(row.Vehicles))); grid.ItemsSource = rows; layout.Children.Add(grid);
            dialog.Show();
        }
        static DataGrid CreateMetadataConflictGrid(bool owners = false)
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = Double.NaN };
            foreach (var field in (owners ? new[] { new[] { "Severity", Ui.Text("Тип", "Type") }, new[] { "Vehicles", Ui.Text("Автомобили / источник", "Vehicles / source") }, new[] { "Location", Ui.Text("Файл / поле", "File / field") }, new[] { "Message", Ui.Text("Описание", "Description") } } : new[] { new[] { "Severity", Ui.Text("Тип", "Type") }, new[] { "Location", Ui.Text("Расположение", "Location") }, new[] { "Message", Ui.Text("Описание", "Description") } }))
            {
                var text = new Style(typeof(TextBlock));
                text.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
                text.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
                text.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(3)));
                text.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(field[0])));
                grid.Columns.Add(new DataGridTextColumn { Header = field[1], Binding = new Binding(field[0]), ElementStyle = text,
                    MinWidth = field[0] == "Severity" ? 80 : field[0] == "Location" ? 110 : 160,
                    Width = field[0] == "Severity" ? new DataGridLength(90) : new DataGridLength(owners ? (field[0] == "Vehicles" ? 1.4 : field[0] == "Location" ? 1.6 : 3) : field[0] == "Location" ? 1 : 3, DataGridLengthUnitType.Star) });
            }
            return grid;
        }
        void ShowMetadataConflicts()
        {
            if (!tutorialSandbox) LoadVehiclePack();
            if (!tutorialSandbox && vehiclePack.Count > 0) { CheckVehiclePackNow(); return; }
            if (vehicle == null) { status.Text = Ui.Text("Сначала импортируйте автомобиль.", "Import a vehicle first."); return; }
            var dialog = new Window { Owner = this, Icon = Icon, Title = Ui.Text("Конфликты meta", "Metadata conflicts"), Width = 860, Height = 460, WindowStartupLocation = WindowStartupLocation.CenterOwner }; StudioTheme.Apply(dialog);
            var root = new DockPanel { Margin = new Thickness(10) }; dialog.Content = root;
            PrepareTutorialOwnedWindow(dialog);
            var actions = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(actions, Dock.Top); root.Children.Add(actions);
            var scope = new TextBlock { Margin = new Thickness(3, 7, 3, 8), TextWrapping = TextWrapping.Wrap }; DockPanel.SetDock(scope, Dock.Top); root.Children.Add(scope);
            var grid = CreateMetadataConflictGrid(); root.Children.Add(grid);
            Action refresh = () =>
            {
                var issues = CurrentMetadataIssues(); grid.ItemsSource = issues;
                string context = conflictGameIndex == null ? Ui.Text("Область: загруженные meta текущего проекта. Игра ещё не проверялась.", "Scope: loaded project metadata. Installed game has not been checked.") :
                    Ui.Text("Область: проект и установленная игра. Файлов: ", "Scope: project and installed game. Files: ") + conflictGameIndex.Files;
                scope.Text = context + "\n" + Ui.Text("Ошибок: ", "Errors: ") + issues.Count(item => item.Error) + " · " + Ui.Text("Предупреждений: ", "Warnings: ") + issues.Count(item => !item.Error && !item.Info) + " · " + Ui.Text("Информация: ", "Information: ") + issues.Count(item => item.Info);
            };
            actions.Children.Add(Button(Ui.Text("Проверить проект", "Check project"), refresh));
            var game = Button(Ui.Text("Проверить установленную игру", "Check installed game"), () => { }); actions.Children.Add(game);

            game.Click += async (s, e) =>
            {
                game.IsEnabled = false; scope.Text = Ui.Text("Чтение игровых meta…", "Reading game metadata…");
                try
                {
                    var source = gameTextures; string path = StudioPaths.Setting("gta-folder.txt"); string folder = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
                    var installed = source ?? (!String.IsNullOrEmpty(folder) ? await LoadGameArchives(folder) : null);
                    var index = installed == null ? null : await Task.Run(() => installed.ReadMetadataConflictIndex());
                    if (gameTextures != null && !Object.ReferenceEquals(gameTextures, installed)) return;
                    conflictGameIndex = index;
                    if (conflictGameIndex == null) scope.Text = Ui.Text("Задайте путь к GTA V в настройках.", "Set the GTA V path in Settings."); else refresh();
                }
                catch (Exception ex) { scope.Text = ex.Message; }
                finally { game.IsEnabled = true; }
            };
            grid.SelectionChanged += (s, e) => { var issue = grid.SelectedItem as MetadataIssue; if (issue != null && issue.Node != null) RevealMetadataNode(issue.Light, issue.Node); };
            refresh(); dialog.Show();
        }
    }
}
