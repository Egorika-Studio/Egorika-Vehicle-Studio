using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    // Repairs a working copy only. Conflicting values are never guessed or discarded.
    static class MetadataImport
    {
        internal sealed class Result
        {
            internal XDocument Document;
            internal XDocument OriginalDocument;
            internal string OriginalText;
            internal string Source;
            internal string GameSource;
            internal readonly List<string> Corrections = new List<string>();
            internal readonly List<string> Warnings = new List<string>();
            internal readonly List<string> Infos = new List<string>();
            internal bool HasNotes { get { return Corrections.Count != 0 || Warnings.Count != 0 || Infos.Count != 0; } }
        }

        // Provenance is registered only while reading installed game archives (or restoring
        // a project which retained that origin), never inferred from a name or temp path.
        static readonly object gameSourcesLock = new object();
        static readonly Dictionary<string, string> gameSources = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly Queue<string> gameSourceOrder = new Queue<string>();
        static string GameSignature(XDocument document)
        {
            var copy = new XDocument(document);
            copy.DescendantNodes().OfType<XText>().Where(text => text.Parent != null && text.Parent.HasElements && String.IsNullOrWhiteSpace(text.Value) &&
                !text.Ancestors().Any(node => (string)node.Attribute(XNamespace.Xml + "space") == "preserve")).Remove();
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(copy.Root.ToString(SaveOptions.DisableFormatting))));
        }
        internal static void RegisterGameDocument(XDocument document, string source)
        {
            if (document == null || document.Root == null || String.IsNullOrEmpty(source)) return;
            string signature = GameSignature(document);
            lock (gameSourcesLock)
            {
                if (!gameSources.ContainsKey(signature))
                {
                    while (gameSourceOrder.Count >= 2048) gameSources.Remove(gameSourceOrder.Dequeue());
                    gameSourceOrder.Enqueue(signature);
                }
                gameSources[signature] = source;
            }
        }
        internal static Result ParseGame(string text, string source)
        {
            var document = Load(XmlReader.Create(new StringReader(text), Settings()));
            RegisterGameDocument(document, source);
            return Repair(document, source);
        }
        static string OriginalGameSource(XDocument document)
        {
            lock (gameSourcesLock) if (gameSources.Count == 0) return null;
            string signature = GameSignature(document), source;
            lock (gameSourcesLock) return gameSources.TryGetValue(signature, out source) ? source : null;
        }

        static XDocument Load(XmlReader reader)
        {
            using (reader) return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        }
        static XmlReaderSettings Settings() { return new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }; }

        internal static Result Read(string path)
        {
            XDocument document;
            try { document = Load(XmlReader.Create(path, Settings())); }
            catch (XmlException original)
            {
                byte[] bytes = File.ReadAllBytes(path);
                string text;
                try { text = DecodeStrict(bytes); }
                catch (ArgumentException ex) { throw new InvalidDataException(Ui.Text("Повреждена кодировка XML. Исходный файл не изменён: ", "The XML encoding is damaged. The source file was not changed: ") + path, ex); }
                return Recover(text, path, original);
            }
            return Repair(document, path);
        }

        static string DecodeStrict(byte[] bytes)
        {
            // Recovery must not turn invalid bytes into replacement characters and lose text.
            string header = Encoding.ASCII.GetString(bytes, 0, Math.Min(256, bytes.Length));
            var declaration = Regex.Match(header, "^\\s*<\\?xml\\s+[^?]*encoding\\s*=\\s*['\"]([^'\"]+)['\"]", RegexOptions.IgnoreCase);
            int page = declaration.Success ? Encoding.GetEncoding(declaration.Groups[1].Value).CodePage : Encoding.UTF8.CodePage;
            int offset = 0;
            if (bytes.Length >= 4 && bytes[0] == 255 && bytes[1] == 254 && bytes[2] == 0 && bytes[3] == 0) { page = 12000; offset = 4; }
            else if (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 254 && bytes[3] == 255) { page = 12001; offset = 4; }
            else if (bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191) { page = 65001; offset = 3; }
            else if (bytes.Length >= 2 && bytes[0] == 255 && bytes[1] == 254) { page = 1200; offset = 2; }
            else if (bytes.Length >= 2 && bytes[0] == 254 && bytes[1] == 255) { page = 1201; offset = 2; }
            else if (bytes.Length >= 4 && bytes[0] == 60 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0) page = 12000;
            else if (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 60) page = 12001;
            else if (bytes.Length >= 2 && bytes[0] == 60 && bytes[1] == 0) page = 1200;
            else if (bytes.Length >= 2 && bytes[0] == 0 && bytes[1] == 60) page = 1201;
            return Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes, offset, bytes.Length - offset);
        }

        internal static Result Parse(string text, string source)
        {
            try { return Repair(Load(XmlReader.Create(new StringReader(text), Settings())), source); }
            catch (XmlException original) { return Recover(text, source, original); }
        }

        static Result Recover(string text, string source, XmlException original)
        {
            // Comments, CDATA and processing instructions are opaque; their ampersands are legal.
            var parts = Regex.Split(text, @"(<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<\?[\s\S]*?\?>)");
            int count = 0;
            for (int i = 0; i < parts.Length; i += 2)
                parts[i] = Regex.Replace(parts[i], @"&(?!#\d+;|#x[0-9a-fA-F]+;|[A-Za-z_:][\w.:-]*;)", match => { count++; return "&amp;"; });
            if (count != 0)
            {
                try
                {
                    var result = Repair(Load(XmlReader.Create(new StringReader(String.Concat(parts)), Settings())), source);
                    result.OriginalText = text;
                    result.Corrections.Insert(0, Ui.Text("Экранирован символ &: ", "Escaped bare &: ") + count);
                    return result;
                }
                catch (XmlException) { }
            }
            throw new InvalidDataException(Ui.Text("XML повреждён; безопасно восстановить структуру не удалось. Исходный файл не изменён. ", "The XML is damaged and its structure cannot be safely recovered. The source file was not changed. ") +
                Ui.Text("Строка ", "Line ") + original.LineNumber + ", " + Ui.Text("позиция ", "position ") + original.LinePosition + ": " + original.Message, original);
        }

        internal static Result Repair(XDocument document, string source)
        {
            var result = new Result { Document = new XDocument(document), OriginalDocument = new XDocument(document), Source = source };
            var root = result.Document.Root;
            if (root == null) throw new InvalidDataException(Ui.Text("В meta отсутствует корневой элемент.", "The metadata has no root element."));
            string gameSource = OriginalGameSource(document);
            if (gameSource != null) { result.GameSource = gameSource; return result; }
            if (root.Name != "CVehicleModelInfoVariation" && root.Name != "CVehicleModelInfoVarGlobal")
            {
                result.Infos.Add(root.Name + Ui.Text(": проверен синтаксис XML. Проверка всех игровых значений этого типа meta не выполнялась; успешное чтение не подтверждает работу в игре или на сервере.", ": XML syntax was checked. Full game-value validation for this metadata type was not performed; successful reading does not confirm game or server compatibility.")); return result;
            }

            RepairSections(root, root.Name == "CVehicleModelInfoVariation" ? new[] { "variationData" } : new[] { "Kits", "Lights", "Sirens" }, result);
            foreach (var entry in root.Elements("variationData").Elements("Item"))
            {
                RepairSections(entry, new[] { "modelName", "colors", "kits", "windowsWithExposedEdges", "plateProbabilities", "lightSettings", "sirenSettings" }, result);
                foreach (var plates in entry.Elements("plateProbabilities")) RepairSections(plates, new[] { "Probabilities" }, result);
                foreach (var list in entry.Elements().Where(node => node.Name == "kits" || node.Name == "windowsWithExposedEdges")) DeduplicateReferences(list, result);
            }
            foreach (var kit in root.Elements("Kits").Elements("Item"))
            {
                RepairSections(kit, new[] { "kitName", "id", "kitType", "visibleMods", "linkMods", "statMods", "slotNames" }, result);
                foreach (var part in kit.Elements("visibleMods").Elements("Item"))
                {
                    RepairSections(part, new[] { "modelName", "modShopLabel", "type", "bone", "collisionBone", "linkedModels", "turnOffBones" }, result);
                }
            }
            foreach (var node in root.Descendants().ToArray())
            {
                bool byteId = node.Name == "lightSettings" || node.Name == "sirenSettings";
                bool kitId = node.Name == "id" && node.Parent != null && node.Parent.Parent != null && node.Parent.Parent.Name == "Kits";
                bool wheelValue = (node.Name == "rear" || node.Name == "rimRadius") && node.Ancestors("Wheels").Any();
                bool livery = node.Name == "Item" && node.Parent != null && node.Parent.Name == "liveries";
                if (!byteId && !kitId && !wheelValue && !livery) continue;
                bool boolean = livery || node.Name == "rear";
                string raw = (string)node.Attribute("value");
                if (raw == null && !node.HasElements && !node.HasAttributes && ValidValue(node.Value.Trim(), boolean, byteId, kitId))
                {
                    raw = node.Value.Trim(); node.Value = ""; node.SetAttributeValue("value", raw);
                    result.Corrections.Add(Path(node) + Ui.Text(": значение перенесено в атрибут value.", ": moved the value into the value attribute."));
                }
                if (raw == null) { result.Warnings.Add(Path(node) + Ui.Text(": отсутствует корректный атрибут value.", ": missing a valid value attribute.")); continue; }
                string value = raw.Trim();
                if (boolean && (value == "0" || value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase))) value = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
                if (!ValidValue(value, boolean, byteId, kitId)) { result.Warnings.Add(Path(node) + Ui.Text(": некорректное значение сохранено для ручного исправления: ", ": invalid value preserved for manual correction: ") + raw); continue; }
                if (value != raw) { node.SetAttributeValue("value", value); result.Corrections.Add(Path(node) + Ui.Text(": нормализована запись значения.", ": normalized the value notation.")); }
            }
            foreach (var list in root.Elements("variationData")) CheckIdentities(list, "modelName", result);
            foreach (var list in root.Elements("Kits")) CheckIdentities(list, "kitName", result);
            // Wheel categories are positional. Never merge/delete/reorder category Items.
            if (root.Elements("Wheels").Count() > 1) result.Warnings.Add("Wheels: " + Ui.Text("повтор раздела сохранён; категории зависят от порядка.", "repeated section preserved; category positions are significant."));
            var rows = root.Elements("variationData").Elements("Item").ToArray();
            string model = rows.Select(row => ((string)row.Element("modelName") ?? "").Trim()).FirstOrDefault(name => name.Length != 0);
            var data = new VehicleMetadata(model ?? "__import_check__", root.Name == "CVehicleModelInfoVariation" ? result.Document : null, null);
            foreach (var issue in MetadataConflicts.Check(data, root.Name == "CVehicleModelInfoVarGlobal" ? result.Document : null, null, null)
                .Where(issue => issue.Error && !issue.Light && issue.Location != "modelName"))
            {
                string warning = issue.Location + ": " + issue.Message;
                if (!result.Warnings.Contains(warning)) result.Warnings.Add(warning);
            }
            return result;
        }

        static bool ValidValue(string value, bool boolean, bool byteId, bool kitId)
        {
            bool flag; byte b; ushort id; double radius;
            if (boolean) return Boolean.TryParse(value, out flag) || value == "0" || value == "1";
            if (byteId) return Byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
            if (kitId) return UInt16.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
            return Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out radius) && !Double.IsInfinity(radius) && !Double.IsNaN(radius) && radius > 0;
        }
        static string Path(XElement node)
        {
            return String.Join("/", node.AncestorsAndSelf().Reverse().Select(item => item.Name.LocalName));
        }
        static bool Same(XElement a, XElement b)
        {
            var left = new XElement(a); var right = new XElement(b);
            foreach (var copy in new[] { left, right })
                copy.DescendantNodes().OfType<XText>().Where(text => String.IsNullOrWhiteSpace(text.Value) && text.Parent.HasElements).Remove();
            return XNode.DeepEquals(left, right);
        }
        static readonly HashSet<string> Lists = new HashSet<string>(new[] { "variationData", "Kits", "Lights", "Sirens", "colors", "kits", "windowsWithExposedEdges", "plateProbabilities", "Probabilities", "visibleMods", "linkMods", "statMods", "slotNames", "linkedModels", "turnOffBones" });
        static void RepairSections(XElement parent, string[] names, Result result)
        {
            foreach (string name in names)
            {
                var nodes = parent.Elements(name).ToArray(); if (nodes.Length < 2) continue;
                // Stock carcols can contain repeated empty optional bone/model lists.
                // They all mean "no references"; preserve them rather than report a repair.
                if ((name == "linkedModels" || name == "turnOffBones") && nodes.All(node =>
                    !node.HasAttributes && node.Nodes().All(content => content is XText && String.IsNullOrWhiteSpace(((XText)content).Value)))) continue;
                var first = nodes[0];
                foreach (var extra in nodes.Skip(1))
                {
                    if (Same(first, extra)) { extra.Remove(); result.Corrections.Add(Path(first) + Ui.Text(": удалён идентичный повтор раздела.", ": removed an identical repeated section.")); }
                    else if (Lists.Contains(name) && !first.HasAttributes && !extra.HasAttributes && !first.Nodes().OfType<XText>().Any(text => !String.IsNullOrWhiteSpace(text.Value)) && !extra.Nodes().OfType<XText>().Any(text => !String.IsNullOrWhiteSpace(text.Value)))
                    { first.Add(extra.Nodes().ToArray()); extra.Remove(); result.Corrections.Add(Path(first) + Ui.Text(": объединены повторные разделы; порядок записей сохранён.", ": merged repeated sections, preserving entry order.")); }
                    else result.Warnings.Add(Path(extra) + Ui.Text(": разные значения сохранены, требуется ручной выбор.", ": conflicting values preserved; manual selection is required."));
                }
            }
        }
        static void DeduplicateReferences(XElement list, Result result)
        {
            foreach (var group in list.Elements("Item").Where(node => !node.HasElements && !node.HasAttributes).GroupBy(node => node.Value.Trim(), StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
                foreach (var extra in group.Skip(1).ToArray()) { extra.Remove(); result.Corrections.Add(Path(list) + Ui.Text(": удалена повторная ссылка ", ": removed a repeated reference ") + group.Key); }
        }
        static void CheckIdentities(XElement list, string key, Result result)
        {
            foreach (var group in list.Elements("Item").Where(node => !String.IsNullOrWhiteSpace((string)node.Element(key))).GroupBy(node => ((string)node.Element(key)).Trim(), StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            {
                var first = group.First();
                foreach (var extra in group.Skip(1).ToArray())
                    if (Same(first, extra)) { extra.Remove(); result.Corrections.Add(group.Key + Ui.Text(": удалена идентичная запись.", ": removed an identical entry.")); }
                    else result.Warnings.Add(group.Key + Ui.Text(": повтор с другими настройками сохранён; используется первая запись. Проверьте перед экспортом всего файла.", ": a repeated entry with different settings was preserved; the first entry is selected. Review before exporting the entire file."));
            }
        }
    }

    sealed partial class GameTextures
    {
        readonly object metadataImportLock = new object();
        readonly List<MetadataImport.Result> metadataImportReports = new List<MetadataImport.Result>();
        readonly HashSet<string> metadataImportSeen = new HashSet<string>(StringComparer.Ordinal);
        internal void RecordMetadataImport(MetadataImport.Result report)
        {
            if (!report.HasNotes) return;
            string key = report.Source + "\n" + String.Join("\n", report.Corrections) + "\n" + String.Join("\n", report.Warnings) + "\n" + String.Join("\n", report.Infos);
            lock (metadataImportLock) if (metadataImportSeen.Add(key)) metadataImportReports.Add(report);
        }
        internal MetadataImport.Result[] TakeMetadataImportReports()
        {
            lock (metadataImportLock) { var reports = metadataImportReports.ToArray(); metadataImportReports.Clear(); return reports; }
        }
    }
}
