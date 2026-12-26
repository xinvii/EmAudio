using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

/// <summary>The user's favourite and hidden devices, kept by name so they survive a change of USB port.</summary>
sealed class Settings
{
    const string RunKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "EmAudio";
    /// <summary>What the program was called before version 0.6.</summary>
    const string OldName = "QuickAudio";

    readonly string path;
    readonly HashSet<string> favourites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
        // One device per line: "favourite<tab>name" or "hidden<tab>name".
        foreach (var parts in File.ReadAllLines(path).Select(line => line.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2))
        {
            if (parts[0] == "favourite") favourites.Add(parts[1]);
            else if (parts[0] == "hidden") hidden.Add(parts[1]);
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

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // Write beside the file and swap, so a crash can't leave half a file.
        string temporary = path + ".tmp";
        File.WriteAllLines(temporary, favourites.Select(n => "favourite\t" + n).Concat(hidden.Select(n => "hidden\t" + n)));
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
