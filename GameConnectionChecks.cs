using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckGameConnection(List<string> lines)
        {
            string game = Environment.GetEnvironmentVariable("SENTINEL_CHECK_CHARACTER_GAME");
            string pack = Environment.GetEnvironmentVariable("SENTINEL_CHECK_MATERIAL_PACK");
            if (!Directory.Exists(game) || !Directory.Exists(pack)) return;
            string local = StudioPaths.Setting("gta-folder.txt"), backup = StudioPaths.GameFolderBackup;
            var oldLocal = File.Exists(local) ? File.ReadAllBytes(local) : null;
            var oldBackup = File.Exists(backup) ? File.ReadAllBytes(backup) : null;
            var view = new Viewer { packageFolder = pack };
            try
            {
                string stream = Path.Combine(pack, "stream"), meta = Path.Combine(pack, "data", "carcols.meta");
                var original = File.ReadAllBytes(meta);
                view.Load(Path.Combine(stream, "astron.yft"), Path.Combine(stream, "astron_hi.yft"), Directory.GetFiles(stream, "*.ytd"), null, meta, Path.Combine(pack, "data", "carvariations.meta"));
                view.EnsureEditBaseline();
                var editor = view.tuningEditor;
                var part = editor.PreviewParts.First(p => p.Model == "astrone_liv4"); part.Label = "UNSAVED_GAME_CONNECT";
                view.RecordEditHistory();
                view.PreviewTuning(part, editor.PreviewParts, meta);
                view.frontStance.Camber = -4; view.paintFields[1].Text = "#123456"; view.ApplyPaint();
                var variations = view.EnsureVehicleMetadata(); variations.Variation.Element("lightSettings").SetAttributeValue("value", "123");
                view.RecordEditHistory();
                var before = view.CaptureEditState(); int steps = view.editSteps.Count, cursor = view.editCursor;
                var document = editor.CaptureProject(); string path = view.projectPath; var oldVehicle = view.vehicle;
                bool result = false; CompleteProjectCheck(async () => { result = await view.ConnectGameFolder(game); });
                if (!result) throw new InvalidOperationException("Connect with pending edits failed: " + view.status.Text);
                if (!Object.ReferenceEquals(view.tuningEditor, editor) || Object.ReferenceEquals(view.vehicle, oldVehicle) || view.projectPath != path || view.sourceArchives != null || view.packageFolder != pack) throw new InvalidOperationException("Game connection replaced editor/project/source context.");
                if (!XNode.DeepEquals(document, editor.CaptureProject()) || !XNode.DeepEquals(before.Xml, view.CaptureEditState().Xml) || steps != view.editSteps.Count || cursor != view.editCursor)
                { before.Xml.Save(Path.Combine(StudioPaths.Root, "connect-before.xml")); view.CaptureEditState().Xml.Save(Path.Combine(StudioPaths.Root, "connect-after.xml")); throw new InvalidOperationException("Game connection lost unsaved XML, active parts, paint, stance or edit history (" + steps + "/" + view.editSteps.Count + ", " + cursor + "/" + view.editCursor + ")."); }
                if (view.vehicle.PreviewLivery(view.vehicle.Levels["_hi.yft"].First(p => p.LiveryMesh != null)) == null) throw new InvalidOperationException("Game connection lost active livery.");
                if (!File.ReadAllBytes(meta).SequenceEqual(original)) throw new InvalidOperationException("Game connection wrote original carcols.");
                if (File.ReadAllText(backup).Trim() != game) throw new InvalidOperationException("GTA folder was not stored in persistent client profile.");
                File.Delete(local);
                if (SavedGameFolder() != game || !File.Exists(local)) throw new InvalidOperationException("Missing installation-local GTA path was not recovered.");
                File.WriteAllText(local, "");
                if (SavedGameFolder() != game) throw new InvalidOperationException("Blank installation-local GTA path was not recovered.");
                var snapshot = view.CaptureEditState(); var vehicle = view.vehicle;
                CompleteProjectCheck(async () => { result = await view.ConnectGameFolder(Path.Combine(StudioPaths.Root, "missing-game")); });
                if (result || view.vehicle != vehicle || !XNode.DeepEquals(snapshot.Xml, view.CaptureEditState().Xml) || SavedGameFolder() != game || view.loading || !view.IsEnabled) throw new InvalidOperationException("Failed archive connection changed edits, selected path or UI state.");
                lines.Add("GTA connection: actual game indexed without replacing live editor; unsaved carcols/carvariations, active livery, RGB, stance, source context and undo history preserved; originals unchanged; missing/blank local path restored from channel profile; failure retains prior state.");
            }
            finally
            {
                view.Close();
                if (oldLocal == null) { if (File.Exists(local)) File.Delete(local); } else File.WriteAllBytes(local, oldLocal);
                if (oldBackup == null) { if (File.Exists(backup)) File.Delete(backup); } else File.WriteAllBytes(backup, oldBackup);
            }
        }
    }
}
