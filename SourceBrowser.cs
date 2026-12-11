using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed class VehicleSourceEntry
    {
        internal GameTextures.ModelVersion Archive;
        internal string FilePath, Folder, Dlc;
        internal VehicleInfo Info;
        internal string MakeLabel;
        internal string Manufacturer { get { return MakeLabel ?? Info.Make ?? ""; } }
        public override string ToString() { return Name; }
        internal string Name { get { return Archive == null ? Path.GetFileNameWithoutExtension(FilePath) : Archive.Name; } }
        internal string Key { get { return Archive == null ? FilePath : Archive.Entry.Path; } }
        internal string Location { get { return Archive == null ? FilePath : Archive.Entry.Path; } }
        internal string DlcLabel { get { return String.IsNullOrEmpty(Dlc) ? Ui.Text("Базовая игра", "Base game") : Dlc; } }
        internal string Description
        {
            get { return DlcLabel + "  ·  " + Display(Info.Class) + "  ·  " + Ui.Text("Мест: ", "Seats: ") +
                (Info.Seats.HasValue ? Info.Seats.Value.ToString(CultureInfo.InvariantCulture) : Ui.Text("неизвестно", "unknown")) +
                (String.IsNullOrEmpty(Manufacturer) ? "" : "  ·  " + Manufacturer) + Environment.NewLine + Location; }
        }
        internal static string Display(string value)
        {
            return String.IsNullOrEmpty(value) ? Ui.Text("Неизвестно", "Unknown") : value.Replace("VEHICLE_TYPE_", "").Replace("VC_", "").Replace('_', ' ');
        }
    }

    sealed partial class Viewer
    {
        sealed class SourceScope
        {
            internal string Folder, Dlc, CurrentKey;
            internal GameTextures Archive;
            internal VehicleSourceEntry[] Entries;
            internal string Identity { get { return Archive == null ? "folder|" + Folder : "archive|" + (Archive.OriginRpf ?? "GTA") + "|" + Dlc; } }
            internal string Draft(string key)
            {
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes((Identity + "|" + key).ToUpperInvariant()))).Replace("-", "");
                    return Path.Combine(StudioPaths.Root, "settings", "source-drafts", hash + ".egvehicle");
                }
            }
        }
        SourceScope sourceScope;
        bool switchingSource;
        Button sourceBrowse;
        TextBlock sourceCaption;
        Popup sourcePopup;

        static VehicleSourceEntry[] ArchiveVehicles(GameTextures source, GameTextures fallback = null)
        {
            var entries = source.Models().Select(model => new VehicleSourceEntry { Archive = model, Info = model.Info,
                Dlc = String.IsNullOrEmpty(model.Dlc) && source.OriginRpf != null ? Path.GetFileNameWithoutExtension(source.OriginRpf) : model.Dlc }).ToArray();
            ResolveVehicleMakes(entries, source, fallback);
            return entries;
        }

        static void ResolveVehicleMakes(VehicleSourceEntry[] entries, GameTextures source, GameTextures fallback = null)
        {
            var keys = entries.Select(item => item.Info.Make).Where(value => !String.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var labels = source == null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : source.ReadCategoryLabels(Ui.Language, keys);
            if (fallback != null && fallback != source)
                foreach (var pair in fallback.ReadCategoryLabels(Ui.Language, keys.Where(key => !labels.ContainsKey(key)))) labels[pair.Key] = pair.Value;
            foreach (var entry in entries)
            {
                string value;
                entry.MakeLabel = entry.Info.Make != null && labels.TryGetValue(entry.Info.Make, out value) ? value : null;
            }
        }

        VehicleSourceEntry[] FolderVehicles(string folder, string[] paths)
        {
            var local = VehicleCatalog.FromFolder(folder, SearchOption.AllDirectories);
            var entries = paths.OrderBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase).Select(path =>
                new VehicleSourceEntry { FilePath = path, Folder = folder, Dlc = Path.GetFileName(folder),
                    Info = gameTextures == null ? local.Info(Path.GetFileNameWithoutExtension(path)) :
                        gameTextures.VehicleInfo(local, Path.GetFileNameWithoutExtension(path)) }).ToArray();
            ResolveVehicleMakes(entries, gameTextures);
            return entries;
        }

        async Task BindCurrentFolder(string model)
        {
            string folder = Path.GetDirectoryName(model);
            var paths = await Task.Run(() => PackageVehicles(folder));
            if (!paths.Contains(model, StringComparer.OrdinalIgnoreCase)) paths = paths.Concat(new[] { model }).ToArray();
            sourceScope = new SourceScope { Folder = folder, CurrentKey = model, Entries = await Task.Run(() => FolderVehicles(folder, paths)) };
            UpdateSourceControls();
        }

        sealed class VehicleFilter
        {
            public string Label;
            public object Value;
            public override string ToString() { return Label; }
        }

        internal static VehicleSourceEntry[] FilterVehicles(IEnumerable<VehicleSourceEntry> entries, string query,
            string dlc, string category, string type, string make, int? seats, bool versions)
        {
            var words = (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var filtered = entries.Where(item => (dlc == null || (item.Dlc ?? "") == dlc) &&
                (category == null || (item.Info.Class ?? "") == category) && (type == null || (item.Info.Type ?? "") == type) &&
                (make == null || String.Equals(item.Manufacturer, make, StringComparison.OrdinalIgnoreCase)) && (!seats.HasValue || (seats == -1 ? !item.Info.Seats.HasValue : item.Info.Seats == seats)) &&
                words.All(word => (item.Name + " " + item.Description + " " + item.Info.Make + " " + item.Info.Type).IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));
            // Folder paths remain distinct, even if two independent resources use the same model name.
            if (!versions) filtered = filtered.GroupBy(item => item.Archive == null ? item.Key : item.Name, StringComparer.OrdinalIgnoreCase).Select(group => group.First());
            return filtered.ToArray();
        }

        VehicleSourceEntry ChooseVehicle(string title, VehicleSourceEntry[] entries, string current = null)
        {
            var picker = new Window { Owner = this, Title = title, Width = 950, Height = 620,
                MinWidth = 650, MinHeight = 360, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            StudioTheme.Apply(picker);
            var root = new DockPanel { Margin = new Thickness(8) };
            picker.Content = root;
            PrepareTutorialOwnedWindow(picker);
            var filters = new StackPanel(); DockPanel.SetDock(filters, Dock.Top); root.Children.Add(filters);
            var search = new TextBox { Margin = new Thickness(0, 0, 0, 6), MinHeight = 26,
                ToolTip = Ui.Text("Поиск по названию, производителю и пути", "Search name, manufacturer and path") };
            filters.Children.Add(search);
            MarkTutorialAnchor(search, "tutorialSearch");
            var fields = new WrapPanel(); filters.Children.Add(fields);
            Func<string, IEnumerable<KeyValuePair<object, string>>, ComboBox> field = (label, values) =>
            {
                var column = new StackPanel { Margin = new Thickness(0, 0, 8, 5) };
                column.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 3) });
                var combo = new ComboBox { Width = 167, MinHeight = 26, Style = PlateChoiceStyle() };
                combo.Items.Add(new VehicleFilter { Label = Ui.Text("Все", "All") });
                foreach (var value in values) combo.Items.Add(new VehicleFilter { Label = value.Value, Value = value.Key });
                combo.SelectedIndex = 0; column.Children.Add(combo); fields.Children.Add(column); return combo;
            };
            Func<IEnumerable<string>, IEnumerable<KeyValuePair<object, string>>> strings = values => values.Select(value => value ?? "")
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Select(value => new KeyValuePair<object, string>(value, VehicleSourceEntry.Display(value)));
            var dlc = field("DLC / " + Ui.Text("пак", "pack"), entries.Select(item => item.Dlc ?? "").Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value).Select(value => new KeyValuePair<object, string>(value,
                    value.Length == 0 ? Ui.Text("Базовая игра", "Base game") : value)));
            var category = field(Ui.Text("Класс", "Class"), strings(entries.Select(item => item.Info.Class)));
            var type = field(Ui.Text("Тип транспорта", "Vehicle type"), strings(entries.Select(item => item.Info.Type)));
            var make = field(Ui.Text("Производитель", "Manufacturer"), strings(entries.Select(item => item.Manufacturer)));
            var seats = field(Ui.Text("Места с водителем", "Seats including driver"), entries.Select(item => item.Info.Seats ?? -1).Distinct().OrderBy(count => count)
                .Select(count => new KeyValuePair<object, string>(count, count < 0 ? Ui.Text("Неизвестно", "Unknown") : count.ToString(CultureInfo.InvariantCulture))));
            var versions = new CheckBox { Content = Ui.Text("Показывать все версии из патчей", "Show all patch versions"), Margin = new Thickness(0, 3, 0, 7),
                Visibility = entries.Any(item => item.Archive != null) ? Visibility.Visible : Visibility.Collapsed };
            filters.Children.Add(versions);
            var footer = new DockPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
            var countLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            footer.Children.Add(countLabel);
            var list = new ListBox { ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(VehicleCatalogRow)) } };
            VirtualizingStackPanel.SetIsVirtualizing(list, true);
            VirtualizingStackPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            Action confirm = () => { if (list.SelectedItem != null) picker.DialogResult = true; };
            var open = Button(Ui.Text("Открыть", "Open"), confirm); open.HorizontalAlignment = HorizontalAlignment.Right;
            footer.Children.Add(open); root.Children.Add(list);
            Action filter = () =>
            {
                var previous = list.SelectedItem as VehicleSourceEntry;
                string key = previous == null ? current : previous.Key;
                var matches = FilterVehicles(entries, search.Text, ((VehicleFilter)dlc.SelectedItem).Value as string,
                    ((VehicleFilter)category.SelectedItem).Value as string, ((VehicleFilter)type.SelectedItem).Value as string,
                    ((VehicleFilter)make.SelectedItem).Value as string, (int?)((VehicleFilter)seats.SelectedItem).Value, versions.IsChecked == true);
                list.ItemsSource = matches;
                list.SelectedItem = matches.FirstOrDefault(item => item.Key == key) ?? matches.FirstOrDefault();
                countLabel.Text = Ui.Text("Найдено: ", "Found: ") + matches.Length;
                open.IsEnabled = matches.Length > 0;
            };
            search.TextChanged += (s, e) => filter();
            foreach (var combo in new[] { dlc, category, type, make, seats }) combo.SelectionChanged += (s, e) => filter();
            versions.Checked += (s, e) => filter(); versions.Unchecked += (s, e) => filter();
            list.MouseDoubleClick += (s, e) => confirm();
            search.KeyDown += (s, e) => { if (e.Key == Key.Enter) confirm(); };
            filter(); picker.Loaded += (s, e) => search.Focus();
            return picker.ShowDialog() == true ? list.SelectedItem as VehicleSourceEntry : null;
        }

        void AddSourceControls(Panel tools)
        {
            sourceBrowse = Button("", BrowseSource);
            sourceBrowse.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            sourceBrowse.Margin = new Thickness(0, 0, 0, 5);
            var label = new DockPanel();
            var arrow = new TextBlock { Text = "▾", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(arrow, Dock.Right); label.Children.Add(arrow);
            sourceCaption = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(sourceCaption); sourceBrowse.Content = label;
            sourceBrowse.SizeChanged += (s, e) => label.Width = Math.Max(0, sourceBrowse.ActualWidth - sourceBrowse.Padding.Left - sourceBrowse.Padding.Right - 2);
            tools.Children.Insert(0, sourceBrowse);
            Closed += (s, e) => { if (sourcePopup != null) sourcePopup.IsOpen = false; };
            UpdateSourceControls();
        }

        internal static VehicleSourceEntry[] PackVehicles(IEnumerable<VehicleSourceEntry> entries, string current, bool folder)
        {
            var all = entries.ToArray();
            var selected = all.FirstOrDefault(item => String.Equals(item.Key, current, StringComparison.OrdinalIgnoreCase));
            return selected == null ? new VehicleSourceEntry[0] : all.Where(item => folder ||
                String.Equals(item.Dlc ?? "", selected.Dlc ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        void UpdateSourceControls()
        {
            if (sourceBrowse == null) return;
            if (sourcePopup != null) sourcePopup.IsOpen = false;
            var entries = sourceScope == null ? new VehicleSourceEntry[0] : PackVehicles(sourceScope.Entries, sourceScope.CurrentKey, sourceScope.Archive == null);
            var current = entries.FirstOrDefault(item => String.Equals(item.Key, sourceScope.CurrentKey, StringComparison.OrdinalIgnoreCase));
            sourceBrowse.IsEnabled = !switchingSource && vehicle != null;
            sourceCaption.Text = vehiclePack.Count > 0 ? vehiclePackName + " · " + vehiclePack.Count : entries.Length <= 1 ? Ui.Text("Создать пак автомобилей…", "Create vehicle pack…") : current == null ? Ui.Text("Пак не выбран", "No pack selected") : current.DlcLabel;
            sourceBrowse.ToolTip = sourceCaption.Text + " · " + Ui.Text("Автомобили текущего пака", "Vehicles in current pack") + " · " + entries.Length;
        }

        void BrowseSource()
        {
            if (loading || switchingSource) return;
            if (sourceScope == null || sourceScope.Entries.Length <= 1 || vehiclePack.Count > 0) { ShowVehiclePackEditor(); return; }
            if (sourcePopup != null && sourcePopup.IsOpen) { sourcePopup.IsOpen = false; return; }
            var scope = sourceScope;
            var entries = PackVehicles(scope.Entries, scope.CurrentKey, scope.Archive == null);
            var content = new DockPanel { Margin = new Thickness(6), Width = Math.Max(220, Math.Min(420, sourceBrowse.ActualWidth - 12)) };
            content.Resources.MergedDictionaries.Add(Resources);
            var search = new TextBox { MinHeight = 25, Margin = new Thickness(0, 0, 0, 5), ToolTip = Ui.Text("Поиск авто в текущем паке", "Search vehicles in current pack") };
            DockPanel.SetDock(search, Dock.Top); content.Children.Add(search);
            var list = new ListBox { MaxHeight = 360, MinHeight = 28 };
            VirtualizingStackPanel.SetIsVirtualizing(list, true);
            VirtualizingStackPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            content.Children.Add(list);
            var manage = Button(Ui.Text("Создать / редактировать пак автомобилей…", "Create / edit vehicle pack…"), () => { if (sourcePopup != null) sourcePopup.IsOpen = false; ShowVehiclePackEditor(); }); DockPanel.SetDock(manage, Dock.Bottom); content.Children.Insert(content.Children.Count - 1, manage);
            var popup = sourcePopup = new Popup { PlacementTarget = sourceBrowse, Placement = PlacementMode.Bottom,
                StaysOpen = false, Child = new Border { Background = StudioTheme.Panel, Child = content } };
            Action filter = () =>
            {
                var matches = FilterVehicles(entries, search.Text, null, null, null, null, null, false);
                list.ItemsSource = matches;
                list.SelectedItem = matches.FirstOrDefault(item => item.Key == scope.CurrentKey) ?? matches.FirstOrDefault();
                if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            };
            Action choose = async () =>
            {
                var entry = list.SelectedItem as VehicleSourceEntry;
                popup.IsOpen = false;
                if (entry != null && ReferenceEquals(scope, sourceScope) && entry.Key != scope.CurrentKey) await NavigateSource(entry);
            };
            search.TextChanged += (s, e) => filter();
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem) choose();
            };
            content.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
                else if (e.Key == Key.Enter) { choose(); e.Handled = true; }
                else if (e.Key == Key.Down && search.IsKeyboardFocused && list.SelectedItem != null) { list.Focus(); e.Handled = true; }
            };
            filter(); popup.IsOpen = true;
            search.Focus();
        }

        async Task<bool> SaveSourceDraft()
        {
            return sourceScope == null || vehicle == null || sourceScope.CurrentKey == null ||
                await SaveProjectAsync(false, sourceScope.Draft(sourceScope.CurrentKey), true);
        }

        async Task BeginArchiveScope(GameTextures source, VehicleSourceEntry[] entries, VehicleSourceEntry selected)
        {
            if (!await SaveSourceDraft()) return;
            sourceScope = new SourceScope { Archive = source, Dlc = source == gameTextures ? selected.Dlc ?? "" : null,
                Entries = entries.Where(item => source != gameTextures || (item.Dlc ?? "") == (selected.Dlc ?? ""))
                    .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray() };
            // Keep the explicitly chosen older version available in this scope.
            int index = Array.FindIndex(sourceScope.Entries, item => item.Name == selected.Name);
            if (index >= 0) sourceScope.Entries[index] = selected;
            await NavigateSource(selected, false);
        }

        async Task BeginFolderScope(string folder, VehicleSourceEntry[] entries, VehicleSourceEntry selected)
        {
            if (!await SaveSourceDraft()) return;
            sourceScope = new SourceScope { Folder = folder, Entries = entries };
            await NavigateSource(selected, false);
        }

        async Task NavigateSource(VehicleSourceEntry entry, bool save = true, bool original = false)
        {
            if (loading || switchingSource || sourceScope == null) return;
            if (save && !await SaveSourceDraft()) return;
            var scope = sourceScope;
            switchingSource = true; UpdateSourceControls();
            try
            {
                string draft = scope.Draft(entry.Key);
                if (!original && File.Exists(draft))
                {
                    if (!await OpenProjectAsync(draft, false, true)) throw new InvalidDataException(status.Text);
                }
                else
                {
                    loading = true;
                    status.Text = Ui.Text("Загружаю ", "Loading ") + entry.Name + "…";
                    projectPath = null;
                    foreach (var field in paintFields.Values) field.Clear();
                    if (entry.Archive != null)
                    {
                        var folder = Path.Combine(Path.GetTempPath(), "EgorikaVehicle-" + Guid.NewGuid().ToString("N"));
                        previewFolders.Add(folder);
                        string path = await Task.Run(() => scope.Archive.ExportPreview(entry.Archive, folder));
                        await OpenVehicleFile(path, null, scope.Archive, folder, scope.Archive.OriginRpf == null ? null : scope.Archive.OriginRpf + "|" + entry.Archive);
                    }
                    else await OpenVehicleFile(entry.FilePath, scope.Folder, null, scope.Folder, entry.FilePath);
                }
                scope.CurrentKey = entry.Key;
                sourceScope = scope;
                loading = false;
                if (original) await SaveSourceDraft();
                await SaveSessionSnapshot();
            }
            catch (Exception ex) { status.Text = Ui.Text("Ошибка загрузки: ", "Load error: ") + ex.Message; }
            finally { loading = false; switchingSource = false; UpdateSourceControls(); }
        }

        async void ReloadSourceVehicle()
        {
            if (loading || switchingSource || sourceScope == null) return;
            var entry = sourceScope.Entries.FirstOrDefault(item => item.Key == sourceScope.CurrentKey);
            if (entry == null) return;
            if (MessageBox.Show(this, Ui.Text("Сбросить правки текущего автомобиля и загрузить оригинал из источника?",
                "Discard the current vehicle edits and reload the original from its source?"), AppName, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await NavigateSource(entry, false, true);
        }

        XElement CaptureSourceContext()
        {
            if (sourceScope == null) return new XElement("sourceScope");
            return new XElement("sourceScope", new XAttribute("folder", sourceScope.Folder ?? ""),
                new XAttribute("rpf", sourceScope.Archive == null ? "" : sourceScope.Archive.OriginRpf ?? ""),
                new XAttribute("game", sourceScope.Archive != null && sourceScope.Archive.OriginRpf == null),
                new XAttribute("dlc", sourceScope.Dlc ?? ""), new XAttribute("key", sourceScope.CurrentKey ?? ""));
        }

        async Task RestoreSourceContext(XElement root)
        {
            if (switchingSource) return;
            sourceScope = null;
            var node = root.Element("sourceScope");
            if (node != null)
            {
                string folder = (string)node.Attribute("folder"), rpf = (string)node.Attribute("rpf");
                bool game = (bool?)node.Attribute("game") == true;
                if (Directory.Exists(folder))
                {
                    var paths = await Task.Run(() => PackageVehicles(folder));
                    sourceScope = new SourceScope { Folder = folder, Entries = await Task.Run(() => FolderVehicles(folder, paths)) };
                }
                else if ((game && gameTextures != null) || (sourceArchives != null && String.Equals(sourceArchives.OriginRpf, rpf, StringComparison.OrdinalIgnoreCase)))
                {
                    var source = game ? gameTextures : sourceArchives;
                    string dlc = (string)node.Attribute("dlc") ?? "";
                    var entries = await Task.Run(() => ArchiveVehicles(source, gameTextures));
                    var available = entries.Where(item => !game || (item.Dlc ?? "") == dlc).ToArray();
                    var selected = available.FirstOrDefault(item => item.Key == (string)node.Attribute("key"));
                    sourceScope = new SourceScope { Archive = source, Dlc = game ? dlc : null,
                        Entries = available.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Select(group => selected != null && group.Key == selected.Name ? selected : group.First()).ToArray() };
                }
                if (sourceScope != null) sourceScope.CurrentKey = (string)node.Attribute("key");
            }
            UpdateSourceControls();
        }
    }
}
