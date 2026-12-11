using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static string InsertionLabel(string moving, string previous, string next)
        {
            return Ui.Text("Вставить ", "Insert ") + moving + "\n" + (previous ?? Ui.Text("Начало", "Start")) + "  |  " + (next ?? Ui.Text("Конец", "End"));
        }

        string TuningInsertionLabel(TuningEditor.Part moving, TuningEditor.Part target, bool after)
        {
            var order = tuningEditor.PreviewParts.Where(part => part != moving && part.Type == target.Type).ToArray();
            int index = Array.IndexOf(order, target) + (after ? 1 : 0);
            return InsertionLabel(moving.Model, index > 0 ? order[index - 1].Model : null, index < order.Length ? order[index].Model : null);
        }

        Action StartAssignedPartDrag(FrameworkElement label, TuningEditor.Part part, Func<Point, bool> canStart = null)
        {
            Point? start = null;
            MouseButtonEventHandler down = (s, e) => { var point = e.GetPosition(label); start = canStart == null || canStart(point) ? (Point?)point : null; if (start.HasValue && !label.CaptureMouse()) start = null; };
            MouseButtonEventHandler up = (s, e) => { start = null; if (label.IsMouseCaptured) label.ReleaseMouseCapture(); };
            MouseEventHandler lost = (s, e) => { if (!label.IsMouseCaptured) start = null; };
            MouseEventHandler move = (s, e) =>
            {
                if (!start.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(label) - start.Value).Length < SystemParameters.MinimumHorizontalDragDistance) return;
                start = null;
                if (label.IsMouseCaptured) label.ReleaseMouseCapture();
                try { DragFeedback.Drag(label, part, DragDropEffects.Move | DragDropEffects.Link); }
                finally { DragFeedback.ClearAll(); }
                e.Handled = true;
            };
            label.PreviewMouseLeftButtonDown += down; label.PreviewMouseLeftButtonUp += up; label.PreviewMouseMove += move; label.LostMouseCapture += lost;
            return () => { label.PreviewMouseLeftButtonDown -= down; label.PreviewMouseLeftButtonUp -= up; label.PreviewMouseMove -= move; label.LostMouseCapture -= lost; if (label.IsMouseCaptured) label.ReleaseMouseCapture(); };
        }

        internal static DropVisual TuningDropZone(double x, double y, double height, double modelWidth, double linkedStart)
        {
            if (x >= linkedStart) return DropVisual.Link;
            double edge = Math.Min(7, Math.Max(3, height * 0.22));
            if (y <= edge) return DropVisual.Before;
            if (y >= height - edge) return DropVisual.After;
            if (x < modelWidth || x >= linkedStart) return DropVisual.Link;
            return y < height / 2 ? DropVisual.Before : DropVisual.After;
        }

        void AttachTuningRowDrop(Grid row, TuningEditor.Part target)
        {
            AttachTuningDrop(row, target, point => row.ColumnDefinitions.Count > 6 && point.X >= row.ColumnDefinitions.Take(6).Sum(column => column.ActualWidth) ? DropVisual.Waiting : TuningDropZone(point.X, point.Y, row.ActualHeight,
                row.ColumnDefinitions.Count > 0 ? row.ColumnDefinitions[0].ActualWidth : row.ActualWidth,
                row.ColumnDefinitions.Take(5).Sum(column => column.ActualWidth)), point => point.X < row.ColumnDefinitions.Take(5).Sum(column => column.ActualWidth));
        }
        void AttachTuningLinkDrop(FrameworkElement field, TuningEditor.Part target)
        { AttachTuningDrop(field, target, point => DropVisual.Link, point => false); }

        Action AttachTuningDrop(FrameworkElement field, TuningEditor.Part target, Func<Point, DropVisual> zone, Func<Point, bool> requireHold = null)
        {
            field.AllowDrop = true;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            TuningEditor.Part moving = null; DropVisual current = DropVisual.Waiting; bool ready = false, previousHold = false;
            TuningEditor validatedEditor = null; TuningEditor.Part validatedSource = null; DropVisual validatedIntent = DropVisual.Waiting; bool valid = false;
            Action clear = () => { timer.Stop(); moving = null; validatedSource = null; ready = false; current = DropVisual.Waiting; DragFeedback.Hide(field); };
            Action show = () =>
            {
                if (moving == null) return;
                string text = current == DropVisual.Link ? Ui.Text("Привязать ", "Link ") + moving.Model + " → " + target.Model + " · linkedModels" + (ready ? "" : Ui.Text(" · удерживайте", " · hold")) : TuningInsertionLabel(moving, target, current == DropVisual.After);
                DragFeedback.Show(field, current == DropVisual.Link && !ready ? DropVisual.Waiting : current, text); string message = text.Replace("\n", " · "); if (status.Text != message) status.Text = message;
            };
            timer.Tick += (s, e) => { timer.Stop(); if (moving != null && tuningEditor != null && tuningEditor.CanLink(target, moving)) { ready = true; show(); } };
            DragEventHandler over = (s, e) =>
            {
                var source = e.Data.GetData(typeof(TuningEditor.Part)) as TuningEditor.Part;
                if (source == null) return;
                var point = e.GetPosition(field); var intent = zone(point);
                bool hold = intent == DropVisual.Link && (requireHold == null || requireHold(point));
                if (validatedEditor != tuningEditor || validatedSource != source || validatedIntent != intent)
                {
                    validatedEditor = tuningEditor; validatedSource = source; validatedIntent = intent;
                    valid = tuningEditor != null && intent != DropVisual.Waiting && (intent == DropVisual.Link ? tuningEditor.CanLink(target, source) : source != target && tuningEditor.PreviewParts.Contains(source));
                }
                if (!valid) { clear(); e.Effects = DragDropEffects.None; e.Handled = true; return; }
                if (moving != source || current != intent || previousHold != hold)
                {
                    timer.Stop(); moving = source; current = intent; previousHold = hold; ready = !hold;
                    if (!ready) timer.Start();
                    show();
                }
                e.Effects = ready ? intent == DropVisual.Link ? DragDropEffects.Link : DragDropEffects.Move : DragDropEffects.None; e.Handled = true;
            };
            DragEventHandler drop = (s, e) =>
            {
                var source = e.Data.GetData(typeof(TuningEditor.Part)) as TuningEditor.Part;
                if (source == null) return;
                if (ready && source == moving && zone(e.GetPosition(field)) == current && tuningEditor != null)
                {
                    if (current == DropVisual.Link) { tuningEditor.Link(target, source); SelectTuningPart(target); TutorialPerformed("link", source.Model); }
                    else { tuningEditor.PlacePart(source, target, current == DropVisual.After); SelectTuningPart(source); TutorialPerformed("reorder", source.Model); }
                }
                clear(); DragFeedback.ClearAll(); e.Handled = true;
            };
            DragEventHandler leave = (s, e) => { if (!new Rect(field.RenderSize).Contains(e.GetPosition(field))) clear(); };
            RoutedEventHandler unload = (s, e) => clear();
            field.PreviewDragOver += over; field.PreviewDrop += drop; field.DragLeave += leave; field.Unloaded += unload;
            return () => { clear(); field.PreviewDragOver -= over; field.PreviewDrop -= drop; field.DragLeave -= leave; field.Unloaded -= unload; };
        }

        static void CheckTuningOrder(List<string> lines)
        {
            var input = new[] {
                new TuningEditor.Part { Model = "part_a", Type = "VMT_BONNET", Bone = "chassis", CollisionBone = "chassis", Label = "A" },
                new TuningEditor.Part { Model = "part_b", Type = "VMT_BONNET", Bone = "chassis", CollisionBone = "chassis", Label = "B" },
                new TuningEditor.Part { Model = "part_c", Type = "VMT_ROOF", Bone = "chassis", CollisionBone = "chassis", Label = "C" } };
            var document = TuningEditor.CreateDocument(1, "1_test_modkit", input); var kit = document.Root.Element("Kits").Element("Item");
            kit.Element("visibleMods").Elements("Item").First().Add(new XElement("futureField", new XAttribute("value", "42")));
            var other = new XElement(kit); other.SetElementValue("kitName", "2_other_modkit"); document.Root.Element("Kits").Add(other);
            string path = Path.Combine(StudioPaths.Root, "tuning-order-regression.meta"); document.Save(path);
            other = XDocument.Load(path, LoadOptions.PreserveWhitespace).Root.Element("Kits").Elements("Item").Last();
            var editor = new TuningEditor("test", new[] { "chassis" });
            try
            {
                editor.LoadCarcols(path, false); var parts = editor.PreviewParts; var a = parts[0]; var b = parts[1]; var c = parts[2];
                editor.PlacePart(c, a, false); editor.PlacePart(a, b, true);
                if (!editor.PreviewParts.Select(part => part.Model).SequenceEqual(new[] { "part_c", "part_b", "part_a" }) || c.Type != "VMT_BONNET") throw new InvalidDataException("Carcols drag placement did not reorder parts or change the destination category.");
                var exported = editor.ExportDocument(1, "1_test_modkit"); var edited = exported.Root.Element("Kits").Elements("Item").First();
                if (!edited.Element("visibleMods").Elements("Item").Select(item => (string)item.Element("modelName")).SequenceEqual(new[] { "part_c", "part_b", "part_a" }) || (string)edited.Element("visibleMods").Elements("Item").Last().Element("futureField").Attribute("value") != "42" || !XNode.DeepEquals(exported.Root.Element("Kits").Elements("Item").Last(), other)) throw new InvalidDataException("Carcols export lost the reordered sequence, unknown data or a different kit.");
                editor.Link(b, a); editor.Link(c, a);
                if (!TuningEditor.Names(b.Linked).Contains("part_a") || !TuningEditor.Names(c.Linked).Contains("part_a")) throw new InvalidDataException("A shared linked model could not be linked to multiple parent parts.");
                editor.Link(a, c);
                if (editor.CanLink(a, c) || editor.CanLink(a, b) || editor.CanLink(a, a)) throw new InvalidDataException("Carcols link validation allowed duplicate, cyclic or self links.");
                if (TuningDropZone(20, 1, 30, 100, 500) != DropVisual.Before || TuningDropZone(20, 29, 30, 100, 500) != DropVisual.After || TuningDropZone(20, 15, 30, 100, 500) != DropVisual.Link || new[] { 1.0, 15.0, 29.0 }.Any(y => TuningDropZone(520, y, 30, 100, 500) != DropVisual.Link)) throw new InvalidDataException("Carcols insertion edges and explicit link zones overlap incorrectly.");
                var restored = new TuningEditor("test", new[] { "chassis" });
                try { restored.RestoreProject(editor.CaptureProject(), new string[0], StudioPaths.Root); if (!restored.PreviewParts.Select(part => part.Model).SequenceEqual(editor.PreviewParts.Select(part => part.Model))) throw new InvalidDataException("The project lost the reordered tuning parts."); }
                finally { restored.Close(); }
                lines.Add("Carcols drag/drop: before/after placement, category moves, actual exported XML order, project round-trip, unknown fields/other kits, shared links and cycle rejection passed.");
            }
            finally { editor.Close(); File.Delete(path); }
        }
    }
}
