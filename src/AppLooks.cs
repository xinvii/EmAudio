using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Media;

/// <summary>The names and icons of programs by the ID that Windows knows them by. For one background thread at a time.</summary>
sealed class AppLooks
{
    readonly Dictionary<string, (string Name, ImageSource Icon)> apps = new Dictionary<string, (string, ImageSource)>();

    /// <param name="given">The name that Windows says already, or null.</param>
    public (string Name, ImageSource Icon) Of(string id, string given = null)
    {
        if (apps.TryGetValue(id, out var app)) return app;
        string name = given;
        ImageSource icon = null;
        // Windows' shell only surely answers threads of this kind.
        var thread = new Thread(() =>
        {
            if (name == null) Try(() => name = AppNames.OfApp(id));
            Try(() => icon = AppIcons.OfApp(id));
            if (name == null || icon == null) Try(() =>
            {
                string path = ProgramOf(id);
                if (path == null) return;
                if (name == null) name = AppNames.OfFile(path);
                if (icon == null) icon = AppIcons.FromFile(path, 0);
            });
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(3))) return (given ?? ShortName(id), null); // it is tried again next time
        return apps[id] = (name ?? ShortName(id), icon);
    }

    static void Try(Action action)
    {
        try { action(); }
        catch (Exception) { }
    }

    /// <summary>The file of the running program that an ID such as "Spotify.exe" or "Chrome.UserData.Profile1" stands for, or null.</summary>
    static string ProgramOf(string id)
    {
        foreach (string name in new[] { WithoutExe(id), ShortName(id) }.Distinct())
        {
            var found = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in found)
                    if (ProcessPath.Read((uint)process.Id) is string path) return path;
            }
            finally { foreach (var process in found) process.Dispose(); }
        }
        return null;
    }

    static string WithoutExe(string id) => id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? id.Substring(0, id.Length - 4) : id;

    /// <summary>The part of an ID that says most: "Spotify" of "Spotify.exe", "ZuneMusic" of "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic".</summary>
    internal static string ShortName(string id)
    {
        int package = id.IndexOf('_');
        if (id.Contains("!") && package > 0) return id.Substring(0, package).Split('.').Last();
        return WithoutExe(id).Split('.')[0];
    }
}
