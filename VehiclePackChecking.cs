using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        DispatcherTimer packCheckTimer;
        CancellationTokenSource packCheckCancellation;
        Window packCheckWindow;
        TextBlock packCheckStatus, packCheckSummary;
        DataGrid packCheckGrid;
        List<MetadataIssue> packCheckResults = new List<MetadataIssue>();
        string packCheckSignature;
        Task<GameTextures> packInstalledGameTask;
        string CurrentPackSource()
        {
            if (!String.IsNullOrEmpty(projectPath) && !Path.GetFullPath(projectPath).StartsWith(Path.GetFullPath(VehiclePackFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return "project|" + Path.GetFullPath(projectPath);
            return sourceScope == null ? "file|" + (currentNormal ?? "") : sourceScope.Identity + "|" + sourceScope.CurrentKey;
        }
        VehiclePackItem CurrentPackItem(string name = null)
        {
            if (vehicle == null) return null;
            var saved = vehiclePack.FirstOrDefault(item => !String.IsNullOrEmpty(projectPath) && String.Equals(item.Project, projectPath, StringComparison.OrdinalIgnoreCase));
            if (saved != null) return saved;
            if (name == null) { name = Path.GetFileNameWithoutExtension(currentNormal) ?? ""; if (name.EndsWith("_hi", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 3); }
            string source = CurrentPackSource();
            return vehiclePack.FirstOrDefault(item => String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase) && String.Equals(item.SourceKey, source, StringComparison.OrdinalIgnoreCase));
        }
        void QueueVehiclePackCheck()
        {
            if (packCheckCancellation != null) packCheckCancellation.Cancel();
            if (packCheckTimer == null)
            {
                packCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                packCheckTimer.Tick += async (s, e) => { packCheckTimer.Stop(); if (loading) { packCheckTimer.Start(); return; } await RunVehiclePackCheck(false, true); };
            }
            if (packCheckStatus != null) packCheckStatus.Text = Ui.Text("Проверка пака…", "Checking pack…");
            packCheckTimer.Stop(); packCheckTimer.Start();
        }
        async void CheckVehiclePackNow()
        {
            try
            {
                if (loading) return;
                if (CurrentPackItem() != null && !await CapturePackVehicle()) return;
                await RunVehiclePackCheck(true, true);
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }
        async Task<GameTextures> InstalledPackGame()
        {
            if (tutorialSandbox) return gameTextures;
            if (gameTextures != null && gameTextures.OriginRpf == null) return gameTextures;
            string path = StudioPaths.Setting("gta-folder.txt"); string folder = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            if (!Directory.Exists(folder)) return null;
            packInstalledGameTask = LoadGameArchives(folder);
            return gameTextures = await packInstalledGameTask;
        }
        async Task RunVehiclePackCheck(bool show, bool installedGame)
        {
            if (packCheckTimer != null) packCheckTimer.Stop();
            if (packCheckCancellation != null) packCheckCancellation.Cancel();
            var request = packCheckCancellation = new CancellationTokenSource(); var token = request.Token;
            var items = VehiclePackConflicts.Snapshot(vehiclePack);
            try
            {
                GameTextures game = null; string gameFailure = null;
                if (installedGame) { try { game = await InstalledPackGame(); } catch (Exception ex) { gameFailure = ex.Message; } }
                token.ThrowIfCancellationRequested();
                var rows = await Task.Run(() => VehiclePackValidation.Preflight(items, game, false, token, installedGame));
                if (gameFailure != null) rows.Add(new MetadataIssue { Info = true, Location = "GTA V", Message = gameFailure });
                if (token.IsCancellationRequested || request != packCheckCancellation) return;
                packCheckResults = rows;
                string summary = Ui.Text("Автомобилей: ", "Vehicles: ") + items.Length + " · " + Ui.Text("Предупреждений: ", "Warnings: ") + rows.Count(row => !row.Info && !row.GameOverride) + " · " + Ui.Text("Возможных замен: ", "Possible overrides: ") + rows.Count(row => row.GameOverride) + " · " + Ui.Text("Информация: ", "Information: ") + rows.Count(row => row.Info);
                summary += installedGame ? Ui.Text(" · Пак + установленная игра (FiveM / RPF).", " · Pack + installed game (FiveM / RPF).") : Ui.Text(" · Только данные и файлы пака.", " · Pack data and files only.");
                if (packCheckStatus != null) packCheckStatus.Text = summary;
                if (packCheckSummary != null) packCheckSummary.Text = summary;
                if (packCheckGrid != null) packCheckGrid.ItemsSource = rows;
                string signature = String.Join("\n", rows.Select(row => row.Vehicles + "|" + row.Location + "|" + row.Message).OrderBy(value => value, StringComparer.Ordinal));
                bool notify = !String.Equals(packCheckSignature, signature, StringComparison.Ordinal) && rows.Count > 0;
                packCheckSignature = signature; RefreshPackOverview();
                if (show || notify && vehiclePackWindow != null) ShowPackCheckWindow(summary);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!token.IsCancellationRequested) { status.Text = Ui.Text("Проверка пака не завершена: ", "Pack check did not finish: ") + ex.Message; if (packCheckStatus != null) packCheckStatus.Text = status.Text; } }
            finally { if (request == packCheckCancellation) packCheckCancellation = null; request.Dispose(); }
        }
        void ShowPackCheckWindow(string summary)
        {
            if (packCheckWindow != null) { packCheckWindow.Activate(); return; }
            var window = packCheckWindow = new Window { Owner = this, Title = Ui.Text("Проверка пака автомобилей", "Vehicle pack checks"), Width = 1080, Height = 520, MinWidth = 680, MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner }; StudioTheme.Apply(window);
            var root = new DockPanel { Margin = new Thickness(10) }; window.Content = root;
            var actions = new WrapPanel(); DockPanel.SetDock(actions, Dock.Top); root.Children.Add(actions);
            actions.Children.Add(Button(Ui.Text("Проверить весь пак", "Check entire pack"), CheckVehiclePackNow));
            var game = Button(Ui.Text("Пак + игра (FiveM / RPF)", "Pack + game (FiveM / RPF)"), () => { }); actions.Children.Add(game);
            game.Click += async (s, e) => { if (loading) return; game.IsEnabled = false; try { if (CurrentPackItem() != null && !await CapturePackVehicle()) return; await RunVehiclePackCheck(true, true); } catch (Exception ex) { status.Text = ex.Message; } finally { game.IsEnabled = true; } };
            packCheckSummary = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 8, 3, 8) }; DockPanel.SetDock(packCheckSummary, Dock.Top); root.Children.Add(packCheckSummary);
            packCheckGrid = CreateMetadataConflictGrid(true); packCheckGrid.ItemsSource = packCheckResults; root.Children.Add(packCheckGrid);
            packCheckGrid.SelectionChanged += (s, e) => { var row = packCheckGrid.SelectedItem as MetadataIssue; if (row != null && row.OwnerIds != null && vehiclePackList != null) { var owner = vehiclePack.FirstOrDefault(item => row.OwnerIds.Contains(item.Id)); if (owner != null) { vehiclePackList.SelectedItem = owner; vehiclePackList.ScrollIntoView(owner); } } };
            packCheckGrid.MouseDoubleClick += async (s, e) => { var row = packCheckGrid.SelectedItem as MetadataIssue; if (row != null && row.OwnerIds != null) await OpenPackVehicle(vehiclePack.FirstOrDefault(item => row.OwnerIds.Contains(item.Id)), row.Location.IndexOf("carvariations", StringComparison.OrdinalIgnoreCase) >= 0 ? "carvariations" : "carcols"); };
            window.Closed += (s, e) => { packCheckWindow = null; packCheckSummary = null; packCheckGrid = null; }; CompleteTooltips(root); window.Show();
        }
    }
}
