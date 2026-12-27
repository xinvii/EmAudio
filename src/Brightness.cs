using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

/// <summary>The brightness of the monitor that the panel is on. Everything here returns at once.</summary>
interface IBrightness
{
    /// <summary>Whether a monitor was found whose brightness can be changed.</summary>
    bool CanControl { get; }

    /// <summary>Whether looking for monitors was put off, because Windows stopped during the last time. The user can ask for it.</summary>
    bool IsPutOff { get; }

    /// <summary>From 0 to 100, as last read or set.</summary>
    int Percent { get; }

    /// <summary>Looks for monitors again, also when that was put off.</summary>
    void Detect();

    /// <summary>Reads the brightness again, as it can also be changed on the monitor itself.</summary>
    void Refresh();

    void Set(int percent);
}

/// <summary>
/// Controls external monitors over DDC/CI and built-in ones over WMI. Both are slow (a monitor takes about
/// 40 ms to answer, and seconds if it doesn't), so a thread of its own does the work.
/// </summary>
sealed class WindowsBrightness : IBrightness, IDisposable
{
    /// <summary>How long after a start or a change to look for monitors. One that just woke up may not answer at first.</summary>
    static readonly int[] StartDelays = { 0, 3000, 10000 }, ChangeDelays = { 1500, 3000, 10000 };

    readonly object gate = new object();
    readonly string markPath;
    readonly Thread worker;
    IScreen screen; // only used by the worker
    Queue<int> delays = new Queue<int>();
    DateTime detectAt;
    bool detect, refresh, stop, canControl, putOff;
    int? wanted;
    int percent;

    public bool CanControl { get { lock (gate) return canControl; } }
    public bool IsPutOff { get { lock (gate) return putOff; } }
    public int Percent { get { lock (gate) return percent; } }

    /// <param name="markPath">A file that exists only while monitors are being asked, so that it is left over when Windows stops meanwhile.</param>
    public WindowsBrightness(string markPath)
    {
        this.markPath = markPath;
        putOff = File.Exists(markPath);
        if (!putOff) Schedule(StartDelays);
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        worker = new Thread(Work) { IsBackground = true, Name = "Brightness" };
        worker.Start();
    }

    void OnDisplaysChanged(object sender, EventArgs e)
    {
        if (!IsPutOff) Schedule(ChangeDelays);
    }

    void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume && !IsPutOff) Schedule(ChangeDelays);
    }

    public void Detect()
    {
        lock (gate) putOff = false;
        Schedule(StartDelays);
    }

    void Schedule(int[] times)
    {
        lock (gate)
        {
            delays = new Queue<int>(times);
            NextTry();
            Monitor.Pulse(gate);
        }
    }

    void NextTry()
    {
        detect = delays.Count > 0;
        if (detect) detectAt = DateTime.UtcNow.AddMilliseconds(delays.Dequeue());
    }

    public void Refresh()
    {
        lock (gate)
        {
            refresh = true;
            Monitor.Pulse(gate);
        }
    }

    public void Set(int value)
    {
        lock (gate)
        {
            if (!canControl) return;
            percent = Math.Max(0, Math.Min(100, value));
            wanted = percent; // replaces one that is still waiting, so a fast drag doesn't pile up
            Monitor.Pulse(gate);
        }
    }

    void Work()
    {
        while (true)
        {
            int? set = null;
            bool look = false;
            lock (gate)
            {
                while (true)
                {
                    if (stop) return;
                    if (wanted != null) { set = wanted; wanted = null; break; }
                    if (detect && detectAt <= DateTime.UtcNow) { look = true; break; }
                    if (refresh) { refresh = false; break; }
                    if (detect) Monitor.Wait(gate, Math.Max(1, (int)(detectAt - DateTime.UtcNow).TotalMilliseconds));
                    else Monitor.Wait(gate);
                }
            }
            if (look) Look();
            else if (set != null) Write(set.Value);
            else Read();
        }
    }

    void Look()
    {
        Queue<int> tries;
        lock (gate) tries = delays;
        screen?.Dispose();
        screen = null;
        int found = 0;
        try
        {
            Mark();
            screen = Find(out found);
        }
        catch (Exception) { } // no monitor then
        finally { Unmark(); }
        lock (gate)
        {
            if (tries != delays) return; // the monitors changed again meanwhile, and will be looked for again
            // What was found before stays until the last try, or the tab would come and go with every change of resolution.
            if (screen != null)
            {
                canControl = true;
                if (wanted == null) percent = found;
                delays.Clear();
            }
            else if (delays.Count == 0) canControl = false;
            NextTry();
        }
    }

    void Write(int value)
    {
        if (screen == null) return;
        try
        {
            if (screen.Write(value)) return;
        }
        catch (Exception) { }
        Schedule(ChangeDelays); // the monitor is gone, or its handle is no longer valid
    }

    void Read()
    {
        if (screen == null) return;
        int? now = null;
        try { now = screen.Read(); }
        catch (Exception) { } // keeps the last value
        lock (gate) if (now != null && wanted == null) percent = now.Value;
    }

    void Mark()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(markPath));
        using (var file = new FileStream(markPath, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
        {
            file.WriteByte((byte)'1');
            file.Flush(true); // it has to be on the disk before a crash
        }
    }

    void Unmark()
    {
        try { File.Delete(markPath); }
        catch (Exception) { }
    }

    /// <summary>The main monitor, where the panel is, or else any other that can be controlled.</summary>
    static IScreen Find(out int percent)
    {
        var handles = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr context, IntPtr area, IntPtr data) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (GetMonitorInfo(monitor, ref info) && (info.Flags & 1) != 0) handles.Insert(0, monitor);
            else handles.Add(monitor);
            return true;
        }, IntPtr.Zero);
        return handles.Take(1).Select(h => (Func<IScreen>)(() => ExternalScreen.Open(h)))
            .Concat(new Func<IScreen>[] { BuiltInScreen.Open })
            .Concat(handles.Skip(1).Select(h => (Func<IScreen>)(() => ExternalScreen.Open(h))))
            .FirstThatAnswers(out percent);
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        lock (gate)
        {
            stop = true;
            Monitor.Pulse(gate);
        }
        // If a monitor doesn't answer, Windows frees its handle when the program ends.
        if (worker.Join(500)) screen?.Dispose();
        Unmark(); // only a crash may leave it behind
    }

    delegate bool MonitorFound(IntPtr monitor, IntPtr context, IntPtr area, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags; }

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr context, IntPtr area, MonitorFound found, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}

/// <summary>A monitor whose brightness can be changed. Values are from 0 to 100.</summary>
interface IScreen : IDisposable
{
    /// <summary>The brightness, or null if the monitor doesn't answer.</summary>
    int? Read();
    bool Write(int percent);
}

static class Screens
{
    /// <summary>The first screen that tells its brightness. The others are closed again.</summary>
    public static IScreen FirstThatAnswers(this IEnumerable<Func<IScreen>> candidates, out int percent)
    {
        foreach (var open in candidates)
        {
            IScreen screen = null;
            try
            {
                screen = open();
                if (screen?.Read() is int value)
                {
                    percent = value;
                    return screen;
                }
            }
            catch (Exception) { } // one that can't be opened must not hide the others
            screen?.Dispose();
        }
        percent = 0;
        return null;
    }
}

/// <summary>
/// A monitor that understands DDC/CI, the commands sent through the video cable. Only the brightness is read,
/// never the list of what the monitor can do: with a few monitors, reading that list makes Windows crash.
/// </summary>
sealed class ExternalScreen : IScreen
{
    const byte Brightness = 0x10;
    const int Attempts = 3, Pause = 50; // monitors drop a command now and then, and need a moment between two

    readonly PhysicalMonitor[] monitors;
    IntPtr monitor;
    uint maximum;

    ExternalScreen(PhysicalMonitor[] monitors) => this.monitors = monitors;

    public static IScreen Open(IntPtr display)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(display, out uint count) || count == 0) return null;
        var monitors = new PhysicalMonitor[count];
        return GetPhysicalMonitorsFromHMONITOR(display, count, monitors) ? new ExternalScreen(monitors) : null;
    }

    public int? Read()
    {
        // Several monitors showing the same picture share one display. The first that answers is used.
        foreach (var candidate in monitor != IntPtr.Zero ? new[] { monitor } : monitors.Select(m => m.Handle))
            for (int i = 0; i < Attempts; i++)
            {
                if (i > 0) Thread.Sleep(Pause);
                if (!GetVCPFeatureAndVCPFeatureReply(candidate, Brightness, IntPtr.Zero, out uint current, out uint most)) continue;
                if (most == 0) break; // answers, but has no brightness to change
                monitor = candidate;
                maximum = most;
                return ToPercent(current, most);
            }
        return null;
    }

    public bool Write(int percent)
    {
        for (int i = 0; i < Attempts; i++)
        {
            bool done = SetVCPFeature(monitor, Brightness, FromPercent(percent, maximum));
            Thread.Sleep(Pause);
            if (done) return true;
        }
        return false;
    }

    internal static int ToPercent(uint value, uint maximum) => (int)Math.Min(100, Math.Round(value * 100.0 / maximum));
    internal static uint FromPercent(int percent, uint maximum) => (uint)Math.Round(percent * (double)maximum / 100);

    public void Dispose() => DestroyPhysicalMonitors((uint)monitors.Length, monitors);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct PhysicalMonitor
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr display, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr display, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, IntPtr type, out uint current, out uint maximum);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);
}

/// <summary>The panel of a laptop or an all-in-one PC, which Windows controls itself.</summary>
sealed class BuiltInScreen : IScreen
{
    const string Scope = @"root\wmi";
    readonly string name;
    readonly byte[] levels;

    BuiltInScreen(string name, byte[] levels)
    {
        this.name = name;
        this.levels = levels;
    }

    public static IScreen Open()
    {
        using (var found = First("WmiMonitorBrightness", null))
            return found == null ? null : new BuiltInScreen((string)found["InstanceName"], (byte[])found["Level"]);
    }

    public int? Read()
    {
        using (var found = First("WmiMonitorBrightness", name)) return found == null ? (int?)null : (byte)found["CurrentBrightness"];
    }

    public bool Write(int percent)
    {
        using (var found = First("WmiMonitorBrightnessMethods", name))
        {
            if (found == null) return false;
            found.InvokeMethod("WmiSetBrightness", new object[] { 0u, Nearest(levels, percent) });
            return true;
        }
    }

    /// <summary>Some panels only have a few levels, and refuse everything in between.</summary>
    internal static byte Nearest(byte[] levels, int percent) =>
        levels == null || levels.Length == 0 ? (byte)percent : levels.OrderBy(level => Math.Abs(level - percent)).First();

    static ManagementObject First(string type, string name)
    {
        using (var search = new ManagementObjectSearcher(Scope, "SELECT * FROM " + type + " WHERE Active = TRUE"))
        using (var results = search.Get())
            return results.Cast<ManagementObject>().FirstOrDefault(found => name == null || (string)found["InstanceName"] == name);
    }

    public void Dispose() { }
}
