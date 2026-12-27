using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

/// <summary>The menus that lead to the Windows settings, such as that of a device: a single item that shows the device's page.</summary>
static class DeviceMenu
{
    /// <summary>The settings page of one particular device, for playback as well as recording.</summary>
    public static string PageOf(AudioDevice device) => "ms-settings:sound-properties?endpointId=" + device.Id;

    /// <summary>Opens the menu at the mouse, over the given window.</summary>
    public static ContextMenu Open(Window owner, Theme theme, Action openPage) => Open(owner, theme, UiLanguage.Text("属性设置", "Properties"), openPage);

    /// <summary>The same with another text, for what else has a page.</summary>
    public static ContextMenu Open(Window owner, Theme theme, string text, Action openPage)
    {
        var menu = SmallMenu.Create(owner, theme.Hover, theme.Border, new Thickness(0));
        menu.Items.Add(SmallMenu.Item(text, theme, 32, 3, 14, openPage));
        return OpenAtMouse(menu);
    }

    /// <summary>The menu of the calendar's tile, whose items give the address of their page to the given action.</summary>
    public static ContextMenu OpenForCalendar(Window owner, Theme theme, FontFamily font, Action<string> open)
    {
        var menu = SmallMenu.Create(owner, theme.Background, theme.Border, new Thickness(8), 8);
        menu.FontFamily = font;
        menu.Items.Add(SmallMenu.Item(QuickArt.Settings, UiLanguage.Text("调整日期和时间", "Adjust date and time"), theme, () => open("ms-settings:dateandtime")));
        menu.Items.Add(SmallMenu.Item(QuickArt.Settings, UiLanguage.Text("通知设置", "Notification settings"), theme, () => open("ms-settings:notifications")));
        return OpenAtMouse(menu);
    }

    static ContextMenu OpenAtMouse(ContextMenu menu)
    {
        menu.Placement = PlacementMode.MousePoint;
        menu.HorizontalOffset = menu.VerticalOffset = -SmallMenu.ShadowSpace;
        menu.IsOpen = true;
        return menu;
    }
}
