using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed class VehicleMetadata
    {
        internal readonly string Model;
        internal XDocument Variations;
        internal XDocument OriginalVariations;
        internal XElement Lights;
        internal Action<bool> Changed;
        internal readonly HashSet<int> ReservedLightIds = new HashSet<int>();
        internal XElement Variation { get { return Variations.Root.Element("variationData").Elements("Item").First(item => String.Equals((string)item.Element("modelName"), Model, StringComparison.OrdinalIgnoreCase)); } }
        internal int LightId { get { int id; return Int32.TryParse((string)Variation.Element("lightSettings").Attribute("value"), out id) ? id : 0; } }
        internal XElement Light { get { return Lights.Elements("Item").FirstOrDefault(item => Id(item) == LightId); } }
        internal int References { get { return Variations.Root.Element("variationData").Elements("Item").Count(item => { int value; return Int32.TryParse((string)(item.Element("lightSettings") == null ? null : item.Element("lightSettings").Attribute("value")), out value) && value == LightId; }); } }

        internal static XDocument Read(string path)
        {
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) return XDocument.Load(reader);
        }

        internal VehicleMetadata(string model, XDocument variations, XElement lights)
        {
            Model = model;
            OriginalVariations = variations == null ? null : new XDocument(variations);
            Variations = variations == null ? new XDocument(new XElement("CVehicleModelInfoVariation", new XElement("variationData"))) : new XDocument(variations);
            if (Variations.Root == null || Variations.Root.Name != "CVehicleModelInfoVariation") throw new InvalidDataException("Expected CVehicleModelInfoVariation.");
            if (Variations.Root.Element("variationData") == null) Variations.Root.Add(new XElement("variationData"));
            var data = Variations.Root.Element("variationData");
            if (!data.Elements("Item").Any(item => String.Equals(((string)item.Element("modelName") ?? "").Trim(), model, StringComparison.OrdinalIgnoreCase)))
                data.Add(new XElement("Item", new XElement("modelName", model), new XElement("colors"), new XElement("kits"), new XElement("windowsWithExposedEdges"), new XElement("plateProbabilities", new XElement("Probabilities")), Value("lightSettings", 0), Value("sirenSettings", 0)));
            foreach (var entry in data.Elements("Item").Where(item => String.Equals(((string)item.Element("modelName") ?? "").Trim(), model, StringComparison.OrdinalIgnoreCase))) entry.Element("modelName").Value = model;
            if (Variation.Element("lightSettings") == null) Variation.Add(Value("lightSettings", 0));
            if (Variation.Element("sirenSettings") == null) Variation.Add(Value("sirenSettings", 0));
            Lights = lights == null ? new XElement("Lights") : new XElement(lights);
        }

        internal static XElement Value(string name, object value) { return new XElement(name, new XAttribute("value", Convert.ToString(value, CultureInfo.InvariantCulture))); }
        internal static int Id(XElement item) { int value; return Int32.TryParse((string)(item.Element("id") == null ? null : item.Element("id").Attribute("value")), out value) ? value : -1; }
        internal XDocument VariationExport(bool entire) { return entire ? new XDocument(Variations) : new XDocument(new XElement("CVehicleModelInfoVariation", new XElement("variationData", new XElement(Variation)))); }
        internal XDocument LightExport(bool entire) { return new XDocument(new XElement("CVehicleModelInfoVarGlobal", entire ? new XElement(Lights) : new XElement("Lights", Light == null ? null : new XElement(Light)))); }

        internal void SetCombinationColor(XElement combination, int channel, string value)
        {
            byte parsed; if (channel < 0 || channel >= 6 || !Byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed)) throw new ArgumentException("Color ID must be between 0 and 255.");
            var indices = combination.Element("indices");
            var tokens = indices == null ? new List<string>() : indices.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).ToList();
            while (tokens.Count < 6) tokens.Add("0"); tokens[channel] = parsed.ToString(CultureInfo.InvariantCulture);
            if (indices == null) { indices = new XElement("indices", new XAttribute("content", "char_array")); combination.AddFirst(indices); }
            indices.Value = String.Join(" ", tokens); if (Changed != null) Changed(false);
        }

        internal void SetCombinationLivery(XElement combination, int index, bool enabled)
        {
            var list = combination.Element("liveries");
            if (list == null || index < 0 || index >= list.Elements("Item").Count()) throw new ArgumentOutOfRangeException("index");
            list.Elements("Item").ElementAt(index).SetAttributeValue("value", enabled ? "true" : "false"); if (Changed != null) Changed(false);
        }

        internal void UpdateKitReference(string oldName, string newName)
        {
            if (String.IsNullOrWhiteSpace(newName)) return;
            var kits = Variation.Element("kits"); if (kits == null) { kits = new XElement("kits"); Variation.Add(kits); }
            var match = kits.Elements("Item").FirstOrDefault(item => String.Equals(item.Value.Trim(), oldName, StringComparison.OrdinalIgnoreCase));
            if (match == null) match = kits.Elements("Item").FirstOrDefault(item => item.Value.Trim().EndsWith("_" + Model + "_modkit", StringComparison.OrdinalIgnoreCase));
            if (match != null) { if (match.Value == newName) return; match.Value = newName; }
            else if (!kits.Elements("Item").Any(item => String.Equals(item.Value.Trim(), newName, StringComparison.OrdinalIgnoreCase))) kits.Add(new XElement("Item", newName));
            else return;
            if (Changed != null) Changed(true);
        }

        internal sealed class Field
        {
            internal VehicleMetadata Owner;
            internal XObject Target;
            internal XElement Node;
            internal bool IsLight;
            public string Path { get; internal set; }
            public string Description { get { return IsLight ? MetadataHelp.Light(Path) : MetadataHelp.Variation(Path); } }
            public string Value { get { var attribute = Target as XAttribute; return attribute == null ? ((XElement)Target).Value : attribute.Value; } set { Owner.Edit(this, value); } }
            public bool ReadOnly { get { return !IsLight && Node.Name == "modelName"; } }
        }

        internal List<Field> Fields(bool light, string section)
        {
            var result = new List<Field>(); var root = light ? Light : Variation; if (root == null) return result;
            Action<XElement, string> walk = null;
            walk = (node, path) =>
            {
                foreach (var attr in node.Attributes().Where(attr => attr.Name != "content")) result.Add(new Field { Owner = this, Target = attr, Node = node, IsLight = light, Path = path + "/@" + attr.Name });
                if (!node.HasElements && !node.Attributes().Any(attr => attr.Name != "content")) result.Add(new Field { Owner = this, Target = node, Node = node, IsLight = light, Path = path });
                foreach (var child in node.Elements())
                {
                    string suffix = child.Name == "Item" ? "[" + (child.ElementsBeforeSelf("Item").Count() + 1) + "]" : "";
                    walk(child, path + "/" + child.Name + suffix);
                }
            };
            foreach (var child in root.Elements().Where(item => String.IsNullOrEmpty(section) || section == "All" || item.Name.LocalName == section)) walk(child, child.Name.LocalName);
            return result;
        }

        void Edit(Field field, string input)
        {
            string value = (input ?? "").Trim(); var name = field.Node.Name.LocalName;
            if (field.ReadOnly) throw new ArgumentException("The model name follows the imported vehicle.");
            bool id = (!field.IsLight && (name == "lightSettings" || name == "sirenSettings")) || (field.IsLight && name == "id");
            if (id)
            {
                byte parsed; if (!Byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed)) throw new ArgumentException("ID must be between 0 and 255.");
                value = parsed.ToString(CultureInfo.InvariantCulture);
                if (field.IsLight && parsed != LightId)
                {
                    if (References > 1) throw new ArgumentException("Duplicate this shared setting for the vehicle before changing its ID.");
                    if (Lights.Elements("Item").Any(item => Id(item) == parsed)) throw new ArgumentException("This light ID already exists.");
                }
            }
            if (field.IsLight && field.Target is XAttribute && !id)
            {
                var attribute = (XAttribute)field.Target;
                if (attribute.Name == "value")
                {
                    if (name == "color") { uint color; if (!TryLightColor(value, out color)) throw new ArgumentException("Enter an RGB/ARGB color, e.g. 0xFFFFFFFF."); value = "0x" + color.ToString("X8"); }
                    else if (name == "numCoronas" || name == "distBetweenCoronas" || name == "distBetweenCoronas_far") { byte number; if (!Byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)) throw new ArgumentException("This corona value must be a whole number from 0 to 255."); value = number.ToString(CultureInfo.InvariantCulture); }
                    else if (name == "mirrorTexture" || name == "emmissiveBoost" || name == "pullCoronaIn") { bool flag; if (!Boolean.TryParse(value, out flag)) throw new ArgumentException("Enter true or false."); value = flag ? "true" : "false"; }
                    else
                    {
                        double number; if (!Double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) || Double.IsNaN(number) || Double.IsInfinity(number) || Math.Abs(number) > 100000) throw new ArgumentException("Enter a finite numeric value.");
                        if ((name.Contains("intensity") || name.Contains("size") || name.StartsWith("falloff")) && number < 0) throw new ArgumentException("This value cannot be negative.");
                        if ((name == "innerConeAngle" || name == "outerConeAngle") && (number < 0 || number >= 180)) throw new ArgumentException("Cone angles must be between 0 and 179 degrees.");
                        value = number.ToString("0.######", CultureInfo.InvariantCulture);
                    }
                }
            }
            if (!field.IsLight && name == "indices")
            {
                byte number; var values = value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (values.Length == 0 || values.Any(item => !Byte.TryParse(item, out number))) throw new ArgumentException("Color indices must be bytes between 0 and 255.");
                value = String.Join(" ", values);
            }
            if (!field.IsLight && name == "Name" && field.Node.Parent != null && field.Node.Parent.Parent != null && field.Node.Parent.Parent.Name == "Probabilities")
            {
                if (field.Node.Parent.ElementsBeforeSelf("Item").Concat(field.Node.Parent.ElementsAfterSelf("Item")).Any(row => String.Equals(((string)row.Element("Name") ?? "").Trim(), value, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("This plate type already exists. Edit its weight instead.");
            }
            if (!field.IsLight && name == "Value" && field.Node.Ancestors("plateProbabilities").Any()) { uint weight; if (!UInt32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out weight)) throw new ArgumentException("Plate weight must be a non-negative whole number."); }
            if (!field.IsLight && name == "Item" && field.Node.Parent != null && (field.Node.Parent.Name == "kits" || field.Node.Parent.Name == "windowsWithExposedEdges"))
                if (field.Node.ElementsBeforeSelf("Item").Concat(field.Node.ElementsAfterSelf("Item")).Any(row => String.Equals(row.Value.Trim(), value, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("This entry already exists.");
            bool oldFlag;
            if (!field.IsLight && Boolean.TryParse(field.Value, out oldFlag)) { bool flag; if (!Boolean.TryParse(value, out flag)) throw new ArgumentException("Enter true or false."); value = flag ? "true" : "false"; }
            if (field.Value == value) return;
            var attrTarget = field.Target as XAttribute; if (attrTarget == null) ((XElement)field.Target).Value = value; else attrTarget.Value = value;
            if (field.IsLight && name == "id") Variation.Element("lightSettings").SetAttributeValue("value", value);
            if (Changed != null) Changed(id);
        }

        internal void AddVariationRow(string section)
        {
            XElement parent = Variation.Element(section); if (parent == null) { parent = new XElement(section); Variation.Add(parent); }
            if (section == "colors") parent.Add(new XElement("Item", new XElement("indices", new XAttribute("content", "char_array"), "0 0 0 0 0 0"), new XElement("liveries")));
            else if (section == "plateProbabilities")
            {
                if (parent.Element("Probabilities") == null) parent.Add(new XElement("Probabilities"));
                var list = parent.Element("Probabilities");
                string next = new[] { "Standard White", "White Plate 2", "Blue Plate", "Yellow Plate" }.FirstOrDefault(name => !list.Elements("Item").Any(row => String.Equals((string)row.Element("Name"), name, StringComparison.OrdinalIgnoreCase)));
                if (next == null) throw new InvalidOperationException("All suggested plate types are already listed. Edit an existing row.");
                list.Add(new XElement("Item", new XElement("Name", next), Value("Value", list.HasElements ? 0 : 100)));
            }
            else
            {
                string value = section == "kits" ? "0_default_modkit" : "";
                if (section == "kits" && parent.Elements("Item").Any(item => item.Value == value)) value = "new_modkit";
                if (parent.Elements("Item").Any(item => String.Equals(item.Value, value, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Complete the existing entry before adding another one.");
                parent.Add(new XElement("Item", value));
            }
            if (Changed != null) Changed(true);
        }

        internal static bool TryLightColor(string raw, out uint color)
        {
            raw = (raw ?? "").Trim();
            if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return UInt32.TryParse(raw.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out color);
            return UInt32.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out color) || UInt32.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out color);
        }

        internal void RemoveRow(Field field)
        {
            var item = field.Node.AncestorsAndSelf("Item").FirstOrDefault(node => node != Variation && node != Light);
            if (item == null) throw new InvalidOperationException("Select a row inside an Item list.");
            item.Remove(); if (Changed != null) Changed(true);
        }

        internal void AddListItem(Field field)
        {
            if (field == null || field.IsLight) throw new InvalidOperationException("Select a list field first.");
            if (field.Node.AncestorsAndSelf().Any(node => node.Name == "plateProbabilities" || node.Name == "kits" || node.Name == "windowsWithExposedEdges")) throw new InvalidOperationException("Duplicate entries are not allowed in this list. Add a different entry instead.");
            if (field.Node.Name == "liveries") field.Node.Add(Value("Item", false));
            else
            {
                var item = field.Node.AncestorsAndSelf("Item").FirstOrDefault(node => node != Variation);
                if (item == null) throw new InvalidOperationException("Select a field inside an Item list.");
                item.AddAfterSelf(new XElement(item));
            }
            if (Changed != null) Changed(true);
        }

        int FreeId()
        {
            var used = new HashSet<int>(Lights.Elements("Item").Select(Id));
            used.UnionWith(ReservedLightIds);
            foreach (var item in Variations.Root.Element("variationData").Elements("Item")) { int id; if (Int32.TryParse((string)(item.Element("lightSettings") == null ? null : item.Element("lightSettings").Attribute("value")), out id)) used.Add(id); }
            for (int i = 0; i < 256; i++) if (!used.Contains(i)) return i;
            throw new InvalidOperationException("All 256 standard light IDs are occupied in the loaded game/files. A separate setting cannot be allocated.");
        }

        internal void CreateLight(bool copy)
        {
            int id = copy || Light != null ? FreeId() : LightId;
            var entry = copy && Light != null ? new XElement(Light) : DefaultLight(id);
            entry.Element("id").SetAttributeValue("value", id); Lights.Add(entry); Variation.Element("lightSettings").SetAttributeValue("value", id);
            if (Changed != null) Changed(true);
        }

        internal static XElement DefaultLight(int id)
        {
            var result = new XElement("Item", Value("id", id));
            foreach (string name in new[] { "indicator", "tailLight", "headLight", "reversingLight" })
            {
                string color = name == "indicator" ? "0xFFFF7300" : name == "headLight" || name == "reversingLight" ? "0xFFFFFFFF" : "0xFFFF0000";
                result.Add(new XElement(name, Value("intensity", name == "headLight" ? 3 : 0.5), Value("falloffMax", name == "headLight" ? 20 : 5), Value("falloffExponent", 8), Value("innerConeAngle", 20), Value("outerConeAngle", 60), Value("emmissiveBoost", false), Value("color", color), new XElement("textureName"), Value("mirrorTexture", false)));
                foreach (string corona in name == "indicator" ? new[] { "frontIndicatorCorona", "rearIndicatorCorona" } : name == "tailLight" ? new[] { "tailLightCorona", "tailLightMiddleCorona" } : new[] { name + "Corona" })
                    result.Add(new XElement(corona, Value("size", 1.5), Value("size_far", 3), Value("intensity", 1), Value("intensity_far", 1), Value("color", color), Value("numCoronas", 1), Value("distBetweenCoronas", 0), Value("distBetweenCoronas_far", 0), Value("xRotation", 0), Value("yRotation", 0), Value("zRotation", 0), Value("zBias", 0.1), Value("pullCoronaIn", false)));
            }
            return result;
        }
    }
}
