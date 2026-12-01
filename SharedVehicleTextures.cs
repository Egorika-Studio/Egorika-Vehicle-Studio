using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    static class SharedVehicleTextures
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, TextureDictionary> loaded = new Dictionary<string, TextureDictionary>(StringComparer.OrdinalIgnoreCase);
        static string[] paths;
        static string[] Paths()
        {
            if (paths == null) { string folder = Path.Combine(StudioPaths.Root, "assets", "shared"); paths = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.ytd").OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray() : new string[0]; }
            return paths;
        }
        static TextureDictionary Read(string path)
        {
            TextureDictionary result;
            if (!loaded.TryGetValue(path, out result)) { var file = new YtdFile(); file.Load(File.ReadAllBytes(path)); loaded[path] = result = file.TextureDict; }
            return result;
        }
        internal static IEnumerable<TextureDictionary> Dictionaries()
        {
            lock (gate)
            {
                return Paths().Where(path => Path.GetFileName(path).StartsWith("vehshare", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).StartsWith("wheels_mods", StringComparison.OrdinalIgnoreCase)).Select(Read).Where(dictionary => dictionary != null).ToArray();
            }
        }
        internal static Texture Find(string name, uint hash)
        {
            if (String.IsNullOrEmpty(name) || name.StartsWith("script_rt_", StringComparison.OrdinalIgnoreCase)) return null;
            lock (gate)
            {
                string prefix = name.Split('_')[0];
                var candidates = Paths().Where(path => Path.GetFileName(path).StartsWith("vehicles_" + prefix + "_", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => Path.GetFileName(path).Equals("vehicles_" + prefix + "_interior.ytd", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
                string stem = name;
                do { foreach (string path in Paths().Where(path => Path.GetFileNameWithoutExtension(path).Equals(stem, StringComparison.OrdinalIgnoreCase))) candidates.Add(path); int separator = stem.LastIndexOf('_'); if (separator < 0) break; stem = stem.Substring(0, separator); } while (stem.Length > 0);
                foreach (string path in candidates.Distinct(StringComparer.OrdinalIgnoreCase)) { var dictionary = Read(path); Texture texture; if (dictionary != null && dictionary.Dict != null && dictionary.Dict.TryGetValue(hash, out texture)) return texture; }
                return null;
            }
        }
    }
}
