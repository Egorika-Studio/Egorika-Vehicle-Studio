using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using CodeWalker.Utils;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        PlateStyle selectedPlateStyle;
        string plateText, customPlatePath;
        BitmapSource customPlateImage;
        Button platesTool;
        Popup platePopup;
        DispatcherTimer plateCloseDelay;
        Action<bool> finishPlatePopup;
        Func<bool> keepPlatePopup;
        bool importingPlateBackground;

        void ClosePlatePopup(bool applyPending)
        {
            if (plateCloseDelay != null) plateCloseDelay.Stop();
            if (finishPlatePopup != null) finishPlatePopup(applyPending);
        }

        void AddPlateTool(Panel tools)
        {
            platesTool = Button("", ShowLicensePlates);
            platesTool.Content = StudioIcons.Image("license-plate");
            platesTool.ToolTip = Ui.Text("Номерные знаки", "License plates");
            tools.Children.Add(platesTool);
            RegisterViewportTool(platesTool, () => platePopup, () => ClosePlatePopup(true));
            plateCloseDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
            plateCloseDelay.Tick += (s, e) =>
            {
                plateCloseDelay.Stop();
                if (!platesTool.IsMouseOver && !importingPlateBackground && (keepPlatePopup == null || !keepPlatePopup())) ClosePlatePopup(true);
            };
            platesTool.MouseEnter += (s, e) => { plateCloseDelay.Stop(); ShowLicensePlates(); };
            platesTool.MouseLeave += (s, e) => plateCloseDelay.Start();
            PreviewMouseDown += (s, e) => { if (!platesTool.IsMouseOver) ClosePlatePopup(true); };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && platePopup != null) { ClosePlatePopup(true); e.Handled = true; }
            };
            Deactivated += (s, e) => { if (!importingPlateBackground) ClosePlatePopup(true); };
            Closed += (s, e) => ClosePlatePopup(false);
        }

        void ResetPlateSettings(bool apply)
        {
            selectedPlateStyle = null; plateText = null; customPlatePath = null; customPlateImage = null;
            if (apply && vehicle != null) { vehicle.SetPlatePreview(null, null, null); RefreshScene(); }
        }

        sealed class PlateChoice
        {
            public string Label;
            public PlateStyle Style;
            public bool Custom;
            public override string ToString() { return Label; }
        }

        void ShowLicensePlates()
        {
            CloseOtherViewportTools(platesTool);
            if (loading || vehicle == null || platesTool == null || platePopup != null) return;
            var model = vehicle;
            var body = new DockPanel { Margin = new Thickness(4), Width = 140 };
            body.Resources.MergedDictionaries.Add(Resources);
            KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle);
            var heading = new TextBlock { Text = Ui.Text("Номерные знаки", "License plates"), FontSize = 11, Margin = new Thickness(2, 0, 0, 4) };
            DockPanel.SetDock(heading, Dock.Top); body.Children.Add(heading);
            var popup = platePopup = new Popup { PlacementTarget = platesTool, Placement = PlacementMode.Right,
                StaysOpen = true, Child = new Border { Background = StudioTheme.Panel, Child = body } };
            ToolTipService.SetIsEnabled(platesTool, false);
            var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            bool updating = false, finished = false;
            Action apply = () =>
            {
                delay.Stop();
                if (!ReferenceEquals(vehicle, model)) return;
                model.SetPlatePreview(selectedPlateStyle, plateText, customPlateImage);
                RefreshScene();
            };
            Action<bool> finish = flush =>
            {
                if (finished) return; finished = true;
                if (flush && delay.IsEnabled) apply();
                delay.Stop();
                if (ReferenceEquals(platePopup, popup))
                { plateCloseDelay.Stop(); platePopup = null; finishPlatePopup = null; keepPlatePopup = null; ToolTipService.SetIsEnabled(platesTool, true); }
                popup.IsOpen = false;
            };
            finishPlatePopup = finish;
            popup.Closed += (s, e) => finish(true);
            body.MouseEnter += (s, e) => { if (ReferenceEquals(platePopup, popup)) plateCloseDelay.Stop(); };
            body.MouseLeave += (s, e) => { if (ReferenceEquals(platePopup, popup) && popup.IsOpen) plateCloseDelay.Start(); };
            body.LostKeyboardFocus += (s, e) => { if (ReferenceEquals(platePopup, popup) && popup.IsOpen) plateCloseDelay.Start(); };
            body.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { ClosePlatePopup(true); e.Handled = true; }
            };
            if (!model.HasPlates)
            {
                body.Children.Add(new TextBlock { Text = Ui.Text("В модели нет материала vehicle_licenseplate с доступными текстурами фона и шрифта.",
                    "The model has no vehicle_licenseplate material with available background and font textures."), TextWrapping = TextWrapping.Wrap });
                keepPlatePopup = () => body.IsMouseOver;
                popup.IsOpen = true;
                return;
            }
            var footer = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            DockPanel.SetDock(footer, Dock.Bottom); body.Children.Add(footer);
            var import = HeaderIcon(StudioIcons.Image("Import"),
                Ui.Text("Загрузить фон PNG / DDS…", "Load PNG / DDS background…"), () => { });
            import.Width = 20; import.Height = 24; import.Padding = new Thickness(0);
            import.Margin = new Thickness(0, 0, 3, 0); footer.Children.Add(import);
            var text = new TextBox { MaxLength = 8, Height = 24, CharacterCasing = CharacterCasing.Upper,
                FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center,
                Text = plateText ?? model.OriginalPlateText,
                ToolTip = Ui.Text("Текст номера", "Plate text") + " · " + Ui.Text("До 8 символов: A–Z, 0–9 и пробел.", "Up to 8 characters: A–Z, 0–9 and space.") };
            System.Windows.Automation.AutomationProperties.SetName(text, Ui.Text("Текст номера", "Plate text"));
            Grid.SetColumn(text, 1); footer.Children.Add(text);
            keepPlatePopup = () => body.IsMouseOver || text.IsKeyboardFocusWithin;
            var choices = new ListBox { MaxHeight = Math.Min(180, SystemParameters.WorkArea.Height * 0.24), BorderThickness = new Thickness(0) };
            ScrollViewer.SetHorizontalScrollBarVisibility(choices, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(choices, ScrollBarVisibility.Auto);
            body.Children.Add(choices);
            var original = new PlateChoice { Label = Ui.Text("Материал модели", "Model material") };
            var custom = new PlateChoice { Label = Ui.Text("Свой фон", "Custom background"), Custom = true };
            var importedImage = customPlateImage;
            var importedPath = customPlatePath;
            Action<PlateChoice, BitmapSource> addChoice = (choice, background) =>
            {
                var card = new StackPanel { Margin = new Thickness(2) };
                var preview = new Image { Source = background, Height = 50, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
                card.Children.Add(preview);
                card.Children.Add(new TextBlock { Text = choice.Label, FontSize = 10, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                var item = new ListBoxItem { Content = card, Tag = choice, ToolTip = choice.Label, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                System.Windows.Automation.AutomationProperties.SetName(item, choice.Label);
                choices.Items.Add(item);
            };
            addChoice(original, model.PlateBackgroundPreview(null));
            foreach (var style in model.PlateStyles()) addChoice(new PlateChoice { Label = style.Name, Style = style }, model.PlateBackgroundPreview(style));
            Action sync = () =>
            {
                updating = true;
                text.Text = plateText ?? model.OriginalPlateText;
                var oldCustom = choices.Items.OfType<ListBoxItem>().FirstOrDefault(item => ((PlateChoice)item.Tag).Custom);
                if (oldCustom != null) choices.Items.Remove(oldCustom);
                if (importedImage != null) addChoice(custom, importedImage);
                choices.SelectedItem = choices.Items.OfType<ListBoxItem>().FirstOrDefault(item =>
                {
                    var choice = (PlateChoice)item.Tag;
                    return customPlateImage != null ? choice.Custom : selectedPlateStyle == null ? ReferenceEquals(choice, original) :
                        choice.Style != null && String.Equals(choice.Style.Name, selectedPlateStyle.Name, StringComparison.OrdinalIgnoreCase);
                }) ?? choices.Items[0];
                updating = false;
            };
            delay.Tick += (s, e) => apply();
            text.TextChanged += (s, e) =>
            {
                if (updating) return;
                var normalized = Vehicle.NormalizePlateText(text.Text);
                if (normalized != text.Text)
                {
                    int caret = text.CaretIndex;
                    updating = true; text.Text = normalized; text.CaretIndex = Math.Min(caret, normalized.Length); updating = false;
                }
                plateText = normalized;
                delay.Stop(); delay.Start();
            };
            Action importBackground = () =>
            {
                importingPlateBackground = true;
                ClosePlatePopup(true);
                var picker = new OpenFileDialog { Title = Ui.Text("Фон номера", "Plate background"),
                    Filter = "PNG / DDS (*.png;*.dds)|*.png;*.dds|Images (*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" };
                try
                {
                    if (picker.ShowDialog(this) != true || !ReferenceEquals(vehicle, model)) return;
                    var bitmap = ReadPlateBackground(picker.FileName);
                    var folder = Path.Combine(Path.GetTempPath(), "EgorikaVehicle-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    previewFolders.Add(folder);
                    var path = Path.Combine(folder, "plate-background.png");
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var stream = new FileStream(path, FileMode.CreateNew)) encoder.Save(stream);
                    customPlatePath = path; customPlateImage = bitmap;
                    apply();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Ui.Text("Ошибка текстуры", "Texture error")); }
                finally
                {
                    importingPlateBackground = false;
                    if (ReferenceEquals(vehicle, model) && !loading) { ShowLicensePlates(); plateCloseDelay.Start(); }
                }
            };
            import.Click += (s, e) => importBackground();
            choices.SelectionChanged += (s, e) =>
            {
                if (updating) return;
                var row = choices.SelectedItem as ListBoxItem;
                var choice = row == null ? null : row.Tag as PlateChoice;
                if (choice == null) return;
                if (choice.Custom) { customPlateImage = importedImage; customPlatePath = importedPath; apply(); return; }
                selectedPlateStyle = choice.Style; customPlateImage = null; customPlatePath = null;
                apply();
            };
            var reset = HeaderIcon(StudioIcons.Image("Revert"), Ui.Text("Сбросить", "Reset"),
                () => { importedImage = null; importedPath = null; ResetPlateSettings(false); sync(); apply(); });
            reset.Width = 20; reset.Height = 24; reset.Padding = new Thickness(0);
            reset.Margin = new Thickness(3, 0, 0, 0); Grid.SetColumn(reset, 2); footer.Children.Add(reset);
            sync();
            popup.IsOpen = true;
            choices.ScrollIntoView(choices.SelectedItem);
        }

        static Style PlateChoiceStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
              <Setter Property='Background' Value='#343434'/><Setter Property='Foreground' Value='#E1E1E1'/>
              <Setter Property='ItemContainerStyle'><Setter.Value><Style TargetType='ComboBoxItem'>
                <Setter Property='Foreground' Value='#E1E1E1'/><Setter Property='Template'><Setter.Value>
                <ControlTemplate TargetType='ComboBoxItem'><Border x:Name='Item' Background='#343434' Padding='8,5'>
                  <ContentPresenter/></Border><ControlTemplate.Triggers>
                  <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Item' Property='Background' Value='#386499'/></Trigger>
                  <Trigger Property='IsSelected' Value='True'><Setter TargetName='Item' Property='Background' Value='#31577E'/></Trigger>
                </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
              </Style></Setter.Value></Setter>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'><Grid x:Name='Root'>
                <ToggleButton Focusable='False' IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
                  <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
                    <Border Background='#343434' CornerRadius='3'><Grid><TextBlock Text='▾' Foreground='#E1E1E1'
                      HorizontalAlignment='Right' VerticalAlignment='Center' Margin='8'/></Grid></Border>
                  </ControlTemplate></ToggleButton.Template>
                </ToggleButton>
                <ContentPresenter IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='8,4,28,4'
                  HorizontalAlignment='Left' VerticalAlignment='Center'/>
                <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False'>
                  <Border Background='#343434' BorderBrush='#4A4A4A' BorderThickness='1' Width='{Binding ActualWidth, ElementName=Root}'>
                    <ScrollViewer MaxHeight='250' CanContentScroll='True'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>
                  </Border>
                </Popup>
              </Grid></ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        internal static BitmapSource ReadPlateBackground(string path)
        {
            const int maxSide = 2048;
            if (new FileInfo(path).Length > 32 * 1024 * 1024) throw new InvalidDataException(Ui.Text("Файл фона должен быть не больше 32 МБ.", "The background file must not exceed 32 MB."));
            BitmapSource bitmap;
            if (Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase))
            {
                var data = File.ReadAllBytes(path);
                if (data.Length < 128 || BitConverter.ToUInt32(data, 0) != 0x20534444 ||
                    BitConverter.ToUInt32(data, 12) == 0 || BitConverter.ToUInt32(data, 16) == 0 ||
                    BitConverter.ToUInt32(data, 12) > maxSide || BitConverter.ToUInt32(data, 16) > maxSide)
                    throw new InvalidDataException(Ui.Text("Некорректный DDS или размер больше 2048 × 2048.", "Invalid DDS or dimensions exceed 2048 × 2048."));
                var texture = DDSIO.GetTexture(data);
                int width = Convert.ToInt32(typeof(CodeWalker.GameFiles.Texture).GetProperty("Width").GetValue(texture, null));
                int height = Convert.ToInt32(typeof(CodeWalker.GameFiles.Texture).GetProperty("Height").GetValue(texture, null));
                bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, DDSIO.GetPixels(texture, 0), width * 4);
            }
            else
                using (var stream = File.OpenRead(path))
                {
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                    var frame = decoder.Frames[0];
                    if (frame.PixelWidth > maxSide || frame.PixelHeight > maxSide)
                        throw new InvalidDataException(Ui.Text("Максимальный размер фона — 2048 × 2048.", "The maximum background dimensions are 2048 × 2048."));
                    var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    var pixels = new byte[checked(frame.PixelWidth * frame.PixelHeight * 4)];
                    converted.CopyPixels(pixels, frame.PixelWidth * 4, 0);
                    bitmap = BitmapSource.Create(frame.PixelWidth, frame.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, frame.PixelWidth * 4);
                }
            bitmap.Freeze();
            return bitmap;
        }

        XElement CapturePlateSettings()
        {
            var settings = new XElement("plate");
            if (plateText != null) settings.Add(new XAttribute("text", plateText));
            if (selectedPlateStyle != null)
            {
                var rect = selectedPlateStyle.FontExtents;
                settings.Add(new XElement("style", new XElement("DiffuseMapName", selectedPlateStyle.Name),
                    new XElement("NormalMapName", selectedPlateStyle.NormalName),
                    new XElement("FontColor", new XAttribute("value", "0xFF" + selectedPlateStyle.FontColor.R.ToString("X2") +
                        selectedPlateStyle.FontColor.G.ToString("X2") + selectedPlateStyle.FontColor.B.ToString("X2"))),
                    new XElement("FontExtents", new XAttribute("x", rect.Left), new XAttribute("y", rect.Top),
                        new XAttribute("z", rect.Right), new XAttribute("w", rect.Bottom))));
            }
            return settings;
        }

        void RestorePlateSettings(XElement root, string customPath)
        {
            var settings = root.Element("plate");
            selectedPlateStyle = settings == null ? null : PlateStyle.FromXml(settings.Element("style"));
            var text = settings == null ? null : (string)settings.Attribute("text");
            plateText = text == null ? null : Vehicle.NormalizePlateText(text);
            customPlateImage = String.IsNullOrEmpty(customPath) ? null : ReadPlateBackground(customPath);
            customPlatePath = customPath;
            vehicle.SetPlatePreview(selectedPlateStyle, plateText, customPlateImage);
        }

        static byte[] PlateImageBytes(BitmapSource image)
        {
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            return pixels;
        }

        static void CheckPlatePreview(Vehicle model, List<string> lines)
        {
            if (!model.HasPlates || model.PlateImage == null) throw new InvalidOperationException("The vehicle's plate shader was not detected.");
            var styles = model.PlateStyles();
            var blue = styles.FirstOrDefault(style => style.Name == "plate02");
            if (blue == null || blue.FontColor != Color.FromRgb(207, 158, 0)) throw new InvalidOperationException("Plate background/font-color presets were not resolved.");
            var original = PlateImageBytes(model.PlateImage);
            if (model.PlateBackgroundPreview(null) == null || styles.Any(style =>
            {
                var background = model.PlateBackgroundPreview(style);
                return background == null || !background.IsFrozen || background.PixelWidth <= 0 || background.PixelHeight <= 0;
            }) || !original.SequenceEqual(PlateImageBytes(model.PlateImage)))
                throw new InvalidOperationException("Plate gallery thumbnails are missing or altered the active plate.");
            lines.Add("Plate gallery: original and all " + styles.Length + " background previews are available without changing the active material.");
            var geometry = model.Levels.Values.SelectMany(level => level).First(piece => piece.Plate != null);
            model.SetPlatePreview(blue, "AB 123CD", null);
            var changed = model.PlateImage;
            if (original.SequenceEqual(PlateImageBytes(changed)) || model.Preview(geometry).Geometry != geometry.Model.Geometry)
                throw new InvalidOperationException("Changing the plate texture did not update it or changed geometry.");
            var preview = model.Preview(geometry).Material;
            if (preview != geometry.Plate.Material || preview == geometry.Model.Material)
                throw new InvalidOperationException("The updated plate material was not used by the viewport.");
            model.SetPlatePreview(null, null, null);
            if (!original.SequenceEqual(PlateImageBytes(model.PlateImage))) throw new InvalidOperationException("Reset did not restore the original plate.");
            if (Vehicle.NormalizePlateText("ab-12ж 3456789") != "AB12 345" ||
                !Vehicle.PlateIndices("A 0Z").SequenceEqual(new[] { 10, 63, 0, 35, 63, 63, 63, 63 }))
                throw new InvalidOperationException("Plate character validation or atlas indexing failed.");
            var solid = Enumerable.Repeat((byte)255, 16 * 4 * 4).ToArray();
            var atlas = new byte[16 * 4 * 4];
            // Only A is solid in the synthetic distance-field atlas. The space cell stays empty.
            for (int channel = 0; channel < 3; channel++) atlas[10 * 4 + channel] = 255;
            var bg = new PlatePixels(BitmapSource.Create(16, 4, 96, 96, PixelFormats.Bgra32, null, solid, 64));
            var font = new PlatePixels(BitmapSource.Create(16, 4, 96, 96, PixelFormats.Bgra32, null, atlas, 64));
            var styleTest = new PlateStyle { FontColor = Color.FromRgb(19, 37, 73), FontExtents = new Rect(0, 0, 1, 1) };
            var composite = Vehicle.ComposePlate(bg, null, font, styleTest, Vehicle.PlateIndices("A       "), 16, 4, 0.5, 10);
            var bytes = PlateImageBytes(composite);
            int letter = (128 * 512 + 32) * 4, blank = (128 * 512 + 224) * 4;
            if (bytes[letter] != 73 || bytes[letter + 1] != 37 || bytes[letter + 2] != 19 || bytes[blank] != 255 ||
                bytes.Where((value, index) => index % 4 == 3).Any(value => value != 255))
                throw new InvalidOperationException("Distance-field glyphs, tint, spaces or plate opacity were composed incorrectly.");
            var transparent = new PlatePixels(BitmapSource.Create(16, 4, 96, 96, PixelFormats.Bgra32, null, new byte[16 * 4 * 4], 64));
            var transparentResult = Vehicle.ComposePlate(bg, transparent, font, styleTest, Vehicle.PlateIndices("A       "), 16, 4, 0.5, 10);
            if (!bytes.SequenceEqual(PlateImageBytes(transparentResult))) throw new InvalidOperationException("Transparent custom texels erased the plate background.");
            lines.Add("License plates: game backgrounds, font tint, SDF glyphs, text/spaces, opaque custom composition, reset and unchanged geometry passed.");
        }
    }
}
