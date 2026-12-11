using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed partial class VehiclePackItem
    {
        internal string Id, Name, Project, SourceKey;
        internal bool OriginalMetaCaptured;
        internal readonly Dictionary<string, XDocument> Meta = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        public override string ToString() { return Name + " · " + String.Join(", ", Meta.Keys); }
    }
    static class VehiclePackExport
    {
        static void DeleteStage(string path, string parent)
        {
            string full = Path.GetFullPath(path), root = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || String.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe staging directory.");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }
        internal static readonly Dictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "vehicles.meta", "VEHICLE_METADATA_FILE" }, { "carcols.meta", "CARCOLS_FILE" }, { "carvariations.meta", "VEHICLE_VARIATION_FILE" }, { "handling.meta", "HANDLING_FILE" }, { "vehiclelayouts.meta", "VEHICLE_LAYOUTS_FILE" } };
        static string RecordKey(XElement item)
        {
            foreach (string name in new[] { "modelName", "kitName", "handlingName", "Name", "name", "id", "child" })
            { var node = item.Element(name); if (node != null) return name + ":" + ((string)node.Attribute("value") ?? node.Value).Trim(); }
            return "xml:" + item.ToString(SaveOptions.DisableFormatting);
        }
        internal static void Merge(XElement target, XElement incoming, string location, List<MetadataIssue> warnings = null)
        {
            if (target.Name != incoming.Name) throw new InvalidDataException("Different XML roots: " + location);
            bool attributeConflict = incoming.Attributes().Any(attribute => target.Attribute(attribute.Name) != null && target.Attribute(attribute.Name).Value != attribute.Value);
            if (warnings != null && target.Parent != null && (attributeConflict || !incoming.HasElements && (target.HasElements || target.Value.Trim() != incoming.Value.Trim())))
            {
                target.AddAfterSelf(new XElement(incoming));
                warnings.Add(new MetadataIssue { Location = location, Message = Ui.Text("Разные определения сохранены вместе. Проверьте, какое значение должна использовать игра.", "Different definitions were preserved together. Review which value the game should use.") }); return;
            }
            foreach (var attribute in incoming.Attributes()) { var old = target.Attribute(attribute.Name); if (old == null) target.Add(new XAttribute(attribute)); else if (old.Value != attribute.Value) throw new InvalidDataException("Metadata attribute conflict: " + location + "/@" + attribute.Name); }
            if (!incoming.HasElements) { if (target.HasElements || target.Value.Trim() != incoming.Value.Trim()) throw new InvalidDataException("Metadata value conflict: " + location); return; }
            foreach (var node in incoming.Elements())
            {
                if (node.Name.LocalName == "Item")
                {
                    string key = RecordKey(node); var existing = target.Elements(node.Name).FirstOrDefault(item => String.Equals(RecordKey(item), key, StringComparison.OrdinalIgnoreCase));
                    if (existing == null) target.Add(new XElement(node));
                    else if (!target.Elements(node.Name).Any(item => VehiclePackConflicts.Equivalent(item, node)))
                    {
                        if (warnings == null) throw new InvalidDataException("Metadata conflict: " + location + "/" + key);
                        target.Add(new XElement(node)); warnings.Add(new MetadataIssue { Location = location + "/" + key, Message = Ui.Text("Повтор с разными настройками сохранён в экспортируемом файле.", "Repeated definitions with different settings were preserved in the exported file.") });
                    }
                }
                else
                {
                    var existing = target.Element(node.Name);
                    if (existing == null) target.Add(new XElement(node)); else Merge(existing, node, location + "/" + node.Name.LocalName, warnings);
                }
            }
        }
        internal static Dictionary<string, XDocument> MergeMetadata(IEnumerable<VehiclePackItem> items, List<MetadataIssue> warnings = null)
        {
            int warningStart = warnings == null ? 0 : warnings.Count;
            var result = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items) foreach (var pair in item.Meta)
            { XDocument previous; if (!result.TryGetValue(pair.Key, out previous)) result[pair.Key] = new XDocument(pair.Value); else Merge(previous.Root, pair.Value.Root, pair.Key, warnings); }
            XDocument carcols;
            if (warnings != null && result.TryGetValue("carcols.meta", out carcols) && carcols.Root.Element("Kits") != null)
                foreach (var group in carcols.Root.Element("Kits").Elements("Item").Where(kit => kit.Element("id") != null).GroupBy(MetadataConflicts.KitIdKey).Where(group => group.Count() > 1))
                    warnings.Add(new MetadataIssue { Location = "carcols.meta/Kits/id " + group.Key, Message = Ui.Text("Один ID используется несколькими комплектами: ", "The same ID is used by several kits: ") + String.Join(", ", group.Select(kit => (string)kit.Element("kitName"))) });
            if (warnings != null)
            {
                var owned = VehiclePackConflicts.CheckMetadata(items.ToArray());
                var locations = new HashSet<string>(owned.Select(issue => issue.Location), StringComparer.OrdinalIgnoreCase);
                for (int i = warnings.Count - 1; i >= warningStart; i--) if (locations.Contains(warnings[i].Location)) warnings.RemoveAt(i);
                warnings.AddRange(owned.Where(issue => !warnings.Any(old => old.Location == issue.Location && old.Vehicles == issue.Vehicles && old.Message == issue.Message)));
            }
            return result;
        }
        static bool Same(byte[] first, byte[] second) { return first.Length == second.Length && first.SequenceEqual(second); }
        internal static Dictionary<string, byte[]> Assets(IEnumerable<VehiclePackItem> items)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items) using (var zip = ZipFile.OpenRead(item.Project))
            {
                XElement root; using (var input = zip.GetEntry("project.xml").Open()) root = XElement.Load(input);
                var paths = new[] { "model", "high" }.Select(name => (string)(root.Element(name) ?? new XElement(name)).Attribute("value"))
                    .Concat(new[] { "textures", "partAssets", "support" }.SelectMany(section => root.Element(section) == null ? Enumerable.Empty<string>() : root.Element(section).Elements("file").Select(node => (string)node.Attribute("value"))))
                    .Where(path => !String.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths)
                {
                    string name = Path.GetFileName(path); if (!new[] { ".yft", ".ydr", ".ytd", ".ybn", ".gxt2" }.Contains(Path.GetExtension(name).ToLowerInvariant())) continue;
                    var entry = zip.GetEntry(path); if (entry == null) throw new FileNotFoundException("Project asset missing: " + path);
                    byte[] bytes; using (var input = entry.Open()) using (var memory = new MemoryStream()) { input.CopyTo(memory); bytes = memory.ToArray(); }
                    byte[] old; if (result.TryGetValue(name, out old) && !Same(old, bytes)) throw new InvalidDataException(Ui.Text("Нельзя записать разные двоичные файлы под одним именем: ", "Cannot write different binary files under one name: ") + name + " (" + owners[name] + " ↔ " + item.Name + "). " + Ui.Text("Переименуйте модель и связанные ссылки; данные не перезаписаны.", "Rename the model and its references; no data was overwritten.")); result[name] = bytes; owners[name] = item.Name;
                }
            }
            return result;
        }
        internal static void Validate(VehiclePackItem[] items)
        {
            if (items.Length == 0) throw new InvalidDataException(Ui.Text("Сначала добавьте автомобили в пак.", "Add vehicles to the pack first."));
            // Metadata validity is advisory. Only an empty pack or unrepresentable output fails export.
        }
        internal static string SafeName(string name)
        { name = (name ?? "").Trim().ToLowerInvariant(); if (name.Length == 0 || name.Length > 48 || name.Any(c => !(c >= 'a' && c <= 'z' || Char.IsDigit(c) || c == '_'))) throw new InvalidDataException("Pack name: a-z, 0-9 and underscore, up to 48 characters."); return name; }
        static byte[] Xml(XDocument doc) { using (var output = new MemoryStream()) { doc.Save(output); return output.ToArray(); } }
        internal static void FiveM(string target, string name, VehiclePackItem[] items, List<MetadataIssue> warnings = null)
        {
            name = SafeName(name); Validate(items); if (Directory.Exists(target)) throw new IOException("The destination folder already exists: " + target);
            var meta = MergeMetadata(items, warnings ?? new List<MetadataIssue>()); var assets = Assets(items); string stage = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.Combine(stage, "stream")); Directory.CreateDirectory(Path.Combine(stage, "data"));
                foreach (var pair in assets) File.WriteAllBytes(Path.Combine(stage, "stream", pair.Key), pair.Value);
                foreach (var pair in meta) File.WriteAllBytes(Path.Combine(stage, "data", pair.Key), Xml(pair.Value));
                var manifest = new StringBuilder("fx_version 'cerulean'\ngame 'gta5'\nauthor 'Egorika Vehicle Studio'\nfiles { 'data/*.meta' }\n");
                foreach (var pair in meta) { string kind; if (Types.TryGetValue(pair.Key, out kind)) manifest.Append("data_file '").Append(kind).Append("' 'data/").Append(pair.Key).Append("'\n"); }
                File.WriteAllText(Path.Combine(stage, "fxmanifest.lua"), manifest.ToString(), new UTF8Encoding(false)); CommitFolder(stage, target);
            }
            finally { DeleteStage(stage, Path.GetDirectoryName(Path.GetFullPath(target))); }
        }
        static void CommitFolder(string stage, string target)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Move(stage, target); return; }
                catch (IOException ex)
                {
                    int code = System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 65535;
                    if (attempt >= 5 || Directory.Exists(target) || code != 5 && code != 32 && code != 33) throw;
                    System.Threading.Thread.Sleep(50 << attempt);
                }
            }
        }
        static void Put(RpfFile archive, string path, byte[] bytes)
        {
            var names = path.Replace('\\', '/').Split('/'); var parent = archive.Root;
            foreach (string name in names.Take(names.Length - 1)) parent = parent.Directories.FirstOrDefault(dir => dir.Name == name) ?? RpfFile.CreateDirectory(parent, name);
            RpfFile.CreateFile(parent, names.Last(), bytes, false);
        }
        internal static void Rpf(string target, string name, VehiclePackItem[] items, List<MetadataIssue> warnings = null)
        {
            name = SafeName(name); Validate(items); var meta = MergeMetadata(items, warnings ?? new List<MetadataIssue>()); var assets = Assets(items);
            string stage = Path.Combine(Path.GetTempPath(), "EgorikaPack-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var models = RpfFile.CreateNew(stage, "vehicles.rpf", RpfEncryption.OPEN); foreach (var pair in assets) Put(models, pair.Key, pair.Value);
                var dlc = RpfFile.CreateNew(stage, "dlc.rpf", RpfEncryption.OPEN); string resource = "dlc_" + name + ":/"; string modelPath = "%PLATFORM%/levels/gta5/vehicles/vehicles.rpf";
                Put(dlc, "x64/levels/gta5/vehicles/vehicles.rpf", File.ReadAllBytes(Path.Combine(stage, "vehicles.rpf")));
                var files = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(modelPath, "RPF_FILE") };
                foreach (var pair in meta)
                {
                    string path = pair.Key.Equals("vehicles.meta", StringComparison.OrdinalIgnoreCase) ? "common/data/levels/gta5/vehicles.meta" : "common/data/" + pair.Key;
                    Put(dlc, path, Xml(pair.Value)); string kind; if (Types.TryGetValue(pair.Key, out kind)) files.Add(new KeyValuePair<string, string>(path, kind));
                }
                var content = new XDocument(new XElement("CDataFileMgr__ContentsOfDataFileXml", new XElement("disabledFiles"), new XElement("includedXmlFiles"), new XElement("includedDataFiles"),
                    new XElement("dataFiles", files.Select(file => new XElement("Item", new XElement("filename", resource + file.Key), new XElement("fileType", file.Value), VehicleMetadata.Value("overlay", false), VehicleMetadata.Value("disabled", true), VehicleMetadata.Value("persistent", file.Value == "RPF_FILE")))),
                    new XElement("contentChangeSets", new XElement("Item", new XElement("changeSetName", name + "_AUTOGEN"), new XElement("mapChangeSetData"), new XElement("filesToInvalidate"), new XElement("filesToDisable"), new XElement("filesToEnable", files.Select(file => new XElement("Item", resource + file.Key))), new XElement("txdToLoad"), new XElement("txdToUnload"), new XElement("residentResources"), new XElement("unregisterResources"), VehicleMetadata.Value("requiresLoadingScreen", false))), new XElement("patchFiles")));
                var setup = new XDocument(new XElement("SSetupData", new XElement("deviceName", "dlc_" + name), new XElement("datFile", "content.xml"), new XElement("timeStamp", DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")), new XElement("nameHash", name), new XElement("contentChangeSets"),
                    new XElement("contentChangeSetGroups", new XElement("Item", new XElement("NameHash", "GROUP_STARTUP"), new XElement("ContentChangeSets", new XElement("Item", name + "_AUTOGEN")))), new XElement("startupScript"), VehicleMetadata.Value("scriptCallstackSize", 0), new XElement("type", "EXTRACONTENT_COMPAT_PACK"), VehicleMetadata.Value("order", 40), VehicleMetadata.Value("minorOrder", 0), VehicleMetadata.Value("isLevelPack", false), new XElement("dependencyPackHash"), new XElement("requiredVersion"), VehicleMetadata.Value("subPackCount", 0)));
                Put(dlc, "content.xml", Xml(content)); Put(dlc, "setup2.xml", Xml(setup));
                VerifyRpf(Path.Combine(stage, "dlc.rpf"), meta, assets, resource);
                File.Copy(Path.Combine(stage, "dlc.rpf"), temporary); if (File.Exists(target)) File.Replace(temporary, target, null); else File.Move(temporary, target);
            }
            finally { DeleteStage(stage, Path.GetTempPath()); if (File.Exists(temporary)) File.Delete(temporary); }
        }
        static void VerifyRpf(string path, Dictionary<string, XDocument> metadata, Dictionary<string, byte[]> assets, string resource)
        {
            var errors = new List<string>(); var archive = new RpfFile(path, "dlc.rpf"); archive.ScanStructure(message => { }, error => errors.Add(error));
            if (errors.Count > 0 || archive.Root == null) throw new InvalidDataException("RPF verification failed: " + String.Join("; ", errors));
            var entries = archive.AllEntries.OfType<RpfFileEntry>().ToArray();
            Func<string, XDocument> read = name => { var entry = entries.Single(e => e.Name == name); using (var input = new MemoryStream(entry.File.ExtractFile(entry))) return XDocument.Load(input); };
            var content = read("content.xml"); var setup = read("setup2.xml");
            if ((string)setup.Root.Element("datFile") != "content.xml") throw new InvalidDataException("RPF setup2.xml does not reference content.xml.");
            var enabled = new HashSet<string>(content.Descendants("filesToEnable").Elements("Item").Select(e => e.Value), StringComparer.OrdinalIgnoreCase);
            foreach (var row in content.Root.Element("dataFiles").Elements("Item"))
            {
                string name = (string)row.Element("filename");
                if (name == null || !name.StartsWith(resource, StringComparison.OrdinalIgnoreCase) || !enabled.Contains(name)) throw new InvalidDataException("Invalid RPF content registration: " + name);
                string relative = name.Substring(resource.Length).Replace("%PLATFORM%", "x64").Replace('/', '\\');
                if (!entries.Any(e => e.Path.Replace('/', '\\').EndsWith("\\" + relative, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Registered RPF file is missing: " + relative);
            }
            foreach (var pair in metadata) if (!XNode.DeepEquals(read(pair.Key).Root, pair.Value.Root)) throw new InvalidDataException("RPF metadata verification failed: " + pair.Key);
            var models = archive.Children == null ? null : archive.Children.FirstOrDefault(child => child.Name == "vehicles.rpf");
            if (models == null || assets.Keys.Any(name => !models.AllEntries.OfType<RpfFileEntry>().Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))) throw new InvalidDataException("RPF vehicle archive is missing expected assets.");
        }
    }
}
