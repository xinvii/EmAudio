using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

sealed class ConnectedDisplay
{
    public string Id, Name;
    /// <summary>Whether it shows a picture, and isn't only plugged in.</summary>
    public bool Active;
    public bool IsBuiltIn;
}

/// <summary>The ways to use a second screen, with the numbers that Windows gives them.</summary>
enum Projection { PcScreenOnly = 1, Duplicate = 2, Extend = 4, SecondScreenOnly = 8 }

/// <summary>Lists the monitors and changes how they are used, with Windows' documented display functions.</summary>
static class Displays
{
    public static List<ConnectedDisplay> List()
    {
        const int AllPaths = 1;
        var found = new Dictionary<string, ConnectedDisplay>();
        // Windows lists every way in which a screen could be reached.
        foreach (var path in Query(AllPaths, out _))
        {
            if (!path.Target.Available) continue;
            string id = path.Target.Adapter + "-" + path.Target.Id;
            if (!found.TryGetValue(id, out var display))
                found[id] = display = new ConnectedDisplay { Id = id, Name = NameOf(path.Target), IsBuiltIn = IsBuiltIn(path.Target.Technology) };
            display.Active |= (path.Flags & 1) != 0;
        }
        return found.Values.OrderByDescending(display => display.Active).ThenBy(display => display.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>The monitors that show a picture, each once.</summary>
    internal static List<PathTarget> ActiveTargets()
    {
        const int OnlyActive = 2;
        return Query(OnlyActive, out _).Select(path => path.Target).GroupBy(target => target.Adapter + "-" + target.Id).Select(same => same.First()).ToList();
    }

    /// <summary>How the screens are used now, or null when that is none of the four ways.</summary>
    public static Projection? Current()
    {
        const int Saved = 4;
        Query(Saved, out int topology);
        return Enum.IsDefined(typeof(Projection), topology) ? (Projection)topology : (Projection?)null;
    }

    public static void Use(Projection projection)
    {
        const int Apply = 0x80;
        int error = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, Apply | (int)projection);
        if (error != 0) throw new InvalidOperationException(UiLanguage.Text("没有切换成功，可能没有接第二个屏幕。", "Couldn't switch. There may be no second screen."), new Win32Exception(error));
    }

    static bool IsBuiltIn(uint technology)
    {
        const uint Lvds = 6, DisplayPort = 11, Udi = 13, Internal = 0x80000000;
        return technology == Lvds || technology == DisplayPort || technology == Udi || technology == Internal;
    }

    static DisplayPath[] Query(int what, out int topology)
    {
        const int BufferTooSmall = 122, ModeSize = 64;
        while (true)
        {
            topology = 0;
            Check(GetDisplayConfigBufferSizes(what, out int paths, out int modes));
            var found = new DisplayPath[paths];
            var buffer = Marshal.AllocHGlobal(Math.Max(1, modes) * ModeSize); // not used, but Windows insists on it
            var topologyBuffer = Marshal.AllocHGlobal(4);
            try
            {
                int error = QueryDisplayConfig(what, ref paths, found, ref modes, buffer, what == 4 ? topologyBuffer : IntPtr.Zero);
                if (error == BufferTooSmall) continue; // a monitor was plugged in between the two calls
                Check(error);
                if (what == 4) topology = Marshal.ReadInt32(topologyBuffer);
                return found.Take(paths).ToArray();
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                Marshal.FreeHGlobal(topologyBuffer);
            }
        }
    }

    static string NameOf(PathTarget target)
    {
        var name = new TargetName { Type = 2, Size = Marshal.SizeOf(typeof(TargetName)), Adapter = target.Adapter, Id = target.Id };
        if (DisplayConfigGetDeviceInfo(ref name) == 0 && !string.IsNullOrWhiteSpace(name.Name)) return name.Name.Trim();
        return IsBuiltIn(target.Technology) ? UiLanguage.Text("内置显示屏", "Built-in display") : UiLanguage.Text("显示器", "Display");
    }

    static void Check(int error)
    {
        if (error != 0) throw new Win32Exception(error);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PathTarget
    {
        public long Adapter;
        public uint Id, Mode, Technology, Rotation, Scaling, RateTop, RateBottom, ScanLines;
        [MarshalAs(UnmanagedType.Bool)] public bool Available;
        public uint Status;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct DisplayPath
    {
        public uint SourceAdapterLow, SourceAdapterHigh, SourceId, SourceMode, SourceStatus;
        public PathTarget Target;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    internal struct TargetName
    {
        public int Type, Size;
        public long Adapter;
        public uint Id, Flags, Technology;
        public ushort Manufacturer, Product;
        public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(int what, out int paths, out int modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(int what, ref int pathCount, [Out] DisplayPath[] paths, ref int modeCount, IntPtr modes, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TargetName name);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(int pathCount, IntPtr paths, int modeCount, IntPtr modes, int flags);
}
