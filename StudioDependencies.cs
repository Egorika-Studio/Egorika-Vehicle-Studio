using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

namespace SentinelViewer
{
    static class StudioDependencies
    {
        const string Library = "CodeWalker.Core.dll";
        const string Download = "https://files.gta5-mods.com/uploads/codewalker-gtav-interactive-3d-map/1cfcd8-CodeWalker30_dev46.zip";
        const string LibrarySha256 = "3D2BB91B35CF0D1888C12772A9AF25441ADEA3CCC8510A149FCF0D47C8E71CA8";
        internal static string RuntimeDirectory(string applicationDirectory)
        {
            string runtime = Path.Combine(applicationDirectory, "runtime");
            return File.Exists(Path.Combine(runtime, "SharpDX.dll")) ? runtime : applicationDirectory;
        }

        static string LibraryPath
        {
            get { return Path.Combine(RuntimeDirectory(AppDomain.CurrentDomain.BaseDirectory), Library); }
        }

        internal static void VerifyLibrary(string path)
        {
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(path))
            {
                string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (hash != LibrarySha256)
                    throw new InvalidDataException("CodeWalker SHA-256 verification failed: " + path);
            }
        }

        internal static void RegisterResolver()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                string directory = RuntimeDirectory(AppDomain.CurrentDomain.BaseDirectory);
                string name = new AssemblyName(args.Name).Name;
                if (name != "CodeWalker.Core" && name != "SharpDX" && name != "SharpDX.Mathematics" && name != "SharpDX.Direct3D11" && name != "SharpDX.DXGI") return null;
                string path = Path.Combine(directory, name + ".dll");
                if (!File.Exists(path)) return null;
                if (name == "CodeWalker.Core") VerifyLibrary(path);
                return Assembly.LoadFrom(path);
            };
        }

        internal static void PrepareForLaunch()
        {
            string application = AppDomain.CurrentDomain.BaseDirectory;
            StudioChannel.CheckFolder(application);
            if (File.Exists(LibraryPath) && HasSupportFiles(application)) { VerifyLibrary(LibraryPath); return; }
            using (var form = new System.Windows.Forms.Form())
            {
                form.Text = "Egorika Vehicle Studio";
                form.ClientSize = new System.Drawing.Size(320, 80);
                form.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
                form.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
                form.ControlBox = false;
                form.Controls.Add(new System.Windows.Forms.Label
                {
                    Text = Ui.Text("Подготовка файлов этой версии…", "Preparing files for this version…"),
                    AutoSize = true, Left = 12, Top = 14
                });
                form.Controls.Add(new System.Windows.Forms.ProgressBar
                {
                    Left = 12, Top = 40, Width = 296, Style = System.Windows.Forms.ProgressBarStyle.Marquee
                });
                Exception failure = null;
                form.Shown += async (sender, args) =>
                {
                    try { await System.Threading.Tasks.Task.Run(() => { if (!HasSupportFiles(application)) DownloadSupportFiles(application); EnsureCodeWalker(); }); }
                    catch (Exception ex) { failure = ex; }
                    finally { form.Close(); }
                };
                form.ShowDialog();
                if (failure != null) throw new InvalidOperationException(failure.Message, failure);
            }
        }

        internal static bool HasSupportFiles(string folder)
        {
            string stamp = Path.Combine(folder, "runtime", "support-version.txt");
            string channel = Path.Combine(folder, "runtime", "client-channel.txt");
            return new[] { "runtime/CodeWalker.Core.dll", "runtime/SharpDX.dll", "runtime/SharpDX.Mathematics.dll", "runtime/SharpDX.Direct3D11.dll", "runtime/SharpDX.DXGI.dll", "assets/fonts/SourceSans3-Regular.ttf", "assets/fonts/LICENSE-SourceSans3.md", "assets/ui-icons/3D.svg", "assets/shared/vehshare.ytd", "thumbnails/adder.png" }.All(name => File.Exists(Path.Combine(folder, name))) &&
                (File.Exists(channel) ? File.ReadAllText(channel).Trim() == StudioChannel.Id : !StudioChannel.IsBeta) &&
                (File.Exists(stamp) ? StudioChannel.AcceptsResources(File.ReadAllText(stamp).Trim()) : !StudioChannel.IsBeta);
        }

        static void DownloadSupportFiles(string application)
        {
            string scratch = Path.Combine(Path.GetTempPath(), "EgorikaVehicleSupport-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(scratch);
            try
            {
                string package = Path.Combine(scratch, "support.zip");
                StudioUpdate.DownloadVerified(StudioUpdate.SupportRelease(), package);
                InstallSupportFiles(package, application);
            }
            finally { Directory.Delete(scratch, true); }
        }

        internal static void InstallSupportFiles(string package, string application)
        {
            string scratch = Path.Combine(Path.GetTempPath(), "EgorikaVehicleSupport-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(scratch);
            try
            {
                using (var zip = ZipFile.OpenRead(package))
                {
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long size = 0;
                    if (zip.Entries.Count > 10000) throw new InvalidDataException("Unexpected support package file count.");
                    foreach (var entry in zip.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/');
                        if (name.StartsWith("/") || name.Contains(":") || name.Split('/').Any(part => part == "." || part == "..") || !names.Add(name) || (size += entry.Length) > 2L * 1024 * 1024 * 1024) throw new InvalidDataException("Invalid support package path or size.");
                        if (name != "EgorikaVehicleStudio.exe" && name != "START-HERE.md" && !name.StartsWith("runtime/", StringComparison.Ordinal) && !name.StartsWith("assets/", StringComparison.Ordinal) && !name.StartsWith("thumbnails/", StringComparison.Ordinal)) throw new InvalidDataException("Unexpected support package content.");
                    }
                    foreach (var entry in zip.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/');
                        if (name == "EgorikaVehicleStudio.exe" || name == "START-HERE.md" || name.EndsWith("/")) continue;
                        string file = Path.Combine(scratch, name); Directory.CreateDirectory(Path.GetDirectoryName(file)); entry.ExtractToFile(file);
                    }
                }
                if (!HasSupportFiles(scratch)) throw new InvalidDataException("The support package is incomplete.");
                VerifyLibrary(Path.Combine(scratch, "runtime", Library));
                foreach (string file in Directory.GetFiles(scratch, "*", SearchOption.AllDirectories))
                {
                    string relative = file.Substring(scratch.Length + 1);
                    if (String.Equals(relative.Replace('\\', '/'), "runtime/support-version.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    string destination = Path.Combine(application, relative); Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.Copy(file, destination, true);
                }
                // Commit the compatibility marker only after the complete resource set.
                string stamp = Path.Combine(application, "runtime", "support-version.txt"), temporary = stamp + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.WriteAllText(temporary, StudioChannel.ResourceVersion); ProjectStorage.Commit(temporary, stamp); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            finally { Directory.Delete(scratch, true); }
        }

        internal static void EnsureCodeWalker()
        {
            string target = LibraryPath;
            if (File.Exists(target)) { VerifyLibrary(target); return; }

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string pending = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var response = WebRequest.CreateHttp(Download).GetResponse())
                using (var source = response.GetResponseStream())
                using (var data = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    for (int count; (count = source.Read(buffer, 0, buffer.Length)) > 0;)
                    {
                        if (data.Length + count > 16 * 1024 * 1024)
                            throw new InvalidDataException("CodeWalker download exceeded the expected size.");
                        data.Write(buffer, 0, count);
                    }
                    data.Position = 0;
                    using (var archive = new ZipArchive(data, ZipArchiveMode.Read))
                    {
                        var entry = archive.Entries.Single(file => file.Name == Library);
                        if (entry.Length > 16 * 1024 * 1024) throw new InvalidDataException("Unexpected CodeWalker library size.");
                        using (var input = entry.Open())
                        using (var output = File.Create(pending))
                            input.CopyTo(output);
                    }
                }
                VerifyLibrary(pending);
                try { File.Move(pending, target); }
                catch (IOException) { if (!File.Exists(target)) throw; VerifyLibrary(target); }
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }
}
