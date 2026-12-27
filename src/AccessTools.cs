using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

/// <summary>Windows' own aids for seeing, hearing and typing. Most are programs, which run while they are on.</summary>
static class AccessTools
{
    const string Magnifier = "Magnify", Narrator = "Narrator", CaptionsProgram = "LiveCaptions", VoiceProgram = "VoiceAccess";
    const string FilterKey = @"HKEY_CURRENT_USER\Software\Microsoft\ColorFiltering";
    const ushort Windows = 0x5B, Control = 0x11, Escape = 0x1B, Enter = 0x0D, L = 0x4C;

    public static bool HasCaptions => IsInstalled(CaptionsProgram);
    public static bool CaptionsAreOn => IsRunning(CaptionsProgram);

    public static void SetCaptions(bool on)
    {
        if (CaptionsAreOn != on) Press(Windows, Control, L); // Windows' shortcut turns them on and off
    }

    public static List<QuickRow> List()
    {
        string seeing = UiLanguage.Text("视觉", "Vision"), hearing = UiLanguage.Text("聆听", "Hearing"), moving = UiLanguage.Text("运动和移动", "Mobility");
        QuickRow Switch(string group, string id, QuickArt icon, string name, string page, bool on) => new QuickRow { Group = group, Id = id, Icon = icon, Name = name, Page = "ms-settings:easeofaccess-" + page, On = on, Action = RowAction.Switch };
        QuickRow Page(string group, string id, QuickArt icon, string name, string page, bool? on) => new QuickRow
        {
            Group = group, Id = id, Icon = icon, Name = name, Page = page, Action = RowAction.OpenPage,
            Detail = on == null ? null : on.Value ? UiLanguage.Text("已开启", "On") : UiLanguage.Text("已关闭", "Off"),
        };
        string captions = UiLanguage.Text("实时字幕", "Live captions"), voice = UiLanguage.Text("语音访问", "Voice access");
        return new List<QuickRow>
        {
            Switch(seeing, "magnifier", QuickArt.Magnifier, UiLanguage.Text("放大镜", "Magnifier"), "magnifier", IsRunning(Magnifier)),
            Switch(seeing, "narrator", QuickArt.Narrator, UiLanguage.Text("讲述人", "Narrator"), "narrator", IsRunning(Narrator)),
            Switch(seeing, "filter", QuickArt.ColourFilter, UiLanguage.Text("颜色滤镜", "Color filters"), "colorfilter", FilterIsOn),
            HasCaptions ? Switch(hearing, "captions", QuickArt.Captions, captions, "closedcaptioning", CaptionsAreOn)
                : Page(hearing, "captions", QuickArt.Captions, captions, "ms-settings:easeofaccess-closedcaptioning", null),
            Page(hearing, "mono", QuickArt.MonoAudio, UiLanguage.Text("单声道音频", "Mono audio"), "ms-settings:easeofaccess-audio",
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Multimedia\Audio", "AccessibilityMonoMixState", 0) is int mono && mono != 0),
            IsInstalled(VoiceProgram) ? Switch(moving, "voice", QuickArt.VoiceAccess, voice, "speechrecognition", IsRunning(VoiceProgram))
                : Page(moving, "voice", QuickArt.VoiceAccess, voice, "ms-settings:easeofaccess-speechrecognition", null),
            Switch(moving, "sticky", QuickArt.StickyKeys, UiLanguage.Text("粘滞键", "Sticky keys"), "keyboard", StickyKeysAreOn),
        };
    }

    public static void Set(string id, bool on)
    {
        switch (id)
        {
            case "magnifier":
                if (IsRunning(Magnifier) == on) return;
                if (on) Start("magnify.exe");
                else Press(Windows, Escape);
                break;
            case "narrator":
                if (IsRunning(Narrator) == on) return;
                if (on) Start("narrator.exe");
                else Press(Windows, Control, Enter);
                break;
            case "filter":
                if (FilterIsOn == on) return;
                Registry.SetValue(FilterKey, "Active", on ? 1 : 0, RegistryValueKind.DWord);
                // Tells Windows to look at the value just written. This use of its helper program isn't documented.
                using (var broker = Process.Start(new ProcessStartInfo(InSystem("atbroker.exe"), "/colorfiltershortcut /resettransferkeys") { UseShellExecute = false })) broker?.WaitForExit(3000);
                break;
            case "captions":
                SetCaptions(on);
                break;
            case "voice":
                if (on) Start(VoiceProgram + ".exe");
                else CloseVoiceAccess();
                break;
            case "sticky":
                SetStickyKeys(on);
                break;
        }
    }

    /// <summary>Voice access has no shortcut that ends it, so its window is asked to close.</summary>
    static void CloseVoiceAccess()
    {
        foreach (var program in Process.GetProcessesByName(VoiceProgram))
            using (program)
                if (program.CloseMainWindow()) program.WaitForExit(3000);
        if (IsRunning(VoiceProgram)) throw new InvalidOperationException(UiLanguage.Text("请在语音访问自己的工具栏里关闭它。", "Close voice access from its own bar."));
    }

    static bool FilterIsOn => Registry.GetValue(FilterKey, "Active", 0) is int active && active != 0;

    static bool StickyKeysAreOn => (ReadStickyKeys().Flags & 1) != 0;

    static StickyKeys ReadStickyKeys()
    {
        const int Read = 0x3A;
        var keys = new StickyKeys { Size = Marshal.SizeOf(typeof(StickyKeys)) };
        if (!SystemParametersInfo(Read, keys.Size, ref keys, 0)) throw new Win32Exception();
        return keys;
    }

    static void SetStickyKeys(bool on)
    {
        const int Write = 0x3B, SaveAndTell = 3;
        var keys = ReadStickyKeys();
        keys.Flags = on ? keys.Flags | 1 : keys.Flags & ~1;
        if (!SystemParametersInfo(Write, keys.Size, ref keys, SaveAndTell)) throw new Win32Exception();
    }

    static string InSystem(string file) => Path.Combine(Environment.SystemDirectory, file);

    static bool IsInstalled(string program) => File.Exists(InSystem(program + ".exe"));

    static bool IsRunning(string program)
    {
        var found = Process.GetProcessesByName(program);
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }

    static void Start(string program) => Process.Start(new ProcessStartInfo(program) { UseShellExecute = true })?.Dispose();

    /// <summary>Presses keys together, as on the keyboard.</summary>
    static void Press(params ushort[] keys)
    {
        const int Keyboard = 1, Up = 2;
        var down = keys.Select(key => new Input { Type = Keyboard, Key = key });
        var up = keys.Reverse().Select(key => new Input { Type = Keyboard, Key = key, Flags = Up });
        var all = down.Concat(up).ToArray();
        if (SendInput(all.Length, all, Marshal.SizeOf(typeof(Input))) != all.Length) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StickyKeys { public int Size, Flags; }

    /// <summary>A key press. Its size is that of the largest kind of input, a mouse's, on 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public int Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern int SendInput(int count, Input[] inputs, int size);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(int action, int size, ref StickyKeys keys, int how);
}
