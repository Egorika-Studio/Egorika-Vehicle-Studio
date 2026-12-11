using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    static class VehiclePackConflicts
    {
        internal sealed class Definition
        {
            internal int Owner;
            internal string Kind, Section, Field, Key, Name;
            internal XElement Node;
        }
        static readonly HashSet<string> Identifiers = new HashSet<string>(new[] { "modelName", "kitName", "handlingName", "handlingId", "layout", "Name", "child", "parent", "txdName", "bone", "collisionBone", "modShopLabel" });
        static XElement Canonical(XElement node)
        {
            string value = node.Value;
            if (Identifiers.Contains(node.Name.LocalName)) value = value.Trim().ToLowerInvariant();
            if (node.Name == "indices" || ((string)node.Attribute("content") ?? "").EndsWith("_array", StringComparison.Ordinal)) value = String.Join(" ", value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            return new XElement(node.Name, node.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).Select(a =>
                new XAttribute(a.Name, node.Name == "id" && a.Name == "value" ? Numeric(a.Value) : a.Value)),
                node.HasElements ? (object)node.Elements().Select(Canonical) : value);
        }
        internal static bool Equivalent(XElement a, XElement b) { return XNode.DeepEquals(Canonical(a), Canonical(b)); }
        static string Numeric(string text)
        {
            ulong number; return UInt64.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ? number.ToString(CultureInfo.InvariantCulture) : (text ?? "").Trim();
        }
        internal static string Identity(string text) { return MetadataConflicts.Hash(text).ToString("X8", CultureInfo.InvariantCulture); }
        static string Label(VehiclePackItem[] items, int index)
        {
            string name = items[index].Name ?? "?";
            return items.Count(item => String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)) > 1 ? name + " [" + (index + 1) + "]" : name;
        }
        internal static MetadataIssue Issue(VehiclePackItem[] items, IEnumerable<int> owners, string location, string message)
        {
            var indices = owners.Distinct().OrderBy(i => i).ToArray();
            return new MetadataIssue { Vehicles = String.Join(" ↔ ", indices.Select(index => Label(items, index))), OwnerIds = indices.Select(index => items[index].Id).ToArray(), Location = location, Message = message };
        }
        internal static string DefinitionKey(Definition d) { return d.Kind + "|" + d.Section + "|" + d.Field + "|" + d.Key; }
        internal static IEnumerable<Definition> Definitions(VehiclePackItem[] items)
        {
            for (int owner = 0; owner < items.Length; owner++) foreach (var pair in items[owner].Meta)
            {
                var root = pair.Value == null ? null : pair.Value.Root; if (root == null) continue;
                foreach (var node in root.Descendants("Item"))
                {
                    string section = String.Join("/", node.Ancestors().TakeWhile(p => p != root).Reverse().Select(p => p.Name.LocalName));
                    string field = null, name = null;
                    if (pair.Key.Equals("vehicles.meta", StringComparison.OrdinalIgnoreCase) && section == "InitDatas" || pair.Key.Equals("carvariations.meta", StringComparison.OrdinalIgnoreCase) && section == "variationData") field = "modelName";
                    else if (pair.Key.Equals("carcols.meta", StringComparison.OrdinalIgnoreCase) && section == "Kits") field = "kitName";
                    else if (pair.Key.Equals("handling.meta", StringComparison.OrdinalIgnoreCase) && section == "HandlingData") field = "handlingName";
                    else if (pair.Key.Equals("vehiclelayouts.meta", StringComparison.OrdinalIgnoreCase) && node.Element("Name") != null) field = "Name";
                    else if (section == "txdRelationships") field = "child";
                    else if (pair.Key.Equals("carcols.meta", StringComparison.OrdinalIgnoreCase) && (section == "Lights" || section == "Sirens")) field = "id";
                    if (field == null || node.Element(field) == null) continue;
                    name = field == "id" ? (string)node.Element(field).Attribute("value") : node.Element(field).Value;
                    if (String.IsNullOrWhiteSpace(name)) continue;
                    yield return new Definition { Owner = owner, Kind = pair.Key.ToLowerInvariant(), Section = section, Field = field, Name = name.Trim(), Key = field == "id" ? Numeric(name) : Identity(name), Node = node };
                }
            }
        }
        internal static List<MetadataIssue> CheckMetadata(VehiclePackItem[] items)
        {
            var result = new List<MetadataIssue>();
            foreach (var group in items.Select((item, index) => new { item, index }).GroupBy(row => Identity(row.item.Name)).Where(group => group.Count() > 1))
                result.Add(Issue(items, group.Select(row => row.index), "modelName", Ui.Text("Несколько автомобилей используют одно имя/хеш модели: ", "Several vehicles use the same model name/hash: ") + String.Join(", ", group.Select(row => row.item.Name))));
            var definitions = Definitions(items).ToArray();
            foreach (var group in definitions.GroupBy(DefinitionKey))
            {
                var first = group.First(); if (!group.Skip(1).Any(d => !Equivalent(first.Node, d.Node))) continue;
                result.Add(Issue(items, group.Select(d => d.Owner), first.Kind + "/" + first.Section + "/" + first.Field + ":" + first.Name,
                    Ui.Text("Один ключ определён по-разному. ", "The same key has different definitions. ") + Differences(first.Node, group.First(d => !Equivalent(first.Node, d.Node)).Node)));
            }
            foreach (var group in definitions.Where(d => d.Kind == "carcols.meta" && d.Section == "Kits" && d.Node.Element("id") != null)
                .GroupBy(d => Numeric((string)d.Node.Element("id").Attribute("value"))).Where(group => group.Count() > 1))
            {
                var first = group.First();
                if (!group.Skip(1).Any(d => d.Key != first.Key)) continue; // Same kit, shared by several vehicles, is valid.
                result.Add(Issue(items, group.Select(d => d.Owner), "carcols.meta/Kits/id " + group.Key,
                    Ui.Text("Один ID присвоен разным комплектам: ", "The same ID is assigned to different kits: ") + String.Join(", ", group.Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase))));
            }
            return result;
        }

        internal static string Differences(XElement first, XElement second)
        {
            var a = Leaves(first); var b = Leaves(second);
            var paths = a.Keys.Union(b.Keys).Where(key => !a.ContainsKey(key) || !b.ContainsKey(key) || a[key] != b[key]).ToArray();
            return String.Join("; ", paths.Take(8).Select(key => key + ": " + (a.ContainsKey(key) ? a[key] : "∅") + " ↔ " + (b.ContainsKey(key) ? b[key] : "∅"))) + (paths.Length > 8 ? " … (+" + (paths.Length - 8) + ")" : "");
        }
        static Dictionary<string, string> Leaves(XElement root)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var node in Canonical(root).DescendantsAndSelf())
            {
                string path = String.Join("/", node.AncestorsAndSelf().Reverse().Select(p => p.Name.LocalName + (p.Parent != null && p.Parent.Elements(p.Name).Count() > 1 ? "[" + (p.ElementsBeforeSelf(p.Name).Count() + 1) + "]" : "")));
                if (!node.HasElements) result[path] = node.Value;
                foreach (var attribute in node.Attributes()) result[path + "/@" + attribute.Name] = attribute.Value;
            }
            return result;
        }

        internal sealed class Asset { internal string Name, Hash; }
        sealed class CachedAssets { internal long Length, Ticks; internal Asset[] Assets; }
        static readonly Dictionary<string, CachedAssets> assetCache = new Dictionary<string, CachedAssets>(StringComparer.OrdinalIgnoreCase);
        internal static Asset[] ReadAssets(string path, CancellationToken cancel)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new InvalidDataException("Vehicle project has not been saved.");
            var info = new FileInfo(path); var length = info.Length; var ticks = info.LastWriteTimeUtc.Ticks; CachedAssets cached;
            lock (assetCache) if (assetCache.TryGetValue(info.FullName, out cached) && cached.Length == length && cached.Ticks == ticks) return cached.Assets;
            var assets = new List<Asset>();
            using (var input = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var zip = new ZipArchive(input, ZipArchiveMode.Read))
            {
                var manifest = zip.GetEntry("project.xml"); if (manifest == null) throw new InvalidDataException("Missing project.xml");
                XElement root;
                try { using (var stream = manifest.Open()) using (var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit })) root = XElement.Load(reader); }
                catch (System.Xml.XmlException ex) { throw new InvalidDataException("Invalid project.xml: " + ex.Message, ex); }
                var paths = new[] { "model", "high" }.Select(name => (string)(root.Element(name) ?? new XElement(name)).Attribute("value"))
                    .Concat(new[] { "textures", "partAssets", "support" }.SelectMany(section => root.Element(section) == null ? Enumerable.Empty<string>() : root.Element(section).Elements("file").Select(node => (string)node.Attribute("value"))))
                    .Where(name => !String.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (string name in paths)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!new[] { ".yft", ".ydr", ".ytd", ".ybn", ".gxt2" }.Contains(Path.GetExtension(name).ToLowerInvariant())) continue;
                    var entry = zip.GetEntry(name); if (entry == null) throw new InvalidDataException("Missing project asset: " + name);
                    using (var stream = entry.Open()) using (var sha = SHA256.Create())
                    {
                        var buffer = new byte[81920]; int count;
                        while ((count = stream.Read(buffer, 0, buffer.Length)) > 0) { cancel.ThrowIfCancellationRequested(); sha.TransformBlock(buffer, 0, count, buffer, 0); }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        assets.Add(new Asset { Name = Path.GetFileName(name), Hash = BitConverter.ToString(sha.Hash) });
                    }
                }
            }
            var result = assets.ToArray(); info.Refresh();
            if (info.Length == length && info.LastWriteTimeUtc.Ticks == ticks)
                lock (assetCache) { if (assetCache.Count > 512) assetCache.Clear(); assetCache[info.FullName] = new CachedAssets { Length = length, Ticks = ticks, Assets = result }; }
            return result;
        }
        internal static List<MetadataIssue> Check(VehiclePackItem[] items, bool includeAssets, CancellationToken cancel)
        {
            var result = CheckMetadata(items); if (!includeAssets) return result;
            var names = new Dictionary<string, List<Tuple<int, string>>>(StringComparer.OrdinalIgnoreCase);
            for (int owner = 0; owner < items.Length; owner++)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    foreach (var asset in ReadAssets(items[owner].Project, cancel))
                    {
                        List<Tuple<int, string>> entries; if (!names.TryGetValue(asset.Name, out entries)) names[asset.Name] = entries = new List<Tuple<int, string>>();
                        entries.Add(Tuple.Create(owner, asset.Hash));
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (IOException ex) { var issue = Issue(items, new[] { owner }, "assets", Ui.Text("Файлы этого автомобиля не проверены: ", "This vehicle's files could not be checked: ") + ex.Message); issue.Info = true; result.Add(issue); }
                catch (InvalidDataException ex) { var issue = Issue(items, new[] { owner }, "assets", ex.Message); issue.Info = true; result.Add(issue); }
                catch (UnauthorizedAccessException ex) { var issue = Issue(items, new[] { owner }, "assets", ex.Message); issue.Info = true; result.Add(issue); }
            }
            foreach (var pair in names.Where(pair => pair.Value.Select(value => value.Item2).Distinct().Count() > 1))
                result.Add(Issue(items, pair.Value.Select(value => value.Item1), "stream/" + pair.Key, Ui.Text("Одинаковое имя файла, но разное содержимое. Эти файлы нельзя объединить под одним именем без перезаписи.", "The same file name has different contents. These files cannot share one output name without overwriting data.")));
            return result;
        }
        internal static VehiclePackItem[] Snapshot(IEnumerable<VehiclePackItem> items)
        {
            return items.Select(item => { var copy = new VehiclePackItem { Id = item.Id, Name = item.Name, Project = item.Project, SourceKey = item.SourceKey, OriginalMetaCaptured = item.OriginalMetaCaptured }; foreach (var pair in item.Meta) copy.Meta[pair.Key] = new XDocument(pair.Value); foreach (var pair in item.OriginalMeta) copy.OriginalMeta[pair.Key] = new XDocument(pair.Value); return copy; }).ToArray();
        }
    }
}
