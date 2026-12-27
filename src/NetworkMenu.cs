using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;

/// <summary>The network icon's right-click menu, with the same items as that of Windows' own, and the last two of the other icon's menu.</summary>
static class NetworkMenu
{
    /// <summary>The page that Windows' own network menu opens for a speed test.</summary>
    public const string SpeedTest = "https://www.bing.com/search?q=internet+speed+test";
    public const string Diagnose = "ms-contact-support://smc-to-emerald/NetworkAndInternetTroubleshooter";
    public const string AllSettings = "ms-settings:network-status";

    /// <summary>Opens the menu over the icon, whose place is given if Windows says it. An item gives the address of its page to the given action.</summary>
    public static ContextMenu Open(Action<string> open, Action about, Action exit, System.Drawing.Rectangle? icon = null)
    {
        var theme = Theme.Read();
        var menu = SmallMenu.Create(null, theme.Background, theme.Border, new Thickness(8), 8);
        void Add(QuickArt art, string text, string address) => menu.Items.Add(SmallMenu.Item(art, text, theme, () => open(address)));
        Add(QuickArt.Diagnose, UiLanguage.Text("诊断网络问题", "Diagnose network problems"), Diagnose);
        Add(QuickArt.SpeedTest, UiLanguage.Text("执行速度测试", "Perform speed test"), SpeedTest);
        Add(QuickArt.Settings, UiLanguage.Text("网络和 Internet 设置", "Network and Internet settings"), AllSettings);
        menu.Items.Add(SmallMenu.Item(UiLanguage.Text("关于", "About"), theme, 32, 4, 8, about));
        menu.Items.Add(SmallMenu.Item(UiLanguage.Text("退出 EmA", "Exit EmA"), theme, 32, 4, 8, exit));
        menu.Opened += (s, e) =>
        {
            var body = (FrameworkElement)VisualTreeHelper.GetChild(menu, 0);
            TrayMenu.Unroll(body, body.PointToScreen(new Point()).Y < Forms.Cursor.Position.Y - 1);
        };
        TrayMenu.Show(menu, icon);
        return menu;
    }
}
