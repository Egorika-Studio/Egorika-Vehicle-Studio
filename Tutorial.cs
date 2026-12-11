using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace SentinelViewer
{
    // Independent of projects, metadata and workspace persistence.
    static class TutorialText
    {
        static readonly string[] Languages = { "ru", "en", "es", "fr", "pt-BR", "de", "uk" };
        internal static readonly Dictionary<string, string[]> Rows = Read();
        static Dictionary<string, string[]> Read()
        {
            var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
            using (var stream = typeof(TutorialText).Assembly.GetManifestResourceStream("TutorialTranslations.txt"))
            using (var reader = new StreamReader(stream))
                for (string line; (line = reader.ReadLine()) != null;)
                {
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    var fields = line.Split('¦');
                    if (fields.Length != 8 || fields.Any(String.IsNullOrWhiteSpace)) throw new InvalidDataException("Invalid tutorial translation: " + line);
                    result.Add(fields[0], fields.Skip(1).ToArray());
                }
            return result;
        }
        internal static string Get(string key) { return Get(key, Ui.Language); }
        internal static string Get(string key, string language)
        {
            int index = Array.IndexOf(Languages, language);
            return Rows[key][index < 0 ? 1 : index];
        }
    }

    static class TutorialProgress
    {
        // Each channel has one explicit onboarding campaign. Keep both keys across
        // subsequent patches, independent of the assembly/resource version. Old v1
        // progress is retained but does not suppress these user-requested campaigns.
        internal static string ProgressFileName(bool beta) { return beta ? "tutorial-beta-intro-1.txt" : "tutorial-release-intro-1.txt"; }
        internal static string PathName { get { return Path.Combine(StudioPaths.Root, "settings", ProgressFileName(StudioChannel.IsBeta)); } }
        internal static bool Seen(string path)
        {
            try { string state = File.ReadAllText(path).Trim(); return state == "completed" || state == "skipped"; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        internal static bool Save(string path, bool completed)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temporary, completed ? "completed" : "skipped");
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    sealed partial class Viewer
    {
        static readonly Brush TutorialAccent = new SolidColorBrush(Color.FromRgb(119, 217, 188));
        static readonly Brush TutorialAccentText = new SolidColorBrush(Color.FromRgb(16, 37, 31));
        sealed class TutorialStep
        {
            internal string Text, Anchor;
            internal bool Vehicle;
            internal TutorialStep(string text, string anchor = null, bool vehicle = false) { Text = text; Anchor = anchor; Vehicle = vehicle; }
        }
        sealed class TutorialCourse
        {
            internal string Id;
            internal TutorialStep[] Steps;
            internal TutorialCourse(string id, params TutorialStep[] steps) { Id = id; Steps = steps; }
        }
        static readonly TutorialStep[] TutorialMenuSteps =
        {
            new TutorialStep("menuFile", "file"), new TutorialStep("menuEdit", "edit"),
            new TutorialStep("menuImport", "import"), new TutorialStep("menuExport", "export"),
            new TutorialStep("menuSettings", "settings"), new TutorialStep("menuHelp", "help")
        };
        static readonly TutorialStep[] TutorialWorkspaceSteps =
        {
            new TutorialStep("spaces", "tabs"), new TutorialStep("spaceCarcols", "space:carcols"),
            new TutorialStep("spaceVariations", "space:carvariations"), new TutorialStep("spaceLayout", "areaSelector")
        };
        static readonly TutorialStep[] TutorialToolSteps =
        {
            new TutorialStep("view", "viewport", true), new TutorialStep("areaMenu", "areaMenu"), new TutorialStep("areaHelp", "areaHelp"), new TutorialStep("paintBar", "viewportPaint"), new TutorialStep("viewOverlays", "viewOverlays"), new TutorialStep("viewXray", "viewXray"), new TutorialStep("shade0", "shade0"), new TutorialStep("shade1", "shade1"), new TutorialStep("shade2", "shade2"), new TutorialStep("shade3", "shade3"), new TutorialStep("navAxes", "navAxes"), new TutorialStep("navZoom", "navZoom"), new TutorialStep("navPan", "navPan"), new TutorialStep("navCamera", "navCamera"), new TutorialStep("navProjection", "navProjection"), new TutorialStep("navFit", "navFit"), new TutorialStep("toolTime", "toolTime"),
            new TutorialStep("toolReflections", "toolReflections"), new TutorialStep("toolBackground", "toolBackground"),
            new TutorialStep("toolPlates", "toolPlates", true), new TutorialStep("toolWheels", "toolWheels", true),
            new TutorialStep("toolStance", "toolStance", true)
        };
        static readonly TutorialStep[] TutorialPracticeSteps = {
            new TutorialStep("assignFirst", "tuning", true), new TutorialStep("assignSecond", "tuning", true),
            new TutorialStep("reorderParts", "tuning", true),
            new TutorialStep("fitPart", "tuning", true), new TutorialStep("linkPart", "tuning", true), new TutorialStep("mirrorStructure", "tuning", true), new TutorialStep("boneNames", "tuning", true), new TutorialStep("mirrorBone", "tuning", true), new TutorialStep("unlinkPart", "tuning", true),
            new TutorialStep("wheelUnassign", "wheelEditor"), new TutorialStep("wheelAssign", "wheelEditor"),
            new TutorialStep("wheelPairs", "wheelEditor"), new TutorialStep("wheelUnlink", "wheelEditor")
        };
        static readonly TutorialStep[] TutorialVariationSteps = {
            new TutorialStep("variants", "variations", true), new TutorialStep("colorBlocks", "variationCombinationHeader", true), new TutorialStep("variationColor", "variations", true), new TutorialStep("variationLivery", "variations", true), new TutorialStep("variationKits", "variations", true), new TutorialStep("kit", "window:kit", true), new TutorialStep("variationPlate", "variations", true), new TutorialStep("variationOther", "variations", true), new TutorialStep("variationXml", "variationsXml", true), new TutorialStep("variationSave", "variations", true)
        };
        static readonly TutorialCourse[] TutorialCourses =
        {
            new TutorialCourse("intro", new[] { new TutorialStep("welcome") }.Concat(TutorialMenuSteps)
                .Concat(TutorialWorkspaceSteps).Concat(TutorialToolSteps).Concat(new[] { new TutorialStep("carcolsToolbar", "carcolsToolbar", true), new TutorialStep("carcolsColumns", "carcolsColumns", true) }).Concat(TutorialPracticeSteps.Where(s => !s.Text.StartsWith("wheel", StringComparison.Ordinal))).Concat(TutorialVariationSteps).Concat(TutorialPracticeSteps.Where(s => s.Text.StartsWith("wheel", StringComparison.Ordinal))).Concat(new[] { new TutorialStep("tourFinish", "help") }).ToArray()),
            new TutorialCourse("menus", TutorialMenuSteps),
            new TutorialCourse("workspaces", TutorialWorkspaceSteps),
            new TutorialCourse("tools", TutorialToolSteps),
            new TutorialCourse("wheels", new TutorialStep("wheelPack", "wheelImport"), new TutorialStep("wheelLinks", "wheelEditor"),
                new TutorialStep("wheelUnassign", "wheelEditor"), new TutorialStep("wheelAssign", "wheelEditor"),
                new TutorialStep("wheelPairs", "wheelEditor"), new TutorialStep("wheelUnlink", "wheelEditor"), new TutorialStep("wheelPreview", "wheelPreview"),
                new TutorialStep("wheelFieldsGuide", "wheelFields"), new TutorialStep("wheelLabel", "wheelFields"), new TutorialStep("wheelRadius", "wheelFields"),
                new TutorialStep("wheelPunctured", "wheelPreview"), new TutorialStep("wheelRim", "wheelPreview"), new TutorialStep("wheelRear", "wheelFields"),
                new TutorialStep("wheelXml", "wheelXml"), new TutorialStep("wheelSave", "wheelExport")),
            new TutorialCourse("carcols", new TutorialStep("carcolsToolbar", "carcolsToolbar", true), new TutorialStep("carcolsColumns", "carcolsColumns", true), new TutorialStep("kit", "tuning", true), new TutorialStep("parts", "tuning", true),
                new TutorialStep("boneFields", "tuning", true), new TutorialStep("assignFirst", "tuning", true), new TutorialStep("assignSecond", "tuning", true),
                new TutorialStep("reorderParts", "tuning", true),
                new TutorialStep("fitPart", "tuning", true), new TutorialStep("linkPart", "tuning", true), new TutorialStep("mirrorStructure", "tuning", true), new TutorialStep("boneNames", "tuning", true), new TutorialStep("mirrorBone", "tuning", true), new TutorialStep("unlinkPart", "tuning", true),
                new TutorialStep("tuningXml", "xml", true), new TutorialStep("kit", "window:kit", true), new TutorialStep("review", "window:review", true)),
            new TutorialCourse("variations", TutorialVariationSteps),
            new TutorialCourse("liveries", new TutorialStep("gameLivery", "viewport", true), new TutorialStep("template", "uv", true),
                new TutorialStep("uv", "uv", true), new TutorialStep("templateExport", "uv", true)),
            new TutorialCourse("packs", new TutorialStep("pack", "window:pack"), new TutorialStep("packEntries", "window:pack"),
                new TutorialStep("conflicts", "window:pack"), new TutorialStep("packExport", "window:pack")),
            new TutorialCourse("objects", new TutorialStep("objectsGuide", "objects", true), new TutorialStep("isolateGuide", "objects", true)),
            new TutorialCourse("xmlGuide", new TutorialStep("tuningXml", "xml", true), new TutorialStep("variationXml", "variationsXml", true)),
            new TutorialCourse("viewGuide", TutorialToolSteps),
            new TutorialCourse("sourceGuide", new TutorialStep("sourceGuide", "window:source")),
            new TutorialCourse("metadataGuide", new TutorialStep("search", "window:metadata"), new TutorialStep("metadataActions", "window:metadata")),
            new TutorialCourse("materialsGuide", new TutorialStep("materialsGuide", "window:materials")),
            new TutorialCourse("checksGuide", new TutorialStep("review", "window:review"), new TutorialStep("conflicts", "window:conflicts")),
            new TutorialCourse("advancedGuide", new TutorialStep("advancedGuide", "window:advanced")),
            new TutorialCourse("supportGuide", new TutorialStep("supportGuide", "window:support")),
            new TutorialCourse("panelsGuide", new TutorialStep("stancePanel", "stance", true), new TutorialStep("wheelPanel", "wheels", true))
        };
        readonly Dictionary<string, FrameworkElement> tutorialAnchors = new Dictionary<string, FrameworkElement>();
        static readonly DependencyProperty TutorialAnchorProperty = DependencyProperty.RegisterAttached("TutorialAnchor", typeof(string), typeof(Viewer));
        internal static void MarkTutorialAnchor(FrameworkElement element, string key) { element.SetValue(TutorialAnchorProperty, key); }
        readonly List<TutorialAdorner> tutorialOverlays = new List<TutorialAdorner>();
        readonly List<Window> tutorialWindows = new List<Window>();
        TutorialCourse tutorialCourse;
        TutorialAdorner tutorialCard;
        int tutorialIndex;
        string tutorialSurfaceStep;
        int tutorialStepVersion;
        bool tutorialExportDialog;
        bool tutorialChooser, firstTutorialOffered;
        DispatcherTimer tutorialOfferTimer;
        IInputElement tutorialPreviousFocus;
        bool TutorialActive { get { return tutorialOverlays.Count != 0; } }

        void InitializeTutorial()
        {
            Closed += (s, e) => { tutorialDemoClosed = true; if (tutorialResourceWaitEnd != null) tutorialResourceWaitEnd.TrySetResult(true); if (tutorialEndSignal != null) tutorialEndSignal.TrySetResult(true); if (tutorialOfferTimer != null) tutorialOfferTimer.Stop(); RemoveTutorial(); if (!tutorialLoading) DeleteTutorialScratch(); };
        }

        void OfferFirstTutorial(bool inPlace = false)
        {
            if (firstTutorialOffered || TutorialProgress.Seen(TutorialProgress.PathName)) return;
            firstTutorialOffered = true;
            tutorialOfferTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            tutorialOfferTimer.Tick += (s, e) =>
            {
                if (!IsVisible || (!IsActive && !floatingPanes.Any(w => w.IsActive)) || closingSession || loading || applyingHistory || !IsEnabled || OwnedWindows.Cast<Window>().Any(w => w.IsVisible && !floatingPanes.Contains(w))) return;
                tutorialOfferTimer.Stop();
                if (!TutorialActive) { if (inPlace) StartTutorial(TutorialCourses[0]); else LaunchTutorial(TutorialCourses[0]); }
            };
            tutorialOfferTimer.Start();
        }

        void ShowTutorialChooser()
        {
            if (loading || applyingHistory || closingSession) return;
            if (!TutorialActive && !InstallTutorial()) return;
            tutorialChooser = true;
            ShowTutorialCard(null);
        }

        void StartTutorial(TutorialCourse course)
        {
            if (tutorialSandbox && tutorialCourse != null && tutorialCourse.Id == "wheels" && course.Id != "wheels") RestoreStockWheels(0);
            if (!TutorialActive && !InstallTutorial()) return;
            tutorialPracticeStep = null; tutorialSurfaceStep = null;
            tutorialCourse = course; tutorialIndex = 0; tutorialChooser = false;
            ShowTutorialStep();
        }

        bool InstallTutorial()
        {
            SyncAreaRatios();
            tutorialPreviousFocus = Keyboard.FocusedElement;
            // All existing workspace windows are shielded, including detached editors.
            foreach (var window in new[] { this }.Concat(floatingPanes.Where(w => w.IsVisible)).Distinct())
            {
                var decorator = window.Content as AdornerDecorator;
                if (decorator == null || decorator.Child == null) continue;
                var adorner = new TutorialAdorner(decorator);
                decorator.AdornerLayer.Add(adorner);
                tutorialOverlays.Add(adorner); tutorialWindows.Add(window);
                window.PreviewKeyDown += TutorialKeyDown;
                window.PreviewTextInput += TutorialTextInput;
                window.PreviewDrop += TutorialDrop;
                window.Closed += TutorialWindowClosed;
            }
            if (tutorialOverlays.Count == 0) return false;
            // Tool popups can live in their own HWND above an adorner. Close them without invoking commands.
            CloseOtherViewportTools(null);
            InputManager.Current.PreProcessInput += TutorialPreProcessInput;
            foreach (var window in tutorialWindows) window.UpdateLayout();
            return true;
        }

        void TutorialWindowClosed(object sender, EventArgs e)
        {
            if (ReferenceEquals(sender, tutorialAux)) { tutorialAux = null; tutorialWindowKey = null; }
            if (tutorialInPlace) { EndInPlaceTutorial(); return; }
            RemoveTutorial();
            if (tutorialSandbox && !tutorialDemoClosed) Close();
        }
        void TutorialPreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            if (tutorialExportDialog) return;
            var key = e.StagingItem.Input as KeyEventArgs;
            if (e.StagingItem.Input is MouseButtonEventArgs)
            {
                if (TutorialOpenPopups().Any(popup => TutorialPopupOwnsInput(popup, Mouse.Captured as DependencyObject))) return;
                var hit = Mouse.DirectlyOver as DependencyObject;
                if ((tutorialCard == null || hit == null || !tutorialCard.IsAncestorOf(hit)) && !TutorialInputAllowed(hit)) e.Cancel();
                return;
            }
            if (key == null || !key.IsDown) return;
            if (key.Key == Key.Escape && DragFeedback.IsDragging) return;
            if (key.Key == Key.Escape)
            {
                e.Cancel();
                if (!DismissTutorialPopups()) FinishTutorial(false);
                return;
            }
            if (TutorialInputAllowed(Keyboard.FocusedElement as DependencyObject) && TutorialPracticeKey(key.Key)) return;
            if (Keyboard.Modifiers != ModifierKeys.None && !(Keyboard.Modifiers == ModifierKeys.Shift && key.Key == Key.Tab) ||
                key.Key != Key.Tab && key.Key != Key.Enter && key.Key != Key.Space) e.Cancel();
        }

        void TutorialTextInput(object sender, TextCompositionEventArgs e) { if (tutorialExportDialog) return; e.Handled = !TutorialInputAllowed(e.OriginalSource as DependencyObject); }
        void TutorialDrop(object sender, DragEventArgs e) { e.Handled = !TutorialInputAllowed(e.OriginalSource as DependencyObject) || !(e.Data.GetDataPresent(typeof(TuningEditor.Part)) || e.Data.GetDataPresent(typeof(WheelRow))); }
        void TutorialKeyDown(object sender, KeyEventArgs e)
        {
            if (tutorialExportDialog) return;
            if (e.Key == Key.Escape && DragFeedback.IsDragging) return;
            if (e.Key == Key.Escape) { if (!DismissTutorialPopups()) FinishTutorial(false); e.Handled = true; return; }
            if (TutorialInputAllowed(e.OriginalSource as DependencyObject) && TutorialPracticeKey(e.Key)) return;
            // Keep tab traversal and button activation, but consume all application shortcuts.
            if (Keyboard.Modifiers != ModifierKeys.None && !(Keyboard.Modifiers == ModifierKeys.Shift && e.Key == Key.Tab) ||
                e.Key != Key.Tab && e.Key != Key.Enter && e.Key != Key.Space) e.Handled = true;
        }

        FrameworkElement ResolveTutorialAnchor(string key)
        {
            if (key == null) return null;
            if (key == "tabs") return TutorialTargetVisible(workspaceTabs) ? workspaceTabs : null;
            if (key == "areaSelector") return panes.Where(p => TutorialTargetVisible(p.EditorButton)).Select(p => p.EditorButton).FirstOrDefault();
            FrameworkElement menu;
            if (tutorialAnchors.TryGetValue(key, out menu)) return TutorialTargetVisible(menu) ? menu : null;
            var marked = new[] { this }.Concat(floatingPanes.Where(w => w.IsVisible)).SelectMany(VisualDescendants)
                .OfType<FrameworkElement>().FirstOrDefault(e => (string)e.GetValue(TutorialAnchorProperty) == key && TutorialTargetVisible(e));
            if (marked != null) return marked;
            // Empty editors have no data-specific controls yet; keep help in their own host.
            string kind = key == "carcolsToolbar" || key == "carcolsColumns" ? "tuning" : key == "variationCombinationHeader" ? "variations" : key;
            return panes.Where(p => p.Kind == kind && TutorialTargetVisible(p.Frame))
                .OrderBy(p => p.Floating != null).Select(p => p.Frame).FirstOrDefault();
        }

        static bool TutorialTargetVisible(FrameworkElement target)
        {
            if (target == null || !target.IsVisible) return false;
            var window = Window.GetWindow(target);
            var decorator = window == null ? null : window.Content as AdornerDecorator;
            if (decorator == null || decorator.Child == null) return false;
            var bounds = TutorialAdorner.VisibleBounds(target, decorator.Child);
            return !bounds.IsEmpty && bounds.Width > 1 && bounds.Height > 1;
        }

        void ShowTutorialStep()
        {
            if (!TutorialActive || tutorialCourse == null || tutorialChooser) return;
            tutorialIndex = Math.Max(0, Math.Min(tutorialCourse.Steps.Length - 1, tutorialIndex));
            string identity = tutorialCourse.Id + "/" + tutorialIndex;
            if (tutorialSurfaceStep != identity)
            {
                tutorialSurfaceStep = identity; tutorialStepVersion++;
                tutorialExpectedAction = tutorialExpectedModel = tutorialInstruction = tutorialExportName = null;
                tutorialTaskDone = false; tutorialPracticeStep = null;
                tutorialStepFocus = tutorialDragSource = tutorialDragTarget = null;
                tutorialWaiting = false;
                DismissTutorialPopups();
            }
            var step = tutorialCourse.Steps[tutorialIndex];
            tutorialStepUnavailable = null;
            try
            {
                if (!PrepareTutorialSurface(step)) return;
                PrepareTutorialInteraction(step);
                if (tutorialSandbox && step.Text == "colorBlocks") { tutorialStepFocus = TutorialMarked("variationCombinationHeader"); TutorialReveal(tutorialStepFocus); }
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is ArgumentException || ex is InvalidOperationException || ex is System.Collections.Generic.KeyNotFoundException)) throw;
                TutorialTrace("Unavailable step " + step.Text + ": " + ex.ToString());
                tutorialStepUnavailable = TutorialText.Get("resourceUnavailable");
                tutorialInputs.Clear(); tutorialExpectedAction = tutorialExpectedModel = tutorialInstruction = null;
                tutorialDragSource = tutorialDragTarget = tutorialStepFocus = null; tutorialWaiting = false;
            }
            ShowTutorialCard(tutorialStepFocus ?? (TutorialTask ? tutorialDragTarget ?? tutorialDragSource : null) ?? ResolveTutorialAnchor(step.Anchor));
        }

        void ShowTutorialCard(FrameworkElement anchor)
        {
            var window = anchor == null ? this : Window.GetWindow(anchor);
            int host = tutorialWindows.IndexOf(window);
            if (host < 0) { host = 0; anchor = null; }
            foreach (var overlay in tutorialOverlays) { if (overlay != tutorialOverlays[host]) overlay.SetCard(null, null); overlay.SetPractice(tutorialChooser ? new FrameworkElement[0] : tutorialInputs.ToArray(), tutorialChooser ? null : tutorialDragSource, tutorialChooser ? null : tutorialDragTarget, tutorialExpectedAction == "reorder"); }
            tutorialCard = tutorialOverlays[host];
            tutorialCard.PreferredWidth = tutorialChooser ? 640 : 328;
            // Only keep the live result clear; individual field/drop anchors identify the task.
            // Protecting every editable pane forced the previous design into a permanent sidebar.
            string text = tutorialCourse == null ? "" : tutorialCourse.Steps[tutorialIndex].Text;
            bool showModel = TutorialTask || text.StartsWith("mirror", StringComparison.Ordinal) || text.StartsWith("tool", StringComparison.Ordinal) || text.StartsWith("nav", StringComparison.Ordinal) || text == "view";
            var modelPane = showModel && vehicle != null && anchor != null ? panes.FirstOrDefault(p => p.Kind == "viewport" && p.Frame.IsVisible && Window.GetWindow(p.Frame) == tutorialWindows[host]) : null;
            var activeCard = tutorialCard;
            tutorialCard.SetModel(modelPane == null ? null : modelPane.Frame, () => TutorialModelBounds(activeCard.AdornedElement));
            tutorialCard.SetProtected(new FrameworkElement[0]);
            if (text.StartsWith("mirror", StringComparison.Ordinal) && tutorialParent != null)
            {
                var link = TutorialMarked("practice-link-" + tutorialParent.Model);
                if (link != null) tutorialCard.SetProtected(new[] { link });
            }
            tutorialCard.SetContext(anchor != null ? panes.Where(p => (TutorialTask || p.Kind != "viewport") && (p.Frame == anchor || p.Frame.IsAncestorOf(anchor))).Select(p => (FrameworkElement)p.Frame).ToArray() : new FrameworkElement[0]);
            tutorialCard.SetCard(tutorialChooser ? BuildTutorialChooser() : BuildTutorialStep(anchor), anchor, tutorialChooser ? "chooser" : tutorialStepVersion + "/" + tutorialWaiting + "/" + tutorialLoading);
            tutorialWindows[host].Activate();
            tutorialCard.FocusCard();
        }

        Rect TutorialModelBounds(Visual relativeTo)
        {
            string level = levels.SelectedItem as string;
            if (vehicle == null || level == null || !vehicle.Levels.ContainsKey(level) || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return Rect.Empty;
            var bounds = Rect3D.Empty;
            foreach (var piece in vehicle.Levels[level]) bounds.Union(piece.Model.Bounds);
            if (bounds.IsEmpty) return Rect.Empty;
            var forward = camera.LookDirection; forward.Normalize();
            var right = Vector3D.CrossProduct(forward, camera.UpDirection); right.Normalize();
            var up = Vector3D.CrossProduct(right, forward); up.Normalize();
            double width = viewport.ActualWidth, height = viewport.ActualHeight;
            double focal = width / (2 * Math.Tan(camera.FieldOfView * Math.PI / 360));
            var result = Rect.Empty;
            for (int i = 0; i < 8; i++)
            {
                var point = new Point3D(bounds.X + ((i & 1) == 0 ? 0 : bounds.SizeX), bounds.Y + ((i & 2) == 0 ? 0 : bounds.SizeY), bounds.Z + ((i & 4) == 0 ? 0 : bounds.SizeZ));
                var delta = point - camera.Position; double depth = Vector3D.DotProduct(delta, forward);
                if (depth <= camera.NearPlaneDistance) return TutorialAdorner.VisibleBounds(viewport, relativeTo);
                double scale = viewport.Camera == orthographic ? width / orthographic.Width : focal / depth;
                result.Union(viewport.TranslatePoint(new Point(width / 2 + Vector3D.DotProduct(delta, right) * scale, height / 2 - Vector3D.DotProduct(delta, up) * scale), (UIElement)relativeTo));
            }
            result.Inflate(16, 16); result.Intersect(TutorialAdorner.VisibleBounds(viewport, relativeTo)); return result;
        }

        StackPanel TutorialStack() { return new StackPanel { Margin = new Thickness(12) }; }
        static TextBlock TutorialLabel(string text, double size = 12)
        {
            return new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
        }
        Button TutorialButton(string text, Action action, bool primary = false)
        {
            var button = new Button { Content = text, FontSize = 12, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 4, 0), MinHeight = 32, Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(186, 206, 201)) };
            var style = new Style(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6)); border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty)); border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); border.AppendChild(presenter); button.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, primary ? TutorialAccent : new SolidColorBrush(Color.FromArgb(25, 119, 217, 188)))); hover.Setters.Add(new Setter(Control.ForegroundProperty, primary ? TutorialAccentText : TutorialAccent)); style.Triggers.Add(hover);
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false }; disabled.Setters.Add(new Setter(OpacityProperty, 0.4)); style.Triggers.Add(disabled); button.Style = style;
            button.Tag = primary;
            if (primary) { button.Background = TutorialAccent; button.Foreground = TutorialAccentText; }
            button.Click += (s, e) => action();
            return button;
        }

        FrameworkElement BuildTutorialStep(FrameworkElement anchor)
        {
            int renderedVersion = tutorialStepVersion;
            var step = tutorialCourse.Steps[tutorialIndex];
            var layout = new Grid { Margin = new Thickness(16) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new StackPanel(); var top = new DockPanel();
            var close = TutorialButton("×", () => FinishTutorial(false)); close.ToolTip = TutorialText.Get("close"); close.Width = 26; close.MinHeight = 24; close.Padding = new Thickness(0); close.Margin = new Thickness(8, -4, -4, 0);
            System.Windows.Automation.AutomationProperties.SetName(close, TutorialText.Get("close"));
            DockPanel.SetDock(close, Dock.Right); top.Children.Add(close);
            var caption = TutorialLabel(TutorialText.Get(tutorialCourse.Id + ".title") + "   " + (tutorialIndex + 1) + " / " + tutorialCourse.Steps.Length, 10.5); caption.Foreground = new SolidColorBrush(Color.FromRgb(164, 183, 180)); top.Children.Add(caption); header.Children.Add(top);
            var title = TutorialLabel(TutorialText.Get(step.Text + ".title"), 17); title.FontWeight = FontWeights.SemiBold; title.Margin = new Thickness(0, 7, 0, 12); header.Children.Add(title); layout.Children.Add(header);
            var body = new StackPanel();
            string bodyKey = step.Text + (tutorialSandbox && TutorialText.Rows.ContainsKey(step.Text + ".practice.body") ? ".practice.body" : ".body");
            bool unavailable = tutorialResourceFailure != null || tutorialStepUnavailable != null;
            var description = TutorialLabel(tutorialResourceFailure ?? tutorialStepUnavailable ?? TutorialText.Get(bodyKey), 12.5); description.LineHeight = 18; description.Foreground = new SolidColorBrush(Color.FromRgb(215, 225, 224)); body.Children.Add(description);
            if (tutorialResourceFailure != null && !tutorialLoading)
                body.Children.Add(TutorialButton(TutorialText.Get("retryDownload"), RetryTutorialExample));
            var note = "";
            if (!unavailable && step.Vehicle && vehicle == null) note = TutorialText.Get("noVehicle");
            if (!unavailable && step.Anchor != null && anchor == null) note += "\n" + TutorialText.Get("missingPanel");
            if (step.Text == "search" || step.Text == "menuImport") note += "\n" + TutorialText.Get("searchNote");
            if (!String.IsNullOrWhiteSpace(note)) body.Children.Add(TutorialLabel(note.Trim(), 11));
            if (!String.IsNullOrEmpty(tutorialInstruction))
            {
                var instruction = TutorialLabel(tutorialInstruction, 11); instruction.Foreground = TutorialAccent; instruction.Margin = new Thickness(0, 6, 0, 8); body.Children.Add(instruction);
            }
            if (!unavailable && tutorialSandbox && vehicle == null && !tutorialLoading && !String.IsNullOrEmpty(tutorialActionResult)) body.Children.Add(TutorialLabel(tutorialActionResult, 11));
            if (TutorialTask)
            {
                var reset = TutorialButton(TutorialText.Get("practiceReset"), () => { if (renderedVersion != tutorialStepVersion) return; tutorialCard.RestartTask(); tutorialPracticeStep = null; ShowTutorialStep(); }); reset.HorizontalAlignment = HorizontalAlignment.Left; reset.FontSize = 11; reset.Padding = new Thickness(0, 4, 4, 4); reset.MinHeight = 24; body.Children.Add(reset);
                if (tutorialExpectedAction == "lessonExport") body.Children.Add(TutorialButton(TutorialText.Get("lessonExport"), ExportTutorialLesson));
            }
            if (tutorialWaiting || tutorialLoading) body.Children.Add(TutorialLabel(TutorialText.Get("demoLoading"), 11));
            var reading = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 220 }; Grid.SetRow(reading, 1); layout.Children.Add(reading);
            var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) }; Grid.SetRow(footer, 2);
            var progress = new Grid { Height = 2, Margin = new Thickness(0, 0, 0, 12) };
            progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(tutorialIndex + 1, GridUnitType.Star) }); progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, tutorialCourse.Steps.Length - tutorialIndex - 1), GridUnitType.Star) });
            progress.Children.Add(new Border { Background = TutorialAccent, CornerRadius = new CornerRadius(1) }); var remaining = new Border { Background = new SolidColorBrush(Color.FromRgb(60, 75, 76)) }; Grid.SetColumn(remaining, 1); progress.Children.Add(remaining); footer.Children.Add(progress);
            var actions = new DockPanel { LastChildFill = false };
            var back = TutorialButton(TutorialText.Get("back"), () => { if (renderedVersion != tutorialStepVersion) return; tutorialIndex--; ShowTutorialStep(); }); back.IsEnabled = tutorialIndex > 0; actions.Children.Add(back);
            bool last = tutorialIndex == tutorialCourse.Steps.Length - 1;
            var forward = TutorialButton(TutorialText.Get(last ? "done" : unavailable ? "skipStep" : tutorialIndex == 0 ? "start" : "next"), () => { if (renderedVersion != tutorialStepVersion) return; if (last) FinishTutorial(true); else { tutorialIndex++; ShowTutorialStep(); } }, !unavailable || last);
            forward.Tag = true; // Navigation role is independent of the button's visual emphasis.
            forward.IsEnabled = !tutorialWaiting && (!tutorialLoading || !step.Vehicle) && (!TutorialTask || tutorialTaskDone); DockPanel.SetDock(forward, Dock.Right); actions.Children.Add(forward);
            if (!last && !unavailable) { var skip = TutorialButton(TutorialText.Get("skipStep"), () => { if (renderedVersion != tutorialStepVersion) return; tutorialIndex++; ShowTutorialStep(); }); skip.FontSize = 11; DockPanel.SetDock(skip, Dock.Right); actions.Children.Add(skip); }
            footer.Children.Add(actions);
            var skipTour = TutorialButton(TutorialText.Get("skipTour"), () => { if (renderedVersion == tutorialStepVersion) FinishTutorial(false); });
            skipTour.HorizontalAlignment = HorizontalAlignment.Left; skipTour.FontSize = 11; skipTour.Margin = new Thickness(0, 5, 0, 0); skipTour.Padding = new Thickness(0, 5, 10, 5); skipTour.MinHeight = 28;
            System.Windows.Automation.AutomationProperties.SetAutomationId(skipTour, "TutorialSkipTour");
            footer.Children.Add(skipTour); layout.Children.Add(footer); return layout;
        }

        FrameworkElement BuildTutorialChooser()
        {
            var body = TutorialStack();
            var top = new DockPanel(); var close = TutorialButton("×", () => { if (tutorialInPlace) EndInPlaceTutorial(); else if (tutorialSandbox) Close(); else EndTutorialOverview(); });
            System.Windows.Automation.AutomationProperties.SetName(close, TutorialText.Get("close"));
            DockPanel.SetDock(close, Dock.Right); top.Children.Add(close); top.Children.Add(TutorialLabel(TutorialText.Get("choose"), 17)); body.Children.Add(top);
            var example = TutorialButton(TutorialText.Get("exampleAction"), () => LaunchTutorial(TutorialCourses[0]), true); example.Tag = "TutorialExample"; example.HorizontalAlignment = HorizontalAlignment.Stretch; example.Margin = new Thickness(0, 8, 0, 6); body.Children.Add(example);
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            body.Children.Add(grid);
            foreach (var course in TutorialCourses.OrderBy(c => c.Id == "intro" ? 0 : c.Id == "variations" ? 1 : c.Id == "wheels" ? 2 : 3))
            {
                var selected = course;
                var button = TutorialButton("", () => LaunchProjectTutorial(selected)); button.Tag = "TutorialCourse:" + course.Id;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var labels = new StackPanel(); var name = TutorialLabel(TutorialText.Get(course.Id + ".title")); name.Margin = new Thickness(0, 0, 0, 4); labels.Children.Add(name);
                var summary = TutorialLabel(TutorialText.Get(course.Id + ".summary"), 12); summary.Margin = new Thickness(0); labels.Children.Add(summary); button.Content = labels;
                grid.Children.Add(button);
            }
            body.Children.Add(TutorialLabel(TutorialText.Get("chooserNote"), 12));
            return body;
        }

        void FinishTutorial(bool completed)
        {
            if (!tutorialChooser && tutorialCourse != null && tutorialCourse.Id == "intro")
            {
                if (!TutorialProgress.Save(TutorialProgress.PathName, completed)) status.Text = TutorialText.Get("saveFailed");
            }
            CloseTutorialAux();
            if (completed) { tutorialChooser = true; ShowTutorialCard(null); }
            else { if (tutorialInPlace) EndInPlaceTutorial(); else { EndTutorialOverview(); if (tutorialSandbox) Close(); } }
        }

        void RemoveTutorial()
        {
            CloseTutorialAux();
            InputManager.Current.PreProcessInput -= TutorialPreProcessInput;
            for (int i = 0; i < tutorialOverlays.Count; i++)
            {
                var overlay = tutorialOverlays[i]; var layer = AdornerLayer.GetAdornerLayer(overlay.AdornedElement);
                if (layer != null) layer.Remove(overlay);
                overlay.Dispose();
                tutorialWindows[i].PreviewKeyDown -= TutorialKeyDown;
                tutorialWindows[i].PreviewTextInput -= TutorialTextInput;
                tutorialWindows[i].PreviewDrop -= TutorialDrop;
                tutorialWindows[i].Closed -= TutorialWindowClosed;
            }
            tutorialOverlays.Clear(); tutorialWindows.Clear(); tutorialCard = null; tutorialCourse = null;
            tutorialInputs.Clear();
            var previous = tutorialPreviousFocus as UIElement;
            if (previous != null && previous.IsVisible && previous.IsEnabled && IsVisible) Keyboard.Focus(previous);
            tutorialPreviousFocus = null;
            if (IsVisible) UpdateLayout();
            foreach (var window in floatingPanes.Where(w => w.IsVisible)) window.UpdateLayout();
        }

        // The entire adorner captures mouse input, including the highlighted hole.
        // Highlight geometry is recalculated from the live element in WPF DIPs on every layout.
        sealed class TutorialAdorner : Adorner, IDisposable
        {
            readonly VisualCollection visuals;
            readonly Canvas canvas = new Canvas();
            readonly Grid backdrop = new Grid { IsHitTestVisible = false };
            readonly Image blurred = new Image { Stretch = Stretch.Fill, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 7, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance } };
            readonly TutorialMarks marks;
            internal readonly Border card;
            internal double PreferredWidth = 328;
            readonly ScrollViewer scroll;
            FrameworkElement target;
            FrameworkElement[] protectedElements = new FrameworkElement[0], practiceInputs = new FrameworkElement[0];
            FrameworkElement practiceSource, practiceTarget;
            bool practiceEdge, disposed;
            Rect spotlight = Rect.Empty, placed = Rect.Empty;
            Size capturedSize;
            Size measuredSize;
            string placementKey;
            bool completed;
            FrameworkElement[] contextElements = new FrameworkElement[0];
            FrameworkElement modelFrame;
            Func<Rect> modelBounds;
            double fittedWidth = Double.PositiveInfinity, fittedHeight = Double.PositiveInfinity;
            Size clippedSize;
            Rect[] clippedHoles = new Rect[0];
            readonly DispatcherTimer gesture = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            readonly DispatcherTimer capture = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            sealed class TutorialMarks : FrameworkElement
            {
                readonly TutorialAdorner owner;
                internal TutorialMarks(TutorialAdorner owner) { this.owner = owner; IsHitTestVisible = false; }
                protected override void OnRender(DrawingContext dc) { owner.DrawMarks(dc); }
            }
            internal TutorialAdorner(AdornerDecorator decorator) : base(decorator.Child)
            {
                visuals = new VisualCollection(this); visuals.Add(canvas);
                backdrop.Children.Add(blurred);
                backdrop.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(95, 10, 15, 17)) });
                marks = new TutorialMarks(this);
                canvas.Children.Add(backdrop); canvas.Children.Add(marks);
                scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                card = new Border { Background = new SolidColorBrush(Color.FromRgb(31, 39, 42)), BorderBrush = new SolidColorBrush(Color.FromArgb(65, 119, 217, 188)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = scroll,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 5, Opacity = 0.32 } };
                KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
                canvas.Children.Add(card); card.Visibility = Visibility.Collapsed;
                AdornedElement.LayoutUpdated += LayoutChanged;
                gesture.Tick += (s, e) => marks.InvalidateVisual();
                capture.Tick += (s, e) => { capture.Stop(); CaptureBackdrop(); };
            }
            internal void SetProtected(FrameworkElement[] elements) { protectedElements = elements; }
            internal void SetModel(FrameworkElement frame, Func<Rect> bounds) { modelFrame = frame; modelBounds = bounds; }
            internal void SetContext(FrameworkElement[] elements) { contextElements = elements; }
            internal void CompleteTask() { gesture.Stop(); completed = true; if (card.ActualHeight > 0) card.Height = card.ActualHeight; }
            internal void RestartTask() { completed = false; }
            internal void SetPractice(FrameworkElement[] inputs, FrameworkElement source, FrameworkElement destination, bool edge)
            {
                practiceInputs = inputs; practiceSource = source; practiceTarget = destination; practiceEdge = edge;
                if (source != null) gesture.Start(); else gesture.Stop(); marks.InvalidateVisual();
            }
            protected override int VisualChildrenCount { get { return visuals.Count; } }
            protected override Visual GetVisualChild(int index) { return visuals[index]; }
            protected override Size MeasureOverride(Size constraint)
            {
                var size = AdornedElement.RenderSize;
                if (size != measuredSize) { fittedWidth = fittedHeight = Double.PositiveInfinity; measuredSize = size; }
                card.Width = Math.Max(1, Math.Min(fittedWidth, Math.Min(PreferredWidth, size.Width - 32))); card.MaxHeight = Math.Max(1, Math.Min(fittedHeight, size.Height - 32));
                backdrop.Width = marks.Width = size.Width; backdrop.Height = marks.Height = size.Height;
                canvas.Measure(size); return size;
            }
            protected override Size ArrangeOverride(Size size) { canvas.Arrange(new Rect(size)); Place(size); return size; }
            internal void SetCard(FrameworkElement content, FrameworkElement anchor, string key = null)
            {
                bool keep = content != null && key != null && key == placementKey;
                placementKey = key;
                scroll.Content = content; scroll.VerticalScrollBarVisibility = content is Grid ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto; target = anchor; card.Visibility = content == null ? Visibility.Collapsed : Visibility.Visible;
                if (!keep) { placed = Rect.Empty; fittedWidth = fittedHeight = Double.PositiveInfinity; completed = false; card.Height = Double.NaN; }
                InvalidateMeasure(); marks.InvalidateVisual();
                if (content == null) { protectedElements = new FrameworkElement[0]; modelFrame = null; modelBounds = null; }
                // No content reparenting, columns, sidebars or viewport resizing.
                if (!capture.IsEnabled) capture.Start();
            }
            internal void CaptureBackdrop()
            {
                if (disposed || RenderSize.Width < 1 || RenderSize.Height < 1) return;
                double scale = Math.Min(1, 1500 / RenderSize.Width);
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(RenderSize.Width * scale)), Math.Max(1, (int)Math.Ceiling(RenderSize.Height * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(AdornedElement); bitmap.Freeze(); blurred.Source = bitmap; capturedSize = RenderSize;
            }
            internal bool BlurReady { get { return blurred.Source != null; } }
            internal void FocusCard()
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (card.IsVisible)
                    {
                        var buttons = VisualDescendants(card).OfType<Button>().Where(b => b.IsEnabled).ToArray();
                        var next = buttons.LastOrDefault(b => Equals(b.Tag, true)) ?? buttons.FirstOrDefault(); if (next != null) next.Focus();
                    }
                }), DispatcherPriority.Loaded);
            }
            void LayoutChanged(object sender, EventArgs e) { Place(RenderSize); }
            static Point Nearest(Rect rect, Point point) { return new Point(Math.Max(rect.Left, Math.Min(rect.Right, point.X)), Math.Max(rect.Top, Math.Min(rect.Bottom, point.Y))); }
            internal static Rect FreeCardBounds(Size size, Size cardSize, Rect focus, Rect[] blocked)
            {
                const double margin = 16, gap = 16;
                var obstacles = blocked.Where(r => !r.IsEmpty).ToArray();
                var xs = new List<double> { margin, size.Width - cardSize.Width - margin, (size.Width - cardSize.Width) / 2 };
                var ys = new List<double> { margin, size.Height - cardSize.Height - margin, (size.Height - cardSize.Height) / 2 };
                foreach (var r in obstacles.Concat(focus.IsEmpty ? new Rect[0] : new[] { focus }))
                { xs.Add(r.Right + gap); xs.Add(r.Left - cardSize.Width - gap); xs.Add(r.Left + (r.Width - cardSize.Width) / 2); ys.Add(r.Bottom + gap); ys.Add(r.Top - cardSize.Height - gap); ys.Add(r.Top + (r.Height - cardSize.Height) / 2); }
                var area = new Rect(margin, margin, Math.Max(0, size.Width - margin * 2), Math.Max(0, size.Height - margin * 2));
                Rect best = Rect.Empty; double score = Double.MaxValue;
                var centre = focus.IsEmpty ? new Point(size.Width / 2, size.Height / 2) : new Point(focus.X + focus.Width / 2, focus.Y + focus.Height / 2);
                foreach (double x in xs) foreach (double y in ys)
                {
                    var candidate = new Rect(x, y, cardSize.Width, cardSize.Height);
                    if (!area.Contains(candidate) || obstacles.Any(r => r.IntersectsWith(candidate))) continue;
                    double distance = focus.IsEmpty ? (new Point(x + cardSize.Width / 2, y + cardSize.Height / 2) - centre).LengthSquared : (Nearest(candidate, centre) - centre).LengthSquared;
                    // Align a local popover to the focus instead of to a distant window edge.
                    distance += Math.Abs(y + cardSize.Height / 2 - centre.Y) * 2;
                    if (distance < score) { score = distance; best = candidate; }
                }
                return best;
            }
            void Place(Size size)
            {
                if (disposed || size.Width < 1 || size.Height < 1) return;
                var next = PracticeBounds(target);
                if (next != spotlight) { spotlight = next; marks.InvalidateVisual(); }
                var blocked = ProtectedBounds;
                if (card.Visibility == Visibility.Visible)
                {
                    // Prefer a full-size card outside the whole focus area. Only actual controls/model
                    // are hard exclusions: broad overview anchors are not a reason to create a sidebar.
                    var preferred = blocked.Concat(spotlight.IsEmpty ? new Rect[0] : new[] { spotlight }).ToArray();
                    var retained = placed.IsEmpty ? Rect.Empty : new Rect(placed.Location, card.DesiredSize);
                    Rect bounds = !retained.IsEmpty && new Rect(size).Contains(retained) && (completed || !blocked.Any(r => r.IntersectsWith(retained))) ? retained : FreeCardBounds(size, card.DesiredSize, spotlight, preferred);
                    if (bounds.IsEmpty) bounds = FreeCardBounds(size, card.DesiredSize, spotlight, blocked);
                    if (bounds.IsEmpty)
                    {
                        foreach (double width in new[] { card.Width, 288.0, 256.0 }) foreach (double height in new[] { Math.Min(card.DesiredSize.Height, 300), 240.0, 180.0 })
                        {
                            if (width > card.Width || width > size.Width - 32 || height > card.DesiredSize.Height || width == card.Width && height == card.DesiredSize.Height) continue;
                            var proposed = FreeCardBounds(size, new Size(width, height), spotlight, blocked);
                            if (proposed.IsEmpty) continue;
                            fittedWidth = width; fittedHeight = height; InvalidateMeasure(); return;
                        }
                    }
                    if (bounds.IsEmpty) bounds = new Rect(16, Math.Max(16, size.Height - card.DesiredSize.Height - 16), card.DesiredSize.Width, card.DesiredSize.Height);
                    if (Canvas.GetLeft(card) != bounds.X) Canvas.SetLeft(card, bounds.X);
                    if (Canvas.GetTop(card) != bounds.Y) Canvas.SetTop(card, bounds.Y);
                    if (placed != bounds) { placed = bounds; marks.InvalidateVisual(); }
                }
                var holes = ClearBounds;
                if (size != clippedSize || !holes.SequenceEqual(clippedHoles))
                {
                    Geometry shade = new RectangleGeometry(new Rect(size));
                    foreach (var rect in holes)
                    {
                        var hole = rect; hole.Inflate(6, 6);
                        shade = new CombinedGeometry(GeometryCombineMode.Exclude, shade, new RectangleGeometry(hole, 7, 7));
                    }
                    backdrop.Clip = shade; clippedSize = size; clippedHoles = holes;
                }
                if (capturedSize != size && !capture.IsEnabled) capture.Start();
            }
            internal static Rect VisibleBounds(FrameworkElement target, Visual relativeTo)
            {
                try
                {
                    var bounds = target.TransformToVisual(relativeTo).TransformBounds(new Rect(target.RenderSize));
                    for (DependencyObject current = target; current != null; current = VisualTreeHelper.GetParent(current))
                    {
                        var visual = current as Visual; if (visual == null) break;
                        var element = current as UIElement;
                        if (element != null && (element.ClipToBounds || current == relativeTo)) bounds.Intersect(visual.TransformToVisual(relativeTo).TransformBounds(new Rect(element.RenderSize)));
                        var clip = VisualTreeHelper.GetClip(visual); if (clip != null) bounds.Intersect(visual.TransformToVisual(relativeTo).TransformBounds(clip.Bounds));
                        if (bounds.IsEmpty || current == relativeTo) break;
                    }
                    return bounds;
                }
                catch (InvalidOperationException) { return Rect.Empty; }
            }
            void DrawMarks(DrawingContext dc)
            {
                if (!spotlight.IsEmpty) dc.DrawRoundedRectangle(null, new Pen(TutorialAccent, 1.5), spotlight, 5, 5);
                var from = PracticeBounds(practiceSource); var to = PracticeBounds(practiceTarget);
                if (practiceEdge && !to.IsEmpty) to.Height = Math.Min(5, to.Height);
                var pen = new Pen(TutorialAccent, 1.5);
                if (!from.IsEmpty) dc.DrawRoundedRectangle(null, pen, from, 4, 4);
                if (!to.IsEmpty) dc.DrawRoundedRectangle(null, pen, to, 4, 4);
                // Arrows are only a drag gesture demonstration, never a long line from the card.
                if (!from.IsEmpty && !to.IsEmpty)
                {
                    var a = new Point(from.X + from.Width / 2, from.Y + from.Height / 2); var b = new Point(to.X + to.Width / 2, to.Y + to.Height / 2); var direction = b - a;
                    if (direction.Length > 10)
                    {
                        dc.DrawLine(new Pen(Brushes.Black, 3), a, b); dc.DrawLine(pen, a, b); direction.Normalize(); var across = new Vector(-direction.Y, direction.X);
                        dc.DrawLine(pen, b, b - direction * 11 + across * 5); dc.DrawLine(pen, b, b - direction * 11 - across * 5);
                        double phase = DateTime.UtcNow.Ticks % TimeSpan.TicksPerSecond / (double)TimeSpan.TicksPerSecond;
                        dc.DrawEllipse(TutorialAccent, null, a + (b - a) * phase, 4, 4);
                    }
                }
            }
            Rect PracticeBounds(FrameworkElement element)
            {
                if (element == null || !element.IsVisible || PresentationSource.FromVisual(element) != PresentationSource.FromVisual(this)) return Rect.Empty;
                var bounds = VisibleBounds(element, AdornedElement); bounds.Intersect(new Rect(RenderSize)); return bounds;
            }
            Rect[] ClearBounds { get { return contextElements.Concat(protectedElements).Concat(new[] { modelFrame, target, practiceSource, practiceTarget }).Where(e => e != null).Select(PracticeBounds).Where(r => !r.IsEmpty).ToArray(); } }
            internal Rect[] FocusHoles { get { return ClearBounds; } }
            internal Rect[] ProtectedBounds
            {
                get
                {
                    var exact = new[] { practiceSource, practiceTarget, target }.Where(e => e != null).Select(PracticeBounds).Where(r => !r.IsEmpty && r.Width * r.Height < RenderSize.Width * RenderSize.Height * 0.24);
                    var result = protectedElements.Select(PracticeBounds).Where(r => !r.IsEmpty && r.Width * r.Height < RenderSize.Width * RenderSize.Height * 0.8).Concat(exact).ToList();
                    result.AddRange(contextElements.Where(e => e != modelFrame).Select(PracticeBounds).Where(r => !r.IsEmpty && r.Width * r.Height < RenderSize.Width * RenderSize.Height * 0.8));
                    if (modelFrame != null && modelBounds != null) { var model = modelBounds(); if (!model.IsEmpty) result.Add(model); }
                    var source = PracticeBounds(practiceSource); var destination = PracticeBounds(practiceTarget);
                    if (!source.IsEmpty && !destination.IsEmpty) { source.Union(destination); source.Inflate(4, 4); result.Add(source); }
                    return result.ToArray();
                }
            }
            protected override HitTestResult HitTestCore(PointHitTestParameters parameters)
            {
                return practiceInputs.Any(input => PracticeBounds(input).Contains(parameters.HitPoint)) ? null : new PointHitTestResult(this, parameters.HitPoint);
            }
            public void Dispose()
            {
                disposed = true; gesture.Stop(); capture.Stop(); AdornedElement.LayoutUpdated -= LayoutChanged;
                practiceInputs = protectedElements = new FrameworkElement[0]; practiceSource = practiceTarget = target = modelFrame = null; modelBounds = null; scroll.Content = null; blurred.Source = null;
            }
        }

    }
}






