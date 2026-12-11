using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        const string ProjectFilter = "Egorika Vehicle Project (*.egvehicle)|*.egvehicle";
        static readonly string RecentPath = StudioPaths.Setting("recent-projects.txt");
        string projectPath;
        static readonly string SessionPath = Path.Combine(StudioPaths.Root, "settings", "session.egvehicle");
        FileStream sessionLock;
        bool closingSession, sessionSavedForClose;

        void StartSessionTracking()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SessionPath));
                sessionLock = new FileStream(SessionPath + ".lock", FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += async (s, e) =>
            {
                if (!tutorialSandbox && !closingSession && !loading && !applyingHistory && vehicle != null) await SaveSessionSnapshot();
            };
            Closed += (s, e) => { timer.Stop(); sessionLock.Dispose(); };
            timer.Start();
            InitializeWheelAutosave();
        }

        Task<bool> SaveSessionSnapshot()
        {
            return tutorialSandbox ? Task.FromResult(true) : sessionLock == null ? Task.FromResult(false) : SaveProjectAsync(false, SessionPath, true);
        }

        void ClearSessionSnapshot()
        {
            if (sessionLock == null) return;
            try { File.Delete(SessionPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        async void CloseWithSession(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (tutorialInPlace)
            {
                if (tutorialLoading || tutorialPackPreparing) { e.Cancel = true; tutorialCloseRequested = tutorialEndRequested = true; return; }
                EndInPlaceTutorial();
            }
            if (sessionSavedForClose || sessionLock == null) return;
            e.Cancel = true;
            if (closingSession) return;
            closingSession = true;
            await Task.Yield();
            while (loading || applyingHistory) await Task.Delay(100);
            bool wheelSaved = await SaveWheelAutosave();
            if (wheelSaved && (vehicle == null || await SaveSessionSnapshot()) ||
                MessageBox.Show(this, Ui.Text("Не удалось сохранить сессию. Всё равно закрыть программу?",
                    "The session could not be saved. Close the application anyway?"), AppName,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                sessionSavedForClose = true;
                Close();
            }
            else closingSession = false;
        }

        async Task<bool> EnsureArchives()
        {
            if (gameTextures != null) return true;
            bool wasLoading = loading;
            loading = true;
            try
            {
                string folder = File.Exists(GameSettings) ? File.ReadAllText(GameSettings).Trim() : null;
                if (String.IsNullOrWhiteSpace(folder) || !File.Exists(Path.Combine(folder, "GTA5.exe"))) folder = ChooseGame();
                if (folder == null) return false;
                status.Text = Ui.Text("Читаю оглавления архивов GTA V…", "Indexing GTA V archives…");
                var archives = await LoadGameArchives(folder);
                // A manual connection may have superseded the background request.
                if (gameTextures == null && String.Equals(gameArchivePath, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                { gameTextures = archives; gameFolder = folder; }
                SaveGameFolder(folder);
                return true;
            }
            catch (Exception ex) { status.Text = ex.Message; return false; }
            finally { loading = wasLoading; }
        }

        async Task ConnectSavedArchives()
        {
            if (gameTextures != null || !File.Exists(GameSettings)) return;
            string folder;
            try { folder = File.ReadAllText(GameSettings).Trim(); }
            catch (IOException) { return; }
            if (!File.Exists(Path.Combine(folder, "GTA5.exe"))) return;
            try
            {
                var archives = await LoadGameArchives(folder);
                if (gameTextures == null && String.Equals(gameArchivePath, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                { gameTextures = archives; gameFolder = folder; }
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }

        static string[] RecentProjects()
        {
            try { return File.Exists(RecentPath) ? File.ReadAllLines(RecentPath).Where(File.Exists).Take(8).ToArray() : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        static void RememberProject(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RecentPath));
                File.WriteAllLines(RecentPath, new[] { path }.Concat(RecentProjects()).Distinct(StringComparer.OrdinalIgnoreCase).Take(8));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void ShowProjectLauncher()
        {
            var launch = new Window { Owner = this, Title = Ui.Text("Проекты", "Projects") + " · " + AppName, Width = 610, Height = 400,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = Icon };
            StudioTheme.Apply(launch);
            var root = new DockPanel { Background = StudioTheme.Background, Margin = new Thickness(20) };
            launch.Content = root;
            var hero = new StackPanel { Background = StudioTheme.Panel, Margin = new Thickness(0, 0, 0, 16) };
            hero.Children.Add(new Image { Source = Icon, Width = 52, Height = 52, Margin = new Thickness(0, 12, 0, 4) });
            hero.Children.Add(new TextBlock { Text = AppName, FontSize = 28, FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 12) });
            DockPanel.SetDock(hero, Dock.Top);
            root.Children.Add(hero);
            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            root.Children.Add(columns);
            var actions = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            columns.Children.Add(actions);
            actions.Children.Add(new TextBlock { Text = Ui.Text("Проект", "Project"), Margin = new Thickness(0, 0, 0, 8) });
            actions.Children.Add(Button(Ui.Text("Создать проект", "New project"), () => { launch.Close(); NewProject(); }));
            actions.Children.Add(Button(Ui.Text("Открыть проект…", "Open project…"), () => { launch.Close(); PickProject(); }));
            if (File.Exists(SessionPath))
                actions.Children.Add(Button(Ui.Text("Восстановить последнюю сессию", "Recover last session"), async () =>
                {
                    launch.Close();
                    if (await OpenProjectAsync(SessionPath, false, true)) status.Text = Ui.Text("Предыдущая сессия восстановлена.", "Previous session restored.");
                    else MessageBox.Show(this, status.Text, AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
                }));
            var recentColumn = new DockPanel { Margin = new Thickness(10, 0, 0, 0) };
            Grid.SetColumn(recentColumn, 1);
            columns.Children.Add(recentColumn);
            var recentTitle = new TextBlock { Text = Ui.Text("Недавние проекты", "Recent projects"), Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(recentTitle, Dock.Top);
            recentColumn.Children.Add(recentTitle);
            var recent = new StackPanel();
            recentColumn.Children.Add(new ScrollViewer { Content = recent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var paths = RecentProjects();
            if (paths.Length == 0) recent.Children.Add(new TextBlock { Text = Ui.Text("Пока нет сохранённых проектов", "No saved projects yet") });
            foreach (string path in paths)
            {
                var item = Button(Path.GetFileNameWithoutExtension(path), () => { launch.Close(); OpenProject(path); });
                item.ToolTip = path;
                recent.Children.Add(item);
            }
            launch.ShowDialog();
        }

        async void NewProject()
        {
            if (loading) return;
            if (vehicle != null && MessageBox.Show(this, Ui.Text("Создать новый проект и закрыть текущий?",
                "Create a new project and close the current one?"), AppName, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            if (!await SaveSourceDraft()) return;
            CloseTuningEditor();
            ClearSessionSnapshot();
            projectPath = null;
            currentNormal = null; currentHigh = null; currentDictionaries = null;
            autoCarcols = null; sourceArchives = null; packageFolder = null; metadataFiveM = false;
            projectParts.Clear(); projectVariations = null; manualLiveryPath = null;
            ClosePlatePopup(false);
            vehicle = null;
            ResetMetadataSession();
            ResetWheelSettings();
            sourceScope = null; UpdateSourceControls();
            ResetPlateSettings(false);
            ResetStanceSettings();
            wireMeshes.Clear(); tuningChoices.Clear(); hidden.Clear(); controls.Clear(); boneParents.Clear();
            isolatedBone = null; isolatedTuning = null; isolatedCenter = null; previousLod = null;
            tree.Items.Clear(); tuningTree.Items.Clear(); levels.Items.Clear(); scene.Children.Clear();
            spawnColors.ItemsSource = null; liveries.ItemsSource = null;
            paintFinishes.Clear(); foreach (var field in paintFields.Values) field.Clear(); UpdatePaintFinishButtons();
            renderMode.SelectedIndex = 3;
            xray.IsChecked = showViewportInfo.IsChecked = false;
            showFloorGrid.IsChecked = showSceneAxes.IsChecked = true;
            showStatistics.IsChecked = showOrigin.IsChecked = showSky.IsChecked = false;
            showHoverOutline.IsChecked = true;
            RestoreCharacter(null);
            for (int i = 0; i < visibleAxes.Length; i++) visibleAxes[i].IsChecked = i < 2;
            gridScale.Value = 1;
            gridExtent.Value = 8;
            viewportInfo.Visibility = Visibility.Collapsed;
            outlineModels.Clear(); DrawTuningOutline();
            environmentChoice.SelectedIndex = 0;
            clock.Value = 780; reflect.Value = 0.45;
            aoEnabled.IsChecked = true; hideChildren.IsChecked = false;
            projection.IsChecked = false;
            ResetCamera();
            Title = AppName;
            status.Text = Ui.Text("Новый проект. Выберите модель в меню Import.", "New project. Select a model from Import.");
            RefreshScene();
            UpdateAreaCopies();
        }

        void PickProject()
        {
            if (loading) return;
            var dialog = new OpenFileDialog { Filter = ProjectFilter };
            if (dialog.ShowDialog(this) == true) OpenProject(dialog.FileName);
        }

        static XElement Attr(string name, object value) { return new XElement(name, new XAttribute("value", value ?? "")); }
        static string ReadAttr(XElement element, string name)
        {
            var node = element.Element(name);
            return node == null ? null : (string)node.Attribute("value");
        }

        static int IntAttr(XElement element, string name, int fallback)
        {
            int value;
            return Int32.TryParse(ReadAttr(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        static double DoubleAttr(XElement element, string name, double fallback)
        {
            double value;
            return Double.TryParse(ReadAttr(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !Double.IsNaN(value) && !Double.IsInfinity(value) ? value : fallback;
        }

        async void SaveProject(bool saveAs) { await SaveProjectAsync(saveAs, null); }

        async Task<bool> SaveProjectAsync(bool saveAs, string explicitPath, bool recovery = false)
        {
            if (loading || vehicle == null)
            {
                status.Text = Ui.Text("Для сохранения сначала откройте модель.", "Open a vehicle before saving a project.");
                return false;
            }
            string destination = explicitPath ?? projectPath;
            if (destination == null || saveAs)
            {
                var dialog = new SaveFileDialog { Filter = ProjectFilter, DefaultExt = ".egvehicle",
                    FileName = Path.GetFileNameWithoutExtension(currentNormal) + ".egvehicle" };
                if (dialog.ShowDialog(this) != true) return false;
                destination = dialog.FileName;
            }
            string temporary = destination + "." + Guid.NewGuid().ToString("N").Substring(0, 12) + ".recovery.egvehicle";
            string stage = "Commit editor values";
            bool archiveReady = false;
            int commitRetries = 0;
            try
            {
                if(String.IsNullOrWhiteSpace(currentNormal)||!File.Exists(currentNormal))throw new FileNotFoundException("The vehicle source is unavailable; the existing project was not replaced.",currentNormal);
                if (!ReadyEditor()) return false;
                while(showCharacter.IsChecked==true&&characterLoading&&characterLoadTask!=null){loading=true;await characterLoadTask;loading=false;}
                if (!CommitWheelEdits()) return false;
                if (!CommitMetadataEdits()) return false;
                EnsureVehicleMetadata(); SyncMetadataToTuning();
                PrepareKitVariations(false);
                var textureSource = gameTextures ?? sourceArchives;
                if (textureSource != null)
                {
                    stage = "Collect portable textures";
                    loading = true;
                    string textureFolder = StudioPaths.Setting("portable-textures"); Directory.CreateDirectory(textureFolder);
                    string modelName = Path.GetFileNameWithoutExtension(currentNormal);
                    var originalTextures = currentDictionaries ?? new string[0];
                    string texturePath = await Task.Run(() => vehicle.SavePortableTextures(Path.Combine(textureFolder, modelName + ".ytd"), originalTextures));
                    if (texturePath != null) currentDictionaries = (currentDictionaries ?? new string[0]).Where(path => !Path.GetFileName(path).Equals(Path.GetFileName(texturePath), StringComparison.OrdinalIgnoreCase)).Concat(new[] { texturePath }).ToArray();
                }
                stage = "Capture project state";
                var draft = tuningEditor.CaptureProject();
                if (draft == null) return false;
                string normal = currentNormal, high = currentHigh;
                string[] ytd = currentDictionaries ?? new string[0];
                string originalPackage = packageFolder;
                var root = new XElement("EgorikaVehicleProject", new XAttribute("version", 1),
                    Attr("metadataProfile", IsFiveMMetadata ? "fivem" : "gta"),
                    Attr("lod", IsIsolated ? previousLod : levels.SelectedItem), Attr("render", renderMode.SelectedIndex), Attr("time", clock.Value),
                    Attr("xray", xray.IsChecked == true), Attr("grid", showFloorGrid.IsChecked == true),
                    Attr("axes", showSceneAxes.IsChecked == true), Attr("viewportInfo", showViewportInfo.IsChecked == true),
                    Attr("statistics", showStatistics.IsChecked == true), Attr("origin", showOrigin.IsChecked == true),
                    Attr("sky", showSky.IsChecked == true), Attr("hoverOutline", showHoverOutline.IsChecked == true),
                    Attr("axisMask", String.Concat(visibleAxes.Select(axis => axis.IsChecked == true ? "1" : "0"))),
                    Attr("gridScale", gridScale.Value), Attr("gridExtent", gridExtent.Value),
                    Attr("reflections", reflect.Value), Attr("environment", environmentChoice.SelectedIndex),
                    Attr("ao", aoEnabled.IsChecked == true), Attr("children", hideChildren.IsChecked == true),
                    Attr("projection", projection.IsChecked == true), Attr("yaw", yaw), Attr("pitch", pitch),
                    Attr("distance", IsIsolated ? previousDistance : distance),
                    Attr("free", freeCamera.IsChecked == true), Attr("flyYaw", flyYaw), Attr("flyPitch", flyPitch),
                    Attr("flyX", freePosition.X), Attr("flyY", freePosition.Y), Attr("flyZ", freePosition.Z),
                    Attr("unbound", hideUnboundGeometry),
                    Attr("panX", orbitPan.X), Attr("panY", orbitPan.Y), Attr("panZ", orbitPan.Z), Attr("game", gameTextures != null),
                    Attr("rpf", sourceArchives == null ? null : sourceArchives.OriginRpf),
                    Attr("versionPath", sourceArchives == null ? null : sourceArchives.SelectedPath),
                    Attr("package", originalPackage),
                    Attr("livery", liveries.SelectedItem == null ? null : ((LiveryOption)liveries.SelectedItem).Model),
                    CapturePlateSettings(),
                    CaptureCharacter(),
                    CaptureSourceContext(),
                    CaptureWheelSettings(),
                    CaptureStanceSettings(),
                    legacyVehicleLights == null ? null : new XElement(legacyVehicleLights),
                    new XElement("colors", paintFields.Select(field => new XElement("color", new XAttribute("layer", field.Key), field.Key == 1 || field.Key == 2 ? new XAttribute("finish", ChannelFinish(field.Key)) : null, field.Value.Text))),
                    new XElement("hidden", hidden.Select(tag => new XElement("bone", tag))),
                    new XElement("enabled", tuningChoices.Values.Where(choice => choice.Enabled).Select(choice =>
                        new XElement("part", Array.IndexOf(tuningEditor.PreviewParts, choice.Part)))),
                    CaptureAreaLayout(), CaptureWorkspaceLibrary(),
                    draft, vehicleMetadata == null ? null : new XElement("comparisonVariations", new XAttribute("empty", vehicleMetadata.OriginalVariations == null), vehicleMetadata.OriginalVariations == null ? null : vehicleMetadata.OriginalVariations.ToString(SaveOptions.DisableFormatting)));
                if (recovery) root.Add(Attr("sessionProject", projectPath));
                string[] partPaths = tuningEditor.PreviewParts.Select(part => part.FilePath).ToArray();
                string[] support = LocalProjectParts().ToArray();
                string[] characterAssets=CurrentCharacterAssets();
                string manualLivery = manualLiveryPath;
                string plateImagePath = customPlatePath;
                string fittedWheel = wheelFile;
                string[] fittedWheelTextures = wheelTextures;
                string[] wheelAssets = WheelProjectAssets().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(String.IsNullOrWhiteSpace(normal))throw new InvalidDataException("The project has no vehicle source.");
                string variations = projectVariations ?? Path.Combine(Path.GetDirectoryName(normal), "carvariations.meta");
                if(projectVariations==null&&!File.Exists(variations))variations=null;
                var variationsDraft = vehicleMetadata == null ? null : vehicleMetadata.VariationExport(true);
                loading = true;
                stage = "Write project archive";
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
                    {
                        int number = 0;
                        Func<string, string> store = path =>
                        {
                            if (String.IsNullOrWhiteSpace(path)) return "";
                            if(!File.Exists(path))throw new FileNotFoundException("Project asset is unavailable; the existing project was not replaced.",path);
                            string name = "assets/" + (++number).ToString(CultureInfo.InvariantCulture) + "/" + Path.GetFileName(path);
                            zip.CreateEntryFromFile(path, name, CompressionLevel.NoCompression);
                            return name;
                        };
                        string variationAsset = "";
                        if (variationsDraft != null) { variationAsset = "assets/" + (++number).ToString(CultureInfo.InvariantCulture) + "/carvariations.meta"; using (var output = zip.CreateEntry(variationAsset, CompressionLevel.Optimal).Open()) variationsDraft.Save(output); }
                        else variationAsset = store(variations);
                        root.Add(Attr("model", store(normal)), Attr("high", store(high)), Attr("variations", variationAsset), Attr("manualLivery", store(manualLivery)), Attr("plateImage", store(plateImagePath)),
                            Attr("wheelModel", store(fittedWheel)), new XElement("wheelTextures", fittedWheelTextures.Select(path => Attr("file", store(path)))),
                            new XElement("wheelAssets", wheelAssets.Select(path => new XElement("file", new XAttribute("source", OriginalWheelAssetPath(path)), new XAttribute("value", store(path))))),
                            new XElement("textures", ytd.Select(path => Attr("file", store(path)))),
                            new XElement("partAssets", partPaths.Select(path => Attr("file", store(path)))),
                            new XElement("support", support.Select(path => Attr("file", store(path)))),new XElement("characterAssets",characterAssets.Select(path=>Attr("file",store(path)))));
                        var entry = zip.CreateEntry("project.xml", CompressionLevel.Optimal);
                        using (var output = entry.Open()) new XDocument(root).Save(output);
                    }
                    using(var verify=ZipFile.OpenRead(temporary)){ProjectArchive.Inspect(verify);ValidateProjectState(ProjectArchive.Manifest(verify.GetEntry("project.xml")));foreach(var xml in verify.Entries.Where(entry=>entry.FullName!="project.xml"&&ProjectArchive.IsXml(entry.FullName)))using(var stream=xml.Open())ProjectArchive.ReadXml(stream,ProjectArchive.XmlLimit);}
                    archiveReady = true;
                    stage = "Replace project file";
                    commitRetries = ProjectStorage.Commit(temporary, destination);
                });
                if (commitRetries != 0) StudioDiagnostics.ProjectSave("Completed", destination, temporary, null, commitRetries);
                if (!recovery)
                {
                    projectPath = destination;
                    if (explicitPath == null) RememberProject(destination);
                    Title = AppName + " · " + Path.GetFileNameWithoutExtension(destination);
                    status.Text = Ui.Text("Проект сохранён: ", "Project saved: ") + destination;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (ex.Data.Contains("ProjectCommitRetries")) commitRetries = (int)ex.Data["ProjectCommitRetries"];
                StudioDiagnostics.ProjectSave(stage, destination, temporary, ex, commitRetries);
                string message = Ui.Text("Не удалось сохранить проект: ", "Could not save the project: ") + ex.Message;
                if (archiveReady && File.Exists(temporary)) message += Environment.NewLine +
                    Ui.Text("Готовая копия для восстановления: ", "A complete recovery copy is available: ") + temporary;
                if (recovery) System.Diagnostics.Trace.TraceWarning("Session snapshot: " + message);
                else status.Text = message;
                return false;
            }
            finally
            {
                loading = false;
                try { if (!archiveReady && File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { }
            }
        }

        // Pass through old experimental preview preferences as inert project data.
        XElement legacyVehicleLights;
        string projectVariations;
        Dictionary<string, string> projectParts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> LocalProjectParts()
        {
            var parts = tuningEditor.PreviewParts;
            var names = new HashSet<string>(parts.Select(part => part.Model).Concat(parts.SelectMany(part => TuningEditor.Names(part.Linked))),
                StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new[] { Path.GetDirectoryName(currentNormal),
                tuningEditor.ImportedPath == null ? null : Path.GetDirectoryName(tuningEditor.ImportedPath), packageFolder };
            foreach (var path in projectParts.Values)
                if (!String.IsNullOrWhiteSpace(path) && seen.Add(path)) yield return path;
            foreach (string folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string path in Directory.EnumerateFiles(folder, "*.yft",
                    folder == packageFolder ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                    if (names.Contains(Path.GetFileNameWithoutExtension(path)) && seen.Add(path)) yield return path;
        }

        sealed class ProjectLoad
        {
            public XElement Root;
            public string Model, High, Variations, ManualLivery, PlateImage, WheelModel;
            public string[] Textures, Parts, Support, WheelTextures, WheelAssets, CharacterAssets;
            public Dictionary<string, string> WheelAssetOrigins;
        }

        static ProjectLoad ExtractProject(string path, string directory, List<string> created)
        {
            bool owned=false;try
            {
            if(Directory.Exists(directory)||File.Exists(directory))throw new InvalidDataException("Extraction requires a new staging folder.");
            using (var zip = ZipFile.OpenRead(path))
            {
                ProjectArchive.Inspect(zip);
                var root=ProjectArchive.Manifest(zip.GetEntry("project.xml"));
                if (root.Name != "EgorikaVehicleProject" || (int?)root.Attribute("version") != 1)
                    throw new InvalidDataException(Ui.Text("Версия проекта не поддерживается.", "Unsupported project version."));
                ValidateProjectState(root);
                Directory.CreateDirectory(directory);owned=true;
                created.Add(directory);
                var extracted=new Dictionary<string,string>(StringComparer.Ordinal);
                Func<string, string> extract = value =>
                {
                    if (String.IsNullOrEmpty(value)) return null;
                    string existing;if(extracted.TryGetValue(value,out existing))return existing;
                    var pieces = value.Split('/');
                    int number;
                    if (pieces.Length != 3 || pieces[0] != "assets" ||
                        !Int32.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out number) ||
                        Path.GetFileName(pieces[2]) != pieces[2] || pieces[2] == "." || pieces[2] == ".." ||
                        pieces[2].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw new InvalidDataException("Invalid project asset path.");
                    var entry = zip.GetEntry(value);
                    if (entry == null) throw new InvalidDataException("Missing project asset: " + value);
                    var folder = Path.Combine(directory, number.ToString(CultureInfo.InvariantCulture));
                    if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); created.Add(folder); }
                    var file = Path.Combine(folder, pieces[2]);
                    long limit=ProjectArchive.IsXml(value)?ProjectArchive.XmlLimit:ProjectArchive.AssetLimit;
                    using(var input=entry.Open())using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))ProjectArchive.Copy(input,output,limit,entry.Length);
                    if(ProjectArchive.IsXml(value))using(var input=File.OpenRead(file))ProjectArchive.ReadXml(input,limit);
                    extracted[value]=file;
                    return file;
                };
                Func<string, string[]> files = name => root.Element(name) == null ? new string[0] :
                    root.Element(name).Elements("file").Select(item => extract((string)item.Attribute("value"))).ToArray();
                var wheelAssetItems = root.Element("wheelAssets") == null ? new XElement[0] : root.Element("wheelAssets").Elements("file").ToArray();
                var wheelAssets = wheelAssetItems.Select(item => extract((string)item.Attribute("value"))).ToArray();
                var wheelOrigins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int index = 0; index < wheelAssetItems.Length; index++)
                {
                    string original = (string)wheelAssetItems[index].Attribute("source");
                    if (!String.IsNullOrWhiteSpace(original)) wheelOrigins[original] = wheelAssets[index];
                }
                return new ProjectLoad { Root = root, Model = extract(ReadAttr(root, "model")), High = extract(ReadAttr(root, "high")),
                    Variations = extract(ReadAttr(root, "variations")), ManualLivery = extract(ReadAttr(root, "manualLivery")), PlateImage = extract(ReadAttr(root, "plateImage")),
                    WheelModel = extract(ReadAttr(root, "wheelModel")), WheelTextures = files("wheelTextures"), WheelAssets = wheelAssets, WheelAssetOrigins = wheelOrigins,
                    Textures = files("textures"), Parts = files("partAssets"), Support = files("support"), CharacterAssets=files("characterAssets") };
            }
            }catch{if(owned)ProjectArchive.Cleanup(directory);throw;}
        }

        async void OpenProject(string path)
        {
            if (!await SaveSourceDraft()) return;
            await OpenProjectAsync(path, true);
        }

        async Task<bool> OpenProjectAsync(string path, bool remember, bool recovery = false)
        {
            if (loading) return false;
            loading = true;projectSwitching=true;bool wasEnabled=IsEnabled;IsEnabled=false;
            ProjectSwitch transaction=null;bool committed=false;
            var previousGame=gameTextures;string previousGameFolder=gameFolder;GameTextures selectedSource=null;string previousSelection=null;
            string directory=null;
            status.Text = Ui.Text("Открываю проект…", "Opening project…");
            var created = new List<string>();
            try
            {
                directory = Path.Combine(Path.GetTempPath(), "EgorikaVehicle-" + Guid.NewGuid().ToString("N"));
                var data = await Task.Run(() => ExtractProject(path, directory, created));
                var root = data.Root;
                if (data.Model == null) throw new InvalidDataException(Ui.Text("В проекте нет модели.", "The project has no vehicle."));
                if (ReadAttr(root, "game") == "true" && gameTextures == null)
                {
                    await ConnectSavedArchives();
                }
                string rpf = ReadAttr(root, "rpf");
                var source = !String.IsNullOrWhiteSpace(rpf) && File.Exists(rpf)
                    ? sourceArchives != null && String.Equals(sourceArchives.OriginRpf, rpf, StringComparison.OrdinalIgnoreCase)
                        ? sourceArchives : await Task.Run(() => GameTextures.OpenRpf(rpf)) : gameTextures;
                if(source!=null){selectedSource=source;previousSelection=source.SelectedPath;}
                if (source != null) source.SelectVersion(ReadAttr(root, "versionPath"));
                var textures = data.Textures.Where(File.Exists).ToArray();
                var model = await Task.Run(() => new Vehicle(data.Model, data.High, textures, gameTextures ?? source, source));
                transaction=BeginProjectSwitch();
                CloseTuningEditor();
                sourceArchives = source;
                packageFolder = Directory.Exists(ReadAttr(root, "package")) ? ReadAttr(root, "package") : null;
                autoCarcols = null;
                projectVariations = data.Variations;
                projectParts = data.Support.Where(File.Exists).GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
                foreach (var field in paintFields.Values) field.Clear();
                Load(data.Model, data.High, textures, model, null, data.Variations);
                metadataFiveM = metadataFiveM || ReadAttr(root, "metadataProfile") == "fivem" || !String.IsNullOrEmpty(ReadAttr(root, "package"));
                if(ProjectOpenCheckpoint!=null)ProjectOpenCheckpoint("model");
                if (vehicle != model) throw new InvalidDataException("The vehicle could not be restored.");
                projectCharacterAssets=data.CharacterAssets;characterEpoch++;
                EnsureTuningEditor(null);
                tuningEditor.RestoreProject(root.Element("editor"), data.Parts, directory);
                var comparisonVariations = root.Element("comparisonVariations"); if (comparisonVariations != null) EnsureVehicleMetadata().OriginalVariations = (bool?)comparisonVariations.Attribute("empty") == true ? null : MetadataDiff.ReadBaseline(comparisonVariations);
                PopulateProjectLiveries();
                await RestoreWheelSettings(root, data.WheelModel, data.WheelTextures, data.WheelAssets, data.WheelAssetOrigins);
                RestorePlateSettings(root, data.PlateImage);
                RestoreStanceSettings(root.Element("stance"));
                RestoreView(root);
                legacyVehicleLights = root.Element("vehicleLights") == null ? null : new XElement(root.Element("vehicleLights"));
                clock.Value = DoubleAttr(root, "time", 780); renderMode.SelectedIndex = (int)DoubleAttr(root, "render", 3);
                await RestoreSourceContext(root);
                if(ProjectOpenCheckpoint!=null)ProjectOpenCheckpoint("restored");
                ResetEditHistory();
                if (File.Exists(data.ManualLivery)) LoadManualLivery(data.ManualLivery);
                string original = recovery ? ReadAttr(root, "sessionProject") : path;
                projectPath = String.IsNullOrWhiteSpace(original) ? null : original;
                Title = AppName + " · " + Path.GetFileNameWithoutExtension(projectPath ?? data.Model);
                transaction.Commit();committed=true;
                if (remember) RememberProject(path);
                return true;
            }
            catch (Exception ex)
            {
                try{if(transaction!=null)transaction.Rollback();}
                catch(Exception rollback){ex=new AggregateException("Project open failed and rollback could not finish.",ex,rollback);}
                gameTextures=previousGame;gameFolder=previousGameFolder;if(selectedSource!=null)selectedSource.SelectVersion(previousSelection);
                status.Text = Ui.Text("Ошибка проекта: ", "Project error: ") + ex.Message;
                return false;
            }
            finally
            {
                if(committed)previewFolders.AddRange(created.AsEnumerable().Reverse());
                else if(created.Count>0)try{ProjectArchive.Cleanup(directory);}catch(Exception cleanup){System.Diagnostics.Trace.TraceWarning("Project staging cleanup: "+cleanup.Message);}
                loading = false;projectSwitching=false;IsEnabled=wasEnabled;
            }
        }

        void PopulateProjectLiveries()
        {
            var options = new List<LiveryOption> { new LiveryOption { Label = Ui.Text("Без ливреи", "No livery") } };
            options.AddRange(tuningEditor.PreviewParts.Where(part => part.Type == "VMT_LIVERY_MOD")
                .Select(part => new LiveryOption { Label = part.Model, Model = part.Model }));
            liveries.ItemsSource = options;
            liveries.SelectedIndex = 0;
        }

        void RestoreView(XElement root)
        {
            renderMode.SelectedIndex = Math.Max(0, Math.Min(3, IntAttr(root, "render", 3)));
            xray.IsChecked = ReadAttr(root, "xray") == "true";
            showFloorGrid.IsChecked = ReadAttr(root, "grid") == "true";
            showSceneAxes.IsChecked = ReadAttr(root, "axes") == "true";
            showViewportInfo.IsChecked = ReadAttr(root, "viewportInfo") == "true";
            showStatistics.IsChecked = ReadAttr(root, "statistics") == "true";
            showOrigin.IsChecked = ReadAttr(root, "origin") == "true";
            showSky.IsChecked = ReadAttr(root, "sky") == "true";
            showHoverOutline.IsChecked = ReadAttr(root, "hoverOutline") != "false";
            RestoreCharacter(root.Element("character"));
            string axisMask = ReadAttr(root, "axisMask") ?? "";
            for (int i = 0; i < visibleAxes.Length; i++)
                visibleAxes[i].IsChecked = i >= axisMask.Length || axisMask[i] != '0';
            gridScale.Value = DoubleAttr(root, "gridScale", 1);
            gridExtent.Value = DoubleAttr(root, "gridExtent", 8);
            clock.Value = DoubleAttr(root, "time", 780);
            reflect.Value = DoubleAttr(root, "reflections", 0.45);
            environmentChoice.SelectedIndex = Math.Max(0, Math.Min(environmentChoice.Items.Count - 1, IntAttr(root, "environment", 0)));
            aoEnabled.IsChecked = ReadAttr(root, "ao") == "true";
            hideChildren.IsChecked = ReadAttr(root, "children") == "true";
            projection.IsChecked = ReadAttr(root, "projection") == "true";
            var lod = ReadAttr(root, "lod");
            if (levels.Items.Contains(lod)) levels.SelectedItem = lod;
            paintFinishes.Clear();
            var colors = root.Element("colors");
            if (colors != null)
                foreach (var color in colors.Elements("color"))
                {
                    TextBox field;
                    if (paintFields.TryGetValue((int?)color.Attribute("layer") ?? 0, out field))
                    {
                        field.Text = color.Value; PaintFinish finish;
                        int layer = (int)color.Attribute("layer");
                        if ((layer == 1 || layer == 2) && Enum.TryParse((string)color.Attribute("finish"), true, out finish) && Enum.IsDefined(typeof(PaintFinish), finish)) paintFinishes[layer] = finish;
                    }
                }
            ApplyPaint();
            var bones = root.Element("hidden");
            if (bones != null)
                foreach (var bone in bones.Elements("bone"))
                {
                    CheckBox box;
                    if (controls.TryGetValue((int)bone, out box)) box.IsChecked = false;
                }
            hideUnboundGeometry = ReadAttr(root, "unbound") == "true";
            string livery = ReadAttr(root, "livery");
            if (!String.IsNullOrEmpty(livery))
            {
                var option = liveries.Items.OfType<LiveryOption>().FirstOrDefault(item => item.Model == livery);
                if (option != null) liveries.SelectedItem = option;
            }
            var parts = tuningEditor.PreviewParts;
            var enabled = root.Element("enabled");
            var failures = new List<string>();
            if (enabled != null)
                foreach (var item in enabled.Elements("part"))
                {
                    int index = (int)item;
                    if (index < 0 || index >= parts.Length) continue;
                    try { PreviewTuning(parts[index], parts, tuningEditor.ImportedPath); }
                    catch (Exception ex) { failures.Add(ex.Message); }
                }
            if (root.Element("workspaces") != null) RestoreWorkspaceLibrary(root.Element("workspaces"));
            else RestoreAreaLayout(root.Element("layout"));
            yaw = DoubleAttr(root, "yaw", 0.85);
            pitch = ClampOrbitPitch(DoubleAttr(root, "pitch", 0.28));
            distance = Math.Max(0.15, DoubleAttr(root, "distance", vehicle.Radius * 2.9));
            orbitPan = new Vector3D(DoubleAttr(root, "panX", 0), DoubleAttr(root, "panY", 0), DoubleAttr(root, "panZ", 0));
            MoveCamera();
            if (ReadAttr(root, "free") == "true")
            {
                freeCamera.IsChecked = true;
                flyYaw = DoubleAttr(root, "flyYaw", flyYaw);
                flyPitch = ClampPitch(DoubleAttr(root, "flyPitch", flyPitch));
                freePosition = new Point3D(DoubleAttr(root, "flyX", freePosition.X), DoubleAttr(root, "flyY", freePosition.Y),
                    DoubleAttr(root, "flyZ", freePosition.Z));
                MoveCamera();
            }
            RefreshScene();
            if (failures.Count > 0) status.Text = String.Join(" · ", failures);
        }
        static void CompleteProjectCheck(Func<Task> action)
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var previous = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            try
            {
                var task = action();
                var frame = new System.Windows.Threading.DispatcherFrame();
                task.ContinueWith(result => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                task.GetAwaiter().GetResult();
            }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previous); }
        }

        static void CheckProjectRoundTrip(string normal, string high, string[] textures, GameTextures archives)
        {
            string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".egvehicle");
            var before = new Viewer { gameTextures = archives };
            var after = new Viewer { gameTextures = archives };
            try
            {
                before.Load(normal, high, textures);
                var plateFixture = Path.Combine(Path.GetTempPath(), "EgorikaPlate-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(plateFixture);
                before.previewFolders.Add(plateFixture);
                before.customPlatePath = Path.Combine(plateFixture, "custom.png");
                var plateBitmap = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
                    new byte[] { 40, 90, 170, 255, 20, 50, 70, 128 }, 8);
                plateBitmap.Freeze();
                var plateEncoder = new PngBitmapEncoder();
                plateEncoder.Frames.Add(BitmapFrame.Create(plateBitmap));
                using (var output = File.Create(before.customPlatePath)) plateEncoder.Save(output);
                before.customPlateImage = ReadPlateBackground(before.customPlatePath);
                before.plateText = "EVS 0310";
                before.selectedPlateStyle = before.vehicle.PlateStyles().First(style => style.Name == "plate02");
                before.vehicle.SetPlatePreview(before.selectedPlateStyle, before.plateText, before.customPlateImage);
                var savedPlate = PlateImageBytes(before.vehicle.PlateImage);
                before.paintFields[1].Text = "#287B91";
                before.SetPreviewFinish(1, PaintFinish.Matte); before.SetPreviewFinish(2, PaintFinish.Metal);
                before.ApplyPaint();
                before.levels.SelectedItem = "Medium";
                before.clock.Value = 430;
                before.renderMode.SelectedIndex = 2;
                before.projection.IsChecked = true;
                before.EnsureTuningEditor(null);
                if (archives != null)
                {
                    var selected = before.tuningEditor.PreviewParts.First(part => part.Model == "sent5_splt_0");
                    before.PreviewTuning(selected, before.tuningEditor.PreviewParts, before.tuningEditor.ImportedPath);
                }
                if (!before.tuningEditor.ImportPart(normal)) throw new InvalidOperationException("Project import fixture failed.");
                var kit = before.tuningEditor.ExportVehicleDocument(606, "606_sentinel5_modkit").Descendants("Kits").Single().Element("Item");
                var existingStats = kit.Element("statMods");
                var editedRows = existingStats.Elements("Item").Select(item =>
                    new TuningEditor.AdvancedRow(item, new[] { "modifier" })).ToArray();
                editedRows[0]["modifier"] = "125";
                var advancedStats = TuningEditor.BuildAdvancedSection(existingStats, editedRows);
                var advancedSlots = new XElement(kit.Element("slotNames"));
                advancedSlots.Elements("Item").First().SetElementValue("name", "TOP_TEST");
                before.tuningEditor.SaveAdvancedSections(advancedStats, advancedSlots);
                before.SwapPanes(before.panes[0], before.panes[2]);
                before.SplitArea(before.panes[3], false, 0.5);
                before.ChangeAreaEditor(before.panes.Last(), "stance");
                before.frontStance = new AxleStance { Camber = -4.5, Offset = 0.02 };
                before.rearStance = new AxleStance { Camber = -2, Offset = 0.04 };
                before.wheelDiameter = 1.1; before.wheelWidth = 1.3; before.suspensionHeight = 0.08;

                var metadata = before.EnsureVehicleMetadata();
                metadata.Fields(false, "lightSettings").Single().Value = "230";
                if (metadata.Light == null) metadata.CreateLight(false);
                metadata.Fields(true, "headLight").Single(field => field.Node.Name == "color").Value = "00CC8833";
                metadata.Fields(true, "headLight").Single(field => field.Node.Name == "intensity").Value = "6.25";
                metadata.Variation.Add(new XElement("projectTestExtension", "preserved"));
                before.tuningEditor.SetKitSettings(778, "778_sentinel5_modkit", "MKT_SPECIAL");
                before.PrepareKitVariations(false);
                before.legacyVehicleLights = new XElement("vehicleLights", new XAttribute("headlights", 2), new XAttribute("coronaCenters", true));
                var savedVehicleLights = new XElement(before.legacyVehicleLights);
                before.characterArchive=SeatingCheckArchive();if(before.characterArchive!=null){before.characterPed=GamePedPose.FemalePed;before.characterSeatsInitialized=true;foreach(string seat in before.CharacterSeats().Take(2))before.characterSeats.Add(seat);CheckLoadCharacter(before);}
                var savedCharacter=before.CaptureCharacter();
                var savedVariationDraft = metadata.VariationExport(true);
                var savedVariationSource = metadata.OriginalVariations == null ? null : new XDocument(metadata.OriginalVariations);
                var savedCarcolsSource = before.tuningEditor.ComparisonSource == null ? null : new XDocument(before.tuningEditor.ComparisonSource);
                var savedLightsDraft = new XElement(metadata.Lights);

                CompleteProjectCheck(() => before.SaveProjectAsync(false, file));
                if (!File.Exists(file)) throw new InvalidOperationException("Project was not saved: " + before.status.Text);
                File.Delete(before.customPlatePath);
                CompleteProjectCheck(() => after.OpenProjectAsync(file, false));
                if ((savedVariationSource == null) != (after.EnsureVehicleMetadata().OriginalVariations == null) || MetadataDiff.Compare(savedVariationSource, after.EnsureVehicleMetadata().OriginalVariations, "source.meta").Count != 0 ||
                    (savedCarcolsSource == null) != (after.tuningEditor.ComparisonSource == null) || MetadataDiff.Compare(savedCarcolsSource, after.tuningEditor.ComparisonSource, "source.meta").Count != 0)
                    throw new InvalidOperationException("Project round trip changed its original metadata comparison baselines.");
                if(before.characterArchive!=null)
                {
                    CheckLoadCharacter(after);
                    if(after.characterPose==null||after.projectCharacterAssets.Length<5||after.characterPose.Assets.Any(asset=>!after.projectCharacterAssets.Contains(asset))||after.characterArchive!=null)throw new InvalidOperationException("Game character assets were not embedded/restored independently from the project: "+after.characterStatus);
                }
                if (after.plateText != "EVS 0310" || after.selectedPlateStyle == null || after.selectedPlateStyle.Name != "plate02" ||
                    !File.Exists(after.customPlatePath) || !savedPlate.SequenceEqual(PlateImageBytes(after.vehicle.PlateImage)))
                    throw new InvalidOperationException("Project did not embed and restore the custom plate background, text and style. Status: " + after.status.Text + "; text=" + after.plateText + "; style=" + (after.selectedPlateStyle == null ? "null" : after.selectedPlateStyle.Name) + "; asset=" + after.customPlatePath);
                if (after.projectPath != file || after.vehicle == null || after.renderMode.SelectedIndex != 2 ||
                    after.clock.Value != 430 || (string)after.levels.SelectedItem != "Medium" ||
                    after.paintFields[1].Text != "#287B91" || after.projection.IsChecked != true || after.panes[0].Position != 2 ||
                    !File.Exists(after.tuningEditor.PreviewParts.Last().FilePath))
                    throw new InvalidOperationException("Project did not restore its model, settings and assets: " + after.status.Text);
                if (after.panes.Count != 5 || after.panes.Last().Kind != "stance" || after.frontStance.Camber != -4.5 || after.rearStance.Camber != -2 || after.wheelWidth != 1.3 || after.wheelDiameter != 1.1 || after.suspensionHeight != 0.08)
                    throw new InvalidOperationException("Project did not restore a split suspension editor and independent stance settings.");
                if (after.CurrentStancePresetModel() != before.CurrentStancePresetModel()) throw new InvalidOperationException("Opening a project changed the model identity used by suspension presets.");
                var restoredMetadata = after.EnsureVehicleMetadata();
                if (after.ChannelFinish(1) != PaintFinish.Matte || after.ChannelFinish(2) != PaintFinish.Metal) throw new InvalidOperationException("Project did not restore channel paint finishes.");
                if (!XNode.DeepEquals(savedVehicleLights, after.legacyVehicleLights) || !after.tuningEditor.KitSettingsModified || after.tuningEditor.CurrentKitName != "778_sentinel5_modkit") throw new InvalidOperationException("Project lost vehicle-light switches or pending paired modkit export.");
                if(!XNode.DeepEquals(savedCharacter,after.CaptureCharacter()))throw new InvalidOperationException("Project lost seating preview settings.");
                if (!XNode.DeepEquals(savedVariationDraft, restoredMetadata.VariationExport(true)) || !XNode.DeepEquals(savedLightsDraft, restoredMetadata.Lights) || restoredMetadata.LightId != 230) throw new InvalidOperationException("Project did not restore edited carvariations, light references, unknown fields and light settings.");
                var restoredKit = after.tuningEditor.ExportVehicleDocument(606, "606_sentinel5_modkit").Descendants("Kits").Single().Element("Item");
                if (!XNode.DeepEquals(advancedStats, restoredKit.Element("statMods")) ||
                    !XNode.DeepEquals(advancedSlots, restoredKit.Element("slotNames")))
                    throw new InvalidOperationException("Project did not restore advanced carcols edits.");
                if (archives != null && (!after.tuningChoices.ContainsKey("VMT_BUMPER_F") ||
                    after.tuningChoices["VMT_BUMPER_F"].Part.Model != "sent5_splt_0"))
                    throw new InvalidOperationException("Project did not restore active tuning.");
                var draftPart = after.tuningEditor.PreviewParts.Last();
                if (!after.tuningEditor.Unassigned(draftPart) || !after.pendingTuning.Items.Contains(draftPart) ||
                    after.tuningEditor.PreviewXml().Contains("<modelName>" + draftPart.Model + "</modelName>"))
                    throw new InvalidOperationException("Unassigned model was lost or included in exported XML.");
                var parent = after.tuningEditor.PreviewParts.First(part => part.Type == "VMT_BONNET");
                after.tuningEditor.Link(parent, draftPart);
                if (after.tuningEditor.Unassigned(draftPart) || after.pendingTuning.Items.Contains(draftPart) ||
                    !TuningEditor.Names(parent.Linked).Contains(draftPart.Model))
                    throw new InvalidOperationException("Linking did not move the imported model out of the unassigned list.");
                after.tuningEditor.Unlink(parent, draftPart.Model);
                after.tuningEditor.Assign(draftPart, "VMT_ROOF");
                after.xmlPreview.Text = after.tuningEditor.PreviewXml();
                after.SelectTuningPart(draftPart);
                if (!after.xmlPreview.SelectedText.Contains("<type>VMT_ROOF</type>") ||
                    !after.xmlPreview.SelectedText.EndsWith("</Item>") ||
                    after.outlineModels.Count > 0)
                    throw new InvalidOperationException("Selection did not select the XML block independently of hover.");
                after.HoverTuning(draftPart);
                if (after.outlineModels.Count != 0) throw new InvalidOperationException("Hover prepared geometry before the pointer settled.");
                CompleteProjectCheck(async () => { for(int attempt=0;attempt<50&&after.outlineModels.Count==0;attempt++)await System.Threading.Tasks.Task.Delay(20); });
                if (after.outlineModels.Count == 0)
                    throw new InvalidOperationException("Hover did not highlight the tuning geometry.");
                after.HoverTuning(null);
                if (after.outlineModels.Count > 0)
                    throw new InvalidOperationException("Hover highlight remained after leaving the tuning row.");
                after.SetTuningPart(draftPart, true);
                after.SetAllBones(false);
                if (after.scene.Children.OfType<GeometryModel3D>().Any() || after.visibleWindows.Any() ||
                    after.visibleDecals.Any() || after.tuningChecks[draftPart].IsChecked != true)
                    throw new InvalidOperationException("Hide all must hide tuning geometry and retain its fit selection.");
                after.SetAllBones(true);
                foreach (string level in after.levels.Items.Cast<string>().ToArray())
                {
                    after.levels.SelectedItem = level;
                    var meshBones = new HashSet<int>(after.vehicle.Levels[level].Where(piece => ((MeshGeometry3D)piece.Model.Geometry).TriangleIndices.Count >= 3).Select(piece => piece.Bone));
                    if (after.controls.Any(pair => !Object.Equals(pair.Value.Tag, meshBones.Contains(pair.Key) ? "mesh" : "bone"))) throw new InvalidOperationException("Object tree mesh/bone icons do not follow the active LOD geometry.");
                }
                after.levels.SelectedIndex = 0;
                after.selectedTuningPart = null;
                after.renderMode.SelectedIndex = 0;
                if (after.wireMeshes.Count == 0) throw new InvalidOperationException("Wireframe did not generate mesh edges.");
                var wire = (SolidColorBrush)((DiffuseMaterial)after.wireMaterial).Brush;
                var edges = (SolidColorBrush)((DiffuseMaterial)after.wireEdgeMaterial).Brush;
                if (edges.Color != Colors.Black || wire.Color.A != 255 || after.screenWires.Count == 0 && (!after.gpuWireActive || after.gpuWireModels.Count == 0))
                    throw new InvalidOperationException("Wireframe needs black edges and fully opaque faces.");
                after.xray.IsChecked = true;
                if (after.visibleWindows.Count == 0 || after.visibleWindows.Any(model =>
                    (model.Material is DiffuseMaterial ? ((DiffuseMaterial)model.Material).Brush : ((EmissiveMaterial)model.Material).Brush).Opacity >= 1) || wire.Opacity != 1 || edges.Opacity != 1)
                    throw new InvalidOperationException("X-Ray failed to fade Wireframe independently.");
                after.xray.IsChecked = false;
                after.visibleAxes[2].IsChecked = true;
                after.showFloorGrid.IsChecked = after.showSceneAxes.IsChecked = after.showViewportInfo.IsChecked = true;
                if (after.viewportGuides.Children.Count != 4 || after.viewportInfo.Visibility != Visibility.Visible)
                    throw new InvalidOperationException("Viewport overlays were not enabled.");
                after.NavigateNumpad(7, true);
                if (Math.Abs(after.pitch + Math.PI / 2) > 1e-10 || after.camera.LookDirection.Z <= 0 ||
                    Math.Abs(Vector3D.DotProduct(after.camera.UpDirection, after.camera.LookDirection)) > 1e-10)
                    throw new InvalidOperationException("Bottom view is not aligned.");
                bool handled = false;
                after.NumpadHook(IntPtr.Zero, 0x100, new IntPtr(0x68), IntPtr.Zero, ref handled);
                if (!handled || Math.Abs(after.pitch + 5 * Math.PI / 12) > 1e-10)
                    throw new InvalidOperationException("NumPad orbit did not move 15 degrees.");
                after.renderMode.SelectedIndex = 1;
                if (after.decals.Children.Count != 0 || after.occlusion.Children.Count != 0)
                    throw new InvalidOperationException("Solid mode retained material overlays.");
            }
            finally
            {
                before.Close(); after.Close();
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }
}
