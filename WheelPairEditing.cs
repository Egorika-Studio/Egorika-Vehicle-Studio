using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        readonly Dictionary<string, WheelRow> wheelModelPool = new Dictionary<string, WheelRow>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, WheelRow> wheelSlotOrigins = new Dictionary<string, WheelRow>(StringComparer.OrdinalIgnoreCase);
        static string WheelModelKey(WheelRow row, string name)
        { return WheelArchiveKey(row) + "|" + row.Folder + "|" + name; }
        void RememberWheelModels(IEnumerable<WheelRow> records)
        {
            foreach (var record in records.ToArray()) foreach (string name in new[] { record.WheelName, record.WheelVariation }.Where(name => !String.IsNullOrWhiteSpace(name)))
            {
                var source = WheelBoundSource(record, name); string key = WheelModelKey(source, name);
                if (wheelModelPool.ContainsKey(key)) continue;
                var asset = source.Copy(); asset.WheelName = name; asset.WheelVariation = ""; asset.CategoryIndex = -1; asset.OriginKey = "asset|" + key; asset.InitialSignature = asset.Signature; wheelModelPool[key] = asset;
            }
        }
        WheelRow WheelBoundSource(WheelRow row, string name)
        {
            WheelRow source; string slot = String.Equals(name, row.WheelName, StringComparison.OrdinalIgnoreCase) ? "base" : "custom";
            if (row.OriginKey != null && wheelSlotOrigins.TryGetValue(row.OriginKey + "|" + slot, out source) && String.Equals(source.WheelName, name, StringComparison.OrdinalIgnoreCase)) return source;
            return ProjectWheelSource(row, name);
        }
        void BindWheelModel(WheelRow record, bool variation, string name, WheelRow asset = null)
        {
            RememberWheelModels(new[] { record }); name = (name ?? "").Trim();
            if (!variation && name.Length == 0) return;
            if (variation) record.WheelVariation = name; else record.WheelName = name;
            string key = record.OriginKey + (variation ? "|custom" : "|base");
            if (asset == null)
            {
                asset = wheelModelPool.Values.FirstOrDefault(item => item.WheelName.Equals(name, StringComparison.OrdinalIgnoreCase) && WheelModelKey(item, name) == WheelModelKey(record, name)) ?? wheelModelPool.Values.FirstOrDefault(item => item.WheelName.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (asset != null) asset = ProjectWheelSource(asset, name);
            }
            if (asset == null || name.Length == 0) wheelSlotOrigins.Remove(key);
            else { var source = asset.Copy(); source.WheelName = name; source.WheelVariation = ""; wheelSlotOrigins[key] = source; }
            RememberWheelModels(new[] { record });
        }
        static XElement WheelModelState(string tag, WheelRow row)
        { return new XElement(tag, new XAttribute("name", row.WheelName ?? ""), new XAttribute("source", row.SourceName ?? ""), new XAttribute("folder", row.Folder ?? ""), new XAttribute("rpf", WheelArchiveKey(row)), new XAttribute("key", row.OriginKey ?? ""), new XAttribute("label", row.ModShopLabel ?? ""), new XAttribute("imported", row.Imported)); }
        static WheelRow ReadWheelModelState(XElement node)
        { return new WheelRow { WheelName = (string)node.Attribute("name"), WheelVariation = "", SourceName = (string)node.Attribute("source"), Folder = (string)node.Attribute("folder"), ArchivePath = (string)node.Attribute("rpf"), OriginKey = (string)node.Attribute("key"), ModShopLabel = (string)node.Attribute("label"), Imported = (bool?)node.Attribute("imported") == true, RimRadius = "0.398", CategoryIndex = -1 }; }

        sealed partial class WheelPackPanel
        {
            WheelRow EnsureRecord(WheelRow asset)
            {
                if (rows.Contains(asset)) return asset;
                var record = asset.Copy(); record.OriginKey = "draft|" + Guid.NewGuid().ToString("N"); record.Imported = true; record.Original = null; record.WheelVariation = ""; rows.Add(record);
                owner.BindWheelModel(record, false, asset.WheelName, asset); return record;
            }
            readonly ComboBox normalName = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, MaxDropDownHeight = 220, MinWidth = 35 };
            readonly CheckBox allModels = new CheckBox { Content = Ui.Text("Все модели", "All models"), Margin = new Thickness(5), ToolTip = Ui.Text("Показывать и уже используемые модели. Одну модель можно назначить в несколько строк.", "Include models already in use. A model can be used by several records.") };
            bool pickerSync;
            sealed class PickerEdit { internal WheelRow Row; internal string Text; internal bool Dirty; }
            readonly PickerEdit normalEdit = new PickerEdit(), customEdit = new PickerEdit();
            bool CommitPicker(PickerEdit edit, bool variation)
            {
                if (!edit.Dirty || edit.Row == null || !rows.Contains(edit.Row)) return false;
                edit.Dirty = false; owner.BindWheelModel(edit.Row, variation, edit.Text); return true;
            }
            void CommitPendingPickers() { bool changed = CommitPicker(normalEdit, false); changed |= CommitPicker(customEdit, true); if (changed) Changed(); }
            IEnumerable<WheelRow> PoolModels()
            {
                owner.RememberWheelModels(rows);
                var used = new HashSet<string>(rows.Where(row => row.CategoryIndex >= 0).SelectMany(row => new[] { row.WheelName, row.WheelVariation }.Where(name => !String.IsNullOrWhiteSpace(name)).Select(name => WheelModelKey(owner.WheelBoundSource(row, name), name))), StringComparer.OrdinalIgnoreCase);
                int source = sources.SelectedValue is int ? (int)sources.SelectedValue : -1;
                return owner.wheelModelPool.Values.Where(asset => (allModels.IsChecked == true || !used.Contains(WheelModelKey(asset, asset.WheelName)) && WheelModelKey(asset, asset.WheelName) == WheelModelKey(owner.WheelBoundSource(asset, asset.WheelName), asset.WheelName)) &&
                    (source < 0 || source < sourceNames.Length && String.Equals(asset.SourceName, sourceNames[source], StringComparison.OrdinalIgnoreCase)) &&
                    (asset.WheelName + " " + asset.ModShopLabel).IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(asset => asset.WheelName, StringComparer.OrdinalIgnoreCase);
            }
            void PickerChoices(ComboBox picker, string value)
            {
                pickerSync = true;
                try { picker.ItemsSource = owner.wheelModelPool.Values.Select(asset => asset.WheelName).Where(name => !String.IsNullOrWhiteSpace(name) && name.IndexOf(value ?? "", StringComparison.OrdinalIgnoreCase) >= 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray(); picker.SelectedIndex = -1; picker.Text = value ?? ""; }
                finally { pickerSync = false; }
            }
            void SetupModelPicker(ComboBox picker, bool variation)
            {
                var pending = variation ? customEdit : normalEdit;
                picker.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) =>
                {
                    var edit = e.OriginalSource as TextBox;
                    if (pickerSync || variantSync || updatingSelection || selected == null || !rows.Contains(selected) || edit == null || !picker.IsKeyboardFocusWithin) return;
                    string name = edit.Text; pending.Row = selected; pending.Text = name; pending.Dirty = true;
                    owner.QueueWheelAutosave();
                    int caret = edit.CaretIndex; PickerChoices(picker, name); edit.CaretIndex = Math.Min(caret, edit.Text.Length); picker.IsDropDownOpen = true;
                }));
                Action commit = () =>
                {
                    if (!CommitPicker(pending, variation)) return;
                    if (selected == pending.Row) custom.IsChecked = variation && !String.IsNullOrWhiteSpace(selected.WheelVariation);
                    Changed(); Rebuild(); Select(selected);
                };
                picker.DropDownClosed += (s, e) => { if (!pickerSync && !variantSync && !updatingSelection && picker.IsKeyboardFocusWithin) commit(); };
                picker.LostKeyboardFocus += (s, e) => owner.Dispatcher.BeginInvoke(new Action(() => { if (!picker.IsKeyboardFocusWithin && !picker.IsDropDownOpen) commit(); }), DispatcherPriority.Background);
                picker.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { picker.IsDropDownOpen = false; commit(); e.Handled = true; } };
                AttachModelDrop(picker, variation, () => selected, false);
            }
            void ReplaceModel(WheelRow row, bool variation, string name, WheelRow asset)
            {
                if (row == null || !rows.Contains(row)) return;
                CommitPendingPickers();
                owner.RememberWheelModels(rows); owner.BindWheelModel(row, variation, name, owner.WheelBoundSource(asset, name));
                custom.IsChecked = variation && !String.IsNullOrEmpty(name);
                Changed(); Rebuild(); Select(row);
                if (variation && String.IsNullOrEmpty(name)) owner.TutorialPerformed("wheelUnlink", row.WheelName);
            }
            void AttachModelDrop(FrameworkElement field, bool variation, Func<WheelRow> target, bool rowEdges)
            {
                field.AllowDrop = true;
                field.DragOver += (s, e) =>
                {
                    if (rowEdges) { var p = e.GetPosition(field); if (p.Y < 7 || p.Y > field.ActualHeight - 7) { DragFeedback.Hide(field); return; } }
                    var row = target(); string name = e.Data.GetData("Egorika.WheelAsset") as string;
                    if (row == null || !rows.Contains(row) || String.IsNullOrWhiteSpace(name)) return;
                    DragFeedback.Show(field, DropVisual.Link, (variation ? Ui.Text("Заказная: ", "Custom: ") : Ui.Text("Обычная: ", "Standard: ")) + name + " → #" + row.Order + " · " + row.ModShopLabel);
                    e.Effects = DragDropEffects.Link; e.Handled = true;
                };
                field.DragLeave += (s, e) => DragFeedback.Hide(field);
                field.Drop += (s, e) =>
                {
                    if (rowEdges) { var p = e.GetPosition(field); if (p.Y < 7 || p.Y > field.ActualHeight - 7) return; }
                    var source = e.Data.GetData(typeof(WheelRow)) as WheelRow; string name = e.Data.GetData("Egorika.WheelAsset") as string;
                    if (source == null || String.IsNullOrWhiteSpace(name)) return;
                    ReplaceModel(target(), variation, name, source); DragFeedback.ClearAll(); e.Handled = true;
                    if (variation) owner.TutorialPerformed("wheelDrop", name);
                };
            }
            internal async System.Threading.Tasks.Task CheckPairEditing()
            {
                var records = rows.ToDictionary(row => row, row => row.Copy()); var pool = owner.wheelModelPool.ToArray(); var slots = owner.wheelSlotOrigins.ToArray();
                var a = rows.First(row => row.CategoryIndex >= 0); var b = rows.First(row => row.CategoryIndex >= 0 && row != a); string originalName = a.WheelName, originalCustom = a.WheelVariation;
                try
                {
                    int count = rows.Count(row => row.CategoryIndex >= 0);
                    ReplaceModel(a, true, "", a);
                    if (rows.Count(row => row.CategoryIndex >= 0) != count || a.WheelName != originalName || a.CategoryIndex != records[a].CategoryIndex || !owner.wheelModelPool.Values.Any(asset => asset.WheelName == originalCustom)) throw new InvalidDataException("Clearing a custom slot deleted the record, changed its normal model or lost its asset.");
                    var customAsset = owner.wheelModelPool.Values.First(item => item.WheelName == originalCustom);
                    ReplaceModel(a, true, originalCustom, customAsset); ReplaceModel(b, true, originalCustom, customAsset);
                    if (a.WheelVariation != b.WheelVariation || rows.Count(row => row.CategoryIndex >= 0) != count) throw new InvalidDataException("A custom model could not be shared by independent records.");
                    string otherName = b.WheelName; ReplaceModel(a, false, otherName, b);
                    if (a.WheelName != otherName || b.WheelName != otherName || a.WheelVariation != originalCustom) throw new InvalidDataException("Replacing the normal slot modified another record or cleared its custom slot.");
                    ReplaceModel(a, false, originalName, owner.wheelModelPool.Values.First(item => item.WheelName == originalName));
                    Select(a); await System.Threading.Tasks.Task.Delay(40); variantName.ApplyTemplate();
                    var edit = variantName.Template.FindName("PART_EditableTextBox", variantName) as TextBox;
                    if (edit == null || !edit.Focus()) throw new InvalidDataException("The custom model field cannot receive input.");
                    edit.Text = "wall";
                    if (a.WheelVariation != originalCustom || variantName.Items.Count != 1) throw new InvalidDataException("Typing a search modified metadata or did not filter all known models.");
                    edit.Text = "custom_wall"; variantName.IsDropDownOpen = false; normalName.Focus(); await System.Threading.Tasks.Task.Delay(50);
                    if (a.WheelVariation != "custom_wall") throw new InvalidDataException("The custom model field did not commit on focus loss.");
                    Assign(a, -1);
                    if (rows.Count(row => row.CategoryIndex >= 0) != count - 1 || !owner.wheelModelPool.Values.Any(item => item.WheelName == originalName) || !owner.wheelModelPool.Values.Any(item => item.WheelName == originalCustom) || b.CategoryIndex < 0) throw new InvalidDataException("Deleting one record removed another record or its reusable model assets.");
                    var removed = WheelCatalog.Export(rows.Where(row => row.CategoryIndex >= 0));
                    if (WheelCatalog.Read(removed, "check").Count() != count - 1) throw new InvalidDataException("Deleting a row changed the wrong number of exported records.");
                    var project = owner.CaptureWheelSettings();
                    if (!project.Elements("model").Any(node => (string)node.Attribute("name") == originalCustom) || !project.Elements("slot").Any()) throw new InvalidDataException("The project lost reusable assets or per-slot source bindings.");
                    var restored = new Viewer();
                    try
                    {
                        project.Elements("fit").Remove();
                        await restored.RestoreWheelSettings(new XElement("project", project), "test", new string[0], new string[0], new Dictionary<string, string>());
                        if (!restored.wheelModelPool.Values.Any(item => item.WheelName == originalCustom) || restored.WheelBoundSource(b, originalCustom).WheelName != originalCustom || restored.wheelSlotOrigins.Count == 0) throw new InvalidDataException("Reopening a project lost independent slot sources or unassigned models.");
                    }
                    finally { restored.Close(); }
                }
                finally
                {
                    normalEdit.Dirty = customEdit.Dirty = false; variantName.IsDropDownOpen = false; normalName.IsDropDownOpen = false;
                    foreach (var pair in records) { pair.Key.WheelName = pair.Value.WheelName; pair.Key.WheelVariation = pair.Value.WheelVariation; pair.Key.CategoryIndex = pair.Value.CategoryIndex; pair.Key.Order = pair.Value.Order; }
                    owner.wheelModelPool.Clear(); foreach (var pair in pool) owner.wheelModelPool[pair.Key] = pair.Value;
                    owner.wheelSlotOrigins.Clear(); foreach (var pair in slots) owner.wheelSlotOrigins[pair.Key] = pair.Value;
                    Rebuild();
                }
            }
        }
    }
}
