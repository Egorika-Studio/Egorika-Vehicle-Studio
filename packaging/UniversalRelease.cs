using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class UniversalRelease
{
    internal const string Repository = "Egorika-Studio/Egorika-Vehicle-Studio";
    internal const string EngineAsset = "VehicleStudioInstallEngine.exe";
    internal const string LegacyAsset = "EgorikaVehicleStudio-OnlineSetup-Windows-x64.exe";
    internal enum Stage { Checking, Downloading, Verifying }
    internal sealed class Candidate
    {
        internal Version Version;
        internal Uri Download;
        internal string Hash;
        internal long Size;
        internal bool Wrapper;
    }
    internal sealed class Prepared
    {
        internal Version Version;
        internal string Engine;
    }
    sealed class Release
    {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
        public Asset[] assets { get; set; }
    }
    sealed class Asset
    {
        public string name { get; set; }
        public string browser_download_url { get; set; }
        public string digest { get; set; }
        public string state { get; set; }
        public long size { get; set; }
    }
    sealed class Client : WebClient
    {
        internal Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Headers[HttpRequestHeader.UserAgent] = "EgorikaVehicleStudio-UniversalSetup/1.0";
        }
        protected override WebRequest GetWebRequest(Uri address)
        {
            var request = base.GetWebRequest(address);
            var http = request as HttpWebRequest;
            if (http != null) { http.Timeout = 30000; http.ReadWriteTimeout = 120000; }
            return request;
        }
    }

    internal static Candidate FindLatest()
    {
        string releases = "https://api.github.com/repos/" + Repository + "/releases";
        var latest = ReadRelease(releases + "/latest");
        Version version;
        if (latest == null || latest.draft || latest.prerelease || !Regex.IsMatch(latest.tag_name ?? "", @"\Av\d+\.\d+\.\d+\z") ||
            !Version.TryParse(latest.tag_name.Substring(1) + ".0", out version))
            throw new InvalidDataException("There is no valid stable Vehicle Studio release.");
        string payloadTag = "payload-" + latest.tag_name;
        Release payload = null;
        try { payload = ReadRelease(releases + "/tags/" + payloadTag); }
        catch (WebException ex)
        {
            var response = ex.Response as HttpWebResponse;
            bool missing = response != null && response.StatusCode == HttpStatusCode.NotFound;
            if (response != null) response.Dispose();
            if (!missing) throw;
        }
        if (payload != null)
        {
            if (payload.tag_name != payloadTag || payload.draft) throw new InvalidDataException("The installation payload does not match the stable release.");
            var engine = SingleAsset(payload, EngineAsset);
            if (engine != null) return ReadAsset(engine, payloadTag, version, false);
        }
        // Existing 0.3.10 releases contain a verified managed wrapper with an
        // embedded native engine. Read that resource without executing the wrapper.
        var wrapper = SingleAsset(latest, LegacyAsset);
        if (wrapper == null) throw new InvalidDataException("The latest release has no complete, verifiable installer.");
        return ReadAsset(wrapper, latest.tag_name, version, true);
    }

    static Asset SingleAsset(Release release, string name)
    {
        var matches = (release.assets ?? new Asset[0]).Where(asset => asset.name == name).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("Duplicate installer asset names.");
        return matches.SingleOrDefault();
    }

    static Candidate ReadAsset(Asset asset, string tag, Version version, bool wrapper)
    {
        string name = wrapper ? LegacyAsset : EngineAsset;
        string expected = "https://github.com/" + Repository + "/releases/download/" + tag + "/" + name;
        if (asset.state != "uploaded" || asset.browser_download_url != expected || asset.size <= 0 ||
            asset.size > (wrapper ? 32L : 512L) * 1024 * 1024 ||
            !Regex.IsMatch(asset.digest ?? "", @"\Asha256:[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("The release installer has no valid size, origin or SHA-256 digest.");
        return new Candidate { Version = version, Download = new Uri(expected), Hash = asset.digest.Substring(7), Size = asset.size, Wrapper = wrapper };
    }

    static Release ReadRelease(string url)
    {
        using (var client = new Client())
        {
            client.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            using (var input = client.OpenRead(url))
            using (var data = new MemoryStream())
            {
                byte[] buffer = new byte[8192]; int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (data.Length + count > 1024 * 1024) throw new InvalidDataException("Unexpected release metadata size.");
                    data.Write(buffer, 0, count);
                }
                return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.Deserialize<Release>(Encoding.UTF8.GetString(data.ToArray()));
            }
        }
    }

    internal static Version InstalledVersion(string folder)
    {
        string path = Path.Combine(folder, "EgorikaVehicleStudio.exe");
        if (!File.Exists(path)) return null;
        try { return AssemblyName.GetAssemblyName(path).Version; }
        catch (BadImageFormatException) { return null; } // A damaged executable can be repaired.
    }

    internal static void EnsureNoDowngrade(Version installed, Version available)
    {
        if (installed != null && installed > available)
            throw new InvalidOperationException("Installed version " + installed.ToString(3) + " is newer than the latest public version " + available.ToString(3) + ". No installation files were changed.");
    }

    internal static Prepared Prepare(string scratch, string destination, Action<Stage, int> progress)
    {
        if (progress == null) progress = (stage, percent) => { };
        progress(Stage.Checking, -1);
        var release = FindLatest();
        EnsureNoDowngrade(InstalledVersion(destination), release.Version);
        Directory.CreateDirectory(scratch);
        string file = Path.Combine(scratch, "download-" + Guid.NewGuid().ToString("N") + ".exe");
        string engine = Path.Combine(scratch, "engine-" + Guid.NewGuid().ToString("N") + ".exe");
        bool ready = false;
        try
        {
            progress(Stage.Downloading, 0);
            using (var client = new Client())
            using (var input = client.OpenRead(release.Download))
            using (var output = File.Create(file))
            {
                byte[] buffer = new byte[81920]; int count, previous = -1;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > release.Size) throw new InvalidDataException("The installer exceeds its published size.");
                    output.Write(buffer, 0, count);
                    int percent = (int)(output.Length * 100 / release.Size);
                    if (percent != previous) { progress(Stage.Downloading, percent); previous = percent; }
                }
            }
            progress(Stage.Verifying, -1);
            using (var stream = File.OpenRead(file))
            using (var hash = SHA256.Create())
                if (stream.Length != release.Size || !String.Equals(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""), release.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Installer size or SHA-256 verification failed.");
            if (release.Wrapper)
            {
                var setup = new AppDomainSetup { ApplicationBase = Path.GetDirectoryName(typeof(SetupEngineExtractor).Assembly.Location) };
                var domain = AppDomain.CreateDomain("VehicleStudio-ReadSetupResource-" + Guid.NewGuid().ToString("N"), null, setup);
                try
                {
                    domain.SetData("SetupSource", file); domain.SetData("SetupDestination", engine);
                    domain.DoCallBack(SetupEngineExtractor.Extract);
                }
                finally { AppDomain.Unload(domain); }
            }
            else File.Move(file, engine);
            VerifyEngine(engine, release.Version);
            EnsureNoDowngrade(InstalledVersion(destination), release.Version);
            ready = true;
            return new Prepared { Version = release.Version, Engine = engine };
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
            if (!ready && File.Exists(engine)) File.Delete(engine);
        }
    }

    internal static void VerifyEngine(string path, Version expected)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        Version version;
        if (!Version.TryParse((info.ProductVersion ?? "").Trim(), out version) ||
            new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision)) != expected ||
            !(info.ProductName ?? "").Trim().StartsWith("Egorika Vehicle Studio", StringComparison.Ordinal))
            throw new InvalidDataException("The installation engine does not match the selected Vehicle Studio version.");
    }
}

// A fresh reflection-only AppDomain prevents resource/assembly caching across retries.
public static class SetupEngineExtractor
{
    public static void Extract()
    {
        string source = (string)AppDomain.CurrentDomain.GetData("SetupSource"), destination = (string)AppDomain.CurrentDomain.GetData("SetupDestination");
        var assembly = Assembly.ReflectionOnlyLoadFrom(source);
        using (var input = assembly.GetManifestResourceStream("engine"))
        {
            if (input == null || input.Length <= 0 || input.Length > 512L * 1024 * 1024) throw new InvalidDataException("The installer has no valid native engine.");
            using (var output = File.Create(destination)) input.CopyTo(output);
        }
    }
}
