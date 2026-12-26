using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Names programs as the Windows mixer does: by the name the program gave its sound, the Store app's
/// name, the title of its window, or the description in the program's file, whichever comes first.
/// </summary>
sealed class AppNames
{
    readonly Dictionary<string, (string Name, bool FromStore)> files = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The name a program gave its sound, or null. It can refer to a text in a file: "@%SystemRoot%\some.dll,-203".</summary>
    public static string OfSession(string given)
    {
        if (string.IsNullOrWhiteSpace(given)) return null;
        if (!given.StartsWith("@")) return given.Trim();
        var text = new StringBuilder(512);
        return SHLoadIndirectString(Environment.ExpandEnvironmentVariables(given), text, text.Capacity, IntPtr.Zero) == 0 && !string.IsNullOrWhiteSpace(text.ToString())
            ? text.ToString().Trim() : null;
    }

    /// <summary>The name of a program that gave its sound none. The path and the title are null when unknown.</summary>
    public string OfProgram(uint processId, string path, string windowTitle)
    {
        if (path == null) return windowTitle ?? ReadProcessName(processId);
        if (!files.TryGetValue(path, out var file)) files[path] = file = ReadFile(processId, path);
        return file.FromStore ? file.Name : windowTitle ?? file.Name;
    }

    static (string Name, bool FromStore) ReadFile(uint processId, string path)
    {
        string name = null;
        try { name = ReadStoreName(processId); }
        catch (Exception) { } // the file's own name will do
        if (!string.IsNullOrWhiteSpace(name)) return (name.Trim(), true);
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; }
        catch (Exception) { }
        if (string.IsNullOrWhiteSpace(name)) name = System.IO.Path.GetFileNameWithoutExtension(path);
        return (name.Trim(), false);
    }

    static string ReadStoreName(uint processId)
    {
        string appId = AppIcons.ReadStoreAppId(processId);
        if (appId == null) return null;
        var kind = typeof(IShellItem).GUID;
        SHCreateItemFromParsingName("shell:AppsFolder\\" + appId, IntPtr.Zero, ref kind, out var item);
        item.GetDisplayName(0, out string name);
        return name;
    }

    // For programs that don't even let their path be read, such as protected ones.
    static string ReadProcessName(uint processId)
    {
        try { using (var process = Process.GetProcessById((int)processId)) return process.ProcessName; }
        catch (Exception) { return "程序 " + processId; }
    }

    /// <summary>The title of each process's main window: its frontmost visible one that doesn't belong to another window.</summary>
    public static Dictionary<uint, string> WindowTitles()
    {
        const int Owner = 4;
        var titles = new Dictionary<uint, string>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint process);
            if (titles.ContainsKey(process) || !IsWindowVisible(window) || GetWindow(window, Owner) != IntPtr.Zero) return true;
            var title = new StringBuilder(256);
            if (GetWindowText(window, title, title.Capacity) > 0 && !string.IsNullOrWhiteSpace(title.ToString()))
                titles[process] = title.ToString().Trim();
            return true;
        }, IntPtr.Zero);
        return titles;
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid kind, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(int form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    delegate bool WindowVisitor(IntPtr window, IntPtr parameter);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string name, IntPtr context, ref Guid kind, out IShellItem item);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string source, StringBuilder text, int length, IntPtr reserved);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(WindowVisitor visitor, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr window, int relation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
}
