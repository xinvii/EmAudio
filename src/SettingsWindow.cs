using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>The window of the Windows settings, which another program can only find by looking at all windows.</summary>
static class SettingsWindow
{
    const string Program = "SystemSettings";
    const uint CloseMessage = 0x10;

    /// <summary>Asks the window to close, as its own button does. Returns false if there is none to be seen.</summary>
    public static bool Close()
    {
        var window = Find();
        return window != IntPtr.Zero && PostMessage(window, CloseMessage, IntPtr.Zero, IntPtr.Zero);
    }

    static IntPtr Find()
    {
        var found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            // Windows keeps closed windows of such programs for a while, but cloaked. A minimized one is to be opened, not closed.
            if (!IsWindowVisible(window) || IsIconic(window) || IsCloaked(window) || ClassOf(window) != "ApplicationFrameWindow") return true;
            // The frame belongs to Windows, and only what is in it to the program.
            var content = FindWindowEx(window, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (content == IntPtr.Zero || !BelongsToSettings(content)) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    static bool IsCloaked(IntPtr window)
    {
        const int Cloaked = 14;
        return DwmGetWindowAttribute(window, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
    }

    static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    static bool BelongsToSettings(IntPtr window)
    {
        GetWindowThreadProcessId(window, out int id);
        try
        {
            using (var process = Process.GetProcessById(id)) return process.ProcessName == Program;
        }
        catch (ArgumentException) { return false; } // it has just ended
    }

    delegate bool WindowSeen(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(WindowSeen seen, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, StringBuilder name, int room);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);

    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr window, out int process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
