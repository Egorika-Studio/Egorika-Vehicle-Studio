using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckVehiclePackValidation(VehiclePackItem[] original, string folder, List<string> lines)
        {
            var items = VehiclePackConflicts.Snapshot(original);
            items[0].Id = "first"; items[1].Id = "second";
            if (VehiclePackConflicts.CheckMetadata(items).Count != 0) throw new InvalidDataException("Identical shared handling/layout/light definitions were reported as conflicts.");
            items[1].Meta["handling.meta"].Descendants("handlingName").Single().Value = "shared";
            items[1].Meta["handling.meta"].Descendants("fMass").Single().SetAttributeValue("value", "900");
            items[1].Meta["carcols.meta"].Descendants("Kits").Single().Element("Item").Element("id").SetAttributeValue("value", "0901");
            var issues = VehiclePackConflicts.CheckMetadata(items);
            var handling = issues.Single(issue => issue.Location.StartsWith("handling.meta", StringComparison.Ordinal));
            if (handling.OwnerIds.Length != 2 || !handling.OwnerIds.Contains("first") || !handling.OwnerIds.Contains("second") || !handling.Vehicles.Contains("sentinel5") || !handling.Vehicles.Contains("packtest") || !handling.Message.Contains("fMass/@value: 1200 ↔ 900")) throw new InvalidDataException("Pack conflict omitted owners, field or before/after values.");
            if (!issues.Any(issue => issue.Location == "carcols.meta/Kits/id 901" && issue.OwnerIds.Length == 2)) throw new InvalidDataException("Pack kit ID collision was not normalized or attributed.");
            if (VehiclePackConflicts.CheckMetadata(new[] { items[0] }).Count != 0) throw new InvalidDataException("Removed vehicles left stale conflicts.");
            var duplicate = VehiclePackConflicts.Snapshot(items); duplicate[1].Name = "SENTINEL5";
            if (!VehiclePackConflicts.CheckMetadata(duplicate).Any(issue => issue.Location == "modelName" && issue.Vehicles.Contains("[1]") && issue.Vehicles.Contains("[2]"))) throw new InvalidDataException("Duplicate model names were not distinguished in the report.");
            var index = new VehiclePackGameIndex();
            var stock = VehiclePackConflicts.Definitions(new[] { items[0] }).Single(d => d.Kind == "handling.meta");
            string key = VehiclePackConflicts.DefinitionKey(stock); index.Definitions[key] = stock; index.Sources[key] = "game/test/handling.meta";
            index.References.UnionWith(VehiclePackConflicts.Definitions(items).Select(d => d.Kind + "|" + d.Section + "|" + d.Key));
            index.KitIds["901"] = new List<string> { "901_other_modkit" }; index.Assets["sentinel5.yft"] = "patchday/vehicles.rpf/sentinel5.yft";
            var gameIssues = VehiclePackValidation.CheckGame(items, index, CancellationToken.None);
            if (!gameIssues.Any(issue => issue.GameOverride && issue.Vehicles.Contains("packtest") && issue.Vehicles.Contains("game/test/handling.meta")) || !gameIssues.Any(issue => issue.Location == "carcols.meta/Kits/id 901") || !gameIssues.Any(issue => issue.GameOverride && !issue.Error && issue.Location == "stream/sentinel5.yft")) throw new InvalidDataException("Game comparison missed metadata overrides, kit IDs or replacement assets, or treated an intended streaming replacement as an error.");
            var incomplete = VehiclePackConflicts.Snapshot(items); incomplete[1].Meta.Remove("handling.meta"); incomplete[0].Meta.Remove("handling.meta");
            var missing = VehiclePackValidation.CheckStructure(incomplete, new VehiclePackGameIndex(), true, CancellationToken.None);
            if (!missing.Any(issue => issue.Location.EndsWith("/handlingId", StringComparison.Ordinal) && !issue.Info && issue.Message.Contains("SHARED"))) throw new InvalidDataException("RPF missing handling reference was not diagnosed.");
            var external = VehiclePackValidation.CheckStructure(incomplete, null, false, CancellationToken.None);
            if (!external.Any(issue => issue.Location.EndsWith("/handlingId", StringComparison.Ordinal) && issue.Info)) throw new InvalidDataException("FiveM unresolved external definitions must be unverified, not assumed absent from stock game.");
            var noGame = VehiclePackValidation.Preflight(items, null, true, CancellationToken.None);
            if (!noGame.Any(issue => issue.Location == "GTA V" && issue.Info)) throw new InvalidDataException("Missing game installation was silently treated as a clean RPF check.");
            var noProject = new VehiclePackItem { Id = "unreadable", Name = "unreadable", Project = Path.Combine(folder, "not-saved.egvehicle") };
            if (!VehiclePackConflicts.Check(new[] { noProject }, true, CancellationToken.None).Any(issue => issue.Info && issue.Location == "assets")) throw new InvalidDataException("Unreadable project did not mark the check incomplete.");
            var assetItems = new[] { new VehiclePackItem { Id = "a", Name = "asset_a", Project = Path.Combine(folder, "asset-a.egvehicle") }, new VehiclePackItem { Id = "b", Name = "asset_b", Project = Path.Combine(folder, "asset-b.egvehicle") } };
            for (int i = 0; i < 2; i++) using (var zip = ZipFile.Open(assetItems[i].Project, ZipArchiveMode.Create))
            {
                using (var output = zip.CreateEntry("project.xml").Open()) new XElement("EgorikaVehicleProject", Attr("model", "assets/shared.yft")).Save(output);
                using (var output = zip.CreateEntry("assets/shared.yft").Open()) output.WriteByte(1);
            }
            if (VehiclePackConflicts.Check(assetItems, true, CancellationToken.None).Count != 0) throw new InvalidDataException("Byte-identical shared assets were flagged.");
            using (var zip = ZipFile.Open(assetItems[1].Project, ZipArchiveMode.Update)) { zip.GetEntry("assets/shared.yft").Delete(); using (var output = zip.CreateEntry("assets/shared.yft").Open()) { output.WriteByte(2); output.WriteByte(3); } }
            File.SetLastWriteTimeUtc(assetItems[1].Project, DateTime.UtcNow.AddSeconds(2));
            var binary = VehiclePackConflicts.Check(assetItems, true, CancellationToken.None).Single();
            if (binary.Location != "stream/shared.yft" || binary.OwnerIds.Length != 2) throw new InvalidDataException("Modified asset cache was stale or binary collision omitted both vehicles.");
            using (var cancel = new CancellationTokenSource()) { cancel.Cancel(); bool cancelled = false; try { VehiclePackConflicts.Check(items, true, cancel.Token); } catch (OperationCanceledException) { cancelled = true; } if (!cancelled) throw new InvalidDataException("Pack validation ignored cancellation."); }
            lines.Add("Pack validation: both car owners and field/value differences; identical shared definitions/files accepted; normalized kit IDs; duplicate model identities; removed-car refresh; missing project/reference diagnostics; RPF game override/asset checks; FiveM external references; cache invalidation and cancellation passed.");
            string gamePath = Environment.GetEnvironmentVariable("SENTINEL_CHECK_PACK_GAME");
            if (Directory.Exists(gamePath))
            {
                var game = new GameTextures(gamePath); var watch = System.Diagnostics.Stopwatch.StartNew();
                var actual = game.ReadVehiclePackGameIndex(items, CancellationToken.None);
                if (actual.Files == 0 || !actual.Assets.ContainsKey("comet7.yft") || !actual.References.Any(name => name.StartsWith("handling.meta|HandlingData|", StringComparison.Ordinal))) throw new InvalidDataException("Installed game index is incomplete or empty.");
                var replacements = VehiclePackValidation.CheckGame(items, actual, CancellationToken.None);
                if (!Object.ReferenceEquals(actual, game.ReadVehiclePackGameIndex(items, CancellationToken.None))) throw new InvalidDataException("Repeated game checks rebuilt an unchanged index.");
                var fiveMGame = VehiclePackValidation.Preflight(items, game, false, CancellationToken.None, true);
                if (!fiveMGame.Any(issue => issue.GameOverride && issue.Vehicles.Contains("GTA V"))) throw new InvalidDataException("FiveM export did not compare with installed game assets/metadata.");
                lines.Add("Pack RPF game index: " + actual.Files + " metadata files, " + actual.Skipped + " skipped; " + actual.Assets.Count + " assets; patchday comet7 found; checks took " + watch.ElapsedMilliseconds + " ms; warnings " + replacements.Count + ".");
            }
        }
    }
}
