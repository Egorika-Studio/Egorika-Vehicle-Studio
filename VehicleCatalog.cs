using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed class VehicleInfo
    {
        public string Model, Class, Type, Make, Layout, WheelType;
        public int? Seats;
    }

    sealed class VehicleCatalog
    {
        readonly Dictionary<string, string> dictionaries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, VehicleInfo> details = new Dictionary<string, VehicleInfo>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> layoutSeats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int Count { get { return dictionaries.Count; } }

        public void Read(Stream input)
        {
            using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            {
                var root = XDocument.Load(reader).Root;
                if (root == null) return;
                var init = root.Element("InitDatas");
                if (init != null)
                    foreach (var item in init.Elements("Item"))
                    {
                        string name = ((string)item.Element("modelName") ?? "").Trim();
                        string txd = ((string)item.Element("txdName") ?? "").Trim();
                        if (name.Length > 0)
                        {
                            dictionaries[name] = txd.Length == 0 ? name : txd;
                            details[name] = new VehicleInfo { Model = name, Class = ((string)item.Element("vehicleClass") ?? "").Trim(),
                                Type = ((string)item.Element("type") ?? "").Trim(), Make = ((string)item.Element("vehicleMakeName") ?? "").Trim(),
                                Layout = ((string)item.Element("layout") ?? "").Trim(), WheelType = ((string)item.Element("wheelType") ?? "").Trim() };
                        }
                    }
                var relationships = root.Element("txdRelationships");
                if (relationships != null)
                    foreach (var item in relationships.Elements("Item"))
                    {
                        string child = ((string)item.Element("child") ?? "").Trim();
                        string parent = ((string)item.Element("parent") ?? "").Trim();
                        if (child.Length > 0 && parent.Length > 0) parents[child] = parent;
                    }
                var layouts = root.Element("VehicleLayoutInfos");
                if (layouts != null)
                    foreach (var item in layouts.Elements("Item"))
                    {
                        string name = ((string)item.Element("Name") ?? "").Trim();
                        var seats = item.Element("Seats");
                        if (name.Length > 0 && seats != null && seats.Elements("Item").Any())
                            layoutSeats[name] = seats.Elements("Item").Count();
                    }
            }
        }

        public VehicleInfo Info(string model, VehicleCatalog fallback = null)
        {
            VehicleInfo detail;
            if (!details.TryGetValue(model, out detail))
                return fallback == null ? new VehicleInfo { Model = model } : fallback.Info(model);
            int count;
            int? seats = layoutSeats.TryGetValue(detail.Layout, out count) ? (int?)count :
                fallback != null && fallback.layoutSeats.TryGetValue(detail.Layout, out count) ? (int?)count : null;
            return new VehicleInfo { Model = detail.Model, Class = detail.Class, Type = detail.Type, Make = detail.Make,
                Layout = detail.Layout, Seats = seats, WheelType = detail.WheelType };
        }

        public bool Contains(string model) { return dictionaries.ContainsKey(model); }

        public IEnumerable<string> TextureDictionaries(string model)
        {
            string txd;
            if (!dictionaries.TryGetValue(model, out txd)) txd = model;
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (string current = txd; current != null && seen.Add(current);)
            {
                names.Add(current);
                string parent;
                current = parents.TryGetValue(current, out parent) ? parent : null;
            }
            names.Reverse();
            if (seen.Add(model)) names.Add(model);
            return names;
        }

        public static VehicleCatalog FromFolder(string folder, SearchOption search)
        { return LocalResourceIndex.Get(folder, search).Catalog; }

        internal static VehicleCatalog ReadFiles(IEnumerable<string> files)
        {
            var result = new VehicleCatalog();
            foreach (var path in files.Where(file => Path.GetExtension(file).Equals(".meta", StringComparison.OrdinalIgnoreCase)).Where(file =>
                Path.GetFileName(file).IndexOf("vehicles", StringComparison.OrdinalIgnoreCase) >= 0 ||
                Path.GetFileName(file).Equals("gtxd.meta", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(file).IndexOf("layout", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                try { using (var stream = File.OpenRead(path)) result.Read(stream); }
                catch (XmlException) { }
            }
            return result;
        }

        internal XElement ToCache()
        {
            return new XElement("catalog", dictionaries.Select(p => new XElement("dictionary", new XAttribute("name", p.Key), p.Value)),
                parents.Select(p => new XElement("parent", new XAttribute("name", p.Key), p.Value)),
                layoutSeats.Select(p => new XElement("seats", new XAttribute("name", p.Key), p.Value)),
                details.Select(p => new XElement("detail", new XAttribute("name", p.Key), new XAttribute("class", p.Value.Class ?? ""),
                    new XAttribute("type", p.Value.Type ?? ""), new XAttribute("make", p.Value.Make ?? ""), new XAttribute("layout", p.Value.Layout ?? ""), new XAttribute("wheel", p.Value.WheelType ?? ""))));
        }
        internal static VehicleCatalog FromCache(XElement root)
        {
            if (root == null) throw new FormatException("Missing cached vehicle catalog.");
            var result = new VehicleCatalog();
            foreach (var e in root.Elements("dictionary")) result.dictionaries[(string)e.Attribute("name")] = (string)e;
            foreach (var e in root.Elements("parent")) result.parents[(string)e.Attribute("name")] = (string)e;
            foreach (var e in root.Elements("seats")) result.layoutSeats[(string)e.Attribute("name")] = Int32.Parse((string)e, System.Globalization.CultureInfo.InvariantCulture);
            foreach (var e in root.Elements("detail"))
            {
                if (new[] { "name", "class", "type", "make", "layout", "wheel" }.Any(attribute => e.Attribute(attribute) == null)) throw new FormatException("Incomplete cached vehicle details.");
                string name = (string)e.Attribute("name"); result.details[name] = new VehicleInfo { Model = name, Class = (string)e.Attribute("class"), Type = (string)e.Attribute("type"), Make = (string)e.Attribute("make"), Layout = (string)e.Attribute("layout"), WheelType = (string)e.Attribute("wheel") };
            }
            return result;
        }

        public static bool HasVehicleSkeleton(YftFile file)
        {
            var drawable = file == null || file.Fragment == null ? null : file.Fragment.Drawable;
            var skeleton = drawable == null ? null : drawable.Skeleton;
            return skeleton != null && skeleton.Bones != null && skeleton.Bones.Items != null &&
                skeleton.Bones.Items.Any(bone => bone != null && (String.Equals(bone.Name, "chassis", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(bone.Name, "bodyshell", StringComparison.OrdinalIgnoreCase)));
        }
    }
}
