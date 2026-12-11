using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Diagnostics;

#if BETA_CLIENT
[assembly: AssemblyMetadata("VehicleStudioChannel", "beta")]
#else
[assembly: AssemblyMetadata("VehicleStudioChannel", "stable")]
#endif

namespace SentinelViewer
{
    static class StudioChannel
    {
#if BETA_CLIENT
        internal const bool IsBeta = true;
        internal const string Id = "beta";
        internal const string AppName = "Egorika Vehicle Studio Beta";
        internal const string Repository = "Egorika-Studio/Egorika-Vehicle-Studio-Beta";
#else
        internal const bool IsBeta = false;
        internal const string Id = "stable";
        internal const string AppName = "Egorika Vehicle Studio";
        internal const string Repository = "Egorika-Studio/Egorika-Vehicle-Studio";
#endif
        static Version Version { get { return typeof(StudioChannel).Assembly.GetName().Version; } }
        internal static string DisplayVersion { get { return Version.ToString(3) + (IsBeta ? "beta" : ""); } }
        static string Metadata(string key)
        {
            var item=CustomAttributeData.GetCustomAttributes(typeof(StudioChannel).Assembly).FirstOrDefault(value=>value.AttributeType.FullName=="System.Reflection.AssemblyMetadataAttribute" && value.ConstructorArguments.Count==2 && (string)value.ConstructorArguments[0].Value==key);
            return item==null?null:(string)item.ConstructorArguments[1].Value;
        }
        internal static string ResourceVersion { get { return Metadata("VehicleStudioResources") ?? Version.ToString(3) + (IsBeta ? "b" + Version.Revision : ""); } }
        internal static bool AcceptsResources(string version) { return version==ResourceVersion || (Metadata("VehicleStudioCompatibleResources")??"").Split(';').Contains(version); }
        internal static string ReleaseTag { get { return "v" + Version.ToString(3) + (IsBeta ? "b"+Version.Revision : ""); } }
        internal static string DetailVersion { get { return DisplayVersion + (IsBeta ? " · " + Ui.Text("сборка ", "build ") + Version.Revision : ""); } }

        internal static void CheckFolder(string folder)
        {
            string marker = Path.Combine(folder, "runtime", "client-channel.txt");
            if (File.Exists(marker) && File.ReadAllText(marker).Trim() != Id) throw new InvalidDataException("This folder belongs to a different Vehicle Studio client. Use its separate installer.");
            string otherId = IsBeta ? "{5CE9BB33-9DE7-480D-9DA3-147BF8114533}" : "{48D76978-73A8-4F35-AC84-758AC3B6C24A}";
            string other = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + otherId + "_is1", "Inno Setup: App Path", null) as string;
            if (!String.IsNullOrEmpty(other) && String.Equals(Path.GetFullPath(other).TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The stable and beta clients must use separate folders.");
        }

        static readonly Dictionary<string,string> identities=new Dictionary<string,string>(StringComparer.Ordinal);
        internal static bool MatchesAssembly(string path)
        {
            path = Path.GetFullPath(path);
            // Hold the inspected file read-only through hashing and metadata inspection.
            // ReflectionOnlyLoad(byte[]) stalls on some systems. A short-lived helper
            // reads file metadata with a clean binding context and never runs the candidate.
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
            var name = AssemblyName.GetAssemblyName(path);
            if (name.Name != "EgorikaVehicleStudio" || IsBeta != (name.Version.Revision > 0)) return false;
            string hash;
            using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(file));
            lock(identities)
            {
                string identity;
                if(!identities.TryGetValue(hash,out identity))
                {
                    var start = new ProcessStartInfo(typeof(StudioChannel).Assembly.Location, "--inspect-studio-channel \"" + path + "\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var process = Process.Start(start))
                    {
                        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
                        if (!process.WaitForExit(15000)) { process.Kill(); throw new IOException("Update metadata inspection timed out; no update was installed."); }
                        identity = output.GetAwaiter().GetResult().Trim(); errors.GetAwaiter().GetResult();
                        if (process.ExitCode != 0 || (identity != "beta" && identity != "stable" && identity != "legacy"))
                            throw new InvalidDataException("Invalid update channel metadata.");
                    }
                    identities[hash]=identity;
                }
                return identity==Id || identity=="legacy" && !IsBeta;
            }
            }
        }
    }

    static class ChannelMetadataReader
    {
        internal static string Read(string path)
        {
            var assembly = Assembly.ReflectionOnlyLoadFrom(path);
            if (!String.Equals(Path.GetFullPath(assembly.Location), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update metadata came from a different file.");
            var attributes = CustomAttributeData.GetCustomAttributes(assembly).Where(item =>
                item.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" &&
                item.AttributeType.Assembly.GetName().Name == "mscorlib").Where(item =>
                item.ConstructorArguments.Count == 2 && (string)item.ConstructorArguments[0].Value == "VehicleStudioChannel").ToArray();
            if (attributes.Length > 1) throw new InvalidDataException("Duplicate update channel metadata.");
            return attributes.Length == 0 ? "legacy" : (string)attributes[0].ConstructorArguments[1].Value;
        }
    }
}
