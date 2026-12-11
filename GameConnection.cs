using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        Task<GameTextures> gameArchiveLoad;
        string gameArchivePath;
        static readonly object gameArchiveGate = new object();
        readonly object gameArchiveRequestGate = new object();
        Task<GameTextures> LoadGameArchives(string folder, bool refresh = false)
        {
            folder = Path.GetFullPath(folder);
            lock (gameArchiveRequestGate)
            {
                if (refresh || gameArchiveLoad == null || gameArchiveLoad.IsFaulted || gameArchiveLoad.IsCanceled || !String.Equals(gameArchivePath, folder, StringComparison.OrdinalIgnoreCase))
                { gameArchivePath = folder; gameArchiveLoad = Task.Run(() => { lock (gameArchiveGate) return new GameTextures(folder); }); }
                return gameArchiveLoad;
            }
        }
        async void WarmGameArchives()
        {
            // Start after the first visible frame. Only the index is warmed, not all YFT/YTDs.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (!IsVisible) return;
            WarmLocalResources();
            await ConnectSavedArchives();
        }
        string LastResourcePath { get { return Path.Combine(StudioPaths.Root, "cache", "resources-v1", "last-pack.xml"); } }
        void RememberLocalResources(string folder, string model)
        {
            if (!String.IsNullOrEmpty(folder)) ResourceStamp.Save(LastResourcePath, new System.Xml.Linq.XElement("last", new System.Xml.Linq.XAttribute("folder", Path.GetFullPath(folder)), new System.Xml.Linq.XAttribute("model", Path.GetFileNameWithoutExtension(model))));
        }
        async void WarmLocalResources()
        {
            try
            {
                await Task.Run(() =>
                {
                    var last = ResourceStamp.Read(LastResourcePath); if (last == null) return;
                    string folder = (string)last.Attribute("folder"), model = (string)last.Attribute("model");
                    if (String.IsNullOrEmpty(folder) || String.IsNullOrEmpty(model) || !Directory.Exists(folder)) return;
                    var index = LocalResourceIndex.Get(folder);
                    var names = new HashSet<string>(index.Catalog.TextureDictionaries(model).SelectMany(name => new[] { name, name + "+hi" }), StringComparer.OrdinalIgnoreCase);
                    foreach (string file in index.Files.Where(file => file.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase) && names.Contains(Path.GetFileNameWithoutExtension(file))).Take(4)) LocalTextureCache.Read(file);
                    SharedVehicleTextures.Dictionaries();
                });
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceInformation("Resource warm-up skipped: " + ex.Message); }
        }
        static string SavedGameFolder()
        {
            string path = StudioPaths.Setting("gta-folder.txt");
            try { string folder = File.Exists(path) ? File.ReadAllText(path).Trim() : null; return !String.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "GTA5.exe")) ? folder : null; }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
        async Task<bool> ConnectGameFolder(string folder)
        {
            if (loading || !CommitMetadataEdits() || vehicle != null && !ReadyEditor()) return false;
            if (vehicle != null) RecordEditHistory();
            bool enabled = IsEnabled; loading = true; IsEnabled = false;
            status.Text = Ui.Text("Читаю оглавления архивов GTA V…", "Indexing GTA V archives…");
            try
            {
                var archives = await LoadGameArchives(folder, gameTextures != null);
                await RebindGameArchives(archives, folder);
                return true;
            }
            catch (Exception ex) { status.Text = Ui.Text("Архивы не подключены; изменения сохранены в редакторе: ", "Archives were not connected; edits remain in the editor: ") + ex.Message; return false; }
            finally { loading = false; IsEnabled = enabled; }
        }
        async Task RebindGameArchives(GameTextures archives, string folder)
        {
            var oldGame = gameTextures; var oldVehicle = vehicle; var oldSource = sourceArchives; string oldFolder = gameFolder;
            var oldChoices = tuningChoices.ToArray(); var oldIsolated = isolatedTuning;
            var source = Object.ReferenceEquals(sourceArchives, oldGame) ? null : sourceArchives;
            var rebuilt = oldVehicle == null ? null : await Task.Run(() => new Vehicle(currentNormal, currentHigh, currentDictionaries, archives, source));
            try
            {
                gameTextures = archives;
                if (oldGame != null && Object.ReferenceEquals(sourceArchives, oldGame)) sourceArchives = archives;
                if (rebuilt != null)
                {
                    rebuilt.CopyPreviewSettings(oldVehicle); rebuilt.SetPlatePreview(selectedPlateStyle, plateText, customPlateImage);
                    vehicle = rebuilt;
                    if (metadataVehicle == oldVehicle) metadataVehicle = rebuilt;
                    if (variationPreviewVehicle == oldVehicle) variationPreviewVehicle = rebuilt;
                    var refreshed = new Dictionary<string, TuningChoice>(); var parts = tuningEditor.PreviewParts;
                    foreach (var pair in oldChoices)
                    {
                        var choice = PrepareTuning(pair.Value.Part, parts, tuningEditor.ImportedPath ?? autoCarcols);
                        choice.Enabled = pair.Value.Enabled; refreshed[pair.Key] = choice;
                    }
                    tuningChoices.Clear(); foreach (var pair in refreshed) tuningChoices[pair.Key] = pair.Value;
                    isolatedTuning = oldIsolated == null ? null : refreshed.Values.FirstOrDefault(choice => choice.Part == oldIsolated.Part);
                    wireMeshes.Clear(); stanceTransforms.Clear(); stanceWheelBounds.Clear(); stanceLevel = null;
                    characterEpoch++; characterFailedKey = null; characterFailedKeys.Clear();
                    RefreshScene(); RefreshCarcolsPreview(); UpdateAreaCopies();
                }
                SaveGameFolder(folder); gameFolder = folder; conflictGameIndex = null; packInstalledGameTask = null;
                if (oldGame != null && sourceScope != null && Object.ReferenceEquals(sourceScope.Archive, oldGame)) sourceScope.Archive = archives;
                status.Text = Ui.Text("Архивы GTA V подключены. Несохранённые изменения сохранены в редакторе.", "GTA V archives connected. Unsaved edits were retained in the editor.");
            }
            catch
            {
                gameTextures = oldGame; vehicle = oldVehicle; sourceArchives = oldSource; gameFolder = oldFolder;
                if (metadataVehicle == rebuilt) metadataVehicle = oldVehicle;
                if (variationPreviewVehicle == rebuilt) variationPreviewVehicle = oldVehicle;
                tuningChoices.Clear(); foreach (var pair in oldChoices) tuningChoices[pair.Key] = pair.Value; isolatedTuning = oldIsolated;
                if (vehicle != null) RefreshScene(); throw;
            }
        }
    }
}
