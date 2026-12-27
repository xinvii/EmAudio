using System.Collections.Generic;
using Microsoft.Win32;

/// <summary>Light or dark for Windows and for programs, and transparency, as on Windows' settings page about colours.</summary>
static class WindowsColours
{
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string ForWindows = "SystemUsesLightTheme", ForApps = "AppsUseLightTheme", Transparency = "EnableTransparency";
    /// <summary>The order of the choices in a row about light and dark, and of those in the row above, which has "custom" before them.</summary>
    const int Light = 0, Custom = 0;

    static bool Read(string name, bool standard) => Registry.GetValue(Key, name, null) is int value ? value != 0 : standard;

    /// <summary>
    /// Whether the two are set separately. While both are the same, this can't be seen from them, so the program remembers
    /// it, along with the two. When those are others by now, they were changed somewhere else.
    /// </summary>
    static bool IsOwn(Settings settings, bool windows, bool apps) => windows != apps || settings.HasOwnColours && settings.OwnColours == (windows, apps);

    public static List<QuickRow> List(Settings settings)
    {
        bool windows = Read(ForWindows, true), apps = Read(ForApps, true);
        bool custom = IsOwn(settings, windows, apps);
        string mode = UiLanguage.Text("颜色模式", "Mode"), effects = UiLanguage.Text("效果", "Effects");
        string light = UiLanguage.Text("浅色", "Light"), dark = UiLanguage.Text("深色", "Dark");
        QuickRow Pair(string id, string name, bool isLight) => new QuickRow { Group = mode, Id = id, Name = name, Action = RowAction.Pick, Options = new[] { light, dark }, Picked = isLight ? 0 : 1 };
        var rows = new List<QuickRow>
        {
            new QuickRow
            {
                Group = mode, Id = "mode", Icon = QuickArt.Brush, Name = UiLanguage.Text("选择模式", "Choose"), Action = RowAction.Pick,
                Options = new[] { UiLanguage.Text("自定义", "Custom"), light, dark }, Picked = custom ? Custom : windows ? 1 : 2,
            },
        };
        if (custom)
        {
            rows.Add(Pair("windows", UiLanguage.Text("默认系统模式", "Windows mode"), windows));
            rows.Add(Pair("apps", UiLanguage.Text("默认应用模式", "App mode"), apps));
        }
        rows.Add(new QuickRow { Group = effects, Id = "transparency", Icon = QuickArt.Transparency, Name = UiLanguage.Text("透明效果", "Transparency"), Action = RowAction.Switch, On = Read(Transparency, true) });
        return rows;
    }

    /// <summary>Does what was chosen in a row of the list.</summary>
    public static void Set(QuickRow row, Settings settings)
    {
        bool windows = Read(ForWindows, true), apps = Read(ForApps, true);
        switch (row.Id)
        {
            case "mode":
                var own = IsOwn(settings, windows, apps) ? (windows, apps) : settings.OwnColours ?? (windows, apps);
                settings.SetOwnColours(row.Picked == Custom, own); // also when leaving it, to come back to the same two
                Write(ForWindows, row.Picked == Custom ? own.Item1 : row.Picked == 1);
                Write(ForApps, row.Picked == Custom ? own.Item2 : row.Picked == 1);
                break;
            case "windows":
            case "apps":
                bool light = row.Picked == Light;
                settings.SetOwnColours(true, row.Id == "windows" ? (light, apps) : (windows, light));
                Write(row.Id == "windows" ? ForWindows : ForApps, light);
                break;
            case "transparency":
                Write(Transparency, row.On);
                break;
        }
        // The text by which Windows itself announces new colours. It isn't documented.
        SettingChange.Tell("ImmersiveColorSet");
    }

    static void Write(string name, bool on) => Registry.SetValue(Key, name, on ? 1 : 0, RegistryValueKind.DWord);
}
