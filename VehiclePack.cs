using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        readonly List<VehiclePackItem> vehiclePack = new List<VehiclePackItem>();
        string vehiclePackName = "egorika_pack";
        Window vehiclePackWindow; DataGrid vehiclePackList;
        string VehiclePackFolder { get { return tutorialSandbox ? Path.Combine(tutorialScratch, "vehicle-pack") : StudioPaths.Setting("vehicle-pack"); } }
        async Task<bool> CapturePackVehicle()
        {
            if (vehicle == null || loading) return false;
            var capturedVehicle = vehicle;
            string name = Path.GetFileNameWithoutExtension(currentNormal); if (name.EndsWith("_hi", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 3); var item = CurrentPackItem(name);
            bool added = item == null; if (added) item = new VehiclePackItem { Id = Guid.NewGuid().ToString("N"), Name = name, SourceKey = CurrentPackSource() };
            Directory.CreateDirectory(VehiclePackFolder); item.Project = Path.Combine(VehiclePackFolder, item.Id + ".egvehicle");
            if (!ReadyEditor()) return false;
            loading = true;
            try
            {
            var meta = item.Meta.ToDictionary(pair => pair.Key, pair => new XDocument(pair.Value), StringComparer.OrdinalIgnoreCase);
            var source = sourceArchives ?? gameTextures;
            if (source != null) foreach (var pair in await Task.Run(() => source.VehiclePackMeta(name))) if (!meta.ContainsKey(pair.Key)) meta[pair.Key] = pair.Value;
            string folder = packageFolder ?? Path.GetDirectoryName(currentNormal); var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.meta", SearchOption.AllDirectories) : new string[0];
            foreach (var path in files.Where(path => VehiclePackExport.Types.ContainsKey(Path.GetFileName(path))).OrderBy(path => Path.GetFileName(path).Equals("vehicles.meta", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                string kind = Path.GetFileName(path); string handling = null, layout = null; XDocument definitions;
                if (meta.ContainsKey(kind)) continue;
                if (meta.TryGetValue("vehicles.meta", out definitions)) { var row = definitions.Root.Element("InitDatas").Elements("Item").First(); handling = (string)row.Element("handlingId"); layout = (string)row.Element("layout"); }
                var report = MetadataImport.Read(path);
                var scoped = VehiclePackMetadata.Scope(report.Document, name, kind, handling, layout); if (scoped != null) { meta[kind] = scoped; ReportMetadataImport(report); }
            }
            if (!meta.ContainsKey("vehicles.meta") && source == null)
            {
                string setting = StudioPaths.Setting("gta-folder.txt"), gamePath = File.Exists(setting) ? File.ReadAllText(setting).Trim() : null;
                if (Directory.Exists(gamePath)) { status.Text = Ui.Text("Ищу исходные meta автомобиля…", "Reading source vehicle metadata…"); source = gameTextures = gameTextures ?? await LoadGameArchives(gamePath); foreach (var pair in await Task.Run(() => source.VehiclePackMeta(name))) if (!meta.ContainsKey(pair.Key)) meta[pair.Key] = pair.Value; }
            }
            if (source != null)
            {
                foreach (var report in source.TakeMetadataImportReports()) ReportMetadataImport(report);
                string texturesFolder = Path.Combine(VehiclePackFolder, item.Id + "-textures"); var dependencies = await Task.Run(() => source.ExportVehiclePackTextures(name, texturesFolder));
                currentDictionaries = (currentDictionaries ?? new string[0]).Concat(dependencies).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            if (vehicle != capturedVehicle) throw new InvalidOperationException(Ui.Text("Автомобиль изменился во время подготовки пака. Повторите добавление текущего автомобиля.", "The vehicle changed while preparing the pack. Add the current vehicle again."));
            loading = false;
            if (!await SaveProjectAsync(false, item.Project, true)) return false;
            XDocument vehicleDefinitions;
            if (meta.TryGetValue("vehicles.meta", out vehicleDefinitions) && currentDictionaries.Any(path => Path.GetFileName(path).Equals(name + ".ytd", StringComparison.OrdinalIgnoreCase)))
                foreach (var entry in vehicleDefinitions.Root.Element("InitDatas").Elements("Item")) entry.SetElementValue("txdName", name);
            var draft = tuningEditor.CaptureProject(); ushort id; if (!UInt16.TryParse((string)draft.Attribute("id"), out id)) throw new InvalidDataException("Invalid modkit ID.");
            if (!item.OriginalMetaCaptured) { item.OriginalMetaCaptured = true; foreach (var pair in meta) item.OriginalMeta[pair.Key] = new XDocument(pair.Value); var cols = tuningEditor.ExportBaseline(true); var variations = VariationBaseline(false); if (cols != null) item.OriginalMeta["carcols.meta"] = cols; if (variations != null) item.OriginalMeta["carvariations.meta"] = variations; }
            meta["carcols.meta"] = tuningEditor.ExportVehicleDocument(id, (string)draft.Attribute("name")); meta["carvariations.meta"] = EnsureVehicleMetadata().VariationExport(false);
            item.Meta.Clear(); foreach (var pair in meta) item.Meta[pair.Key] = pair.Value;
            if (added) vehiclePack.Add(item); SaveVehiclePack(); UpdateSourceControls(); return true;
            }
            finally { loading = false; }
        }
        void SaveVehiclePack()
        {
            Directory.CreateDirectory(VehiclePackFolder);
            var root = new XElement("vehiclePack", new XAttribute("name", vehiclePackName), vehiclePack.Select(item => new XElement("vehicle", new XAttribute("id", item.Id), new XAttribute("name", item.Name), new XAttribute("project", item.Project), new XAttribute("source", item.SourceKey ?? ""), new XAttribute("comparisonReady", item.OriginalMetaCaptured), item.Meta.Select(pair => new XElement("meta", new XAttribute("file", pair.Key), new XElement(pair.Value.Root))), item.OriginalMeta.Select(pair => new XElement("originalMeta", new XAttribute("file", pair.Key), new XElement(pair.Value.Root))))));
            string path = Path.Combine(VehiclePackFolder, "pack.xml"), temp = path + ".tmp"; root.Save(temp); if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            RefreshPackOverview();
            QueueVehiclePackCheck();
        }
        void LoadVehiclePack()
        {
            if (vehiclePack.Count > 0) return; string path = Path.Combine(VehiclePackFolder, "pack.xml"); if (!File.Exists(path)) return;
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            {
                var root = XElement.Load(reader); vehiclePackName = (string)root.Attribute("name") ?? "egorika_pack";
                foreach (var node in root.Elements("vehicle")) { var item = new VehiclePackItem { Id = (string)node.Attribute("id"), Name = (string)node.Attribute("name"), Project = (string)node.Attribute("project"), SourceKey = (string)node.Attribute("source") }; foreach (var meta in node.Elements("meta")) item.Meta[(string)meta.Attribute("file")] = new XDocument(new XElement(meta.Elements().Single())); foreach (var original in node.Elements("originalMeta")) item.OriginalMeta[(string)original.Attribute("file")] = new XDocument(new XElement(original.Elements().Single())); if (item.OriginalMeta.Count == 0 && (bool?)node.Attribute("comparisonReady") != true) foreach (var pair in item.Meta) item.OriginalMeta[pair.Key] = new XDocument(pair.Value); item.OriginalMetaCaptured = true; vehiclePack.Add(item); }
            }
        }
        async void ShowVehiclePackEditor()
        {
            if (loading) return;
            bool teaching = tutorialSandbox;
            if (teaching) tutorialPackPreparing = true;
            try
            {
                LoadVehiclePack(); if (vehicle != null && (vehiclePack.Count == 0 || CurrentPackItem() != null) && !await CapturePackVehicle()) return;
                if (tutorialDemoClosed) return;
                if (vehiclePackWindow != null) { vehiclePackWindow.Activate(); return; }
                var window = vehiclePackWindow = new Window { Owner = this, Title = Ui.Text("Пак автомобилей", "Vehicle pack"), Width = 1180, Height = 620, MinWidth = 750, MinHeight = 350, WindowStartupLocation = WindowStartupLocation.CenterOwner }; StudioTheme.Apply(window);
                var root = new DockPanel { Margin = new Thickness(10) }; window.Content = root;
                PrepareTutorialOwnedWindow(window);
                var bar = new WrapPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
                var name = new TextBox { Text = vehiclePackName, Width = 190, Margin = new Thickness(3), ToolTip = Ui.Text("Имя пака: латинские буквы, цифры и подчёркивание.", "Pack name: Latin letters, digits and underscore.") }; bar.Children.Add(name); name.LostKeyboardFocus += (s, e) => { try { vehiclePackName = VehiclePackExport.SafeName(name.Text); SaveVehiclePack(); } catch (Exception ex) { status.Text = ex.Message; } };
                var addCurrent = Button(Ui.Text("+ Текущий автомобиль", "+ Current vehicle"), () => { }); addCurrent.Click += async (s, e) => { try { await CapturePackVehicle(); } catch (Exception ex) { MessageBox.Show(window, ex.Message); } }; bar.Children.Add(addCurrent);
                var add = Button(Ui.Text("+ Модели / проекты", "+ Models / projects"), () => { }); bar.Children.Add(add); add.Click += async (s, e) =>
                {
                    var picker = new OpenFileDialog { Filter = "Vehicles / projects|*.yft;*.egvehicle", Multiselect = true }; if (picker.ShowDialog(window) != true) return;
                    try { if (vehicle != null && CurrentPackItem() != null && !await CapturePackVehicle()) return; foreach (string path in picker.FileNames) { if (path.EndsWith(".egvehicle", StringComparison.OrdinalIgnoreCase)) { if (!await OpenProjectAsync(path, false, true)) throw new InvalidDataException(status.Text); } else { loading = true; try { await OpenVehicleFile(path, Path.GetDirectoryName(path), null, Path.GetDirectoryName(path), path); } finally { loading = false; } } if (!await CapturePackVehicle()) throw new InvalidDataException(status.Text); } }
                    catch (Exception ex) { MessageBox.Show(window, ex.Message); }
                };
                var actions = new WrapPanel(); DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
                actions.Children.Add(Button(Ui.Text("Проверить пак", "Check pack"), CheckVehiclePackNow));
                packCheckStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 6, 3, 6) }; DockPanel.SetDock(packCheckStatus, Dock.Bottom); root.Children.Add(packCheckStatus);
                var rpf = Button(Ui.Text("Экспорт RPF…", "Export RPF…"), () => { }); var fivem = Button(Ui.Text("Экспорт FiveM…", "Export FiveM…"), () => { }); actions.Children.Add(rpf); actions.Children.Add(fivem);
                rpf.Click += async (s, e) => { var picker = new SaveFileDialog { Filter = "RPF|*.rpf", FileName = "dlc.rpf" }; if (picker.ShowDialog(window) == true) await ExportVehiclePack(picker.FileName, true, name.Text); };
                fivem.Click += async (s, e) => { using (var picker = new System.Windows.Forms.FolderBrowserDialog { Description = Ui.Text("Родительская папка нового FiveM ресурса", "Parent folder for the new FiveM resource") }) { if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK) await ExportVehiclePack(Path.Combine(picker.SelectedPath, name.Text), false, name.Text); } };
                actions.Children.Add(Button(Ui.Text("Удалить из пака", "Remove from pack"), () => { var selected = vehiclePackList.SelectedItem as VehiclePackItem; if (selected != null) { vehiclePack.Remove(selected); SaveVehiclePack(); UpdateSourceControls(); } }));
                var attachMeta = Button(Ui.Text("Добавить исходные meta…", "Attach source meta…"), () => { }); actions.Children.Add(attachMeta); attachMeta.Click += (s, e) =>
                {
                    var item = vehiclePackList.SelectedItem as VehiclePackItem; if (item == null) return; var picker = new OpenFileDialog { Filter = "Meta|*.meta", Multiselect = true }; if (picker.ShowDialog(window) != true) return;
                    try { foreach (string path in picker.FileNames.OrderBy(path => Path.GetFileName(path).Equals("vehicles.meta", StringComparison.OrdinalIgnoreCase) ? 0 : 1)) { string kind = Path.GetFileName(path); if (!VehiclePackExport.Types.ContainsKey(kind)) continue; XDocument definitions; string handling = null, layout = null; if (item.Meta.TryGetValue("vehicles.meta", out definitions)) { var entry = definitions.Root.Element("InitDatas").Elements("Item").First(); handling = (string)entry.Element("handlingId"); layout = (string)entry.Element("layout"); } if (kind == "carcols.meta") throw new InvalidDataException(Ui.Text("Carcols редактируется в рабочем пространстве Carcols выбранного автомобиля.", "Edit carcols in the selected vehicle's Carcols workspace.")); var report = MetadataImport.Read(path); var scoped = VehiclePackMetadata.Scope(report.Document, item.Name, kind, handling, layout); if (scoped == null) throw new InvalidDataException("No data for " + item.Name + " in " + kind); item.Meta[kind] = scoped; ReportMetadataImport(report); } SaveVehiclePack(); } catch (Exception ex) { MessageBox.Show(window, ex.Message); }
                };
                root.Children.Add(new TextBlock { Text = Ui.Text("Двойной щелчок — открыть автомобиль. У каждого автомобиля свой проект и meta; при экспорте файлы объединяются по типам. Проверка всего пака выполняется после изменений. Конфликты meta не блокируют экспорт; разные двоичные файлы с одним именем требуют переименования.", "Double-click to open a vehicle. Each vehicle has its own project and metadata; export merges files by type. The entire pack is checked after changes. Metadata conflicts do not block export; different binary files sharing one name require renaming."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 7, 3, 8) });
                DockPanel.SetDock(root.Children[root.Children.Count - 1], Dock.Top); root.Children.Add(CreatePackOverview());
                actions.Children.Add(Button(Ui.Text("Замечания выбранного", "Selected vehicle issues"), ShowSelectedPackIssues));
                var openCols = Button("Carcols", () => { }); openCols.Click += async (s, e) => await OpenPackVehicle(vehiclePackList.SelectedItem as VehiclePackItem, "carcols"); actions.Children.Add(openCols);
                var openVars = Button("Carvariations", () => { }); openVars.Click += async (s, e) => await OpenPackVehicle(vehiclePackList.SelectedItem as VehiclePackItem, "carvariations"); actions.Children.Add(openVars);
                actions.Children.Add(Button(Ui.Text("Изменения пака…", "Pack changes…"), () => MetadataReview.Show(window, () => PackChanges(vehiclePack), Ui.Text("Изменения пака", "Pack changes"), false)));
                window.Closed += (s, e) => { vehiclePackWindow = null; vehiclePackList = null; packSearch = null; packClassFilter = null; packCheckStatus = null; }; CompleteTooltips(root); window.Show(); QueueVehiclePackCheck();
            }
            catch (Exception ex) { if (teaching) { tutorialWaiting = false; tutorialActionResult = ex.Message; ShowTutorialCard(null); } else if (!tutorialDemoClosed) MessageBox.Show(this, ex.Message, AppName); }
            finally
            {
                if (teaching)
                {
                    tutorialPackPreparing = false;
                    if (tutorialEndRequested) { tutorialEndRequested = false; EndInPlaceTutorial(); }
                }
                if (tutorialDemoClosed) DeleteTutorialScratch();
            }
        }
        async Task ExportVehiclePack(string target, bool rpf, string name)
        {
            try { vehiclePackName = VehiclePackExport.SafeName(name); if (vehicle != null && CurrentPackItem() != null) if (!await CapturePackVehicle()) return; var items = VehiclePackConflicts.Snapshot(vehiclePack); if (!MetadataReview.Show(vehiclePackWindow ?? this, () => PackChanges(items), Ui.Text("Изменения перед экспортом пака", "Changes before pack export"), true)) return; var warnings = new List<MetadataIssue>(); loading = true; status.Text = Ui.Text("Экспортирую пак…", "Exporting pack…"); GameTextures installed = null; { try { installed = await InstalledPackGame(); } catch (Exception ex) { warnings.Add(new MetadataIssue { Info = true, Location = "GTA V", Message = ex.Message }); } } await Task.Run(() => { warnings.AddRange(VehiclePackValidation.Preflight(items, installed, rpf, System.Threading.CancellationToken.None, true)); if (rpf) VehiclePackExport.Rpf(target, vehiclePackName, items, warnings); else VehiclePackExport.FiveM(target, vehiclePackName, items, warnings); }); SaveVehiclePack(); status.Text = Ui.Text("Пак экспортирован: ", "Pack exported: ") + target; warnings = warnings.GroupBy(issue => (issue.Vehicles ?? "") + "|" + issue.Location + "|" + issue.Message).Select(group => group.First()).ToList(); if (warnings.Count > 0) ShowMetadataNotes(Ui.Text("Экспорт завершён — предупреждения", "Export completed — warnings"), Ui.Text("Пак экспортирован. Различающиеся определения meta сохранены; проверьте предупреждения перед использованием в игре.", "The pack was exported. Different metadata definitions were preserved; review the warnings before using it in the game."), warnings); }
            catch (Exception ex) { MessageBox.Show(vehiclePackWindow ?? this, ex.Message, Ui.Text("Экспорт пака", "Pack export")); }
            finally { loading = false; }
        }
    }
}
