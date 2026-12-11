using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        string wheelPreviewScope = Guid.NewGuid().ToString("N");
        readonly Dictionary<uint, WheelRow> wheelReplacements = new Dictionary<uint, WheelRow>();
        int wheelReplacementContext = -1, wheelReplacementRevision = -1;
        Task<GameTextures> wheelGameLoading;

        static bool IsGameWheel(WheelRow row)
        {
            return row.Archive != null && row.Archive.OriginRpf == null ||
                String.Equals(row.ArchivePath, "GTA", StringComparison.OrdinalIgnoreCase) ||
                row.OriginKey != null && row.OriginKey.StartsWith("GTA|", StringComparison.OrdinalIgnoreCase);
        }

        static string WheelArchiveKey(WheelRow row)
        {
            return IsGameWheel(row) ? "GTA" : row.Archive == null ? row.ArchivePath ?? "" : row.Archive.OriginRpf ?? "";
        }

        static bool IsProjectWheel(WheelRow row)
        {
            return !IsGameWheel(row) && (row.Imported || row.Archive != null || !String.IsNullOrEmpty(row.ArchivePath) || !String.IsNullOrEmpty(row.Folder));
        }

        WheelRow ProjectWheelSource(WheelRow fallback, string name)
        {
            if (wheelReplacementContext != wheelContextVersion || wheelReplacementRevision != wheelCatalogRevision)
            {
                wheelReplacements.Clear();
                foreach (var row in (wheelLibrary ?? wheelEdits).Concat(wheelEdits).Where(IsProjectWheel))
                    foreach (string model in new[] { row.WheelName, row.WheelVariation }.Where(value => !String.IsNullOrWhiteSpace(value)))
                    {
                        var source = row.Copy(); source.WheelName = model; source.WheelVariation = "";
                        wheelReplacements[PlateStyle.Hash(model)] = source;
                    }
                wheelReplacementContext = wheelContextVersion; wheelReplacementRevision = wheelCatalogRevision;
            }
            WheelRow replacement;
            if (!String.IsNullOrWhiteSpace(name) && wheelReplacements.TryGetValue(PlateStyle.Hash(name), out replacement)) return replacement;
            if (IsGameWheel(fallback))
                foreach (var archive in extraWheelArchives.AsEnumerable().Reverse().Concat(sourceArchives == null ? Enumerable.Empty<GameTextures>() : new[] { sourceArchives }))
                    if (archive.OriginRpf != null && archive.ContainsWheel(name))
                    {
                        var source = fallback.Copy(); source.Archive = archive; source.ArchivePath = archive.OriginRpf; source.SourceName = archive.OriginRpf; source.Folder = null; source.Imported = true; source.OriginKey = archive.OriginRpf + "|replacement|" + name; return source;
                    }
            return fallback;
        }

        async Task EnsureWheelGame()
        {
            if (gameTextures != null) return;
            if (tutorialSandbox) throw new InvalidOperationException("The local tutorial example is unavailable.");
            string setting = StudioPaths.Setting("gta-folder.txt"), path = File.Exists(setting) ? File.ReadAllText(setting).Trim() : null;
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException(Ui.Text("Задайте путь GTA V в настройках.", "Set the GTA V folder in Settings."));
            wheelGameLoading = LoadGameArchives(path);
            var game = await wheelGameLoading;
            gameTextures = game; gameFolder = path;
            foreach (var row in (wheelLibrary ?? wheelEdits).Concat(wheelModelPool.Values).Where(IsGameWheel)) row.Archive = game;
            wheelMetaRevision++; UpdateAreaCopies();
        }

        async Task RefreshFittedWheelSources()
        {
            if (vehicle == null) return;
            int context = wheelContextVersion;
            foreach (var fit in wheelFits.Values.ToArray())
            {
                if (context != wheelContextVersion) return;
                await PreviewWheel(fit.Row, fit.Axle, fit.Variation, fit.PreviewRimRadius, () => context == wheelContextVersion, fit.TyreState);
            }
        }
    }
}
