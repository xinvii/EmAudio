using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

/// <summary>The tray icon's right-click menu, drawn in the panel's style.</summary>
sealed class TrayMenu
{
    readonly IAudio audio;
    readonly Settings settings;
    readonly Action about, exit;
    readonly ResourceDictionary styles = (ResourceDictionary)XamlReader.Parse(Styles.Replace("CHECK", Icons.Check.ToString(CultureInfo.InvariantCulture)).Replace("ARROW", Icons.ChevronRight.ToString(CultureInfo.InvariantCulture)));

    public TrayMenu(IAudio audio, Settings settings, Action about, Action exit)
    {
        this.audio = audio;
        this.settings = settings;
        this.about = about;
        this.exit = exit;
    }

    /// <summary>Opens the menu at the mouse. It is rebuilt every time, because devices come and go.</summary>
    public ContextMenu Open()
    {
        var menu = Build();
        menu.IsOpen = true;
        // Without the foreground, the keyboard and a click elsewhere would not reach the menu.
        if (PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
        CloseOnOutsideClick(menu);
        return menu;
    }

    /// <summary>
    /// Windows can refuse the foreground to a tray program, and then never reports clicks on other
    /// programs. So while the menu is open, look for such clicks directly.
    /// </summary>
    static void CloseOnOutsideClick(ContextMenu menu)
    {
        ButtonPressed(); // forgets the click that opened the menu
        int self = Process.GetCurrentProcess().Id;
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        watch.Tick += (s, e) =>
        {
            if (!ButtonPressed()) return;
            var mouse = Forms.Cursor.Position;
            GetWindowThreadProcessId(WindowFromPoint(new ScreenPoint { X = mouse.X, Y = mouse.Y }), out int owner);
            if (owner != self) menu.IsOpen = false;
        };
        menu.Closed += (s, e) => watch.Stop();
        watch.Start();
    }

    /// <summary>Whether a mouse button is down, or was pressed since the last call.</summary>
    static bool ButtonPressed()
    {
        const int Left = 1, Right = 2;
        // Not short-circuited: each call also clears that button's "was pressed" mark.
        return GetAsyncKeyState(Left) != 0 | GetAsyncKeyState(Right) != 0;
    }

    ContextMenu Build()
    {
        var theme = Theme.Read();
        var menu = new ContextMenu { FontFamily = Theme.Font, FontSize = Theme.FontSize, UseLayoutRounding = true };
        menu.Resources.MergedDictionaries.Add(styles);
        menu.Resources.MergedDictionaries.Add(SlimScrollBar.Style);
        menu.Resources[SlimScrollBar.ThumbKey] = theme.Track;
        menu.Resources["Back"] = theme.Background;
        menu.Resources["Line"] = theme.Border;
        menu.Resources["Hover"] = theme.Hover;
        menu.Resources["Text"] = theme.Text;
        menu.Resources["Subtle"] = theme.SubtleText;
        // The menu has a column on the right for arrows and the tick; its submenus have one on the left for ticks.
        menu.Resources["TickWidth"] = 0.0;
        menu.Resources["MarkWidth"] = 32.0;
        menu.Style = (Style)styles["Menu"];
        menu.Opened += (s, e) =>
        {
            ChooseSide(menu);
            var body = (FrameworkElement)VisualTreeHelper.GetChild(menu, 0);
            Unroll(body, body.PointToScreen(new Point()).Y < Forms.Cursor.Position.Y - 1);
        };

        menu.Closed += (s, e) =>
        {
            foreach (var item in menu.Items) (item as ThemedItem)?.CloseNow();
        };

        menu.Items.Add(DeviceMenu("常用设备", settings.IsFavourite, settings.SetFavourite));
        menu.Items.Add(DeviceMenu("隐藏的设备", settings.IsHidden, settings.SetHidden));
        menu.Items.Add(Line());
        var atLogin = Item("开机自动启动");
        atLogin.IsChecked = Settings.StartsAtLogin;
        atLogin.Click += (s, e) => Try(() => Settings.StartsAtLogin = !Settings.StartsAtLogin);
        menu.Items.Add(atLogin);
        var sound = Item("声音设置");
        sound.Click += (s, e) => Try(() => Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }));
        menu.Items.Add(sound);
        var aboutItem = Item("关于");
        aboutItem.Click += (s, e) => about();
        menu.Items.Add(aboutItem);
        var quit = Item("退出");
        quit.Click += (s, e) => exit();
        menu.Items.Add(quit);
        return menu;
    }

    /// <summary>
    /// Unrolls a menu from the edge it grows out of, as Windows 11 does. It is opaque from the start:
    /// fading it in would show the bright windows behind it for a moment, which looks like a flicker.
    /// </summary>
    static void Unroll(FrameworkElement menu, bool upwards)
    {
        if (!Motion.Enabled) return;
        // The clip is relative to the menu without its shadow margin, so it reaches out by that much.
        double width = menu.ActualWidth + 2 * Shadow, height = menu.ActualHeight;
        var full = new Rect(-Shadow, -Shadow, width, height + 2 * Shadow);
        var half = upwards ? new Rect(-Shadow, height / 2, width, height / 2 + Shadow) : new Rect(-Shadow, -Shadow, width, height / 2 + Shadow);
        var clip = new RectangleGeometry(full);
        var grow = new RectAnimationUsingKeyFrames();
        grow.KeyFrames.Add(new DiscreteRectKeyFrame(half, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        grow.KeyFrames.Add(new SplineRectKeyFrame(full, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Motion.Slow)), Motion.Settle));
        grow.Completed += (s, e) => { if (menu.Clip == clip) menu.Clip = null; };
        menu.Clip = clip;
        clip.BeginAnimation(RectangleGeometry.RectProperty, grow);
    }

    /// <summary>
    /// Opens the submenus to the right, or to the left where the screen ends. Their shadow is cut off
    /// at the side facing the menu, because it would cover the menu's edge and catch the mouse there.
    /// </summary>
    static void ChooseSide(ContextMenu menu)
    {
        var first = (ThemedItem)menu.Items[0];
        var right = first.PointToScreen(new Point(first.ActualWidth, 0));
        double scale = (right.X - first.PointToScreen(new Point()).X) / first.ActualWidth;
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)right.X, (int)right.Y)).WorkingArea;
        bool left = right.X + (Side + Gap + SubmenuWidth) * scale > screen.Right;
        menu.Resources["SubmenuMargin"] = left ? new Thickness(Shadow, Shadow, Gap, Shadow) : new Thickness(Gap, Shadow, Shadow, Shadow);
        foreach (var item in menu.Items) if (item is ThemedItem themed) themed.OpensLeft = left;
    }

    /// <summary>A submenu that ticks devices on or off, and stays open so that several can be ticked.</summary>
    MenuItem DeviceMenu(string title, Func<AudioDevice, bool> isOn, Action<AudioDevice, bool> set)
    {
        var menu = Item(title);
        var ticks = new List<Action>();
        foreach (var flow in new[] { Flow.Output, Flow.Input })
        {
            List<AudioDevice> devices;
            try { devices = audio.List(flow); }
            catch (Exception) { continue; }
            if (devices.Count == 0) continue;
            if (menu.Items.Count > 0) menu.Items.Add(Line());
            var heading = Item(flow == Flow.Output ? "输出" : "输入");
            heading.IsEnabled = false;
            TickOnLeft(heading);
            menu.Items.Add(heading);
            foreach (var device in devices)
            {
                var item = Item(device.Name);
                item.StaysOpenOnClick = true;
                TickOnLeft(item);
                ticks.Add(() => item.IsChecked = isOn(device));
                item.Click += (s, e) =>
                {
                    Try(() => set(device, !isOn(device)));
                    item.IsChecked = isOn(device);
                };
                menu.Items.Add(item);
            }
        }
        // Read when opened, because a tick in one submenu can clear one in the other.
        menu.SubmenuOpened += (s, e) => ticks.ForEach(read => read());
        menu.IsEnabled = menu.Items.Count > 0;
        return menu;
    }

    static void TickOnLeft(MenuItem item)
    {
        item.Resources["TickWidth"] = 32.0;
        item.Resources["MarkWidth"] = 0.0;
    }

    MenuItem Item(string text) => new ThemedItem
    {
        Header = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
        Style = (Style)styles["Item"],
    };

    Separator Line() => new Separator { Style = (Style)styles["Line"] };

    static void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { MessageBox.Show("操作没有成功：" + e.Message, "EmAudio"); }
    }

    // Sizes used by the styles below. Shadow is the transparent margin around a menu;
    // Side and Edge are its border and padding, beside and above the items.
    const double Shadow = 32, Side = 9, Edge = 5, Gap = 4, SubmenuWidth = 302;

    /// <summary>
    /// A menu item that places its submenu beside the menu, level with the item. It opens and closes the
    /// submenu's popup itself, because MenuItem closes one submenu before the next one is on screen.
    /// </summary>
    sealed class ThemedItem : MenuItem
    {
        // How long a submenu stays when the mouse leaves its item, in case another submenu takes its
        // place, and how long it stays under that one, until it has surely been drawn.
        const int Linger = 120, Overlap = 100;

        public bool OpensLeft;
        readonly DispatcherTimer closing = new DispatcherTimer();
        Popup popup;

        public ThemedItem() => closing.Tick += (s, e) => CloseNow();

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            popup = (Popup)GetTemplateChild("PART_Popup");
            popup.CustomPopupPlacementCallback = (popupSize, targetSize, offset) =>
            {
                double scale = targetSize.Width / ActualWidth; // the sizes are in pixels, not WPF units
                // The width is not taken from popupSize, which doesn't include the margin yet on the first opening.
                double x = OpensLeft ? -(Side + Gap + SubmenuWidth + Shadow) * scale : targetSize.Width + Side * scale;
                return new[] { new CustomPopupPlacement(new Point(x, -(Edge + Shadow) * scale), PopupPrimaryAxis.Vertical) };
            };
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property != IsSubmenuOpenProperty || popup == null) return;
            if (IsSubmenuOpen) OpenNow();
            else CloseAfter(Linger);
        }

        void OpenNow()
        {
            closing.Stop();
            bool replaces = false;
            foreach (var other in ((ItemsControl)Parent).Items)
            {
                if (other == this || !(other is ThemedItem item) || item.popup?.IsOpen != true) continue;
                item.CloseAfter(Overlap);
                replaces = true;
            }
            if (popup.IsOpen) return;
            popup.IsOpen = true;
            // One submenu taking the place of another just appears, so that only what differs seems to change.
            if (!replaces) Unroll((FrameworkElement)popup.Child, false);
        }

        void CloseAfter(int milliseconds)
        {
            closing.Stop();
            closing.Interval = TimeSpan.FromMilliseconds(milliseconds);
            closing.Start();
        }

        public void CloseNow()
        {
            closing.Stop();
            if (popup != null) popup.IsOpen = false;
        }
    }

    const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Shadow' TargetType='Border'>
    <Setter Property='CornerRadius' Value='8'/>
    <Setter Property='Background' Value='{DynamicResource Back}'/>
    <Setter Property='Effect'>
      <Setter.Value><DropShadowEffect BlurRadius='24' ShadowDepth='8' Direction='270' Opacity='0.28'/></Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Frame' TargetType='Border'>
    <Setter Property='CornerRadius' Value='8'/>
    <Setter Property='Background' Value='{DynamicResource Back}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='8,4'/>
  </Style>
  <Style x:Key='Menu' TargetType='ContextMenu'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Grid Margin='32' Width='138'>
            <Border Style='{StaticResource Shadow}'/>
            <Border Style='{StaticResource Frame}'><ItemsPresenter/></Border>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Line' TargetType='Separator'>
    <Setter Property='Margin' Value='0'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Margin='0,4' Background='{DynamicResource Line}'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Item' TargetType='MenuItem'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Grid>
            <Border x:Name='Row' Height='32' CornerRadius='4' Background='Transparent'>
              <Grid>
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width='Auto'/><ColumnDefinition/><ColumnDefinition Width='Auto'/>
                </Grid.ColumnDefinitions>
                <Grid Width='{DynamicResource TickWidth}' ClipToBounds='True'>
                  <Viewbox x:Name='Tick' Width='14' Height='14' Visibility='Collapsed'>
                    <Canvas Width='16' Height='16'><Path Data='CHECK' Fill='{DynamicResource Text}'/></Canvas>
                  </Viewbox>
                </Grid>
                <ContentPresenter Grid.Column='1' ContentSource='Header' VerticalAlignment='Center'/>
                <Grid Grid.Column='2' Width='{DynamicResource MarkWidth}' ClipToBounds='True'>
                  <Viewbox x:Name='Check' Width='14' Height='14' Visibility='Collapsed'>
                    <Canvas Width='16' Height='16'><Path Data='CHECK' Fill='{DynamicResource Text}'/></Canvas>
                  </Viewbox>
                  <Viewbox x:Name='Arrow' Width='11' Height='11' Visibility='Collapsed'>
                    <Canvas Width='16' Height='16'><Path Data='ARROW' Fill='{DynamicResource Text}'/></Canvas>
                  </Viewbox>
                </Grid>
              </Grid>
            </Border>
            <Popup x:Name='PART_Popup' AllowsTransparency='True' Focusable='False' Placement='Custom'>
              <Grid Margin='{DynamicResource SubmenuMargin}' Width='302'>
                <Border Style='{StaticResource Shadow}'/>
                <Border Style='{StaticResource Frame}'>
                  <ScrollViewer VerticalScrollBarVisibility='Auto' MaxHeight='640' Focusable='False'><ItemsPresenter/></ScrollViewer>
                </Border>
              </Grid>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='Check' Property='Visibility' Value='Visible'/><Setter TargetName='Tick' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='HasItems' Value='True'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='{DynamicResource Subtle}'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

    [StructLayout(LayoutKind.Sequential)]
    struct ScreenPoint { public int X, Y; }

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(ScreenPoint point);

    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr window, out int process);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);
}
