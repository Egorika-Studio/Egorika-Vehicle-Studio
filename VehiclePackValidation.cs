using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed class VehiclePackGameIndex
    {
        internal readonly Dictionary<string, VehiclePackConflicts.Definition> Definitions = new Dictionary<string, VehiclePackConflicts.Definition>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> Assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> References = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, List<string>> KitIds = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> KitSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal int Files, Skipped;
    }
    static class VehiclePackValidation
    {
        static readonly Dictionary<string, string> Roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "vehicles.meta", "CVehicleModelInfo__InitDataList" }, { "handling.meta", "CHandlingDataMgr" },
            { "carcols.meta", "CVehicleModelInfoVarGlobal" }, { "carvariations.meta", "CVehicleModelInfoVariation" }, { "vehiclelayouts.meta", "CVehicleMetadataMgr" } };
        internal static List<MetadataIssue> Preflight(VehiclePackItem[] items, GameTextures game, bool rpf, CancellationToken cancel, bool compareGame = false)
        {
            compareGame = compareGame || rpf || game != null;
            var result = VehiclePackConflicts.Check(items, true, cancel);
            VehiclePackGameIndex index = null;
            if (compareGame && game != null)
            {
                try { index = game.ReadVehiclePackGameIndex(items, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { result.Add(new MetadataIssue { Info = true, Location = "GTA V", Message = Ui.Text("Проверка игры не завершена: ", "Game check did not finish: ") + ex.Message }); }
            }
            if (compareGame && index == null) result.Add(new MetadataIssue { Info = true, Location = "GTA V", Message = Ui.Text("Сверка с игрой не выполнена. Укажите установленную GTA V в настройках; экспорт разрешён, совместимость не подтверждена.", "Game comparison was not performed. Set the installed GTA V folder in Settings; export is allowed, compatibility is not verified.") });
            result.AddRange(CheckStructure(items, index, rpf, cancel));
            if (index != null) result.AddRange(CheckGame(items, index, cancel));
            return result;
        }
        internal static List<MetadataIssue> CheckStructure(VehiclePackItem[] items, VehiclePackGameIndex game, bool rpf, CancellationToken cancel)
        {
            var result = new List<MetadataIssue>(); var definitions = VehiclePackConflicts.Definitions(items).ToArray();
            var references = new HashSet<string>(definitions.Select(d => d.Kind + "|" + d.Section + "|" + d.Key), StringComparer.OrdinalIgnoreCase);
            if (game != null) references.UnionWith(game.References);
            var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Length; i++)
            {
                cancel.ThrowIfCancellationRequested();
                try { assets.UnionWith(VehiclePackConflicts.ReadAssets(items[i].Project, cancel).Select(a => a.Name)); }
                catch (IOException) { } catch (InvalidDataException) { } catch (UnauthorizedAccessException) { }
            }
            Action<int, string, string> warn = (owner, path, message) => result.Add(VehiclePackConflicts.Issue(items, new[] { owner }, path, message));
            for (int i = 0; i < items.Length; i++)
            {
                cancel.ThrowIfCancellationRequested(); var item = items[i];
                foreach (var pair in item.Meta)
                {
                    string root;
                    if (!Roots.TryGetValue(pair.Key, out root)) { warn(i, pair.Key, Ui.Text("Неизвестный тип meta: регистрация в архиве не поддерживается.", "Unknown metadata type: archive registration is not supported.")); continue; }
                    if (pair.Value.Root == null || pair.Value.Root.Name != root) warn(i, pair.Key, Ui.Text("Неверный корневой элемент; ожидается ", "Unexpected XML root; expected ") + root);
                }
                var rows = definitions.Where(d => d.Owner == i && d.Kind == "vehicles.meta" && d.Section == "InitDatas").ToArray();
                if (!rows.Any(d => d.Key == VehiclePackConflicts.Identity(item.Name))) warn(i, "vehicles.meta/InitDatas/modelName", Ui.Text("Отсутствует запись автомобиля ", "Missing vehicle entry for ") + item.Name);
                if (!assets.Contains(item.Name + ".yft")) warn(i, "stream/" + item.Name + ".yft", Ui.Text("В паке нет основной модели автомобиля.", "The pack does not contain the vehicle's main model."));
                if (rpf && !item.Meta.ContainsKey("carvariations.meta")) warn(i, "carvariations.meta", Ui.Text("Нет вариаций автомобиля: проверьте необходимость собственной записи вместо игровых значений.", "Vehicle variations are absent: check whether a custom entry is needed instead of game defaults."));
                foreach (var row in rows)
                {
                    foreach (string field in new[] { "modelName", "txdName", "handlingId", "layout", "type" })
                    {
                        var fields = row.Node.Elements(field).ToArray();
                        if (fields.Length != 1 || String.IsNullOrWhiteSpace(fields[0].Value)) warn(i, "vehicles.meta/" + row.Name + "/" + field, Ui.Text("Требуется одно непустое значение.", "Exactly one non-empty value is required."));
                    }
                    foreach (var link in new[] { new[] { "handlingId", "handling.meta|HandlingData|" }, new[] { "layout", "vehiclelayouts.meta|VehicleLayoutInfos|" } })
                    {
                        string value = (string)row.Node.Element(link[0]); if (String.IsNullOrWhiteSpace(value)) continue;
                        if (!references.Contains(link[1] + VehiclePackConflicts.Identity(value)))
                        {
                            var issue = VehiclePackConflicts.Issue(items, new[] { i }, "vehicles.meta/" + row.Name + "/" + link[0], Ui.Text("Определение не найдено в ", "Definition not found in ") + (game == null ? Ui.Text("паке; внешняя ссылка не проверена: ", "the pack; the external reference is unverified: ") : Ui.Text("паке и установленной игре: ", "the pack or installed game: ")) + value);
                            issue.Info = game == null; result.Add(issue);
                        }
                    }
                    string txd = (string)row.Node.Element("txdName");
                    if (!String.IsNullOrWhiteSpace(txd) && !assets.Contains(txd + ".ytd") && (game == null || !game.Assets.ContainsKey(txd + ".ytd")))
                    { var issue = VehiclePackConflicts.Issue(items, new[] { i }, "vehicles.meta/" + row.Name + "/txdName", Ui.Text("Словарь текстур не найден; встроенные текстуры модели проверяются при загрузке: ", "Texture dictionary not found; embedded model textures are checked when loading: ") + txd); issue.Info = true; result.Add(issue); }
                }
                foreach (var kit in definitions.Where(d => d.Owner == i && d.Kind == "carcols.meta" && d.Section == "Kits"))
                { ushort id; if (!UInt16.TryParse((string)(kit.Node.Element("id") == null ? null : kit.Node.Element("id").Attribute("value")), NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) warn(i, "carcols.meta/Kits/" + kit.Name + "/id", Ui.Text("ID комплекта должен быть целым числом 0–65535.", "Kit ID must be an integer from 0 to 65535.")); }
                foreach (var row in definitions.Where(d => d.Owner == i && d.Kind == "carvariations.meta"))
                    foreach (var kit in row.Node.Elements("kits").Elements("Item"))
                        if (!references.Contains("carcols.meta|Kits|" + VehiclePackConflicts.Identity(kit.Value)))
                        { var issue = VehiclePackConflicts.Issue(items, new[] { i }, "carvariations.meta/" + row.Name + "/kits", Ui.Text("Не найден комплект: ", "Kit not found: ") + kit.Value); issue.Info = game == null; result.Add(issue); }
                XDocument variations, cols;
                if (item.Meta.TryGetValue("carvariations.meta", out variations) && variations.Root != null && variations.Root.Name == "CVehicleModelInfoVariation")
                {
                    item.Meta.TryGetValue("carcols.meta", out cols);
                    var data = new VehicleMetadata(item.Name, variations, null);
                    foreach (var issue in MetadataConflicts.Check(data, cols, null, null, null, true).Where(issue => issue.Variation && !issue.Light && !issue.Info))
                        result.Add(VehiclePackConflicts.Issue(items, new[] { i }, "carvariations.meta/" + issue.Location, issue.Message));
                }
            }
            return result;
        }
        internal static List<MetadataIssue> CheckGame(VehiclePackItem[] items, VehiclePackGameIndex game, CancellationToken cancel)
        {
            var result = new List<MetadataIssue>();
            foreach (var d in VehiclePackConflicts.Definitions(items))
            {
                cancel.ThrowIfCancellationRequested(); string key = VehiclePackConflicts.DefinitionKey(d); VehiclePackConflicts.Definition stock;
                if (game.Definitions.TryGetValue(key, out stock) && !VehiclePackConflicts.Equivalent(d.Node, stock.Node))
                {
                    var issue = VehiclePackConflicts.Issue(items, new[] { d.Owner }, d.Kind + "/" + d.Section + "/" + d.Field + ":" + d.Name,
                        Ui.Text("Переопределяет игровые данные: ", "Overrides installed game data: ") + VehiclePackConflicts.Differences(stock.Node, d.Node));
                    issue.GameOverride = true; issue.Vehicles += " ↔ GTA V: " + game.Sources[key]; result.Add(issue);
                }
                if (d.Kind == "carcols.meta" && d.Section == "Kits")
                {
                    List<string> names; string id = MetadataConflicts.KitIdKey(d.Node);
                    if (game.KitIds.TryGetValue(id, out names) && names.Any(name => VehiclePackConflicts.Identity(name) != d.Key))
                    {
                        var issue = VehiclePackConflicts.Issue(items, new[] { d.Owner }, "carcols.meta/Kits/id " + id, Ui.Text("ID занят другим игровым комплектом: ", "ID is used by another game kit: ") + String.Join(", ", names.Where(name => VehiclePackConflicts.Identity(name) != d.Key)));
                        issue.Vehicles += " ↔ GTA V: " + String.Join(", ", names.Where(game.KitSources.ContainsKey).Select(name => game.KitSources[name]).Distinct()); result.Add(issue);
                    }
                }
            }
            for (int i = 0; i < items.Length; i++)
            {
                VehiclePackConflicts.Asset[] assets;
                try { assets = VehiclePackConflicts.ReadAssets(items[i].Project, cancel); }
                catch (IOException) { continue; } catch (InvalidDataException) { continue; } catch (UnauthorizedAccessException) { continue; }
                foreach (var asset in assets)
                {
                    string path; if (!game.Assets.TryGetValue(asset.Name, out path)) continue;
                    var issue = VehiclePackConflicts.Issue(items, new[] { i }, "stream/" + asset.Name, Ui.Text("Возможна намеренная замена через streaming/DLC. Проверьте приоритет загрузки ресурса и изменённые meta. Совпадение имени не является ошибкой; содержимое файлов не сравнивалось.", "This may be an intentional streaming/DLC replacement. Check resource load priority and modified metadata. A matching name is not an error; file contents were not compared.")); issue.GameOverride = true; issue.Vehicles += " ↔ GTA V: " + path; result.Add(issue);
                }
            }
            if (game.Skipped > 0) result.Add(new MetadataIssue { Info = true, Location = "GTA V", Message = Ui.Text("Не прочитано игровых meta: ", "Unreadable game metadata files: ") + game.Skipped + Ui.Text(". Проверка неполная.", ". The check is incomplete.") });
            return result;
        }
    }
    sealed partial class GameTextures
    {
        readonly object packGameIndexLock = new object();
        VehiclePackGameIndex packGameIndex;
        string packGameIndexKeys;
        internal VehiclePackGameIndex ReadVehiclePackGameIndex(VehiclePackItem[] items, CancellationToken cancel)
        {
            string keys = String.Join("\n", VehiclePackConflicts.Definitions(items).Select(VehiclePackConflicts.DefinitionKey).Distinct().OrderBy(key => key, StringComparer.Ordinal));
            lock (packGameIndexLock)
            {
                cancel.ThrowIfCancellationRequested();
                if (packGameIndex != null && packGameIndexKeys == keys) return packGameIndex;
                var index = BuildVehiclePackGameIndex(items, cancel);
                cancel.ThrowIfCancellationRequested(); packGameIndexKeys = keys; return packGameIndex = index;
            }
        }
        VehiclePackGameIndex BuildVehiclePackGameIndex(VehiclePackItem[] items, CancellationToken cancel)
        {
            var result = new VehiclePackGameIndex();
            var wanted = new HashSet<string>(VehiclePackConflicts.Definitions(items).Select(VehiclePackConflicts.DefinitionKey), StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in metadata.OrderByDescending(Priority))
            {
                cancel.ThrowIfCancellationRequested(); string kind = file.Name.ToLowerInvariant();
                if (kind == "carcols.ymt") kind = "carcols.meta"; if (kind == "carvariations.ymt") kind = "carvariations.meta";
                if (!VehiclePackExport.Types.ContainsKey(kind)) continue;
                try
                {
                    string xml = DecodeMetadata(file, kind.StartsWith("carcols", StringComparison.Ordinal) ? "carcols" : "carvariations");
                    if (String.IsNullOrWhiteSpace(xml)) { result.Skipped++; continue; }
                    XDocument doc; using (var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) doc = XDocument.Load(reader);
                    var holder = new VehiclePackItem(); holder.Meta[kind] = doc;
                    foreach (var d in VehiclePackConflicts.Definitions(new[] { holder }))
                    {
                        string key = VehiclePackConflicts.DefinitionKey(d); if (!seen.Add(key)) continue;
                        result.References.Add(d.Kind + "|" + d.Section + "|" + d.Key);
                        if (wanted.Contains(key)) { d.Node = new XElement(d.Node); result.Definitions[key] = d; result.Sources[key] = file.Path; }
                        if (d.Kind == "carcols.meta" && d.Section == "Kits") { string id = MetadataConflicts.KitIdKey(d.Node); List<string> names; if (!result.KitIds.TryGetValue(id, out names)) result.KitIds[id] = names = new List<string>(); names.Add(d.Name); result.KitSources[d.Name] = file.Path; }
                    }
                    result.Files++;
                }
                catch (OutOfMemoryException) { throw; }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { result.Skipped++; }
            }
            foreach (var pair in versions) { cancel.ThrowIfCancellationRequested(); var entry = pair.Value.OrderByDescending(Priority).FirstOrDefault(); if (entry != null) result.Assets[pair.Key] = entry.Path; }
            return result;
        }
    }
}
