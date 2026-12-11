using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Documents;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        FrameworkElement CreateWheelPackEditorArea() { return new WheelPackPanel(this).Root; }

        static void MoveWheelRecord(List<WheelRow> rows, WheelRow row, int category, int direction = 0)
        {
            if (!rows.Contains(row) || category < -1 || category >= WheelCatalog.Categories.Length) return;
            int sourceCategory = row.CategoryIndex;
            var target = rows.Where(item => item.CategoryIndex == category && item != row).OrderBy(item => item.Order).ToList();
            int previous = rows.Where(item => item.CategoryIndex == category).OrderBy(item => item.Order).ToList().IndexOf(row);
            int position = direction == 0 || previous < 0 ? target.Count : Math.Max(0, Math.Min(target.Count, previous + direction));
            row.CategoryIndex = category; target.Insert(position, row);
            for (int i = 0; i < target.Count; i++) target[i].Order = i;
            if (sourceCategory != category) { int index = 0; foreach (var item in rows.Where(item => item.CategoryIndex == sourceCategory).OrderBy(item => item.Order)) item.Order = index++; }
        }

        static void PlaceWheelRecord(List<WheelRow> rows, WheelRow row, WheelRow target, bool after)
        {
            if (row == null || target == null || row == target || !rows.Contains(row) || !rows.Contains(target)) return;
            int source = row.CategoryIndex;
            var ordered = rows.Where(item => item.CategoryIndex == target.CategoryIndex && item != row).OrderBy(item => item.Order).ToList();
            ordered.Insert(ordered.IndexOf(target) + (after ? 1 : 0), row); row.CategoryIndex = target.CategoryIndex;
            for (int i = 0; i < ordered.Count; i++) ordered[i].Order = i;
            if (source != row.CategoryIndex) { int i = 0; foreach (var item in rows.Where(item => item.CategoryIndex == source).OrderBy(item => item.Order)) item.Order = i++; }
        }

        sealed partial class WheelPackPanel
        {
            readonly Viewer owner;
            internal readonly DockPanel Root = new DockPanel { Margin = new Thickness(5) };
            readonly StackPanel loose = new StackPanel { Background = Brushes.Transparent }, categories = new StackPanel { Background = Brushes.Transparent };
            readonly TextBox search = new TextBox { MinWidth = 100, ToolTip = Ui.Text("Имя в игре, модель, метка или источник", "In-game name, model, label or source") };
            readonly TextBlock message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3) };
            readonly Grid fields = new Grid();
            readonly ComboBox variantName = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, MinWidth = 35, MaxDropDownHeight = 220 };
            readonly ComboBox sources = new ComboBox { Width = 155, DisplayMemberPath = "Label", SelectedValuePath = "Index" };
            readonly CheckBox custom = new CheckBox { Content = Ui.Text("Custom tyres", "Custom tyres"), Margin = new Thickness(5) };
            readonly ComboBox tyreMode = new ComboBox { Width = 145, Margin = new Thickness(5), SelectedValuePath = "Index", DisplayMemberPath = "Label", ToolTip = Ui.Text("Деформация по алгоритму vehicle_tire для покоя на ровной земле. Параметры движения и физика подвески не симулируются.", "vehicle_tire shader deformation for a stationary wheel on level ground. Rolling dynamics and suspension physics are not simulated.") };
            readonly WheelPreviewViewport wheelPreview = new WheelPreviewViewport();
            readonly Grid columns = new Grid();
            readonly List<FrameworkElement> sections = new List<FrameworkElement>();
            readonly System.Windows.Threading.DispatcherTimer radiusPreviewDelay;
            readonly Dictionary<int, bool> expanded = new Dictionary<int, bool>();
            readonly List<Tuple<Image, WheelRow, string>> thumbnails = new List<Tuple<Image, WheelRow, string>>();
            List<WheelRow> rows = new List<WheelRow>();
            Dictionary<string, string> titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] sourceNames = new string[0];
            WheelRow selected;
            int context = -1, revision = -1, generation, selectionVersion, cardGeneration;
            bool reading, drawing, busy, variantSync, updatingSelection;
            sealed class CardSelection { internal WheelRow Row; internal bool Variation; }

            internal WheelPackPanel(Viewer viewer)
            {
                owner = viewer;
                tutorialPanelScratch = owner.tutorialSandbox ? owner.tutorialScratch : null;
                if (owner.tutorialSandbox) { message.Height = 54; message.TextTrimming = TextTrimming.CharacterEllipsis; }
                if (owner.tutorialSandbox) owner.tutorialWheelPanel = this;
                radiusPreviewDelay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                radiusPreviewDelay.Tick += (s, e) => { radiusPreviewDelay.Stop(); if (selected != null && Root.IsLoaded) { Changed(); Select(selected); } };
                Root.Resources.MergedDictionaries.Add(owner.Resources);
                TextElement.SetForeground(Root, owner.Foreground); TextElement.SetFontFamily(Root, owner.FontFamily); TextElement.SetFontSize(Root, 12);
                var bar = new DockPanel { Tag = "AreaHeader", Margin = new Thickness(0, 0, 0, 4) }; DockPanel.SetDock(bar, Dock.Top); Root.Children.Add(bar);
                var import = HeaderIcon(StudioIcons.Image("Import"), Ui.Text("Импорт колёс", "Import wheels"), () => { }); DockPanel.SetDock(import, Dock.Left); bar.Children.Add(import);
                import.Click += (s, e) => Menu(import, false);
                MarkTutorialAnchor(import, "wheelImport");
                var export = HeaderIcon(StudioIcons.Image("Export"), Ui.Text("Экспорт колёс", "Export wheels"), () => { }); DockPanel.SetDock(export, Dock.Left); bar.Children.Add(export);
                export.Click += (s, e) => Menu(export, true);
                MarkTutorialAnchor(export, "wheelExport");
                MarkTutorialAnchor(fields, "wheelFields");
                MarkTutorialAnchor(wheelPreview, "wheelPreview");
                DockPanel.SetDock(allModels, Dock.Left); bar.Children.Add(allModels); allModels.Checked += (s, e) => Rebuild(); allModels.Unchecked += (s, e) => Rebuild();
                DockPanel.SetDock(sources, Dock.Right); sources.Style = PlateChoiceStyle(); bar.Children.Add(sources); bar.Children.Add(search);
                var center = new DockPanel();
                var centerHeader = PanelHeader(Ui.Text("3D-просмотр колеса", "Wheel 3D preview"), center); DockPanel.SetDock(centerHeader, Dock.Top); center.Children.Add(centerHeader);
                var footer = new DockPanel(); DockPanel.SetDock(footer, Dock.Bottom); center.Children.Add(footer);
                DockPanel.SetDock(message, Dock.Bottom); footer.Children.Add(message);
                var options = new WrapPanel(); DockPanel.SetDock(options, Dock.Bottom); footer.Children.Add(options);
                tyreMode.ItemsSource = new[] { new WheelCategoryChoice(0, Ui.Text("Накачана", "Inflated")), new WheelCategoryChoice(1, Ui.Text("Прокол", "Punctured")), new WheelCategoryChoice(2, Ui.Text("На ободе", "On rim")) }; tyreMode.SelectedValue = 0;
                MarkTutorialAnchor(tyreMode, "wheelTyreMode");
                options.Children.Add(custom); options.Children.Add(tyreMode); AddQualityControls(options);
                options.Children.Add(Button("↑", () => Move(-1))); options.Children.Add(Button("↓", () => Move(1)));
                options.Children.Add(Button(Ui.Text("Удалить строку", "Remove row"), () => Assign(selected, -1)));
                footer.Children.Add(fields); center.Children.Add(wheelPreview);
                fields.ColumnDefinitions.Add(new ColumnDefinition()); fields.ColumnDefinitions.Add(new ColumnDefinition());
                string[] keys = { "WheelName", "WheelVariation", "ModShopLabel", "RimRadius", "Rear" };
                string[] labels = { "wheelName", "wheelVariation · custom tyre", "modShopLabel", "rimRadius", "rear" };
                string[] tips = {
                    Ui.Text("Имя YDR/YFT без расширения. Не название в магазине.", "YDR/YFT asset name without extension; not the shop display name."),
                    Ui.Text("Отдельная модель для custom tyres. Пусто — отдельного варианта нет. Суффикс w необязателен.", "Separate custom-tyre asset. Empty means no separate variation. A w suffix is not required."),
                    Ui.Text("Ключ названия в GXT2 или AddTextEntry. Этот редактор меняет ключ, а не перевод в игре.", "Name key in GXT2 or AddTextEntry. This edits the key, not the game's translated text."),
                    Ui.Text("Радиус области, защищённой от деформации шины. Изменение сразу видно в режимах Прокол и На ободе. Само значение не включает прокол в игре.", "Radius protected from tyre deformation. Changes update Punctured and On rim previews immediately. The value alone does not trigger a puncture in game."),
                    Ui.Text("Заднее колесо. Для мотоцикла передние и задние записи раздельные. Это не ID модели.", "Rear wheel flag. Motorcycles have separate front/rear records. This is not a model ID.") };
                for (int i = 0; i < keys.Length; i++)
                {
                    if (i % 2 == 0) fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var cell = new DockPanel { Margin = new Thickness(3), ToolTip = tips[i] }; Grid.SetColumn(cell, i % 2); Grid.SetRow(cell, i / 2); fields.Children.Add(cell);
                    var label = new TextBlock { Text = labels[i], FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis }; DockPanel.SetDock(label, Dock.Top); cell.Children.Add(label);
                    if (keys[i] == "Rear")
                    {
                        var input = new CheckBox(); input.SetBinding(ToggleButton.IsCheckedProperty, new Binding(keys[i]) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                        input.Click += (s, e) => Changed(); cell.Children.Add(input);
                    }
                    else if (keys[i] == "WheelVariation" || keys[i] == "WheelName")
                    {
                        bool variation = keys[i] == "WheelVariation"; var picker = variation ? variantName : normalName; SetupModelPicker(picker, variation);
                        if (variation)
                        {
                            var holder = new DockPanel(); var clear = Button("×", () => { if (selected != null) ReplaceModel(selected, true, "", selected); });
                            clear.ToolTip = Ui.Text("Убрать только заказную модель из этой строки", "Unlink only this record's custom model"); DockPanel.SetDock(clear, Dock.Right); holder.Children.Add(clear); holder.Children.Add(picker); cell.Children.Add(holder);
                        }
                        else cell.Children.Add(picker);
                    }
                    else
                    {
                        var input = new TextBox { MinWidth = 35 }; input.SetBinding(TextBox.TextProperty, new Binding(keys[i]) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                        MarkTutorialAnchor(input, "wheelField" + keys[i]);
                        string tutorialField = keys[i];
                        input.TextChanged += (s, e) => { if (!updatingSelection) owner.Dispatcher.BeginInvoke(new Action(() => owner.TutorialPerformed(tutorialField == "RimRadius" ? "wheelRadius" : "wheelLabel", input.Text))); };
                        input.TextChanged += (s, e) => { if (selected != null && !updatingSelection && Root.IsLoaded && input.IsKeyboardFocusWithin) owner.QueueWheelAutosave(); };
                        if (keys[i] == "RimRadius") input.TextChanged += (s, e) =>
                        {
                            if (selected == null || updatingSelection || !Root.IsLoaded) return;
                            radiusPreviewDelay.Stop(); double value;
                            if (Double.TryParse(input.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0 && value <= 10 && !Double.IsInfinity(value)) radiusPreviewDelay.Start();
                            else message.Text = Ui.Text("Некорректный rimRadius. Предпросмотр ждёт положительное число до 10.", "Invalid rimRadius. Preview requires a positive number up to 10.");
                        };
                        input.LostKeyboardFocus += (s, e) => { if (selected != null) { Changed(); Rebuild(); } }; cell.Children.Add(input);
                    }
                }
                foreach (double weight in new[] { 1.0, 2.15, 1.6 }) { if (columns.ColumnDefinitions.Count > 0) columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) }); columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star), MinWidth = 100 }); }
                Root.Children.Add(columns);
                AddColumn(columns, 0, Ui.Text("Не распределено", "Unassigned"), loose); Grid.SetColumn(center, 2); columns.Children.Add(center); sections.Add(center);
                AddColumn(columns, 4, Ui.Text("Распределённые колёса", "Assigned wheels"), categories);
                for (int column = 1; column <= 3; column += 2) { var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = StudioTheme.Background }; Grid.SetColumn(splitter, column); columns.Children.Add(splitter); }
                DropTarget(loose, -1);
                search.TextChanged += (s, e) => Rebuild(); sources.SelectionChanged += (s, e) => { if (!reading) Rebuild(); };
                custom.Click += (s, e) => Select(selected); tyreMode.SelectionChanged += (s, e) => {
                    Select(selected);
                    owner.Dispatcher.BeginInvoke(new Action(() => { if (owner.tutorialSandbox) Select(selected); }));
                };
                LoadPanelLayout();
                owner.ObserveArea(Root, Refresh); Root.Unloaded += (s, e) => { SavePanelLayout(); radiusPreviewDelay.Stop(); generation++; selectionVersion++; foreach (var item in thumbnails) if (Object.Equals(item.Item1.Tag, "loading")) item.Item1.Tag = null; };
                Root.Loaded += (s, e) => owner.wheelPendingCommits.Add(CommitPendingPickers);
                Root.Unloaded += (s, e) => { owner.wheelPendingCommits.Remove(CommitPendingPickers); CommitPendingPickers(); };
                fields.IsEnabled = custom.IsEnabled = tyreMode.IsEnabled = false;
            }

            void AddColumn(Grid grid, int column, string title, StackPanel content)
            {
                var panel = new DockPanel(); Grid.SetColumn(panel, column); grid.Children.Add(panel);
                sections.Add(panel);
                var name = PanelHeader(title, panel); DockPanel.SetDock(name, Dock.Top); panel.Children.Add(name);
                var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Background = StudioTheme.Panel };
                panel.Children.Add(scroll); scroll.ScrollChanged += (s, e) => DrawVisible();
            }

            TextBlock PanelHeader(string title, FrameworkElement panel)
            {
                var header = new TextBlock { Text = title, Margin = new Thickness(4), Cursor = Cursors.SizeAll, ToolTip = Ui.Text("Перетащите заголовок, чтобы поменять области местами.", "Drag the header to swap panel positions.") };
                Point? start = null;
                header.PreviewMouseLeftButtonDown += (s, e) => start = e.GetPosition(header);
                header.PreviewMouseMove += (s, e) => { if (!start.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(header) - start.Value).Length < SystemParameters.MinimumHorizontalDragDistance) return; start = null; try { DragFeedback.Drag(header, new DataObject("Egorika.WheelPanel", panel), DragDropEffects.Move); } finally { DragFeedback.ClearAll(); } e.Handled = true; };
                header.AllowDrop = true;
                header.DragOver += (s, e) => { if (!e.Data.GetDataPresent("Egorika.WheelPanel")) return; e.Effects = DragDropEffects.Move; DragFeedback.Show(header, DropVisual.Link, Ui.Text("Поменять области местами: ", "Swap panels: ") + title); e.Handled = true; };
                header.DragLeave += (s, e) => DragFeedback.Hide(header);
                header.Drop += (s, e) => { var source = e.Data.GetData("Egorika.WheelPanel") as FrameworkElement; if (source != null) SwapPanels(source, panel); DragFeedback.ClearAll(); e.Handled = true; };
                return header;
            }

            internal void SwapPanels(FrameworkElement first, FrameworkElement second)
            {
                if (!sections.Contains(first) || !sections.Contains(second) || first == second) return;
                int a = Grid.GetColumn(first), b = Grid.GetColumn(second); var width = columns.ColumnDefinitions[a].Width;
                columns.ColumnDefinitions[a].Width = columns.ColumnDefinitions[b].Width; columns.ColumnDefinitions[b].Width = width;
                Grid.SetColumn(first, b); Grid.SetColumn(second, a); columns.UpdateLayout(); SavePanelLayout();
            }
            internal XElement CapturePanelLayout()
            { return new XElement("wheelEditorLayout", sections.Select((panel, index) => new XElement("panel", new XAttribute("id", index), new XAttribute("column", Grid.GetColumn(panel)), new XAttribute("width", Math.Max(0.1, columns.ColumnDefinitions[Grid.GetColumn(panel)].ActualWidth))))); }
            internal void RestorePanelLayout(XElement layout)
            {
                var panels = layout.Elements("panel").ToArray();
                if (panels.Length != 3 || panels.Select(node => (int)node.Attribute("id")).Distinct().Count() != 3 || panels.Select(node => (int)node.Attribute("column")).Distinct().Count() != 3) throw new InvalidDataException("Invalid wheel editor panel layout.");
                foreach (var node in panels) { int id = (int)node.Attribute("id"), column = (int)node.Attribute("column"); double width = (double)node.Attribute("width"); if (id < 0 || id > 2 || column < 0 || column > 4 || column % 2 != 0 || Double.IsNaN(width) || Double.IsInfinity(width) || width <= 0 || width > 10000) throw new InvalidDataException("Invalid wheel editor panel geometry."); }
                foreach (var node in panels) { int column = (int)node.Attribute("column"); Grid.SetColumn(sections[(int)node.Attribute("id")], column); columns.ColumnDefinitions[column].Width = new GridLength((double)node.Attribute("width"), GridUnitType.Star); }
            }
            void LoadPanelLayout()
            {
                if (owner.tutorialSandbox || Environment.GetCommandLineArgs().Contains("--check")) return;
                string path = StudioPaths.Setting("wheel-editor-layout.xml");
                try { if (File.Exists(path)) using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) RestorePanelLayout(XElement.Load(reader)); } catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
            }
            void SavePanelLayout()
            {
                if (owner.tutorialSandbox || Environment.GetCommandLineArgs().Contains("--check") || Root.ActualWidth <= 0) return;
                string path = StudioPaths.Setting("wheel-editor-layout.xml"), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { Directory.CreateDirectory(Path.GetDirectoryName(path)); CapturePanelLayout().Save(temporary); if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path); }
                catch (IOException ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); } catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }

            async void Refresh()
            {
                if (TutorialPanelExpired) return;
                if (reading) return;
                if (context == owner.wheelContextVersion && revision == owner.wheelCatalogRevision) { DrawVisible(); return; }
                reading = true; int expected = owner.wheelContextVersion;
                string readStage = "Read wheel catalog";
                try
                {
                    message.Text = Ui.Text("Читаю каталог колёс…", "Reading the wheel catalog…");
                    var loaded = await owner.LoadWheelLibrary(); readStage = "Read wheel display names"; var names = await owner.ReadWheelTitles(loaded);
                    if (TutorialPanelExpired || !Root.IsLoaded || expected != owner.wheelContextVersion) return;
                    if (selected != null) selected = loaded.FirstOrDefault(row => row.OriginKey == selected.OriginKey) ?? selected;
                    rows = loaded; owner.RememberWheelModels(rows); titles = names; context = expected; revision = owner.wheelCatalogRevision;
                    if (owner.tutorialSandbox && !owner.tutorialRestoring && selected == null) selected = rows.FirstOrDefault(row => row.CategoryIndex >= 0 && !String.IsNullOrEmpty(row.WheelVariation)) ?? rows.FirstOrDefault(row => row.CategoryIndex >= 0);
                    VariantChoices(selected == null ? "" : selected.WheelVariation ?? "");
                    sourceNames = rows.Select(row => row.SourceName ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    int oldSource = sources.SelectedIndex;
                    sources.ItemsSource = new[] { new WheelCategoryChoice(-1, Ui.Text("Все источники", "All sources")) }.Concat(sourceNames.Select((name, index) => new WheelCategoryChoice(index, Path.GetFileName(name.Replace('\\', Path.DirectorySeparatorChar))))).ToArray();
                    sources.SelectedIndex = Math.Max(0, Math.Min(oldSource, sourceNames.Length));
                    Rebuild(); message.Text = Ui.Text("Записей колёс: ", "Wheel records: ") + rows.Count(row => row.CategoryIndex >= 0) + " · " + Ui.Text("Моделей без записей meta: ", "Models without meta records: ") + PoolModels().Count() + ". " + Ui.Text("Перетащите карточку в категорию. Порядок записей влияет на индекс при экспорте.", "Drop a card into a category. Record order determines the exported index.");
                    if (selected != null) { var pending = owner.Dispatcher.BeginInvoke(new Action(() => { if (Root.IsLoaded) Select(selected); }), System.Windows.Threading.DispatcherPriority.Background); }
                }
                catch (Exception ex) { StudioDiagnostics.WheelImport("catalog", sourceNames, readStage, ex); message.Text = ex.Message; }
                finally
                {
                    reading = false;
                    tutorialWheelReadAttempted = Root.IsLoaded && expected == owner.wheelContextVersion;
                    if (!TutorialPanelExpired && !tutorialWheelReadAttempted && Root.IsLoaded) { var retry = owner.Dispatcher.BeginInvoke(new Action(() => { if (!TutorialPanelExpired && Root.IsLoaded) Refresh(); }), System.Windows.Threading.DispatcherPriority.Background); }
                    if (owner.tutorialSandbox && owner.TutorialActive && owner.tutorialCourse != null && owner.tutorialCourse.Steps[owner.tutorialIndex].Text.StartsWith("wheel", StringComparison.Ordinal)) owner.ShowTutorialStep();
                }
            }

            IEnumerable<WheelRow> VisibleRows()
            {
                int source = sources.SelectedValue is int ? (int)sources.SelectedValue : -1;
                return rows.Where(row => (source < 0 || source < sourceNames.Length && String.Equals(row.SourceName ?? "", sourceNames[source], StringComparison.OrdinalIgnoreCase)) &&
                    row.CategoryIndex >= 0 &&
                    ((row.WheelName ?? "") + " " + row.WheelVariation + " " + row.ModShopLabel + " " + Title(row) + " " + row.SourceName).IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
            }
            string Title(WheelRow row) { string name; return titles.TryGetValue(row.ModShopLabel ?? "", out name) ? name : String.IsNullOrEmpty(row.ModShopLabel) ? row.WheelName : row.ModShopLabel; }

            internal void Rebuild()
            {
                generation++; cardGeneration++; thumbnails.Clear(); loose.Children.Clear(); categories.Children.Clear();
                var visible = VisibleRows().ToArray();
                var left = Tiles(PoolModels()); loose.Children.Add(left); loose.MinHeight = 120;
                for (int i = 0; i < WheelCatalog.Categories.Length; i++)
                {
                    int category = i; var members = visible.Where(row => row.CategoryIndex == i).OrderBy(row => row.Order).ToArray();
                    bool open; var group = new Expander { Header = i + " · " + WheelCategoryLabel(i) + " · " + WheelCatalog.Categories[i] + " (" + members.Length + ")",
                        Tag = i, Style = CategoryStyle(),
                        Margin = new Thickness(2), IsExpanded = expanded.TryGetValue(i, out open) ? open : selected != null && selected.CategoryIndex == i || i == visible.Where(row => row.CategoryIndex >= 0).Select(row => row.CategoryIndex).DefaultIfEmpty(0).First() };
                    DropTarget(group, i); bool populated = false;
                    Action populate = () => { if (!populated) { populated = true; group.Content = Tiles(members); } DrawVisible(); };
                    group.Expanded += (s, e) => { expanded[category] = true; populate(); }; group.Collapsed += (s, e) => expanded[category] = false;
                    categories.Children.Add(group); if (group.IsExpanded) populate();
                }
                owner.Dispatcher.BeginInvoke(new Action(DrawVisible), System.Windows.Threading.DispatcherPriority.Background);
            }

            FrameworkElement Tiles(IEnumerable<WheelRow> values)
            {
                var entries = values.ToArray(); Panel cards = entries.Any(row => row.CategoryIndex >= 0) ? (Panel)new StackPanel() : new WrapPanel();
                int position = 0, token = cardGeneration;
                Action populate = null;
                populate = () =>
                {
                    if (token != cardGeneration) return;
                    int limit = Math.Min(entries.Length, position + 8);
                    while (position < limit) cards.Children.Add(WheelCard(entries[position++]));
                    if (position < entries.Length) owner.Dispatcher.BeginInvoke(populate, System.Windows.Threading.DispatcherPriority.Background);
                };
                populate(); return cards;
            }

            FrameworkElement WheelCard(WheelRow row)
            {
                    bool assigned = row.CategoryIndex >= 0;
                    var content = new StackPanel();
                    var pair = new StackPanel { Orientation = Orientation.Horizontal }; content.Children.Add(pair);
                    pair.Children.Add(WheelTile(row, false));
                    if (assigned)
                    {
                        var customSlot = new Grid(); customSlot.Children.Add(WheelTile(row, true));
                        if (!String.IsNullOrEmpty(row.WheelVariation))
                        {
                            var clear = AreaButton("×", Ui.Text("Убрать только заказную модель из этой строки", "Unlink only this record's custom model"), () => ReplaceModel(row, true, "", row));
                            MarkTutorialAnchor(clear, "practice-wheel-clear-" + row.WheelName);
                            clear.HorizontalAlignment = HorizontalAlignment.Right; clear.VerticalAlignment = VerticalAlignment.Top; clear.Background = StudioTheme.Header; customSlot.Children.Add(clear);
                        }
                        pair.Children.Add(customSlot);
                    }
                    content.Children.Add(new TextBlock { Text = (assigned ? "#" + row.Order + " · " : "") + Title(row), Margin = new Thickness(4, 1, 4, 3), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = Title(row) });
                    var frame = new Viewbox { Child = content, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
                    var card = new Border { Child = frame, Tag = row, Width = assigned ? 216 : 108, Padding = new Thickness(2), Margin = new Thickness(2), BorderThickness = new Thickness(0), ToolTip = row.SourceName };
                    card.SetBinding(FrameworkElement.MaxWidthProperty, new Binding("ActualWidth") { Source = assigned ? categories : loose });
                    card.AllowDrop = true;
                    card.DragOver += (s, e) =>
                    {
                        var moving = e.Data.GetData(typeof(WheelRow)) as WheelRow;
                        if (!assigned || moving == null || moving == row) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
                        bool after = e.GetPosition(card).Y > card.ActualHeight / 2;
                        var order = rows.Where(item => item.CategoryIndex == row.CategoryIndex && item != moving).OrderBy(item => item.Order).ToArray(); int index = Array.IndexOf(order, row) + (after ? 1 : 0);
                        DragFeedback.Show(card, after ? DropVisual.After : DropVisual.Before, InsertionLabel(Title(moving), index > 0 ? Title(order[index - 1]) : null, index < order.Length ? Title(order[index]) : null));
                        e.Effects = DragDropEffects.Move; e.Handled = true;
                    };
                    card.DragLeave += (s, e) => DragFeedback.Hide(card);
                    card.Drop += (s, e) => { var moving = e.Data.GetData(typeof(WheelRow)) as WheelRow; if (assigned && moving != null && moving != row) { moving = EnsureRecord(moving); PlaceWheelRecord(rows, moving, row, e.GetPosition(card).Y > card.ActualHeight / 2); selected = moving; Changed(); Rebuild(); Select(moving); } DragFeedback.ClearAll(); e.Handled = true; };
                    return card;
            }

            Button WheelTile(WheelRow row, bool variation)
            {
                string name = variation ? row.WheelVariation : row.WheelName;
                var image = new Image { Width = 86, Height = 74, Stretch = Stretch.Uniform, Source = StudioIcons.Image("wheel").Source, Opacity = String.IsNullOrEmpty(name) ? 0.2 : 1 };
                var content = new StackPanel(); content.Children.Add(image);
                if (variation && String.IsNullOrEmpty(name))
                {
                    content.Children.Clear(); content.Children.Add(new TextBlock { Text = "+", FontSize = 48, Height = 74, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Foreground = System.Windows.Media.Brushes.Gray });
                    content.Children.Add(new TextBlock { Text = "Add custom tyre", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = Ui.Text("Перетащите модель сюда или выберите её в поле wheelVariation.", "Drop any model here or choose it in wheelVariation.") });
                }
                if (row.CategoryIndex >= 0) content.Children.Add(new TextBlock { Text = variation ? Ui.Text("Заказная", "Custom tyre") : Ui.Text("Обычная", "Standard"), FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis });
                content.Children.Add(new TextBlock { Text = String.IsNullOrEmpty(name) ? Ui.Text("Не задана", "Not set") : name, FontSize = 10, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
                var button = new Button { Content = content, Width = 102, Padding = new Thickness(3), Margin = new Thickness(0), Tag = new CardSelection { Row = row, Variation = variation }, IsEnabled = row.CategoryIndex >= 0 || !String.IsNullOrEmpty(name),
                    Background = row == selected && variation == (custom.IsChecked == true) ? new SolidColorBrush(Color.FromRgb(49, 86, 118)) : Brushes.Transparent, ToolTip = name };
                button.Click += (s, e) => { custom.IsChecked = variation; Select(row); };
                if (row.CategoryIndex >= 0) AttachModelDrop(button, variation, () => row, true);
                Point? start = null;
                button.PreviewMouseLeftButtonDown += (s, e) => start = e.GetPosition(button);
                button.PreviewMouseMove += (s, e) =>
                {
                    if (!start.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(button) - start.Value).Length < SystemParameters.MinimumHorizontalDragDistance) return;
                    start = null; var data = new DataObject(typeof(WheelRow), row); data.SetData("Egorika.WheelAsset", name);
                    try { DragFeedback.Drag(button, data, DragDropEffects.Move | DragDropEffects.Link); } finally { DragFeedback.ClearAll(); } e.Handled = true;
                };
                if (!String.IsNullOrEmpty(name)) { thumbnails.Add(Tuple.Create(image, row, name)); image.Loaded += (s, e) => DrawVisible(); }
                return button;
            }

            void DropTarget(FrameworkElement target, int category)
            {
                target.AllowDrop = true;
                target.DragOver += (s, e) => { bool valid = e.Data.GetDataPresent(typeof(WheelRow)); e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None; if (valid) DragFeedback.Show(target, DropVisual.Link, category < 0 ? Ui.Text("Убрать из категории", "Unassign") : Ui.Text("В категорию ", "Assign to ") + WheelCategoryLabel(category)); e.Handled = true; };
                target.DragLeave += (s, e) => DragFeedback.Hide(target);
                target.Drop += (s, e) => { Assign(e.Data.GetData(typeof(WheelRow)) as WheelRow, category); DragFeedback.ClearAll(); e.Handled = true; };
            }
            internal void Assign(WheelRow row, int category)
            {
                if (row == null || busy || owner.loading || category < 0 && !rows.Contains(row)) return;
                owner.RememberWheelModels(rows); if (category >= 0) row = EnsureRecord(row);
                MoveWheelRecord(rows, row, category); selected = row; expanded[category] = true; Changed(); Rebuild(); Select(row);
                if (owner.tutorialSandbox && tutorialRecord != null && String.Equals(tutorialRecord.WheelName, row.WheelName, StringComparison.OrdinalIgnoreCase)) tutorialRecord = row;
                owner.TutorialPerformed(category < 0 ? "wheelUnassign" : "wheelAssign", row.WheelName);
                if (category < 0 && owner.vehicle != null)
                    foreach (int axle in owner.wheelFits.Where(pair => pair.Value.Row.OriginKey == row.OriginKey).Select(pair => pair.Key).ToArray()) owner.RestoreStockWheels(axle);
            }
            void Move(int direction) { if (selected != null && !busy) { MoveWheelRecord(rows, selected, selected.CategoryIndex, direction); Changed(); Rebuild(); } }
            void VariantChoices(string query)
            {
                variantSync = true;
                try { PickerChoices(variantName, query); }
                finally { variantSync = false; }
            }
            static Style CategoryStyle()
            {
                return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Expander'>
                  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Expander'><DockPanel>
                  <ToggleButton DockPanel.Dock='Top' Foreground='{TemplateBinding Foreground}' IsChecked='{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}' HorizontalContentAlignment='Stretch'>
                    <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent' Padding='3,5'><DockPanel>
                      <TextBlock x:Name='Arrow' Text='▸' Margin='0,0,6,0' Foreground='#AAAAAA'/><ContentPresenter/>
                    </DockPanel></Border><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Arrow' Property='Text' Value='▾'/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
                    <ContentPresenter Content='{TemplateBinding Header}'/>
                  </ToggleButton><ContentPresenter x:Name='Body' ContentSource='Content' Visibility='Collapsed'/>
                  </DockPanel><ControlTemplate.Triggers><Trigger Property='IsExpanded' Value='True'><Setter TargetName='Body' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
            }
            void Changed()
            {
                owner.QueueEditHistory();
                foreach (var row in rows.Where(row => row.Imported || row.Signature != row.InitialSignature))
                { owner.wheelEdits.RemoveAll(item => item.OriginKey == row.OriginKey); owner.wheelEdits.Add(row); }
                owner.wheelCatalogRevision++; owner.wheelMetaRevision++; revision = owner.wheelCatalogRevision; owner.UpdateAreaCopies();
                owner.QueueWheelAutosave();
            }

            async void Select(WheelRow row)
            {
                if (TutorialPanelExpired) return;
                if (row == null || busy) return;
                if (row != selected) CommitPendingPickers();
                radiusPreviewDelay.Stop(); selected = row; owner.wheelEditorSelection = row; owner.wheelMetaRevision++; owner.UpdateAreaCopies();
                updatingSelection = true; try { fields.DataContext = row; } finally { updatingSelection = false; }
                fields.IsEnabled = rows.Contains(row) && row.CategoryIndex >= 0; custom.IsEnabled = !String.IsNullOrEmpty(row.WheelVariation); tyreMode.IsEnabled = true;
                PickerChoices(normalName, row.WheelName);
                foreach (var button in VisualDescendants(Root).OfType<Button>().Where(button => button.Tag is CardSelection)) { var card = (CardSelection)button.Tag; button.Background = card.Row == row && card.Variation == (custom.IsChecked == true) ? new SolidColorBrush(Color.FromRgb(49, 86, 118)) : Brushes.Transparent; }
                VariantChoices(row.WheelVariation ?? "");
                if (!custom.IsEnabled) custom.IsChecked = false;
                var previewRow=PreviewRecord(row); string name = custom.IsChecked == true ? previewRow.WheelVariation : previewRow.WheelName; int token = ++selectionVersion;
                var state = tyreMode.SelectedValue is int ? (TyrePreviewState)(int)tyreMode.SelectedValue : TyrePreviewState.Inflated;
                double value; double? radius = state != TyrePreviewState.Inflated && Double.TryParse((previewRow.RimRadius ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? (double?)value : null;
                try
                {
                    wheelPreview.BeginSelection((row.OriginKey ?? row.SourceName ?? "") + "|" + row.WheelName);
                    var asset = await owner.ResolveWheelAsset(previewRow, name);
                    var prepared=await PreparePreview(asset,radius,state,token);if(prepared==null)return;var pieces=prepared.Pieces;
                    if (TutorialPanelExpired || selected != row || token != selectionVersion || context != owner.wheelContextVersion || !Root.IsLoaded) return;
                    if (state != TyrePreviewState.Inflated && !pieces.Any(piece => piece.SupportsTyreDeformation)) throw new InvalidDataException(Ui.Text("У модели нет поддерживаемого vehicle_tire. Предпросмотр прокола не применён.", "The model has no supported vehicle_tire material. Puncture preview was not applied."));
                    wheelPreview.SetPieces(pieces, name, prepared.Raster);
                    owner.TutorialPerformed("wheelMode", ((int)state).ToString(CultureInfo.InvariantCulture));
                    message.Text = Title(row) + " · " + name + (row.CategoryIndex >= 0 ? " · #" + row.Order : Ui.Text(" · модель без строки meta", " · model without a meta record")) + (state == TyrePreviewState.Inflated ? "" : Ui.Text(" · деформация vehicle_tire, покой на ровной земле", " · vehicle_tire deformation, stationary on level ground"));
                    if (prepared.Missing.Length > 0) message.Text += Ui.Text(" · не найдены текстуры: ", " · missing textures: ") + String.Join(", ", prepared.Missing);
                    message.ToolTip = message.Text;
                    if (state != TyrePreviewState.Inflated && pieces.Any(piece => !piece.SupportsTyreDeformation)) message.Text += Ui.Text(" · часть материалов не поддерживает деформацию", " · some materials do not support deformation");
                    if (originalPreview.IsChecked != true && owner.vehicle != null && row.CategoryIndex >= 0)
                    {
                        bool bike = MotorcycleWheels(owner.vehicle, owner.CurrentWheelInfo()); int axle = bike ? row.Rear ? 2 : 1 : owner.wheelAxle;
                        var axes=axle==0?new[]{1,2}:new[]{axle}; bool fitted=axes.All(key=>{WheelFit fit;return owner.wheelFits.TryGetValue(key,out fit)&&fit.Row.OriginKey==row.OriginKey&&fit.Variation==(custom.IsChecked==true)&&fit.TyreState==state&&fit.PreviewRimRadius==radius;});
                        if (WheelCompatible(row, bike, axle == 0 ? 1 : axle) && (!fitted || lastAppliedPreview!=prepared.Key+"|"+axle)) { await owner.PreviewWheel(row, axle, custom.IsChecked == true, radius, () => token == selectionVersion && selected == row && Root.IsLoaded, state);if(token==selectionVersion)lastAppliedPreview=prepared.Key+"|"+axle; }
                    }
                }
                catch (Exception ex) { message.Text = ex.Message; }
            }

            internal async Task CheckTyrePreviewInput()
            {
                if (selected == null) throw new InvalidDataException("No wheel is selected for the tyre UI check.");
                custom.IsChecked = false; selected.RimRadius = "0.398";
                int before = wheelPreview.Revision;
                tyreMode.SelectedValue = 1;
                for (int wait = 0; wait < 160 && wheelPreview.Revision == before; wait++) await Task.Delay(25);
                int punctured = wheelPreview.Revision; if (punctured == before) throw new InvalidDataException("Punctured mode did not render from the wheel editor.");
                var radius = fields.Children.OfType<DockPanel>().SelectMany(panel => panel.Children.OfType<TextBox>()).Single(box => box.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == "RimRadius");
                radius.Text = "0.28";
                for (int wait = 0; wait < 160 && wheelPreview.Revision == punctured; wait++) await Task.Delay(25);
                if (wheelPreview.Revision == punctured || selected.RimRadius != "0.28") throw new InvalidDataException("Editing rimRadius did not update the tyre preview without losing focus.");
                int smaller = wheelPreview.Revision;
                tyreMode.SelectedValue = 2;
                for (int wait = 0; wait < 160 && wheelPreview.Revision == smaller; wait++) await Task.Delay(25);
                if (wheelPreview.Revision == smaller) throw new InvalidDataException("On-rim mode did not render from the editor.");
                int onRim = wheelPreview.Revision;
                tyreMode.SelectedValue = 0;
                for (int wait = 0; wait < 160 && wheelPreview.Revision == onRim; wait++) await Task.Delay(25);
                var camera = (System.Windows.Media.Media3D.PerspectiveCamera)wheelPreview.Camera; var position = camera.Position;
                wheelPreview.Orbit(30, 20); if (camera.Position == position) throw new InvalidDataException("Wheel 3D preview cannot orbit.");
                position = camera.Position; wheelPreview.Zoom(120); if (camera.Position == position) throw new InvalidDataException("Wheel 3D preview cannot zoom.");
                position = camera.Position; wheelPreview.Pan(20, 10, 400); if (camera.Position == position) throw new InvalidDataException("Wheel 3D preview cannot pan.");
                wheelPreview.Reset();
            }

            internal void CheckPanelMovement()
            {
                var original = CapturePanelLayout(); int a = Grid.GetColumn(sections[0]), b = Grid.GetColumn(sections[1]);
                SwapPanels(sections[0], sections[1]);
                if (Grid.GetColumn(sections[0]) != b || Grid.GetColumn(sections[1]) != a) throw new InvalidDataException("Wheel editor panels cannot be swapped.");
                var saved = CapturePanelLayout(); RestorePanelLayout(original); RestorePanelLayout(saved);
                if (Grid.GetColumn(sections[0]) != b) throw new InvalidDataException("Wheel editor panel order was not restored.");
                RestorePanelLayout(original);
            }

            async void DrawVisible()
            {
                if (drawing || !Root.IsLoaded) return;
                drawing = true; int token = generation;
                try
                {
                    foreach (var pair in thumbnails.OrderBy(pair => pair.Item2 == selected ? 0 : 1).ThenBy(pair => pair.Item2.Order).ToArray())
                    {
                        if (token != generation || !Root.IsLoaded) break;
                        var image = pair.Item1; if (image.Tag != null || !ThumbnailVisible(image)) continue;
                        image.Tag = "loading";
                        try
                        {
                            string path = owner.WheelThumbnailPath(pair.Item2, pair.Item3); var bitmap = await Task.Run(() => ReadWheelThumbnail(path));
                            if (bitmap == null)
                            {
                                var asset = await owner.ResolveWheelAsset(pair.Item2, pair.Item3); var builder = new Vehicle(owner.gameTextures ?? owner.wheelSharedTextures);
                                var pieces = await Task.Run(() => builder.WheelThumbnailPieces(asset.File, asset.Textures));
                                if (token != generation || !Root.IsLoaded) break;
                                bitmap = await Task.Run(() => { var result = DrawWheelThumbnail(pieces); if (result != null) SaveWheelThumbnail(path, result); return result; });
                            }
                            if (token != generation || !Root.IsLoaded) break;
                            image.Source = bitmap ?? image.Source;
                            image.Tag = true;
                        }
                        catch (Exception ex) { image.ToolTip = ex.Message; image.Tag = true; }
                        await owner.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                finally { drawing = false; if (Root.IsLoaded && (token != generation || thumbnails.Any(item => item.Item1.Tag == null && ThumbnailVisible(item.Item1)))) { var pending = owner.Dispatcher.BeginInvoke(new Action(DrawVisible), System.Windows.Threading.DispatcherPriority.Background); } }
            }
            static bool ThumbnailVisible(Image image)
            {
                if (!image.IsVisible || image.ActualHeight <= 0) return false;
                var scroll = AncestorScroll(image); if (scroll == null || scroll.ActualHeight <= 0) return false;
                Point point = image.TranslatePoint(new Point(), scroll);
                return point.Y + image.ActualHeight >= 0 && point.Y <= scroll.ActualHeight;
            }
            static ScrollViewer AncestorScroll(DependencyObject child)
            { for (var current = VisualTreeHelper.GetParent(child); current != null; current = VisualTreeHelper.GetParent(current)) { var scroll = current as ScrollViewer; if (scroll != null) return scroll; } return null; }

            void Menu(Button target, bool export)
            {
                var menu = StudioTheme.PopupMenu(target);
                if (export)
                {
                    AddMenu(menu, Ui.Text("Все распределённые колёса…", "All assigned wheels…"), () => Export(false));
                    AddMenu(menu, Ui.Text("Исходный carcols выбранного колеса…", "Selected wheel's source carcols…"), () => Export(true));
                }
                else
                {
                    foreach (string kind in new[] { "models", "meta", "rpf", "folder", "game" })
                    {
                        string k = kind;
                        string text = kind == "models" ? "YDR / YFT…" : kind == "meta" ? "carcols.meta…" : kind == "rpf" ? "RPF…" : kind == "folder" ? Ui.Text("Папка FiveM / пака…", "FiveM / pack folder…") : Ui.Text("Колёса установленной игры", "Installed-game wheels");
                        AddMenu(menu, text, () => Import(k));
                    }
                }
                target.ContextMenu = menu; menu.IsOpen = true;
            }

            async void Import(string kind)
            {
                if (busy || owner.loading) return; busy = true; owner.loading = true;
                string[] paths = new string[0]; string stage = "Choose wheel source";
                try
                {
                    var added = new List<WheelRow>();
                    if (kind == "game")
                    {
                        string setting = StudioPaths.Setting("gta-folder.txt"); string path = File.Exists(setting) ? File.ReadAllText(setting).Trim() : null;
                        paths = new[] { path }; stage = "Connect installed game archives";
                        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(Ui.Text("Задайте путь GTA V в настройках.", "Set the GTA V folder in Settings."));
                        owner.gameTextures = owner.gameTextures ?? await owner.LoadGameArchives(path);
                    }
                    else if (kind == "folder")
                    {
                        using (var picker = new System.Windows.Forms.FolderBrowserDialog())
                        { if (picker.ShowDialog() != System.Windows.Forms.DialogResult.OK) return; paths = new[] { picker.SelectedPath }; stage = "Read wheel pack folder"; added = await Task.Run(() => WheelCatalog.FromFolder(picker.SelectedPath)); }
                    }
                    else
                    {
                        var picker = new OpenFileDialog { Multiselect = kind == "models", Filter = kind == "rpf" ? "RPF|*.rpf" : kind == "meta" ? "carcols|*.meta;*.xml" : "YDR / YFT|*.ydr;*.yft" };
                        if (picker.ShowDialog(Window.GetWindow(Root) ?? owner) != true) return;
                        paths = picker.FileNames; stage = "Read wheel definitions and models";
                        if (kind == "models") added.AddRange(picker.FileNames.Select(LooseWheel));
                        else if (kind == "rpf") { var archive = await Task.Run(() => GameTextures.OpenRpf(picker.FileName)); added.AddRange(await Task.Run(() => archive.ReadWheels(true))); owner.extraWheelArchives.Add(archive); }
                        else { XDocument doc; using (var reader = XmlReader.Create(picker.FileName, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) doc = XDocument.Load(reader); owner.wheelDocuments[picker.FileName] = doc; added.AddRange(WheelCatalog.Read(doc, picker.FileName)); foreach (var row in added) row.Folder = WheelCatalog.ResourceFolder(picker.FileName); }
                    }
                    if (kind != "game" && added.Count == 0) throw new InvalidDataException(Ui.Text("В источнике не найдены модели колёс.", "No wheel models were found in this source."));
                    stage = "Apply imported wheel records";
                    owner.wheelTextureFolders.Clear();
                    foreach (var row in added) { row.Imported = true; var copy = row.Copy(); owner.wheelEdits.RemoveAll(previous => previous.OriginKey == copy.OriginKey); owner.wheelEdits.Add(copy); }
                    owner.wheelLibrary = null; owner.wheelLibraryLoading = null; owner.wheelCatalogRevision++; revision = -1; Refresh();
                    owner.QueueWheelAutosave();
                    stage = "Refresh fitted wheel sources";
                    await owner.RefreshFittedWheelSources();
                }
                catch (Exception ex) { StudioDiagnostics.WheelImport(kind, paths, stage, ex); message.Text = ex.Message; }
                finally { busy = false; owner.loading = false; }
            }

            void Export(bool source)
            {
                CommitPendingPickers();
                try
                {
                    XDocument document;
                    if (source)
                    {
                        if (selected == null) return;
                        document = owner.WheelPackDocument(selected, false);
                    }
                    else document = WheelCatalog.Export(rows.Where(row => row.CategoryIndex >= 0));
                    var picker = new SaveFileDialog { FileName = "wheels_carcols.meta", Filter = "carcols|*.meta" };
                    if (picker.ShowDialog(Window.GetWindow(Root) ?? owner) != true) return;
                    string temporary = picker.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try { using (var output = File.Create(temporary)) TuningEditor.WriteCarcols(document, output); if (File.Exists(picker.FileName)) File.Replace(temporary, picker.FileName, null); else File.Move(temporary, picker.FileName); }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                    message.Text = Ui.Text("Экспортировано: ", "Exported: ") + picker.FileName;
                }
                catch (Exception ex) { message.Text = ex.Message; }
            }
        }

        static void CheckWheelPackCards(Viewer view, Vehicle model, List<string> lines)
        {
            var source = XDocument.Parse("<CVehicleModelInfoVarGlobal><Kits><Item>keep</Item></Kits><Wheels><Item><Item><wheelName>z_rim</wheelName><wheelVariation>custom_wall</wheelVariation><modShopLabel>RIM_Z</modShopLabel><rimRadius value='0.398'/><rear value='false'/><future value='42'/></Item><Item><wheelName>a_rim</wheelName><wheelVariation/><modShopLabel>RIM_A</modShopLabel><rimRadius value='0.3485'/><rear value='false'/></Item></Item></Wheels></CVehicleModelInfoVarGlobal>");
            var ordered = WheelCatalog.Read(source, "source").Select(row => row.Copy()).ToList();
            if (WheelCatalog.Read(WheelCatalog.Export(ordered.AsEnumerable().Reverse()), "out").First().WheelName != "z_rim") throw new InvalidDataException("Export sorted wheel indices by model name instead of source order.");
            MoveWheelRecord(ordered, ordered[1], 0, -1);
            if (WheelCatalog.Read(WheelCatalog.Export(ordered), "out").First().WheelName != "a_rim") throw new InvalidDataException("Wheel record reordering was not exported.");
            MoveWheelRecord(ordered, ordered[1], 6);
            if (WheelCatalog.Read(WheelCatalog.UpdateSource(source, "source", ordered), "out").Single(row => row.CategoryIndex == 6).WheelName != "a_rim") throw new InvalidDataException("Wheel category movement did not preserve category positions.");
            foreach (var row in ordered) row.CategoryIndex = -1;
            var removed = WheelCatalog.UpdateSource(source, "source", ordered);
            if (WheelCatalog.Read(removed, "out").Any() || !XNode.DeepEquals(removed.Root.Element("Kits"), source.Root.Element("Kits"))) throw new InvalidDataException("Unassigning the final wheel changed unrelated data or left it in the source file.");
            var placement = WheelCatalog.Read(source, "source").Select(row => row.Copy()).ToList();
            PlaceWheelRecord(placement, placement[1], placement[0], false);
            if (WheelCatalog.Read(WheelCatalog.Export(placement), "out").First().WheelName != "a_rim") throw new InvalidDataException("Dropping a wheel before a card did not change exported order.");
            PlaceWheelRecord(placement, placement[1], placement[0], true);
            if (WheelCatalog.Read(WheelCatalog.Export(placement), "out").Last().WheelName != "a_rim") throw new InvalidDataException("Dropping a wheel after a card did not change exported order.");
            string assetFolder = Environment.GetEnvironmentVariable("SENTINEL_CHECK_WHEEL_ASSETS");
            string asset = Directory.Exists(assetFolder) ? Directory.GetFiles(assetFolder, "wheel2_spt_01.ydr").FirstOrDefault() : null;
            var saved = view.wheelLibrary; var savedEdits = view.wheelEdits.ToArray();
            var savedPool = view.wheelModelPool.ToArray(); var savedSlots = view.wheelSlotOrigins.ToArray(); view.wheelModelPool.Clear(); view.wheelSlotOrigins.Clear();
            var savedVehicle = view.vehicle;
            var cards = new[] { "z_rim", "a_rim", "loose_rim", "custom_wall" }.Select((name, index) => new WheelRow { CategoryIndex = index < 2 ? 0 : -1, WheelName = name, WheelVariation = index == 0 ? "custom_wall" : "", ModShopLabel = "TEST_" + name, RimRadius = "0.398", Order = index, SourceName = name + ".ydr", OriginKey = "test|" + index }).ToList();
            foreach (var row in cards) row.InitialSignature = row.Signature;
            var cachedKeys = new List<string>();
            if (asset != null) foreach (var row in cards)
            { string key = WheelPreviewKey(row, row.WheelName); view.wheelPreviewAssets[key] = asset; cachedKeys.Add(key); }
            if (asset != null) { string key = WheelPreviewKey(cards[0], "custom_wall"), variant = Path.Combine(assetFolder, "wheel2_spt_01w.ydr"); view.wheelPreviewAssets[key] = File.Exists(variant) ? variant : asset; cachedKeys.Add(key); }
            view.wheelLibrary = cards; view.vehicle = null;
            var panel = new WheelPackPanel(view); panel.Root.Resources.MergedDictionaries.Add(view.Resources);
            var host = new Window { Content = panel.Root, Width = 1250, Height = 800, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                CompleteProjectCheck(async () => { host.Show(); await Task.Delay(150); });
                if (VisualDescendants(panel.Root).OfType<Expander>().Count() != 13 || VisualDescendants(panel.Root).OfType<Border>().Count(card => card.Tag is WheelRow) != 3 || !VisualDescendants(panel.Root).OfType<WheelPreviewViewport>().Any()) throw new InvalidDataException("Wheel editor did not create its side galleries and central 3D preview.");
                panel.CheckPanelMovement();
                CompleteProjectCheck(async () => { panel.Assign(cards[2], 3); await Task.Delay(40); });
                if (cards[2].CategoryIndex != 3 || !view.CaptureWheelSettings().Elements("row").Any(row => (int?)row.Attribute("category") == 3 && row.Element("Item").Element("wheelName").Value == "loose_rim")) throw new InvalidDataException("Assigning a wheel card was not saved in the project.");
                CompleteProjectCheck(async () => { panel.Assign(cards[2], -1); await Task.Delay(40); });
                CompleteProjectCheck(() => panel.CheckPairEditing());
                CompleteProjectCheck(async () => { panel.Assign(cards[2], 3); await Task.Delay(40); });
                lines.Add("Wheel pairs: one row per meta record, independent normal/custom replacement, shared custom models, non-mutating search, commit on focus loss, isolated unlink/delete and reusable project assets passed.");
                foreach (int width in new[] { 1250, 850 })
                { host.Width = width; CompleteProjectCheck(async () => { await Task.Delay(30); }); if (panel.Root.ActualWidth > host.ActualWidth || panel.Root.ActualWidth < 400) throw new InvalidDataException("Wheel editor does not resize within its area."); }
                if (asset != null)
                {
                    CompleteProjectCheck(async () => { for (int wait = 0; wait < 120 && VisualDescendants(panel.Root).OfType<Image>().Count(image => image.Source is BitmapSource) < 4; wait++) await Task.Delay(40); });
                    if (VisualDescendants(panel.Root).OfType<Image>().Count(image => image.Source is BitmapSource) < 4) throw new InvalidDataException("Standard and custom tyre images were not displayed together: " + String.Join(" | ", VisualDescendants(panel.Root).OfType<Image>().Select(image => (image.Source is BitmapSource ? "OK " : "MISSING ") + image.ToolTip)));
                    CompleteProjectCheck(() => panel.CheckTyrePreviewInput());
                    lines.Add("Tyre UI: punctured/on-rim/inflated selection and live rimRadius edits update the real wheel preview without a focus change.");
                }
                host.Content = null;
                if (Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE") != "1") RenderWorkflowPanel(panel.Root, view, "workflow-wheel-editor.png", 1250, 760);
            }
            finally { host.Close(); view.wheelLibrary = saved; view.vehicle = savedVehicle; view.wheelEdits.Clear(); view.wheelEdits.AddRange(savedEdits); foreach (string key in cachedKeys) view.wheelPreviewAssets.Remove(key); view.wheelModelPool.Clear(); foreach (var pair in savedPool) view.wheelModelPool[pair.Key] = pair.Value; view.wheelSlotOrigins.Clear(); foreach (var pair in savedSlots) view.wheelSlotOrigins[pair.Key] = pair.Value; }
            if (asset != null)
            {
                var dictionaries = Directory.GetFiles(assetFolder, "*.ytd");
                CheckTyreDeformation(model, asset, dictionaries, lines);
            }
            lines.Add("Wheel pack editor: two card areas, 13 drop categories, custom-tyre links excluded from the loose pool, assignment/unassignment, exported order, empty-source export and project persistence passed.");
        }
    }
}
