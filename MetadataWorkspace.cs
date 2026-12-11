using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        VehicleMetadata vehicleMetadata;
        Vehicle metadataVehicle;
        XDocument loadedVariations;
        int metadataLightVersion = -1, metadataStructure;
        int metadataRevision, metadataSyncedRevision = -1;
        TuningEditor metadataSyncedEditor;
        bool metadataUpdateQueued;
        event Action MetadataStateChanged;
        readonly List<WeakReference> metadataGrids = new List<WeakReference>();
        readonly List<WeakReference> metadataTextInputs = new List<WeakReference>();
        bool CommitMetadataEdits()
        {
            foreach (var reference in metadataTextInputs.ToArray())
            {
                var box = reference.Target as TextBox; if (box == null) { metadataTextInputs.Remove(reference); continue; }
                if (!box.IsLoaded && !box.IsKeyboardFocusWithin) continue;
                var binding = box.GetBindingExpression(TextBox.TextProperty); if (binding != null && box.IsKeyboardFocusWithin) binding.UpdateSource();
                if (Validation.GetHasError(box)) { status.Text = Ui.Text("Исправьте значение в редакторе meta.", "Correct the metadata value."); return false; }
            }
            foreach (var reference in metadataGrids.ToArray())
            {
                var grid = reference.Target as DataGrid;
                if (grid == null) { metadataGrids.Remove(reference); continue; }
                if ((grid.IsLoaded || grid.IsKeyboardFocusWithin) && (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)))
                { status.Text = Ui.Text("Исправьте значение в редакторе meta перед сохранением или переключением.", "Correct the metadata value before saving or switching."); return false; }
            }
            return true;
        }

        void ResetMetadataSession()
        {
            if (variationPalette != null) variationPalette.IsOpen = false;
            vehicleMetadata = null; metadataVehicle = null; loadedVariations = null;
            metadataLightVersion = -1; metadataStructure++; legacyVehicleLights = null;
            metadataRevision++; metadataSyncedRevision = -1; metadataSyncedEditor = null;
            if (variationPreviewTimer != null) variationPreviewTimer.Stop(); variationPreviewItem = null; variationPreviewVehicle = null;
        }

        VehicleMetadata EnsureVehicleMetadata()
        {
            if (vehicle == null || currentNormal == null) return null;
            if (vehicleMetadata == null || metadataVehicle != vehicle)
            {
                vehicleMetadata = new VehicleMetadata(Path.GetFileNameWithoutExtension(currentNormal), loadedVariations, tuningEditor == null ? null : tuningEditor.LightLibrary);
                metadataVehicle = vehicle; metadataLightVersion = tuningEditor == null ? -1 : tuningEditor.LightLibraryVersion;
                vehicleMetadata.Changed = MetadataEdited; metadataStructure++; metadataRevision++;
            }
            else if (tuningEditor != null && metadataLightVersion != tuningEditor.LightLibraryVersion)
            {
                vehicleMetadata.Lights = tuningEditor.LightLibrary == null ? new XElement("Lights") : new XElement(tuningEditor.LightLibrary);
                metadataLightVersion = tuningEditor.LightLibraryVersion; metadataStructure++; metadataRevision++;
            }
            SyncMetadataToTuning();
            return vehicleMetadata;
        }

        void SyncMetadataToTuning()
        {
            if (vehicleMetadata != null && metadataVehicle == vehicle && tuningEditor != null)
                if (metadataSyncedEditor != tuningEditor || metadataSyncedRevision != metadataRevision || tuningEditor.CurrentLightSettings != vehicleMetadata.LightId)
                { tuningEditor.SetLightLibrary(vehicleMetadata.Lights, vehicleMetadata.LightId); metadataSyncedEditor = tuningEditor; metadataSyncedRevision = metadataRevision; }
        }

        XDocument PrepareKitVariations(bool vehicleOnly)
        {
            if (tuningEditor == null || !tuningEditor.KitSettingsModified || !tuningEditor.ValidKitIdentity) return null;
            var data = EnsureVehicleMetadata(); if (data == null) return null;
            data.UpdateKitReference(tuningEditor.OriginalKitName, tuningEditor.CurrentKitName);
            return data.VariationExport(!vehicleOnly);
        }

        void MetadataEdited(bool structural)
        {
            QueueEditHistory();
            metadataRevision++;
            if (structural) metadataStructure++;
            SyncMetadataToTuning();
            if (metadataUpdateQueued) return;
            metadataUpdateQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                metadataUpdateQueued = false;
                if (vehicleMetadata != null) UpdateSpawnColors(vehicleMetadata.Variation);
                if (MetadataStateChanged != null) MetadataStateChanged();
                RefreshCarcolsPreview();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        void UpdateSpawnColors(XElement modelEntry)
        {
            var presets = new List<SpawnColors>();
            if (modelEntry != null && modelEntry.Element("colors") != null)
                foreach (var entry in modelEntry.Element("colors").Elements("Item").Elements("indices"))
                {
                    var ids = entry.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); if (ids.Length == 0) continue;
                    var rows = ids.Select(id => palette.FirstOrDefault(row => row[0] == id)).ToArray();
                    presets.Add(new SpawnColors { Label = (presets.Count + 1) + ". " + (rows[0] == null ? ids[0] : rows[0][1]) + " · " + String.Join("/", ids), Colors = rows.Select((row, i) => PaletteChannelValue(i < SpawnLayers.Length ? SpawnLayers[i] : 0, row)).ToArray(), Finishes = rows.Select(PaintFinishes.ForPalette).ToArray() });
                }
            spawnColors.ItemsSource = presets;
        }

        void MetadataAction(Action action)
        {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, AppName, MessageBoxButton.OK, MessageBoxImage.Information); }
        }

        void ImportMetadata()
        {
            var data = EnsureVehicleMetadata(); if (data == null) return;
            string path = Pick("carvariations.meta", "GTA V (*.meta;*.xml)|*.meta;*.xml"); if (path == null) return;
            MetadataAction(() =>
            {
                var report = MetadataImport.Read(path);
                if (!MetadataReview.Repairs(this, report)) return;
                var replacement = new VehicleMetadata(data.Model, report.Document, data.Lights);
                data.OriginalVariations = report.OriginalDocument == null ? replacement.OriginalVariations : new XDocument(report.OriginalDocument);
                data.Variations = replacement.Variations; loadedVariations = new XDocument(data.Variations); projectVariations = path;
                MetadataEdited(true);
                ReportMetadataImport(report);
            });
        }

        void ExportMetadata(bool entire)
        {
            if (!CommitMetadataEdits()) return;
            var data = EnsureVehicleMetadata(); if (data == null) return;
            var dialog = new SaveFileDialog { Filter = "GTA V (*.meta)|*.meta|XML (*.xml)|*.xml", FileName = "carvariations.meta" };
            if (dialog.ShowDialog(this) == true) MetadataAction(() =>
            {
                var exported = data.VariationExport(entire);
                if (!MetadataReview.Show(this, () => MetadataDiff.Compare(VariationBaseline(entire), exported, "carvariations.meta"), Ui.Text("Изменения перед экспортом", "Changes before export"), true)) return;
                string temporary = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { using (var output = File.Create(temporary)) TuningEditor.WriteCarcols(exported, output); if (File.Exists(dialog.FileName)) File.Replace(temporary, dialog.FileName, null); else File.Move(temporary, dialog.FileName); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                status.Text = Ui.Text("Экспортировано: ", "Exported: ") + dialog.FileName;
                WarnMetadataExport(false, true, entire);
            });
        }

        void ObserveMetadata(FrameworkElement control, Action update)
        {
            control.Loaded += (s, e) => { MetadataStateChanged += update; AreaStateChanged += update; update(); };
            control.Unloaded += (s, e) => { MetadataStateChanged -= update; AreaStateChanged -= update; };
        }

        readonly List<Tuple<bool, TextBox>> metadataPreviews = new List<Tuple<bool, TextBox>>();
        void RevealMetadataField(VehicleMetadata.Field field)
        {
            string needle = field.Node.ToString();
            foreach (var entry in metadataPreviews.Where(item => item.Item1 == field.IsLight && item.Item2.IsLoaded))
            {
                var text = entry.Item2; int index = text.Text.IndexOf(needle, StringComparison.Ordinal); if (index < 0) index = text.Text.IndexOf("<" + field.Node.Name, StringComparison.Ordinal);
                if (index >= 0) { SelectXmlRange(text, index, Math.Min(needle.Length, text.Text.Length - index)); }
            }
        }

        FrameworkElement CreateMetadataPreview()
        {
            var root = new DockPanel(); var bar = new DockPanel { Tag = "AreaHeader" }; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var search = new TextBox { MinWidth = 40 }; var next = AreaButton("↓", Ui.Text("Найти далее", "Find next"), () => { }); DockPanel.SetDock(next, Dock.Right); bar.Children.Add(next); bar.Children.Add(AreaSearchBox(search, Ui.Text("Поиск XML", "Search XML")));
            var text = new TextBox { IsReadOnly = true, IsInactiveSelectionHighlightEnabled = true, FontFamily = new FontFamily("Consolas"), FontSize = 11, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto }; root.Children.Add(text);
            var registration = Tuple.Create(false, text);
            root.Loaded += (s, e) => { if (!metadataPreviews.Contains(registration)) metadataPreviews.Add(registration); };
            root.Unloaded += (s, e) => metadataPreviews.Remove(registration);
            Action<bool> find = advance => { if (String.IsNullOrEmpty(search.Text)) return; int index = text.Text.IndexOf(search.Text, advance ? Math.Min(text.Text.Length, text.SelectionStart + text.SelectionLength) : 0, StringComparison.OrdinalIgnoreCase); if (index < 0) index = text.Text.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase); if (index >= 0) { SelectXmlRange(text, index, search.Text.Length); } };
            search.TextChanged += (s, e) => find(false); next.Click += (s, e) => find(true);
            Action update = () => { var data = EnsureVehicleMetadata(); string xml = data == null ? "" : data.VariationExport(false).ToString(); if (text.Text != xml) { int caret = text.CaretIndex; text.Text = xml; text.CaretIndex = Math.Min(caret, xml.Length); } };
            ObserveMetadata(root, update); update(); return root;
        }
    }
}
