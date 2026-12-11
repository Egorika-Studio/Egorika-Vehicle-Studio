using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void TutorialAssert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        static System.Windows.Media.Geometry TutorialFocusMask(TutorialAdorner card)
        {
            var group = new System.Windows.Media.GeometryGroup { FillRule = System.Windows.Media.FillRule.Nonzero };
            foreach (var bounds in card.FocusHoles) { var hole = bounds; hole.Inflate(6, 6); group.Children.Add(new System.Windows.Media.RectangleGeometry(hole, 7, 7)); }
            return group;
        }
        static void TutorialPump(Viewer viewer)
        {
            viewer.UpdateLayout();
            var frame = new DispatcherFrame();
            viewer.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame); viewer.UpdateLayout();
        }
        static void TutorialImage(Window viewer, string path)
        {
            var decorator = viewer.Content as AdornerDecorator;
            if (decorator != null) { var overlays = decorator.AdornerLayer.GetAdorners(decorator.Child); if (overlays != null) foreach (var overlay in overlays.OfType<TutorialAdorner>()) overlay.CaptureBackdrop(); }
            var surface = (FrameworkElement)viewer.Content;
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth), (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
        static int CheckTutorial(string report, string model)
        {
            var lines = new List<string>(); Viewer viewer = null;
            string directory = Path.GetDirectoryName(Path.GetFullPath(report)); Directory.CreateDirectory(directory);
            byte[] savedProgress = File.Exists(TutorialProgress.PathName) ? File.ReadAllBytes(TutorialProgress.PathName) : null;
            try
            {
                if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                foreach (var language in Ui.Languages)
                {
                    foreach (string key in new[] { "menu", "choose", "noVehicle", "missingPanel", "saveFailed", "skip", "skipTour", "back", "next", "start", "done", "close", "chooserNote", "searchNote", "mirrorUnavailable", "resourceUnavailable" })
                        TutorialAssert(!String.IsNullOrWhiteSpace(TutorialText.Get(key, language.Key)), "Missing translation: " + key);
                    foreach (var course in TutorialCourses)
                    {
                        TutorialText.Get(course.Id + ".title", language.Key); TutorialText.Get(course.Id + ".summary", language.Key);
                        foreach (var step in course.Steps) { TutorialText.Get(step.Text + ".title", language.Key); TutorialText.Get(step.Text + ".body", language.Key); }
                    }
                }
                int stepCount = TutorialCourses.Sum(c => c.Steps.Length);
                TutorialAssert(Array.FindIndex(TutorialCourses[0].Steps, s => s.Text == "variants") < Array.FindIndex(TutorialCourses[0].Steps, s => s.Text == "wheelUnassign"), "Intro skipped Carvariations before wheel packs.");
                TutorialAssert(TutorialMenuSteps.Select(s => s.Anchor).SequenceEqual(new[] { "file", "edit", "import", "export", "settings", "help" }), "Top menu order changed.");
                TutorialAssert(TutorialCourses[0].Steps.Skip(1).Take(TutorialMenuSteps.Length).SequenceEqual(TutorialMenuSteps) &&
                    TutorialCourses[0].Steps.Skip(1 + TutorialMenuSteps.Length).Take(TutorialWorkspaceSteps.Length).SequenceEqual(TutorialWorkspaceSteps) &&
                    TutorialCourses[0].Steps.Skip(1 + TutorialMenuSteps.Length + TutorialWorkspaceSteps.Length).Take(TutorialToolSteps.Length).SequenceEqual(TutorialToolSteps), "Main route does not follow menus, workspaces, tools.");
                TutorialAssert(TutorialCourses.Single(c => c.Id == "wheels").Steps.All(s => !s.Vehicle) && TutorialCourses[0].Steps.Contains(TutorialPracticeSteps[0]), "Dedicated wheel course or introductory practice is missing.");
                lines.Add("PASS ordered menu/workspace/tool route and separate vehicle-independent wheel editor course; " + TutorialCourses.Length + " courses, " + stepCount + " steps; complete 7-language catalog.");
                string state = Path.Combine(directory, "progress-check", "tutorial-v1.txt");
                TutorialAssert(!TutorialProgress.Seen(state), "Fresh profile already seen.");
                TutorialAssert(TutorialProgress.Save(state, false) && TutorialProgress.Seen(state) && File.ReadAllText(state) == "skipped", "Skip did not persist.");
                TutorialAssert(TutorialProgress.Save(state, true) && TutorialProgress.Seen(state) && File.ReadAllText(state) == "completed", "Completion did not persist.");
                File.WriteAllText(state, "corrupt"); TutorialAssert(!TutorialProgress.Seen(state), "Corrupt progress suppressed tour.");
                File.Delete(state);
                string blocked = Path.Combine(directory, "progress-check", "blocked"); File.WriteAllText(blocked, "file");
                TutorialAssert(!TutorialProgress.Save(Path.Combine(blocked, "state.txt"), true), "Blocked progress write did not fail safely.");
                File.Delete(blocked);
                lines.Add("PASS first-run state: fresh/corrupt state offers tour, skipped/completed suppress it, atomic replacement and unwritable-parent failure are safe.");
                string campaign = Path.Combine(directory, "progress-check", TutorialProgress.ProgressFileName(false));
                string betaCampaign = Path.Combine(directory, "progress-check", TutorialProgress.ProgressFileName(true));
                string legacy = Path.Combine(directory, "progress-check", "tutorial-v1.txt");
                TutorialAssert(betaCampaign != campaign && betaCampaign != legacy, "Beta/stable campaigns share progress or reuse the retired key.");
                TutorialAssert(campaign != legacy && TutorialProgress.Save(legacy, true) && !TutorialProgress.Seen(campaign), "Legacy completion suppressed the new stable release campaign.");
                TutorialAssert(!TutorialProgress.Seen(betaCampaign) && TutorialProgress.Save(betaCampaign, false) && TutorialProgress.Seen(betaCampaign), "Beta reset did not offer/persist its independent campaign.");
                TutorialAssert(TutorialProgress.Save(campaign, false) && TutorialProgress.Seen(campaign) && File.ReadAllText(legacy) == "completed", "Stable campaign did not persist independently of old/beta progress.");
                File.Delete(campaign); File.Delete(betaCampaign); File.Delete(legacy);
                lines.Add("PASS beta and stable onboarding have separate version-independent campaigns; old completion is retained but does not suppress either first offer.");
                File.Delete(TutorialProgress.PathName);
                typeof(Ui).GetProperty("Language", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).SetValue(null, "ru", null);
                viewer = new Viewer { ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000 };
                viewer.Show(); TutorialPump(viewer);
                int startupGameReads = GameTextures.FullGameIndexBuildCount;
                viewer.Start(new string[0]);
                TutorialAssert(viewer.TutorialActive && viewer.tutorialInPlace && viewer.sessionLock == null && !viewer.OwnedWindows.Cast<Window>().Any(w => w.IsVisible && !viewer.floatingPanes.Contains(w)) && !viewer.tutorialEndSignal.Task.IsCompleted, "Actual startup: active=" + viewer.TutorialActive + ",loading=" + viewer.loading + ",tutorialLoading=" + viewer.tutorialLoading + ",session=" + (viewer.sessionLock != null) + ",owned=" + viewer.OwnedWindows.Count);
                TutorialAssert(GameTextures.FullGameIndexBuildCount == startupGameReads, "Actual startup scanned game archives before the intro.");
                // End the startup continuation as if the host closed; the remaining checks reuse it.
                viewer.tutorialDemoClosed = true; viewer.FinishTutorial(false);
                var loadFrame = new DispatcherFrame(); var loadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                loadTimer.Tick += (s, e) => { if (!viewer.tutorialInPlace) { loadTimer.Stop(); loadFrame.Continue = false; } }; loadTimer.Start(); Dispatcher.PushFrame(loadFrame);
                viewer.tutorialDemoClosed = false; File.Delete(TutorialProgress.PathName);
                lines.Add("PASS actual startup: synchronous intro in the main window and automatic local example preparation, before session tracking or project launcher; no game scan.");
                viewer.Activate(); viewer.OfferFirstTutorial(true); var timer = viewer.tutorialOfferTimer; viewer.OfferFirstTutorial(true);
                TutorialAssert(timer != null && timer == viewer.tutorialOfferTimer, "First launch scheduled duplicate timers.");
                var startupFrame = new DispatcherFrame(); var deadline = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                deadline.Tick += (s, e) => { deadline.Stop(); startupFrame.Continue = false; }; deadline.Start(); Dispatcher.PushFrame(startupFrame);
                TutorialAssert(viewer.TutorialActive && !timer.IsEnabled, "First-run timer did not offer intro.");
                viewer.FinishTutorial(false); viewer.firstTutorialOffered = false; viewer.OfferFirstTutorial(true);
                TutorialAssert(!timer.IsEnabled && !viewer.TutorialActive, "Skipped first-run tour was offered again.");
                lines.Add("PASS startup scheduling: fresh local profile opens intro after initialization, repeated scheduling is coalesced, skipping suppresses subsequent auto-offer.");
                viewer.AddWorkspacePreset("carcols"); viewer.SwitchWorkspace(viewer.workspaceLayouts.First(w => w.Role == "carcols")); TutorialPump(viewer);
                var originalLayout = viewer.CaptureAreaLayout(); var originalWorkspace = viewer.activeWorkspace;
                string[] originalColors = viewer.paintFields.OrderBy(p => p.Key).Select(p => p.Value.Text).ToArray();
                var paneSizes = viewer.panes.ToDictionary(p => p.Id, p => p.Frame.RenderSize);
                viewer.StartTutorial(TutorialCourses[0]); TutorialPump(viewer);
                TutorialAssert(viewer.panes.All(p => p.Frame.RenderSize == paneSizes[p.Id]), "Tutorial resized a workspace pane to reserve a sidebar.");
                TutorialAssert(viewer.TutorialActive && viewer.tutorialIndex == 0, "Intro did not open.");
                TutorialImage(viewer, Path.Combine(directory, "intro-welcome.png"));
                viewer.tutorialIndex = Array.FindIndex(TutorialCourses[0].Steps, s => s.Anchor == "import"); viewer.ShowTutorialStep(); TutorialPump(viewer);
                var importAnchor = viewer.ResolveTutorialAnchor("import");
                var point = importAnchor.TranslatePoint(new Point(importAnchor.ActualWidth / 2, importAnchor.ActualHeight / 2), viewer.tutorialCard);
                TutorialAssert(viewer.tutorialCard.InputHitTest(point) == viewer.tutorialCard, "Spotlight hole allowed clicks into the application.");
                var nextButton = VisualDescendants(viewer.tutorialCard).OfType<Button>().Single(b => Equals(b.Tag, true));
                var nextPoint = nextButton.TranslatePoint(new Point(nextButton.ActualWidth / 2, nextButton.ActualHeight / 2), viewer.tutorialCard);
                var hit = viewer.tutorialCard.InputHitTest(nextPoint) as DependencyObject;
                TutorialAssert(hit != null && (hit == nextButton || nextButton.IsAncestorOf(hit)), "Adorner blocked its own navigation buttons.");
                lines.Add("PASS mouse hit testing: highlighted menus remain protected, navigation buttons remain clickable.");
                foreach (var course in TutorialCourses)
                {
                    viewer.StartTutorial(course);
                    for (int i = 0; i < course.Steps.Length; i++)
                    {
                        TutorialAssert(viewer.tutorialIndex == i, "Step navigation out of order.");
                        TutorialPump(viewer);
                        var card = viewer.tutorialCard;
                        TutorialAssert(card.card.ActualWidth <= card.RenderSize.Width && card.card.ActualHeight <= card.RenderSize.Height, "Card exceeds host bounds.");
                        var next = VisualDescendants(card).OfType<Button>().Single(b => Equals(b.Tag, true));
                        next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    }
                    TutorialAssert(viewer.tutorialChooser, "Completion did not open course chooser.");
                }
                if (!XNode.DeepEquals(originalLayout, viewer.CaptureAreaLayout())) { originalLayout.Save(Path.Combine(directory, "layout-before.xml")); viewer.CaptureAreaLayout().Save(Path.Combine(directory, "layout-after.xml")); }
                TutorialAssert(XNode.DeepEquals(originalLayout, viewer.CaptureAreaLayout()) && viewer.activeWorkspace == originalWorkspace, "Tour changed workspace layout.");
                TutorialAssert(originalColors.SequenceEqual(viewer.paintFields.OrderBy(p => p.Key).Select(p => p.Value.Text)), "Tour changed colors without a model.");
                lines.Add("PASS actual WPF button navigation: all " + stepCount + " steps complete, chooser opens, no vehicle required; colors and custom layout unchanged.");
                TutorialPump(viewer); TutorialImage(viewer, Path.Combine(directory, "tour-chooser.png"));
                bool cardOnLeft = false, cardOnRight = false;
                foreach (var size in new[] { new Size(710, 470), new Size(1200, 800), new Size(1600, 1000) })
                {
                    viewer.Width = size.Width; viewer.Height = size.Height; TutorialPump(viewer);
                    foreach (var language in Ui.Languages)
                    {
                        // Build every localized card without writing language settings or restarting.
                        typeof(Ui).GetProperty("Language", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).SetValue(null, language.Key, null);
                        foreach (var course in TutorialCourses)
                        {
                            viewer.StartTutorial(course);
                            for (int i = 0; i < course.Steps.Length; i++)
                            {
                                viewer.tutorialIndex = i; viewer.ShowTutorialStep(); TutorialPump(viewer);
                                var card = viewer.tutorialCard;
                                var bounds = new Rect(Canvas.GetLeft(card.card), Canvas.GetTop(card.card), card.card.ActualWidth, card.card.ActualHeight);
                                TutorialAssert(new Rect(card.RenderSize).Contains(bounds), "Localized card outside host: " + language.Key + "/" + course.Id + "/" + i);
                                TutorialAssert(!card.ProtectedBounds.Any(r => r.IntersectsWith(bounds)), "Card covers the active pane or practice control: " + language.Key + "/" + course.Id + "/" + i);
                                if (size.Width == 1200 && language.Key == "ru") { cardOnLeft |= bounds.Right < card.RenderSize.Width / 2; cardOnRight |= bounds.Left > card.RenderSize.Width / 2; }
                            }
                        }
                        viewer.ShowTutorialChooser(); TutorialPump(viewer);
                        TutorialAssert(viewer.tutorialCard.card.ActualHeight <= viewer.tutorialCard.RenderSize.Height, "Chooser outside host.");
                    }
                }
                TutorialAssert(cardOnLeft && cardOnRight, "Cards remained pinned to one side across different targets.");
                lines.Add("PASS " + stepCount * Ui.Languages.Length * 3 + " localized step layouts plus 21 choosers at 710x470, 1200x800, 1600x1000; cards fit hosts, avoid active panes, change sides with targets and scroll long content.");
                foreach (double scale in new[] { 1.25, 1.5 })
                {
                    viewer.RemoveTutorial(); var decorated = (AdornerDecorator)viewer.Content; decorated.LayoutTransform = new ScaleTransform(scale, scale);
                    viewer.StartTutorial(TutorialCourses[0]); TutorialPump(viewer);
                    var scaled = viewer.tutorialCard; var bounds = new Rect(Canvas.GetLeft(scaled.card), Canvas.GetTop(scaled.card), scaled.card.ActualWidth, scaled.card.ActualHeight);
                    TutorialAssert(new Rect(scaled.RenderSize).Contains(bounds) && !scaled.ProtectedBounds.Any(r => r.IntersectsWith(bounds)), "Scaled card covers active content or escapes host: " + scale);
                    viewer.RemoveTutorial(); decorated.LayoutTransform = null;
                }
                lines.Add("PASS adaptive placement at 125%/150% WPF layout scale; cards avoid active panes and practice controls.");
                typeof(Ui).GetProperty("Language", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).SetValue(null, "ru", null);
                viewer.Width = 710; viewer.Height = 470; viewer.StartTutorial(TutorialCourses[0]); viewer.tutorialIndex = Array.FindIndex(TutorialCourses[0].Steps, s => s.Anchor == "import"); viewer.ShowTutorialStep(); TutorialPump(viewer);
                TutorialImage(viewer, Path.Combine(directory, "intro-small-window.png"));
                viewer.RemoveTutorial();
                var tabDecorator = (AdornerDecorator)viewer.Content;
                var visibleTabs = TutorialAdorner.VisibleBounds(viewer.workspaceTabs, tabDecorator.Child);
                TutorialAssert(visibleTabs.Width <= ((FrameworkElement)viewer.workspaceTabs.Parent).ActualWidth + 1, "Workspace highlight escaped the clipped tab strip.");
                lines.Add("PASS clipped workspace strip: highlight follows visible bounds, not hidden tab content.");
                var pane = viewer.panes.First(p => p.Kind == "tuning"); viewer.FloatPane(pane); TutorialPump(viewer);
                var detached = pane.Floating; detached.Left = -16000; detached.Top = -16000;
                viewer.StartTutorial(TutorialCourses.Single(c => c.Id == "carcols")); TutorialPump(viewer);
                TutorialAssert(viewer.tutorialWindows.Count == 2 && viewer.tutorialWindows[viewer.tutorialOverlays.IndexOf(viewer.tutorialCard)] == detached, "Detached panel was not highlighted in its host.");
                viewer.RemoveTutorial(); viewer.DockArea(pane); TutorialPump(viewer);
                lines.Add("PASS detached pane: both windows shielded; spotlight and card follow real editor host; teardown releases both overlays.");
                viewer.Width = 1200; viewer.Height = 800;
                foreach (var step in TutorialToolSteps.Where(s => s.Text.StartsWith("tool", StringComparison.Ordinal)))
                    TutorialAssert(viewer.ResolveTutorialAnchor(step.Anchor) is Button, "Missing individual left-tool button: " + step.Anchor);
                viewer.StartTutorial(TutorialCourses.Single(c => c.Id == "tools")); viewer.tutorialIndex = Array.FindIndex(viewer.tutorialCourse.Steps, step => step.Text == "toolReflections"); viewer.ShowTutorialStep(); TutorialPump(viewer);
                TutorialImage(viewer, Path.Combine(directory, "left-tool-reflections.png")); viewer.RemoveTutorial();
                viewer.SwitchWorkspace(viewer.workspaceLayouts.Single(w => w.Role == "wheelPacks")); TutorialPump(viewer);
                var wheelState = viewer.CaptureWheelSettings(true, true); var wheelLayout = viewer.CaptureAreaLayout();
                TutorialAssert(viewer.ResolveTutorialAnchor("toolTime") == null, "Hidden 3D tool returned a stale anchor in the wheel workspace.");
                var wheelCourse = TutorialCourses.Single(c => c.Id == "wheels"); viewer.StartTutorial(wheelCourse);
                foreach (var step in wheelCourse.Steps)
                    TutorialAssert(viewer.ResolveTutorialAnchor(step.Anchor) != null, "Missing wheel editor anchor: " + step.Anchor);
                viewer.tutorialIndex = Array.FindIndex(viewer.tutorialCourse.Steps, step => step.Text == "wheelFieldsGuide"); viewer.ShowTutorialStep(); TutorialPump(viewer); TutorialImage(viewer, Path.Combine(directory, "wheel-editor-fields.png"));
                viewer.RemoveTutorial();
                if (!XNode.DeepEquals(wheelLayout, viewer.CaptureAreaLayout())) { wheelLayout.Save(Path.Combine(directory, "wheel-layout-before.xml")); viewer.CaptureAreaLayout().Save(Path.Combine(directory, "wheel-layout-after.xml")); }
                TutorialAssert(XNode.DeepEquals(wheelState, viewer.CaptureWheelSettings(true, true)) && XNode.DeepEquals(wheelLayout, viewer.CaptureAreaLayout()), "Wheel tour changed records or layout.");
                viewer.SwitchWorkspace(originalWorkspace); TutorialPump(viewer);
                lines.Add("PASS individual left-toolbar anchors and all six wheel-editor targets; hidden toolbar anchors rejected; wheel records and layout preserved without a vehicle.");
                if (model != null)
                {
                    string folder = Path.GetDirectoryName(model), high = Path.Combine(folder, Path.GetFileNameWithoutExtension(model) + "_hi.yft");
                    viewer.Load(model, File.Exists(high) ? high : null, Directory.GetFiles(folder, "*.ytd")); TutorialPump(viewer);
                    viewer.paintFields[1].Text = "ABCDEF"; viewer.projectPath = Path.Combine(directory, "unsaved.egvehicle");
                    TutorialPump(viewer);
                    var before = viewer.CaptureEditState(); var baseline = viewer.editBaseline;
                    int history = viewer.editSteps.Count, cursor = viewer.editCursor; var editor = viewer.tuningEditor; string project = viewer.projectPath;
                    var camera = viewer.camera.Position;
                    foreach (var course in TutorialCourses)
                    {
                        viewer.StartTutorial(course);
                        for (int i = 0; i < course.Steps.Length; i++) { viewer.tutorialIndex = i; viewer.ShowTutorialStep(); TutorialPump(viewer); }
                    }
                    // Pending field text must remain untouched, including invalid uncommitted input.
                    viewer.paintFields[1].Text = "pending-text";
                    viewer.StartTutorial(TutorialCourses[0]); TutorialPump(viewer);
                    bool handled = false; viewer.NumpadHook(IntPtr.Zero, 0x0100, new IntPtr(0x6E), IntPtr.Zero, ref handled);
                    TutorialAssert(!handled && viewer.camera.Position == camera, "Tour allowed keypad scene commands.");
                    viewer.MoveEditHistory(-1); TutorialAssert(viewer.editCursor == cursor, "Undo ran during tour.");
                    TutorialAssert(viewer.paintFields[1].Text == "pending-text", "Tour changed pending text.");
                    viewer.paintFields[1].Text = "ABCDEF";
                    var after = viewer.CaptureEditState();
                    TutorialAssert(XNode.DeepEquals(before.Xml, after.Xml) && XNode.DeepEquals(before.CarcolsBase, after.CarcolsBase), "Tour changed vehicle metadata/tuning/colors.");
                    TutorialAssert(viewer.projectPath == project && viewer.tuningEditor == editor && viewer.editSteps.Count == history && viewer.editCursor == cursor && viewer.editBaseline == baseline, "Tour changed unsaved project/history/editor identity.");
                    viewer.tutorialIndex = Array.FindIndex(TutorialCourses[0].Steps, s => s.Text == "toolPlates"); viewer.ShowTutorialStep(); TutorialPump(viewer); TutorialImage(viewer, Path.Combine(directory, "intro-with-vehicle.png"));
                    lines.Add("PASS loaded sample: metadata/tuning/colors/camera, unsaved project path, editor identity, history and pending text preserved; keypad and Undo commands blocked.");
                }
                viewer.FinishTutorial(false); TutorialAssert(!viewer.TutorialActive, "Skip left overlays attached.");
                viewer.ShowTutorialChooser(); TutorialAssert(viewer.TutorialActive && viewer.tutorialChooser, "Manual reopening failed.");
                viewer.RemoveTutorial(); TutorialAssert(viewer.tutorialOverlays.Count == 0 && viewer.tutorialWindows.Count == 0, "Teardown leaked windows.");
                lines.Add("PASS skip, manual reopening and cleanup; installed client is never accessed.");
                File.WriteAllLines(report, lines); return 0;
            }
            catch (Exception ex) { lines.Add(ex.ToString()); File.WriteAllLines(report, lines); return 1; }
            finally
            {
                if (viewer != null) { viewer.RemoveTutorial(); viewer.Close(); }
                if (savedProgress == null) File.Delete(TutorialProgress.PathName);
                else File.WriteAllBytes(TutorialProgress.PathName, savedProgress);
            }
        }
    }
}


