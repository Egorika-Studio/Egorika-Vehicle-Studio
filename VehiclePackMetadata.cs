using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    static class VehiclePackMetadata
    {
        internal static XDocument Scope(XDocument document, string model, string kind, string handling = null, string layout = null)
        {
            var copy = new XDocument(document); string section = kind == "vehicles.meta" ? "InitDatas" : kind == "carvariations.meta" ? "variationData" : kind == "handling.meta" ? "HandlingData" : null;
            if (section != null)
            {
                var list = copy.Root.Element(section); string key = kind == "handling.meta" ? "handlingName" : "modelName", value = kind == "handling.meta" ? handling : model;
                if (list == null || !list.Elements("Item").Any(item => String.Equals((string)item.Element(key), value, StringComparison.OrdinalIgnoreCase))) return null;
                list.Elements("Item").Where(item => !String.Equals((string)item.Element(key), value, StringComparison.OrdinalIgnoreCase)).Remove();
                if (kind == "vehicles.meta" && copy.Root.Element("txdRelationships") != null)
                {
                    var relationships = copy.Root.Element("txdRelationships").Elements("Item").ToArray();
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { (string)list.Element("Item").Element("txdName") ?? model }; bool changed;
                    do { changed = false; foreach (var relation in relationships.Where(item => names.Contains((string)item.Element("child")))) if (names.Add((string)relation.Element("parent"))) changed = true; } while (changed);
                    foreach (var relation in relationships.Where(item => !names.Contains((string)item.Element("child")))) relation.Remove();
                }
            }
            if (kind == "vehiclelayouts.meta" && !String.IsNullOrEmpty(layout))
            {
                var definitions = copy.Root.Elements().SelectMany(container => container.Elements("Item")).Where(item => item.Element("Name") != null).ToArray();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { layout }; bool added;
                do
                {
                    added = false;
                    foreach (var item in definitions.Where(item => names.Contains((string)item.Element("Name"))))
                        foreach (string reference in item.Descendants().Where(node => !node.HasElements).Select(node => node.Value).Concat(item.Descendants().Attributes().Where(attr => attr.Name.LocalName == "ref").Select(attr => attr.Value)))
                            if (definitions.Any(other => String.Equals((string)other.Element("Name"), reference, StringComparison.OrdinalIgnoreCase)) && names.Add(reference)) added = true;
                } while (added);
                if (!definitions.Any(item => String.Equals((string)item.Element("Name"), layout, StringComparison.OrdinalIgnoreCase))) return null;
                foreach (var item in definitions.Where(item => !names.Contains((string)item.Element("Name")))) item.Remove();
            }
            return copy;
        }
    }

    sealed partial class GameTextures
    {
        internal Dictionary<string, XDocument> VehiclePackMeta(string model)
        {
            var result = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase); string handling = null, layout = null;
            foreach (string kind in new[] { "vehicles.meta", "handling.meta", "vehiclelayouts.meta" })
            {
                if (kind != "vehicles.meta" && !result.ContainsKey("vehicles.meta")) break;
                foreach (var entry in metadata.Where(entry => entry.Name.Equals(kind, StringComparison.OrdinalIgnoreCase)).OrderByDescending(entry => selectedModel != null && Pack(entry) == Pack(selectedModel)).ThenByDescending(Priority))
                {
                    string xml; if (!metaCache.TryGetValue(entry, out xml)) { var bytes = entry.File.ExtractFile(entry); xml = bytes == null ? null : System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'); if (xml != null) metaCache[entry] = xml; }
                    if (String.IsNullOrWhiteSpace(xml)) continue;
                    try
                    {
                        var report = IsInstalledGame ? MetadataImport.ParseGame(xml, entry.Path) : MetadataImport.Parse(xml, entry.Path);
                        var scoped = VehiclePackMetadata.Scope(report.Document, model, kind, handling, layout); if (scoped == null) continue;
                        RecordMetadataImport(report);
                        result[kind] = scoped;
                        if (kind == "vehicles.meta") { var item = scoped.Root.Element("InitDatas").Elements("Item").First(); handling = (string)item.Element("handlingId"); layout = (string)item.Element("layout"); }
                        break;
                    }
                    catch (System.Xml.XmlException) { }
                    catch (InvalidDataException ex) { var report = new MetadataImport.Result { Source = entry.Path }; report.Warnings.Add(ex.Message); RecordMetadataImport(report); }
                }
            }
            return result;
        }
        internal int ExportCommonVehicleTextures(string directory)
        {
            Directory.CreateDirectory(directory); int count = 0;
            foreach (var pair in entries.Where(pair => pair.Key.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase) && (pair.Key.StartsWith("vehshare", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("vehicles_", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("wheels_mods", StringComparison.OrdinalIgnoreCase)))) { WriteResource(pair.Value, directory); count++; }
            return count;
        }
        internal string[] ExportVehiclePackTextures(string model, string directory)
        {
            Directory.CreateDirectory(directory); var paths = new List<string>();
            foreach (string name in catalog.TextureDictionaries(model).SelectMany(name => new[] { name + ".ytd", name + "+hi.ytd" }))
            {
                if (name.StartsWith("vehshare", StringComparison.OrdinalIgnoreCase)) continue; var entry = Preferred(name, selectedModel); if (entry == null) continue;
                WriteResource(entry, directory); paths.Add(Path.Combine(directory, entry.Name));
            }
            return paths.ToArray();
        }
        internal string ExportReferencedPackTextures(IEnumerable<TextureBase> references, string model, string directory)
        {
            var found = references.Where(reference => !(reference is Texture)).GroupBy(reference => reference.NameHash).Select(group => group.First()).Select(reference => Find(reference.Name, reference.NameHash)).Where(texture => texture != null).GroupBy(texture => texture.NameHash).Select(group => group.First()).ToList();
            if (found.Count == 0) return null; var dictionary = new TextureDictionary(); dictionary.BuildFromTextureList(found); string path = Path.Combine(directory, "_egorika_" + model + "_textures.ytd"); File.WriteAllBytes(path, new YtdFile { TextureDict = dictionary }.Save()); return path;
        }
    }
    sealed partial class Vehicle
    {
        internal IEnumerable<TextureBase> ExternalTextureReferences()
        {
            foreach (var fragment in new[] { baseFragment, highFragment }.Where(fragment => fragment != null))
            {
                var drawables = new List<DrawableBase> { fragment.Drawable };
                if (fragment.DrawableArray != null) drawables.AddRange(fragment.DrawableArray.data_items);
                var physics = fragment.PhysicsLODGroup == null ? null : fragment.PhysicsLODGroup.PhysicsLOD1;
                if (physics != null && physics.Children != null) drawables.AddRange(physics.Children.data_items.Where(child => child != null).Select(child => child.Drawable1));
                foreach (var drawable in drawables.Where(drawable => drawable != null && drawable.ShaderGroup != null && drawable.ShaderGroup.Shaders != null))
                    foreach (var shader in drawable.ShaderGroup.Shaders.data_items.Where(shader => shader != null && shader.ParametersList != null && shader.ParametersList.Parameters != null))
                        foreach (var reference in shader.ParametersList.Parameters.Select(parameter => parameter.Data).OfType<TextureBase>().Where(reference => !(reference is Texture))) yield return reference;
            }
        }

        internal string SavePortableTextures(string path, string[] existing)
        {
            var found = new Dictionary<uint, Texture>();
            foreach (string input in existing.Where(input => File.Exists(input) && Path.GetFileName(input).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)))
            {
                var file = new YtdFile();
                try { file.Load(File.ReadAllBytes(input)); }
                catch (Exception ex)
                {
                    // This destination is a derived cache, not an original YTD.
                    // A previous interrupted write may have left it empty/broken.
                    bool cache = String.Equals(Path.GetFullPath(input), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
                    if (!cache || !(ex is ArgumentException || ex is InvalidDataException || ex is EndOfStreamException)) throw;
                    continue;
                }
                if (file.TextureDict != null && file.TextureDict.Textures != null) foreach (var texture in file.TextureDict.Textures.data_items) if (texture != null) found[texture.NameHash] = texture;
            }
            foreach (var reference in ExternalTextureReferences().GroupBy(reference => reference.NameHash).Select(group => group.First()))
            {
                Texture texture;
                if (!textures.TryGetValue(reference.NameHash, out texture)) texture = sourceTextures == null ? null : sourceTextures.Find(reference.Name, reference.NameHash);
                if (texture == null && gameTextures != null) texture = gameTextures.Find(reference.Name, reference.NameHash);
                if (texture == null) texture = SharedVehicleTextures.Find(reference.Name, reference.NameHash);
                if (texture != null) found[texture.NameHash] = texture;
            }
            if (found.Count == 0) return null;
            var dictionary = new TextureDictionary(); dictionary.BuildFromTextureList(found.Values.ToList());
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, new YtdFile { TextureDict = dictionary }.Save());
                var verify = new YtdFile(); verify.Load(File.ReadAllBytes(temporary));
                if (verify.TextureDict == null || verify.TextureDict.Textures == null || verify.TextureDict.Textures.data_items.Length != found.Count)
                    throw new InvalidDataException("The portable texture dictionary is incomplete; the previous cache was retained.");
                ProjectStorage.Commit(temporary, path);
                return path;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
