using System;
using System.IO;

namespace SentinelViewer
{
    static class StudioPaths
    {
        internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        internal static readonly string Thumbnails = Path.Combine(Root, "thumbnails");
        static readonly string LegacyRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SentinelViewer");

        internal static string Setting(string name)
        {
            string path = Path.Combine(Root, "settings", name);
            ImportLegacy(Path.Combine(LegacyRoot, name), path);
            if (name == "gta-folder.txt") RestoreGameFolder(path);
            return path;
        }

        internal static string GameFolderBackup
        {
            get
            {
                bool check = Array.Exists(Environment.GetCommandLineArgs(), arg => arg.StartsWith("--check", StringComparison.Ordinal));
                return Path.Combine(check ? Path.Combine(Root, "settings", "test-profile") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Egorika", "VehicleStudio", StudioChannel.Id), "gta-folder.txt");
            }
        }
        static string ReadFolder(string path)
        {
            if (!File.Exists(path)) return null;
            string value = File.ReadAllText(path).Trim();
            return File.Exists(Path.Combine(value, "GTA5.exe")) ? value : null;
        }
        static void WriteSetting(string path, string value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)); string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(pending, value); ProjectStorage.Commit(pending, path); }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
        static void RestoreGameFolder(string local)
        {
            try
            {
                string saved = ReadFolder(GameFolderBackup), current = ReadFolder(local);
                if (saved != null && (current == null || File.GetLastWriteTimeUtc(GameFolderBackup) > File.GetLastWriteTimeUtc(local))) { if (saved != current) WriteSetting(local, saved); }
                else if (current != null && saved != current) WriteSetting(GameFolderBackup, current);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        internal static void SaveGameFolder(string folder)
        {
            if (!File.Exists(Path.Combine(folder, "GTA5.exe"))) throw new IOException("GTA5.exe was not found in the selected folder.");
            WriteSetting(Path.Combine(Root, "settings", "gta-folder.txt"), folder);
            WriteSetting(GameFolderBackup, folder);
        }

        internal static string ModThumbnail(string filename)
        {
            string path = Path.Combine(Thumbnails, "mods", filename);
            ImportLegacy(Path.Combine(LegacyRoot, "thumbnails", filename), path);
            return path;
        }

        static void ImportLegacy(string source, string path)
        {
            if (StudioChannel.IsBeta) return;
            if (File.Exists(path) || !File.Exists(source)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(source, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
