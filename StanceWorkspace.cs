using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed class AxleStance
    {
        internal double Camber, Offset;
        internal bool IsDefault { get { return Camber == 0 && Offset == 0; } }
        internal XElement Xml(string name) { return new XElement(name, new XAttribute("camber", Camber), new XAttribute("offset", Offset)); }
        internal static double Number(XElement node, string key, double fallback, double min, double max)
        {
            double value = node == null ? fallback : (double?)node.Attribute(key) ?? fallback;
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value < min || value > max) throw new InvalidDataException("Invalid suspension setting: " + key);
            return value;
        }
        internal static AxleStance Read(XElement node)
        {
            return new AxleStance { Camber = Number(node, "camber", 0, -30, 30), Offset = Number(node, "offset", 0, -0.5, 0.5) };
        }
    }

    sealed partial class Viewer
    {
        AxleStance frontStance = new AxleStance(), rearStance = new AxleStance();
        double wheelDiameter = 1, wheelWidth = 1, suspensionHeight;
        readonly Dictionary<int, MatrixTransform3D> stanceTransforms = new Dictionary<int, MatrixTransform3D>();
        readonly Dictionary<int, Rect3D> stanceWheelBounds = new Dictionary<int, Rect3D>();
        string stanceLevel;
        double stanceCachedDiameter = Double.NaN, stanceBodyLift;
        Popup stancePopup;
        Button stanceTool;
        DispatcherTimer stanceLeave;
        void CloseStancePopup()
        {
            var popup = stancePopup; stancePopup = null;
            if (stanceLeave != null) stanceLeave.Stop();
            if (popup != null) { ToolTipService.SetIsEnabled(stanceTool, true); popup.IsOpen = false; }
        }
        long stancePresetRevision;

        static string StancePresetModelKey(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return "";
            string name = Path.GetFileNameWithoutExtension(path).Trim();
            if (name.EndsWith("_hi", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 3);
            return name.ToLowerInvariant();
        }

        string CurrentStancePresetModel() { return StancePresetModelKey(currentNormal ?? currentHigh); }

        static IEnumerable<XElement> ModelStancePresets(XDocument document, string model)
        {
            if (String.IsNullOrEmpty(model)) return Enumerable.Empty<XElement>();
            return document.Root.Elements("model").Where(item => String.Equals((string)item.Attribute("name"), model, StringComparison.OrdinalIgnoreCase)).SelectMany(item => item.Elements("preset"));
        }

        static void StoreModelStancePreset(XDocument document, string model, string name, XElement settings)
        {
            if (String.IsNullOrWhiteSpace(model) || String.IsNullOrWhiteSpace(name) || settings == null) throw new InvalidDataException("A model, preset name and suspension settings are required.");
            var group = document.Root.Elements("model").FirstOrDefault(item => String.Equals((string)item.Attribute("name"), model, StringComparison.OrdinalIgnoreCase));
            if (group == null) { group = new XElement("model", new XAttribute("name", model)); document.Root.Add(group); }
            ModelStancePresets(document, model).Where(item => String.Equals((string)item.Attribute("name"), name, StringComparison.OrdinalIgnoreCase)).Remove();
            group.Add(new XElement("preset", new XAttribute("name", name), new XElement(settings)));
            document.Root.SetAttributeValue("format", 2);
        }

        static void RemoveModelStancePreset(XDocument document, string model, string name)
        {
            ModelStancePresets(document, model).Where(item => String.Equals((string)item.Attribute("name"), name, StringComparison.OrdinalIgnoreCase)).Remove();
        }

        static int ImportLegacyStancePresets(XDocument document, string model)
        {
            if (String.IsNullOrEmpty(model)) return 0;
            int count = 0;
            foreach (var entry in document.Root.Elements("preset").ToArray())
            {
                string name = (string)entry.Attribute("name");
                if (String.IsNullOrWhiteSpace(name) || entry.Element("stance") == null || ModelStancePresets(document, model).Any(item => String.Equals((string)item.Attribute("name"), name, StringComparison.OrdinalIgnoreCase))) continue;
                StoreModelStancePreset(document, model, name, entry.Element("stance")); count++;
            }
            return count;
        }

        void ResetStanceSettings()
        {
            CloseStancePopup();
            frontStance = new AxleStance(); rearStance = new AxleStance();
            wheelDiameter = wheelWidth = 1; suspensionHeight = 0; stanceTransforms.Clear(); stanceWheelBounds.Clear(); stanceLevel = null; stanceCachedDiameter = Double.NaN; stanceBodyLift = 0;
        }

        XElement CaptureStanceSettings() { return new XElement("stance", new XAttribute("format", 2), new XAttribute("height", suspensionHeight), new XAttribute("diameter", wheelDiameter), new XAttribute("width", wheelWidth), frontStance.Xml("front"), rearStance.Xml("rear")); }
        void RestoreStanceSettings(XElement node)
        {
            var front = node == null ? null : node.Element("front"); var rear = node == null ? null : node.Element("rear");
            var restoredFront = AxleStance.Read(front); var restoredRear = AxleStance.Read(rear);
            Func<string, double, double, double> legacyShared = (key, min, max) =>
            {
                double first = AxleStance.Number(front, key, 1, min, max), second = AxleStance.Number(rear, key, 1, min, max);
                return first == 1 ? second : first;
            };
            double diameter = AxleStance.Number(node, "diameter", legacyShared("diameter", 0.5, 2), 0.5, 2);
            double width = AxleStance.Number(node, "width", legacyShared("width", 0.3, 3), 0.3, 3);
            double height = AxleStance.Number(node, "height", 0, -0.5, 0.5);
            frontStance = restoredFront; rearStance = restoredRear; wheelDiameter = diameter; wheelWidth = width; suspensionHeight = height;
            stanceTransforms.Clear(); stanceWheelBounds.Clear(); stanceLevel = null; stanceCachedDiameter = Double.NaN; stanceBodyLift = 0;
        }

        internal static Matrix3D StanceMatrix(Rect3D bounds, double side, AxleStance settings, double diameter = 1, double width = 1)
        {
            var center = new Vector3D(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ / 2);
            var matrix = Matrix3D.Identity; matrix.Translate(-center);
            matrix.Scale(new Vector3D(width, diameter, diameter));
            matrix.Rotate(new Quaternion(new Vector3D(0, 1, 0), settings.Camber * side));
            matrix.Translate(center + new Vector3D(settings.Offset * side, 0, bounds.SizeZ * (diameter - 1) / 2)); return matrix;
        }

        void EnsureStanceBounds()
        {
            string level = levels.SelectedItem as string;
            if (level == stanceLevel && stanceCachedDiameter == wheelDiameter) return;
            stanceTransforms.Clear(); stanceWheelBounds.Clear(); stanceLevel = level; stanceCachedDiameter = wheelDiameter; stanceBodyLift = 0;
            List<Vehicle.Piece> pieces;
            if (vehicle == null || level == null || !vehicle.Levels.TryGetValue(level, out pieces)) return;
            foreach (var group in pieces.Where(part => vehicle.Bones.ContainsKey(part.Bone) && vehicle.Bones[part.Bone].Name.StartsWith("wheel_", StringComparison.OrdinalIgnoreCase)).GroupBy(part => part.Bone))
            {
                var bounds = Rect3D.Empty; foreach (var part in group) bounds.Union(part.Model.Bounds);
                if (!bounds.IsEmpty) stanceWheelBounds[group.Key] = bounds;
            }
            if (stanceWheelBounds.Count > 0) stanceBodyLift = stanceWheelBounds.Values.Average(bounds => bounds.SizeZ * (wheelDiameter - 1) / 2);
        }

        int? StanceWheelBone(int bone)
        {
            for (int depth = 0; depth <= vehicle.Bones.Count; depth++)
            {
                CodeWalker.GameFiles.Bone source; if (!vehicle.Bones.TryGetValue(bone, out source)) return null;
                if (source.Name.StartsWith("wheel_", StringComparison.OrdinalIgnoreCase)) return bone;
                if (source.Name.StartsWith("hub_", StringComparison.OrdinalIgnoreCase))
                {
                    string name = "wheel_" + source.Name.Substring(4);
                    foreach (var pair in vehicle.Bones) if (String.Equals(pair.Value.Name, name, StringComparison.OrdinalIgnoreCase)) return pair.Key;
                }
                int parent; if (!boneParents.TryGetValue(bone, out parent) || parent == bone) return null; bone = parent;
            }
            return null;
        }

        static GeometryModel3D StanceTransformed(GeometryModel3D model, Matrix3D adjustment)
        {
            var transform = model.Transform.Value; transform.Append(adjustment);
            var result = new GeometryModel3D(model.Geometry, model.Material) { BackMaterial = model.BackMaterial, Transform = new MatrixTransform3D(transform) };
            if (model.Geometry != null && model.Geometry.IsFrozen && (model.Material == null || model.Material.IsFrozen) && (model.BackMaterial == null || model.BackMaterial.IsFrozen)) result.Freeze();
            return result;
        }

        GeometryModel3D StanceModel(GeometryModel3D model, Vehicle.Piece piece)
        {
            if (model == null || vehicle == null) return model;
            EnsureStanceBounds();
            var wheel = StanceWheelBone(piece.Bone);
            if (!wheel.HasValue)
            {
                double height = suspensionHeight + stanceBodyLift; if (height == 0) return model;
                var body = Matrix3D.Identity; body.Translate(new Vector3D(0, 0, height)); return StanceTransformed(model, body);
            }
            var settings = Vehicle.FrontWheel(vehicle.Bones[wheel.Value].Name) ? frontStance : rearStance;
            if (settings.IsDefault && wheelDiameter == 1 && wheelWidth == 1) return model;
            MatrixTransform3D adjustment;
            if (!stanceTransforms.TryGetValue(wheel.Value, out adjustment))
            {
                Rect3D bounds; if (!stanceWheelBounds.TryGetValue(wheel.Value, out bounds)) return model;
                double side = bounds.X + bounds.SizeX / 2 < vehicle.Center.X ? -1 : 1;
                adjustment = new MatrixTransform3D(StanceMatrix(bounds, side, settings, wheelDiameter, wheelWidth)); adjustment.Freeze(); stanceTransforms[wheel.Value] = adjustment;
            }
            return StanceTransformed(model, adjustment.Matrix);
        }

        void AddStanceTool(Panel tools)
        {
            stanceTool = Button("", ShowStance);
            stanceTool.Content = StudioIcons.Image("suspension");
            stanceTool.ToolTip = Ui.Text("Колёса и подвеска", "Wheels and suspension"); tools.Children.Add(stanceTool);
            RegisterViewportTool(stanceTool, () => stancePopup, CloseStancePopup);
            stanceTool.MouseEnter += (s, e) => { if (stanceLeave != null) stanceLeave.Stop(); ShowStance(); };
            stanceTool.MouseLeave += (s, e) => { if (stanceLeave != null) stanceLeave.Start(); };
            PreviewMouseDown += (s, e) => { if (!stanceTool.IsMouseOver) CloseStancePopup(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && stancePopup != null) { CloseStancePopup(); e.Handled = true; } };
            Deactivated += (s, e) => CloseStancePopup();
            Closed += (s, e) => CloseStancePopup();
        }

        static XDocument ReadStancePresets()
        {
            string path = StudioPaths.Setting("stance-presets.xml");
            if (!File.Exists(path)) return new XDocument(new XElement("presets"));
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            {
                var document = XDocument.Load(reader); if (document.Root == null || document.Root.Name != "presets") throw new InvalidDataException("Invalid suspension preset library.");
                return document;
            }
        }

        static void WriteStancePresets(XDocument document)
        {
            string path = StudioPaths.Setting("stance-presets.xml"), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try { document.Save(temporary); if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        static double? ParseStanceValue(string text, string suffix, double min, double max)
        {
            string number = (text ?? "").Trim();
            if (!String.IsNullOrEmpty(suffix) && number.EndsWith(suffix, StringComparison.Ordinal))
                number = number.Substring(0, number.Length - suffix.Length).TrimEnd();
            double value;
            return Double.TryParse(number.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !Double.IsNaN(value) && !Double.IsInfinity(value) && value >= min && value <= max ? (double?)value : null;
        }

        StackPanel CreateStancePanel()
        {
            var body = new StackPanel { Width = 310, Margin = new Thickness(8) }; body.Resources.MergedDictionaries.Add(Resources);
            var panelTitle = new TextBlock { Text = Ui.Text("Колёса и подвеска", "Wheels and suspension"), Margin = new Thickness(0, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
            body.Children.Add(panelTitle);
            var presets = new ComboBox { Height = 24, Style = PlateChoiceStyle(), ToolTip = Ui.Text("Пресеты", "Presets") }; body.Children.Add(presets);
            var names = new DockPanel { Margin = new Thickness(0, 4, 0, 7) };
            var save = HeaderIcon(new TextBlock { Text = "+" }, Ui.Text("Сохранить пресет", "Save preset"), () => { });
            var delete = HeaderIcon(new TextBlock { Text = "−" }, Ui.Text("Удалить пресет", "Delete preset"), () => { });
            DockPanel.SetDock(delete, Dock.Right); names.Children.Add(delete); DockPanel.SetDock(save, Dock.Right); names.Children.Add(save);
            var name = new TextBox { MaxLength = 80, Height = 25, ToolTip = Ui.Text("Имя пресета", "Preset name") }; names.Children.Add(name); body.Children.Add(names);
            var sliders = new List<Slider>(); var readers = new List<Func<double>>(); bool syncing = false;
            Action changed = () => { QueueEditHistory(); stanceTransforms.Clear(); if (IsIsolated) FrameIsolation(); RefreshScene(); };
            Func<string, Grid> row = title =>
            {
                var result = new Grid(); result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) }); result.ColumnDefinitions.Add(new ColumnDefinition()); result.ColumnDefinitions.Add(new ColumnDefinition());
                result.Children.Add(new TextBlock { Text = title, FontSize = 11, VerticalAlignment = VerticalAlignment.Center }); body.Children.Add(result); return result;
            };
            Action<Grid, int, string, double, double, double, Func<double>, Action<double>, string, bool> field = (parent, column, title, min, max, step, read, write, suffix, shared) =>
            {
                var slider = new Slider { Minimum = min, Maximum = max, Value = read() }; sliders.Add(slider); readers.Add(read);
                var control = SceneValueField(slider, new TextBlock(), value => ParseStanceValue(value, suffix, min, max), step, step,
                    title, value => value.ToString("0.###", CultureInfo.InvariantCulture) + suffix);
                control.Width = shared ? 215 : 104; Grid.SetColumn(control, column); if (shared) Grid.SetColumnSpan(control, 2); parent.Children.Add(control);
                slider.ValueChanged += (s, e) => { if (!syncing) { write(slider.Value); changed(); } };
            };
            string heightTitle = Ui.Text("Высота, м", "Ride height, m");
            field(row(heightTitle), 1, heightTitle, -0.5, 0.5, 0.005, () => suspensionHeight, value => suspensionHeight = value, "", true);
            string diameterTitle = Ui.Text("Размер", "Diameter");
            field(row(diameterTitle), 1, diameterTitle, 0.5, 2, 0.01, () => wheelDiameter, value => wheelDiameter = value, "×", true);
            string widthTitle = Ui.Text("Ширина", "Width");
            field(row(widthTitle), 1, widthTitle, 0.3, 3, 0.01, () => wheelWidth, value => wheelWidth = value, "×", true);
            var heading = row(""); heading.Margin = new Thickness(0, 3, 0, 3);
            foreach (int axle in new[] { 1, 2 }) { var label = new TextBlock { Text = axle == 1 ? Ui.Text("Передняя ось", "Front axle") : Ui.Text("Задняя ось", "Rear axle"), FontSize = 11 }; Grid.SetColumn(label, axle); heading.Children.Add(label); }
            var camberRow = row(Ui.Text("Развал", "Camber")); var offsetRow = row(Ui.Text("Вылет, м", "Offset, m"));
            // Register fields in visual order so numeric keyboard navigation follows the rows.
            foreach (int axle in new[] { 1, 2 })
            {
                bool front = axle == 1;
                field(camberRow, axle, Ui.Text("Развал", "Camber"), -30, 30, 0.25, () => (front ? frontStance : rearStance).Camber, value => (front ? frontStance : rearStance).Camber = value, "°", false);
            }
            foreach (int axle in new[] { 1, 2 })
            {
                bool front = axle == 1;
                field(offsetRow, axle, Ui.Text("Вылет, м", "Offset, m"), -0.5, 0.5, 0.005, () => (front ? frontStance : rearStance).Offset, value => (front ? frontStance : rearStance).Offset = value, "", false);
            }
            Action sync = () =>
            {
                syncing = true;
                try { for (int i = 0; i < readers.Count; i++) sliders[i].Value = readers[i](); }
                finally { syncing = false; }
            };
            bool loadingPresets = false; string shownModel = null; Vehicle shownVehicle = null; long shownRevision = -1;
            var importLegacy = Button(Ui.Text("Импорт прежних общих пресетов", "Import previous shared presets"), () => { });
            importLegacy.Visibility = Visibility.Collapsed;
            importLegacy.ToolTip = Ui.Text("Скопировать старые общие пресеты для текущей модели, сохранив оригиналы.", "Copy previous unassigned presets to this model, retaining the originals.");
            Action load = () =>
            {
                string model = CurrentStancePresetModel(); bool sameModel = model == shownModel && Object.ReferenceEquals(shownVehicle, vehicle);
                string selected = sameModel ? presets.SelectedItem as string : null;
                loadingPresets = true;
                try
                {
                    var document = ReadStancePresets();
                    var titles = ModelStancePresets(document, model).Select(item => (string)item.Attribute("name")).Where(value => !String.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    presets.ItemsSource = titles;
                    presets.SelectedItem = selected;
                    if (!sameModel) name.Clear();
                    bool active = !String.IsNullOrEmpty(model) && vehicle != null;
                    presets.IsEnabled = save.IsEnabled = delete.IsEnabled = name.IsEnabled = active;
                    importLegacy.Visibility = active && document.Root.Elements("preset").Any(item => item.Element("stance") != null && !String.IsNullOrWhiteSpace((string)item.Attribute("name")) && !titles.Contains((string)item.Attribute("name"), StringComparer.OrdinalIgnoreCase)) ? Visibility.Visible : Visibility.Collapsed;
                    panelTitle.Text = Ui.Text("Колёса и подвеска", "Wheels and suspension") + (model.Length == 0 ? "" : " · " + model);
                    presets.ToolTip = Ui.Text("Пресеты модели:", "Model presets:") + " " + model;
                    shownModel = model; shownVehicle = vehicle; shownRevision = stancePresetRevision;
                }
                catch (Exception ex) { status.Text = ex.Message; }
                finally { loadingPresets = false; }
            };
            presets.SelectionChanged += (s, e) =>
            {
                if (loadingPresets) return;
                string selected = presets.SelectedItem as string; if (selected == null) return;
                try { var node = ModelStancePresets(ReadStancePresets(), CurrentStancePresetModel()).First(item => String.Equals((string)item.Attribute("name"), selected, StringComparison.OrdinalIgnoreCase)); RestoreStanceSettings(node.Element("stance")); name.Text = selected; sync(); changed(); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            save.Click += (s, e) =>
            {
                string title = name.Text.Trim(); if (title.Length == 0) { name.Focus(); return; }
                name.Focus(); // Commit any numeric field before capturing its preset values.
                try { var document = ReadStancePresets(); StoreModelStancePreset(document, CurrentStancePresetModel(), title, CaptureStanceSettings()); WriteStancePresets(document); stancePresetRevision++; load(); presets.SelectedItem = title; UpdateAreaCopies(); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            delete.Click += (s, e) => { string title = presets.SelectedItem as string; if (title == null) return; try { var document = ReadStancePresets(); RemoveModelStancePreset(document, CurrentStancePresetModel(), title); WriteStancePresets(document); stancePresetRevision++; load(); UpdateAreaCopies(); } catch (Exception ex) { status.Text = ex.Message; } };
            importLegacy.Click += (s, e) => { try { var document = ReadStancePresets(); ImportLegacyStancePresets(document, CurrentStancePresetModel()); WriteStancePresets(document); stancePresetRevision++; load(); UpdateAreaCopies(); } catch (Exception ex) { status.Text = ex.Message; } };
            body.Children.Add(Button(Ui.Text("Сбросить", "Reset"), () => { RestoreStanceSettings(null); presets.SelectedItem = null; sync(); changed(); }));
            body.Children.Add(importLegacy);
            load();
            ObserveArea(body, () => { sync(); if (shownModel != CurrentStancePresetModel() || !Object.ReferenceEquals(shownVehicle, vehicle) || shownRevision != stancePresetRevision) load(); });
            return body;
        }

        void ShowStance()
        {
            CloseOtherViewportTools(stanceTool);
            if (vehicle == null || loading || stancePopup != null) return;
            var body = CreateStancePanel();
            var popup = stancePopup = new Popup { PlacementTarget = stanceTool, Placement = PlacementMode.Right, StaysOpen = true, Child = new Border { Background = StudioTheme.Panel, Child = body } };
            var leave = stanceLeave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
            leave.Tick += (s, e) => { leave.Stop(); if (ReferenceEquals(stancePopup, popup) && !stanceTool.IsMouseOver && !body.IsMouseOver && !body.IsKeyboardFocusWithin && !body.Children.OfType<ComboBox>().Any(field => field.IsDropDownOpen)) CloseStancePopup(); };
            body.MouseEnter += (s, e) => leave.Stop(); body.MouseLeave += (s, e) => { if (popup.IsOpen) leave.Start(); }; body.LostKeyboardFocus += (s, e) => { if (popup.IsOpen) leave.Start(); };
            popup.Closed += (s, e) => { leave.Stop(); if (ReferenceEquals(stancePopup, popup)) { stancePopup = null; ToolTipService.SetIsEnabled(stanceTool, true); } };
            body.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { CloseStancePopup(); e.Handled = true; } };
            ToolTipService.SetIsEnabled(stanceTool, false); popup.IsOpen = true;
        }
    }
}
