using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        readonly Dictionary<string, string[]> wheelTextureFolders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        string[] WheelFolderTextures(string folder)
        {
            if (!Directory.Exists(folder)) return new string[0];
            string[] files;
            if (!wheelTextureFolders.TryGetValue(folder, out files))
                wheelTextureFolders[folder] = files = Directory.EnumerateFiles(folder, "*.ytd", SearchOption.AllDirectories).ToArray();
            return files;
        }
        string WheelTextureStamp(WheelRow row)
        {
            return String.Join("|", WheelFolderTextures(row.Folder).Where(File.Exists).Select(file => { var info = new FileInfo(file); return info.FullName + ":" + info.Length + ":" + info.LastWriteTimeUtc.Ticks; }));
        }
        string[] WheelTexturePaths(WheelRow row, string path, string name)
        {
            string directory = Path.GetDirectoryName(path);
            return bundledWheelAssets.Where(file => File.Exists(file) && Path.GetExtension(file).Equals(".ytd", StringComparison.OrdinalIgnoreCase))
                .Concat(WheelFolderTextures(row.Folder)).Concat(Directory.GetFiles(directory, "*.ytd"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(file => String.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase) || String.Equals(Path.GetFileNameWithoutExtension(file), name + "+hi", StringComparison.OrdinalIgnoreCase) ? 2 : String.Equals(Path.GetDirectoryName(file), directory, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(file => Path.GetFileNameWithoutExtension(file).EndsWith("+hi", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    sealed partial class GameTextures
    {
        internal static GameTextures OpenWheelShared(string folder)
        {
            var loadKeys = typeof(CodeWalker.GameFiles.GTA5Keys).GetMethod("LoadFromPath", new[] { typeof(string), typeof(bool), typeof(string) });
            if (loadKeys != null) loadKeys.Invoke(null, new object[] { folder, false, null });
            else typeof(CodeWalker.GameFiles.GTA5Keys).GetMethod("LoadFromPath", new[] { typeof(string), typeof(string) }).Invoke(null, new object[] { folder, null });
            var source = OpenRpf(Path.Combine(folder, "x64e.rpf"));
            string updatePath = Path.Combine(folder, "update", "update.rpf");
            if (File.Exists(updatePath))
            {
                var update = new CodeWalker.GameFiles.RpfFile(updatePath, @"update\update.rpf"); update.ScanStructure(message => { }, error => { });
                source.Index(Flatten(update).SelectMany(archive => archive.AllEntries.OfType<CodeWalker.GameFiles.RpfFileEntry>()).Where(entry => entry.Name.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase)));
            }
            return source;
        }
    }
}
