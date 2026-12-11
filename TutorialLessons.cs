using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class TutorialPendingBone
        {
            internal int Part, Input, Caret;
            internal string Text;
            internal bool Focused;
        }
        readonly System.Collections.Generic.List<TutorialPendingBone> tutorialPendingBones = new System.Collections.Generic.List<TutorialPendingBone>();
        void CaptureTutorialPendingBones()
        {
            tutorialPendingBones.Clear(); if (tuningEditor == null) return;
            var parts = tuningEditor.PreviewParts;
            foreach (var node in tuningTree.Items.OfType<TreeViewItem>().SelectMany(c => c.Items.OfType<TreeViewItem>()))
            {
                var part = node.Tag as TuningEditor.Part; if (part == null) continue;
                var row = node.Header as FrameworkElement; if (row == null) continue;
                var fields = VisualDescendants(row).OfType<TextBox>().Where(b => b.Tag is string).ToArray();
                for (int i = 0; i < fields.Length; i++) if (fields[i].Text != (string)fields[i].Tag)
                    tutorialPendingBones.Add(new TutorialPendingBone { Part = Array.IndexOf(parts, part), Input = i, Text = fields[i].Text, Caret = fields[i].CaretIndex, Focused = fields[i].IsKeyboardFocused });
            }
        }
        void RestoreTutorialPendingBones()
        {
            if (tuningEditor == null) return; var parts = tuningEditor.PreviewParts;
            foreach (var saved in tutorialPendingBones)
            {
                if (saved.Part < 0 || saved.Part >= parts.Length) continue;
                var node = tuningTree.Items.OfType<TreeViewItem>().SelectMany(c => c.Items.OfType<TreeViewItem>()).FirstOrDefault(n => n.Tag == parts[saved.Part]);
                if (node == null) continue;
                var fields = VisualDescendants((FrameworkElement)node.Header).OfType<TextBox>().Where(b => b.Tag is string).ToArray();
                if (saved.Input >= fields.Length) continue;
                var field = fields[saved.Input]; field.Text = saved.Text; field.CaretIndex = Math.Min(saved.Caret, field.Text.Length);
                if (saved.Focused && field.IsVisible) field.Focus();
            }
            tutorialPendingBones.Clear();
        }
        FrameworkElement tutorialStepFocus;
        string tutorialExportName;
        XElement TutorialCombination { get { return EnsureVehicleMetadata().Variation.Element("colors").Elements("Item").First(); } }

        void PrepareExtendedTutorialStep(string text, bool entering)
        {
            if (text == "mirrorStructure" || text == "mirrorBone")
            {
                if (entering)
                {
                    tuningEditor.Link(tutorialParent, tutorialChild);
                    tuningEditor.SetLinkBone(tutorialChild.Model, text == "mirrorBone" ? tutorialLeftBone : tutorialRightBone);
                    SetTuningPart(tutorialParent, true); UpdateTuningTree();
                    foreach (var category in tuningTree.Items.OfType<TreeViewItem>()) category.IsExpanded = Equals(category.Tag, tutorialParent.Type);
                    tuningTree.UpdateLayout();
                }
                tutorialInstruction = tutorialParent.Model + " · bone=" + tutorialLeftBone + "\n" + tutorialChild.Model + " · linkMods.bone=" + tutorialRightBone;
                tutorialStepFocus = TutorialMarked("practice-linkBone-" + tutorialChild.Model);
                if (text == "mirrorBone") { tutorialExpectedAction = "mirrorBone"; tutorialExpectedModel = tutorialRightBone; tutorialDragSource = tutorialStepFocus; }
                if (entering) TutorialReveal(tutorialStepFocus);
            }
            else if (text.StartsWith("variation", StringComparison.Ordinal) && text != "variationXml")
            {
                var data = EnsureVehicleMetadata();
                if (text == "variationColor")
                {
                    if (entering) data.SetCombinationColor(TutorialCombination, 0, "0");
                    tutorialExpectedAction = text; tutorialExpectedModel = "27"; tutorialStepFocus = TutorialMarked("variationColor0");
                }
                else if (text == "variationLivery")
                {
                    if (entering)
                    {
                        var flags = TutorialCombination.Element("liveries"); if (flags == null) { flags = new XElement("liveries"); TutorialCombination.Add(flags); }
                        if (!flags.HasElements) flags.Add(VehicleMetadata.Value("Item", false));
                        flags.Elements("Item").First().SetAttributeValue("value", "false"); MetadataEdited(true);
                    }
                    tutorialExpectedAction = text; tutorialExpectedModel = "true"; tutorialStepFocus = TutorialMarked("variationLivery");
                }
                else if (text == "variationPlate")
                {
                    if (entering)
                    {
                        if (!data.Variation.Descendants("Probabilities").Elements("Item").Any()) data.AddVariationRow("plateProbabilities");
                        data.Variation.Descendants("Probabilities").Elements("Item").First().Element("Value").SetAttributeValue("value", "100"); MetadataEdited(true);
                    }
                    tutorialExpectedAction = text; tutorialExpectedModel = "50"; tutorialStepFocus = TutorialMarked("variationPlate");
                }
                else if (text == "variationKits") tutorialStepFocus = TutorialMarked("variationKits");
                else if (text == "variationSave") { tutorialExpectedAction = "lessonExport"; tutorialExpectedModel = "variations"; tutorialExportName = "variations"; }
                else tutorialStepFocus = TutorialMarked("variationBody");
                if (text == "variationColor" || text == "variationLivery" || text == "variationPlate")
                {
                    // Structural metadata refresh is queued by the editor; resolve the new control afterwards.
                    string identity = tutorialPracticeStep;
                    if (entering) Dispatcher.BeginInvoke(new Action(() => {
                        if (!TutorialActive || identity != tutorialPracticeStep) return;
                        ShowTutorialStep(); var focus = tutorialStepFocus; if (focus != null) focus.BringIntoView();
                    }), DispatcherPriority.ContextIdle);
                    tutorialDragSource = tutorialStepFocus;
                    tutorialInstruction = text == "variationColor" ? "Primary ID → 27" : text == "variationPlate" ? "Value → 50" : "liveries[0] → true";
                }
                else if (entering && tutorialStepFocus != null) tutorialStepFocus.BringIntoView();
            }
            else if (text.StartsWith("wheel", StringComparison.Ordinal) && tutorialWheelPanel != null)
                tutorialWheelPanel.PrepareExtendedLesson(text, entering);
        }

        bool ExtendedTutorialActionMatches(string action)
        {
            if (action == "variationColor") return TutorialCombination.Element("indices").Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)[0] == "27";
            if (action == "variationLivery") return (string)TutorialCombination.Element("liveries").Elements("Item").First().Attribute("value") == "true";
            if (action == "variationPlate") return (string)EnsureVehicleMetadata().Variation.Descendants("Probabilities").Elements("Item").First().Element("Value").Attribute("value") == "50";
            if (action == "lessonExport") return File.Exists(Path.Combine(tutorialScratch, "exports", tutorialExportName == "wheels" ? "wheels_carcols.meta" : "carvariations.meta"));
            return true;
        }

        void ExportTutorialLesson()
        {
            if (!tutorialSandbox || tutorialScratch == null) return;
            string directory = Path.Combine(tutorialScratch, "exports"); Directory.CreateDirectory(directory);
            if (tutorialExportName == "wheels") tutorialWheelPanel.ExportTutorialWheels(Path.Combine(directory, "wheels_carcols.meta"));
            else
            {
                // Use the same kit-reference synchronization used by the real combined export.
                (PrepareKitVariations(true) ?? EnsureVehicleMetadata().VariationExport(false)).Save(Path.Combine(directory, "carvariations.meta"));
                XDocument.Parse(tuningEditor.PreviewXml()).Save(Path.Combine(directory, "carcols.meta"));
            }
            if (!Environment.GetCommandLineArgs().Any(arg => arg.StartsWith("--check", StringComparison.Ordinal)))
            {
                tutorialExportDialog = true;
                try
                {
                    var dialog = new Microsoft.Win32.SaveFileDialog { FileName = tutorialExportName == "wheels" ? "wheels_carcols.meta" : "carvariations.meta", Filter = "GTA V (*.meta)|*.meta", OverwritePrompt = true };
                    if (dialog.ShowDialog(this) != true) return;
                    string second = Path.Combine(Path.GetDirectoryName(dialog.FileName), "carcols.meta");
                    if (tutorialExportName != "wheels" && String.Equals(second, dialog.FileName, StringComparison.OrdinalIgnoreCase)) second = Path.Combine(Path.GetDirectoryName(dialog.FileName), "carcols_tutorial.meta");
                    if (tutorialExportName != "wheels" && File.Exists(second) && MessageBox.Show(this, TutorialText.Get("overwritePair") + "\n" + second, TutorialText.Get("lessonExport"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    try
                    {
                        File.Copy(Path.Combine(directory, tutorialExportName == "wheels" ? "wheels_carcols.meta" : "carvariations.meta"), dialog.FileName, true);
                        if (tutorialExportName != "wheels") File.Copy(Path.Combine(directory, "carcols.meta"), second, true);
                    }
                    catch (Exception ex)
                    {
                        if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                        MessageBox.Show(this, ex.Message, TutorialText.Get("lessonExport")); return;
                    }
                    status.Text = dialog.FileName + (tutorialExportName == "wheels" ? "" : " + " + second);
                }
                finally { tutorialExportDialog = false; }
            }
            tutorialInstruction = tutorialExportName == "wheels" ? "wheels_carcols.meta" : "carcols.meta + carvariations.meta";
            TutorialPerformed("lessonExport", tutorialExportName);
        }

        bool CheckExtendedTutorialAction(string directory, string task)
        {
            if (!new[] { "mirrorBone", "variationColor", "variationLivery", "variationPlate", "variationSave", "wheelLabel", "wheelRadius", "wheelPunctured", "wheelRim", "wheelSave" }.Contains(task)) return false;
            TutorialPump(this);
            TutorialAssert(!tutorialTaskDone, "Extended task completed without an action: " + task);
            var beforeCard = new Rect(Canvas.GetLeft(tutorialCard.card), Canvas.GetTop(tutorialCard.card), tutorialCard.card.ActualWidth, tutorialCard.card.ActualHeight);
            var beforeFocus = TutorialFocusMask(tutorialCard);
            double mirrorBeforeX = 0;
            if (task == "mirrorBone")
            {
                mirrorBeforeX = tuningChoices[Category(tutorialParent)].Pieces.First(p => p.Value.Count > 0).Value.Sum(p => p.Model.Bounds.X);
                TutorialImage(this, Path.Combine(directory, "lesson-mirrorBone-before.png"));
                var field = (TextBox)tutorialDragSource; var picker = (DockPanel)field.Parent;
                picker.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); TutorialPump(this);
                var popup = picker.Children.OfType<System.Windows.Controls.Primitives.Popup>().Single();
                var list = (ListBox)popup.Child;
                TutorialAssert(popup.IsOpen && TutorialInputAllowed(list) && TutorialInputAllowed(PresentationSource.FromVisual(list).RootVisual) && TutorialInputAllowed(Mouse.Captured as DependencyObject), "Bone popup capture is blocked by the tutorial.");
                list.ScrollIntoView("chassis"); list.UpdateLayout();
                var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem("chassis");
                TutorialAssert(row != null, "Missing real bone popup row.");
                InputManager.Current.ProcessInput(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = row }); TutorialPump(this);
                TutorialAssert(!popup.IsOpen && tuningEditor.LinkedBone(tutorialChild.Model) == "chassis" && !tutorialTaskDone, "Captured popup mouse selection failed or incorrectly completed the task.");
                tutorialDragSource = TutorialMarked("practice-linkBone-" + tutorialChild.Model);
                field = (TextBox)tutorialDragSource; picker = (DockPanel)field.Parent;
                picker.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); TutorialPump(this);
                popup = picker.Children.OfType<System.Windows.Controls.Primitives.Popup>().Single();
                int beforeIndex = tutorialIndex;
                InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(field), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = field }); TutorialPump(this);
                TutorialAssert(!popup.IsOpen && TutorialActive && tutorialIndex == beforeIndex && !TutorialInputAllowed(tutorialAnchors["export"]), "Escape did not dismiss only the owned dropdown, or protected commands became interactive.");
                TutorialTrace("PASS real bone popup root/capture permitted and mouse selection committed through InputManager; unrelated task remains locked.");
            }
            if (tutorialExpectedAction == "lessonExport")
            {
                if (task == "variationSave") tuningEditor.SetKitSettings(900, "900_comet6_tour_modkit", "MKT_SPECIAL");
                VisualDescendants(tutorialCard).OfType<Button>().Single(b => Convert.ToString(b.Content) == TutorialText.Get("lessonExport")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if (task == "variationSave") TutorialAssert(XDocument.Load(Path.Combine(tutorialScratch, "exports", "carvariations.meta")).Descendants("kits").Elements("Item").Any(e => e.Value == tuningEditor.CurrentKitName), "Combined export did not synchronize the modkit reference.");
            }
            else
            {
                var source = tutorialDragSource;
                TutorialAssert(source != null && TutorialInputAllowed(source), "Missing interactive extended control: " + task);
                var box = source as TextBox;
                if (box != null)
                {
                    box.Focus(); box.Text = tutorialExpectedModel;
                    var binding = box.GetBindingExpression(TextBox.TextProperty); if (binding != null) binding.UpdateSource();
                    if (task == "mirrorBone") box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    if (task == "variationPlate") { CommitMetadataEdits(); TutorialPerformed("variationPlate", box.Text); }
                }
                else if (source is CheckBox) ((CheckBox)source).IsChecked = true;
                else if (source is ComboBox) ((ComboBox)source).SelectedValue = Int32.Parse(tutorialExpectedModel);
            }
            TutorialPump(this);
            if (task == "wheelPunctured" || task == "wheelRim")
            {
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; var deadline = DateTime.UtcNow.AddSeconds(12);
                timer.Tick += (s, e) => { if (tutorialTaskDone || DateTime.UtcNow > deadline) { timer.Stop(); frame.Continue = false; } }; timer.Start(); Dispatcher.PushFrame(frame);
            }
            TutorialAssert(tutorialTaskDone, "Extended editor task did not finish: " + task);
            TutorialAssert(beforeCard == new Rect(Canvas.GetLeft(tutorialCard.card), Canvas.GetTop(tutorialCard.card), tutorialCard.card.ActualWidth, tutorialCard.card.ActualHeight), "Extended completion moved the coach: " + task);
            TutorialAssert(new System.Windows.Media.CombinedGeometry(System.Windows.Media.GeometryCombineMode.Xor, beforeFocus, TutorialFocusMask(tutorialCard)).GetArea() < 0.5, "Extended completion changed the blur focus: " + task);
            if (task == "mirrorBone")
            {
                TuningChoice choice;
                TutorialAssert(tutorialLeftBone != tutorialRightBone && tuningEditor.LinkedBone(tutorialChild.Model) == tutorialRightBone && tuningChoices.TryGetValue(Category(tutorialParent), out choice) && choice.Enabled, "Mirror bones/preview were not preserved: " + status.Text);
                var xml = XDocument.Parse(tuningEditor.PreviewXml()); TutorialAssert(xml.Descendants("linkMods").Elements("Item").Any(e => (string)e.Element("modelName") == tutorialChild.Model && (string)e.Element("bone") == tutorialRightBone), "Right mirror linkMods XML is missing its own bone.");
                TutorialAssert(Math.Abs(tuningChoices[Category(tutorialParent)].Pieces.First(p => p.Value.Count > 0).Value.Sum(p => p.Model.Bounds.X) - mirrorBeforeX) > 0.1, "Changing linkMods bone did not move the real mirror geometry.");
            }
            TutorialImage(this, Path.Combine(directory, "lesson-" + task + ".png"));
            TutorialTrace("PASS extended task " + task); return true;
        }

        sealed partial class WheelPackPanel
        {
            internal void ExportTutorialWheels(string path) { CommitPendingPickers(); WheelCatalog.Export(rows.Where(r => r.CategoryIndex >= 0)).Save(path); }
            internal void PrepareExtendedLesson(string text, bool entering)
            {
                if (text == "wheelSave") { owner.tutorialExpectedAction = "lessonExport"; owner.tutorialExpectedModel = owner.tutorialExportName = "wheels"; return; }
                if (!new[] { "wheelLabel", "wheelRadius", "wheelPunctured", "wheelRim" }.Contains(text)) return;
                if (entering) {
                    if (tutorialRecord == null) tutorialRecord = rows.First(r => r.CategoryIndex >= 0);
                    if (text == "wheelLabel") tutorialRecord.ModShopLabel = "RWD_SPT_01";
                    if (text == "wheelRadius") tutorialRecord.RimRadius = "0.398";
                    Select(tutorialRecord);
                }
                if (text == "wheelLabel" || text == "wheelRadius")
                {
                    owner.tutorialStepFocus = owner.TutorialMarked(text == "wheelLabel" ? "wheelFieldModShopLabel" : "wheelFieldRimRadius");
                    owner.tutorialExpectedAction = text; owner.tutorialExpectedModel = text == "wheelLabel" ? "COMET6_TOUR" : "0.32";
                }
                else
                {
                    if (entering) tyreMode.SelectedValue = 0;
                    owner.tutorialStepFocus = tyreMode; owner.tutorialExpectedAction = "wheelMode"; owner.tutorialExpectedModel = text == "wheelRim" ? "2" : "1";
                }
                owner.tutorialDragSource = owner.tutorialStepFocus; owner.tutorialInstruction = "→ " + owner.tutorialExpectedModel;
            }
        }

        static int CheckTutorialUnavailable(string report, string originalModel)
        {
            Viewer lesson = null; var lines = new System.Collections.Generic.List<string>();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report)));
            try
            {
                if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                lesson = new Viewer { ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000 }; lesson.Show();
                string high = Path.Combine(Path.GetDirectoryName(originalModel), Path.GetFileNameWithoutExtension(originalModel) + "_hi.yft");
                lesson.Load(originalModel, File.Exists(high) ? high : null, Directory.GetFiles(Path.GetDirectoryName(originalModel), "*.ytd"));
                lesson.paintFields[1].Text = "ABCDEF";
                // Settle the fixture's real valid-color edit before snapshotting history.
                // The second field deliberately remains uncommitted raw text.
                lesson.ApplyPaint(); TutorialPump(lesson); lesson.RecordEditHistory(); TutorialPump(lesson);
                lesson.paintFields[2].Text = "pending-text"; lesson.projectPath = Path.Combine(Path.GetDirectoryName(report), "unsaved.egvehicle");
                TutorialPump(lesson); var original = lesson.vehicle; var editor = lesson.tuningEditor; var state = lesson.CaptureEditState();
                var layout = lesson.CaptureWorkspaceLibrary(); int history = lesson.editSteps.Count, cursor = lesson.editCursor; string project = lesson.projectPath;
                int reads = GameTextures.FullGameIndexBuildCount;
                lesson.LaunchTutorial(TutorialCourses[0]);
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; var deadline = DateTime.UtcNow.AddSeconds(60);
                timer.Tick += (s, e) => { if (!lesson.tutorialLoading || DateTime.UtcNow > deadline) { timer.Stop(); frame.Continue = false; } }; timer.Start(); Dispatcher.PushFrame(frame);
                TutorialAssert(!lesson.tutorialLoading, "Negative-case load timed out.");
                TutorialAssert(lesson.tutorialParent == null || lesson.tutorialResourceFailure != null, "Negative fixture unexpectedly contains compatible mirrors.");
                foreach (string step in new[] { "linkPart", "mirrorStructure", "mirrorBone", "unlinkPart" })
                {
                    lesson.tutorialIndex = Array.FindIndex(TutorialCourses[0].Steps, s => s.Text == step); lesson.ShowTutorialStep(); TutorialPump(lesson);
                    TutorialAssert(lesson.tutorialStepUnavailable != null && !lesson.TutorialTask, "Missing resource did not disable practice: " + step);
                    TutorialAssert(VisualDescendants(lesson.tutorialCard).OfType<TextBlock>().Any(t => t.Text == lesson.tutorialStepUnavailable), "Unavailable-resource notice is not visible.");
                    var next = VisualDescendants(lesson.tutorialCard).OfType<Button>().Single(b => Equals(b.Tag, true));
                    TutorialAssert(next.IsEnabled && Convert.ToString(next.Content) == TutorialText.Get("skipStep"), "No working skip button: " + step);
                    next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); TutorialPump(lesson);
                    lines.Add("PASS unavailable " + step + ": localized notice, practice disabled, actual Next/Skip handler safe.");
                }
                // Exercise exit while the wheel catalogue may still be preparing, even though
                // the expanded intro now visits Carvariations before its wheel section.
                lesson.tutorialIndex = Array.FindIndex(TutorialCourses[0].Steps, s => s.Text == "wheelUnassign"); lesson.ShowTutorialStep();
                string scratch = lesson.tutorialScratch; lesson.FinishTutorial(false); TutorialPump(lesson);
                TutorialAssert(!lesson.tutorialInPlace && lesson.IsVisible && ReferenceEquals(original, lesson.vehicle) && ReferenceEquals(editor, lesson.tuningEditor), "Negative-case exit did not restore resident objects.");
                lines.Add("RESTORE xml=" + XNode.DeepEquals(state.Xml, lesson.CaptureEditState().Xml) + ", layout=" + XNode.DeepEquals(layout, lesson.CaptureWorkspaceLibrary()) + ", history=" + history + "->" + lesson.editSteps.Count + ", cursor=" + cursor + "->" + lesson.editCursor + ", path=" + (project == lesson.projectPath) + ", raw=" + lesson.paintFields[2].Text);
                state.Xml.Save(report + ".before.xml"); lesson.CaptureEditState().Xml.Save(report + ".after.xml");
                TutorialAssert(XNode.DeepEquals(state.Xml, lesson.CaptureEditState().Xml) && XNode.DeepEquals(layout, lesson.CaptureWorkspaceLibrary()) && history == lesson.editSteps.Count && cursor == lesson.editCursor && project == lesson.projectPath && lesson.paintFields[2].Text == "pending-text", "Negative case changed the original unsaved project.");
                TutorialAssert(!Directory.Exists(scratch) && reads == GameTextures.FullGameIndexBuildCount, "Negative case left scratch or scanned the game.");
                lines.Add("PASS negative-case restore: resident vehicle/editor, metadata, history, layout, path and pending raw text unchanged; scratch removed; zero game scans.");
                lesson.Close(); lesson = null; File.WriteAllLines(report, lines); return 0;
            }
            catch (Exception ex) { lines.Add(ex.ToString()); File.WriteAllLines(report, lines); return 1; }
            finally { if (lesson != null) lesson.Close(); }
        }
    }
}

