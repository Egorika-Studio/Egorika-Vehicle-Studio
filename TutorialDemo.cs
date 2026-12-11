using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        bool tutorialSandbox;
        string tutorialScratch;
        bool tutorialInPlace;
        ProjectSwitch tutorialReturn;
        TaskCompletionSource<bool> tutorialEndSignal;
        bool tutorialAreaSavePending, tutorialWheelSavePending;
        Action tutorialPackReturn;
        bool tutorialRestoring;
        string tutorialCheckProgress;
        readonly Dictionary<string, FrameworkElement> tutorialWheelReturns = new Dictionary<string, FrameworkElement>();
        void TutorialTrace(string message) { if (tutorialCheckProgress != null) File.AppendAllText(tutorialCheckProgress, message + Environment.NewLine); }
        bool tutorialDemoClosed, tutorialLoading, tutorialWaiting, tutorialPackPreparing;
        TaskCompletionSource<bool> tutorialResourceWaitEnd;
        string tutorialWindowKey;
        Window tutorialAux;
        TuningEditor.Part tutorialParent, tutorialChild;
        string tutorialActionResult;
        string tutorialResourceFailure;
        string tutorialStepUnavailable;
        WheelPackPanel tutorialWheelPanel;

        sealed partial class WheelPackPanel
        {
            string tutorialVariation;
            internal bool TutorialWheelReady { get { return selected != null && selected.CategoryIndex >= 0; } }
            internal string TutorialVariation { get { return selected == null ? null : selected.WheelVariation; } }
            internal void DemonstrateTutorialWheel(bool link)
            {
                if (!owner.tutorialSandbox || !TutorialWheelReady) return;
                if (!String.IsNullOrEmpty(selected.WheelVariation)) tutorialVariation = selected.WheelVariation;
                if (link && String.IsNullOrEmpty(tutorialVariation)) return;
                ReplaceModel(selected, true, link ? tutorialVariation : "", selected);
                owner.tutorialActionResult = selected.WheelName + " · wheelVariation = " + (String.IsNullOrEmpty(selected.WheelVariation) ? "∅" : selected.WheelVariation);
                owner.ShowTutorialStep();
            }
        }

        void LaunchTutorial(TutorialCourse course)
        {
            if (loading || applyingHistory || closingSession) return;
            if (tutorialSandbox)
            {
                if (tutorialEndSignal == null || tutorialEndSignal.Task.IsCompleted) tutorialEndSignal = new TaskCompletionSource<bool>();
                StartTutorial(course);
            }
            else LaunchTutorialExample(course);
        }

        void LaunchProjectTutorial(TutorialCourse course)
        {
            if (loading || applyingHistory || closingSession || tutorialLoading || tutorialPackPreparing) return;
            if (tutorialInPlace) EndInPlaceTutorial();
            StartTutorial(course);
        }

        void EndTutorialOverview()
        {
            RemoveTutorial();
            if (tutorialEndSignal != null) tutorialEndSignal.TrySetResult(true);
        }

        async void LaunchTutorialExample(TutorialCourse course)
        {
            if (!tutorialSandbox && (loading || applyingHistory || closingSession)) return;
            if (tutorialSandbox) { StartTutorial(course); return; }
            CaptureTutorialPendingBones();
            tutorialReturnPlayback = tutorialClockPlayback == null ? null : tutorialClockPlayback.IsChecked;
            if (tutorialClockPlayback != null) tutorialClockPlayback.IsChecked = false;
            RemoveTutorial();
            tutorialReturn = BeginProjectSwitch();
            projectSwitching = true;
            tutorialInPlace = tutorialSandbox = true;
            tutorialResourceFailure = tutorialStepUnavailable = null;
            tutorialScratch = Path.Combine(Path.GetTempPath(), "EgorikaTutorial-" + Guid.NewGuid().ToString("N"));
            if (tutorialEndSignal == null || tutorialEndSignal.Task.IsCompleted) tutorialEndSignal = new TaskCompletionSource<bool>();
            tutorialAreaSavePending = areaSaveTimer != null && areaSaveTimer.IsEnabled;
            tutorialWheelSavePending = wheelAutosaveTimer != null && wheelAutosaveTimer.IsEnabled;
            if (areaSaveTimer != null) areaSaveTimer.Stop();
            if (wheelAutosaveTimer != null) wheelAutosaveTimer.Stop();
            var pack = vehiclePack.ToArray(); var packName = vehiclePackName;
            var oldPackWindow = vehiclePackWindow; var oldPackList = vehiclePackList; var oldPackSearch = packSearch; var oldPackFilter = packClassFilter; var oldPackStatus = packCheckStatus;
            var oldMaterials = materialDiagnosticsWindow; var oldMetadata = gameMetadataBrowser; var oldCheck = packCheckWindow; var oldCheckGrid = packCheckGrid; var oldCheckSummary = packCheckSummary;
            var visible = OwnedWindows.Cast<Window>().Where(w => w.IsVisible && !floatingPanes.Contains(w)).ToArray();
            foreach (var window in visible) window.Hide();
            vehiclePackWindow = null; vehiclePackList = null; materialDiagnosticsWindow = null; gameMetadataBrowser = null; packCheckWindow = null;
            tutorialPackReturn = () =>
            {
                vehiclePack.Clear(); vehiclePack.AddRange(pack); vehiclePackName = packName;
                vehiclePackWindow = oldPackWindow; vehiclePackList = oldPackList; packSearch = oldPackSearch; packClassFilter = oldPackFilter; packCheckStatus = oldPackStatus;
                materialDiagnosticsWindow = oldMaterials; gameMetadataBrowser = oldMetadata; packCheckWindow = oldCheck; packCheckGrid = oldCheckGrid; packCheckSummary = oldCheckSummary;
                foreach (var window in visible) window.Show();
                if (vehiclePack.Count > 0 && oldPackWindow != null && oldPackWindow.IsVisible) { packCheckSignature = null; QueueVehiclePackCheck(); }
            };
            vehiclePack.Clear();
            gameTextures = sourceArchives = null; gameFolder = null; sourceScope = null; projectPath = null;
            projectParts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            vehicle = null; scene.Children.Clear(); windows.Children.Clear(); decals.Children.Clear();
            paintFinishes.Clear(); foreach (var field in paintFields.Values) field.Clear();
            tutorialLoading = true;
            TutorialTrace("starting first card");
            StartTutorial(course); // Draw the first card before any example I/O.
            await LoadTutorialExampleResources();
        }

        async void RetryTutorialExample()
        {
            if (!tutorialInPlace || tutorialLoading || tutorialEndRequested || tutorialDemoClosed) return;
            tutorialResourceFailure = tutorialStepUnavailable = tutorialActionResult = null;
            tutorialLoading = true; ShowTutorialStep();
            await LoadTutorialExampleResources();
        }

        async Task LoadTutorialExampleResources()
        {
            string scratch = tutorialScratch;
            try
            {
                await LoadLocalTutorialComet();
            }
            catch (Exception ex)
            {
                TutorialTrace(ex.ToString());
                tutorialResourceFailure = TutorialText.Get("demoUnavailable");
                tutorialActionResult = tutorialResourceFailure;
            }
            finally
            {
                projectSwitching = false;
                tutorialLoading = false;
                TutorialTrace("local load finished: " + (tutorialActionResult ?? "ok"));
                if (tutorialEndRequested) { tutorialEndRequested = false; EndInPlaceTutorial(); }
                else if (tutorialInPlace && tutorialScratch == scratch) { status.Text = tutorialActionResult ?? "Comet6"; ShowTutorialStep(); }
                else DeleteTutorialScratch(scratch);
            }
        }

        async Task LoadLocalTutorialComet()
        {
            // Yield once: the welcome card must paint even on a cold first launch.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (!tutorialInPlace || tutorialEndRequested || tutorialDemoClosed) return;
            var resources = TutorialResources.EnsureAsync();
            var waitEnd = tutorialResourceWaitEnd = new TaskCompletionSource<bool>();
            try
            {
                await Task.WhenAny(resources, waitEnd.Task);
                if (waitEnd.Task.IsCompleted) return;
                await resources;
            }
            finally { if (tutorialResourceWaitEnd == waitEnd) tutorialResourceWaitEnd = null; }
            if (!tutorialInPlace || tutorialEndRequested || tutorialDemoClosed) return;
            string archive = TutorialResources.ArchivePath;
            var source = await Task.Run(() => GameTextures.OpenRpf(archive));
            TutorialTrace("local RPF indexed");
            if (!tutorialInPlace) return;
            var model = source.Models().FirstOrDefault(m => String.Equals(m.Name, "comet6", StringComparison.OrdinalIgnoreCase));
            if (model == null) throw new InvalidDataException("Local tutorial has no comet6.");
            string scratch = tutorialScratch;
            string ready = Path.Combine(StudioPaths.Root, "assets", "tutorial", "ready");
            string path = Path.Combine(ready, "comet6.yft");
            string stamp = Path.Combine(ready, "archive.sha256");
            bool matching = false;
            if (File.Exists(path) && File.Exists(stamp))
                using (var sha = System.Security.Cryptography.SHA256.Create()) using (var input = File.OpenRead(archive))
                    matching = String.Equals(File.ReadAllText(stamp).Trim(), BitConverter.ToString(sha.ComputeHash(input)).Replace("-", ""), StringComparison.OrdinalIgnoreCase);
            if (!matching) path = await Task.Run(() => source.ExportPreview(model, Path.Combine(scratch, "comet6")));
            TutorialTrace(matching ? "prepared resources reused without extraction" : "local resources copied");
            if (!tutorialInPlace) return;
            gameTextures = source; sourceArchives = source; gameFolder = null;
            await OpenVehicleFile(path, null, source, Path.GetDirectoryName(path));
            PrepareTutorialPractice();
            TutorialTrace("local model opened");
        }

        void EndInPlaceTutorial()
        {
            if (!tutorialInPlace) return;
            // A local load is allowed to finish before restoring the retained graph.
            if (tutorialLoading || tutorialPackPreparing) { tutorialEndRequested = true; if (tutorialResourceWaitEnd != null) tutorialResourceWaitEnd.TrySetResult(true); return; }
            // Invalidate pending catalog/preview continuations before restoring retained wheel state.
            // The coach no longer reparents the workspace, so cancellation must not rely on Unloaded.
            wheelContextVersion++;
            wheelLibraryLoading = null;
            RemoveTutorial();
            string scratch = tutorialScratch;
            var saved = tutorialReturn; tutorialReturn = null;
            tutorialInPlace = false;
            tutorialRestoring = projectSwitching = true;
            try
            {
                if (packCheckTimer != null) packCheckTimer.Stop(); if (packCheckCancellation != null) packCheckCancellation.Cancel();
                if (saved != null) saved.Rollback();
                RestoreTutorialPendingBones();
                foreach (var pane in panes.Where(p => p.Kind == "wheelEditor"))
                {
                    FrameworkElement original;
                    if (tutorialWheelReturns.TryGetValue(pane.Id, out original)) { pane.Content = original; pane.ContentKind = pane.Kind; pane.Editors[pane.Kind] = original; }
                }
                tutorialWheelReturns.Clear(); RenderAreas();
                if (tutorialPackReturn != null) tutorialPackReturn();
            }
            finally
            {
                tutorialSandbox = false; tutorialScratch = null; tutorialParent = tutorialChild = null; tutorialWheelPanel = null; tutorialActionResult = null;
                tutorialResourceFailure = tutorialStepUnavailable = null;
                ResetTutorialPractice();
                tutorialRestoring = projectSwitching = false;
                if (tutorialClockPlayback != null) tutorialClockPlayback.IsChecked = tutorialReturnPlayback;
                DeleteTutorialScratch(scratch);
                if (tutorialAreaSavePending && areaSaveTimer != null) areaSaveTimer.Start();
                if (tutorialWheelSavePending && wheelAutosaveTimer != null) wheelAutosaveTimer.Start();
                if (tutorialEndSignal != null) tutorialEndSignal.TrySetResult(true);
                if (tutorialCloseRequested) Close();
            }
        }
        bool tutorialEndRequested;
        bool tutorialCloseRequested;

        void DeleteTutorialScratch()
        {
            if (!tutorialSandbox) return;
            DeleteTutorialScratch(tutorialScratch);
        }
        static void DeleteTutorialScratch(string scratch)
        {
            if (String.IsNullOrEmpty(scratch)) return;
            string absolute = Path.GetFullPath(scratch);
            string parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
            if (!absolute.StartsWith(parent + "EgorikaTutorial-", StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(absolute).TrimEnd('\\') + "\\" != parent) return;
            try { if (Directory.Exists(absolute)) Directory.Delete(absolute, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void OpenPaneTutorial(string kind)
        {
            string course = kind == "wheelEditor" || kind == "wheelXml" ? "wheels" : kind == "objects" ? "objects" :
                kind == "xml" ? "xmlGuide" : kind == "variations" || kind == "variationsXml" ? "variations" :
                kind == "uv" ? "liveries" : kind == "wheels" || kind == "stance" ? "panelsGuide" : kind == "viewport" ? "viewGuide" : "carcols";
            LaunchProjectTutorial(TutorialCourses.Single(c => c.Id == course));
        }

        void EnsureTutorialEditor(string kind)
        {
            bool pack = new[] { "wheelEditor", "wheelXml", "wheelImport", "wheelFields", "wheelPreview", "wheelExport" }.Contains(kind);
            string role = pack ? "wheelPacks" :
                kind.StartsWith("variation", StringComparison.Ordinal) ? "carvariations" : "carcols";
            var workspace = workspaceLayouts.FirstOrDefault(w => w.Role == role);
            if (workspace == null) { AddWorkspacePreset(role); workspace = workspaceLayouts.FirstOrDefault(w => w.Role == role); }
            if (workspace == null) workspace = activeWorkspace;
            if (activeWorkspace != workspace) SwitchWorkspace(workspace);
            if (pack)
            {
                var pane = panes.FirstOrDefault(p => p.Kind == "wheelEditor");
                if (pane != null && !tutorialWheelReturns.ContainsKey(pane.Id))
                {
                    tutorialWheelReturns[pane.Id] = pane.Content;
                    pane.Content = CreateWheelPackEditorArea(); pane.ContentKind = pane.Kind; pane.Editors[pane.Kind] = pane.Content; RenderAreas();
                    if (mainAreaHost.Root != null && mainAreaHost.Root.First != null) { mainAreaHost.Root.Ratio = 0.64; RenderAreas(); }
                }
            }
            if (pack || tutorialAnchors.ContainsKey(kind) || kind == "tabs" || kind == "areaSelector" || kind.StartsWith("space:", StringComparison.Ordinal) || kind.StartsWith("tool", StringComparison.Ordinal)) return;
            if (!panes.Any(p => p.Kind == kind))
            {
                var pane = panes.FirstOrDefault(p => p.Kind != "viewport" && p.Kind != "objects");
                if (pane != null && AreaKinds.Contains(kind)) ChangeAreaEditor(pane, kind);
            }
            UpdateLayout();
        }

        bool PrepareTutorialSurface(TutorialStep step)
        {
            if (!tutorialSandbox) return true;
            if (tutorialResourceFailure != null) return true;
            if (tutorialLoading || gameTextures == null) return true;
            string key = step.Anchor ?? "";
            if (key.StartsWith("window:", StringComparison.Ordinal))
            {
                if (tutorialAux != null && tutorialWindowKey == key)
                {
                    if (step.Text == "metadataActions")
                    {
                        var xml = VisualDescendants(tutorialAux).OfType<Expander>().FirstOrDefault();
                        if (xml != null) xml.IsExpanded = true;
                    }
                    return true;
                }
                CloseTutorialAux(); tutorialWindowKey = key; tutorialWaiting = true; int stepVersion = tutorialStepVersion;
                ShowTutorialCard(null);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (tutorialDemoClosed || tutorialWindowKey != key || stepVersion != tutorialStepVersion) return;
                    try
                    {
                        if (key == "window:metadata") OpenGameMetadata();
                        else if (key == "window:materials") ShowMaterialDiagnostics();
                        else if (key == "window:conflicts") ShowMetadataConflicts();
                        else if (key == "window:review") ShowMetadataChanges();
                        else if (key == "window:advanced") OpenAdvancedTuning();
                        else if (key == "window:kit") tuningEditor.EditKitSettings();
                        else if (key == "window:pack") ShowVehiclePackEditor();
                        else if (key == "window:support") ShowSupportReport();
                        else if (key == "window:source") ChooseVehicle(TutorialText.Get("sourceGuide.title"), ArchiveVehicles(gameTextures), "comet6");
                    }
                    catch (Exception ex) { tutorialWaiting = false; tutorialActionResult = ex.Message; ShowTutorialCard(null); }
                }));
                return false;
            }
            CloseTutorialAux();
            if (!String.IsNullOrEmpty(key)) EnsureTutorialEditor(key);
            if (key.StartsWith("wheel", StringComparison.Ordinal) && tutorialWheelPanel != null && tutorialWheelPanel.TutorialWheelLoading)
            {
                if (!tutorialWheelPanel.TutorialWheelReading) { tutorialStepUnavailable = TutorialText.Get("resourceUnavailable"); return true; }
                tutorialWaiting = true; ShowTutorialCard(null); return false;
            }
            if (step.Text == "linkPart" || step.Text == "unlinkPart") PrepareTutorialLink();
            return true;
        }

        void PrepareTutorialLink()
        {
            if (tutorialParent != null || tuningEditor == null) return;
            TutorialTrace("mirror candidates: " + String.Join(" | ", tuningEditor.PreviewParts.Where(p => (p.Bone ?? "").Contains("wing") || p.Model.Contains("mirr")).Select(p => p.Model + ":" + p.Bone + ":" + p.Linked)));
            foreach (var existing in tuningEditor.PreviewParts.Where(p => p.Model == "comet6_tutorial_mirror_l" && p.Label == "EVS_MIRRORS_EXT"))
            {
                string model = TuningEditor.Names(existing.Linked).FirstOrDefault(name => name == "comet6_tutorial_mirror_r");
                var right = tuningEditor.PreviewParts.FirstOrDefault(p => (p.Bone ?? "").Replace("_r", "_l") == existing.Bone && p.Model != existing.Model);
                if (model == null && right != null) model = right.Model;
                if (model == null) continue;
                var archive = sourceArchives ?? gameTextures;
                var leftAsset = archive == null ? null : archive.ReadModel(existing.Model);
                var rightAsset = archive == null ? null : archive.ReadModel(model);
                if (leftAsset == null || rightAsset == null || leftAsset.Fragment == null || rightAsset.Fragment == null ||
                    leftAsset.Fragment.Drawable == null || rightAsset.Fragment.Drawable == null ||
                    leftAsset.Fragment.Drawable.DrawableModels == null || rightAsset.Fragment.Drawable.DrawableModels == null) continue;
                if (leftAsset.Fragment.Drawable.DrawableModels.High == null || leftAsset.Fragment.Drawable.DrawableModels.High.Length == 0 ||
                    rightAsset.Fragment.Drawable.DrawableModels.High == null || rightAsset.Fragment.Drawable.DrawableModels.High.Length == 0) continue;
                string rightBone = tuningEditor.LinkedBone(model) ?? (right == null ? null : right.Bone);
                if (String.IsNullOrEmpty(rightBone) || rightBone == existing.Bone || !vehicle.Bones.Values.Any(b => b.Name == existing.Bone) || !vehicle.Bones.Values.Any(b => b.Name == rightBone)) continue;
                tutorialParent = existing;
                tutorialLeftBone = existing.Bone; tutorialRightBone = rightBone;
                tutorialChild = tuningEditor.PreviewParts.FirstOrDefault(p => p.Model == model) ??
                    new TuningEditor.Part { Model = model, Bone = tutorialRightBone, CollisionBone = existing.CollisionBone };
                TutorialTrace("mirror pair " + tutorialParent.Model + " [" + tutorialLeftBone + "] + " + model + " [" + tutorialRightBone + "]");
                return;
            }
            // Older local example packs have no mirror fixture. Never throw from Next or fabricate another part.
            TutorialTrace("Mirror example unavailable in this archive.");
            tutorialParent = tutorialChild = null;
        }

        void DemonstrateTutorialLink(bool link)
        {
            if (!tutorialSandbox || vehicle == null) return;
            PrepareTutorialLink();
            if (tutorialParent == null) { tutorialActionResult = TutorialText.Get("noDemoParts"); ShowTutorialStep(); return; }
            if (link) tuningEditor.Link(tutorialParent, tutorialChild);
            else tuningEditor.Unlink(tutorialParent, tutorialChild.Model);
            UpdateTuningTree(); SelectTuningPart(tutorialParent); RefreshCarcolsPreview();
            // Show the actual generated linkedModels XML, rather than a staged illustration.
            tutorialActionResult = tutorialParent.Model + " → " + tutorialChild.Model + "\n" + TutorialText.Get(link ? "linkedResult" : "unlinkedResult");
            ShowTutorialStep();
        }

        internal static void PrepareTutorialOwnedWindow(Window window)
        {
            Window ancestor = window.Owner;
            while (ancestor != null && !(ancestor is Viewer)) ancestor = ancestor.Owner;
            var lesson = ancestor as Viewer;
            if (lesson == null || !lesson.tutorialSandbox || String.IsNullOrEmpty(lesson.tutorialWindowKey)) return;
            string key = lesson.tutorialWindowKey; int stepVersion = lesson.tutorialStepVersion;
            RoutedEventHandler ready = null;
            ready = (s, e) =>
            {
                window.Loaded -= ready;
                if (lesson.tutorialDemoClosed || lesson.tutorialWindowKey != key || stepVersion != lesson.tutorialStepVersion) { window.Close(); return; }
                var content = window.Content as UIElement;
                if (content == null) return;
                if (key == "window:source" || key == "window:metadata")
                {
                    var search = VisualDescendants(content).OfType<TextBox>().FirstOrDefault(t => (string)t.GetValue(TutorialAnchorProperty) == "tutorialSearch");
                    if (search != null) search.Text = "comet6";
                }
                var metadata = window as GameMetadataBrowser;
                if (metadata != null) metadata.UseTutorialComet();
                window.Content = null;
                var decorator = new AdornerDecorator { Child = content }; window.Content = decorator;
                window.SizeToContent = SizeToContent.Manual; window.Width = Double.IsNaN(window.Width) ? 900 : Math.Max(900, window.Width); window.Height = Double.IsNaN(window.Height) ? 600 : Math.Max(600, window.Height);
                if (Environment.GetCommandLineArgs().Contains("--check-tutorial-demo")) { window.Left = -16000; window.Top = -16000; window.ShowInTaskbar = false; }
                lesson.tutorialAux = window; lesson.tutorialWaiting = false;
                var overlay = new TutorialAdorner(decorator); decorator.AdornerLayer.Add(overlay);
                lesson.tutorialOverlays.Add(overlay); lesson.tutorialWindows.Add(window);
                window.PreviewKeyDown += lesson.TutorialKeyDown; window.PreviewTextInput += lesson.TutorialTextInput; window.PreviewDrop += lesson.TutorialDrop; window.Closed += lesson.TutorialWindowClosed;
                lesson.tutorialAnchors[key] = (FrameworkElement)content;
                window.UpdateLayout(); lesson.PrepareTutorialInteraction(lesson.tutorialCourse.Steps[lesson.tutorialIndex]); lesson.ShowTutorialCard((FrameworkElement)content);
                if (lesson.tutorialEndRequested) { lesson.tutorialEndRequested = false; lesson.EndInPlaceTutorial(); }
            };
            window.Loaded += ready;
        }

        void CloseTutorialAux()
        {
            var window = tutorialAux; tutorialAux = null; tutorialWindowKey = null; tutorialWaiting = false;
            if (window == null) return;
            int index = tutorialWindows.IndexOf(window);
            if (index >= 0)
            {
                var overlay = tutorialOverlays[index];
                var layer = AdornerLayer.GetAdornerLayer(overlay.AdornedElement); if (layer != null) layer.Remove(overlay);
                overlay.Dispose(); tutorialOverlays.RemoveAt(index); tutorialWindows.RemoveAt(index);
                window.PreviewKeyDown -= TutorialKeyDown; window.PreviewTextInput -= TutorialTextInput; window.PreviewDrop -= TutorialDrop; window.Closed -= TutorialWindowClosed;
            }
            if (window.IsVisible) window.Close();
        }

        static int CheckTutorialDemo(string report, string originalModel)
        {
            Viewer lesson = null; var lines = new List<string>();
            string directory = Path.GetDirectoryName(Path.GetFullPath(report)); Directory.CreateDirectory(directory);
            Func<Dictionary<string, string>> settings = () => new[] { "area-layout.xml", "workspaces.xml", "wheel-session.xml", "session.egvehicle", "recent-projects.txt", "vehicle-pack/pack.xml" }
                .Concat(new[] { "wheel-editor-layout.xml" }).ToDictionary(n => n, n => { string p = Path.Combine(StudioPaths.Root, "settings", n); return File.Exists(p) ? HashBytes(File.ReadAllBytes(p)) : "absent"; });
            var before = settings();
            try
            {
                if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                lesson = new Viewer { ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000 };
                lesson.tutorialCheckProgress = report + ".progress.txt"; File.WriteAllText(lesson.tutorialCheckProgress, "check started\n");
                lesson.Show();
                string high = Path.Combine(Path.GetDirectoryName(originalModel), Path.GetFileNameWithoutExtension(originalModel) + "_hi.yft");
                lesson.Load(originalModel, File.Exists(high) ? high : null, Directory.GetFiles(Path.GetDirectoryName(originalModel), "*.ytd"));
                lesson.projectPath = Path.Combine(directory, "original-unsaved.egvehicle"); lesson.paintFields[1].Text = "ABCDEF"; lesson.paintFields[2].Text = "pending-text";
                lesson.projectParts["retained-test"] = originalModel; TutorialPump(lesson);
                var pendingBonePart = lesson.tuningEditor.PreviewParts.First(p => !String.IsNullOrEmpty(p.Type)); string originalBone = pendingBonePart.Bone;
                foreach (var category in lesson.tuningTree.Items.OfType<TreeViewItem>()) category.IsExpanded = Equals(category.Tag, pendingBonePart.Type);
                TutorialPump(lesson);
                var boneNode = lesson.tuningTree.Items.OfType<TreeViewItem>().SelectMany(c => c.Items.OfType<TreeViewItem>()).First(n => n.Tag == pendingBonePart);
                var boneInput = ((DockPanel)((Grid)boneNode.Header).Children[2]).Children.OfType<TextBox>().Single();
                boneInput.Focus(); boneInput.Text = "pending-bone";
                var originalVehicle = lesson.vehicle; var originalEditor = lesson.tuningEditor; var originalState = lesson.CaptureEditState();
                var originalLayout = lesson.CaptureWorkspaceLibrary(); string originalPath = lesson.projectPath;
                var originalParts = lesson.projectParts; int originalHistory = lesson.editSteps.Count, originalCursor = lesson.editCursor;
                int gameReads = GameTextures.FullGameIndexBuildCount;
                var native = new System.Windows.Interop.WindowInteropHelper(lesson).Handle;
                var stopwatch = System.Diagnostics.Stopwatch.StartNew(); lesson.LaunchTutorial(TutorialCourses[0]);
                TutorialAssert(lesson.TutorialActive && lesson.tutorialInPlace && lesson.tutorialLoading, "First card and automatic local Comet6 did not start in the active window.");
                TutorialAssert(GameTextures.FullGameIndexBuildCount == gameReads, "Overview indexed game archives.");
                lines.Add("PASS first card installed synchronously in " + stopwatch.ElapsedMilliseconds + " ms in the existing native window; prepared local Comet6 starts automatically without a separate button.");
                lesson.UpdateLayout();
                TutorialAssert(VisualDescendants(lesson.tutorialCard).OfType<Button>().Single(b => Equals(b.Tag, true)).IsEnabled, "Intro navigation still waits for vehicle loading.");
                TutorialAssert(Application.Current.Windows.OfType<Viewer>().Count() == 1, "A second viewer window was created.");
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) }; var deadline = DateTime.UtcNow.AddSeconds(150);
                timer.Tick += (s, e) => { if (!lesson.tutorialLoading || DateTime.UtcNow > deadline) { timer.Stop(); frame.Continue = false; } }; timer.Start(); Dispatcher.PushFrame(frame);
                TutorialAssert(!lesson.tutorialLoading, "Local Comet6 loading timed out.");
                TutorialAssert(lesson.vehicle != null && Path.GetFileNameWithoutExtension(lesson.currentNormal) == "comet6" && lesson.tuningEditor.PreviewParts.Length > 1, "Comet6 example lacks model or tuning.");
                TutorialAssert(lesson.tutorialLooseParts != null && lesson.tutorialLooseParts.Length == 2 && lesson.tutorialLooseParts.All(lesson.tuningEditor.Unassigned), "Both real Comet6 practice parts were not unassigned.");
                TutorialAssert(lesson.tutorialParent != null && lesson.tutorialLeftBone == "door_dside_f" && lesson.tutorialRightBone == "door_pside_f" && !TuningEditor.Names(lesson.tutorialParent.TurnOff).Any(), "Mirror fixture still hides door cards or uses interior bones.");
                TutorialAssert(GameTextures.FullGameIndexBuildCount == gameReads && lesson.gameTextures.OriginRpf == Path.Combine(StudioPaths.Root, "assets", "tutorial", "comet6.rpf"), "Runtime read installed game archives.");
                lines.Add("PASS prepared local Comet6 loaded in " + stopwatch.ElapsedMilliseconds + " ms, " + lesson.tuningEditor.PreviewParts.Length + " tuning entries; zero installed-game scans.");
                var opened = new HashSet<string>();
                foreach (var course in TutorialCourses)
                {
                    Exception failure = null; bool testedBack = false; frame = new DispatcherFrame(); timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }; deadline = DateTime.UtcNow.AddSeconds(180);
                    lesson.TutorialTrace("course " + course.Id);
                    timer.Tick += (s, e) =>
                    {
                        try
                        {
                            if (DateTime.UtcNow > deadline) throw new TimeoutException("Course timed out: " + course.Id + "/" + lesson.tutorialIndex + "/" + lesson.tutorialWindowKey);
                            if (lesson.tutorialChooser) { timer.Stop(); frame.Continue = false; return; }
                            if (lesson.tutorialWaiting) return;
                            var step = course.Steps[lesson.tutorialIndex];
                            if (step.Text == "variationPlate" && !testedBack)
                            {
                                testedBack = true; int beforeIndex = lesson.tutorialIndex;
                                var obsoleteNext = VisualDescendants(lesson.tutorialCard).OfType<Button>().Single(b => Equals(b.Tag, true));
                                var back = VisualDescendants(lesson.tutorialCard).OfType<Button>().Single(b => Convert.ToString(b.Content) == TutorialText.Get("back"));
                                back.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                                TutorialAssert(lesson.tutorialIndex == beforeIndex - 1 && lesson.tutorialExpectedAction == null, "Back into kit retained the plate task.");
                                obsoleteNext.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                                TutorialAssert(lesson.tutorialIndex == beforeIndex - 1, "A stale Next advanced the new step."); return;
                            }
                            if (step.Text == "kit") TutorialAssert(!lesson.TutorialTask && lesson.tutorialInstruction == null, "Kit overview inherited another task.");
                            TutorialAssert(lesson.tutorialStepUnavailable == null, "Valid example unexpectedly disabled a step: " + step.Text);
                            if (step.Text.StartsWith("tool", StringComparison.Ordinal))
                            {
                                var button = lesson.ResolveTutorialAnchor(step.Anchor) as Button;
                                var flyout = lesson.viewportToolFlyouts.FirstOrDefault(tool => tool.Button == button);
                                TutorialAssert(button != null && lesson.TutorialInputAllowed(button), "Sidebar button is blocked: " + step.Text);
                                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); TutorialPump(lesson);
                                var popup = flyout == null ? null : flyout.Popup();
                                TutorialAssert(popup != null && popup.IsOpen && lesson.TutorialInputAllowed(popup.Child), "Sidebar panel input is blocked: " + step.Text);
                                if (step.Text == "toolTime")
                                {
                                    double beforeTime = lesson.clock.Value;
                                    VisualDescendants(popup.Child).OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                                    TutorialAssert(lesson.clock.Value != beforeTime, "Real time arrow did not edit the lesson clock.");
                                }
                                flyout.Close();
                            }
                            var coach = lesson.tutorialCard;
                            var coachBounds = new Rect(Canvas.GetLeft(coach.card), Canvas.GetTop(coach.card), coach.card.ActualWidth, coach.card.ActualHeight);
                            if (coach.ProtectedBounds.Any(r => r.IntersectsWith(coachBounds)))
                            {
                                TutorialImage(lesson, Path.Combine(directory, "overlap-" + step.Text + ".png"));
                                lesson.TutorialTrace("Overlap " + step.Text + " card=" + coachBounds + " blocked=" + String.Join(";", coach.ProtectedBounds.Select(r => r.ToString())));
                            }
                            TutorialAssert(!coach.ProtectedBounds.Any(r => r.IntersectsWith(coachBounds)), "Actual lesson card covers a needed control or live result: " + course.Id + "/" + step.Text);
                            if (TutorialPracticeSteps.Any(p => p.Text == step.Text && p.Text != "mirrorStructure" && p.Text != "boneNames") || new[] { "variationColor", "variationLivery", "variationPlate", "variationSave", "wheelLabel", "wheelRadius", "wheelPunctured", "wheelRim", "wheelSave" }.Contains(step.Text)) TutorialAssert(lesson.TutorialTask, "Missing hands-on task: " + step.Text);
                            TutorialAssert(lesson.ResolveTutorialAnchor(step.Anchor) != null || step.Anchor == null, "Missing real demo surface: " + course.Id + "/" + step.Text + "/" + step.Anchor);
                            if (step.Anchor != null && step.Anchor.StartsWith("window:", StringComparison.Ordinal))
                            {
                                TutorialAssert(lesson.tutorialAux != null && lesson.tutorialWindows.Contains(lesson.tutorialAux), "Window was not shielded: " + step.Anchor);
                                if (step.Anchor == "window:source" || step.Anchor == "window:metadata") TutorialAssert(VisualDescendants(lesson.tutorialAux).OfType<TextBox>().Any(t => t.Text == "comet6"), "Example search is not scoped to Comet6.");
                                if (step.Text == "metadataActions")
                                {
                                    if (!((GameMetadataBrowser)lesson.tutorialAux).TutorialCometSelected) return;
                                    if (!VisualDescendants(lesson.tutorialAux).OfType<TextBox>().Any(t => t.IsReadOnly && t.Text.IndexOf("comet6", StringComparison.OrdinalIgnoreCase) >= 0)) return;
                                    TutorialAssert(VisualDescendants(lesson.tutorialAux).OfType<Expander>().Any(x => x.IsExpanded), "Example XML was not expanded.");
                                    timer.Stop(); TutorialPump(lesson); TutorialImage(lesson.tutorialAux, Path.Combine(directory, "comet6-metadata.png")); timer.Start();
                                }
                                opened.Add(step.Anchor);
                            }
                            if (lesson.TutorialTask)
                            {
                                timer.Stop(); lesson.CheckTutorialPracticeAction(directory); timer.Start();
                            }
                            if (lesson.tutorialIndex == course.Steps.Length - 1) lesson.FinishTutorial(true);
                            else { lesson.tutorialIndex++; lesson.ShowTutorialStep(); }
                        }
                        catch (Exception ex) { failure = ex; timer.Stop(); lesson.CloseTutorialAux(); frame.Continue = false; }
                    };
                    timer.Start(); lesson.StartTutorial(course); Dispatcher.PushFrame(frame);
                    if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    lines.Add("PASS Comet6 course " + course.Id + ": all targets shown automatically.");
                }
                TutorialAssert(opened.Count == 9, "Not all nine real auxiliary windows were covered: " + String.Join(", ", opened));
                lines.Add("PASS all nine actual auxiliary windows: source browser, game metadata, materials, conflicts, comparison, advanced, kit settings, vehicle-pack manager and support report; actions shielded.");
                string scratch = lesson.tutorialScratch; lesson.EndInPlaceTutorial(); TutorialPump(lesson);
                TutorialAssert(lesson.IsVisible && !lesson.tutorialSandbox && new System.Windows.Interop.WindowInteropHelper(lesson).Handle == native, "Lesson closed or replaced the active window.");
                TutorialAssert(ReferenceEquals(lesson.vehicle, originalVehicle) && ReferenceEquals(lesson.tuningEditor, originalEditor), "Original resident vehicle/editor identity was lost.");
                var restoredBonePart = lesson.tuningEditor.PreviewParts.First(p => p.Model == pendingBonePart.Model);
                var restoredNode = lesson.tuningTree.Items.OfType<TreeViewItem>().SelectMany(c => c.Items.OfType<TreeViewItem>()).First(n => n.Tag == restoredBonePart);
                var restoredInput = ((DockPanel)((Grid)restoredNode.Header).Children[2]).Children.OfType<TextBox>().Single();
                TutorialAssert(restoredBonePart.Bone == originalBone && restoredInput.Text == "pending-bone", "Retained bone field committed or lost its pending text during training.");
                TutorialAssert(System.Xml.Linq.XNode.DeepEquals(originalState.Xml, lesson.CaptureEditState().Xml) && System.Xml.Linq.XNode.DeepEquals(originalLayout, lesson.CaptureWorkspaceLibrary()), "Original metadata/layout was altered.");
                TutorialAssert(lesson.projectPath == originalPath && lesson.projectParts == originalParts && lesson.projectParts["retained-test"] == originalModel && lesson.paintFields[2].Text == "pending-text" && lesson.editSteps.Count == originalHistory && lesson.editCursor == originalCursor, "Unsaved path, parts, pending text or history was lost.");
                TutorialAssert(GameTextures.FullGameIndexBuildCount == gameReads, "A course scanned the installed game.");
                lines.Add("PASS all courses in the same main window; original model/editor identities, metadata, layout, unsaved path, part assets, pending text and history restored; zero game scans.");
                TutorialAssert(!Directory.Exists(scratch), "Lesson scratch remained after closing.");
                var after = settings(); TutorialAssert(before.All(p => after[p.Key] == p.Value), "Lesson altered main project/session/layout/wheel-pack settings.");
                lines.Add("PASS lesson cleanup and byte-identical main project/session/layout/wheel-pack settings.");
                lesson.LaunchTutorialExample(TutorialCourses[0]); lesson.FinishTutorial(false);
                TutorialAssert(lesson.tutorialEndRequested, "Skipping during local loading did not defer restoration.");
                frame = new DispatcherFrame(); timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) }; deadline = DateTime.UtcNow.AddSeconds(30);
                timer.Tick += (s, e) => { if (!lesson.tutorialInPlace || DateTime.UtcNow > deadline) { timer.Stop(); frame.Continue = false; } }; timer.Start(); Dispatcher.PushFrame(frame);
                TutorialAssert(!lesson.tutorialInPlace && ReferenceEquals(lesson.vehicle, originalVehicle) && ReferenceEquals(lesson.tuningEditor, originalEditor) && lesson.paintFields[2].Text == "pending-text", "Early skip failed to restore the unsaved original.");
                lines.Add("PASS skip during local loading defers cleanup and restores the original unsaved project.");
                lesson.Close(); lesson = null;
                File.WriteAllLines(report, lines); return 0;
            }
            catch (Exception ex) { lines.Add(ex.ToString()); File.WriteAllLines(report, lines); return 1; }
            finally { if (lesson != null) lesson.Close(); }
        }
    }
}



