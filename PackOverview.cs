using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class TuningEditor
    {
        internal XDocument ExportBaseline(bool vehicleOnly)
        {
            if (ComparisonSource == null) return null;
            var copy = new XDocument(ComparisonSource); if (!vehicleOnly) return copy;
            var kits = copy.Root.Element("Kits");
            if (kits != null) kits.Elements("Item").Where(item => !String.Equals((string)item.Element("kitName"), OriginalKitName, StringComparison.OrdinalIgnoreCase)).Remove();
            var lights = copy.Root.Element("Lights"); if (lights != null) lights.Elements("Item").Where(item => !CurrentLightSettings.HasValue || VehicleMetadata.Id(item) != CurrentLightSettings.Value).Remove();
            // Current-vehicle export does not include unrelated global sections.
            copy.Root.Elements().Where(item => item.Name != "Kits" && item.Name != "Lights").Remove();
            if (lights != null && !lights.HasElements) lights.Remove();
            return copy;
        }
    }
    sealed partial class VehiclePackItem
    {
        internal readonly Dictionary<string, XDocument> OriginalMeta = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        internal VehicleInfo OverviewInfo;
        internal XDocument OverviewVehicles, OverviewLayouts;
        internal GameTextures OverviewGame;
        internal string OverviewIssues;
        public string Model { get { return Name; } }
        public string Make { get { return OverviewInfo == null || String.IsNullOrWhiteSpace(OverviewInfo.Make) ? "—" : OverviewInfo.Make; } }
        public string Class { get { return OverviewInfo == null || String.IsNullOrWhiteSpace(OverviewInfo.Class) ? "—" : OverviewInfo.Class; } }
        public string Seats { get { return OverviewInfo == null || !OverviewInfo.Seats.HasValue ? "—" : OverviewInfo.Seats.Value.ToString(); } }
        public string Kit { get { XDocument doc; return Meta.TryGetValue("carvariations.meta", out doc) ? String.Join(", ", doc.Descendants("kits").Elements("Item").Select(node => node.Value)) : "—"; } }
        public string Source { get { return SourceKey ?? Project ?? "—"; } }
        public string Files { get { return String.Join(", ", Meta.Keys.OrderBy(key => key)); } }
        public string Checks { get { return OverviewIssues ?? Ui.Text("Не проверено", "Not checked"); } }
        public string Layout { get { return OverviewInfo == null ? "—" : OverviewInfo.Layout ?? "—"; } }
    }
    sealed partial class Viewer
    {
        TextBox packSearch;
        ComboBox packClassFilter;
        bool updatingPackOverview;
        XDocument VariationBaseline(bool entire)
        {
            var data = EnsureVehicleMetadata(); if (data == null || data.OriginalVariations == null) return null;
            var copy = new XDocument(data.OriginalVariations);
            if (!entire && copy.Root.Element("variationData") != null) copy.Root.Element("variationData").Elements("Item").Where(item => !String.Equals(((string)item.Element("modelName") ?? "").Trim(), data.Model, StringComparison.OrdinalIgnoreCase)).Remove();
            return copy;
        }
        void ShowMetadataChanges()
        {
            if (!ReadyEditor() || !CommitMetadataEdits()) return;
            PrepareKitVariations(false);
            MetadataReview.Show(this, () => { var state = tuningEditor.CaptureProject(); var changes = MetadataDiff.Compare(tuningEditor.ExportBaseline(false), new XDocument(state.Element("CVehicleModelInfoVarGlobal")), "carcols.meta"); changes.AddRange(MetadataDiff.Compare(VariationBaseline(true), EnsureVehicleMetadata().VariationExport(true), "carvariations.meta")); return changes; }, Ui.Text("Изменения meta", "Metadata changes"), false);
        }
        FrameworkElement CreatePackOverview()
        {
            var root = new DockPanel(); var filters = new DockPanel { Margin = new Thickness(3, 5, 3, 5) }; DockPanel.SetDock(filters, Dock.Top); root.Children.Add(filters);
            packClassFilter = new ComboBox { Width = 180, Margin = new Thickness(5, 0, 0, 0), ToolTip = Ui.Text("Фильтр по классу автомобиля", "Filter by vehicle class") }; DockPanel.SetDock(packClassFilter, Dock.Right); filters.Children.Add(packClassFilter);
            packSearch = new TextBox { ToolTip = Ui.Text("Поиск модели, марки, modkit, layout или источника", "Search model, make, modkit, layout or source") }; filters.Children.Add(AreaSearchBox(packSearch, Ui.Text("Поиск автомобилей в паке", "Search vehicles in pack")));
            vehiclePackList = ReviewGrid(new[] { "Model", "Make", "Class", "Seats", "Kit", "Layout", "Checks", "Source", "Files" }, new[] { Ui.Text("Модель", "Model"), Ui.Text("Марка", "Make"), Ui.Text("Класс", "Class"), Ui.Text("Мест", "Seats"), "Modkit", "Layout", Ui.Text("Проверка", "Checks"), Ui.Text("Источник", "Source"), "Meta" });
            vehiclePackList.Columns[3].MinWidth = 45; vehiclePackList.Columns[3].Width = 55;
            vehiclePackList.ToolTip = Ui.Text("Двойной щелчок — открыть. Прочерк в количестве мест означает, что исходный layout недоступен.", "Double-click to open. A dash in Seats means the source layout is unavailable.");
            root.Children.Add(vehiclePackList); packSearch.TextChanged += (s, e) => FilterPackOverview(); packClassFilter.SelectionChanged += (s, e) => FilterPackOverview();
            vehiclePackList.MouseDoubleClick += async (s, e) => { if (ItemsControl.ContainerFromElement(vehiclePackList, e.OriginalSource as DependencyObject) is DataGridRow) await OpenPackVehicle(vehiclePackList.SelectedItem as VehiclePackItem, null); };
            RefreshPackOverview(); return root;
        }
        void RefreshPackOverview()
        {
            if (vehiclePackList == null || packClassFilter == null) return;
            foreach (var item in vehiclePack)
            {
                XDocument vehicles, layouts; item.Meta.TryGetValue("vehicles.meta", out vehicles); item.Meta.TryGetValue("vehiclelayouts.meta", out layouts);
                try { if (item.OverviewInfo == null || item.OverviewVehicles != vehicles || item.OverviewLayouts != layouts || item.OverviewGame != gameTextures) { var catalog = new VehicleCatalog(); foreach (var meta in new[] { vehicles, layouts }.Where(doc => doc != null)) using (var stream = new MemoryStream()) { meta.Save(stream); stream.Position = 0; catalog.Read(stream); } item.OverviewInfo = gameTextures == null ? catalog.Info(item.Name) : gameTextures.VehicleInfo(catalog, item.Name); item.OverviewVehicles = vehicles; item.OverviewLayouts = layouts; item.OverviewGame = gameTextures; } }
                catch { item.OverviewInfo = null; }
                var issues = packCheckResults.Where(issue => issue.OwnerIds != null && issue.OwnerIds.Contains(item.Id)).ToArray();
                item.OverviewIssues = packCheckSignature == null ? null : issues.Length == 0 ? Ui.Text("Нет замечаний", "No issues") : issues.Count(issue => !issue.Info && !issue.GameOverride) + Ui.Text(" предупр.", " warnings") + " · " + issues.Count(issue => issue.GameOverride) + Ui.Text(" замен", " overrides");
            }
            string selectedClass = packClassFilter.SelectedItem as string; updatingPackOverview = true;
            packClassFilter.ItemsSource = new[] { Ui.Text("Все классы", "All classes") }.Concat(vehiclePack.Select(item => item.Class).Distinct().OrderBy(value => value)).ToArray();
            packClassFilter.SelectedItem = packClassFilter.Items.Contains(selectedClass ?? "") ? selectedClass : packClassFilter.Items[0]; updatingPackOverview = false; FilterPackOverview();
        }
        void FilterPackOverview()
        {
            if (updatingPackOverview || vehiclePackList == null || packSearch == null || packClassFilter == null) return;
            var selected = vehiclePackList.SelectedItem; string query = packSearch.Text.Trim(), category = packClassFilter.SelectedIndex > 0 ? packClassFilter.SelectedItem as string : null;
            vehiclePackList.ItemsSource = vehiclePack.Where(item => (category == null || item.Class == category) && String.Join(" ", item.Name, item.Make, item.Kit, item.Layout, item.Source).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            if (selected != null && vehiclePackList.Items.Contains(selected)) vehiclePackList.SelectedItem = selected;
        }
        async Task OpenPackVehicle(VehiclePackItem item, string workspaceRole)
        {
            if (item == null || loading) return;
            try
            {
                if (vehicle != null && CurrentPackItem() != null && !await CapturePackVehicle()) return;
                if (!await OpenProjectAsync(item.Project, false, true)) return;
                if (workspaceRole != null) { var layout = workspaceLayouts.FirstOrDefault(entry => entry.Role == workspaceRole); if (layout != null) SwitchWorkspace(layout); }
            }
            catch (Exception ex) { MessageBox.Show(vehiclePackWindow ?? this, ex.Message, AppName); }
        }
        void ShowSelectedPackIssues()
        {
            var item = vehiclePackList == null ? null : vehiclePackList.SelectedItem as VehiclePackItem;
            if (item == null) return;
            ShowMetadataNotes(Ui.Text("Замечания автомобиля", "Vehicle issues"), item.Name, packCheckResults.Where(issue => issue.OwnerIds != null && issue.OwnerIds.Contains(item.Id)).ToList());
        }
        List<MetadataChange> PackChanges(IEnumerable<VehiclePackItem> items)
        {
            var changes = new List<MetadataChange>();
            foreach (var item in items) foreach (string file in item.OriginalMeta.Keys.Union(item.Meta.Keys)) { XDocument original, current; item.OriginalMeta.TryGetValue(file, out original); item.Meta.TryGetValue(file, out current); changes.AddRange(MetadataDiff.Compare(original, current, item.Name + "/" + file)); }
            return changes;
        }
    }
}
