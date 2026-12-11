using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        readonly List<FrameworkElement> tutorialInputs = new List<FrameworkElement>();
        TuningEditor.Part[] tutorialLooseParts;
        TuningEditor.Part tutorialOrderTarget;
        string tutorialLeftBone, tutorialRightBone;
        string[] tutorialPartTypes;
        string tutorialPracticeStep, tutorialExpectedAction, tutorialExpectedModel, tutorialInstruction;
        bool tutorialTaskDone;
        CheckBox tutorialClockPlayback;
        bool? tutorialReturnPlayback;
        FrameworkElement tutorialDragSource, tutorialDragTarget;

        bool TutorialTask { get { return tutorialSandbox && vehicle != null && !tutorialLoading && tutorialExpectedAction != null; } }

        void ResetTutorialPractice()
        {
            tutorialInputs.Clear(); tutorialLooseParts = null; tutorialPartTypes = null;
            tutorialOrderTarget = null;
            tutorialLeftBone = tutorialRightBone = null;
            tutorialPracticeStep = tutorialExpectedAction = tutorialExpectedModel = tutorialInstruction = null;
            tutorialSurfaceStep = null;
            tutorialTaskDone = false; tutorialDragSource = tutorialDragTarget = null;
        }

        void PrepareTutorialPractice()
        {
            tuningEditor.BatchParts(() => {
                PrepareTutorialLink();
                tutorialLooseParts = new[] { "VMT_BUMPER_F", "VMT_BUMPER_R" }.Select(type => tuningEditor.PreviewParts.FirstOrDefault(p => p.Type == type && p != tutorialParent && !TuningEditor.Names(p.Linked).Any())).Where(p => p != null).ToArray();
                tutorialPartTypes = tutorialLooseParts.Select(p => p.Type).ToArray();
                foreach (var part in tutorialLooseParts) tuningEditor.Assign(part, "");
            });
            if (tutorialParent != null) SetTuningPart(tutorialParent, true);
        }
        void DetachTutorialChild()
        {
            if (tutorialChild == null) return;
            foreach (var parent in tuningEditor.PreviewParts.Where(p => TuningEditor.Names(p.Linked).Contains(tutorialChild.Model)).ToArray()) tuningEditor.Unlink(parent, tutorialChild.Model);
            tutorialChild = tuningEditor.PreviewParts.First(p => p.Model == tutorialChild.Model);
            tutorialChild.Bone = tutorialRightBone;
            tuningEditor.Assign(tutorialChild, "");
        }

        bool TutorialInputAllowed(DependencyObject target)
        {
            if (!tutorialSandbox || tutorialLoading || tutorialWaiting || tutorialChooser || target == null) return false;
            foreach (var scope in tutorialInputs.Where(s => s.IsVisible))
            {
                if (scope == target || scope.IsAncestorOf(target)) return true;
            }
            foreach (var tool in viewportToolFlyouts)
            {
                var popup = tool.Popup();
                if (popup == null || !popup.IsOpen || !tutorialInputs.Any(scope => scope == tool.Button || scope.IsAncestorOf(tool.Button))) continue;
                if (TutorialPopupOwnsInput(popup, target)) return true;
                foreach (var picker in VisualDescendants(popup.Child).OfType<ComboBox>().Where(c => c.IsDropDownOpen))
                {
                    var nested = picker.Template.FindName("PART_Popup", picker) as System.Windows.Controls.Primitives.Popup;
                    if (nested != null && TutorialPopupOwnsInput(nested, target)) return true;
                }
            }
            return TutorialOpenPopups().Any(popup => TutorialPopupOwnsInput(popup, target));
        }

        System.Collections.Generic.IEnumerable<System.Windows.Controls.Primitives.Popup> TutorialOpenPopups()
        {
            if (!tutorialSandbox || tutorialLoading || tutorialWaiting || tutorialChooser) yield break;
            foreach (var tool in viewportToolFlyouts)
            {
                var popup = tool.Popup();
                if (popup != null && popup.IsOpen && tutorialInputs.Any(scope => scope == tool.Button || scope.IsAncestorOf(tool.Button)))
                {
                    yield return popup;
                    foreach (var picker in VisualDescendants(popup.Child).OfType<ComboBox>().Where(c => c.IsDropDownOpen))
                    {
                        var nested = picker.Template.FindName("PART_Popup", picker) as System.Windows.Controls.Primitives.Popup;
                        if (nested != null && nested.IsOpen) yield return nested;
                    }
                }
            }
            foreach (var scope in tutorialInputs.Where(s => s.IsVisible))
            {
                foreach (var picker in VisualDescendants(scope).OfType<ComboBox>().Where(c => c.IsDropDownOpen))
                {
                    var popup = picker.Template.FindName("PART_Popup", picker) as System.Windows.Controls.Primitives.Popup;
                    if (popup != null && popup.IsOpen) yield return popup;
                }
                foreach (var popup in VisualDescendants(scope).OfType<System.Windows.Controls.Primitives.Popup>().Where(p => p.IsOpen))
                    yield return popup;
            }
            if (variationPalette != null && variationPalette.IsOpen) yield return variationPalette;
        }

        static bool TutorialPopupOwnsInput(System.Windows.Controls.Primitives.Popup popup, DependencyObject target)
        {
            if (target == null || popup.Child == null) return false;
            if (popup.Child == target || popup.Child.IsAncestorOf(target)) return true;
            // StaysOpen=false captures to PopupRoot, above Child in its separate HWND.
            // It must receive outside clicks so WPF can release capture and dismiss the list.
            var source = PresentationSource.FromVisual(popup.Child);
            return source != null && source.RootVisual == target;
        }

        bool DismissTutorialPopups()
        {
            var popups = TutorialOpenPopups().Distinct().ToArray();
            foreach (var popup in popups) popup.IsOpen = false;
            return popups.Length > 0;
        }

        static bool TutorialPracticeKey(Key key)
        {
            return Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift ||
                Keyboard.Modifiers == ModifierKeys.Control && (key == Key.A || key == Key.C || key == Key.V || key == Key.X);
        }

        void TutorialPerformed(string action, string model)
        {
            if (!TutorialTask || action != tutorialExpectedAction || !String.Equals(model, tutorialExpectedModel, StringComparison.OrdinalIgnoreCase)) return;
            if (action == "assign" && !tutorialLooseParts.Select((part, i) => new { part, type = tutorialPartTypes[i] }).Any(p => p.part.Model == model && p.part.Type == p.type)) return;
            if (action == "reorder")
            {
                var parts = tuningEditor.PreviewParts;
                if (tutorialOrderTarget == null || tutorialLooseParts[0].Type != tutorialOrderTarget.Type || Array.IndexOf(parts, tutorialLooseParts[0]) >= Array.IndexOf(parts, tutorialOrderTarget)) return;
            }
            if ((action == "link" || action == "unlink") && TuningEditor.Names(tutorialParent.Linked).Contains(model) != (action == "link")) return;
            if (action == "fit" && (!tuningChoices.ContainsKey(tutorialLooseParts[0].Type) || !tuningChoices[tutorialLooseParts[0].Type].Enabled)) return;
            if (action == "mirrorBone" && tuningEditor.LinkedBone(tutorialChild.Model) != tutorialRightBone) return;
            if (!ExtendedTutorialActionMatches(action)) return;
            if (action.StartsWith("wheel", StringComparison.Ordinal) && (tutorialWheelPanel == null || !tutorialWheelPanel.TutorialActionMatches(action))) return;
            tutorialTaskDone = true;
            string step = tutorialPracticeStep;
            int version = tutorialStepVersion;
            Dispatcher.BeginInvoke(new Action(() => {
                if (!TutorialActive || tutorialPracticeStep != step || version != tutorialStepVersion) return;
                var next = VisualDescendants(tutorialCard).OfType<Button>().SingleOrDefault(b => Equals(b.Tag, true));
                if (next != null) next.IsEnabled = true;
                tutorialCard.CompleteTask();
            }), DispatcherPriority.Background);
        }

        FrameworkElement TutorialMarked(string key)
        {
            return new[] { this }.Concat(floatingPanes.Where(w => w.IsVisible)).SelectMany(VisualDescendants).OfType<FrameworkElement>()
                .FirstOrDefault(e => (string)e.GetValue(TutorialAnchorProperty) == key && e.IsVisible);
        }

        void PrepareTutorialInteraction(TutorialStep step)
        {
            tutorialInputs.Clear(); tutorialDragSource = tutorialDragTarget = null;
            tutorialStepFocus = null;
            bool mirror = new[] { "linkPart", "unlinkPart", "mirrorStructure", "mirrorBone" }.Contains(step.Text);
            if (tutorialSandbox && (tutorialResourceFailure != null || tutorialStepUnavailable != null || mirror && (tutorialParent == null || tutorialChild == null)))
            {
                tutorialStepUnavailable = tutorialStepUnavailable ?? tutorialResourceFailure ?? TutorialText.Get("mirrorUnavailable");
                tutorialExpectedAction = tutorialExpectedModel = tutorialInstruction = null; tutorialTaskDone = false;
                return;
            }
            if (!tutorialSandbox || tutorialLoading || vehicle == null) return;
            // Only temporary editor surfaces are interactive; file/export/menu commands remain shielded.
            foreach (var scope in new FrameworkElement[] { pendingTuning, tuningTree, stage }) if (scope.IsVisible) tutorialInputs.Add(scope);
            foreach (var tool in viewportToolFlyouts.Where(t => t.Button.IsVisible)) tutorialInputs.Add(tool.Button);
            foreach (var control in new FrameworkElement[] { panMode, freeCamera, projection }) if (control.IsVisible) tutorialInputs.Add(control);
            foreach (var control in new[] { "viewportPaint", "viewportShading", "viewportNavigation" }.Select(TutorialMarked).Where(e => e != null)) tutorialInputs.Add(control);
            if (tutorialWheelPanel != null && tutorialWheelPanel.Root.IsVisible) tutorialWheelPanel.AddTutorialInputs(tutorialInputs);
            var variationBody = TutorialMarked("variationBody"); if (variationBody != null) tutorialInputs.Add(variationBody);
            string identity = tutorialCourse.Id + "/" + tutorialIndex;
            bool entering = tutorialPracticeStep != identity;
            if (entering) { tutorialPracticeStep = identity; tutorialTaskDone = false; tutorialExpectedAction = tutorialExpectedModel = tutorialInstruction = null; }
            string text = step.Text;
            if (text == "assignFirst" || text == "assignSecond" || text == "fitPart")
            {
                int index = text == "assignSecond" ? 1 : 0;
                if (tutorialLooseParts == null || tutorialLooseParts.Length <= index) return;
                var part = tutorialLooseParts[index]; string type = tutorialPartTypes[index];
                if (entering)
                {
                    if (text == "fitPart") { tuningEditor.Assign(part, type); SetTuningPart(part, false); }
                    else tuningEditor.Assign(part, "");
                    foreach (var category in tuningTree.Items.OfType<TreeViewItem>()) category.IsExpanded = Equals(category.Tag, type);
                    pendingTuning.ScrollIntoView(part); tuningTree.UpdateLayout(); pendingTuning.UpdateLayout();
                }
                tutorialExpectedAction = text == "fitPart" ? "fit" : "assign"; tutorialExpectedModel = part.Model;
                tutorialInstruction = part.Model + (text == "fitPart" ? " · " + Ui.Text("глаз", "eye") : " → " + type);
                tutorialDragSource = text == "fitPart" ? TutorialMarked("practice-fit-" + part.Model) : pendingTuning.ItemContainerGenerator.ContainerFromItem(part) as FrameworkElement;
                tutorialDragTarget = text == "fitPart" ? null : TutorialMarked("practice-category-" + type);
                if (entering) TutorialReveal(tutorialDragTarget ?? tutorialDragSource);
            }
            else if (text == "reorderParts" && tutorialLooseParts != null)
            {
                var part = tutorialLooseParts[0];
                if (entering)
                {
                    tuningEditor.Assign(part, tutorialPartTypes[0]);
                    tutorialOrderTarget = tuningEditor.PreviewParts.Last(p => p != part && p.Type == part.Type);
                    foreach (var category in tuningTree.Items.OfType<TreeViewItem>()) category.IsExpanded = Equals(category.Tag, part.Type);
                    tuningTree.UpdateLayout();
                }
                tutorialExpectedAction = "reorder"; tutorialExpectedModel = part.Model;
                tutorialInstruction = part.Model + " ↑ " + tutorialOrderTarget.Model;
                tutorialDragSource = TutorialMarked("practice-model-" + part.Model);
                tutorialDragTarget = TutorialMarked("practice-row-" + tutorialOrderTarget.Model);
                if (entering) TutorialReveal(tutorialDragSource);
            }
            else if (text == "linkPart" || text == "unlinkPart")
            {
                if (tutorialParent == null || tutorialChild == null) return;
                if (entering)
                {
                    if (text == "linkPart") { tuningEditor.BatchParts(DetachTutorialChild); SetTuningPart(tutorialParent, true); }
                    else tuningEditor.Link(tutorialParent, tutorialChild);
                    foreach (var category in tuningTree.Items.OfType<TreeViewItem>()) category.IsExpanded = Equals(category.Tag, tutorialParent.Type);
                    pendingTuning.ScrollIntoView(tutorialChild); tuningTree.UpdateLayout(); pendingTuning.UpdateLayout();
                }
                tutorialExpectedAction = text == "linkPart" ? "link" : "unlink"; tutorialExpectedModel = tutorialChild.Model;
                tutorialInstruction = tutorialChild.Model + " → " + tutorialParent.Model + " · linkedModels";
                tutorialDragSource = text == "linkPart" ? pendingTuning.ItemContainerGenerator.ContainerFromItem(tutorialChild) as FrameworkElement : TutorialMarked("practice-unlink-" + tutorialChild.Model);
                tutorialDragTarget = text == "linkPart" ? TutorialMarked("practice-link-" + tutorialParent.Model) : null;
                if (entering) TutorialReveal(tutorialDragTarget ?? tutorialDragSource);
            }
            else if (new[] { "wheelUnassign", "wheelAssign", "wheelPairs", "wheelUnlink" }.Contains(text) && tutorialWheelPanel != null)
                tutorialWheelPanel.PrepareTutorialTask(text, entering);
            else PrepareExtendedTutorialStep(text, entering);
        }

        void TutorialReveal(FrameworkElement element)
        {
            if (element == null) return;
            string identity = tutorialPracticeStep;
            Dispatcher.BeginInvoke(new Action(() => { if (TutorialActive && tutorialPracticeStep == identity && element.IsVisible) { tuningTree.Focus(); element.BringIntoView(); } }), DispatcherPriority.ContextIdle);
        }

        static DragEventArgs TutorialDragEvent(FrameworkElement target, IDataObject data, RoutedEvent routedEvent, bool edge = false, bool after = false)
        {
            var constructor = typeof(DragEventArgs).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).Single();
            var args = (DragEventArgs)constructor.Invoke(new object[] { data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Move | DragDropEffects.Link, target, new Point(target.ActualWidth / 2, edge ? after ? target.ActualHeight - 1 : 1 : target.ActualHeight / 2) });
            args.RoutedEvent = routedEvent; return args;
        }

        void CheckTutorialPracticeAction(string directory)
        {
            TutorialPump(this);
            string task = tutorialCourse.Steps[tutorialIndex].Text;
            var beforeCard = new Rect(Canvas.GetLeft(tutorialCard.card), Canvas.GetTop(tutorialCard.card), tutorialCard.card.ActualWidth, tutorialCard.card.ActualHeight);
            var beforeFocus = TutorialFocusMask(tutorialCard);
            if (CheckExtendedTutorialAction(directory, task)) return;
            var next = VisualDescendants(tutorialCard).OfType<Button>().Single(b => Equals(b.Tag, true));
            TutorialAssert(!next.IsEnabled && !tutorialTaskDone, "Practice completed without a user action: " + task);
            TutorialPerformed(tutorialExpectedAction, tutorialExpectedModel);
            TutorialAssert(!tutorialTaskDone, "An action notification without the required editor state unlocked the task: " + task);
            TutorialAssert(tutorialDragSource != null && tutorialDragSource.IsVisible, "Missing real practice source: " + task);
            TutorialAssert(TutorialInputAllowed(tutorialDragSource) && !TutorialInputAllowed(tutorialAnchors["export"]), "Practice input boundary is wrong: " + task);
            var content = (UIElement)Content;
            var point = tutorialDragSource.TranslatePoint(new Point(tutorialDragSource.ActualWidth / 2, tutorialDragSource.ActualHeight / 2), content);
            var hit = content.InputHitTest(point) as DependencyObject;
            TutorialAssert(TutorialInputAllowed(hit), "Overlay/card intercepted the real practice source: " + task);
            if (tutorialCourse.Id == "intro") TutorialImage(this, System.IO.Path.Combine(directory, "practice-" + task + ".png"));
            if (tutorialDragTarget != null)
            {
                TutorialAssert(TutorialInputAllowed(tutorialDragTarget), "Practice drop target is blocked: " + task);
                bool edge = task == "reorderParts";
                point = tutorialDragTarget.TranslatePoint(new Point(tutorialDragTarget.ActualWidth / 2, edge ? 1 : tutorialDragTarget.ActualHeight / 2), content);
                TutorialAssert(TutorialInputAllowed(content.InputHitTest(point) as DependencyObject), "Overlay/card intercepted the real drop target: " + task);
                IDataObject data = task.StartsWith("wheel", StringComparison.Ordinal) ? tutorialWheelPanel.TutorialDragData() : new DataObject(typeof(TuningEditor.Part), task == "linkPart" ? tutorialChild : tutorialLooseParts[task == "assignSecond" ? 1 : 0]);
                var target = tutorialDragTarget;
                target.RaiseEvent(TutorialDragEvent(target, data, UIElement.DragEnterEvent, edge));
                var over = TutorialDragEvent(target, data, UIElement.PreviewDragOverEvent, edge); target.RaiseEvent(over);
                if (!over.Handled) { over.RoutedEvent = UIElement.DragOverEvent; target.RaiseEvent(over); }
                if (task == "linkPart")
                {
                    TutorialAssert(!tutorialTaskDone, "Link completed before hold/drop.");
                    var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(460) };
                    timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame);
                }
                var drop = TutorialDragEvent(target, data, UIElement.PreviewDropEvent, edge); target.RaiseEvent(drop);
                if (!drop.Handled) { drop.RoutedEvent = UIElement.DropEvent; target.RaiseEvent(drop); }
            }
            else
            {
                var check = tutorialDragSource as CheckBox;
                if (check != null) check.IsChecked = true;
                else ((Button)tutorialDragSource).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            TutorialPump(this);
            TutorialAssert(tutorialTaskDone && VisualDescendants(tutorialCard).OfType<Button>().Single(b => Equals(b.Tag, true)).IsEnabled, "Real editor action did not complete the task: " + task);
            TutorialAssert(beforeCard == new Rect(Canvas.GetLeft(tutorialCard.card), Canvas.GetTop(tutorialCard.card), tutorialCard.card.ActualWidth, tutorialCard.card.ActualHeight), "Task completion moved the coach: " + task);
            TutorialAssert(new System.Windows.Media.CombinedGeometry(System.Windows.Media.GeometryCombineMode.Xor, beforeFocus, TutorialFocusMask(tutorialCard)).GetArea() < 0.5, "Task completion changed the blur focus: " + task);
            if (task == "linkPart" || task == "unlinkPart") TutorialAssert(TuningEditor.Names(tutorialParent.Linked).Contains(tutorialChild.Model) == (task == "linkPart"), "Actual linkedModels disagrees with task result.");
            if (task == "reorderParts")
            {
                var part = tutorialLooseParts[0]; string links = part.Linked;
                TutorialAssert(Array.IndexOf(tuningEditor.PreviewParts, part) < Array.IndexOf(tuningEditor.PreviewParts, tutorialOrderTarget), "Top-edge drag did not insert before the neighbor.");
                var target = tutorialDragTarget; var data = new DataObject(typeof(TuningEditor.Part), part);
                target.RaiseEvent(TutorialDragEvent(target, data, UIElement.PreviewDragOverEvent, true, true));
                target.RaiseEvent(TutorialDragEvent(target, data, UIElement.PreviewDropEvent, true, true)); TutorialPump(this);
                TutorialAssert(Array.IndexOf(tuningEditor.PreviewParts, part) > Array.IndexOf(tuningEditor.PreviewParts, tutorialOrderTarget) && part.Linked == links && tutorialTaskDone, "Bottom-edge drag did not reorder freely without creating a link.");
            }
            if (task == "fitPart") TutorialAssert(tuningChoices.ContainsKey(tutorialLooseParts[0].Type) && tuningChoices[tutorialLooseParts[0].Type].Enabled && tuningChoices[tutorialLooseParts[0].Type].Part == tutorialLooseParts[0], "Checkbox did not fit the real part.");
            if (task.StartsWith("wheel", StringComparison.Ordinal)) tutorialWheelPanel.CheckTutorialResult(task);
            if (task == "wheelPairs" && tutorialCourse.Id == "intro") TutorialImage(this, System.IO.Path.Combine(directory, "practice-wheelPairs-result.png"));
            if (task == "assignFirst")
            {
                var part = tutorialLooseParts[0]; TutorialAssert(part.Type == tutorialPartTypes[0], "Real VMT assignment failed.");
                var label = VisualDescendants(tuningTree).OfType<TextBox>().First(t => t.Text == part.Label);
                TutorialAssert(TutorialInputAllowed(label), "Field editing is blocked during practice."); label.Text = "TUTORIAL_EDIT";
                TutorialAssert(part.Label == "TUTORIAL_EDIT", "Editable field did not update temporary metadata.");
            }
            TutorialTrace("PASS real routed practice " + task);
        }

        sealed partial class WheelPackPanel
        {
            string tutorialPanelScratch;
            bool TutorialPanelExpired { get { return tutorialPanelScratch != null && (!owner.tutorialSandbox || owner.tutorialRestoring || owner.tutorialScratch != tutorialPanelScratch); } }
            internal bool TutorialWheelLoading { get { return rows.Count == 0; } }
            bool tutorialWheelReadAttempted;
            internal bool TutorialWheelReading { get { return reading || !tutorialWheelReadAttempted; } }
            WheelRow tutorialRecord;
            int tutorialCategory;
            internal bool TutorialActionMatches(string action)
            {
                if (tutorialRecord == null) return false;
                if (action == "wheelMode") return Convert.ToString(tyreMode.SelectedValue) == owner.tutorialExpectedModel;
                if (action == "wheelLabel") return selected != null && selected.ModShopLabel == owner.tutorialExpectedModel;
                if (action == "wheelRadius") return selected != null && selected.RimRadius == owner.tutorialExpectedModel;
                return action == "wheelUnassign" ? tutorialRecord.CategoryIndex < 0 : action == "wheelAssign" ? tutorialRecord.CategoryIndex == tutorialCategory :
                    action == "wheelDrop" ? tutorialRecord.CategoryIndex >= 0 && tutorialRecord.WheelVariation == tutorialVariation :
                    action == "wheelUnlink" && tutorialRecord.CategoryIndex >= 0 && String.IsNullOrEmpty(tutorialRecord.WheelVariation);
            }
            internal void CheckTutorialResult(string task)
            {
                var assigned = rows.Where(r => r.CategoryIndex >= 0 && r.WheelName == tutorialRecord.WheelName).ToArray();
                TutorialAssert(assigned.Length == (task == "wheelUnassign" ? 0 : 1), "Practice assignment duplicated or lost the wheel record.");
                if (task == "wheelPairs" || task == "wheelUnlink") TutorialAssert((assigned[0].WheelVariation ?? "") == (task == "wheelPairs" ? tutorialVariation : ""), "Actual wheelVariation disagrees with the task.");
                if (task != "wheelPairs") return;
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; var deadline = DateTime.UtcNow.AddSeconds(12);
                timer.Tick += (s, e) => { if (wheelPreview.Pieces != null || DateTime.UtcNow > deadline) { timer.Stop(); frame.Continue = false; } }; timer.Start(); Dispatcher.PushFrame(frame);
                TutorialAssert(wheelPreview.Pieces != null && wheelPreview.Pieces.Count > 0, "Custom wheel preview did not load real geometry.");
                variantName.IsDropDownOpen = true; TutorialPump(owner);
                try
                {
                    var popup = variantName.Template.FindName("PART_Popup", variantName) as System.Windows.Controls.Primitives.Popup;
                    TutorialAssert(popup != null && popup.Child != null && owner.TutorialInputAllowed(popup.Child), "Temporary editor dropdown is blocked by the tutorial input guard.");
                }
                finally { variantName.IsDropDownOpen = false; }
            }
            internal DataObject TutorialDragData()
            {
                var button = owner.tutorialDragSource as Button;
                var value = button == null ? null : button.Tag as CardSelection;
                if (value == null) throw new InvalidOperationException("Missing real wheel source tile.");
                var data = new DataObject(typeof(WheelRow), value.Row); data.SetData("Egorika.WheelAsset", value.Variation ? value.Row.WheelVariation : value.Row.WheelName); return data;
            }
            internal void AddTutorialInputs(List<FrameworkElement> inputs)
            {
                inputs.AddRange(new FrameworkElement[] { loose, categories, fields, wheelPreview });
                inputs.Add(tyreMode); inputs.Add(custom);
                inputs.Add(originalPreview);
            }
            Button TutorialTile(string model, bool variation, bool assigned)
            {
                return VisualDescendants(Root).OfType<Button>().FirstOrDefault(b => {
                    var value = b.Tag as CardSelection;
                    return value != null && value.Variation == variation && (value.Row.CategoryIndex >= 0) == assigned &&
                        String.Equals(variation ? value.Row.WheelVariation : value.Row.WheelName, model, StringComparison.OrdinalIgnoreCase);
                });
            }
            internal void PrepareTutorialTask(string step, bool entering)
            {
                if (tutorialRecord == null)
                {
                    tutorialRecord = rows.FirstOrDefault(r => r.CategoryIndex >= 0 && !String.IsNullOrEmpty(r.WheelVariation));
                    if (tutorialRecord == null) return;
                    tutorialCategory = tutorialRecord.CategoryIndex; tutorialVariation = tutorialRecord.WheelVariation;
                    owner.RememberWheelModels(rows);
                }
                if (entering)
                {
                    search.Clear(); sources.SelectedIndex = 0;
                    if (step == "wheelUnassign" && tutorialRecord.CategoryIndex < 0) Assign(tutorialRecord, tutorialCategory);
                    if (step == "wheelAssign" && tutorialRecord.CategoryIndex >= 0) Assign(tutorialRecord, -1);
                    if (step == "wheelPairs") { if (tutorialRecord.CategoryIndex < 0) Assign(tutorialRecord, tutorialCategory); ReplaceModel(tutorialRecord, true, "", tutorialRecord); }
                    if (step == "wheelUnlink") ReplaceModel(tutorialRecord, true, tutorialVariation, owner.wheelModelPool.Values.First(r => r.WheelName == tutorialVariation));
                    expanded[tutorialCategory] = true; Rebuild(); Root.UpdateLayout();
                }
                owner.tutorialExpectedAction = step == "wheelPairs" ? "wheelDrop" : step;
                owner.tutorialExpectedModel = step == "wheelPairs" ? tutorialVariation : tutorialRecord.WheelName;
                owner.tutorialInstruction = step == "wheelPairs" ? tutorialVariation + " → wheelVariation" : tutorialRecord.WheelName + " → " + (step == "wheelUnassign" ? TutorialText.Get("unassignedTarget") : step == "wheelUnlink" ? "wheelVariation ×" : WheelCategoryLabel(tutorialCategory));
                owner.tutorialDragSource = step == "wheelUnlink" ? VisualDescendants(Root).OfType<Button>().FirstOrDefault(b => (string)b.GetValue(TutorialAnchorProperty) == "practice-wheel-clear-" + tutorialRecord.WheelName) : TutorialTile(step == "wheelPairs" ? tutorialVariation : tutorialRecord.WheelName, false, step == "wheelUnassign");
                owner.tutorialDragTarget = step == "wheelUnassign" ? (FrameworkElement)loose : step == "wheelAssign" ? (FrameworkElement)categories.Children.OfType<Expander>().FirstOrDefault(e => Equals(e.Tag, tutorialCategory)) : step == "wheelPairs" ? VisualDescendants(Root).OfType<Button>().FirstOrDefault(b => { var c = b.Tag as CardSelection; return c != null && c.Variation && c.Row == tutorialRecord; }) : null;
                if (entering && owner.tutorialDragTarget != null) owner.tutorialDragTarget.BringIntoView();
            }
        }
    }
}
