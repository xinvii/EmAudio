using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>The buttons of the quick settings. Those up to Advanced are there from the start, in this order, until the user moves or removes one.</summary>
enum Tile
{
    Wlan, Bluetooth, Hotspot, Airplane, Calendar, Display, Accessibility, NightLight, Captions, Sharing, Power, EnergySaver,
    Hdr, Colours, Advanced,
    // This one is there once the user adds it.
    Project,
    // The rest only open a page of the Windows settings, and also have to be added.
    DisplayPage, Sound, Notifications, Storage, Multitasking, Clipboard, RemoteDesktop, About, WindowsUpdate,
    Network, Ethernet, Vpn, Proxy, Printers, Mouse,
    Personalization, Taskbar, Apps, Startup, DateTime, Language, SignIn, Privacy, GameMode,
}

/// <summary>The menus in which the user finds the tiles to add.</summary>
enum TileGroup { Quick, System, Devices, Personal }

static class QuickTiles
{
    sealed class Info
    {
        public string Chinese, English, ShortChinese, ShortEnglish, Page;
        public QuickArt Icon;
        public TileGroup Group;
    }

    static readonly Dictionary<Tile, Info> infos = new Dictionary<Tile, Info>();

    static QuickTiles()
    {
        void Add(Tile tile, TileGroup group, string chinese, string english, QuickArt icon, string page, string shortChinese = null, string shortEnglish = null) =>
            infos.Add(tile, new Info { Group = group, Chinese = chinese, English = english, ShortChinese = shortChinese ?? chinese, ShortEnglish = shortEnglish ?? english, Icon = icon, Page = "ms-settings:" + page });

        Add(Tile.Wlan, TileGroup.Quick, "WLAN", "Wi-Fi", QuickArt.Wifi(4), "network-wifi");
        Add(Tile.Bluetooth, TileGroup.Quick, "蓝牙", "Bluetooth", QuickArt.Bluetooth, "bluetooth");
        Add(Tile.Hotspot, TileGroup.Quick, "移动热点", "Mobile hotspot", QuickArt.Hotspot, "network-mobilehotspot", shortEnglish: "Hotspot");
        Add(Tile.Airplane, TileGroup.Quick, "飞行模式", "Airplane mode", QuickArt.Airplane, "network-airplanemode", shortEnglish: "Airplane");
        Add(Tile.Calendar, TileGroup.Quick, "日历通知", "Calendar", QuickArt.Calendar, "dateandtime");
        Add(Tile.Display, TileGroup.Quick, "有线显示器", "Wired display", QuickArt.Cast, "display", shortChinese: "有线显示", shortEnglish: "Monitors");
        Add(Tile.Accessibility, TileGroup.Quick, "辅助功能", "Accessibility", QuickArt.Accessibility, "easeofaccess", shortEnglish: "Access");
        Add(Tile.NightLight, TileGroup.Quick, "夜间模式", "Night light", QuickArt.NightLight, "nightlight");
        Add(Tile.Captions, TileGroup.Quick, "实时字幕", "Live captions", QuickArt.Captions, "easeofaccess-closedcaptioning", shortEnglish: "Captions");
        Add(Tile.Sharing, TileGroup.Quick, "就近共享", "Nearby sharing", QuickArt.Share, "crossdevice", shortEnglish: "Sharing");
        Add(Tile.Power, TileGroup.Quick, "电源", "Power", QuickArt.Power, "powersleep");
        Add(Tile.EnergySaver, TileGroup.Quick, "节能模式", "Energy saver", QuickArt.EnergySaver, "powersleep", shortEnglish: "Energy");
        Add(Tile.Hdr, TileGroup.Quick, "HDR", "HDR", QuickArt.Hdr, "display");
        Add(Tile.Colours, TileGroup.Quick, "颜色", "Colors", QuickArt.ColourFilter, "colors");
        Add(Tile.Advanced, TileGroup.Quick, "高级", "Advanced", QuickArt.Advanced, "developers");
        Add(Tile.Project, TileGroup.Quick, "投影", "Project", QuickArt.Project, "display");

        Add(Tile.DisplayPage, TileGroup.System, "显示", "Display", QuickArt.Desktop, "display");
        Add(Tile.Sound, TileGroup.System, "声音", "Sound", QuickArt.Loudspeaker, "sound");
        Add(Tile.Notifications, TileGroup.System, "通知", "Notifications", QuickArt.Bell, "notifications", shortEnglish: "Alerts");
        Add(Tile.Storage, TileGroup.System, "存储", "Storage", QuickArt.Drive, "storagesense");
        Add(Tile.Multitasking, TileGroup.System, "多任务", "Multitasking", QuickArt.Windows, "multitasking", shortEnglish: "Multitask");
        Add(Tile.Clipboard, TileGroup.System, "剪贴板", "Clipboard", QuickArt.Clipboard, "clipboard");
        Add(Tile.RemoteDesktop, TileGroup.System, "远程桌面", "Remote desktop", QuickArt.Remote, "remotedesktop", shortEnglish: "Remote");
        Add(Tile.About, TileGroup.System, "系统信息", "About this PC", QuickArt.Info, "about", shortEnglish: "About");
        Add(Tile.WindowsUpdate, TileGroup.System, "Windows 更新", "Windows Update", QuickArt.Update, "windowsupdate", shortChinese: "系统更新", shortEnglish: "Update");

        Add(Tile.Network, TileGroup.Devices, "网络", "Network", QuickArt.Globe, "network-status");
        Add(Tile.Ethernet, TileGroup.Devices, "以太网", "Ethernet", QuickArt.Wired, "network-ethernet");
        Add(Tile.Vpn, TileGroup.Devices, "VPN", "VPN", QuickArt.Vpn, "network-vpn");
        Add(Tile.Proxy, TileGroup.Devices, "代理", "Proxy", QuickArt.Server, "network-proxy");
        Add(Tile.Printers, TileGroup.Devices, "打印机", "Printers", QuickArt.Printer, "printers");
        Add(Tile.Mouse, TileGroup.Devices, "鼠标", "Mouse", QuickArt.Mouse, "mousetouchpad");

        Add(Tile.Personalization, TileGroup.Personal, "个性化", "Personalization", QuickArt.Brush, "personalization", shortEnglish: "Themes");
        Add(Tile.Taskbar, TileGroup.Personal, "任务栏", "Taskbar", QuickArt.Taskbar, "taskbar");
        Add(Tile.Apps, TileGroup.Personal, "应用", "Apps", QuickArt.Apps, "appsfeatures");
        Add(Tile.Startup, TileGroup.Personal, "启动应用", "Startup apps", QuickArt.Rocket, "startupapps", shortEnglish: "Startup");
        Add(Tile.DateTime, TileGroup.Personal, "日期和时间", "Date and time", QuickArt.Clock, "dateandtime", shortChinese: "日期时间", shortEnglish: "Clock");
        Add(Tile.Language, TileGroup.Personal, "语言和区域", "Language", QuickArt.Language, "regionlanguage", shortChinese: "语言区域");
        Add(Tile.SignIn, TileGroup.Personal, "登录选项", "Sign-in options", QuickArt.Key, "signinoptions", shortEnglish: "Sign-in");
        Add(Tile.Privacy, TileGroup.Personal, "隐私", "Privacy", QuickArt.Shield, "privacy");
        Add(Tile.GameMode, TileGroup.Personal, "游戏模式", "Game mode", QuickArt.Games, "gaming-gamemode", shortEnglish: "Gaming");
    }

    static IEnumerable<Tile> Defaults => Of(TileGroup.Quick).Where(tile => tile != Tile.Project);

    public static IEnumerable<Tile> Of(TileGroup group) => infos.Where(info => info.Value.Group == group).Select(info => info.Key);

    /// <summary>
    /// Reads the saved tiles in their order. Those that are there from the start but are missing, such as those of a newer
    /// version, go where they are by default, unless the user removed them.
    /// </summary>
    public static List<Tile> Parse(string saved, string removed = null)
    {
        var order = Read(saved);
        var gone = Read(removed);
        // Up to version 0.23 there was no calendar, and this tile was there from the start in its place.
        int project = order.IndexOf(Tile.Project);
        if (project >= 0 && !order.Contains(Tile.Calendar) && !gone.Contains(Tile.Calendar)) order[project] = Tile.Calendar;
        foreach (var tile in Defaults)
            if (!order.Contains(tile) && !gone.Contains(tile)) order.Insert(Math.Min((int)tile, order.Count), tile);
        if (order.Count == 0) order.Add(Tile.Wlan);
        return order;
    }

    static List<Tile> Read(string saved) => (saved ?? "").Split(',')
        .Where(name => Enum.IsDefined(typeof(Tile), name))
        .Select(name => (Tile)Enum.Parse(typeof(Tile), name))
        .Distinct().ToList();

    public static string Format(IEnumerable<Tile> order) => string.Join(",", order);

    /// <summary>What to save as removed, for the given tiles that are there.</summary>
    public static string Removed(IEnumerable<Tile> order) => Format(Defaults.Except(order));

    /// <summary>Whether a click on the tile opens a list, or the calendar, instead of switching something.</summary>
    public static bool HasList(Tile tile)
    {
        switch (tile)
        {
            case Tile.Wlan:
            case Tile.Bluetooth:
            case Tile.Calendar:
            case Tile.Display:
            case Tile.Project:
            case Tile.Accessibility:
            case Tile.Colours:
            case Tile.Advanced:
            case Tile.Power: return true;
            default: return false;
        }
    }

    /// <summary>Whether the tile stands for a page of the Windows settings and nothing else.</summary>
    public static bool IsPage(Tile tile) => infos[tile].Group != TileGroup.Quick;

    /// <summary>Whether a click on the tile leads out of the panel, to a window of Windows.</summary>
    public static bool LeadsAway(Tile tile) => tile == Tile.Captions || tile == Tile.Sharing || tile == Tile.EnergySaver || IsPage(tile);

    public static string NameOf(Tile tile) => UiLanguage.Text(infos[tile].Chinese, infos[tile].English);

    /// <summary>A name of at most four characters in Chinese and one word in English, for where the whole one has no room.</summary>
    public static string ShortNameOf(Tile tile) => UiLanguage.Text(infos[tile].ShortChinese, infos[tile].ShortEnglish);

    public static QuickArt IconOf(Tile tile) => infos[tile].Icon;

    /// <summary>The page of the Windows settings about what the tile does.</summary>
    public static string PageOf(Tile tile) => infos[tile].Page;

    public static string NameOf(TileGroup group)
    {
        switch (group)
        {
            case TileGroup.Quick: return UiLanguage.Text("快速开关", "Quick switches");
            case TileGroup.System: return UiLanguage.Text("系统", "System");
            case TileGroup.Devices: return UiLanguage.Text("网络和设备", "Network and devices");
            default: return UiLanguage.Text("个性化和应用", "Personalization and apps");
        }
    }
}
