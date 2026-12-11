using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace SentinelViewer
{
    static class TutorialResources
    {
        internal const string Sha256 = "873AE536CAB3526F6360A0B54B3CE2445B1F99D743CB5AC0A26ED8E203A16743";
        internal const long Size = 47128064;
        internal static string ArchivePath { get { return Path.Combine(StudioPaths.Root, "assets", "tutorial", "comet6.rpf"); } }
        internal sealed class Package { internal StudioUpdate.Release Release; internal bool Zip; }
        static readonly object gate = new object();
        static Task pending;
        internal static bool Valid(string path)
        {
            try
            {
                using (var file = File.OpenRead(path))
                using (var sha = SHA256.Create())
                    return file.Length == Size && String.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""), Sha256, StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        internal static Task EnsureAsync()
        {
            lock (gate)
            {
                if (pending == null || pending.IsCompleted)
                {
                    pending = Task.Run(() => Ensure(ArchivePath, () =>
                    {
                        if (Environment.GetCommandLineArgs().Any(arg => arg.StartsWith("--check", StringComparison.Ordinal)))
                            throw new IOException("Tutorial network recovery is disabled in offline checks.");
                        return StudioUpdate.TutorialRelease();
                    }, (release, target) => ReliableDownload.Copy(release.Download, target, release.Size, release.Hash,
                        StudioChannel.IsBeta ? (Func<Uri, long, System.Net.WebResponse>)BetaAccess.OpenDownload : ReliableDownload.OpenPublic,
                        null, CancellationToken.None)));
                    pending.ContinueWith(task => System.Diagnostics.Trace.TraceWarning("Tutorial resources: " + task.Exception.GetBaseException().Message),
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                }
                return pending;
            }
        }
        internal static void Warm()
        {
            EnsureAsync();
        }
        internal static void Ensure(string target, Func<Package> resolve, Action<StudioUpdate.Release, string> download)
        {
            if (Valid(target)) return;
            var package = resolve();
            if (package == null || package.Release == null || package.Release.Size <= 0 || package.Release.Size > 512L * 1024 * 1024)
                throw new InvalidDataException("Invalid tutorial resource package.");
            if (!package.Zip && (package.Release.Size != Size || !String.Equals(package.Release.Hash, Sha256, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unexpected tutorial identity.");
            string directory = Path.GetDirectoryName(target); Directory.CreateDirectory(directory);
            string transfer = Path.Combine(directory, "comet6-download" + (package.Zip ? ".zip" : ".rpf"));
            string prepared = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                download(package.Release, transfer);
                if (package.Zip)
                {
                    using (var zip = ZipFile.OpenRead(transfer))
                    {
                        if (zip.Entries.Count > 10000) throw new InvalidDataException("Unexpected tutorial package entry count.");
                        var matches = zip.Entries.Where(entry => entry.FullName.Replace('\\', '/').Equals("assets/tutorial/comet6.rpf", StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (matches.Length != 1 || matches[0].Length != Size) throw new InvalidDataException("Missing or invalid tutorial archive entry.");
                        // Extract exactly the fixed resource, never archive-supplied paths.
                        using (var input = matches[0].Open())
                        using (var output = File.Create(prepared))
                        {
                            byte[] buffer = new byte[81920]; long total = 0;
                            for (int count; (count = input.Read(buffer, 0, buffer.Length)) > 0;)
                            { if ((total += count) > Size) throw new InvalidDataException("Tutorial resource exceeds its expected size."); output.Write(buffer, 0, count); }
                            output.Flush(true);
                        }
                    }
                }
                else File.Copy(transfer, prepared);
                if (!Valid(prepared)) throw new InvalidDataException("Tutorial Comet6 SHA-256 verification failed.");
                ProjectStorage.Commit(prepared, target);
            }
            finally
            {
                if (File.Exists(prepared)) File.Delete(prepared);
                // Incomplete identity-bound .part data is retained by ReliableDownload.
                if (File.Exists(transfer)) File.Delete(transfer);
            }
        }
    }
}
