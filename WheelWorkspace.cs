using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Media3D;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        List<WheelRow> wheelLibrary;
        int wheelCatalogRevision;
        Task<List<WheelRow>> wheelLibraryLoading;
        int wheelLibraryLoadingContext;
        readonly List<WheelRow> wheelEdits = new List<WheelRow>();
        readonly List<GameTextures> extraWheelArchives = new List<GameTextures>();
        readonly List<string> pendingWheelArchives = new List<string>();
        readonly Dictionary<string, XDocument> wheelDocuments = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        WheelRow wheelEditorSelection;
        int wheelMetaRevision;
        readonly HashSet<Action> wheelPendingCommits = new HashSet<Action>();
        readonly List<string> bundledWheelAssets = new List<string>();
        readonly Dictionary<string, string> wheelAssetLocations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> wheelPreviewAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        WheelRow activeWheel;
        string wheelFile, fittedWheelName;
        string[] wheelTextures = new string[0];
        int wheelAxle;
        bool wheelVariation;
        Dictionary<string, List<Vehicle.Piece>> wheelMeshes;
        sealed class WheelAsset { internal string File; internal string[] Textures; }
        sealed class WheelFit
        {
            internal WheelRow Row;
            internal int Axle;
            internal bool Variation;
            internal double? PreviewRimRadius;
            internal TyrePreviewState TyreState;
            internal WheelAsset Asset;
            internal string Name;
            internal Dictionary<string, List<Vehicle.Piece>> Meshes;
        }
        readonly Dictionary<int, WheelFit> wheelFits = new Dictionary<int, WheelFit>();
        readonly System.Threading.SemaphoreSlim wheelAssetGate = new System.Threading.SemaphoreSlim(1, 1);
        Task<GameTextures> wheelSharedGameLoading;
        GameTextures wheelSharedTextures;

        void ResetWheelSettings()
        {
            FlushWheelAutosaveBeforeReset();
            wheelContextVersion++;
            wheelPreviewScope = Guid.NewGuid().ToString("N"); wheelCatalogSnapshot = null; wheelRestoreNeedsGame = wheelSnapshotComplete = false;
            CloseWheelPicker();
            wheelFits.Clear();
            wheelEditorSelection = null; wheelMetaRevision++; wheelModelPool.Clear(); wheelSlotOrigins.Clear();
            bundledWheelAssets.Clear(); wheelAssetLocations.Clear(); wheelPreviewAssets.Clear(); wheelTextureFolders.Clear();
            wheelLibrary = null; wheelEdits.Clear(); wheelDocuments.Clear(); extraWheelArchives.Clear(); pendingWheelArchives.Clear();
            activeWheel = null; wheelFile = null; fittedWheelName = null; wheelTextures = new string[0]; wheelMeshes = null; wheelAxle = 0; wheelVariation = false;
        }

        Task<List<WheelRow>> LoadWheelLibrary()
        {
            if (wheelLibrary != null) return Task.FromResult(wheelLibrary);
            if (wheelLibraryLoading == null || wheelLibraryLoading.IsFaulted || wheelLibraryLoading.IsCanceled || wheelLibraryLoadingContext != wheelContextVersion)
            { wheelLibraryLoadingContext = wheelContextVersion; wheelLibraryLoading = ReadWheelLibrary(wheelContextVersion); }
            return wheelLibraryLoading;
        }

        async Task<List<WheelRow>> ReadWheelLibrary(int context)
        {
            if (wheelRestoreNeedsGame && gameTextures == null)
            {
                try { await EnsureWheelGame(); } catch (Exception ex) { status.Text = ex.Message; }
                if (context != wheelContextVersion) return new List<WheelRow>(); wheelRestoreNeedsGame = false;
            }
            foreach (string path in pendingWheelArchives.Where(File.Exists))
                if (!extraWheelArchives.Any(source => String.Equals(source.OriginRpf, path, StringComparison.OrdinalIgnoreCase)))
                {
                    var archive = await Task.Run(() => GameTextures.OpenRpf(path));
                    if (context != wheelContextVersion) return new List<WheelRow>();
                    extraWheelArchives.Add(archive);
                }
            var archives = new[] { gameTextures, sourceArchives }.Concat(extraWheelArchives).Where(source => source != null).Distinct().ToArray();
            string folder = packageFolder ?? (sourceArchives == null ? Path.GetDirectoryName(currentNormal) : null);
            var documents = wheelDocuments.Select(pair => new KeyValuePair<string, XDocument>(pair.Key, new XDocument(pair.Value))).ToArray();
            var edits = wheelEdits.ToArray();
            var snapshot = wheelCatalogSnapshot == null ? new WheelRow[0] : wheelCatalogSnapshot.Where(row => !IsGameWheel(row) || gameTextures == null).Select(row => row.Copy()).ToArray();
            var importReports = new List<MetadataImport.Result>();
            var rows = await Task.Run(() =>
            {
                var result = snapshot.Concat(archives.SelectMany(source => source.ReadWheels(extraWheelArchives.Contains(source)))).ToList();
                foreach (var archive in archives) importReports.AddRange(archive.TakeMetadataImportReports());
                if (Directory.Exists(folder)) result.AddRange(WheelCatalog.FromFolder(folder, report => importReports.Add(report)));
                foreach (var document in documents)
                    if (!result.Any(row => String.Equals(row.SourceName, document.Key, StringComparison.OrdinalIgnoreCase)))
                        foreach (var row in WheelCatalog.Read(document.Value, document.Key))
                        {
                            row.Folder = WheelCatalog.ResourceFolder(document.Key); row.Imported = true; result.Add(row);
                        }
                return result.GroupBy(row => WheelArchiveKey(row) + "|" +
                    (row.OriginKey ?? row.SourceName + "|" + row.CategoryIndex + "|" + row.WheelName + "|" + row.Rear), StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.Last().Copy()).ToList();
            });
            foreach (var edit in edits)
            {
                var existing = rows.FindIndex(row => row.OriginKey == edit.OriginKey);
                if (existing >= 0) rows[existing] = edit; else rows.Add(edit);
            }
            if (context == wheelContextVersion) { wheelLibrary = rows; foreach (var report in importReports) ReportMetadataImport(report); }
            return rows;
        }

        void ShowWheelPackEditor()
        {
            if (loading) return;
            CloseWheelPicker();
            AddWheelPackWorkspace();
            SwitchWorkspace(workspaceLayouts.First(item => item.Role == "wheelPacks"));
        }
        async Task PreviewWheel(WheelRow row, int axle, bool variation, double? rimRadius = null, Func<bool> isCurrent = null, TyrePreviewState tyreState = TyrePreviewState.Inflated)
        {
            var ownerVehicle = vehicle;
            if (ownerVehicle == null || !WheelCompatible(row, MotorcycleWheels(ownerVehicle, CurrentWheelInfo()), axle == 0 ? 1 : axle))
                throw new InvalidDataException(Ui.Text("Колесо несовместимо с типом транспорта или выбранной осью.", "The wheel is incompatible with this vehicle type or axle."));
            string name = variation ? row.WheelVariation : row.WheelName;
            var asset = await ResolveWheelAsset(row, name);
            var meshes = await Task.Run(() => ownerVehicle.BuildWheelPreview(asset.File, asset.Textures, axle, rimRadius, tyreState));
            if (vehicle != ownerVehicle || isCurrent != null && !isCurrent()) return;
            if (wheelFits.Values.Any(fit => fit.Row.CategoryIndex != row.CategoryIndex)) wheelFits.Clear();
            row = row.Copy();
            foreach (int target in axle == 0 ? new[] { 1, 2 } : new[] { axle })
                wheelFits[target] = new WheelFit { Row = row, Axle = target, Variation = variation, PreviewRimRadius = rimRadius, TyreState = tyreState, Asset = asset, Name = name, Meshes = meshes };
            activeWheel = row; wheelFile = asset.File; fittedWheelName = name; wheelTextures = asset.Textures; wheelAxle = axle; wheelVariation = variation;
            RebuildWheelMeshes();
            RefreshScene();
        }

        async Task<WheelAsset> ResolveWheelAsset(WheelRow row, string name)
        {
            int context = wheelContextVersion;
            await wheelAssetGate.WaitAsync();
            try
            {
                if (context != wheelContextVersion) throw new OperationCanceledException();
                var asset = await ResolveWheelAssetCore(WheelBoundSource(row, name), name);
                if (context != wheelContextVersion) throw new OperationCanceledException();
                return asset;
            }
            finally { wheelAssetGate.Release(); }
        }

        async Task<WheelAsset> ResolveWheelAssetCore(WheelRow row, string name)
        {
            int context = wheelContextVersion;
            if (String.IsNullOrWhiteSpace(name)) throw new InvalidDataException(Ui.Text("Введите имя модели колеса.", "Enter a wheel model name."));
            if (IsGameWheel(row) && gameTextures == null) { await EnsureWheelGame(); if (context != wheelContextVersion) throw new OperationCanceledException(); }
            if (gameTextures == null && wheelSharedTextures == null && !Environment.GetCommandLineArgs().Contains("--check"))
            {
                string setting = StudioPaths.Setting("gta-folder.txt"), folder = File.Exists(setting) ? File.ReadAllText(setting).Trim() : null;
                if (Directory.Exists(folder))
                {
                    if (wheelSharedGameLoading == null || wheelSharedGameLoading.IsFaulted) wheelSharedGameLoading = Task.Run(() => GameTextures.OpenWheelShared(folder));
                    var shared = await wheelSharedGameLoading;
                    if (context != wheelContextVersion) throw new OperationCanceledException();
                    wheelSharedTextures = shared;
                }
            }
            var originalAsset = wheelAssetLocations.FirstOrDefault(pair => !String.IsNullOrEmpty(row.Folder) &&
                pair.Key.StartsWith(row.Folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                PlateStyle.Hash(Path.GetFileNameWithoutExtension(pair.Key)) == PlateStyle.Hash(name) &&
                (Path.GetExtension(pair.Key).Equals(".ydr", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(pair.Key).Equals(".yft", StringComparison.OrdinalIgnoreCase)));
            string path;
            wheelPreviewAssets.TryGetValue(WheelPreviewKey(row, name), out path);
            if (!File.Exists(path)) path = File.Exists(originalAsset.Value) ? originalAsset.Value : row.Archive != null || !String.IsNullOrEmpty(row.ArchivePath) ||
                extraWheelArchives.Any(source => source.ContainsWheel(name)) ? null : bundledWheelAssets.FirstOrDefault(file => File.Exists(file) &&
                (Path.GetExtension(file).Equals(".ydr", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".yft", StringComparison.OrdinalIgnoreCase)) &&
                PlateStyle.Hash(Path.GetFileNameWithoutExtension(file)) == PlateStyle.Hash(name));
            if (path == null && Directory.Exists(row.Folder))
                path = Directory.EnumerateFiles(row.Folder, "*.*", SearchOption.AllDirectories).FirstOrDefault(file =>
                    (Path.GetExtension(file).Equals(".ydr", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".yft", StringComparison.OrdinalIgnoreCase)) &&
                    PlateStyle.Hash(Path.GetFileNameWithoutExtension(file)) == PlateStyle.Hash(name));
            if (path == null && File.Exists(row.SourceName) && Path.GetFileNameWithoutExtension(row.SourceName).Equals(name, StringComparison.OrdinalIgnoreCase)) path = row.SourceName;
            if (path == null)
            {
                var source = row.Archive != null && row.Archive.ContainsWheel(name) ? row.Archive : null;
                if (source == null && File.Exists(row.ArchivePath)) source = await Task.Run(() => GameTextures.OpenRpf(row.ArchivePath));
                if (IsProjectWheel(row))
                {
                    // Standalone carcols can name models supplied by a separately
                    // imported RPF. Only unbound records may search those explicit
                    // project sources; a missing pinned source must never use GTA.
                    string extension = Path.GetExtension(row.SourceName ?? "");
                    bool metadataOnly = extension.Equals(".meta", StringComparison.OrdinalIgnoreCase) || extension.Equals(".xml", StringComparison.OrdinalIgnoreCase);
                    if (source == null && metadataOnly && row.Archive == null && String.IsNullOrEmpty(row.ArchivePath))
                        source = extraWheelArchives.AsEnumerable().Reverse().FirstOrDefault(candidate => candidate.ContainsWheel(name)) ??
                            (sourceArchives != null && sourceArchives.OriginRpf != null && sourceArchives.ContainsWheel(name) ? sourceArchives : null);
                    if (source == null || !source.ContainsWheel(name)) throw new FileNotFoundException(Ui.Text("Модель колеса не найдена в источнике проекта: ", "Wheel model not found in its project source: ") + name);
                }
                else source = source ?? extraWheelArchives.AsEnumerable().Reverse().FirstOrDefault(candidate => candidate.ContainsWheel(name)) ??
                    (sourceArchives != null && sourceArchives.ContainsWheel(name) ? sourceArchives : gameTextures != null && gameTextures.ContainsWheel(name) ? gameTextures : null);
                if (source == null) throw new FileNotFoundException(Ui.Text("Модель колеса не найдена: ", "Wheel model not found: ") + name);
                string folder = Path.Combine(Path.GetTempPath(), "EgorikaVehicle-" + Guid.NewGuid().ToString("N"));
                previewFolders.Add(folder);
                path = await Task.Run(() => source.ExportWheel(name, folder));
                row.Archive = source; row.ArchivePath = source.OriginRpf;
            }
            var textures = WheelTexturePaths(row, path, name);
            var siblings = new HashSet<string>(sourceScope == null ? Enumerable.Empty<string>() : sourceScope.Entries.Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);
            textures = textures.Where(file =>
            {
                string stem = Path.GetFileNameWithoutExtension(file);
                if (stem.EndsWith("+hi", StringComparison.OrdinalIgnoreCase)) stem = stem.Substring(0, stem.Length - 3);
                return PlateStyle.Hash(stem) == PlateStyle.Hash(name) || !siblings.Contains(stem);
            }).ToArray();
            if (context == wheelContextVersion) wheelPreviewAssets[WheelPreviewKey(row, name)] = path;
            return new WheelAsset { File = path, Textures = textures };
        }

        void RebuildWheelMeshes()
        {
            wheelMeshes = vehicle.Levels.Keys.ToDictionary(level => level, level => wheelFits.Values.SelectMany(fit =>
                fit.Meshes.ContainsKey(level) ? fit.Meshes[level].Where(piece => vehicle.Bones.ContainsKey(piece.Bone) &&
                    Vehicle.FrontWheel(vehicle.Bones[piece.Bone].Name) == (fit.Axle == 1)) : Enumerable.Empty<Vehicle.Piece>()).ToList());
        }

        void RestoreStockWheels(int axle)
        {
            if (axle == 0) wheelFits.Clear(); else wheelFits.Remove(axle);
            var remaining = wheelFits.Values.LastOrDefault();
            activeWheel = remaining == null ? null : remaining.Row;
            wheelFile = remaining == null ? null : remaining.Asset.File;
            fittedWheelName = remaining == null ? null : remaining.Name;
            wheelTextures = remaining == null ? new string[0] : remaining.Asset.Textures;
            RebuildWheelMeshes(); RefreshScene();
        }

        IEnumerable<Vehicle.Piece> WheelsAt(string level)
        {
            List<Vehicle.Piece> pieces;
            return wheelMeshes != null && wheelMeshes.TryGetValue(level, out pieces) ? pieces : Enumerable.Empty<Vehicle.Piece>();
        }

        XElement CaptureWheelSettings(bool includeCatalog = false, bool editorOnly = false)
        {
            var root = new XElement("wheelSettings", new XAttribute("axle", editorOnly ? 0 : wheelAxle), new XAttribute("variation", !editorOnly && wheelVariation), new XAttribute("modelName", editorOnly ? "" : fittedWheelName ?? ""), new XAttribute("previewCache", wheelPreviewScope));
            foreach (var path in pendingWheelArchives.Concat(extraWheelArchives.Select(source => source.OriginRpf)).Where(path => !String.IsNullOrEmpty(path)).Distinct(StringComparer.OrdinalIgnoreCase))
                root.Add(new XElement("archive", new XAttribute("path", path)));
            IEnumerable<WheelRow> catalog = wheelLibrary ?? wheelEdits;
            if (includeCatalog && wheelLibrary == null && wheelCatalogSnapshot != null)
                catalog = wheelCatalogSnapshot.Concat(wheelEdits).GroupBy(row => row.OriginKey ?? WheelArchiveKey(row) + "|" + row.SourceName + "|" + row.WheelName + "|" + row.Rear, StringComparer.OrdinalIgnoreCase).Select(group => group.Last());
            var rows = catalog.Concat(editorOnly ? Enumerable.Empty<WheelRow>() : wheelFits.Values.Select(fit => fit.Row))
                .Concat(editorOnly || activeWheel == null ? Enumerable.Empty<WheelRow>() : new[] { activeWheel }).Distinct()
                .Where(row => includeCatalog || row.Imported || row.Signature != row.InitialSignature || row == activeWheel || wheelFits.Values.Any(fit => fit.Row == row)).ToArray();
            foreach (var row in rows)
            {
                var item = new XElement("row", new XAttribute("category", row.CategoryIndex), new XAttribute("order", row.Order), new XAttribute("source", row.SourceName ?? ""),
                    new XAttribute("folder", row.Folder ?? ""), new XAttribute("rpf", WheelArchiveKey(row)),
                    new XAttribute("key", row.OriginKey ?? ""), new XAttribute("initial", row.InitialSignature ?? ""), new XAttribute("imported", row.Imported), new XAttribute("active", !editorOnly && row == activeWheel), row.ToXml(true));
                root.Add(item);
            }
            foreach (var fit in wheelFits.Values.Where(fit => !editorOnly))
                root.Add(new XElement("fit", new XAttribute("axle", fit.Axle), new XAttribute("row", Array.IndexOf(rows, fit.Row)),
                    new XAttribute("variation", fit.Variation), new XAttribute("modelName", fit.Name), new XAttribute("tyreState", (int)fit.TyreState), fit.PreviewRimRadius.HasValue ? new XAttribute("previewRimRadius", fit.PreviewRimRadius.Value) : null,
                    new XAttribute("asset", OriginalWheelAssetPath(fit.Asset.File)), fit.Asset.Textures.Select(path => new XElement("texture", OriginalWheelAssetPath(path)))));
            foreach (var document in wheelDocuments) root.Add(new XElement("document", new XAttribute("source", document.Key), new XElement(document.Value.Root)));
            foreach (var model in wheelModelPool.Values) root.Add(WheelModelState("model", model));
            foreach (var pair in wheelSlotOrigins) { var node = WheelModelState("slot", pair.Value); node.SetAttributeValue("recordSlot", pair.Key); root.Add(node); }
            return root;
        }

        async Task RestoreWheelSettings(XElement root, string model, string[] textures, string[] assets, Dictionary<string, string> origins)
        {
            var settings = root.Element("wheelSettings");
            if (settings == null) return;
            Guid cacheId; if (Guid.TryParse((string)settings.Attribute("previewCache"), out cacheId)) wheelPreviewScope = cacheId.ToString("N");
            foreach (var node in settings.Elements("model")) { var modelRow = ReadWheelModelState(node); wheelModelPool[WheelModelKey(modelRow, modelRow.WheelName)] = modelRow; }
            foreach (var node in settings.Elements("slot")) { string key = (string)node.Attribute("recordSlot"); if (!String.IsNullOrEmpty(key)) wheelSlotOrigins[key] = ReadWheelModelState(node); }
            pendingWheelArchives.AddRange(settings.Elements("archive").Select(node => (string)node.Attribute("path")).Where(path => !String.IsNullOrWhiteSpace(path)));
            bundledWheelAssets.AddRange(assets.Where(File.Exists));
            foreach (var pair in origins) wheelAssetLocations[pair.Key] = pair.Value;
            wheelAxle = Math.Max(0, Math.Min(2, (int?)settings.Attribute("axle") ?? 0)); wheelVariation = (bool?)settings.Attribute("variation") == true;
            foreach (var item in settings.Elements("row"))
            {
                int category = (int?)item.Attribute("category") ?? -1;
                var wrapper = new XElement("CVehicleModelInfoVarGlobal", new XElement("Wheels", new XElement("Item", new XElement(item.Element("Item")))));
                var row = WheelCatalog.Read(new XDocument(wrapper), (string)item.Attribute("source") ?? "").Single();
                row.CategoryIndex = category; row.Folder = (string)item.Attribute("folder"); row.ArchivePath = (string)item.Attribute("rpf");
                row.Order = (int?)item.Attribute("order") ?? wheelEdits.Count;
                row.OriginKey = (string)item.Attribute("key"); row.InitialSignature = (string)item.Attribute("initial");
                row.Imported = (bool?)item.Attribute("imported") == true;
                if (IsGameWheel(row)) { row.ArchivePath = "GTA"; row.Archive = gameTextures; }
                wheelEdits.Add(row);
                if ((bool?)item.Attribute("active") == true) activeWheel = row;
            }
            foreach (var document in settings.Elements("document"))
                wheelDocuments[(string)document.Attribute("source") ?? ""] = new XDocument(new XElement(document.Elements().First()));
            foreach (var node in settings.Elements("fit"))
            {
                int index = (int?)node.Attribute("row") ?? -1, axle = (int?)node.Attribute("axle") ?? 0;
                if (index < 0 || index >= wheelEdits.Count || axle < 1 || axle > 2) throw new InvalidDataException("Invalid wheel axle setting.");
                Func<string, string> locate = original => { string stored; return original != null && origins.TryGetValue(original, out stored) ? stored : original; };
                var asset = new WheelAsset { File = locate((string)node.Attribute("asset")), Textures = node.Elements("texture").Select(item => locate(item.Value)).ToArray() };
                if (!File.Exists(asset.File) || asset.Textures.Any(path => !File.Exists(path))) throw new InvalidDataException("Missing wheel axle assets.");
                var ownerVehicle = vehicle;
                double? radius = (double?)node.Attribute("previewRimRadius") ?? (double?)node.Attribute("rimCutaway");
                int state = (int?)node.Attribute("tyreState") ?? (node.Attribute("rimCutaway") == null ? 0 : 2);
                if (state < 0 || state > 2 || radius.HasValue && (Double.IsNaN(radius.Value) || Double.IsInfinity(radius.Value) || radius <= 0 || radius > 10) || state > 0 && !radius.HasValue) throw new InvalidDataException("Invalid wheel tyre preview settings.");
                var fit = new WheelFit { Row = wheelEdits[index], Axle = axle, Variation = (bool?)node.Attribute("variation") == true, PreviewRimRadius = radius, TyreState = (TyrePreviewState)state,
                    Name = (string)node.Attribute("modelName"), Asset = asset,
                    Meshes = await Task.Run(() => ownerVehicle.BuildWheelPreview(asset.File, asset.Textures, axle, radius, (TyrePreviewState)state)) };
                if (wheelFits.Values.Any(other => other.Row.CategoryIndex != fit.Row.CategoryIndex)) throw new InvalidDataException("Wheel axles use different categories.");
                wheelFits[axle] = fit;
                wheelPreviewAssets[WheelPreviewKey(fit.Row, fit.Name)] = asset.File;
            }
            if (wheelFits.Count > 0)
            {
                var fit = wheelFits.Values.FirstOrDefault(item => item.Row == activeWheel) ?? wheelFits.Values.Last();
                activeWheel = fit.Row; wheelFile = fit.Asset.File; wheelTextures = fit.Asset.Textures; fittedWheelName = fit.Name;
                RebuildWheelMeshes();
            }
            else if (activeWheel != null && File.Exists(model))
            {
                var ownerVehicle = vehicle;
                wheelMeshes = await Task.Run(() => ownerVehicle.BuildWheelPreview(model, textures, wheelAxle));
                wheelFile = model; wheelTextures = textures;
                fittedWheelName = (string)settings.Attribute("modelName");
                if (String.IsNullOrEmpty(fittedWheelName)) fittedWheelName = wheelVariation ? activeWheel.WheelVariation : activeWheel.WheelName;
                wheelPreviewAssets[WheelPreviewKey(activeWheel, fittedWheelName)] = model;
                foreach (int axle in wheelAxle == 0 ? new[] { 1, 2 } : new[] { wheelAxle })
                    wheelFits[axle] = new WheelFit { Axle = axle, Row = activeWheel, Name = fittedWheelName, Variation = wheelVariation,
                        Asset = new WheelAsset { File = model, Textures = textures }, Meshes = wheelMeshes };
                RebuildWheelMeshes();
            }
            QueueWheelAutosave();
        }

        bool CommitWheelEdits()
        {
            foreach (var commit in wheelPendingCommits.ToArray()) commit();
            return true;
        }

        IEnumerable<string> WheelProjectAssets()
        {
            foreach (var fit in wheelFits.Values)
                foreach (var path in new[] { fit.Asset.File }.Concat(fit.Asset.Textures)) if (!String.IsNullOrWhiteSpace(path)) yield return path;
            foreach (string path in bundledWheelAssets.Where(path=>!String.IsNullOrWhiteSpace(path))) yield return path;
            foreach (var group in (wheelLibrary ?? wheelEdits).Where(row => row.Imported && Directory.Exists(row.Folder)).GroupBy(row => row.Folder, StringComparer.OrdinalIgnoreCase))
            {
                var names = new HashSet<uint>(group.SelectMany(row => new[] { row.WheelName, row.WheelVariation }).Where(name => !String.IsNullOrWhiteSpace(name)).Select(PlateStyle.Hash));
                var models = VehicleCatalog.FromFolder(group.Key, SearchOption.AllDirectories);
                var assets = Directory.EnumerateFiles(group.Key, "*.*", SearchOption.AllDirectories).Where(path =>
                    new[] { ".ydr", ".yft", ".ytd" }.Contains(Path.GetExtension(path).ToLowerInvariant())).ToArray();
                var directories = new HashSet<string>(assets.Where(path => names.Contains(PlateStyle.Hash(Path.GetFileNameWithoutExtension(path))))
                    .Select(Path.GetDirectoryName), StringComparer.OrdinalIgnoreCase);
                foreach (var path in assets)
                {
                    string stem = Path.GetFileNameWithoutExtension(path), baseName = stem.EndsWith("+hi", StringComparison.OrdinalIgnoreCase) ? stem.Substring(0, stem.Length - 3) : stem;
                    if (names.Contains(PlateStyle.Hash(stem)) || Path.GetExtension(path).Equals(".ytd", StringComparison.OrdinalIgnoreCase) &&
                        directories.Contains(Path.GetDirectoryName(path)) && !models.Contains(baseName)) yield return path;
                }
            }
        }

        string OriginalWheelAssetPath(string path)
        {
            return wheelAssetLocations.FirstOrDefault(pair => String.Equals(pair.Value, path, StringComparison.OrdinalIgnoreCase)).Key ?? path;
        }

        static string WheelPreviewKey(WheelRow row, string name)
        {
            return (row.OriginKey ?? row.SourceName ?? "") + "|" + PlateStyle.Hash(name).ToString("X8");
        }
    }
}
