using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        Button wheelsTool;
        Popup wheelPicker;
        FrameworkElement wheelPickerAnchor;
        DispatcherTimer wheelPickerLeave;
        Func<bool> keepWheelPicker;
        ContextMenu wheelImportMenu;
        int wheelContextVersion;

        void CloseWheelPicker()
        {
            if (wheelImportMenu != null) wheelImportMenu.IsOpen = false;
            if (wheelPickerLeave != null) wheelPickerLeave.Stop();
            var popup = wheelPicker; wheelPicker = null; keepWheelPicker = null;
            if (popup != null) { ToolTipService.SetIsEnabled(wheelsTool, true); popup.IsOpen = false; }
        }

        void CheckWheelPickerLeave()
        {
            wheelPickerLeave.Stop();
            if (!wheelsTool.IsMouseOver && !WheelImportMenuOpen && (keepWheelPicker == null || !keepWheelPicker())) CloseWheelPicker();
        }

        bool WheelImportMenuOpen { get { return wheelImportMenu != null && wheelImportMenu.IsOpen; } }

        void DeactivateWheelPicker()
        {
            // A ContextMenu owns a separate popup/focus scope. It is still part of the picker.
            if (!WheelImportMenuOpen) CloseWheelPicker();
        }

        void AddWheelTool(Panel tools)
        {
            wheelsTool = Button("", ShowWheelPicker);
            wheelsTool.Content = StudioIcons.Image("wheel");
            wheelsTool.ToolTip = Ui.Text("Колёса", "Wheels"); tools.Children.Add(wheelsTool);
            RegisterViewportTool(wheelsTool, () => wheelPicker, CloseWheelPicker);
            wheelPickerLeave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
            wheelPickerLeave.Tick += (s, e) => CheckWheelPickerLeave();
            wheelsTool.MouseEnter += (s, e) => { wheelPickerLeave.Stop(); ShowWheelPicker(); };
            wheelsTool.MouseLeave += (s, e) => wheelPickerLeave.Start();
            PreviewMouseDown += (s, e) => { if (!wheelsTool.IsMouseOver) CloseWheelPicker(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && wheelPicker != null) { CloseWheelPicker(); e.Handled = true; } };
            Deactivated += (s, e) => DeactivateWheelPicker();
            Closed += (s, e) => CloseWheelPicker();
        }

        VehicleInfo CurrentWheelInfo()
        {
            var entry = sourceScope == null ? null : sourceScope.Entries.FirstOrDefault(item => String.Equals(item.Key, sourceScope.CurrentKey, StringComparison.OrdinalIgnoreCase));
            return entry != null ? entry.Info : gameTextures == null || currentNormal == null ? new VehicleInfo() : gameTextures.VehicleInfo(Path.GetFileNameWithoutExtension(currentNormal));
        }

        internal static bool MotorcycleWheels(Vehicle model, VehicleInfo info)
        {
            if (!String.IsNullOrEmpty(info.Type)) return info.Type.Equals("VEHICLE_TYPE_BIKE", StringComparison.OrdinalIgnoreCase);
            return model.Bones.Values.Any(bone => bone.Name.Equals("wheel_f", StringComparison.OrdinalIgnoreCase)) &&
                !model.Bones.Values.Any(bone => bone.Name.Equals("wheel_lf", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool WheelCompatible(WheelRow row, bool motorcycle, int axle)
        {
            return row.CategoryIndex >= 0 && row.CategoryIndex < WheelCatalog.Categories.Length &&
                (motorcycle ? row.CategoryIndex == 6 && row.Rear == (axle == 2) : row.CategoryIndex != 6 && (!row.Rear || axle == 2));
        }

        int[] WheelAxles()
        {
            var tags = new HashSet<int>(vehicle.Levels.Values.SelectMany(pieces => pieces).Select(piece => piece.Bone));
            return vehicle.Bones.Where(pair => tags.Contains(pair.Key) && pair.Value.Name.StartsWith("wheel_", StringComparison.OrdinalIgnoreCase))
                .Select(pair => Vehicle.FrontWheel(pair.Value.Name) ? 1 : 2).Distinct().OrderBy(value => value).ToArray();
        }

        static string WheelCategoryLabel(int category)
        {
            var names = new[] { Ui.Text("Спорт", "Sport"), Ui.Text("Маслкары", "Muscle"), Ui.Text("Лоурайдеры", "Lowrider"), "SUV",
                Ui.Text("Бездорожье", "Off-road"), Ui.Text("Тюнеры", "Tuner"), Ui.Text("Мотоциклы", "Motorcycle"), Ui.Text("Люкс", "High-end"),
                "Benny's Originals", "Benny's Bespoke", Ui.Text("Открытые колёса", "Open wheel"), Ui.Text("Улица", "Street"), Ui.Text("Трек", "Track") };
            return category >= 0 && category < names.Length ? names[category] : Ui.Text("Не распределено", "Unassigned");
        }

        sealed class WheelTile
        {
            internal WheelRow Row;
            internal bool Variation, Failed;
            internal Image Image;
            internal string Name { get { return Variation ? Row.WheelVariation : Row.WheelName; } }
        }

        void ShowWheelPicker()
        {
            CloseOtherViewportTools(wheelsTool);
            var anchor = wheelPickerAnchor ?? wheelsTool; wheelPickerAnchor = null;
            if (vehicle == null || loading || wheelPicker != null) return;
            var body = new DockPanel { Width = 216, Margin = new Thickness(6) };
            body.Resources.MergedDictionaries.Add(Resources);
            var popup = wheelPicker = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Right, StaysOpen = true,
                Child = new Border { Background = StudioTheme.Panel, Child = body } };
            keepWheelPicker = () => body.IsMouseOver || body.IsKeyboardFocusWithin || loading;
            ToolTipService.SetIsEnabled(wheelsTool, false);
            popup.Closed += (s, e) =>
            {
                if (ReferenceEquals(wheelPicker, popup))
                { wheelPicker = null; keepWheelPicker = null; wheelPickerLeave.Stop(); ToolTipService.SetIsEnabled(wheelsTool, true); }
            };
            body.MouseEnter += (s, e) => { if (ReferenceEquals(wheelPicker, popup)) wheelPickerLeave.Stop(); };
            body.MouseLeave += (s, e) => { if (ReferenceEquals(wheelPicker, popup) && popup.IsOpen) wheelPickerLeave.Start(); };
            body.LostKeyboardFocus += (s, e) => { if (ReferenceEquals(wheelPicker, popup) && popup.IsOpen) wheelPickerLeave.Start(); };
            body.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { CloseWheelPicker(); e.Handled = true; } };
            popup.IsOpen = true;
            PopulateWheelBrowser(body, () => popup.IsOpen, false);
        }

        async void PopulateWheelBrowser(DockPanel body, Func<bool> isActive, bool embedded)
        {
            var model = vehicle; int context = wheelContextVersion; bool applying = false;
            int revision = wheelCatalogRevision; var originalActive = isActive; isActive = () => originalActive() && revision == wheelCatalogRevision;
            body.Children.Clear();
            var message = new TextBlock { Text = Ui.Text("Читаю каталог колёс…", "Reading the wheel catalog…"), FontSize = 11, TextWrapping = TextWrapping.Wrap };
            body.Children.Add(message);
            if (model == null) { message.Text = Ui.Text("Импортируйте автомобиль.", "Import a vehicle."); return; }
            try
            {
                var axles = WheelAxles();
                if (axles.Length == 0) { message.Text = Ui.Text("У модели нет отдельных колёс.", "The model has no separate wheels."); return; }
                var info = CurrentWheelInfo();
                if (info.Type == "VEHICLE_TYPE_BICYCLE") { message.Text = Ui.Text("Для велосипеда нет каталога сменных дисков.", "There is no replacement rim catalog for bicycles."); return; }
                bool bike = MotorcycleWheels(model, info);
                var rows = await LoadWheelLibrary();
                if (context != wheelContextVersion || vehicle != model || !isActive()) return;
                var titles = await ReadWheelTitles(rows);
                if (context != wheelContextVersion || vehicle != model || !isActive()) return;
                body.Children.Clear();
                var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); body.Children.Add(top);
                var available = rows.Where(row => axles.Any(axle => WheelCompatible(row, bike, axle))).Select(row => row.CategoryIndex).Distinct().OrderBy(value => value).ToArray();
                if (available.Length == 0)
                {
                    body.Children.Clear(); message.Text = Ui.Text("Нет совместимых колёс.", "No compatible wheels."); body.Children.Add(message);
                    var add = Button(Ui.Text("Импорт колёс…", "Import wheels…"), () => { });
                    DockPanel.SetDock(add, Dock.Bottom); body.Children.Insert(0, add);
                    add.Click += (s, e) => WheelImportMenu(add, bike ? 6 : 0, bike, bike ? 1 : 0, embedded);
                    return;
                }
                int initialCategory = activeWheel == null ? Array.IndexOf(WheelCatalog.Categories, info.WheelType) : activeWheel.CategoryIndex;
                var category = new ComboBox { Height = 24, Style = PlateChoiceStyle(), SelectedValuePath = "Index",
                    ItemsSource = available.Select(value => new WheelCategoryChoice(value, WheelCategoryLabel(value))).ToArray(),
                    SelectedValue = available.Contains(initialCategory) ? initialCategory : available[0] };
                top.Children.Add(category);
                var options = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                options.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) }); options.ColumnDefinitions.Add(new ColumnDefinition());
                var targets = (bike ? axles : axles.Length > 1 ? new[] { 0 }.Concat(axles).ToArray() : axles)
                    .Select(value => new WheelCategoryChoice(value, value == 0 ? Ui.Text("Все колёса", "All wheels") : value == 1 ? Ui.Text("Передние", "Front") : Ui.Text("Задние", "Rear"))).ToArray();
                var axleChoice = new ComboBox { Height = 24, Style = PlateChoiceStyle(), SelectedValuePath = "Index", ItemsSource = targets,
                    SelectedValue = targets.Any(target => target.Index == wheelAxle) ? wheelAxle : targets[0].Index };
                options.Children.Add(axleChoice);
                var search = new TextBox { Height = 24, Margin = new Thickness(4, 0, 0, 0), ToolTip = Ui.Text("Поиск колеса", "Search wheels") };
                Grid.SetColumn(search, 1); options.Children.Add(search); top.Children.Add(options);
                var stock = Button(Ui.Text("Штатные колёса", "Stock wheels"), () => { });
                stock.FontSize = 11; stock.Padding = new Thickness(4, 3, 4, 3); stock.Margin = new Thickness(0, 4, 0, 0);
                var actions = new DockPanel(); DockPanel.SetDock(actions, Dock.Bottom); body.Children.Add(actions);
                Button addWheels = null;
                addWheels = HeaderIcon(StudioIcons.Image("Import"), Ui.Text("Импорт колёс…", "Import wheels…"),
                    () => WheelImportMenu(addWheels, (int)category.SelectedValue, bike, (int)axleChoice.SelectedValue, embedded));
                addWheels.Margin = new Thickness(4, 4, 0, 0); DockPanel.SetDock(addWheels, Dock.Right); actions.Children.Add(addWheels); actions.Children.Add(stock);
                message.Text = ""; message.Margin = new Thickness(0, 4, 0, 0); DockPanel.SetDock(message, Dock.Bottom); body.Children.Add(message);
                var tilePanel = new FrameworkElementFactory(typeof(UniformGrid)); tilePanel.SetValue(UniformGrid.ColumnsProperty, 2);
                var list = new ListBox { MaxHeight = embedded ? Double.PositiveInfinity : 184, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, ItemsPanel = new ItemsPanelTemplate(tilePanel) };
                ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
                ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
                ScrollViewer.SetCanContentScroll(list, false); body.Children.Add(list);
                bool filtering = false, rendering = false;
                Func<ListBoxItem, bool> onScreen = item =>
                {
                    if (!item.IsLoaded || list.ActualHeight <= 0) return false;
                    var point = item.TranslatePoint(new Point(), list);
                    return point.Y + item.ActualHeight > 0 && point.Y < list.ActualHeight;
                };
                Action render = async () =>
                {
                    if (rendering) return;
                    rendering = true;
                    try
                    {
                        while (isActive() && context == wheelContextVersion && !applying)
                        {
                            var item = list.Items.OfType<ListBoxItem>().FirstOrDefault(candidate =>
                                ((WheelTile)candidate.Tag).Image.Source == null && !((WheelTile)candidate.Tag).Failed && onScreen(candidate));
                            if (item == null) break;
                            var tile = (WheelTile)item.Tag;
                            try
                            {
                                string file = WheelThumbnailPath(tile.Row, tile.Name);
                                BitmapSource bitmap = await Task.Run(() => ReadWheelThumbnail(file));
                                if (bitmap == null)
                                {
                                    var asset = await ResolveWheelAsset(tile.Row, tile.Name);
                                    var pieces = await Task.Run(() => model.WheelThumbnailPieces(asset.File, asset.Textures));
                                    if (!isActive() || context != wheelContextVersion) break;
                                    bitmap = await Task.Run(() => { var result = DrawWheelThumbnail(pieces); if (result != null) SaveWheelThumbnail(file, result); return result; });
                                    if (bitmap == null) throw new InvalidDataException("Empty wheel thumbnail.");
                                }
                                if (!isActive() || context != wheelContextVersion) break;
                                tile.Image.Source = bitmap;
                            }
                            catch (Exception ex) { tile.Failed = true; item.ToolTip = tile.Name + "\n" + ex.Message; }
                            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                        }
                    }
                    finally { rendering = false; }
                };
                Action filter = () =>
                {
                    filtering = true; list.Items.Clear();
                    int axle = (int)axleChoice.SelectedValue, chosen = (int)category.SelectedValue;
                    foreach (var row in rows.Where(row => row.CategoryIndex == chosen && WheelCompatible(row, bike, axle) &&
                        ((row.WheelName ?? "") + " " + row.ModShopLabel + " " + row.WheelVariation + " " + (titles.ContainsKey(row.ModShopLabel ?? "") ? titles[row.ModShopLabel ?? ""] : "")).IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
                        foreach (bool variant in String.IsNullOrWhiteSpace(row.WheelVariation) || String.Equals(row.WheelVariation, row.WheelName, StringComparison.OrdinalIgnoreCase) ? new[] { false } : new[] { false, true })
                        {
                            var tile = new WheelTile { Row = row, Variation = variant, Image = new Image { Width = embedded ? Double.NaN : 72, MaxWidth = 156, Height = embedded ? 112 : 64, Stretch = Stretch.Uniform } };
                            RenderOptions.SetBitmapScalingMode(tile.Image, BitmapScalingMode.HighQuality);
                            var card = new StackPanel(); card.Children.Add(tile.Image);
                            string title; titles.TryGetValue(row.ModShopLabel ?? "", out title);
                            card.Children.Add(new TextBlock { Text = title ?? (String.IsNullOrWhiteSpace(row.ModShopLabel) ? tile.Name : row.ModShopLabel), FontSize = 10,
                                ToolTip = title ?? row.ModShopLabel, TextTrimming = TextTrimming.CharacterEllipsis });
                            card.Children.Add(new TextBlock { Text = tile.Name, FontSize = 9, Opacity = 0.65, ToolTip = tile.Name, TextTrimming = TextTrimming.CharacterEllipsis });
                            var item = new ListBoxItem { Tag = tile, Content = card, Margin = new Thickness(2), Padding = new Thickness(1),
                                ToolTip = tile.Name + "\n" + row.SourceName, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                            System.Windows.Automation.AutomationProperties.SetName(item, tile.Name);
                            list.Items.Add(item);
                            WheelFit fit; int selectedAxle = axle == 0 ? 1 : axle;
                            if (wheelFits.TryGetValue(selectedAxle, out fit) && fit.Row.OriginKey == row.OriginKey && fit.Row.WheelName == row.WheelName && fit.Variation == variant &&
                                (axle != 0 || wheelFits.Count == 2 && wheelFits.Values.All(value => value.Name == fit.Name))) list.SelectedItem = item;
                        }
                    filtering = false;
                    message.Text = list.Items.Count == 0 ? Ui.Text("Колёса не найдены.", "No wheels found.") : "";
                    Dispatcher.BeginInvoke(render, DispatcherPriority.Background);
                };
                list.SelectionChanged += async (s, e) =>
                {
                    if (filtering || applying || vehicle != model || context != wheelContextVersion) return;
                    var item = list.SelectedItem as ListBoxItem; if (item == null) return;
                    var tile = (WheelTile)item.Tag;
                    try
                    {
                        applying = true; loading = true; list.IsEnabled = category.IsEnabled = axleChoice.IsEnabled = stock.IsEnabled = false;
                        bool resetOther = (int)axleChoice.SelectedValue != 0 && wheelFits.Values.Any(fit => fit.Row.CategoryIndex != tile.Row.CategoryIndex);
                        await PreviewWheel(tile.Row, (int)axleChoice.SelectedValue, tile.Variation);
                        message.Text = resetOther ? Ui.Text("Другая ось: штатные колёса.", "Other axle: stock wheels.") : "";
                    }
                    catch (Exception ex) { message.Text = ex.Message; }
                    finally
                    {
                        applying = false; loading = false; list.IsEnabled = category.IsEnabled = axleChoice.IsEnabled = stock.IsEnabled = true;
                        render(); if (!embedded) wheelPickerLeave.Start();
                    }
                };
                stock.Click += (s, e) => { if (!applying && vehicle == model) { RestoreStockWheels((int)axleChoice.SelectedValue); filter(); } };
                category.SelectionChanged += (s, e) => filter(); axleChoice.SelectionChanged += (s, e) => filter(); search.TextChanged += (s, e) => filter();
                list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => render()));
                list.SizeChanged += (s, e) => render(); list.Loaded += (s, e) => render(); filter();
            }
            catch (Exception ex) { if (isActive()) message.Text = ex.Message; }
        }

        string WheelThumbnailPath(WheelRow row, string name)
        {
            row = WheelBoundSource(row, name);
            string physical = row.Archive == null ? File.Exists(row.ArchivePath) ? row.ArchivePath : row.SourceName : row.Archive.OriginRpf;
            if (physical == null && Directory.Exists(gameFolder)) physical = Path.Combine(gameFolder, "update", "update.rpf");
            string stamp = File.Exists(physical) ? new FileInfo(physical).Length + "|" + File.GetLastWriteTimeUtc(physical).Ticks : "";
            using (var hash = SHA256.Create())
            {
                bool project = IsProjectWheel(row);
                string key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes("wheel-v6-project-source|" + WheelPreviewKey(row, name) + "|" + physical + "|" + stamp + "|" + WheelModelKey(row, name) + "|" + WheelTextureStamp(row)))).Replace("-", "");
                return Path.Combine(project ? StudioPaths.Setting(Path.Combine("wheel-thumbs", wheelPreviewScope)) : Path.Combine(StudioPaths.Thumbnails, "wheels"), (project ? key.Substring(0, 32) : key) + ".png");
            }
        }

        static BitmapSource ReadWheelThumbnail(string path)
        {
            if (!File.Exists(path)) return null;
            try { using (var stream = File.OpenRead(path)) { var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); bitmap.Freeze(); return bitmap; } }
            catch (IOException) { return null; } catch (NotSupportedException) { return null; } catch (FileFormatException) { return null; }
        }

        static void SaveWheelThumbnail(string path, BitmapSource bitmap)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { using (var output = File.Create(temporary)) png.Save(output); if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        static BitmapSource DrawWheelThumbnail(List<Vehicle.Piece> pieces)
        {
            var bounds = Rect3D.Empty; foreach (var piece in pieces) bounds.Union(piece.Model.Bounds);
            if (bounds.IsEmpty) return null;
            var center = new Point3D(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ / 2);
            double size = Math.Max(bounds.SizeY, bounds.SizeZ);
            var direction = new Vector3D(-1, 0.12, 0.08); direction.Normalize();
            var raster = new WheelRasterScene(pieces);
            return raster.Render(center + direction * Math.Max(0.2, size * 2.3), -direction, new Vector3D(0, 0, 1), 28, 160, 160, true, true, true);
        }
    }
}
