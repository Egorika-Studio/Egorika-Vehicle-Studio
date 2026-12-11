using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

namespace SentinelViewer
{
    static class StudioUpdate
    {
        internal const string Repository = StudioChannel.Repository;
        const string AssetName = "EgorikaVehicleStudio.exe";
        internal static readonly Version Current = typeof(StudioUpdate).Assembly.GetName().Version;
        const string ReadyMarker = "ready.sha256";
        internal static bool Pending { get; private set; }
        internal static Action<long,long> TransferProgress;
        internal static System.Threading.CancellationToken TransferCancellation;

        static string AutomaticCheckPath { get { return StudioPaths.Setting("automatic-updates.txt"); } }

        internal static bool AutomaticCheckEnabled
        {
            get { return !File.Exists(AutomaticCheckPath) || File.ReadAllText(AutomaticCheckPath).Trim() != "off"; }
            set
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AutomaticCheckPath));
                File.WriteAllText(AutomaticCheckPath, value ? "on" : "off");
            }
        }

        internal sealed class Release
        {
            internal Version Version;
            internal Uri Download;
            internal string Hash;
            internal int Size;
        }

        internal static Release FindRelease()
        {
            string releases = "https://api.github.com/repos/" + Repository + "/releases";
            ReleaseMetadata latest;
            if (StudioChannel.IsBeta)
            {
                var entries = new JavaScriptSerializer().Deserialize<ReleaseMetadata[]>(BetaAccess.ReadJson(releases + "?per_page=100"));
                latest = (entries ?? new ReleaseMetadata[0]).Where(item => item != null && !item.draft && item.prerelease && ReleaseVersion(item) != null).OrderByDescending(ReleaseVersion).FirstOrDefault();
            }
            else latest = FetchRelease(releases + "/latest");
            Version version = ReleaseVersion(latest);
            if (version == null || version <= Current) return null;
            string payloadTag = "payload-" + latest.tag_name;
            var payload = FetchRelease(releases + "/tags/" + payloadTag);
            if (payload == null || payload.tag_name != payloadTag)
                throw new InvalidDataException("The update package does not match the public release.");
            return ReadUpdateAsset(payload, version);
        }

        internal static Release SupportRelease()
        {
            string tag = "payload-v" + StudioChannel.ResourceVersion;
            var release = FetchRelease("https://api.github.com/repos/" + Repository + "/releases/tags/" + tag);
            if (release == null || release.tag_name != tag || release.draft) throw new InvalidDataException("The support package does not match this client.");
            return ReadAsset(release, Current, "EgorikaVehicleStudio-Windows-x64.zip", 512 * 1024 * 1024);
        }

        internal static TutorialResources.Package TutorialRelease()
        {
            ReleaseMetadata release; string zipName;
            string root = "https://api.github.com/repos/" + Repository + "/releases";
            if (StudioChannel.IsBeta)
            {
                // Existing published beta packages already contain the pinned example.
                // Prefer a small standalone asset when newer packages provide one.
                var releases = new JavaScriptSerializer().Deserialize<ReleaseMetadata[]>(BetaAccess.ReadJson(root + "?per_page=100"));
                release = (releases ?? new ReleaseMetadata[0]).Where(item => ReleaseVersion(item) != null && ReleaseVersion(item) <= Current)
                    .OrderByDescending(ReleaseVersion).FirstOrDefault(item => (item.assets ?? new AssetMetadata[0]).Any(asset => asset.name == "comet6.rpf" || asset.name == "EgorikaVehicleStudio-" + item.tag_name.Substring(1) + "-Windows-x64.zip"));
                if (release == null) throw new InvalidDataException("No verified tutorial download is available for this beta.");
                zipName = "EgorikaVehicleStudio-" + release.tag_name.Substring(1) + "-Windows-x64.zip";
                var payload = (releases ?? new ReleaseMetadata[0]).FirstOrDefault(item => item != null && !item.draft && item.tag_name == "payload-" + release.tag_name && (item.assets ?? new AssetMetadata[0]).Any(asset => asset.name == "comet6.rpf"));
                if (payload != null) release = payload;
            }
            else
            {
                string tag = "payload-v" + StudioChannel.ResourceVersion;
                release = FetchRelease(root + "/tags/" + tag);
                if (release == null || release.tag_name != tag || release.draft) throw new InvalidDataException("The tutorial package does not match this client.");
                zipName = "EgorikaVehicleStudio-Windows-x64.zip";
            }
            bool direct = (release.assets ?? new AssetMetadata[0]).Any(asset => asset.name == "comet6.rpf");
            return new TutorialResources.Package { Zip = !direct, Release = ReadAsset(release, Current, direct ? "comet6.rpf" : zipName, 512 * 1024 * 1024) };
        }

        static ReleaseMetadata FetchRelease(string url)
        {
            if (StudioChannel.IsBeta) return new JavaScriptSerializer().Deserialize<ReleaseMetadata>(BetaAccess.ReadJson(url));
            using (var client = Client())
            {
                client.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                return new JavaScriptSerializer().Deserialize<ReleaseMetadata>(client.DownloadString(new Uri(url)));
            }
        }

        static Version ReleaseVersion(ReleaseMetadata release)
        {
            string tag = release == null ? null : release.tag_name;
            Version version;
            if (release == null || release.draft) return null;
            if (StudioChannel.IsBeta)
            {
                var match = Regex.Match(tag ?? "", @"\Av(\d+\.\d+\.\d+)(?:b|beta\.)([1-9]\d*)\z");
                int build;
                return release.prerelease && match.Success && Int32.TryParse(match.Groups[2].Value, out build) && build < 65535 && Version.TryParse(match.Groups[1].Value + "." + build, out version) ? version : null;
            }
            if (String.IsNullOrEmpty(tag) || !Regex.IsMatch(tag, @"\Av\d+\.\d+\.\d+\z") ||
                release.prerelease || !Version.TryParse(tag.Substring(1) + ".0", out version)) return null;
            return version;
        }

        static Release ReadUpdateAsset(ReleaseMetadata release, Version version)
        {
            if (release.draft) throw new InvalidDataException("An unfinished update cannot be installed.");
            return ReadAsset(release, version, AssetName, 16 * 1024 * 1024);
        }
        static Release ReadAsset(ReleaseMetadata release, Version version, string name, int maximum)
        {
            var asset = (release.assets ?? new AssetMetadata[0]).SingleOrDefault(item => item.name == name);
            string url = "https://github.com/" + Repository + "/releases/download/" + release.tag_name + "/" + name;
            string api = asset == null ? null : "https://api.github.com/repos/" + Repository + "/releases/assets/" + asset.id;
            if (asset == null || asset.browser_download_url != url || asset.size <= 0 || asset.size > maximum ||
                StudioChannel.IsBeta && (asset.id <= 0 || asset.url != api || asset.state != "uploaded") ||
                asset.digest == null || !Regex.IsMatch(asset.digest, @"\Asha256:[a-fA-F0-9]{64}\z"))
                throw new InvalidDataException("The GitHub release has no verifiable Windows update.");
            return new Release { Version = version, Download = new Uri(StudioChannel.IsBeta ? api : url), Hash = asset.digest.Substring(7), Size = asset.size };
        }

        sealed class ReleaseMetadata
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public AssetMetadata[] assets { get; set; }
        }

        sealed class AssetMetadata
        {
            public string name { get; set; }
            public long id { get; set; }
            public string url { get; set; }
            public string state { get; set; }
            public string browser_download_url { get; set; }
            public string digest { get; set; }
            public int size { get; set; }
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "EgorikaVehicleStudio/" + Current.ToString(3);
            return client;
        }

        internal static void Stage(Release release)
        {
            string directory = StudioDependencies.RuntimeDirectory(Path.GetDirectoryName(ExecutablePath()));
            string folder = Path.Combine(directory, ".egorika-update-" + release.Version + "-" + release.Hash.Substring(0,16));
            Directory.CreateDirectory(folder);
            string candidate = Path.Combine(folder, AssetName);
            try
            {
                DownloadVerified(release, candidate);
                var assembly = AssemblyName.GetAssemblyName(candidate);
                if (!StudioChannel.MatchesAssembly(candidate) || assembly.Version != release.Version || release.Version <= Current)
                    throw new InvalidDataException("The update belongs to a different client/channel or does not match its version.");
                string marker = Path.Combine(folder, ReadyMarker);
                File.WriteAllText(marker + ".tmp", release.Hash);
                ProjectStorage.Commit(marker + ".tmp", marker);
                Pending = true;
            }
            catch
            {
                throw; // Retain verified-identity partial data for resuming.
            }
        }

        internal static void DownloadVerified(Release release, string candidate)
        {
            ReliableDownload.Copy(release.Download,candidate,release.Size,release.Hash,StudioChannel.IsBeta ? (Func<Uri,long,WebResponse>)BetaAccess.OpenDownload : ReliableDownload.OpenPublic,TransferProgress,TransferCancellation);
        }

        static string ExecutablePath() { return typeof(StudioUpdate).Assembly.Location; }

        static bool HashMatches(string path, string expected)
        {
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                return String.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static bool TryApplyOnRestart()
        {
            string exe = ExecutablePath();
            string runtime = StudioDependencies.RuntimeDirectory(Path.GetDirectoryName(exe));
            if (!String.Equals(Path.GetFileName(exe), AssetName, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                foreach (string folder in Directory.EnumerateDirectories(runtime, ".egorika-update-*").OrderByDescending(path=>{try{return AssemblyName.GetAssemblyName(Path.Combine(path,AssetName)).Version;}catch{return new Version(0,0);}}))
                {
                    string marker = Path.Combine(folder, ReadyMarker);
                    if (!File.Exists(marker)) continue;
                    string hash = File.ReadAllText(marker);
                    string candidate = Path.Combine(folder, AssetName);
                    if (!Regex.IsMatch(hash, @"\A[a-fA-F0-9]{64}\z") || !File.Exists(candidate) ||
                        !HashMatches(candidate, hash)) continue;
                    var replacement = AssemblyName.GetAssemblyName(candidate);
                    if (replacement.Version <= Current || !StudioChannel.MatchesAssembly(candidate)) continue;
                    string helper = Path.Combine(folder, "apply-update.exe");
                    File.Move(marker, marker + ".applying");
                    try
                    {
                        File.Copy(exe, helper, true);
                        using (var process = Process.GetCurrentProcess())
                            Process.Start(new ProcessStartInfo(helper,
                                "--apply-studio-update " + process.Id + " \"" + exe + "\" " + hash)
                            { UseShellExecute = false, CreateNoWindow = true });
                        return true;
                    }
                    catch
                    {
                        File.Move(marker + ".applying", marker);
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Vehicle Studio update: " + ex.Message);
            }
            return false;
        }

        internal static int Apply(string pid, string target, string hash)
        {
            string staging = Path.GetDirectoryName(ExecutablePath());
            string candidate = Path.Combine(staging, AssetName);
            string directory = StudioDependencies.RuntimeDirectory(Path.GetDirectoryName(target));
            if (!String.Equals(Path.GetDirectoryName(staging), directory, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(staging).StartsWith(".egorika-update-", StringComparison.Ordinal) ||
                !Regex.IsMatch(hash, @"\A[a-fA-F0-9]{64}\z")) return 1;
            string backup = Path.Combine(staging, "previous.exe");
            try
            {
                Process original = null;
                try { original = Process.GetProcessById(Int32.Parse(pid)); }
                catch (ArgumentException) { }
                if (original != null)
                    using (original)
                        if (!original.WaitForExit(30000)) throw new IOException("The editor did not exit.");

                var replacement = AssemblyName.GetAssemblyName(candidate);
                if (!HashMatches(candidate, hash) || !StudioChannel.MatchesAssembly(candidate) || !StudioChannel.MatchesAssembly(target) ||
                    replacement.Version <= AssemblyName.GetAssemblyName(target).Version)
                    throw new InvalidDataException("The staged update is invalid or already installed.");
                File.Replace(candidate, target, backup);
                try
                {
                    UpdateRecovery.Record(target,backup);
                    Process.Start(new ProcessStartInfo(target) { WorkingDirectory = Path.GetDirectoryName(target), UseShellExecute = false });
                }
                catch
                {
                    File.Replace(backup, target, null);
                    throw;
                }
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(staging, "update-error.txt"), ex.Message);
                MessageBox.Show(ex.Message, "Egorika Vehicle Studio");
                return 1;
            }
        }
    }

    sealed partial class Viewer
    {
        async Task DownloadUpdateWithProgress(StudioUpdate.Release release)
        {
            var cancel=new System.Threading.CancellationTokenSource();var window=new Window{Owner=this,Title=Ui.Text("Загрузка обновления", "Downloading update"),Width=420,Height=165,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner};StudioTheme.Apply(window);
            var panel=new System.Windows.Controls.StackPanel{Margin=new Thickness(12)};window.Content=panel;var text=new System.Windows.Controls.TextBlock{TextWrapping=TextWrapping.Wrap};var progress=new System.Windows.Controls.ProgressBar{Height=15,Maximum=release.Size,Margin=new Thickness(0,8,0,8)};panel.Children.Add(text);panel.Children.Add(progress);var pause=Button(Ui.Text("Приостановить", "Pause"),()=>cancel.Cancel());panel.Children.Add(pause);
            window.Closing+=(s,e)=>cancel.Cancel();StudioUpdate.TransferCancellation=cancel.Token;StudioUpdate.TransferProgress=(done,total)=>Dispatcher.BeginInvoke(new Action(()=>{progress.Value=done;text.Text=(done*100/Math.Max(1,total))+"% · "+(done/1048576.0).ToString("0.0")+" / "+(total/1048576.0).ToString("0.0")+" MiB";}));
            window.Show();try{await Task.Run(()=>StudioUpdate.Stage(release));}finally{StudioUpdate.TransferProgress=null;StudioUpdate.TransferCancellation=System.Threading.CancellationToken.None;window.Close();cancel.Dispose();}
        }
        bool checkingStudioUpdate;
        async void CheckForStudioUpdate() { await CheckStudioUpdate(false); }
        async void CheckForStudioUpdateOnStartup() { if (StudioUpdate.AutomaticCheckEnabled) await CheckStudioUpdate(true); }

        async Task CheckStudioUpdate(bool automatic)
        {
            if (checkingStudioUpdate) return;
            if (StudioUpdate.Pending)
            {
                if (!automatic) ShowUpdateReady();
                return;
            }
            checkingStudioUpdate = true;
            try
            {
                var release = await Task.Run(() => StudioUpdate.FindRelease());
                if (release == null)
                {
                    if (!automatic) MessageBox.Show(this, Ui.Text("Новых версий нет.", "No new version is available.") +
                        " (" + StudioChannel.DetailVersion + ")", AppName);
                    return;
                }
                string versionText = release.Version.ToString(3) + (StudioChannel.IsBeta ? "beta · " + Ui.Text("сборка ", "build ") + release.Version.Revision : "");
                ShowUpdateNotice(Ui.Text("Доступно обновление ", "Update available: ") + versionText);
                if (automatic) return;
                if (MessageBox.Show(this, Ui.Text("Скачать версию ", "Download version ") + versionText +
                    Ui.Text(" и установить при следующем запуске?", " and install it at the next launch?"),
                    AppName, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                await DownloadUpdateWithProgress(release);
                ShowUpdateNotice(Ui.Text("Обновление готово к следующему запуску.", "Update ready for the next launch."));
                ShowUpdateReady();
            }
            catch (System.OperationCanceledException) { status.Text=Ui.Text("Загрузка приостановлена. Повторите проверку, чтобы продолжить.", "Download paused. Check again to resume."); }
            catch (Exception ex)
            {
                if (!automatic) MessageBox.Show(this, Ui.Text("Не удалось обновиться. ", "Could not update. ") + ex.Message, AppName);
            }
            finally { checkingStudioUpdate = false; }
        }

        void ShowUpdateNotice(string text)
        {
            updateNotice.ToolTip = text;
            System.Windows.Automation.AutomationProperties.SetName(updateNotice, text);
            updateNotice.Visibility = Visibility.Visible;
        }

        void ShowUpdateReady()
        {
            MessageBox.Show(this, Ui.Text("Обновление готово. Оно установится при следующем запуске.",
                "The update is ready and will be installed at the next launch."), AppName);
        }
    }
}
