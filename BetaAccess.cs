using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace SentinelViewer
{
    static class BetaAccess
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VehicleStudio/private-beta/v1/" + StudioChannel.Repository);
        static string TokenPath { get { return StudioPaths.Setting("beta-access.dat"); } }

        internal static void SaveToken(string token)
        {
            if (!StudioChannel.IsBeta) throw new InvalidOperationException("Beta access is unavailable in the stable client.");
            token = (token ?? "").Trim();
            if (token.Length == 0) { if (File.Exists(TokenPath)) File.Delete(TokenPath); return; }
            if (token.Length > 512 || token.IndexOfAny(new[] { '\r', '\n', ' ', '\t' }) >= 0) throw new ArgumentException(Ui.Text("Некорректный токен GitHub.", "Invalid GitHub token."));
            var bytes = Encoding.UTF8.GetBytes(token);
            try
            {
                var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(TokenPath));
                string pending = TokenPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.WriteAllBytes(pending, encrypted); ProjectStorage.Commit(pending, TokenPath); }
                finally { if (File.Exists(pending)) File.Delete(pending); }
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        static string Token()
        {
            if (!StudioChannel.IsBeta) throw new InvalidOperationException("Private beta access is unavailable in the stable client.");
            if (File.Exists(TokenPath))
            {
                byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), Entropy, DataProtectionScope.CurrentUser);
                try { return Encoding.UTF8.GetString(bytes); }
                finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            // Reuse the user's existing GitHub sign-in without opening an interactive prompt.
            // No Git credential is written to settings or included in distribution files.
            try
            {
                string git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe");
                var info = new ProcessStartInfo(File.Exists(git) ? git : "git.exe", "-c credential.interactive=false credential fill")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0"; info.EnvironmentVariables["GCM_INTERACTIVE"] = "never";
                using (var process = Process.Start(info))
                {
                    process.StandardInput.Write("protocol=https\nhost=github.com\n\n"); process.StandardInput.Close();
                    var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(10000)) { process.Kill(); throw new IOException("Git credential helper timeout."); }
                    string response = output.GetAwaiter().GetResult(); errors.GetAwaiter().GetResult();
                    if (process.ExitCode == 0) foreach (string line in response.Split('\n')) if (line.StartsWith("password=", StringComparison.Ordinal)) return line.Substring(9).TrimEnd('\r');
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceInformation("GitHub beta sign-in unavailable (" + ex.GetType().Name + ")."); }
            throw new InvalidOperationException(Ui.Text("Нет доступа к закрытой бете. В настройках откройте «Доступ к бета-обновлениям» и укажите токен GitHub с Contents: read для бета-репозитория, либо войдите в GitHub через Git Credential Manager.", "Private beta access is unavailable. Open Settings > Beta update access and provide a GitHub token with Contents: read for the beta repository, or sign in using Git Credential Manager."));
        }

        static bool TrustedApi(Uri uri)
        {
            return uri.Scheme == "https" && uri.IsDefaultPort && uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath.StartsWith("/repos/" + StudioChannel.Repository + "/releases", StringComparison.Ordinal) && String.IsNullOrEmpty(uri.UserInfo);
        }
        static HttpWebRequest Request(Uri uri, string accept, string token)
        {
            if (!TrustedApi(uri)) throw new InvalidDataException("Unexpected private beta API address.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = WebRequest.CreateHttp(uri); request.AllowAutoRedirect = false; request.Timeout = 30000; request.ReadWriteTimeout = 30000;
            request.UserAgent = "EgorikaVehicleStudio-Beta/" + StudioChannel.ResourceVersion;
            request.Accept = accept; request.Headers["X-GitHub-Api-Version"] = "2022-11-28";
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
            return request;
        }
        internal static string ReadJson(string url)
        {
            using (var response = (HttpWebResponse)Request(new Uri(url), "application/vnd.github+json", Token()).GetResponse())
            using (var input = response.GetResponseStream())
            using (var data = new MemoryStream())
            {
                var buffer = new byte[8192]; int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0) { if (data.Length + count > 4 * 1024 * 1024) throw new InvalidDataException("Beta release metadata is too large."); data.Write(buffer, 0, count); }
                return Encoding.UTF8.GetString(data.ToArray());
            }
        }
        internal static WebResponse OpenDownload(Uri uri,long offset)
        {
            var request=Request(uri,"application/octet-stream",Token());if(offset>0)request.AddRange(offset);
            for(int redirects=0;redirects<5;redirects++){
                var response=(HttpWebResponse)request.GetResponse();
                if(response.StatusCode!=HttpStatusCode.Redirect&&response.StatusCode!=HttpStatusCode.TemporaryRedirect&&response.StatusCode!=HttpStatusCode.MovedPermanently)return response;
                var next=new Uri(uri,response.Headers[HttpResponseHeader.Location]);response.Dispose();
                if(next.Scheme!="https"||!next.IsDefaultPort||!String.IsNullOrEmpty(next.UserInfo)||!(next.Host.Equals("release-assets.githubusercontent.com",StringComparison.OrdinalIgnoreCase)||next.Host.Equals("objects.githubusercontent.com",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Unexpected beta asset redirect.");
                uri=next;request=WebRequest.CreateHttp(next);request.AllowAutoRedirect=false;request.Timeout=30000;request.ReadWriteTimeout=30000;request.UserAgent="EgorikaVehicleStudio-Beta";if(offset>0)request.AddRange(offset);
            }
            throw new InvalidDataException("Too many beta asset redirects.");
        }
        internal static void Download(Uri uri, string destination, long expectedSize)
        {
            var request = Request(uri, "application/octet-stream", Token());
            for (int redirects = 0; redirects < 5; redirects++)
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.StatusCode == HttpStatusCode.Redirect || response.StatusCode == HttpStatusCode.TemporaryRedirect || response.StatusCode == HttpStatusCode.MovedPermanently)
                    {
                        var next = new Uri(uri, response.Headers[HttpResponseHeader.Location]);
                        if (next.Scheme != "https" || !next.IsDefaultPort || !String.IsNullOrEmpty(next.UserInfo) ||
                            !(next.Host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) || next.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Unexpected beta asset redirect.");
                        // Signed storage URLs do not receive the GitHub authorization header.
                        uri = next; request = WebRequest.CreateHttp(next); request.AllowAutoRedirect = false; request.Timeout = 30000; request.ReadWriteTimeout = 30000;
                        request.UserAgent = "EgorikaVehicleStudio-Beta"; continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("Unexpected beta asset response.");
                    using (var input = response.GetResponseStream())
                    using (var output = File.Create(destination))
                    {
                        var buffer = new byte[81920]; int count;
                        while ((count = input.Read(buffer, 0, buffer.Length)) > 0) { if (output.Length + count > expectedSize) throw new InvalidDataException("The beta asset exceeds its published size."); output.Write(buffer, 0, count); }
                        if (output.Length != expectedSize) throw new InvalidDataException("The beta asset download is incomplete.");
                    }
                    return;
                }
            }
            throw new InvalidDataException("Too many beta asset redirects.");
        }
    }

    sealed partial class Viewer
    {
        void ConfigureBetaAccess()
        {
            var dialog = new Window { Owner = this, Icon = Icon, Title = Ui.Text("Доступ к бета-обновлениям", "Beta update access"), Width = 540, Height = 255, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner }; StudioTheme.Apply(dialog);
            var layout = new StackPanel { Margin = new Thickness(14) }; dialog.Content = layout;
            layout.Children.Add(new TextBlock { Text = Ui.Text("Используется сохранённый вход GitHub. Если он недоступен, укажите токен с Contents: read для Egorika-Vehicle-Studio-Beta. Он шифруется для текущего пользователя Windows. Пустое поле удаляет сохранённый токен.", "An existing GitHub sign-in is used when available. Otherwise enter a token with Contents: read for Egorika-Vehicle-Studio-Beta. It is encrypted for this Windows user. Leave blank to remove a saved token."), TextWrapping = TextWrapping.Wrap });
            var token = new PasswordBox { Margin = new Thickness(0, 12, 0, 12) }; layout.Children.Add(token);
            var save = new Button { Content = Ui.Text("Сохранить", "Save"), HorizontalAlignment = HorizontalAlignment.Right }; layout.Children.Add(save);
            save.Click += (s, e) => { try { BetaAccess.SaveToken(token.Password); token.Clear(); dialog.Close(); } catch (Exception ex) { MessageBox.Show(dialog, ex.Message); } }; dialog.ShowDialog();
        }
    }
}
