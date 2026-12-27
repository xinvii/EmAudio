using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

/// <summary>
/// Turns HDR on and off for the monitors in use that can show it. Windows' display functions do this;
/// Microsoft names these particular requests in its headers without describing them.
/// </summary>
static class Hdr
{
    // Since Windows 11 24H2, HDR has requests of its own. Before, it was the same thing as "advanced colour".
    const int GetAdvancedColour = 9, SetAdvancedColour = 10, GetAdvancedColour2 = 15, SetHdr = 16;

    /// <summary>Whether it is on for any monitor, or null when none can show it.</summary>
    public static bool? IsOn
    {
        get
        {
            var states = Displays.ActiveTargets().Select(target => Read(target, out _)).Where(on => on != null).ToList();
            return states.Count == 0 ? (bool?)null : states.Any(on => on == true);
        }
    }

    public static void Set(bool on)
    {
        var errors = new List<int>();
        bool done = false;
        foreach (var target in Displays.ActiveTargets())
        {
            var now = Read(target, out bool separate);
            if (now == null) continue;
            if (now == on)
            {
                done = true;
                continue;
            }
            var change = new Change { Type = separate ? SetHdr : SetAdvancedColour, Size = Marshal.SizeOf(typeof(Change)), Adapter = target.Adapter, Id = target.Id, On = on ? 1 : 0 };
            int error = DisplayConfigSetDeviceInfo(ref change);
            if (error == 0) done = true;
            else errors.Add(error);
        }
        if (errors.Count > 0) throw new Win32Exception(errors[0]);
        if (!done) throw new InvalidOperationException(UiLanguage.Text("没有支持 HDR 的显示器。", "No display here can show HDR."));
    }

    /// <summary>Whether HDR is on for a monitor, or null when it can't show it.</summary>
    /// <param name="separate">Whether this Windows has requests for HDR alone.</param>
    static bool? Read(Displays.PathTarget target, out bool separate)
    {
        var newer = new ColourState2 { Type = GetAdvancedColour2, Size = Marshal.SizeOf(typeof(ColourState2)), Adapter = target.Adapter, Id = target.Id };
        separate = DisplayConfigGetDeviceInfo(ref newer) == 0;
        if (separate) return IsOnIn2(newer.Flags);
        var state = new ColourState { Type = GetAdvancedColour, Size = Marshal.SizeOf(typeof(ColourState)), Adapter = target.Adapter, Id = target.Id };
        return DisplayConfigGetDeviceInfo(ref state) == 0 ? IsOnIn(state.Flags) : null;
    }

    /// <summary>Reads the flags of Windows 11 24H2 and later.</summary>
    internal static bool? IsOnIn2(uint flags)
    {
        const uint Supported = 0x10, Enabled = 0x20;
        return (flags & Supported) == 0 ? (bool?)null : (flags & Enabled) != 0;
    }

    /// <summary>Reads the flags of the versions before. A monitor that is only colour managed counts as off.</summary>
    internal static bool? IsOnIn(uint flags)
    {
        const uint Supported = 1, Enabled = 2, WideColourOnly = 4, Disabled = 8;
        return (flags & Supported) == 0 || (flags & Disabled) != 0 ? (bool?)null : (flags & Enabled) != 0 && (flags & WideColourOnly) == 0;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct ColourState
    {
        public int Type, Size;
        public long Adapter;
        public uint Id, Flags, Encoding, Bits;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct ColourState2
    {
        public int Type, Size;
        public long Adapter;
        public uint Id, Flags, Encoding, Bits, Mode;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct Change
    {
        public int Type, Size;
        public long Adapter;
        public uint Id;
        public int On;
    }

    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref ColourState state);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref ColourState2 state);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Change change);
}
