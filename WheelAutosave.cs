using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        List<WheelRow> wheelCatalogSnapshot;
        bool wheelRestoreNeedsGame, wheelSnapshotComplete, wheelAutosaveEnabled, restoringWheelAutosave, wheelEditStandalone;
        int wheelAutosaveRevision, wheelAutosaveScheduled, wheelAutosaveSaved;
        DispatcherTimer wheelAutosaveTimer;
        Task<bool> wheelAutosaveWrite = Task.FromResult(true);
        string WheelAutosavePath { get { return Path.Combine(StudioPaths.Root, "settings", "wheel-session.xml"); } }

        void InitializeWheelAutosave()
        {
            if (wheelAutosaveEnabled || sessionLock == null) return;
            wheelAutosaveEnabled = true;
            wheelAutosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            wheelAutosaveTimer.Tick += async (s, e) =>
            {
                wheelAutosaveTimer.Stop();
                if (loading || applyingHistory) { wheelAutosaveTimer.Start(); return; }
                await SaveWheelAutosave();
            };
            Closed += (s, e) => wheelAutosaveTimer.Stop();
        }

        void QueueWheelAutosave()
        {
            if (tutorialSandbox) return;
            if (projectSwitching || !wheelAutosaveEnabled || restoringWheelAutosave) return;
            wheelAutosaveRevision++; wheelEditStandalone = vehicle == null;
            wheelAutosaveTimer.Stop(); wheelAutosaveTimer.Start();
        }

        void FlushWheelAutosaveBeforeReset()
        {
            if (!projectSwitching && wheelAutosaveEnabled && !restoringWheelAutosave && wheelAutosaveRevision != wheelAutosaveSaved)
            { var pending = SaveWheelAutosave(); }
        }

        async Task<bool> SaveWheelAutosave()
        {
            if (tutorialSandbox) return true;
            if (!wheelAutosaveEnabled || restoringWheelAutosave) return true;
            try
            {
            CommitWheelEdits();
            if (wheelAutosaveRevision == wheelAutosaveSaved || wheelAutosaveScheduled == wheelAutosaveRevision) return await wheelAutosaveWrite;
            wheelAutosaveTimer.Stop();
            int revision = wheelAutosaveRevision;
            var state = new XElement("EgorikaWheelSession", new XAttribute("version", 1), new XAttribute("standalone", wheelEditStandalone),
                new XAttribute("completeCatalog", wheelLibrary != null || wheelSnapshotComplete), new XAttribute("game", gameTextures != null || (wheelLibrary ?? wheelCatalogSnapshot ?? wheelEdits).Any(IsGameWheel)), CaptureWheelSettings(true, true));
            string xml = new XDocument(state).ToString(), path = WheelAutosavePath;
            var previous = wheelAutosaveWrite;
            wheelAutosaveScheduled = revision;
            wheelAutosaveWrite = WriteWheelAutosave(previous, path, xml);
            bool success = await wheelAutosaveWrite;
            if (success) wheelAutosaveSaved = Math.Max(wheelAutosaveSaved, revision);
            else if (wheelAutosaveScheduled == revision) wheelAutosaveScheduled = -1;
            return success;
            }
            catch (Exception ex) { wheelAutosaveScheduled = -1; status.Text = Ui.Text("Не удалось сохранить пак колёс: ", "Could not autosave the wheel pack: ") + ex.Message; return false; }
        }

        async Task<bool> WriteWheelAutosave(Task<bool> previous, string path, string xml)
        {
            await previous;
            try
            {
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)); string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temporary, xml, new UTF8Encoding(false));
                        if (File.Exists(path))
                        {
                            bool valid = true;
                            try { ReadWheelAutosave(path); } catch (XmlException) { valid = false; } catch (InvalidDataException) { valid = false; } catch (FormatException) { valid = false; }
                            if (valid) File.Replace(temporary, path, path + ".bak");
                            else { File.Move(path, path + ".invalid-" + Guid.NewGuid().ToString("N")); File.Move(temporary, path); }
                        }
                        else File.Move(temporary, path);
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                });
                return true;
            }
            catch (Exception ex) { status.Text = Ui.Text("Не удалось сохранить пак колёс: ", "Could not autosave the wheel pack: ") + ex.Message; return false; }
        }

        static XElement ReadWheelAutosave(string path)
        {
            XElement root;
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 32 * 1024 * 1024 })) root = XElement.Load(reader);
            if (root.Name != "EgorikaWheelSession" || (int?)root.Attribute("version") != 1 || root.Element("wheelSettings") == null) throw new InvalidDataException("Invalid wheel session.");
            var rows = root.Element("wheelSettings").Elements("row").ToArray();
            if (rows.Length > 30000 || rows.Any(row => (int?)row.Attribute("category") < -1 || (int?)row.Attribute("category") > 12 || row.Element("Item") == null || String.IsNullOrWhiteSpace((string)row.Element("Item").Element("wheelName")))) throw new InvalidDataException("Invalid wheel session records.");
            // A wheel-only session never activates fitted wheels or any vehicle state.
            root.Element("wheelSettings").Elements("fit").Remove();
            foreach (var row in rows) row.SetAttributeValue("active", false);
            return root;
        }

        async Task<bool> RestoreWheelAutosave()
        {
            if (!wheelAutosaveEnabled) return false;
            foreach (string path in new[] { WheelAutosavePath, WheelAutosavePath + ".bak" })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var state = await Task.Run(() => ReadWheelAutosave(path));
                    restoringWheelAutosave = true;
                    ResetWheelSettings();
                    await RestoreWheelSettings(state, null, new string[0], new string[0], new Dictionary<string, string>());
                    wheelCatalogSnapshot = wheelEdits.ToList();
                    wheelSnapshotComplete = (bool?)state.Attribute("completeCatalog") == true;
                    wheelRestoreNeedsGame = (bool?)state.Attribute("game") == true && (bool?)state.Attribute("completeCatalog") != true;
                    wheelLibrary = (bool?)state.Attribute("completeCatalog") == true ? wheelCatalogSnapshot.ToList() : null;
                    wheelEdits.RemoveAll(row => !row.Imported && row.Signature == row.InitialSignature);
                    wheelCatalogRevision++; wheelMetaRevision++;
                    wheelAutosaveRevision = wheelAutosaveScheduled = wheelAutosaveSaved = 0;
                    status.Text = Ui.Text("Пак колёс восстановлен.", "Wheel pack restored.");
                    return (bool?)state.Attribute("standalone") == true && (!File.Exists(SessionPath) || File.GetLastWriteTimeUtc(WheelAutosavePath) >= File.GetLastWriteTimeUtc(SessionPath));
                }
                catch (Exception ex)
                {
                    ResetWheelSettings(); status.Text = Ui.Text("Не удалось восстановить пак колёс: ", "Could not restore the wheel pack: ") + ex.Message;
                }
                finally { restoringWheelAutosave = false; }
            }
            return false;
        }
    }
}
