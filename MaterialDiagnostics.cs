using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using CodeWalker.GameFiles;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed partial class GameTextures
    {
        sealed class TextureOriginRecord { internal string Path; }
        readonly ConditionalWeakTable<Texture, TextureOriginRecord> diagnosticOrigins = new ConditionalWeakTable<Texture, TextureOriginRecord>();
        void TrackTextureOrigins(TextureDictionary dictionary, string path)
        {
            if (dictionary == null || dictionary.Dict == null) return;
            foreach (var texture in dictionary.Dict.Values)
                diagnosticOrigins.GetValue(texture, key => new TextureOriginRecord { Path = path });
        }
        internal string DiagnosticOrigin(Texture texture)
        {
            TextureOriginRecord origin;
            return texture != null && diagnosticOrigins.TryGetValue(texture, out origin) ? origin.Path : OriginRpf ?? Ui.Text("Архивы установленной игры", "Installed game archives");
        }
        internal string DiagnosticOrigin(TextureDictionary dictionary)
        {
            return dictionary == null || dictionary.Dict == null || dictionary.Dict.Count == 0 ? OriginRpf : DiagnosticOrigin(dictionary.Dict.Values.First());
        }
    }

    sealed partial class Vehicle
    {
        static string DiagnosticShaderName(ShaderFX shader)
        {
            if (shader == null) return "—";
            foreach (string name in bodyPaintPrograms.Concat(new[] { "vehicle_mesh", "vehicle_mesh_enveff", "vehicle_tire", "vehicle_tyre", "vehicle_badges", "vehicle_basic", "vehicle_glass", "vehicle_glass_emissive", "vehicle_lightsemissive", "vehicle_lightsemissive_lod", "vehicle_lightsemissive_siren", "vehicle_licenseplate", "vehicle_licenseplate_lod", "vehicle_decal", "vehicle_detail", "vehicle_interior", "normal", "normal_spec", "normal_spec_reflect", "default" }))
                if (shader.Name.Hash == JenkHash.GenHash(name) || shader.FileName.Hash == JenkHash.GenHash(name + ".sps")) return name + " · 0x" + shader.Name.Hash.ToString("X8");
            return shader.Name + " / " + shader.FileName;
        }
        readonly Dictionary<uint, string> diagnosticTextureSources = new Dictionary<uint, string>();
        internal sealed class MaterialRow
        {
            public string Material { get; set; }
            public string Shader { get; set; }
            public string Slot { get; set; }
            public string Texture { get; set; }
            public string Source { get; set; }
            public string Status { get; set; }
            public string Size { get; set; }
            public string UV { get; set; }
            public bool Problem { get; set; }
        }
        // The resolver follows the renderer's precedence; diagnostics never replace a texture or material.
        internal MaterialRow[] InspectMaterials(IEnumerable<Piece> selection)
        {
            var rows = new List<MaterialRow>();
            foreach (var piece in selection.Where(piece => piece != null).GroupBy(piece => piece.DiagnosticShader).Select(group => group.First()))
            {
                var shader = piece.DiagnosticShader;
                string program = DiagnosticShaderName(shader);
                var parameters = shader == null ? null : shader.ParametersList;
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (parameters != null && parameters.Parameters != null && parameters.Hashes != null)
                    for (int i = 0; i < Math.Min(parameters.Parameters.Length, parameters.Hashes.Length); i++)
                    {
                        var reference = parameters.Parameters[i].Data as TextureBase; if (reference == null) continue;
                        string slot = parameters.Hashes[i].ToString(); foreach (string known in new[] { "DiffuseSampler", "DiffuseSampler2", "Diffuse2Sampler", "DiffuseSampler3", "BumpSampler", "SpecSampler", "DetailSampler", "DetailSampler2", "EnvSampler" }) if ((uint)parameters.Hashes[i] == JenkHash.GenHash(known.ToLowerInvariant())) slot = known; names.Add(slot);
                        var row = new MaterialRow { Material = (piece.MaterialName ?? "").Split('·')[0].Trim(), Shader = program, Slot = slot, Texture = reference.Name ?? reference.NameHash.ToString("X8"), UV = (piece.Uv1 == null ? "—" : "UV1") + (piece.Uv2 == null ? "" : " + UV2") + (piece.TemplateUv < 0 ? "" : " · " + piece.TemplateReason) };
                        try
                        {
                            var texture = reference as Texture; string origin = Ui.Text("Встроена в YFT", "Embedded in YFT");
                            if (texture == null && textures.TryGetValue(reference.NameHash, out texture)) diagnosticTextureSources.TryGetValue(reference.NameHash, out origin);
                            if (texture == null && sourceTextures != null) { texture = sourceTextures.Find(reference.Name, reference.NameHash); if (texture != null) origin = sourceTextures.DiagnosticOrigin(texture); }
                            if (texture == null && gameTextures != null) { texture = gameTextures.Find(reference.Name, reference.NameHash); if (texture != null) origin = gameTextures.DiagnosticOrigin(texture); }
                            if (texture == null) { texture = SharedVehicleTextures.Find(reference.Name, reference.NameHash); if (texture != null) origin = Ui.Text("Общая библиотека приложения", "Application shared library"); }
                            bool generated = row.Texture.StartsWith("script_rt_", StringComparison.OrdinalIgnoreCase);
                            row.Problem = texture == null && !generated;
                            row.Status = texture != null ? Ui.Text("Найдена", "Found") : generated ? Ui.Text("Создаётся игрой", "Generated by game") : Ui.Text("Не найдена", "Missing");
                            row.Source = texture == null ? "—" : origin ?? Ui.Text("Словарь модели / пака", "Model / pack dictionary");
                            var decodeError = TextureErrors.FirstOrDefault(error => error.StartsWith(row.Texture + ":", StringComparison.OrdinalIgnoreCase));
                            if (decodeError != null) { row.Problem = true; row.Status = Ui.Text("Ошибка декодирования", "Decode error"); row.Source += " · " + decodeError; }
                            row.Size = texture == null ? "—" : Convert.ToString(textureWidth.GetValue(texture, null), CultureInfo.InvariantCulture) + " × " + Convert.ToString(textureHeight.GetValue(texture, null), CultureInfo.InvariantCulture) + " · " + textureFormat.GetValue(texture, null);
                        }
                        catch (Exception ex) { row.Problem = true; row.Status = Ui.Text("Ошибка чтения", "Read error"); row.Source = ex.Message; }
                        rows.Add(row);
                    }
                foreach (string slot in new[] { "BumpSampler", "SpecSampler" })
                    if (ShaderParameter(shader, slot.ToLowerInvariant()) == null)
                        rows.Add(new MaterialRow { Material = (piece.MaterialName ?? "").Split('·')[0].Trim(), Shader = program, Slot = slot, Texture = "—", Status = Ui.Text("Слот не назначен", "Sampler not assigned"), Source = Ui.Text("Это не означает потерянную текстуру", "This does not imply a missing texture"), UV = "—" });
            }
            return rows.ToArray();
        }
    }

    sealed partial class Viewer
    {
        Window materialDiagnosticsWindow;
        async void ShowMaterialDiagnostics()
        {
            if (materialDiagnosticsWindow != null) { materialDiagnosticsWindow.Activate(); return; }
            var window = materialDiagnosticsWindow = new Window { Owner = this, Icon = Icon, Title = Ui.Text("Материалы и текстуры", "Materials and textures"), Width = 1180, Height = 620, MinWidth = 700, MinHeight = 350, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            StudioTheme.Apply(window);
            var root = new DockPanel { Margin = new Thickness(10) }; window.Content = root;
            PrepareTutorialOwnedWindow(window);
            var bar = new WrapPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            var search = new TextBox { Width = 220, Margin = new Thickness(3), ToolTip = Ui.Text("Поиск материала, шейдера, текстуры или источника", "Search material, shader, texture or source") }; bar.Children.Add(AreaSearchBox(search, Ui.Text("Поиск материалов и текстур", "Search materials and textures")));
            var onlyIssues = new CheckBox { Content = Ui.Text("Только отсутствующие / ошибки", "Missing / errors only"), Margin = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center }; bar.Children.Add(onlyIssues);
            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 8, 3, 8) }; DockPanel.SetDock(summary, Dock.Top); root.Children.Add(summary);
            var details = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 42, MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(3, 6, 3, 0) }; DockPanel.SetDock(details, Dock.Bottom); root.Children.Add(details);
            var grid = ReviewGrid(new[] { "Material", "Shader", "Slot", "Texture", "Status", "Source", "Size", "UV" }, new[] { Ui.Text("Материал", "Material"), Ui.Text("Шейдер", "Shader"), Ui.Text("Слот", "Slot"), Ui.Text("Текстура", "Texture"), Ui.Text("Состояние", "Status"), Ui.Text("Источник", "Source"), Ui.Text("Размер", "Size"), "UV" }); root.Children.Add(grid);
            grid.SelectionChanged += (s, e) => { var row = grid.SelectedItem as Vehicle.MaterialRow; details.Text = row == null ? "" : String.Join(" · ", row.Shader, row.Slot, row.Texture, row.Status) + Environment.NewLine + row.Source; };
            Vehicle.MaterialRow[] rows = new Vehicle.MaterialRow[0]; bool busy = false, wholeModel = false; int generation = 0;
            Action filter = () => { string query = search.Text.Trim(); grid.ItemsSource = rows.Where(row => (!onlyIssues.IsChecked.GetValueOrDefault() || row.Problem) && String.Join(" ", row.Material, row.Shader, row.Slot, row.Texture, row.Source).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray(); };
            Func<Task> refresh = async () =>
            {
                if (busy) return; busy = true; int request = ++generation;
                try
                {
                    if (vehicle == null || levels.SelectedItem == null) { rows = new Vehicle.MaterialRow[0]; summary.Text = Ui.Text("Сначала откройте автомобиль.", "Open a vehicle first."); filter(); return; }
                    var owner = vehicle; string level = levels.SelectedItem.ToString(); var pieces = owner.Levels[level].AsEnumerable();
                    var selected = tree.SelectedItem as TreeViewItem;
                    if (!wholeModel && selected != null && selected.Tag is int) pieces = pieces.Where(piece => piece.Bone == (int)selected.Tag);
                    var part = selectedTuningPart;
                    var choice = wholeModel || part == null || !isolationTreeIsTuning ? null : tuningChoices.Values.FirstOrDefault(item => item.Part == part);
                    if (choice != null && choice.Pieces.ContainsKey(level)) pieces = choice.Pieces[level];
                    if (!wholeModel && isolationTreeIsTuning && part != null && choice == null) { rows = new Vehicle.MaterialRow[0]; summary.Text = Ui.Text("Включите выбранную деталь в предпросмотре, чтобы проверить ее материалы.", "Enable the selected part in preview to inspect its materials."); filter(); return; }
                    if (wholeModel) pieces = pieces.Concat(tuningChoices.Values.Where(item => item.Enabled && item.Pieces.ContainsKey(level)).SelectMany(item => item.Pieces[level]));
                    var snapshot = pieces.ToArray(); summary.Text = Ui.Text("Читаю текстурные слоты…", "Reading texture samplers…");
                    var result = await Task.Run(() => owner.InspectMaterials(snapshot));
                    if (request != generation || materialDiagnosticsWindow != window) return;
                    if (vehicle != owner) { rows = new Vehicle.MaterialRow[0]; summary.Text = Ui.Text("Модель изменилась. Обновите список.", "The model changed. Refresh the list."); filter(); return; }
                    rows = result; summary.Text = Ui.Text("Материалы выбранного объекта (или всей модели без выбора). ", "Materials of the selected object (or the whole model when nothing is selected). ") + level + " · " + Ui.Text("Отсутствует / ошибок: ", "Missing / errors: ") + rows.Count(row => row.Problem) + "\n" + Ui.Text("UV указаны по доступным каналам геометрии; подсказка ливреи определяется по шейдеру. Предпросмотр не воспроизводит все игровые шейдеры.", "UV lists the geometry's available channels; the livery hint follows the shader. Preview does not reproduce every game shader."); filter();
                }
                catch (Exception ex) { summary.Text = ex.Message; }
                finally { busy = false; }
            };
            var update = Button(Ui.Text("Обновить по выбору", "Refresh selection"), () => { }); update.Click += async (s, e) => { wholeModel = false; await refresh(); }; bar.Children.Add(update);
            bar.Children.Add(Button(Ui.Text("Вся модель", "Whole model"), () => { wholeModel = true; ShowAllMaterialDiagnostics(refresh); }));
            bar.Children.Add(Button(Ui.Text("Сохранить отчет…", "Save report…"), () => { var picker = new SaveFileDialog { Filter = "Text|*.txt", FileName = "materials.txt" }; if (picker.ShowDialog(window) == true) { try { File.WriteAllLines(picker.FileName, rows.Select(row => String.Join("\t", row.Material, row.Shader, row.Slot, row.Texture, row.Status, row.Source, row.Size, row.UV))); } catch (Exception ex) { summary.Text = ex.Message; } } }));
            search.TextChanged += (s, e) => filter(); onlyIssues.Checked += (s, e) => filter(); onlyIssues.Unchecked += (s, e) => filter();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += async (s, e) => { timer.Stop(); if (busy) { timer.Start(); return; } await refresh(); };
            RoutedPropertyChangedEventHandler<object> selectedChanged = (s, e) => { wholeModel = false; timer.Stop(); timer.Start(); };
            SelectionChangedEventHandler levelChanged = (s, e) => { timer.Stop(); timer.Start(); };
            tree.SelectedItemChanged += selectedChanged; tuningTree.SelectedItemChanged += selectedChanged; levels.SelectionChanged += levelChanged; pendingTuning.SelectionChanged += levelChanged;
            window.Closed += (s, e) => { generation++; timer.Stop(); tree.SelectedItemChanged -= selectedChanged; tuningTree.SelectedItemChanged -= selectedChanged; levels.SelectionChanged -= levelChanged; pendingTuning.SelectionChanged -= levelChanged; materialDiagnosticsWindow = null; }; window.Show(); await refresh();
        }
        async void ShowAllMaterialDiagnostics(Func<Task> refresh) { await refresh(); }
        internal static DataGrid ReviewGrid(string[] fields, string[] captions)
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 26, EnableRowVirtualization = true, EnableColumnVirtualization = true };
            var style = new Style(typeof(TextBlock)); style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4))); style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            for (int i = 0; i < fields.Length; i++) { var cell = new Style(typeof(TextBlock), style); cell.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(fields[i]))); grid.Columns.Add(new DataGridTextColumn { Header = captions[i], Binding = new Binding(fields[i]) { Converter = ReviewCellText.Instance }, ElementStyle = cell, MinWidth = 90, Width = new DataGridLength(1, DataGridLengthUnitType.Star) }); }
            return grid;
        }
    }
    sealed class ReviewCellText : IValueConverter
    {
        internal static readonly ReviewCellText Instance = new ReviewCellText();
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) { string text = System.Convert.ToString(value, culture) ?? ""; if (text.Length > 512) text = text.Substring(0, 512) + "…"; return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " "); }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }
}
