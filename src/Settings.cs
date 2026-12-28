using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

/// <summary>The user's choices, and the favourite and hidden devices, kept by name so they survive a change of USB port.</summary>
sealed class Settings
{
    const string RunKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "EmAudio";
    /// <summary>What the program was called before version 0.6.</summary>
    const string OldName = "QuickAudio";

    readonly string path;
    readonly HashSet<string> favourites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The language the user chose, or null to follow Windows.</summary>
    public string Language { get; private set; }

    /// <summary>Whether the panel has a tab for the monitor's brightness.</summary>
    public bool ShowsBrightness { get; private set; }

    /// <summary>Whether the tray icon is green instead of white.</summary>
    public bool ColouredIcon { get; private set; }

    /// <summary>Whether the tray icon shows how loud the output device is at this moment.</summary>
    public bool LiveIcon { get; private set; }

    /// <summary>Whether the tray icon looks like Windows' own sound icon. It is then neither green nor live.</summary>
    public bool SystemSoundIcon { get; private set; }

    /// <summary>Whether there is a second tray icon for the network, which opens the quick settings.</summary>
    public bool ShowsNetwork { get; private set; } = true;

    /// <summary>Whether clicks on Windows' own network and sound icons, and Win+A, open this program's panels.</summary>
    public bool TakesOver { get; private set; }

    /// <summary>Whether this program's own icons are hidden while it takes over Windows' own.</summary>
    public bool HidesOwnIcons { get; private set; }

    /// <summary>Whether the live tray icon can only fill as far as the system volume, or else as far as the programs' own sound goes.</summary>
    public bool LiveIconFollowsVolume { get; private set; } = true;

    /// <summary>Whether the panel shows how loud each device is at this moment.</summary>
    public bool ShowsActivity { get; private set; }

    /// <summary>Whether the panel has a card with what is played, while something is.</summary>
    public bool ShowsMedia { get; private set; } = true;

    /// <summary>Whether light or dark was last chosen for Windows and for programs separately, see WindowsColours.</summary>
    public bool HasOwnColours { get; private set; }

    /// <summary>What was last chosen separately: whether Windows and the programs are light. Null before the first time.</summary>
    public (bool Windows, bool Apps)? OwnColours { get; private set; }

    /// <summary>Whether the notifications and the calendar show above the quick settings.</summary>
    public bool CalendarOpen { get; private set; }

    /// <summary>Whether the calendar above the quick settings shows today's date only.</summary>
    public bool CalendarFolded { get; private set; }

    /// <summary>How long the timer to work without being disturbed runs.</summary>
    public int FocusMinutes { get; private set; } = 30;

    /// <summary>The order of the panel's tabs, see Tabs.</summary>
    public string TabOrder { get; private set; }

    /// <summary>The order of the quick settings, see QuickTiles.</summary>
    public string TileOrder { get; private set; }

    /// <summary>The quick settings that the user removed, of those that are there from the start.</summary>
    public string RemovedTiles { get; private set; }

    /// <summary>How many of the first quick settings are the favourite ones, or null for those of the first row.</summary>
    public int? FavouriteTiles { get; private set; }

    /// <summary>How many quick settings there are in a row, 4 or 5.</summary>
    public int TilesPerRow { get; private set; } = 5;

    /// <summary>Whether the quick settings show the favourite ones only.</summary>
    public bool TilesFolded { get; private set; }

    public static string DefaultPath => PathFor("EmAudio");

    static string PathFor(string program) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), program, "settings.txt");

    /// <summary>Takes over the devices and the login entry chosen under the program's old name.</summary>
    public static void TakeOverOldName()
    {
        string old = PathFor(OldName);
        if (File.Exists(old) && !File.Exists(DefaultPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DefaultPath));
            File.Copy(old, DefaultPath);
        }
        if (Registry.GetValue(RunKey, OldName, null) is string)
        {
            StartsAtLogin = true;
            RemoveLoginEntry(OldName);
        }
    }

    public Settings(string path)
    {
        this.path = path;
        if (!File.Exists(path))
        {
            favourites.Add("HD600 (Realtek USB Audio)");
            favourites.Add("P32U (NVIDIA High Definition Audio)");
            return;
        }
        // One device per line: "favourite<tab>name" or "hidden<tab>name". And "language<tab>zh" or "en",
        // "brightness<tab>on", "icon<tab>coloured", "liveicon<tab>on", "soundicon<tab>on", "network<tab>off", "takeover<tab>on", "ownicons<tab>hidden", "iconrange<tab>app", "activity<tab>on", "media<tab>off", "colourmode<tab>own", "owncolours<tab>dark,light", "tabs<tab>Output,Input,…",
        // "tiles<tab>Wlan,Bluetooth,…", "tilesremoved<tab>Power,…", "tilesfavourite<tab>5", "tilesperrow<tab>4", "tilesfolded<tab>on", "calendar<tab>folded" and "focus<tab>30" if chosen.
        foreach (var parts in File.ReadAllLines(path).Select(line => line.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2))
        {
            if (parts[0] == "favourite") favourites.Add(parts[1]);
            else if (parts[0] == "hidden") hidden.Add(parts[1]);
            else if (parts[0] == "language" && (parts[1] == UiLanguage.Chinese || parts[1] == UiLanguage.English)) Language = parts[1];
            else if (parts[0] == "brightness") ShowsBrightness = parts[1] == "on";
            else if (parts[0] == "icon") ColouredIcon = parts[1] == "coloured";
            else if (parts[0] == "liveicon") LiveIcon = parts[1] == "on";
            else if (parts[0] == "soundicon") SystemSoundIcon = parts[1] == "on";
            else if (parts[0] == "network") ShowsNetwork = parts[1] != "off";
            else if (parts[0] == "takeover") TakesOver = parts[1] == "on";
            else if (parts[0] == "ownicons") HidesOwnIcons = parts[1] == "hidden";
            else if (parts[0] == "iconrange") LiveIconFollowsVolume = parts[1] != "app";
            else if (parts[0] == "activity") ShowsActivity = parts[1] == "on";
            else if (parts[0] == "media") ShowsMedia = parts[1] != "off";
            else if (parts[0] == "colourmode") HasOwnColours = parts[1] == "own";
            else if (parts[0] == "owncolours" && parts[1].Split(',') is string[] pair && pair.Length == 2) OwnColours = (pair[0] == "light", pair[1] == "light");
            else if (parts[0] == "tabs") TabOrder = parts[1];
            else if (parts[0] == "tiles") TileOrder = parts[1];
            else if (parts[0] == "tilesremoved") RemovedTiles = parts[1];
            else if (parts[0] == "tilesfavourite") FavouriteTiles = int.TryParse(parts[1], out int count) ? count : (int?)null;
            else if (parts[0] == "tilesperrow") TilesPerRow = parts[1] == "4" ? 4 : 5;
            else if (parts[0] == "tilesfolded") TilesFolded = parts[1] == "on";
            else if (parts[0] == "calendaropen") CalendarOpen = parts[1] == "on";
            else if (parts[0] == "calendar") CalendarFolded = parts[1] == "folded";
            else if (parts[0] == "focus") FocusMinutes = int.TryParse(parts[1], out int minutes) ? Math.Max(5, Math.Min(240, minutes)) : 30;
        }
    }

    public bool IsFavourite(AudioDevice device) => favourites.Contains(device.Name);
    public bool IsHidden(AudioDevice device) => hidden.Contains(device.Name);

    public void SetFavourite(AudioDevice device, bool on) => Change(device.Name, favourites, hidden, on);
    public void SetHidden(AudioDevice device, bool on) => Change(device.Name, hidden, favourites, on);

    // A device can't be both a favourite and hidden, so choosing one clears the other.
    void Change(string name, HashSet<string> set, HashSet<string> opposite, bool on)
    {
        if (on) { set.Add(name); opposite.Remove(name); }
        else set.Remove(name);
        Save();
    }

    public void SetLanguage(string language)
    {
        Language = language;
        Save();
    }

    public void SetShowsBrightness(bool on)
    {
        ShowsBrightness = on;
        Save();
    }

    public void SetColouredIcon(bool on)
    {
        ColouredIcon = on;
        if (on) SystemSoundIcon = false;
        Save();
    }

    public void SetLiveIcon(bool on)
    {
        LiveIcon = on;
        if (on) SystemSoundIcon = false;
        Save();
    }

    public void SetSystemSoundIcon(bool on)
    {
        SystemSoundIcon = on;
        if (on) ColouredIcon = LiveIcon = false;
        Save();
    }

    public void SetShowsNetwork(bool on)
    {
        ShowsNetwork = on;
        Save();
    }

    public void SetTakesOver(bool on)
    {
        TakesOver = on;
        Save();
    }

    public void SetHidesOwnIcons(bool on)
    {
        HidesOwnIcons = on;
        Save();
    }

    public void SetLiveIconFollowsVolume(bool on)
    {
        LiveIconFollowsVolume = on;
        Save();
    }

    public void SetShowsActivity(bool on)
    {
        ShowsActivity = on;
        Save();
    }

    public void SetShowsMedia(bool on)
    {
        ShowsMedia = on;
        Save();
    }

    public void SetOwnColours(bool has, (bool Windows, bool Apps) colours)
    {
        HasOwnColours = has;
        OwnColours = colours;
        Save();
    }

    public void SetTabOrder(string order)
    {
        TabOrder = order;
        Save();
    }

    public void SetTiles(string order, string removed, int favourites)
    {
        TileOrder = order;
        RemovedTiles = removed == "" ? null : removed;
        FavouriteTiles = favourites;
        Save();
    }

    public void SetTilesPerRow(int count)
    {
        TilesPerRow = count;
        Save();
    }

    public void SetTilesFolded(bool on)
    {
        TilesFolded = on;
        Save();
    }

    public void SetCalendarOpen(bool on)
    {
        CalendarOpen = on;
        Save();
    }

    public void SetCalendarFolded(bool on)
    {
        CalendarFolded = on;
        Save();
    }

    public void SetFocusMinutes(int minutes)
    {
        FocusMinutes = minutes;
        Save();
    }

    void Save()
    {
        lock (favourites) Write(); // the colours are saved from a background thread
    }

    void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // Write beside the file and swap, so a crash can't leave half a file.
        string temporary = path + ".tmp";
        var lines = favourites.Select(n => "favourite\t" + n).Concat(hidden.Select(n => "hidden\t" + n));
        if (Language != null) lines = lines.Append("language\t" + Language);
        if (ShowsBrightness) lines = lines.Append("brightness\ton");
        if (ColouredIcon) lines = lines.Append("icon\tcoloured");
        if (LiveIcon) lines = lines.Append("liveicon\ton");
        if (SystemSoundIcon) lines = lines.Append("soundicon\ton");
        if (!ShowsNetwork) lines = lines.Append("network\toff");
        if (TakesOver) lines = lines.Append("takeover\ton");
        if (HidesOwnIcons) lines = lines.Append("ownicons\thidden");
        if (!LiveIconFollowsVolume) lines = lines.Append("iconrange\tapp");
        if (ShowsActivity) lines = lines.Append("activity\ton");
        if (!ShowsMedia) lines = lines.Append("media\toff");
        if (HasOwnColours) lines = lines.Append("colourmode\town");
        if (OwnColours is var (windows, apps)) lines = lines.Append("owncolours\t" + (windows ? "light" : "dark") + "," + (apps ? "light" : "dark"));
        if (TabOrder != null) lines = lines.Append("tabs\t" + TabOrder);
        if (TileOrder != null) lines = lines.Append("tiles\t" + TileOrder);
        if (RemovedTiles != null) lines = lines.Append("tilesremoved\t" + RemovedTiles);
        if (FavouriteTiles != null) lines = lines.Append("tilesfavourite\t" + FavouriteTiles);
        if (TilesPerRow != 5) lines = lines.Append("tilesperrow\t" + TilesPerRow);
        if (TilesFolded) lines = lines.Append("tilesfolded\ton");
        if (CalendarOpen) lines = lines.Append("calendaropen\ton");
        if (CalendarFolded) lines = lines.Append("calendar\tfolded");
        if (FocusMinutes != 30) lines = lines.Append("focus\t" + FocusMinutes);
        File.WriteAllLines(temporary, lines);
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }

    static string RunCommand => "\"" + Assembly.GetEntryAssembly().Location + "\"";

    public static bool StartsAtLogin
    {
        get => Registry.GetValue(RunKey, RunName, null) is string;
        set
        {
            if (value) Registry.SetValue(RunKey, RunName, RunCommand);
            else RemoveLoginEntry(RunName);
        }
    }

    static void RemoveLoginEntry(string name)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) key?.DeleteValue(name, false);
    }

    /// <summary>Points the login entry at this copy of the program, in case the file was moved.</summary>
    public static void RefreshLoginEntry()
    {
        if (StartsAtLogin) StartsAtLogin = true;
    }
}
