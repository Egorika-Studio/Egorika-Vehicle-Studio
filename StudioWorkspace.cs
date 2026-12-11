using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {

        readonly TextBox xmlPreview = new TextBox { IsReadOnly = true, IsInactiveSelectionHighlightEnabled = true, FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        readonly ContentControl editorSlot = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        readonly ComboBox renderMode = new ComboBox { Width = 110, SelectedIndex = 3 };
        readonly OrthographicCamera orthographic = new OrthographicCamera { NearPlaneDistance = 0.12, FarPlaneDistance = 260 };
        readonly CheckBox panMode = new CheckBox { Content = "✋", ToolTip = Ui.Text("Панорамирование", "Pan") };
        readonly CheckBox projection = new CheckBox { Content = "▱", ToolTip = Ui.Text("Ортографическая проекция", "Orthographic projection") };
        readonly ToggleButton xray = new ToggleButton();
        readonly CheckBox showFloorGrid = new CheckBox { Content = Ui.Text("Сетка пола", "Floor grid"), IsChecked = true };
        readonly CheckBox showSceneAxes = new CheckBox { Content = Ui.Text("Оси X / Y / Z", "X / Y / Z axes"), IsChecked = true };
        readonly CheckBox showViewportInfo = new CheckBox { Content = Ui.Text("Информация о модели", "Model info") };
        readonly CheckBox showStatistics = new CheckBox { Content = Ui.Text("Статистика", "Statistics") };
        readonly CheckBox showOrigin = new CheckBox { Content = Ui.Text("Начало координат", "Origin") };
        readonly CheckBox showHoverOutline = new CheckBox { Content = Ui.Text("Контур тюнинга", "Tuning outline"), IsChecked = true };
        readonly CheckBox showSky = new CheckBox { Content = Ui.Text("Небо сцены", "Scene sky") };
        readonly CheckBox[] visibleAxes = { new CheckBox { Content = "X", IsChecked = true },
            new CheckBox { Content = "Y", IsChecked = true }, new CheckBox { Content = "Z", IsChecked = false } };
        readonly Slider gridScale = new Slider { Minimum = 0.25, Maximum = 4, Value = 1, Width = 110,
            TickFrequency = 0.25, IsSnapToTickEnabled = true };
        readonly Slider gridExtent = new Slider { Minimum = 2, Maximum = 20, Value = 8, Width = 110,
            TickFrequency = 1, IsSnapToTickEnabled = true };
        static readonly Brush ViewportBackground = new SolidColorBrush(Color.FromRgb(43, 43, 43));
        readonly TextBlock viewportInfo = new TextBlock { Foreground = Brushes.WhiteSmoke, Background = StudioTheme.Background,
            Padding = new Thickness(6, 3, 6, 3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        readonly Model3DGroup viewportGuides = new Model3DGroup();
        Action updateAxisGizmo;
        bool middleDrag, isolationTreeIsTuning;
        Vector3D orbitPan;
        readonly Dictionary<MeshGeometry3D, GeometryModel3D> wireMeshes = new Dictionary<MeshGeometry3D, GeometryModel3D>();
        readonly List<WorkspacePane> panes = new List<WorkspacePane>();
        readonly List<Window> floatingPanes = new List<Window>();
        sealed class ViewportToolFlyout
        {
            internal Button Button;
            internal Func<Popup> Popup;
            internal Action Close;
        }
        readonly List<ViewportToolFlyout> viewportToolFlyouts = new List<ViewportToolFlyout>();

        void RegisterViewportTool(Button button, Func<Popup> popup, Action close)
        {
            Action dismiss = () =>
            {
                var current = popup();
                if (current != null && current.IsOpen && current.Child != null)
                    foreach (var combo in VisualDescendants(current.Child).OfType<ComboBox>().ToArray()) combo.IsDropDownOpen = false;
                close();
            };
            viewportToolFlyouts.Add(new ViewportToolFlyout { Button = button, Popup = popup, Close = dismiss });
            // Keep the leave delay for crossing into a panel, but never for switching tools.
            button.MouseEnter += (s, e) => CloseOtherViewportTools(button);
            button.Unloaded += (s, e) => dismiss();
            button.IsVisibleChanged += (s, e) => { if (!button.IsVisible) dismiss(); };
        }

        void CloseOtherViewportTools(Button target)
        {
            foreach (var tool in viewportToolFlyouts) if (!ReferenceEquals(tool.Button, target)) tool.Close();
        }
        Grid workspace;
        Material wireMaterial;
        readonly Material solidMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(159, 163, 171)));

        bool xmlRefreshPending;
        void RefreshCarcolsPreview()
        {
            QueueEditHistory();
            if (xmlRefreshPending) return;
            xmlRefreshPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                xmlRefreshPending = false;
                xmlPreview.Text = tuningEditor == null ? "" : tuningEditor.PreviewXml();
                SelectTuningXml();
                UpdateAreaCopies();
            }), DispatcherPriority.Background);
        }

        void FindXml(string query, bool next)
        {
            if (String.IsNullOrWhiteSpace(query)) return;
            string xml = xmlPreview.Text;
            int start = next ? Math.Min(xml.Length, xmlPreview.SelectionStart + xmlPreview.SelectionLength) : 0;
            int index = xml.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0 && start > 0) index = xml.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return;
            SelectXmlRange(xmlPreview, index, query.Length);
        }

        void AddStudioMenu(DockPanel layout)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            var menu = new Menu { Background = StudioTheme.Background, Margin = new Thickness(2, 1, 3, 1), VerticalAlignment = VerticalAlignment.Center };
            menu.Resources[typeof(MenuItem)] = StudioTheme.MainMenuItemStyle();
            var separatorStyle = StudioTheme.MainMenuSeparatorStyle();
            var header = new DockPanel { Background = StudioTheme.Background, Height = 29, LastChildFill = true };
            var releaseStatus = new StackPanel { Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center };
            releaseStatus.Children.Add(updateNotice);
            updateNotice.Click += (s, e) => CheckForStudioUpdate();
            DockPanel.SetDock(releaseStatus, Dock.Right);
            header.Children.Add(releaseStatus);
            var brand = new Image { Source = Icon, Width = 19, Height = 19, Margin = new Thickness(7, 0, 4, 0), ToolTip = AppName };
            DockPanel.SetDock(brand, Dock.Left); header.Children.Add(brand);
            DockPanel.SetDock(menu, Dock.Left);
            header.Children.Add(menu);
            var tabs = CreateWorkspaceTabs(); DockPanel.SetDock(tabs, Dock.Left); header.Children.Add(tabs);
            header.SizeChanged += (s, e) => tabs.MaxWidth = Math.Max(70, e.NewSize.Width - menu.ActualWidth - releaseStatus.ActualWidth - 90);
            var documentTitle = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(145, 145, 145)), FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 12, 0) };
            documentTitle.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title") { Source = this });
            header.Children.Add(documentTitle);
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
            var file = AddMenu(menu, Ui.Text("Файл", "File"));
            tutorialAnchors["file"] = file;
            AddMenu(file, Ui.Text("Новый проект…", "New project…"), NewProject);
            AddMenu(file, Ui.Text("Открыть проект…", "Open project…"), PickProject);
            AddMenu(file, Ui.Text("Сохранить проект", "Save project"), () => SaveProject(false));
            AddMenu(file, Ui.Text("Сохранить как…", "Save project as…"), () => SaveProject(true));
            var reloadSource = AddMenu(file, Ui.Text("Загрузить оригинал из источника…", "Reload original from source…"), ReloadSourceVehicle);
            file.SubmenuOpened += (s, e) => reloadSource.IsEnabled = sourceScope != null && !loading && !switchingSource;
            file.Items.Add(new Separator { Style = separatorStyle });
            AddMenu(file, Ui.Text("Новый carcols…", "New carcols…"), () => { if (ReadyEditor()) tuningEditor.NewKit(); });
            AddMenu(file, Ui.Text("Новый со statMods…", "New with statMods…"), () => { if (ReadyEditor()) tuningEditor.NewFromExample(); });
            AddEditMenu(menu);
            var import = AddMenu(menu, Ui.Text("Импорт", "Import"));
            tutorialAnchors["import"] = import;
            AddMenu(import, Ui.Text("Модель YFT…", "Vehicle YFT…"), Open);
            AddMenu(import, Ui.Text("Модель из GTA V…", "Model from GTA V…"), OpenGameVehicle);
            AddMenu(import, Ui.Text("Данные meta из GTA V…", "Metadata from GTA V…"), () => OpenGameMetadata());
            AddMenu(import, Ui.Text("Открыть RPF…", "Open RPF…"), OpenRpfVehicle);
            AddMenu(import, Ui.Text("Папка FiveM…", "FiveM folder…"), OpenPackage);
            AddMenu(import, Ui.Text("Тюнинг YFT…", "Tuning YFT…"), () => { if (ReadyEditor()) tuningEditor.Import(); });
            AddMenu(import, Ui.Text("Готовый carcols…", "Existing carcols…"), () => { if (ReadyEditor()) tuningEditor.OpenCarcols(); });
            var export = AddMenu(menu, Ui.Text("Экспорт", "Export"));
            tutorialAnchors["export"] = export;
            AddMenu(export, Ui.Text("Параметры комплекта…", "Kit settings…"), () => { if (ReadyEditor()) tuningEditor.EditKitSettings(); });
            export.Items.Add(new Separator { Style = separatorStyle });
            AddMenu(export, Ui.Text("Только текущая модель…", "Current vehicle only…"), () => { if (ReadyEditor() && CommitMetadataEdits()) { EnsureVehicleMetadata(); tuningEditor.Export(true); } });
            AddMenu(export, Ui.Text("Весь файл…", "Entire file…"), () => { if (ReadyEditor() && CommitMetadataEdits()) { EnsureVehicleMetadata(); tuningEditor.Export(false); } });
            AddMenu(import, "Carvariations…", () => ImportMetadata());
            AddMenu(export, Ui.Text("Carvariations текущей модели…", "Current carvariations…"), () => ExportMetadata(false));
            AddMenu(export, Ui.Text("Сравнить изменения meta…", "Compare metadata changes…"), ShowMetadataChanges);
            var settings = AddMenu(menu, Ui.Text("Настройки", "Settings"));
            tutorialAnchors["settings"] = settings;
            if (StudioChannel.IsBeta) AddMenu(settings, Ui.Text("Доступ к бета-обновлениям…", "Beta update access…"), ConfigureBetaAccess);
            AddMenu(settings, Ui.Text("Проверить конфликты meta…", "Check metadata conflicts…"), ShowMetadataConflicts);
            AddMenu(settings, Ui.Text("Материалы и текстуры…", "Materials and textures…"), ShowMaterialDiagnostics);
            AddMenu(file, Ui.Text("Пак автомобилей…", "Vehicle pack…"), ShowVehiclePackEditor);
            AddMenu(settings, Ui.Text("Путь GTA V…", "GTA V path…"), ConnectGame);
            AddMenu(settings, Ui.Text("Расширенные настройки carcols…", "Advanced carcols settings…"), OpenAdvancedTuning);
            var languageChoices = AddMenu(settings, Ui.Text("Язык", "Language"));
            foreach (var language in Ui.Languages)
            {
                var option = AddMenu(languageChoices, (Ui.Language == language.Key ? "✓ " : "") + language.Value,
                    () => Ui.ChangeLanguage(language.Key));
                option.IsEnabled = Ui.Language != language.Key;
            }
            var automaticUpdates = new MenuItem
            {
                Header = Ui.Text("Проверять обновления при запуске", "Check for updates on startup"),
                IsCheckable = true,
                IsChecked = StudioUpdate.AutomaticCheckEnabled
            };
            automaticUpdates.Click += (sender, args) =>
            {
                try { StudioUpdate.AutomaticCheckEnabled = automaticUpdates.IsChecked; }
                catch (Exception error)
                {
                    automaticUpdates.IsChecked = StudioUpdate.AutomaticCheckEnabled;
                    MessageBox.Show(this, error.Message, AppName);
                }
            };
            settings.Items.Add(automaticUpdates);
            AddMenu(settings, Ui.Text("Вернуть раскладку", "Reset layout"), ResetWorkspace);
            var help = AddMenu(menu, Ui.Text("Справка", "Help"));
            tutorialAnchors["help"] = help;
            AddMenu(help, TutorialText.Get("menu"), () => Dispatcher.BeginInvoke(new Action(ShowTutorialChooser)));
            AddMenu(help, TutorialText.Get("exampleAction"), () => LaunchTutorial(TutorialCourses[0]));
            AddMenu(help, TutorialText.Get("wheels.title"), () => LaunchProjectTutorial(TutorialCourses.Single(c => c.Id == "wheels")));
            AddMenu(help, TutorialText.Get("variations.title"), () => LaunchProjectTutorial(TutorialCourses.Single(c => c.Id == "variations")));
            AddMenu(help, Ui.Text("Проверить обновления…", "Check for updates…"), CheckForStudioUpdate);
            AddMenu(help, Ui.Text("Лицензия…", "License…"), ShowLicense);
            AddMenu(help, Ui.Text("Отчет об ошибке…", "Bug report…"), ShowSupportReport);
            AddMenu(help, Ui.Text("Восстановить файлы программы…", "Repair application files…"), RepairApplicationFiles);
            InputBindings.Add(new KeyBinding(new Shortcut(() => SaveProject(false)), Key.S, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(new Shortcut(PickProject), Key.O, ModifierKeys.Control));
        }

        [StructLayout(LayoutKind.Sequential)] struct NativePoint { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorBounds { internal int Size; internal NativeRect Monitor, Work; internal int Flags; }
        [StructLayout(LayoutKind.Sequential)] struct WindowLimits { internal NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorBounds bounds);

        IntPtr FitWindowToMonitor(IntPtr window, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (message != 0x24) return IntPtr.Zero; // WM_GETMINMAXINFO uses physical monitor pixels.
            var bounds = new MonitorBounds { Size = Marshal.SizeOf(typeof(MonitorBounds)) };
            if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref bounds)) return IntPtr.Zero;
            var limits = (WindowLimits)Marshal.PtrToStructure(lparam, typeof(WindowLimits));
            limits.MaxPosition.X = bounds.Work.Left - bounds.Monitor.Left;
            limits.MaxPosition.Y = bounds.Work.Top - bounds.Monitor.Top;
            limits.MaxSize.X = bounds.Work.Right - bounds.Work.Left;
            limits.MaxSize.Y = bounds.Work.Bottom - bounds.Work.Top;
            var source = System.Windows.Interop.HwndSource.FromHwnd(window);
            var scale = source == null || source.CompositionTarget == null ? Matrix.Identity : source.CompositionTarget.TransformToDevice;
            limits.MinTrackSize.X = (int)Math.Ceiling(MinWidth * scale.M11);
            limits.MinTrackSize.Y = (int)Math.Ceiling(MinHeight * scale.M22);
            Marshal.StructureToPtr(limits, lparam, false); handled = true; return IntPtr.Zero;
        }

        void ShowLicense()
        {
            string license;
            using (var reader = new StreamReader(typeof(Viewer).Assembly.GetManifestResourceStream("LICENSE")))
                license = reader.ReadToEnd();
            var dialog = new Window
            {
                Owner = this, Icon = Icon, Width = 740, Height = 560,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Title = Ui.Text("Лицензия Egorika Vehicle Studio", "Egorika Vehicle Studio License"),
                Content = new TextBox { Text = license, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12) }
            };
            StudioTheme.Apply(dialog);
            dialog.ShowDialog();
        }

        sealed class Shortcut : ICommand
        {
            readonly Action action;
            public Shortcut(Action action) { this.action = action; }
            public bool CanExecute(object value) { return true; }
            public void Execute(object value) { action(); }
            public event EventHandler CanExecuteChanged { add { } remove { } }
        }

        bool ReadyEditor()
        {
            if (vehicle == null || loading) return false;
            EnsureTuningEditor(null);
            return true;
        }

        void OpenAdvancedTuning()
        {
            if (!ReadyEditor()) return;
            Task connectArchives = null;
            var advancedEditor = tuningEditor;
            Func<Task> connect = () => connectArchives ?? (connectArchives = ConnectSavedArchives());
            tuningEditor.EditAdvancedSettings(async () =>
            {
                await connect();
                var source = gameTextures;
                return source == null ? null : await Task.Run(() => source.ReadCommonStatMods());
            }, async labels =>
            {
                await connect();
                var source = gameTextures;
                var language = Ui.Language;
                return source == null ? null : await Task.Run(() => source.ReadCategoryLabels(language, labels));
            }, CreateLabelGenerator, () => tuningEditor == advancedEditor && !loading && !applyingHistory && !projectSwitching);
        }

        static MenuItem AddMenu(ItemsControl parent, string text, Action action = null)
        {
            var item = new MenuItem { Header = text };
            if (action != null) item.Click += (sender, args) => action();
            parent.Items.Add(item);
            return item;
        }

        FrameworkElement CreateWorkspace(Border stage, Panel paint, FrameworkElement bones,
            CheckBox playback)
        {
            var viewportArea = new DockPanel { Background = StudioTheme.Panel };
            const double minimumToolbarWidth = 460;
            var header = new Grid { Width = minimumToolbarWidth };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var headerScroll = new ScrollViewer { Content = header, Tag = "AreaHeader", Margin = new Thickness(0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            headerScroll.SizeChanged += (s, e) => header.Width = Math.Max(minimumToolbarWidth, e.NewSize.Width);
            DockPanel.SetDock(headerScroll, Dock.Top);
            viewportArea.Children.Add(headerScroll);
            var modes = new[] { Ui.Text("Каркас", "Wireframe"), Ui.Text("Сплошной", "Solid"),
                Ui.Text("Материалы", "Material"), Ui.Text("Рендер", "Rendered") };
            var shading = new StackPanel { Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };
            AddOverlayControls(shading);
            var shadingButtons = new Button[modes.Length];
            for (int i = 0; i < modes.Length; i++)
            {
                int mode = i;
                shadingButtons[i] = HeaderIcon(ShadingGlyph(mode), modes[mode], () => renderMode.SelectedIndex = mode);
                MarkTutorialAnchor(shadingButtons[i], "shade" + i);
                shading.Children.Add(shadingButtons[i]);
            }
            renderMode.ItemsSource = modes;
            renderMode.SelectedIndex = 3;
            Action updateModes = () =>
            {
                for (int i = 0; i < shadingButtons.Length; i++)
                    if (i == renderMode.SelectedIndex) shadingButtons[i].Background =
                        new SolidColorBrush(Color.FromRgb(56, 100, 153));
                    else shadingButtons[i].ClearValue(Control.BackgroundProperty);
            };
            renderMode.SelectionChanged += (s, e) => { updateModes(); UpdateLighting(); RefreshScene(); };
            updateModes();
            Grid.SetColumn(shading, 2);
            header.Children.Add(shading);
            MarkTutorialAnchor(shading, "viewportShading");

            var lodBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            var lodButtons = new Dictionary<string, Button>();
            var lodNames = new[] { "_hi.yft", "High", "Medium", "Low", "Very Low" };
            for (int i = 0; i < lodNames.Length; i++)
            {
                string level = lodNames[i];
                var button = HeaderIcon(new TextBlock { Text = "L" + i, FontSize = 11 }, level,
                    () => { if (levels.Items.Contains(level)) levels.SelectedItem = level; });
                button.Width = 26;
                button.Height = 21;
                lodBar.Children.Add(button);
                lodButtons.Add(level, button);
            }
            var extraLod = HeaderIcon(new TextBlock { Text = "⋯" }, Ui.Text("LOD из _hi.yft", "LOD from _hi.yft"), () => { });
            extraLod.Click += (s, e) =>
            {
                var choices = new ContextMenu { PlacementTarget = extraLod, Placement = PlacementMode.Bottom };
                foreach (string level in levels.Items.OfType<string>().Where(value => value.StartsWith("_hi.yft / ")))
                    AddMenu(choices, level, () => levels.SelectedItem = level);
                extraLod.ContextMenu = choices;
                choices.IsOpen = true;
            };
            lodBar.Children.Add(extraLod);
            Action updateLod = () =>
            {
                foreach (var pair in lodButtons)
                {
                    pair.Value.IsEnabled = levels.Items.Contains(pair.Key);
                    pair.Value.Opacity = pair.Value.IsEnabled ? 1 : 0.38;
                    pair.Value.Background = Equals(levels.SelectedItem, pair.Key)
                        ? new SolidColorBrush(Color.FromRgb(45, 105, 169)) : StudioTheme.Panel;
                }
                extraLod.Visibility = levels.Items.OfType<string>().Any(value => value.StartsWith("_hi.yft / "))
                    ? Visibility.Visible : Visibility.Collapsed;
                extraLod.Background = (levels.SelectedItem as string ?? "").StartsWith("_hi.yft / ")
                    ? new SolidColorBrush(Color.FromRgb(45, 105, 169)) : StudioTheme.Panel;
            };
            levels.SelectionChanged += (s, e) => updateLod();
            ((System.Collections.Specialized.INotifyCollectionChanged)levels.Items).CollectionChanged += (s, e) => updateLod();
            updateLod();
            ((Panel)((DockPanel)bones).Children[0]).Children.Insert(0, lodBar);
            AddSourceControls((Panel)((DockPanel)bones).Children[0]);
            var objectSearchBar = new DockPanel { Tag = "AreaHeader", Margin = new Thickness(4, 1, 4, 1) };
            var objectSearch = new TextBox { Height = 21, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Ui.Text("Поиск объектов", "Search objects") };
            var searchIcon = StudioIcons.Image("Search");
            searchIcon.Width = searchIcon.Height = 13; searchIcon.Margin = new Thickness(2, 0, 5, 0); searchIcon.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(searchIcon, Dock.Left); objectSearchBar.Children.Add(searchIcon); objectSearchBar.Children.Add(AreaSearchBox(objectSearch, Ui.Text("Поиск", "Search")));
            DockPanel.SetDock(objectSearchBar, Dock.Top); ((DockPanel)bones).Children.Insert(0, objectSearchBar);
            Action filterObjects = () => FilterObjectTree(tree, objectSearch.Text.Trim());
            objectSearch.TextChanged += (s, e) => filterObjects();
            ((System.Collections.Specialized.INotifyCollectionChanged)tree.Items).CollectionChanged += (s, e) => filterObjects();

            var paintHost = new Border { Margin = new Thickness(2, 0, 2, 0),
                Child = new Viewbox { Child = paint, StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Grid.SetColumn(paintHost, 1);
            header.Children.Add(paintHost);
            MarkTutorialAnchor(paintHost, "viewportPaint");
            ScalePanel(paintHost, 9, 13, 250, 720, font =>
            {
                bool compact = paintHost.ActualWidth < 650;
                foreach (var label in paint.Children.OfType<StackPanel>().SelectMany(channel => channel.Children.OfType<TextBlock>()))
                    label.Text = (string)(compact ? label.Tag : label.ToolTip);
                foreach (var apply in paint.Children.OfType<Button>())
                {
                    apply.Content = compact ? Ui.Text("Применить", "Apply") : apply.ToolTip;
                    apply.Margin = new Thickness(1, 0, 0, 0);
                    apply.Padding = new Thickness(compact ? 4 : 8, 3, compact ? 4 : 8, 3);
                }
                foreach (var field in paintFields.Values) field.Width = Math.Ceiling(font * 4.75);
                foreach (var picker in paint.Children.OfType<StackPanel>().SelectMany(channel => channel.Children.OfType<Button>()))
                    picker.Width = Math.Ceiling(font * (Object.Equals(picker.Tag, "PaintFinish") ? 2.8 : 1.55));
            });
            var surface = new Grid();
            viewportArea.Children.Add(surface);
            surface.Children.Add(stage);
            surface.ClipToBounds = true;
            var outlineLayer = new Canvas { IsHitTestVisible = false };
            outlineLayer.Children.Add(outlineHalo);
            outlineLayer.Children.Add(outlineStroke);
            surface.Children.Add(outlineLayer);
            viewportInfo.HorizontalAlignment = HorizontalAlignment.Left;
            viewportInfo.VerticalAlignment = VerticalAlignment.Bottom;
            viewportInfo.Margin = new Thickness(8);
            surface.Children.Add(viewportInfo);
            var controls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 9, 0) };
            controls.Children.Add(CreateAxisGizmo());
            MarkTutorialAnchor((FrameworkElement)controls.Children[0], "navAxes");
            var zoom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            zoom.Children.Add(NavigationButton("ZoomIn",
                Ui.Text("Приблизить", "Zoom in"), () => { distance = Math.Max(0.15, distance * 0.82); MoveCamera(); }));
            zoom.Children.Add(NavigationButton("ZoomOut",
                Ui.Text("Отдалить", "Zoom out"), () => { distance *= 1.22; MoveCamera(); }));
            controls.Children.Add(zoom);
            MarkTutorialAnchor(zoom, "navZoom");
            ConfigureNavigation(panMode, StudioIcons.Image("Hand"),
                Ui.Text("Панорамирование", "Pan"));
            ConfigureNavigation(freeCamera, StudioIcons.Image("Camera"),
                Ui.Text("Свободная камера / орбита", "Free camera / orbit"));
            ConfigureNavigation(projection, StudioIcons.Image("ViewGrid"),
                Ui.Text("Ортографическая / перспективная проекция", "Orthographic / perspective"));
            controls.Children.Add(panMode);
            controls.Children.Add(freeCamera);
            controls.Children.Add(projection);
            MarkTutorialAnchor(panMode, "navPan"); MarkTutorialAnchor(freeCamera, "navCamera"); MarkTutorialAnchor(projection, "navProjection");
            projection.Checked += (s, e) => { viewport.Camera = orthographic; MoveCamera(); };
            projection.Unchecked += (s, e) => { viewport.Camera = camera; MoveCamera(); };
            controls.Children.Add(NavigationButton("FullScreen",
                Ui.Text("Вписать модель", "Frame vehicle"), () => { projection.IsChecked = false; ResetCamera(); }));
            MarkTutorialAnchor((FrameworkElement)controls.Children[controls.Children.Count - 1], "navFit");
            MarkTutorialAnchor(controls, "viewportNavigation");
            surface.Children.Add(controls);

            var sceneTools = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6) };
            var timeField = SceneValueField(clock, clockLabel, ParseSceneTime, 1, 5,
                Ui.Text("Время (ЧЧ:ММ)", "Time (HH:MM)"));
            var reflectionField = SceneValueField(reflect, new TextBlock(), ParseReflection, 0.01, 0.01,
                Ui.Text("Отражения (%)", "Reflections (%)"), value => (value * 100).ToString("0.#") + " %");
            AddScenePopup(sceneTools, "☀", Ui.Text("Время", "Time"), timeField, playback);
            AddScenePopup(sceneTools, "◐", Ui.Text("Отражения", "Reflections"), reflectionField, aoEnabled);
            AddScenePopup(sceneTools, "▧", Ui.Text("Фон", "Background"), environmentChoice);
            AddPlateTool(sceneTools);
            AddWheelTool(sceneTools);
            AddStanceTool(sceneTools);
            string[] tutorialTools = { "toolTime", "toolReflections", "toolBackground", "toolPlates", "toolWheels", "toolStance" };
            for (int i = 0; i < tutorialTools.Length; i++) MarkTutorialAnchor((FrameworkElement)sceneTools.Children[i], tutorialTools[i]);
            foreach (var tool in sceneTools.Children.OfType<Button>())
            {
                tool.Style = StudioTheme.ToolbarButtonStyle(); tool.Width = 32; tool.Height = 32;
                tool.Margin = new Thickness(0, 1, 0, 1); tool.Padding = new Thickness(6);
            }
            surface.Children.Add(sceneTools);

            workspace = new Grid { Margin = new Thickness(3, 0, 3, 0) };
            AddPane(Ui.Text("3D-вид", "3D Viewport"), viewportArea, 0);
            AddPane(Ui.Text("Объекты", "Objects"), bones, 1);
            AddPane(Ui.Text("Редактор тюнинга", "Tuning editor"), editorSlot, 2);
            var xmlPanel = new DockPanel();
            var searchBar = new DockPanel { Margin = new Thickness(2, 1, 2, 1), Tag = "AreaHeader" };
            var search = new TextBox { ToolTip = Ui.Text("Поиск по XML", "Search XML") };
            var next = Button("↓", () => FindXml(search.Text, true));
            DockPanel.SetDock(next, Dock.Right);
            searchBar.Children.Add(next);
            searchBar.Children.Add(AreaSearchBox(search, Ui.Text("Поиск XML", "Search XML")));
            search.Height = 21; search.BorderThickness = new Thickness(0); search.VerticalContentAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(searchBar, Dock.Top);
            xmlPanel.Children.Add(searchBar);
            xmlPanel.Children.Add(xmlPreview);
            ScalePanel(xmlPanel, 9, 14, 145, 650, font =>
            {
                search.MinHeight = font + 7;
                next.Margin = new Thickness(2, 0, 0, 0);
                next.Padding = new Thickness(font * 0.45, 1, font * 0.45, 1);
            });
            search.TextChanged += (s, e) => FindXml(search.Text, false);
            search.KeyDown += (s, e) => { if (e.Key == Key.Enter) { FindXml(search.Text, true); e.Handled = true; } };
            AddPane(Ui.Text("Предпросмотр carcols", "Carcols preview"), xmlPanel, 3);
            InitializeAreaWorkspace();
            tree.SelectedItemChanged += (s, e) => { isolationTreeIsTuning = false; RefreshScene(); };
            var objectMenu = new ContextMenu(); AddMenu(objectMenu, Ui.Text("Материалы и текстуры…", "Materials and textures…"), ShowMaterialDiagnostics); tree.ContextMenu = objectMenu;
            tree.PreviewMouseRightButtonDown += (s, e) => { var node = ItemsControl.ContainerFromElement(tree, e.OriginalSource as DependencyObject) as TreeViewItem; if (node != null) node.IsSelected = true; };
            tuningTree.SelectedItemChanged += SelectTuningTreeItem;
            tree.GotKeyboardFocus += (s, e) => { if (isolationTreeIsTuning) { isolationTreeIsTuning = false; RefreshScene(); } };
            tuningTree.GotKeyboardFocus += (s, e) => isolationTreeIsTuning = true;
            return workspace;
        }

        internal static FrameworkElement AreaSearchBox(TextBox field, string placeholder)
        {
            field.BorderThickness = new Thickness(0); field.Background = Brushes.Transparent; field.VerticalContentAlignment = VerticalAlignment.Center;
            var root = new Grid { Background = new SolidColorBrush(Color.FromRgb(36, 36, 36)), Height = 22 };
            root.Children.Add(field);
            var hint = new TextBlock { Text = placeholder, Foreground = Brushes.Gray, Margin = new Thickness(5, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(hint); field.TextChanged += (s, e) => hint.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            return root;
        }

        static bool FilterObjectTree(ItemsControl parent, string query)
        {
            bool any = false;
            foreach (var item in parent.Items.OfType<TreeViewItem>())
            {
                var check = item.Header as CheckBox;
                object header = check == null ? item.Header : check.Content;
                var label = header as TextBlock;
                string name = label == null ? Convert.ToString(header) : label.Text;
                bool own = query.Length == 0 || name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                bool child = FilterObjectTree(item, own ? "" : query);
                item.Visibility = own || child ? Visibility.Visible : Visibility.Collapsed;
                if (query.Length > 0 && child) item.IsExpanded = true;
                any |= own || child;
            }
            return any;
        }

        static void ScalePanel(FrameworkElement panel, double minFont, double maxFont, double minWidth,
            double maxWidth, Action<double> resizeControls)
        {
            panel.SizeChanged += (s, e) =>
            {
                if (!e.WidthChanged) return;
                double ratio = Math.Max(0, Math.Min(1, (e.NewSize.Width - minWidth) / (maxWidth - minWidth)));
                double font = Math.Round((minFont + (maxFont - minFont) * ratio) * 2) / 2;
                TextElement.SetFontSize(panel, font);
                resizeControls(font);
            };
        }

        void AddOverlayControls(Panel shading)
        {
            string title = Ui.Text("Наложения 3D-вида", "Viewport overlays");
            var overlays = HeaderIcon(StudioIcons.Image("Layers"), title, () => { });
            var options = new StackPanel { Margin = new Thickness(12), MinWidth = 180 };
            options.Children.Add(new TextBlock { Text = title, Foreground = Brushes.WhiteSmoke,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            var axes = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var axis in visibleAxes)
            {
                axis.Margin = new Thickness(0, 0, 10, 0);
                axis.Foreground = Brushes.WhiteSmoke;
                axis.Checked += (s, e) => RefreshScene();
                axis.Unchecked += (s, e) => RefreshScene();
                axes.Children.Add(axis);
            }
            foreach (var option in new[] { showFloorGrid, showSceneAxes, showOrigin, showViewportInfo,
                showStatistics, showHoverOutline, showSky })
            {
                option.Margin = new Thickness(0, 4, 0, 4);
                option.Foreground = Brushes.WhiteSmoke;
                option.Checked += (s, e) => RefreshScene();
                option.Unchecked += (s, e) => RefreshScene();
                options.Children.Add(option);
                if (option == showFloorGrid)
                {
                    options.Children.Add(OverlaySlider(Ui.Text("Шаг сетки", "Grid scale"), gridScale));
                    options.Children.Add(OverlaySlider(Ui.Text("Размер сетки", "Grid extent"), gridExtent));
                }
                if (option == showSceneAxes) options.Children.Add(axes);
            }
            showSky.Checked += (s, e) => UpdateLighting();
            options.Children.Add(CharacterOverlayControls());
            showSky.Unchecked += (s, e) => UpdateLighting();
            var popup = new Popup { PlacementTarget = overlays, Placement = PlacementMode.Bottom, StaysOpen = false,
                AllowsTransparency = true, Child = new Border { Background = StudioTheme.Panel,
                    CornerRadius = new CornerRadius(4), Child = new ScrollViewer { Content = options, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 650 } } };
            overlays.Click += (s, e) => popup.IsOpen = !popup.IsOpen;
            RegisterViewportTool(overlays, () => popup, () => popup.IsOpen = false);
            MarkTutorialAnchor(overlays, "viewOverlays");
            Closed += (s, e) => popup.IsOpen = false;
            shading.Children.Add(overlays);

            ConfigureNavigation(xray, StudioIcons.Image("ViewTransparency"),
                Ui.Text("Прозрачность всех материалов (X-Ray)", "X-Ray all materials"));
            xray.Height = 23;
            xray.Margin = new Thickness(0, 0, 4, 0);
            xray.Checked += (s, e) => RefreshScene();
            xray.Unchecked += (s, e) => RefreshScene();
            shading.Children.Add(xray);
            MarkTutorialAnchor(xray, "viewXray");
        }

        Panel OverlaySlider(string caption, Slider slider)
        {
            var row = new DockPanel { Margin = new Thickness(12, 1, 0, 1) };
            var value = new TextBlock { Foreground = Brushes.WhiteSmoke, Width = 34,
                TextAlignment = TextAlignment.Right, Text = slider.Value.ToString("0.##") };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            DockPanel.SetDock(slider, Dock.Right);
            row.Children.Add(slider);
            row.Children.Add(new TextBlock { Text = caption, Foreground = Brushes.WhiteSmoke, Margin = new Thickness(0, 0, 8, 0) });
            slider.ValueChanged += (s, e) => { value.Text = slider.Value.ToString("0.##"); RefreshScene(); };
            return row;
        }

        FrameworkElement CreateAxisGizmo()
        {
            var gizmo = new Canvas { Width = 88, Height = 88, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 0, 3) };
            var lines = new System.Windows.Shapes.Path {
                Stroke = new SolidColorBrush(Color.FromRgb(150, 156, 170)), StrokeThickness = 1.15, IsHitTestVisible = false };
            gizmo.Children.Add(lines);
            AddAxis(gizmo, "X", Color.FromRgb(213, 75, 90), Ui.Text("Вид справа · NumPad 3", "Right · NumPad 3"), () => NavigateNumpad(3, false));
            AddAxis(gizmo, "Y", Color.FromRgb(117, 179, 64), Ui.Text("Вид спереди · NumPad 1", "Front · NumPad 1"), () => NavigateNumpad(1, false));
            AddAxis(gizmo, "Z", Color.FromRgb(74, 145, 222), Ui.Text("Вид сверху · NumPad 7", "Top · NumPad 7"), () => NavigateNumpad(7, false));
            AddAxis(gizmo, "−X", Color.FromRgb(133, 48, 59), Ui.Text("Вид слева · Ctrl+NumPad 3", "Left · Ctrl+NumPad 3"), () => NavigateNumpad(3, true));
            AddAxis(gizmo, "−Y", Color.FromRgb(73, 111, 41), Ui.Text("Вид сзади · Ctrl+NumPad 1", "Rear · Ctrl+NumPad 1"), () => NavigateNumpad(1, true));
            AddAxis(gizmo, "−Z", Color.FromRgb(46, 89, 143), Ui.Text("Вид снизу · Ctrl+NumPad 7", "Bottom · Ctrl+NumPad 7"), () => NavigateNumpad(7, true));
            var axes = gizmo.Children.OfType<Button>().ToArray();
            Action update = () =>
            {
                var forward = camera.LookDirection;
                if (forward.LengthSquared == 0) return;
                forward.Normalize();
                var right = Vector3D.CrossProduct(forward, camera.UpDirection);
                right.Normalize();
                var up = Vector3D.CrossProduct(right, forward);
                var directions = new[] { new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), new Vector3D(0, 0, 1) };
                var geometry = new GeometryGroup();
                var center = new Point(44, 44);
                for (int i = 0; i < axes.Length; i++)
                {
                    var axis = directions[i % 3] * (i < 3 ? 1 : -1);
                    var end = center + new Vector(Vector3D.DotProduct(axis, right), -Vector3D.DotProduct(axis, up)) * 30;
                    double depth = Vector3D.DotProduct(axis, forward);
                    Canvas.SetLeft(axes[i], end.X - 10);
                    Canvas.SetTop(axes[i], end.Y - 10);
                    Panel.SetZIndex(axes[i], (int)(100 - 90 * depth));
                    axes[i].Opacity = depth > 0 ? 0.72 : 1;
                    if (i < 3) geometry.Children.Add(new LineGeometry(center, end));
                }
                lines.Data = geometry;
            };
            updateAxisGizmo = update;
            update();
            return gizmo;
        }

        void NavigateNumpad(int digit, bool opposite)
        {
            StopAxisTransition();
            const double step = Math.PI / 12;
            switch (digit)
            {
                case 1: SetAxisView(opposite ? -Math.PI / 2 : Math.PI / 2, 0); return;
                case 3: SetAxisView(opposite ? Math.PI : 0, 0); return;
                case 7: SetAxisView(0, opposite ? -Math.PI / 2 : Math.PI / 2); return;
                case 5: projection.IsChecked = projection.IsChecked != true; return;
                case 9: SetAxisView(yaw + Math.PI, -pitch); return;
            }
            freeCamera.IsChecked = false;
            yaw += digit == 4 ? -step : digit == 6 ? step : 0;
            pitch = ClampOrbitPitch(pitch + (digit == 8 ? step : digit == 2 ? -step : 0));
            MoveCamera();
        }

        System.Diagnostics.Stopwatch axisTransition;
        void StopAxisTransition()
        {
            if (axisTransition == null) return;
            CompositionTarget.Rendering -= AnimateAxisView;
            axisTransition = null;
        }

        double startYaw, startPitch, targetYaw, targetPitch;
        Vector3D startPan;
        void SetAxisView(double horizontal, double vertical)
        {
            StopAxisTransition();
            freeCamera.IsChecked = false;
            if (!IsVisible)
            {
                orbitPan = new Vector3D();
                yaw = horizontal;
                pitch = vertical;
                projection.IsChecked = true;
                MoveCamera();
                return;
            }
            startYaw = yaw;
            startPitch = pitch;
            targetYaw = yaw + Math.IEEERemainder(horizontal - yaw, Math.PI * 2);
            targetPitch = vertical;
            startPan = orbitPan;
            projection.IsChecked = true;
            axisTransition = System.Diagnostics.Stopwatch.StartNew();
            CompositionTarget.Rendering += AnimateAxisView;
        }

        void AnimateAxisView(object sender, EventArgs e)
        {
            double progress = Math.Min(1, axisTransition.Elapsed.TotalMilliseconds / 230);
            double ease = progress * progress * (3 - 2 * progress);
            yaw = startYaw + (targetYaw - startYaw) * ease;
            pitch = startPitch + (targetPitch - startPitch) * ease;
            orbitPan = startPan * (1 - ease);
            MoveCamera();
            if (progress >= 1) StopAxisTransition();
        }

        static void AddAxis(Canvas gizmo, string label, Color color, string tip, Action direct)
        {
            var axis = new Button();
            ConfigureNavigation(axis, new TextBlock { Text = label, Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold, FontSize = 11 }, tip);
            axis.Width = axis.Height = 19;
            axis.Margin = new Thickness(0);
            bool negative = label.StartsWith("−");
            if (negative) axis.Content = null;
            axis.Background = negative ? ViewportBackground : new SolidColorBrush(color);
            var circle = new FrameworkElementFactory(typeof(Border)); circle.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            circle.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            circle.SetValue(Border.BorderBrushProperty, new SolidColorBrush(color)); circle.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            var face = new FrameworkElementFactory(typeof(ContentPresenter)); face.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); face.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); circle.AppendChild(face);
            axis.Template = new ControlTemplate(typeof(Button)) { VisualTree = circle };
            axis.Click += (s, e) => direct();
            gizmo.Children.Add(axis);
        }

        static Button NavigationButton(string icon, string tip, Action action)
        {
            var button = new Button();
            ConfigureNavigation(button, StudioIcons.Image(icon), tip);
            button.Click += (s, e) => action();
            return button;
        }

        static System.Windows.Shapes.Path NavigationGlyph(string geometry)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(geometry), Stroke = Brushes.WhiteSmoke, StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16, Stretch = Stretch.Uniform
            };
        }

        static void ConfigureNavigation(ContentControl control, UIElement glyph, string tip)
        {
            control.Content = glyph;
            control.ToolTip = tip;
            control.Width = control.Height = 27;
            control.Margin = new Thickness(2, 2, 0, 2);
            control.HorizontalAlignment = HorizontalAlignment.Right;
            control.Background = new SolidColorBrush(Color.FromArgb(215, 43, 45, 50));
            var template = new ControlTemplate(control.GetType());
            var circle = new FrameworkElementFactory(typeof(Border));
            circle.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            circle.SetValue(Border.CornerRadiusProperty, new CornerRadius(20));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            circle.AppendChild(content);
            template.VisualTree = circle;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.OpacityProperty, 0.75));
            template.Triggers.Add(hover);
            if (control is ToggleButton)
            {
                var active = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
                active.Setters.Add(new Setter(Control.BackgroundProperty,
                    new SolidColorBrush(Color.FromRgb(56, 100, 153))));
                template.Triggers.Add(active);
                // Active state has to outrank the normal color, so set the normal color in the template.
                circle.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(215, 43, 45, 50)));
                circle.Name = "Circle";
                active.Setters.Clear();
                active.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(56, 100, 153)), "Circle"));
            }
            control.Template = template;
            ToolTipService.SetInitialShowDelay(control, 320);
            System.Windows.Automation.AutomationProperties.SetName(control, tip);
        }

        static Button HeaderIcon(UIElement glyph, string tip, Action action)
        {
            var button = new Button { Content = glyph, ToolTip = tip, Width = 24, Height = 23,
                Style = StudioTheme.ToolbarButtonStyle(), Padding = new Thickness(3), Margin = new Thickness(0) };
            ToolTipService.SetInitialShowDelay(button, 320);
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (s, e) => action();
            return button;
        }

        static Image ShadingGlyph(int mode)
        {
            return StudioIcons.Image(new[] { "wireframe", "solid", "material", "rendered" }[mode], 17);
        }

        static Image VariationGlyph() { return StudioIcons.Image("Properties"); }

        static double? ParseSceneTime(string text)
        {
            var parts = text.Trim().Split(':');
            int hour, minute;
            if (parts.Length != 2 || !Int32.TryParse(parts[0], out hour) || !Int32.TryParse(parts[1], out minute) ||
                hour < 0 || hour > 23 || minute < 0 || minute > 59) return null;
            return hour * 60 + minute;
        }

        static double? ParseReflection(string text)
        {
            string number = text.Trim().TrimEnd('%').Trim().Replace(',', '.');
            double percent;
            if (!Double.TryParse(number, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out percent) || Double.IsNaN(percent) || percent < 0 || percent > 100) return null;
            return percent / 100;
        }

        static FrameworkElement SceneValueField(Slider value, TextBlock label, Func<string, double?> parse,
            double arrowStep, double dragStep, string title, Func<double, string> format = null)
        {
            var row = new DockPanel { Width = 118, Height = 24, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6), Background = StudioTheme.Background };
            foreach (int direction in new[] { -1, 1 })
            {
                int sign = direction;
                var arrow = Button(sign < 0 ? "‹" : "›", () => value.Value += sign * arrowStep);
                arrow.Width = 21;
                arrow.Margin = new Thickness(0);
                arrow.Padding = new Thickness(0);
                arrow.ToolTip = sign < 0 ? Ui.Text("Уменьшить", "Decrease") : Ui.Text("Увеличить", "Increase");
                DockPanel.SetDock(arrow, sign < 0 ? Dock.Left : Dock.Right);
                row.Children.Add(arrow);
            }
            var display = new Border { Background = StudioTheme.Panel, Cursor = Cursors.SizeWE,
                Focusable = true, Child = label, ToolTip = title + Ui.Text(" · щелчок для ввода, перетаскивание для изменения",
                    " · click to type, drag to adjust") };
            System.Windows.Automation.AutomationProperties.SetName(display, title);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Foreground = Brushes.WhiteSmoke;
            var entry = new TextBox { Visibility = Visibility.Collapsed, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0) };
            var center = new Grid();
            center.Children.Add(display);
            center.Children.Add(entry);
            row.Children.Add(center);
            if (format != null)
            {
                label.Text = format(value.Value);
                value.ValueChanged += (s, e) => label.Text = format(e.NewValue);
            }
            Action beginEdit = () =>
            {
                display.Visibility = Visibility.Collapsed;
                entry.Visibility = Visibility.Visible;
                entry.Text = label.Text;
                entry.Focus();
                entry.SelectAll();
            };
            Action<bool> finishEdit = accept =>
            {
                if (entry.Visibility != Visibility.Visible) return;
                double? input = accept ? parse(entry.Text) : null;
                entry.Visibility = Visibility.Collapsed;
                display.Visibility = Visibility.Visible;
                if (input.HasValue) value.Value = input.Value;
            };
            entry.LostKeyboardFocus += (s, e) => finishEdit(true);
            entry.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                finishEdit(e.Key == Key.Enter);
                display.Focus();
                e.Handled = true;
            };
            display.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Space) beginEdit();
                else if (e.Key == Key.Left || e.Key == Key.Right) value.Value += e.Key == Key.Left ? -arrowStep : arrowStep;
                else return;
                e.Handled = true;
            };
            Point start = new Point();
            double initial = 0;
            bool dragged = false;
            display.MouseLeftButtonDown += (s, e) =>
            {
                start = e.GetPosition(row);
                initial = value.Value;
                dragged = false;
                display.Focus();
                display.CaptureMouse();
                e.Handled = true;
            };
            display.MouseMove += (s, e) =>
            {
                if (!display.IsMouseCaptured) return;
                double offset = e.GetPosition(row).X - start.X;
                if (!dragged && Math.Abs(offset) < SystemParameters.MinimumHorizontalDragDistance) return;
                dragged = true;
                value.Value = initial + Math.Round(offset / 3) * dragStep;
            };
            display.MouseLeftButtonUp += (s, e) =>
            {
                if (!display.IsMouseCaptured) return;
                display.ReleaseMouseCapture();
                if (!dragged) beginEdit();
                e.Handled = true;
            };
            return row;
        }

        void AddScenePopup(Panel tools, string icon, string title, params UIElement[] fields)
        {
            var button = Button(icon, () => { });
            button.ToolTip = title;
            button.Content = StudioIcons.Image(icon == "☀" ? "Clock" : icon == "◐" ? "3DMaterial" : "Pattern");
            var content = new StackPanel { Background = StudioTheme.Panel, Margin = new Thickness(8) };
            KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
            content.Children.Add(new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var field in fields) content.Children.Add(field);
            var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Right, StaysOpen = true,
                Child = new Border { Background = StudioTheme.Panel, Child = content } };
            var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
            Action close = () => { delay.Stop(); popup.IsOpen = false; };
            RegisterViewportTool(button, () => popup, close);
            delay.Tick += (s, e) => { delay.Stop(); if (!button.IsMouseOver && !content.IsMouseOver &&
                !content.IsKeyboardFocusWithin) popup.IsOpen = false; };
            button.MouseEnter += (s, e) => { delay.Stop(); popup.IsOpen = true; };
            button.Click += (s, e) => { CloseOtherViewportTools(button); delay.Stop(); popup.IsOpen = true; };
            button.MouseLeave += (s, e) => delay.Start();
            content.MouseEnter += (s, e) => delay.Stop();
            content.MouseLeave += (s, e) => delay.Start();
            content.LostKeyboardFocus += (s, e) => delay.Start();
            popup.Opened += (s, e) => ToolTipService.SetIsEnabled(button, false);
            popup.Closed += (s, e) => { if (!popup.IsOpen) { delay.Stop(); ToolTipService.SetIsEnabled(button, true); } };
            PreviewMouseDown += (s, e) => { if (!button.IsMouseOver) close(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && popup.IsOpen) { close(); e.Handled = true; } };
            Deactivated += (s, e) => close();
            Closed += (s, e) => close();
            tools.Children.Add(button);
        }

        GeometryModel3D StudioPreview(Vehicle.Piece piece)
        {
            return StanceModel(StudioBasePreview(piece), piece);
        }

        GeometryModel3D StudioBasePreview(Vehicle.Piece piece)
        {
            if (renderMode.SelectedIndex >= 2) return vehicle.Preview(piece, renderMode.SelectedIndex == 3);
            if (renderMode.SelectedIndex == 1) return new GeometryModel3D(piece.Model.Geometry, solidMaterial);
            var source = (MeshGeometry3D)piece.Model.Geometry;
            GeometryModel3D cached;
            if (wireMeshes.TryGetValue(source, out cached)) return cached;
            if (wireMaterial == null)
            {
                wireMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(168, 168, 168)));
                wireMaterial.Freeze();
            }
            cached = new GeometryModel3D(source, wireMaterial) { Transform = piece.Model.Transform };
            cached.Freeze();
            wireMeshes.Add(source, cached);
            return cached;
        }

        sealed class WireTopology
        {
            internal readonly int[] Edges;
            internal WireTopology(MeshGeometry3D source)
            {
                var weld = new Dictionary<Point3D, int>(); var vertices = new int[source.Positions.Count];
                for (int i = 0; i < vertices.Length; i++) { int id; if (!weld.TryGetValue(source.Positions[i], out id)) weld[source.Positions[i]] = id = i; vertices[i] = id; }
                var edges = new HashSet<long>(WireGpuRenderer.EdgeKeys);
                for (int i = 0; i + 2 < source.TriangleIndices.Count; i += 3)
                    for (int edge = 0; edge < 3; edge++)
                    {
                        int a = source.TriangleIndices[i + edge], b = source.TriangleIndices[i + (edge + 1) % 3];
                        if (a < 0 || b < 0 || a >= vertices.Length || b >= vertices.Length) continue;
                        a = vertices[a]; b = vertices[b]; if (a == b) continue;
                        edges.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b));
                    }
                Edges = edges.SelectMany(key => new[] { (int)(key >> 32), (int)(uint)key }).ToArray();
            }
        }
        sealed class ScreenWire
        {
            internal Point3D[] World;
            internal WireTopology Topology;
            internal MeshGeometry3D Mesh;
            internal WirePoint[] Projected;
            internal Point3D[] Positions;
            internal WireFrame LastFrame;
            internal bool HasFrame;
        }
        struct WireFrame
        {
            internal Point3D Eye;
            internal Vector3D Forward, Right, Up;
            internal double Focal, Near, HalfWidth;
            internal bool Ortho;
            internal bool Same(WireFrame other) { return Eye == other.Eye && Forward == other.Forward && Right == other.Right && Up == other.Up && Focal == other.Focal && Near == other.Near && HalfWidth == other.HalfWidth && Ortho == other.Ortho; }
        }
        struct WirePoint { internal Point3D Position; internal double X, Y, Z, Units; }
        static WirePoint ProjectWirePoint(Point3D point, WireFrame frame)
        {
            var delta = point - frame.Eye;
            double z = Vector3D.DotProduct(delta, frame.Forward);
            double units = frame.Ortho ? 1 / frame.Focal : z * 0.99998 / frame.Focal;
            double scale = frame.Ortho ? frame.Focal * 0.99998 : Math.Abs(z) > 1e-12 ? frame.Focal / z : 0;
            return new WirePoint { Position = frame.Eye + delta * 0.99998, X = Vector3D.DotProduct(delta, frame.Right) * scale, Y = Vector3D.DotProduct(delta, frame.Up) * scale, Z = z, Units = units };
        }
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshGeometry3D, WireTopology> wireTopology = new System.Runtime.CompilerServices.ConditionalWeakTable<MeshGeometry3D, WireTopology>();
        readonly List<ScreenWire> screenWires = new List<ScreenWire>();
        readonly GpuWireLayer gpuWireLayer = new GpuWireLayer();
        readonly List<GeometryModel3D> gpuWireModels = new List<GeometryModel3D>();
        int gpuWireVersion;
        bool gpuWireActive;
        readonly Material wireEdgeMaterial = new DiffuseMaterial(Brushes.Black);
        const double WirePixelWidth = 1;

        GeometryModel3D WireEdges(GeometryModel3D face)
        {
            var source = (MeshGeometry3D)face.Geometry;
            var topology = wireTopology.GetValue(source, mesh => new WireTopology(mesh));
            int count = topology.Edges.Length / 2;
            var indices = new Int32Collection(count * 6); var normals = new Vector3DCollection(count * 4);
            for (int i = 0; i < count; i++) { int a = i * 4; foreach (int index in new[] { a, a + 1, a + 2, a, a + 2, a + 3 }) indices.Add(index); for (int j = 0; j < 4; j++) normals.Add(new Vector3D(0, 0, 1)); }
            indices.Freeze(); normals.Freeze();
            var geometry = new MeshGeometry3D { TriangleIndices = indices, Normals = normals };
            var entry = new ScreenWire { World = source.Positions.Select(point => face.Transform.Transform(point)).ToArray(), Topology = topology, Mesh = geometry };
            screenWires.Add(entry);
            return new GeometryModel3D(geometry, wireEdgeMaterial) { BackMaterial = wireEdgeMaterial };
        }

        void UpdateScreenWires()
        {
            gpuWireLayer.Update(gpuWireModels, gpuWireVersion, viewport.Camera as ProjectionCamera, viewport.ActualWidth, viewport.ActualHeight, gpuWireActive);
            if (gpuWireActive) return;
            if (renderMode.SelectedIndex != 0 || screenWires.Count == 0 || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return;
            var view = (ProjectionCamera)viewport.Camera;
            Point3D eye = view.Position;
            Vector3D forward = view.LookDirection; forward.Normalize();
            Vector3D right = Vector3D.CrossProduct(forward, view.UpDirection); if (right.LengthSquared < 1e-12) return; right.Normalize();
            Vector3D up = Vector3D.CrossProduct(right, forward); up.Normalize();
            var ortho = view as OrthographicCamera;
            double focal = ortho == null ? viewport.ActualWidth / (2 * Math.Tan(((PerspectiveCamera)view).FieldOfView * Math.PI / 360)) : viewport.ActualWidth / ortho.Width;
            double halfWidth = WirePixelWidth / (2 * VisualTreeHelper.GetDpi(viewport).DpiScaleX);
            double near = Math.Max(0.0001, view.NearPlaneDistance) * 1.002;
            var frame = new WireFrame { Eye = eye, Forward = forward, Right = right, Up = up, Focal = focal, Near = near, HalfWidth = halfWidth, Ortho = ortho != null };
            foreach (var wire in screenWires)
            {
                if (wire.HasFrame && wire.LastFrame.Same(frame)) continue;
                if (wire.Projected == null) wire.Projected = new WirePoint[wire.World.Length];
                if (wire.Positions == null) wire.Positions = new Point3D[wire.Topology.Edges.Length * 2];
                var projected = wire.Projected; var positions = wire.Positions; var edges = wire.Topology.Edges; var world = wire.World;
                for (int i = 0; i < world.Length; i++) projected[i] = ProjectWirePoint(world[i], frame);
                Action<int, int> fill = (first, last) =>
                {
                    for (int edge = first; edge < last; edge += 2)
                    {
                        int ia = edges[edge], ib = edges[edge + 1], index = edge * 2;
                        var a = projected[ia]; var b = projected[ib];
                        if (a.Z <= near && b.Z <= near) { for (int j = 0; j < 4; j++) positions[index + j] = a.Position; continue; }
                        if (a.Z < near || b.Z < near)
                        {
                            var pa = world[ia]; var pb = world[ib];
                            if (a.Z < near) pa += (pb - pa) * ((near - a.Z) / (b.Z - a.Z));
                            else pb += (pa - pb) * ((near - b.Z) / (a.Z - b.Z));
                            a = ProjectWirePoint(pa, frame); b = ProjectWirePoint(pb, frame);
                        }
                        double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
                        if (length < 0.001) { for (int j = 0; j < 4; j++) positions[index + j] = a.Position; continue; }
                        var offset = (right * (-dy / length) + up * (dx / length)) * halfWidth;
                        positions[index] = a.Position + offset * a.Units; positions[index + 1] = a.Position - offset * a.Units;
                        positions[index + 2] = b.Position - offset * b.Units; positions[index + 3] = b.Position + offset * b.Units;
                    }
                };
                if (edges.Length > 24000 && Environment.ProcessorCount > 1)
                {
                    int workers = Math.Min(4, Environment.ProcessorCount), count = edges.Length / 2;
                    System.Threading.Tasks.Parallel.For(0, workers, worker => fill((count * worker / workers) * 2, (count * (worker + 1) / workers) * 2));
                }
                else fill(0, edges.Length);
                wire.Mesh.Positions = new Point3DCollection(positions);
                wire.LastFrame = frame; wire.HasFrame = true;
            }
        }
        static GeometryModel3D TranslucentModel(GeometryModel3D model, Dictionary<Material, Material> cache)
        {
            return new GeometryModel3D(model.Geometry, TranslucentMaterial(model.Material, cache))
            {
                BackMaterial = TranslucentMaterial(model.BackMaterial, cache),
                Transform = model.Transform
            };
        }

        static Material TranslucentMaterial(Material material, Dictionary<Material, Material> cache)
        {
            if (material == null) return null;
            Material result;
            if (cache.TryGetValue(material, out result)) return result;
            var group = material as MaterialGroup;
            if (group != null)
            {
                var translucent = new MaterialGroup();
                foreach (var child in group.Children) translucent.Children.Add(TranslucentMaterial(child, cache));
                result = translucent;
            }
            else
            {
                result = material.Clone();
                var diffuse = result as DiffuseMaterial;
                var emissive = result as EmissiveMaterial;
                var specular = result as SpecularMaterial;
                var brush = diffuse != null ? diffuse.Brush : emissive != null ? emissive.Brush : specular != null ? specular.Brush : null;
                if (brush != null) brush.Opacity *= 0.32;
            }
            result.Freeze();
            cache.Add(material, result);
            return result;
        }

        void UpdateViewportGuides()
        {
            viewportGuides.Children.Clear();
            if (showFloorGrid.IsChecked != true && showSceneAxes.IsChecked != true && showOrigin.IsChecked != true) return;
            double floor = vehicle == null ? 0 : vehicle.Levels.Values.First().Min(piece => piece.Model.Bounds.Z) - 0.01;
            var origin = vehicle == null ? new Point3D() : new Point3D(vehicle.Center.X, vehicle.Center.Y, floor);
            int divisions = (int)gridExtent.Value;
            double spacing = gridScale.Value, extent = divisions * spacing;
            const double width = 0.005;
            var strips = new MeshGeometry3D();
            if (showFloorGrid.IsChecked == true)
            {
                for (int i = -divisions; i <= divisions; i++)
                {
                    AddGuideStrip(strips, origin + new Vector3D(-extent, i * spacing, 0), new Vector3D(2 * extent, 0, 0), new Vector3D(0, width, 0));
                    AddGuideStrip(strips, origin + new Vector3D(i * spacing, -extent, 0), new Vector3D(0, 2 * extent, 0), new Vector3D(width, 0, 0));
                }
                AddGuide(strips, Color.FromRgb(90, 90, 90), true);
            }
            if (showOrigin.IsChecked == true)
            {
                var marker = new MeshGeometry3D();
                AddGuideStrip(marker, new Point3D(-0.13, 0, 0), new Vector3D(0.26, 0, 0), new Vector3D(0, 0.012, 0));
                AddGuideStrip(marker, new Point3D(0, -0.13, 0), new Vector3D(0, 0.26, 0), new Vector3D(0.012, 0, 0));
                AddGuideStrip(marker, new Point3D(0, 0, -0.13), new Vector3D(0, 0, 0.26), new Vector3D(0.012, 0.012, 0));
                AddGuide(marker, Color.FromRgb(250, 180, 90));
            }
            if (showSceneAxes.IsChecked != true) return;
            origin.Z += 0.002;
            var x = new MeshGeometry3D();
            AddGuideStrip(x, origin + new Vector3D(-extent, 0, 0), new Vector3D(2 * extent, 0, 0), new Vector3D(0, 2 * width, 0));
            if (visibleAxes[0].IsChecked == true) AddGuide(x, Color.FromRgb(168, 70, 81), true);
            var y = new MeshGeometry3D();
            AddGuideStrip(y, origin + new Vector3D(0, -extent, 0), new Vector3D(0, 2 * extent, 0), new Vector3D(2 * width, 0, 0));
            if (visibleAxes[1].IsChecked == true) AddGuide(y, Color.FromRgb(104, 142, 57), true);
            var z = new MeshGeometry3D();
            AddGuideStrip(z, origin, new Vector3D(0, 0, 3), new Vector3D(2 * width, 0, 0));
            AddGuideStrip(z, origin, new Vector3D(0, 0, 3), new Vector3D(0, 2 * width, 0));
            if (visibleAxes[2].IsChecked == true) AddGuide(z, Color.FromRgb(74, 145, 222));
        }

        void AddGuide(MeshGeometry3D mesh, Color color, bool floorGuide = false)
        {
            var brush = new SolidColorBrush(color) { Opacity = floorGuide ? 0.65 : 1 };
            Material material = new EmissiveMaterial(brush);
            var model = new GeometryModel3D(mesh, material) { BackMaterial = material };
            model.Freeze();
            viewportGuides.Children.Add(model);
        }

        static void AddGuideStrip(MeshGeometry3D mesh, Point3D origin, Vector3D length, Vector3D halfWidth)
        {
            int start = mesh.Positions.Count;
            mesh.Positions.Add(origin - halfWidth);
            mesh.Positions.Add(origin + halfWidth);
            mesh.Positions.Add(origin + length + halfWidth);
            mesh.Positions.Add(origin + length - halfWidth);
            mesh.TextureCoordinates.Add(new Point(0, 0)); mesh.TextureCoordinates.Add(new Point(0, 1));
            mesh.TextureCoordinates.Add(new Point(1, 1)); mesh.TextureCoordinates.Add(new Point(1, 0));
            bool reverse = Vector3D.CrossProduct(halfWidth, length).Z < 0;
            foreach (int index in reverse ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(start + index);
        }
    }
}
