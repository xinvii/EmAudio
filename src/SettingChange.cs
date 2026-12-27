using System;
using System.Runtime.InteropServices;

/// <summary>Tells all programs that a setting of Windows was changed in the registry, so that they read it again.</summary>
static class SettingChange
{
    public static void Tell(string what)
    {
        const int Broadcast = 0xFFFF, SettingChanged = 0x1A, SkipHung = 2;
        SendMessageTimeout(new IntPtr(Broadcast), SettingChanged, IntPtr.Zero, what, SkipHung, 200, out _);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr first, string second, int flags, int milliseconds, out IntPtr result);
}
