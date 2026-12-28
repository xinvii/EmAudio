using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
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

/// <summary>What the menus with ticks and submenus have in common: the looks, and how they open and close.</summary>
abstract class StyledMenu
{
    readonly ResourceDictionary styles = (ResourceDictionary)XamlReader.Parse(Styles.Replace("CHECK", Icons.Check.ToString(CultureInfo.InvariantCulture)).Replace("ARROW", Icons.ChevronRight.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Opens a menu of an icon next to the clock, over the icon, so that it closes again as other menus do. Without the icon's place, the mouse is taken for it.</summary>
    internal static void Show(ContextMenu menu, System.Drawing.Rectangle? icon)
    {
        PlaceOver(menu, icon ?? new System.Drawing.Rectangle(Forms.Cursor.Position, new System.Drawing.Size(1, 1)));
        menu.IsOpen = true;
        // Without the foreground, the keyboard and a click elsewhere would not reach the menu.
        if (PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
        CloseOnOutsideClick(menu);
    }

    /// <summary>Has the menu open in the middle above the icon, or as near to that as the screen's sides allow. Where the taskbar is at the top, it opens below, and beside the icon where the taskbar is at the left or right.</summary>
    static void PlaceOver(ContextMenu menu, System.Drawing.Rectangle icon)
    {
        const double Away = 12; // from the taskbar and the screen's sides, as the panels
        double scale = VisualTreeHelper.GetDpi(menu).DpiScaleX;
        var screen = Forms.Screen.FromRectangle(icon);
        double left = screen.WorkingArea.Left / scale, right = screen.WorkingArea.Right / scale;
        double top = screen.WorkingArea.Top / scale, bottom = screen.WorkingArea.Bottom / scale;
        var everything = new Size(double.PositiveInfinity, double.PositiveInfinity);
        menu.Measure(everything);
        double width = menu.DesiredSize.Width - 2 * Shadow, height = menu.DesiredSize.Height - 2 * Shadow;
        double x, y;
        var edge = TaskbarEdge.Find();
        if (edge == Edge.Left || edge == Edge.Right)
        {
            x = edge == Edge.Left ? Math.Max(icon.Right / scale, left) + Away : Math.Min(icon.Left / scale, right) - Away - width;
            y = (icon.Top + icon.Bottom) / 2.0 / scale - height / 2;
            y = Math.Max(top + Away, Math.Min(y, bottom - Away - height));
        }
        else
        {
            x = (icon.Left + icon.Right) / 2.0 / scale - width / 2;
            bool above = icon.Top + icon.Bottom > screen.Bounds.Top + screen.Bounds.Bottom;
            y = above ? Math.Min(icon.Top / scale, bottom) - Away - height : Math.Max(icon.Bottom / scale, top) + Away;
        }
        x = Math.Max(left + Away, Math.Min(x, right - Away - width));

        // WPF keeps a menu off the taskbar and on the screen along with its shadow, and turns it to the other side of its point where
        // it has no room. So the shadow ends there, on the right and below a pixel before, as rounding could make the menu larger.
        double pixel = 1 / scale;
        double Room(double space) => Math.Max(0, Math.Min(Shadow, space));
        var margin = new Thickness(Room(x - left), Room(y - top), Room(right - pixel - x - width), Room(bottom - pixel - y - height));
        ((FrameworkElement)VisualTreeHelper.GetChild(menu, 0)).Margin = margin;
        menu.InvalidateMeasure();
        menu.Measure(everything);
        menu.Placement = PlacementMode.AbsolutePoint;
        menu.HorizontalOffset = x - margin.Left;
        menu.VerticalOffset = y - margin.Top;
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

    /// <summary>A menu without items, in the given colours.</summary>
    protected ContextMenu Create(Theme theme)
    {
        var menu = new ContextMenu { FontFamily = Theme.SmallFont, FontSize = Theme.SmallFontSize, UseLayoutRounding = true };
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
        menu.Resources["MenuPadding"] = new Thickness(8);
        menu.Resources["ItemPadding"] = new Thickness(RowPadding, 0, RowPadding, 0);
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
        return menu;
    }

    /// <summary>
    /// Unrolls a menu from the edge it grows out of, as Windows 11 does. It is opaque from the start:
    /// fading it in would show the bright windows behind it for a moment, which looks like a flicker.
    /// </summary>
    internal static void Unroll(FrameworkElement menu, bool upwards)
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
        double widest = menu.Items.OfType<ThemedItem>().Max(item => item.PopupWidth);
        bool left = right.X + (Side + Gap + widest) * scale > screen.Right;
        menu.Resources["SubmenuMargin"] = left ? new Thickness(Shadow, Shadow, Gap, Shadow) : new Thickness(Gap, Shadow, Shadow, Shadow);
        foreach (var item in menu.Items) if (item is ThemedItem themed) themed.OpensLeft = left;
    }

    /// <summary>Makes a submenu with 8 around its items as wide as they need.</summary>
    protected static void FitWidth(MenuItem menu, double least = 122, FontFamily font = null)
    {
        // As wide as the longest text needs, with the ticks to its left, which have no padding around them. On a scaled screen the borders and
        // columns are rounded to whole pixels, which can take up to 2 from the text.
        const double Rounding = 2;
        double row = 0;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            var sample = new TextBlock { Text = ((TextBlock)item.Header).Text, FontFamily = font ?? Theme.SmallFont, FontSize = Theme.SmallFontSize };
            sample.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double beside = item.Resources.Contains("TickWidth") ? TickWidth : 2 * RowPadding;
            row = Math.Max(row, beside + sample.DesiredSize.Width);
        }
        ((ThemedItem)menu).PopupWidth = Math.Max(least, Math.Min(Widest, Math.Ceiling(2 * Side + row))) + Rounding;
    }

    protected static void TickOnLeft(MenuItem item)
    {
        item.Resources["TickWidth"] = TickWidth;
        item.Resources["MarkWidth"] = 0.0;
        item.Resources["ItemPadding"] = new Thickness(0);
    }

    /// <summary>An item with a tick that a click turns on or off.</summary>
    protected MenuItem Switch(string text, Func<bool> isOn, Action<bool> set)
    {
        var item = Item(text);
        item.IsChecked = isOn();
        item.Click += (s, e) =>
        {
            Try(() => set(!isOn()));
            item.IsChecked = isOn();
        };
        return item;
    }

    /// <summary>An item of the menu or a submenu. A click leaves the menu open, unless the item says otherwise; a click elsewhere closes it.</summary>
    protected MenuItem Item(string text) => new ThemedItem
    {
        StaysOpenOnClick = true,
        Header = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
        Style = (Style)styles["Item"],
    };

    protected Separator Line() => new Separator { Style = (Style)styles["Line"] };

    protected static void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { MessageBox.Show(UiLanguage.Text("操作没有成功：", "That didn't work: ") + e.Message, "EmAudio"); }
    }

    // Sizes used by the styles below. Shadow is the transparent margin around a menu;
    // Side is its border and padding around the items; RowPadding is inside each item without a tick on the left. A name longer than Widest leaves room for is cut off.
    const double Shadow = 32, Side = 9, RowPadding = 6, Gap = 4, Widest = 360, TickWidth = 32;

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
        /// <summary>The width of the submenu, without its shadow.</summary>
        public double PopupWidth
        {
            get => popupWidth;
            set
            {
                popupWidth = value;
                if (popup != null) ((FrameworkElement)popup.Child).Width = value;
            }
        }
        readonly DispatcherTimer closing = new DispatcherTimer();
        double popupWidth;
        Popup popup;

        public ThemedItem() => closing.Tick += (s, e) => CloseNow();

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            popup = (Popup)GetTemplateChild("PART_Popup");
            ((FrameworkElement)popup.Child).Width = PopupWidth;
            popup.CustomPopupPlacementCallback = (popupSize, targetSize, offset) =>
            {
                double scale = targetSize.Width / ActualWidth; // the sizes are in pixels, not WPF units
                // The width is not taken from popupSize, which doesn't include the margin yet on the first opening.
                double x = OpensLeft ? -(Side + Gap + PopupWidth + Shadow) * scale : targetSize.Width + Side * scale;
                return new[] { new CustomPopupPlacement(new Point(x, -(Side + Shadow) * scale), PopupPrimaryAxis.Vertical) };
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
    <Setter Property='Padding' Value='{DynamicResource MenuPadding}'/>
  </Style>
  <Style x:Key='Menu' TargetType='ContextMenu'>
    <Setter Property='Foreground' Value='{DynamicResource Text}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Grid Margin='32' MinWidth='146'>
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
            <Border x:Name='Row' Height='32' CornerRadius='4' Padding='{DynamicResource ItemPadding}' Background='Transparent'>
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
                  <Viewbox x:Name='Check' Width='16' Height='16' Visibility='Collapsed'>
                    <Canvas Width='16' Height='16'><Path Data='CHECK' Fill='{DynamicResource Text}'/></Canvas>
                  </Viewbox>
                  <Viewbox x:Name='Arrow' Width='11' Height='11' HorizontalAlignment='Right' Margin='0,0,10.5,0' Visibility='Collapsed'>
                    <Canvas Width='16' Height='16'><Path Data='ARROW' Fill='{DynamicResource Text}'/></Canvas>
                  </Viewbox>
                </Grid>
              </Grid>
            </Border>
            <Popup x:Name='PART_Popup' AllowsTransparency='True' Focusable='False' Placement='Custom'>
              <Grid Margin='{DynamicResource SubmenuMargin}'>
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
