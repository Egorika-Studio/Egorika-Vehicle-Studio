using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using System.Windows.Media.Imaging;

namespace SentinelViewer
{
    // Cache keys always describe the current files, never just a model's name.
    static class ResourceStamp
    {
        internal static string File(string path)
        {
            var file = new FileInfo(path);
            return file.Length + ":" + file.LastWriteTimeUtc.Ticks + ":" + file.CreationTimeUtc.Ticks;
        }
        internal static string Hash(string value)
        {
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }
        internal static string CacheFile(string category, string identity)
        { return Path.Combine(StudioPaths.Root, "cache", "resources-v1", category + "-" + Hash(identity) + ".xml"); }
        internal static XElement Read(string path)
        {
            if (!System.IO.File.Exists(path) || new FileInfo(path).Length > 32 * 1024 * 1024) return null;
            using (var stream = System.IO.File.OpenRead(path)) return ProjectArchive.ReadXml(stream, 32 * 1024 * 1024);
        }
        internal static void Save(string path, XElement root)
        {
            string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)); root.Save(pending);
                ProjectStorage.Commit(pending, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { try { if (System.IO.File.Exists(pending)) System.IO.File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }

    sealed class LocalResourceIndex
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, LocalResourceIndex> indexes = new Dictionary<string, LocalResourceIndex>(StringComparer.OrdinalIgnoreCase);
        internal readonly string[] Files;
        internal readonly VehicleCatalog Catalog;
        readonly string identity, signature, cachePath, metadataSignature, modelSignature;
        sealed class Probe { internal string Stamp; internal bool Vehicle; }
        readonly Dictionary<string, Probe> probes = new Dictionary<string, Probe>(StringComparer.OrdinalIgnoreCase);
        string[] vehicles;
        internal static int CatalogBuilds, SkeletonReads;

        internal static LocalResourceIndex Get(string folder, SearchOption search = SearchOption.AllDirectories)
        {
            folder = Path.GetFullPath(folder);
            // Re-enumeration detects additions and removals, not only edits to known files.
            var files = Directory.EnumerateFiles(folder, "*", search).Where(path =>
                new[] { ".yft", ".ytd", ".meta" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)).ToArray();
            string identity = folder + "|" + search;
            string signature = ResourceStamp.Hash(String.Join("\n", files.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).Select(path => path + "|" + ResourceStamp.File(path))));
            lock (gate)
            {
                LocalResourceIndex cached;
                if (indexes.TryGetValue(identity, out cached) && cached.signature == signature) return cached;
                var result = new LocalResourceIndex(identity, signature, files);
                if (indexes.Count >= 8) indexes.Clear();
                indexes[identity] = result; return result;
            }
        }

        LocalResourceIndex(string identity, string signature, string[] files)
        {
            this.identity = identity; this.signature = signature; Files = files;
            metadataSignature = ResourceStamp.Hash(String.Join("\n", files.Where(path => path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).Select(path => path + "|" + ResourceStamp.File(path))));
            modelSignature = ResourceStamp.Hash(metadataSignature + String.Join("\n", files.Where(path => path.EndsWith(".yft", StringComparison.OrdinalIgnoreCase)).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).Select(path => path + "|" + ResourceStamp.File(path))));
            cachePath = ResourceStamp.CacheFile("pack", identity);
            try
            {
                var saved = ResourceStamp.Read(cachePath);
                if (saved != null && (string)saved.Attribute("identity") == identity && saved.Element("probes") != null)
                {
                    var known = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
                    foreach (var node in saved.Element("probes").Elements("file"))
                    {
                        string path = (string)node.Attribute("path"), stamp = (string)node.Attribute("stamp");
                        if (String.IsNullOrEmpty(path) || String.IsNullOrEmpty(stamp) || node.Attribute("vehicle") == null) throw new FormatException("Incomplete cached model probe.");
                        if (known.Contains(path)) probes[path] = new Probe { Stamp = stamp, Vehicle = (bool)node.Attribute("vehicle") };
                    }
                }
                if (saved != null && ((string)saved.Attribute("metadataSignature") == metadataSignature || (string)saved.Attribute("signature") == signature) && (string)saved.Attribute("identity") == identity)
                {
                    Catalog = VehicleCatalog.FromCache(saved.Element("catalog"));
                    var names = saved.Element("vehicles");
                    if (names != null && ((string)saved.Attribute("modelSignature") == modelSignature || (string)saved.Attribute("signature") == signature))
                    {
                        var known = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
                        vehicles = names.Elements("file").Select(e => (string)e).Where(known.Contains).ToArray();
                    }
                    return;
                }
            }
            catch (XmlException) { probes.Clear(); }
            catch (IOException) { probes.Clear(); }
            catch (UnauthorizedAccessException) { probes.Clear(); }
            catch (FormatException) { probes.Clear(); }
            catch (ArgumentException) { probes.Clear(); }
            catch (OverflowException) { probes.Clear(); }
            CatalogBuilds++; Catalog = VehicleCatalog.ReadFiles(files); Save();
        }

        internal string[] Vehicles()
        {
            lock (gate)
            {
                if (vehicles == null)
                {
                    bool retry = false;
                    vehicles = Files.Where(path => path.EndsWith(".yft", StringComparison.OrdinalIgnoreCase) && !path.EndsWith("_hi.yft", StringComparison.OrdinalIgnoreCase))
                        .Where(path =>
                        {
                            if (Catalog.Count > 0) return Catalog.Contains(Path.GetFileNameWithoutExtension(path));
                            string stamp = ResourceStamp.File(path); Probe probe;
                            if (probes.TryGetValue(path, out probe) && probe.Stamp == stamp) return probe.Vehicle;
                            bool vehicle = false;
                            try { SkeletonReads++; var file = new YftFile(); file.Load(System.IO.File.ReadAllBytes(path)); vehicle = VehicleCatalog.HasVehicleSkeleton(file); }
                            catch (IOException) { retry = true; return false; }
                            catch (Exception) { }
                            // Never cache a result if the source changed during its read.
                            if (ResourceStamp.File(path) == stamp) probes[path] = new Probe { Stamp = stamp, Vehicle = vehicle };
                            return vehicle;
                        }).ToArray();
                    if (retry) { var partial = vehicles; vehicles = null; Save(); return (string[])partial.Clone(); }
                    Save();
                }
                return (string[])vehicles.Clone();
            }
        }
        void Save()
        {
            // A cache is optional. Large packs still load normally without a disk snapshot.
            if (Files.Length > 100000) return;
            ResourceStamp.Save(cachePath, new XElement("pack", new XAttribute("identity", identity), new XAttribute("signature", signature), new XAttribute("metadataSignature", metadataSignature), new XAttribute("modelSignature", modelSignature), Catalog.ToCache(),
                new XElement("probes", probes.Select(pair => new XElement("file", new XAttribute("path", pair.Key), new XAttribute("stamp", pair.Value.Stamp), new XAttribute("vehicle", pair.Value.Vehicle)))),
                vehicles == null ? null : new XElement("vehicles", vehicles.Select(path => new XElement("file", path)))));
        }
    }

    static class LocalTextureCache
    {
        sealed class Record { internal string Stamp; internal TextureDictionary Dictionary; internal long Bytes, Used; }
        sealed class HashRecord { internal string Stamp; internal HashSet<uint> Hashes; }
        static readonly object gate = new object();
        static readonly Dictionary<string, Record> loaded = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, HashRecord> hashes = new Dictionary<string, HashRecord>(StringComparer.OrdinalIgnoreCase);
        static long clock, bytes;
        internal static int Reads;
        const long Budget = 192L * 1024 * 1024;

        internal static TextureDictionary Read(string path)
        {
            path = Path.GetFullPath(path); string stamp = ResourceStamp.File(path);
            lock (gate)
            {
                Record record;
                if (loaded.TryGetValue(path, out record) && record.Stamp == stamp) { record.Used = ++clock; return record.Dictionary; }
                var file = new YtdFile(); Reads++; file.Load(System.IO.File.ReadAllBytes(path));
                if (ResourceStamp.File(path) != stamp) throw new IOException("Texture dictionary changed while reading: " + path);
                if (record != null) { bytes -= record.Bytes; loaded.Remove(path); }
                // Include decoded resource overhead rather than retaining an unlimited file-count cache.
                long cost = Math.Max(new FileInfo(path).Length * 4, 1024 * 1024);
                if (file.TextureDict != null && file.TextureDict.Dict != null)
                    cost = Math.Max(cost, file.TextureDict.Dict.Values.Sum(texture => Math.Max(1L, Convert.ToInt64(typeof(Texture).GetProperty("Width").GetValue(texture, null))) * Math.Max(1L, Convert.ToInt64(typeof(Texture).GetProperty("Height").GetValue(texture, null))) * 4));
                while (loaded.Count > 0 && (bytes + cost > Budget || loaded.Count >= 48))
                { var oldest = loaded.OrderBy(p => p.Value.Used).First(); bytes -= oldest.Value.Bytes; loaded.Remove(oldest.Key); }
                if (cost <= Budget) { loaded[path] = new Record { Stamp = stamp, Dictionary = file.TextureDict, Bytes = cost, Used = ++clock }; bytes += cost; }
                SaveHashes(path, stamp, file.TextureDict);
                return file.TextureDict;
            }
        }
        internal static HashSet<uint> Hashes(string path)
        {
            path = Path.GetFullPath(path); string stamp = ResourceStamp.File(path);
            lock (gate)
            {
                HashRecord hashRecord;
                if (hashes.TryGetValue(path, out hashRecord) && hashRecord.Stamp == stamp) return new HashSet<uint>(hashRecord.Hashes);
                Record record;
                if (loaded.TryGetValue(path, out record) && record.Stamp == stamp)
                    return new HashSet<uint>(record.Dictionary == null || record.Dictionary.Dict == null ? Enumerable.Empty<uint>() : record.Dictionary.Dict.Keys);
                try
                {
                    var root = ResourceStamp.Read(ResourceStamp.CacheFile("ytd", path));
                    if (root != null && (string)root.Attribute("stamp") == stamp && (string)root.Attribute("path") == path)
                    {
                        var result = new HashSet<uint>(root.Elements("hash").Select(e => UInt32.Parse((string)e, CultureInfo.InvariantCulture)));
                        RememberHashes(path, stamp, result); return result;
                    }
                }
                catch (XmlException) { } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (FormatException) { } catch (OverflowException) { }
                var dict = Read(path); return new HashSet<uint>(dict == null || dict.Dict == null ? Enumerable.Empty<uint>() : dict.Dict.Keys);
            }
        }
        static void SaveHashes(string path, string stamp, TextureDictionary dict)
        {
            var result = new HashSet<uint>(dict == null || dict.Dict == null ? Enumerable.Empty<uint>() : dict.Dict.Keys);
            RememberHashes(path, stamp, result);
            ResourceStamp.Save(ResourceStamp.CacheFile("ytd", path), new XElement("ytd", new XAttribute("path", path), new XAttribute("stamp", stamp), result.Select(hash => new XElement("hash", hash))));
        }
        static void RememberHashes(string path, string stamp, HashSet<uint> result)
        { if (hashes.Count >= 512) hashes.Clear(); hashes[path] = new HashRecord { Stamp = stamp, Hashes = result }; }
    }

    sealed partial class Vehicle
    {
        string[] localTexturePaths = new string[0];
        readonly HashSet<uint> resolvedLocalHashes = new HashSet<uint>();
        static IEnumerable<DrawableBase> TextureDrawables(FragType fragment)
        {
            if (fragment == null) yield break;
            if (fragment.Drawable != null) yield return fragment.Drawable;
            if (fragment.DrawableArray != null) foreach (var drawable in fragment.DrawableArray.data_items) if (drawable != null) yield return drawable;
            var physics = fragment.PhysicsLODGroup == null ? null : fragment.PhysicsLODGroup.PhysicsLOD1;
            if (physics != null && physics.Children != null)
                foreach (var child in physics.Children.data_items) if (child != null && child.Drawable1 != null) yield return child.Drawable1;
        }
        void LoadLocalTextures(IEnumerable<string> paths, params FragType[] fragments)
        {
            localTexturePaths = paths as string[] ?? paths.ToArray();
            var needed = new HashSet<uint>();
            foreach (var drawable in fragments.SelectMany(TextureDrawables))
            {
                var group = drawable.ShaderGroup;
                if (group == null || group.Shaders == null) continue;
                foreach (var shader in group.Shaders.data_items)
                {
                    var parameters = shader == null || shader.ParametersList == null ? null : shader.ParametersList.Parameters;
                    if (parameters == null) continue;
                    foreach (var parameter in parameters)
                    {
                        var texture = parameter.Data as TextureBase;
                        if (texture != null) needed.Add(texture.NameHash);
                    }
                }
            }
            needed.ExceptWith(resolvedLocalHashes);
            var attempted = needed.ToArray();
            // Reverse traversal preserves the previous last-dictionary-wins order,
            // including unnamed shared dictionaries and differently named mod textures.
            foreach (string path in localTexturePaths.Reverse().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (needed.Count == 0) break;
                    var matches = LocalTextureCache.Hashes(path); matches.IntersectWith(needed);
                    if (matches.Count == 0) continue;
                    var dictionary = LocalTextureCache.Read(path);
                    if (dictionary == null || dictionary.Dict == null) continue;
                    foreach (uint hash in matches)
                    {
                        Texture texture;
                        if (!dictionary.Dict.TryGetValue(hash, out texture)) continue;
                        textures[hash] = texture; diagnosticTextureSources[hash] = Path.GetFullPath(path); needed.Remove(hash);
                    }
                }
                catch (Exception ex) { TextureErrors.Add(Path.GetFileName(path) + ": " + ex.Message); }
            }
            resolvedLocalHashes.UnionWith(attempted);
        }
        sealed class DecodedTexture { internal BitmapSource Image; internal bool Transparent; internal long Cost, Used; }
        static readonly object imageGate = new object();
        static readonly Dictionary<Texture, DecodedTexture> decodedTextures = new Dictionary<Texture, DecodedTexture>();
        static long imageBytes, imageClock;
        static DecodedTexture CachedTextureImage(Texture texture)
        {
            lock (imageGate)
            {
                DecodedTexture cached;
                if (decodedTextures.TryGetValue(texture, out cached)) { cached.Used = ++imageClock; return cached; }
                byte[] pixels = DDSIO.GetPixels(texture, 0); var bitmap = TextureBitmap(texture, pixels); bitmap.Freeze();
                cached = new DecodedTexture { Image = bitmap, Cost = pixels.LongLength, Used = ++imageClock };
                for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 255) { cached.Transparent = true; break; }
                const long budget = 128L * 1024 * 1024;
                while (decodedTextures.Count > 0 && (imageBytes + cached.Cost > budget || decodedTextures.Count >= 512))
                { var oldest = decodedTextures.OrderBy(p => p.Value.Used).First(); imageBytes -= oldest.Value.Cost; decodedTextures.Remove(oldest.Key); }
                if (cached.Cost <= budget) { decodedTextures[texture] = cached; imageBytes += cached.Cost; }
                return cached;
            }
        }
    }
}
