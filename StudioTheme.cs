using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Runtime.InteropServices;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SentinelViewer
{
    static class StudioTheme
    {
        internal static Style PopupToggleStyle()
        {
            var resources = new ResourceDictionary(); Add(resources, typeof(ToggleButton), Field, Text, true);
            return (Style)resources[typeof(ToggleButton)];
        }
        internal static void PopupListWheel(ListBox list)
        {
            list.Tag = "PopupChoices";
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            list.PreviewMouseWheel += (s, e) =>
            {
                var scroll = FindScroll(list);
                if (scroll != null)
                {
                    double step = SystemParameters.WheelScrollLines < 0 ? scroll.ViewportHeight : Math.Max(1, SystemParameters.WheelScrollLines) * (scroll.CanContentScroll ? 1 : 18);
                    scroll.ScrollToVerticalOffset(Math.Max(0, Math.Min(scroll.ScrollableHeight, scroll.VerticalOffset - e.Delta / 120.0 * step)));
                }
                e.Handled = true; // A popup must not scroll the editor underneath it.
            };
        }

        static ScrollViewer FindScroll(DependencyObject root)
        {
            var scroll = root as ScrollViewer; if (scroll != null) return scroll;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var found = FindScroll(VisualTreeHelper.GetChild(root, i)); if (found != null) return found; }
            return null;
        }

        internal static void DismissPopupOutside(FrameworkElement field, Popup popup)
        {
            // No exclusive mouse capture: the owning window and other editors stay interactive.
            popup.StaysOpen = true;
            Window window = null;
            MouseButtonEventHandler outside = (s, e) =>
            {
                if (!popup.IsOpen || field.IsMouseOver || popup.Child != null && popup.Child.IsMouseOver) return;
                var source = e.OriginalSource as DependencyObject;
                if (source != null && (field.IsAncestorOf(source) || popup.Child != null && popup.Child.IsAncestorOf(source))) return;
                popup.IsOpen = false;
            };
            EventHandler deactivated = (s, e) => popup.IsOpen = false;
            RoutedEventHandler detach = (s, e) =>
            {
                popup.IsOpen = false;
                if (window != null) { window.PreviewMouseDown -= outside; window.Deactivated -= deactivated; window = null; }
            };
            field.Loaded += (s, e) => { if (window != null) return; window = Window.GetWindow(field); if (window != null) { window.PreviewMouseDown += outside; window.Deactivated += deactivated; } };
            field.Unloaded += detach;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(System.IntPtr window, int attribute, ref int value, int size);

        static Style ScrollbarStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
              <Setter Property='Width' Value='12'/><Setter Property='Background' Value='#292929'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
                <Border Background='{TemplateBinding Background}'>
                  <Track x:Name='PART_Track' Orientation='{TemplateBinding Orientation}' IsDirectionReversed='True'
                      Minimum='{TemplateBinding Minimum}' Maximum='{TemplateBinding Maximum}' Value='{TemplateBinding Value}' ViewportSize='{TemplateBinding ViewportSize}'>
                    <Track.DecreaseRepeatButton><RepeatButton x:Name='Dec' Command='{x:Static ScrollBar.PageUpCommand}' Focusable='False'>
                      <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
                    </RepeatButton></Track.DecreaseRepeatButton>
                    <Track.Thumb><Thumb x:Name='Handle' MinHeight='18' Width='8' Background='#666666'>
                      <Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='{TemplateBinding Background}' CornerRadius='3'/></ControlTemplate></Thumb.Template>
                    </Thumb></Track.Thumb>
                    <Track.IncreaseRepeatButton><RepeatButton x:Name='Inc' Command='{x:Static ScrollBar.PageDownCommand}' Focusable='False'>
                      <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
                    </RepeatButton></Track.IncreaseRepeatButton>
                  </Track>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='Orientation' Value='Horizontal'>
                    <Setter Property='Width' Value='Auto'/><Setter Property='Height' Value='12'/>
                    <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
                    <Setter TargetName='Handle' Property='Width' Value='Auto'/><Setter TargetName='Handle' Property='Height' Value='8'/>
                    <Setter TargetName='Handle' Property='MinHeight' Value='0'/><Setter TargetName='Handle' Property='MinWidth' Value='18'/>
                    <Setter TargetName='Dec' Property='Command' Value='{x:Static ScrollBar.PageLeftCommand}'/><Setter TargetName='Inc' Property='Command' Value='{x:Static ScrollBar.PageRightCommand}'/>
                  </Trigger>
                  <Trigger SourceName='Handle' Property='IsMouseOver' Value='True'><Setter TargetName='Handle' Property='Background' Value='#8A8A8A'/></Trigger>
                  <Trigger SourceName='Handle' Property='IsDragging' Value='True'><Setter TargetName='Handle' Property='Background' Value='#A0A0A0'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        internal static ContextMenu PopupMenu(FrameworkElement target)
        {
            var menu=new ContextMenu { PlacementTarget = target, Background = Panel, BorderThickness = new Thickness(0), Padding = new Thickness(4) };
            menu.Resources[typeof(MenuItem)]=MainMenuItemStyle();menu.Resources[typeof(Separator)]=MainMenuSeparatorStyle();return menu;
        }
        internal static readonly Brush Header = Brush(48, 48, 48);
        internal static readonly FontFamily UiFont = new FontFamily(new System.Uri(StudioPaths.Root, System.UriKind.Absolute), "./assets/fonts/#Source Sans 3");

        internal static Style ToolbarButtonStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
              <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='BorderThickness' Value='0'/><Setter Property='Padding' Value='4,1'/><Setter Property='Focusable' Value='False'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
                <Border x:Name='Face' Background='{TemplateBinding Background}' CornerRadius='3' Padding='{TemplateBinding Padding}'>
                  <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                </Border><ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Face' Property='Background' Value='#484848'/></Trigger>
                  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Face' Property='Background' Value='#587FA7'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        static Style ContextMenuStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContextMenu'>
              <Setter Property='Background' Value='#252525'/><Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='Padding' Value='5'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
                <Border Background='{TemplateBinding Background}' BorderBrush='#171717' BorderThickness='1' CornerRadius='5' Padding='{TemplateBinding Padding}'>
                  <ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer>
                </Border>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }
        public static readonly Brush Background = Brush(31, 31, 31);
        public static readonly Brush Panel = Brush(40, 40, 40);
        static readonly Brush Field = Brush(52, 52, 52);
        static readonly Brush Line = Brush(74, 74, 74);
        static readonly Brush Text = Brush(225, 225, 225);
        static readonly Brush Accent = Brush(56, 100, 153);

        public static Style MainMenuSeparatorStyle()
        {
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(Border.BackgroundProperty, Line);
            line.SetValue(FrameworkElement.HeightProperty, 1.0);
            line.SetValue(FrameworkElement.MarginProperty, new Thickness(9, 4, 9, 4));
            line.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            var style = new Style(typeof(Separator));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Separator)) { VisualTree = line }));
            return style;
        }

        public static Style MainMenuItemStyle()
        {
            return (Style)XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='MenuItem'>
  <Setter Property='Foreground' Value='#E1E1E1'/>
  <Setter Property='Padding' Value='7,3'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='MenuItem'>
        <Border x:Name='Row'
                Background='{TemplateBinding Background}' CornerRadius='3' Padding='{TemplateBinding Padding}'>
          <Grid>
            <Grid.ColumnDefinitions><ColumnDefinition x:Name='IconColumn' Width='0'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/><ColumnDefinition x:Name='ArrowColumn' Width='0'/></Grid.ColumnDefinitions>
            <ContentPresenter x:Name='Icon' ContentSource='Icon' Width='16' Height='16' VerticalAlignment='Center' HorizontalAlignment='Center'/>
            <TextBlock x:Name='Check' Text='✓' Visibility='Collapsed' HorizontalAlignment='Center' VerticalAlignment='Center'/>
            <ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
            <TextBlock Grid.Column='2' Text='{TemplateBinding InputGestureText}' Foreground='#999999' VerticalAlignment='Center'/>
            <TextBlock x:Name='Arrow' Grid.Column='3' Text='›' Visibility='Collapsed' Margin='8,0,0,0' VerticalAlignment='Center'/>
            <Popup x:Name='PART_Popup' Placement='Bottom' AllowsTransparency='True'
                   IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'
                   PlacementTarget='{Binding RelativeSource={RelativeSource TemplatedParent}}'>
              <Border Background='#252525' BorderBrush='#171717' BorderThickness='1' CornerRadius='5' Padding='5'>
                <ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsHighlighted' Value='True'>
            <Setter TargetName='Row' Property='Background' Value='#414141'/>
          </Trigger>
          <Trigger Property='IsSubmenuOpen' Value='True'>
            <Setter TargetName='Row' Property='Background' Value='#414141'/>
          </Trigger>
          <Trigger Property='Role' Value='SubmenuHeader'>
            <Setter TargetName='PART_Popup' Property='Placement' Value='Right'/>
            <Setter TargetName='IconColumn' Property='Width' Value='24'/><Setter TargetName='ArrowColumn' Property='Width' Value='18'/>
            <Setter TargetName='Arrow' Property='Visibility' Value='Visible'/><Setter Property='MinHeight' Value='23'/><Setter Property='MinWidth' Value='170'/>
          </Trigger>
          <Trigger Property='Role' Value='SubmenuItem'>
            <Setter TargetName='IconColumn' Property='Width' Value='24'/><Setter TargetName='ArrowColumn' Property='Width' Value='18'/>
            <Setter Property='MinHeight' Value='23'/><Setter Property='MinWidth' Value='170'/>
          </Trigger>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='Icon' Property='Visibility' Value='Collapsed'/><Setter TargetName='Check' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.45'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
        }

        static Brush Brush(byte red, byte green, byte blue)
        {
            var value = new SolidColorBrush(Color.FromRgb(red, green, blue));
            value.Freeze();
            return value;
        }

        static Style ComboItemStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBoxItem'>
              <Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='Background' Value='Transparent'/><Setter Property='Padding' Value='7,3'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'><Border x:Name='Row' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}' CornerRadius='2'><ContentPresenter VerticalAlignment='Center'/></Border>
                <ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='#47739E'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='#385A7C'/></Trigger></ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        static Style ComboStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
              <Setter Property='Background' Value='#3D3D3D'/><Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='BorderThickness' Value='0'/><Setter Property='Padding' Value='6,2'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='MinHeight' Value='22'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
                <Grid><Border Background='{TemplateBinding Background}' CornerRadius='3'/>
                  <ContentPresenter x:Name='Selection' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' ContentTemplateSelector='{TemplateBinding ItemTemplateSelector}' Margin='6,2,22,2' VerticalAlignment='Center' IsHitTestVisible='False'/>
                  <ToggleButton x:Name='Drop' Focusable='False' Background='Transparent' IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}' ClickMode='Press'>
                    <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border x:Name='Face' Background='Transparent' CornerRadius='3'><Path Data='M 0,0 L 6,0 3,3 Z' Fill='#CCCCCC' Width='6' Height='3' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,7,0'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Face' Property='Background' Value='#185F85AB'/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
                  </ToggleButton>
                  <TextBox x:Name='PART_EditableTextBox' Visibility='Collapsed' Background='Transparent' Foreground='{TemplateBinding Foreground}' BorderThickness='0' Margin='4,1,22,1' VerticalContentAlignment='Center' IsReadOnly='{TemplateBinding IsReadOnly}'/>
                  <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False'>
                    <Border Background='#252525' BorderBrush='#171717' BorderThickness='1' CornerRadius='4' Padding='4' MinWidth='{TemplateBinding ActualWidth}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
                      <ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>
                    </Border>
                  </Popup>
                </Grid><ControlTemplate.Triggers>
                  <Trigger Property='IsEditable' Value='True'><Setter TargetName='PART_EditableTextBox' Property='Visibility' Value='Visible'/><Setter TargetName='Selection' Property='Visibility' Value='Collapsed'/><Setter TargetName='Drop' Property='Width' Value='20'/><Setter TargetName='Drop' Property='HorizontalAlignment' Value='Right'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        static Style CheckStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
              <Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='VerticalContentAlignment' Value='Center'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
                <Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition Width='18'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
                  <Border x:Name='Box' Width='13' Height='13' Background='#555555' CornerRadius='2' VerticalAlignment='Center'>
                    <Path x:Name='Tick' Data='M 2,6 L 5,9 11,2' Stroke='#EEEEEE' StrokeThickness='1.6' Visibility='Collapsed' Margin='1'/>
                  </Border><ContentPresenter Grid.Column='1' VerticalAlignment='Center' RecognizesAccessKey='True'/>
                </Grid><ControlTemplate.Triggers>
                  <Trigger Property='IsChecked' Value='True'><Setter TargetName='Tick' Property='Visibility' Value='Visible'/><Setter TargetName='Box' Property='Background' Value='#4777A7'/></Trigger>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='Opacity' Value='0.8'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        internal static Style ObjectVisibilityStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
              <Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='MinHeight' Value='20'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
                <Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition Width='20'/><ColumnDefinition Width='*'/><ColumnDefinition Width='24'/></Grid.ColumnDefinitions>
                  <Image x:Name='Kind' Source='{DynamicResource StudioIcon.Bone}' Width='14' Height='14' VerticalAlignment='Center'/>
                  <ContentPresenter Grid.Column='1' VerticalAlignment='Center' RecognizesAccessKey='True'/>
                  <Grid Grid.Column='2' Width='14' Height='14' VerticalAlignment='Center'>
                    <Image x:Name='Eye' Source='{DynamicResource StudioIcon.Eye}'/>
                    <Image x:Name='Hidden' Visibility='Collapsed' Source='{DynamicResource StudioIcon.EyeOff}'/>
                  </Grid>
                </Grid><ControlTemplate.Triggers>
                  <Trigger Property='Tag' Value='mesh'><Setter TargetName='Kind' Property='Source' Value='{DynamicResource StudioIcon.Mesh}'/></Trigger>
                  <Trigger Property='IsChecked' Value='False'><Setter TargetName='Eye' Property='Visibility' Value='Collapsed'/><Setter TargetName='Hidden' Property='Visibility' Value='Visible'/><Setter Property='Foreground' Value='#777777'/></Trigger>
                  <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }

        internal static Style ObjectRowStyle()
        {
            return (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TreeViewItem'>
              <Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='HorizontalAlignment' Value='Stretch'/><Setter Property='Foreground' Value='#DDDDDD'/><Setter Property='Margin' Value='0'/><Setter Property='Padding' Value='0'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TreeViewItem'>
                <StackPanel HorizontalAlignment='Stretch'>
                  <Border x:Name='Row' Background='Transparent'>
                    <DockPanel LastChildFill='True'>
                      <ToggleButton x:Name='Expander' DockPanel.Dock='Left' Width='16' Height='20' HorizontalAlignment='Left' Focusable='False' IsChecked='{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
                        <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'><Path x:Name='Arrow' Data='M 5,5 L 10,10 5,15' Stroke='#AAAAAA' StrokeThickness='1.2' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Arrow' Property='Data' Value='M 3,7 L 8,12 13,7'/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
                      </ToggleButton>
                      <ContentPresenter x:Name='PART_Header' ContentSource='Header' HorizontalAlignment='Stretch' VerticalAlignment='Center'/>
                    </DockPanel>
                  </Border>
                  <ItemsPresenter x:Name='ItemsHost' Margin='16,0,0,0' HorizontalAlignment='Stretch'/>
                </StackPanel><ControlTemplate.Triggers>
                  <Trigger Property='IsExpanded' Value='False'><Setter TargetName='ItemsHost' Property='Visibility' Value='Collapsed'/></Trigger>
                  <Trigger Property='HasItems' Value='False'><Setter TargetName='Expander' Property='Visibility' Value='Hidden'/></Trigger>
                  <Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='#304F6D'/></Trigger>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Row' Property='Background' Value='#353535'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }
        public static void Apply(Window window)
        {
            window.SourceInitialized += (s, e) =>
            {
                try { int enabled = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(window).Handle, 20, ref enabled, sizeof(int)); }
                catch (System.DllNotFoundException) { } catch (System.EntryPointNotFoundException) { }
            };
            window.Background = Background;
            window.Foreground = Text;
            window.FontFamily = UiFont;
            var resources = window.Resources;
            resources["StudioIcon.Mesh"] = StudioIcons.Source("mesh", Color.FromRgb(184, 133, 82));
            resources["StudioIcon.Bone"] = StudioIcons.Source("bone", Color.FromRgb(159, 170, 179));
            resources["StudioIcon.Eye"] = StudioIcons.Source("Visibility", Color.FromRgb(204, 204, 204));
            resources["StudioIcon.EyeOff"] = StudioIcons.Source("VisibilityOff", Color.FromRgb(119, 119, 119));
            resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = ScrollbarStyle();
            resources[SystemColors.WindowBrushKey] = Panel;
            resources[SystemColors.WindowTextBrushKey] = Text;
            resources[SystemColors.ControlBrushKey] = Field;
            resources[SystemColors.ControlTextBrushKey] = Text;
            resources[SystemColors.ControlDarkBrushKey] = Line;
            resources[SystemColors.HighlightBrushKey] = Accent;
            resources[SystemColors.HighlightTextBrushKey] = Brushes.White;
            Add(resources, typeof(TextBox), Field, Text);
            Add(resources, typeof(TreeView), Panel, Text);
            Add(resources, typeof(ListBox), Panel, Text);
            Add(resources, typeof(DataGrid), Panel, Text);
            Add(resources, typeof(DataGridRow), Panel, Text);
            Add(resources, typeof(System.Windows.Controls.Primitives.DataGridColumnHeader), Field, Text);
            Add(resources, typeof(ComboBox), Field, Text);
            Add(resources, typeof(ComboBoxItem), Field, Text);
            Add(resources, typeof(ContextMenu), Panel, Text);
            Add(resources, typeof(MenuItem), Panel, Text);
            Add(resources, typeof(Button), Field, Text, true);
            resources[typeof(ContextMenu)] = ContextMenuStyle();
            resources[typeof(MenuItem)] = MainMenuItemStyle();
            resources[typeof(Separator)] = MainMenuSeparatorStyle();
            resources[typeof(ComboBox)] = ComboStyle();
            resources[typeof(ComboBoxItem)] = ComboItemStyle();
            resources[typeof(CheckBox)] = CheckStyle();
            var tooltip = new Style(typeof(ToolTip));
            tooltip.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            tooltip.Setters.Add(new Setter(Control.BackgroundProperty, Brush(24, 24, 24)));
            tooltip.Setters.Add(new Setter(Control.ForegroundProperty, Text));
            tooltip.Setters.Add(new Setter(Control.BorderBrushProperty, Brush(16, 16, 16)));
            tooltip.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
            resources[typeof(ToolTip)] = tooltip;
            window.UseLayoutRounding = true;
            window.SnapsToDevicePixels = true;
            window.FontSize = 12;
        }

        static void Add(ResourceDictionary resources, System.Type type, Brush background, Brush text, bool button = false)
        {
            var style = new Style(type);
            style.Setters.Add(new Setter(Control.BackgroundProperty, background));
            style.Setters.Add(new Setter(Control.ForegroundProperty, text));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Line));
            if (button)
            {
                style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Medium));
                var template = new ControlTemplate(type);
                var frame = new FrameworkElementFactory(typeof(Border));
                frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
                frame.SetValue(Border.BorderBrushProperty, Line);
                frame.SetValue(Border.BorderThicknessProperty, new Thickness(0));
                frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
                var content = new FrameworkElementFactory(typeof(ContentPresenter));
                content.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
                content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                frame.AppendChild(content);
                template.VisualTree = frame;
                style.Setters.Add(new Setter(Control.TemplateProperty, template));
                var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                hover.Setters.Add(new Setter(Control.BackgroundProperty, Accent));
                style.Triggers.Add(hover);
            }
            resources[type] = style;
        }
    }
}
