using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    public sealed class WheelCategoryChoice
    {
        public int Index { get; private set; }
        public string Label { get; private set; }
        public WheelCategoryChoice(int index, string label) { Index = index; Label = label; }
        public override string ToString() { return Label; }
    }

    public sealed class WheelRow
    {
        public int CategoryIndex { get; set; }
        public string WheelName { get; set; }
        public string WheelVariation { get; set; }
        public string ModShopLabel { get; set; }
        public string RimRadius { get; set; }
        public bool Rear { get; set; }
        public int Order { get; set; }
        public string SourceName { get; set; }
        internal GameTextures Archive;
        internal string Folder;
        internal XElement Original;
        internal string OriginKey, InitialSignature, ArchivePath;
        internal bool Imported;
        internal string Signature { get { return CategoryIndex + "|" + WheelName + "|" + WheelVariation + "|" + ModShopLabel + "|" + RimRadius + "|" + Rear + "|" + Order; } }
        internal WheelRow Copy()
        {
            return new WheelRow { CategoryIndex = CategoryIndex, WheelName = WheelName, WheelVariation = WheelVariation, ModShopLabel = ModShopLabel,
                RimRadius = RimRadius, Rear = Rear, Order = Order, SourceName = SourceName, Archive = Archive, Folder = Folder,
                Original = Original == null ? null : new XElement(Original), ArchivePath = ArchivePath,
                Imported = Imported,
                OriginKey = OriginKey ?? SourceName + "|" + CategoryIndex + "|" + WheelName + "|" + Rear, InitialSignature = InitialSignature ?? Signature };
        }

        internal XElement ToXml(bool draft = false)
        {
            float radius;
            radius = 0;
            if (!draft && (CategoryIndex < 0 || CategoryIndex > 12 || String.IsNullOrWhiteSpace(WheelName) ||
                WheelName.Trim().Any(Char.IsWhiteSpace) || !Single.TryParse((RimRadius ?? "").Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out radius) || Single.IsNaN(radius) || Single.IsInfinity(radius) || radius <= 0 || radius > 10))
                throw new InvalidDataException(Ui.Text("Проверьте категорию, имя модели и положительный rimRadius у колеса: ",
                    "Check the category, model name and positive rimRadius for wheel: ") + WheelName);
            var item = Original == null ? new XElement("Item") : new XElement(Original);
            item.SetElementValue("wheelName", (WheelName ?? "").Trim());
            item.SetElementValue("wheelVariation", (WheelVariation ?? "").Trim());
            item.SetElementValue("modShopLabel", ModShopLabel ?? "");
            SetValue(item, "rimRadius", draft ? RimRadius ?? "" : radius.ToString("0.######", CultureInfo.InvariantCulture));
            SetValue(item, "rear", Rear ? "true" : "false");
            return item;
        }

        static void SetValue(XElement item, string name, string value)
        {
            var node = item.Element(name);
            if (node == null) item.Add(node = new XElement(name));
            node.SetAttributeValue("value", value);
        }
    }

    static class WheelCatalog
    {
        // Snapshot each directory inside the handler: lazy recursive enumeration can
        // throw on MoveNext before the caller's per-file handler is entered.
        internal static IEnumerable<string> ResourceFiles(string folder, string pattern)
        {
            var pending = new Stack<string>(); pending.Push(folder);
            while (pending.Count != 0)
            {
                string current = pending.Pop(); string[] files, directories;
                try
                {
                    files = Directory.GetFiles(current, pattern, SearchOption.TopDirectoryOnly);
                    directories = Directory.GetDirectories(current);
                }
                catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.TraceWarning(current + ": " + ex.Message); continue; }
                catch (IOException ex) { System.Diagnostics.Trace.TraceWarning(current + ": " + ex.Message); continue; }
                foreach (var file in files) yield return file;
                foreach (var directory in directories)
                    try
                    {
                        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0) pending.Push(directory);
                    }
                    catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.TraceWarning(directory + ": " + ex.Message); }
                    catch (IOException ex) { System.Diagnostics.Trace.TraceWarning(directory + ": " + ex.Message); }
            }
        }

        internal static string ResourceFolder(string path)
        {
            string initial = Path.GetDirectoryName(path), current = initial;
            for (int depth = 0; depth < 5 && !String.IsNullOrEmpty(current); depth++, current = Path.GetDirectoryName(current))
                if (File.Exists(Path.Combine(current, "fxmanifest.lua")) || File.Exists(Path.Combine(current, "__resource.lua")) ||
                    File.Exists(Path.Combine(current, "content.xml")) || Directory.Exists(Path.Combine(current, "stream"))) return current;
            return initial;
        }
        internal static readonly string[] Categories = { "VWT_SPORT", "VWT_MUSCLE", "VWT_LOWRIDER", "VWT_SUV", "VWT_OFFROAD",
            "VWT_TUNER", "VWT_BIKE", "VWT_HIEND", "VWT_SUPERMOD1", "VWT_SUPERMOD2", "VWT_SUPERMOD3", "VWT_SUPERMOD4", "VWT_SUPERMOD5" };
        internal static readonly string[] CategoryDescriptions = { "Sport", "Muscle", "Lowrider", "SUV", "Off-road", "Tuner", "Motorcycle", "High-end", "Benny's Originals", "Benny's Bespoke", "Open wheel", "Street", "Track" };

        internal static IEnumerable<WheelRow> Read(XDocument document, string source, Func<string, string> resolve = null)
        {
            var wheels = document.Root == null ? null : document.Root.Element("Wheels");
            if (wheels == null) yield break;
            int category = 0;
            foreach (var group in wheels.Elements("Item"))
            {
                int position = 0;
                foreach (var item in group.Elements("Item"))
                {
                    int record = position++;
                    string name = ((string)item.Element("wheelName") ?? "").Trim();
                    if (name.Length == 0) continue;
                    string variation = ((string)item.Element("wheelVariation") ?? "").Trim();
                    yield return new WheelRow { CategoryIndex = category, Order = record, WheelName = resolve == null ? name : resolve(name),
                        WheelVariation = resolve == null || variation.Length == 0 ? variation : resolve(variation),
                        ModShopLabel = (string)item.Element("modShopLabel") ?? "", RimRadius = (string)(item.Element("rimRadius") ?? new XElement("r")).Attribute("value") ?? "0.5",
                        Rear = (string)(item.Element("rear") ?? new XElement("r")).Attribute("value") == "true", SourceName = source,
                        OriginKey = source + "|" + category + "|" + record, Original = new XElement(item) };
                }
                category++;
            }
        }

        internal static XDocument Export(IEnumerable<WheelRow> values, XDocument original = null)
        {
            var rows = values.ToArray();
            if (rows.Length == 0 && original == null) throw new InvalidDataException(Ui.Text("Нет записей колёс для экспорта.", "There are no wheel definitions to export."));
            var converted = rows.Select(row => new { Row = row, Item = row.ToXml() }).ToArray();
            var previousWheels = original == null || original.Root == null ? null : original.Root.Element("Wheels");
            var previousGroups = previousWheels == null ? new XElement[0] : previousWheels.Elements("Item").ToArray();
            var wheels = new XElement("Wheels", previousWheels == null ? null : previousWheels.Attributes().Select(attr => new XAttribute(attr)));
            for (int category = 0; category <= Math.Max(rows.Length == 0 ? -1 : rows.Max(row => row.CategoryIndex), previousGroups.Length - 1); category++)
            {
                if (category < Categories.Length) wheels.Add(new XComment(" " + category + " | " + Categories[category] + " | " + CategoryDescriptions[category] + " "));
                wheels.Add(new XElement("Item", category < previousGroups.Length ? previousGroups[category].Attributes().Select(attr => new XAttribute(attr)) : null,
                    converted.Where(item => item.Row.CategoryIndex == category).OrderBy(item => item.Row.Order).Select(item => item.Item)));
            }
            var document = original == null ? new XDocument(new XElement("CVehicleModelInfoVarGlobal")) : new XDocument(original);
            var previous = document.Root.Element("Wheels");
            if (previous == null) document.Root.Add(wheels); else previous.ReplaceWith(wheels);
            return document;
        }

        internal static XDocument UpdateSource(XDocument original, string source, IEnumerable<WheelRow> edits)
        {
            var changes = edits.Where(row => !String.IsNullOrEmpty(row.OriginKey)).GroupBy(row => row.OriginKey).ToDictionary(group => group.Key, group => group.Last());
            var existing = Read(original, source).ToArray();
            var keys = new HashSet<string>(existing.Select(row => row.OriginKey));
            var rows = existing.Select(row => { WheelRow changed; return changes.TryGetValue(row.OriginKey, out changed) ? changed : row; })
                .Concat(changes.Values.Where(row => !keys.Contains(row.OriginKey))).Where(row => row.CategoryIndex >= 0).ToArray();
            return Export(rows, original);
        }

        internal static List<WheelRow> FromFolder(string folder, Action<MetadataImport.Result> imported = null)
        {
            var result = new List<WheelRow>();
            foreach (var path in ResourceFiles(folder, "*.meta").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                if (File.ReadAllText(path).IndexOf("<Wheels", StringComparison.Ordinal) < 0) continue;
                var report = MetadataImport.Read(path);
                foreach (var row in Read(report.Document, path)) { row.Folder = ResourceFolder(path); result.Add(row); }
                if (imported != null) imported(report);
            }
            var names = new HashSet<string>(result.SelectMany(row => new[] { row.WheelName, row.WheelVariation }), StringComparer.OrdinalIgnoreCase);
            foreach (var path in ResourceFiles(folder, "*.ydr"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (names.Add(name)) result.Add(new WheelRow { CategoryIndex = -1, WheelName = name, WheelVariation = "", ModShopLabel = name.ToUpperInvariant(),
                    RimRadius = "0.5", SourceName = path, Folder = ResourceFolder(path) });
            }
            foreach (var row in result) row.Folder = folder;
            return result;
        }
    }

    sealed partial class GameTextures
    {
        Dictionary<uint, RpfResourceFileEntry> wheelEntries;
        readonly Dictionary<RpfResourceFileEntry, TextureDictionary> wheelTextureDictionaries = new Dictionary<RpfResourceFileEntry, TextureDictionary>();
        WheelRow[] wheelRows;

        RpfResourceFileEntry WheelEntry(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            if (wheelEntries == null)
            {
                wheelEntries = new Dictionary<uint, RpfResourceFileEntry>();
                foreach (var pair in versions.Where(pair => pair.Key.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase) || pair.Key.EndsWith(".yft", StringComparison.OrdinalIgnoreCase)))
                    wheelEntries[JenkHash.GenHash(Path.GetFileNameWithoutExtension(pair.Key).ToLowerInvariant())] = pair.Value[0];
            }
            RpfResourceFileEntry entry;
            return wheelEntries.TryGetValue(PlateStyle.Hash(name), out entry) ? entry : null;
        }

        internal bool ContainsWheel(string name) { return WheelEntry(name) != null; }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
        internal WheelRow[] ReadWheels(bool allDrawables = false)
        {
            if (wheelRows != null && !allDrawables) return wheelRows;
            var result = new Dictionary<string, WheelRow>(StringComparer.OrdinalIgnoreCase);
            var globals = metadata.Where(item => item.Name.Equals("carcols.ymt", StringComparison.OrdinalIgnoreCase)).OrderByDescending(Priority).Take(1);
            var files = globals.Concat(metadata.Where(item => item.Name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) &&
                (OriginRpf != null || item.Name.StartsWith("carcols", StringComparison.OrdinalIgnoreCase) ||
                    item.Name.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(Priority));
            foreach (var entry in files)
            {
                string xml;
                if (!metaCache.TryGetValue(entry, out xml)) xml = DecodeMetadata(entry, "carcols");
                if (String.IsNullOrWhiteSpace(xml) || xml.IndexOf("<Wheels", StringComparison.Ordinal) < 0) continue;
                metaCache[entry] = xml;
                var report = IsInstalledGame ? MetadataImport.ParseGame(xml, entry.Path) : MetadataImport.Parse(xml, entry.Path); RecordMetadataImport(report);
                metaCache[entry] = report.Document.ToString(SaveOptions.DisableFormatting);
                foreach (var row in WheelCatalog.Read(report.Document, entry.Path, name =>
                    { var asset = WheelEntry(name); return asset == null ? name : asset.GetShortName(); }))
                {
                    row.Archive = this;
                    row.OriginKey = (OriginRpf ?? "GTA") + "|" + row.OriginKey;
                    result[row.CategoryIndex + "|" + row.WheelName + "|" + row.Rear] = row;
                }
            }
            var listed = new HashSet<string>(result.Values.SelectMany(row => new[] { row.WheelName, row.WheelVariation }), StringComparer.OrdinalIgnoreCase);
            foreach (var entry in versions.Where(pair => pair.Key.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Value[0])
                .Where(entry => allDrawables || entry.Path.IndexOf("vehiclemods", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    entry.Path.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    OriginRpf != null && entry.GetShortName().StartsWith("wheel_", StringComparison.OrdinalIgnoreCase)))
            {
                string name = entry.GetShortName();
                if (!listed.Add(name)) continue;
                var row = new WheelRow { CategoryIndex = -1, WheelName = name, WheelVariation = "", ModShopLabel = name.ToUpperInvariant(),
                    RimRadius = "0.5", SourceName = entry.Path, Archive = this };
                result["unlisted|" + name] = row;
            }
            var rows = result.Values.OrderBy(row => row.CategoryIndex).ThenBy(row => row.WheelName, StringComparer.OrdinalIgnoreCase).ToArray();
            if (!allDrawables) wheelRows = rows;
            return rows;
        }

        internal string ExportWheel(string name, string folder)
        {
            var entry = WheelEntry(name);
            if (entry == null) throw new FileNotFoundException(Ui.Text("Модель колеса не найдена: ", "Wheel model not found: ") + name);
            Directory.CreateDirectory(folder); WriteResource(entry, folder);
            foreach (var stem in new[] { entry.GetShortName(), "wheels_mods" })
            {
                var dictionary = Preferred(stem + ".ytd", entry);
                if (dictionary != null) WriteResource(dictionary, folder);
            }
            if (OriginRpf != null) ExportWheelTextures(entry, folder);
            return Path.Combine(folder, entry.Name);
        }

        void ExportWheelTextures(RpfResourceFileEntry entry, string folder)
        {
            DrawableBase drawable;
            if (entry.Name.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase))
            { var file = RpfFile.GetFile<YdrFile>(entry); drawable = file == null ? null : file.Drawable; }
            else { var file = RpfFile.GetFile<YftFile>(entry); drawable = file == null || file.Fragment == null ? null : file.Fragment.Drawable; }
            var group = drawable == null ? null : drawable.ShaderGroup;
            var shaders = group == null || group.Shaders == null ? null : group.Shaders.data_items;
            if (shaders == null) return;
            var needed = shaders.Where(shader => shader != null && shader.ParametersList != null && shader.ParametersList.Parameters != null)
                .SelectMany(shader => shader.ParametersList.Parameters).Select(parameter => parameter.Data).OfType<TextureBase>()
                .Where(texture => !(texture is Texture) && (group.TextureDictionary == null || group.TextureDictionary.Dict == null || !group.TextureDictionary.Dict.ContainsKey(texture.NameHash)))
                .GroupBy(texture => texture.NameHash).ToDictionary(items => items.Key, items => items.First());
            var found = new Dictionary<uint, Texture>();
            foreach (string name in entries.Keys.Where(name => name.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => Preferred(name, entry).File == entry.File ? 0 : 1))
            {
                if (found.Count == needed.Count) break;
                var candidate = Preferred(name, entry); TextureDictionary dictionary;
                if (!wheelTextureDictionaries.TryGetValue(candidate, out dictionary))
                {
                    var file = RpfFile.GetFile<YtdFile>(candidate); dictionary = file == null ? null : file.TextureDict;
                    if (wheelTextureDictionaries.Count >= 32) wheelTextureDictionaries.Clear();
                    wheelTextureDictionaries[candidate] = dictionary;
                }
                if (dictionary == null || dictionary.Dict == null) continue;
                foreach (uint hash in needed.Keys.Where(hash => !found.ContainsKey(hash)))
                { Texture texture; if (dictionary.Dict.TryGetValue(hash, out texture)) found[hash] = texture; }
            }
            foreach (var reference in needed.Values.Where(reference => !found.ContainsKey(reference.NameHash)))
            { var texture = Find(reference.Name, reference.NameHash); if (texture != null) found[reference.NameHash] = texture; }
            if (found.Count == 0) return;
            var result = new TextureDictionary(); result.BuildFromTextureList(found.Values.ToList());
            File.WriteAllBytes(Path.Combine(folder, "_egorika_wheel_textures.ytd"), new YtdFile { TextureDict = result }.Save());
        }
    }
}
