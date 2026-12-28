using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

/// <summary>
/// Keeps clicks on Windows' network and sound icons, and Win+A, from reaching Windows, and reports them instead.
/// Works on a thread of its own, because Windows drops a hook that answers too slowly.
/// </summary>
sealed class InputTakeOver : IDisposable
{
    readonly Thread thread;
    readonly ManualResetEventSlim ready = new ManualResetEventSlim();
    readonly HookCall mouseCall, keyCall; // kept, or they would be collected while Windows still uses them
    ApplicationContext loop;
    Control anchor;
    IntPtr mouseHook, keyHook;
    long slowest;

    volatile IconArea[] areas = new IconArea[0];
    bool leftHeld, rightHeld, keyHeld;
    IconArea pressed;

    /// <summary>Raised on the hook's thread, so what listens must hand it on at once.</summary>
    public event Action<Target, MouseButtons> Clicked;
    public event Action WinA;

    public string Problem { get; private set; }
    /// <summary>The longest time that one answer took, in milliseconds.</summary>
    public double Slowest => Interlocked.Read(ref slowest) * 1000.0 / Stopwatch.Frequency;

    public InputTakeOver()
    {
        mouseCall = OnMouse;
        keyCall = OnKey;
        thread = new Thread(Run) { IsBackground = true, Name = "Input", Priority = ThreadPriority.Highest };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    public void SetAreas(IconArea[] next) => areas = next;

    void Run()
    {
        anchor = new Control();
        anchor.CreateControl();
        var _ = anchor.Handle;
        loop = new ApplicationContext();
        Install();
        ready.Set();
        // Windows doesn't say when it has dropped a hook, so it is set again from time to time.
        using (var again = new System.Windows.Forms.Timer { Interval = 30000, Enabled = true })
        {
            again.Tick += (s, e) => { if (!leftHeld && !rightHeld && !keyHeld) Install(); };
            Application.Run(loop);
        }
        Remove();
    }

    void Install()
    {
        IntPtr oldMouse = mouseHook, oldKey = keyHook, module = GetModuleHandle(null);
        mouseHook = SetWindowsHookEx(14, mouseCall, module, 0);
        int mouseError = mouseHook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        keyHook = SetWindowsHookEx(13, keyCall, module, 0);
        int keyError = keyHook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        Problem = mouseError != 0 || keyError != 0 ? $"鼠标 {mouseError}，键盘 {keyError}" : null;
        if (oldMouse != IntPtr.Zero) UnhookWindowsHookEx(oldMouse);
        if (oldKey != IntPtr.Zero) UnhookWindowsHookEx(oldKey);
    }

    void Remove()
    {
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        if (keyHook != IntPtr.Zero) UnhookWindowsHookEx(keyHook);
        mouseHook = keyHook = IntPtr.Zero;
    }

    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        long start = Stopwatch.GetTimestamp();
        bool keep = code >= 0 && TakeMouse((int)message, data);
        Note(start);
        return keep ? (IntPtr)1 : CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    bool TakeMouse(int message, IntPtr data)
    {
        const int LeftDown = 0x201, LeftUp = 0x202, RightDown = 0x204, RightUp = 0x205;
        if (message != LeftDown && message != LeftUp && message != RightDown && message != RightUp) return false;
        var mouse = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
        bool left = message == LeftDown || message == LeftUp;
        if (message == LeftDown || message == RightDown)
        {
            var hit = HitAt(mouse);
            if (left) leftHeld = hit != null;
            else rightHeld = hit != null;
            if (hit != null) pressed = hit;
            return hit != null;
        }
        // A release belongs to its press, wherever the mouse is by then.
        if (!(left ? leftHeld : rightHeld)) return false;
        if (left) leftHeld = false;
        else rightHeld = false;
        if (pressed != null && pressed.Area.Contains(mouse)) Clicked?.Invoke(pressed.Target, left ? MouseButtons.Left : MouseButtons.Right);
        return true;
    }

    IconArea HitAt(Point mouse)
    {
        foreach (var area in areas)
            if (area.Area.Contains(mouse)) return IsTaskbar(mouse) ? area : null;
        return null;
    }

    /// <summary>Whether the taskbar is what the mouse is on, and not a window that covers it.</summary>
    static bool IsTaskbar(Point mouse)
    {
        var name = new StringBuilder(64);
        GetClassName(GetAncestor(WindowFromPoint(mouse), 2), name, name.Capacity);
        string kind = name.ToString();
        return kind == "Shell_TrayWnd" || kind == "Shell_SecondaryTrayWnd";
    }

    IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        long start = Stopwatch.GetTimestamp();
        bool keep = code >= 0 && TakeKey((int)message, Marshal.ReadInt32(data));
        Note(start);
        return keep ? (IntPtr)1 : CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    bool TakeKey(int message, int key)
    {
        const int KeyDown = 0x100, SystemKeyDown = 0x104;
        if (key != 'A') return false;
        if (message != KeyDown && message != SystemKeyDown)
        {
            bool mine = keyHeld;
            keyHeld = false;
            return mine;
        }
        if (keyHeld) return true; // the key repeats while it is held
        if (!(IsDown(0x5B) || IsDown(0x5C)) || IsDown(0x10) || IsDown(0x11) || IsDown(0x12)) return false;
        keyHeld = true;
        // Windows didn't see the A, so letting go of the Windows key would open the start menu.
        // A key without a meaning in between prevents that.
        keybd_event(0xE8, 0, 0, IntPtr.Zero);
        keybd_event(0xE8, 0, 2, IntPtr.Zero);
        WinA?.Invoke();
        return true;
    }

    static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    void Note(long start)
    {
        long took = Stopwatch.GetTimestamp() - start;
        if (took > Interlocked.Read(ref slowest)) Interlocked.Exchange(ref slowest, took);
    }

    public void Dispose()
    {
        if (!thread.IsAlive) return;
        anchor.BeginInvoke(new Action(loop.ExitThread));
        thread.Join(2000);
    }

    delegate IntPtr HookCall(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int kind, HookCall call, IntPtr module, int thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, int which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int size);
}
