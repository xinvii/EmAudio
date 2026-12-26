using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

/// <summary>
/// Notices the mouse wheel over the tray icon, which Windows doesn't report to the icon's owner.
/// Reads the mouse's raw input for that, but only from when the mouse reaches the icon until it leaves.
/// </summary>
sealed class TrayWheel : Forms.NativeWindow, IDisposable
{
    const int WM_INPUT = 0xFF, Notch = 120;

    readonly Func<Rectangle?> findArea;
    Rectangle area;
    bool listening;
    int turned;

    /// <summary>Raised with the number of notches, positive when turned away from the user.</summary>
    public event Action<int> Turned;

    public TrayWheel(Func<Rectangle?> findArea)
    {
        this.findArea = findArea;
        CreateHandle(new Forms.CreateParams { Parent = (IntPtr)(-3) }); // only for messages, never shown
    }

    /// <summary>To be called when the mouse moves over the icon.</summary>
    public void MouseIsOver()
    {
        if (!GetCursorPos(out var mouse)) return;
        // Without Windows' answer, the space of one icon around the mouse is close enough.
        var size = Forms.SystemInformation.SmallIconSize;
        area = findArea() ?? new Rectangle(mouse.X - size.Width / 2, mouse.Y - size.Height / 2, size.Width, size.Height);
        if (listening) return;
        turned = 0;
        listening = Register(InputSink, Handle);
    }

    void Stop()
    {
        if (!listening) return;
        listening = false;
        Register(Remove, IntPtr.Zero);
    }

    protected override void WndProc(ref Forms.Message m)
    {
        if (m.Msg == WM_INPUT && listening) Read(m.LParam);
        base.WndProc(ref m); // Windows frees the input there
    }

    void Read(IntPtr input)
    {
        if (!GetCursorPos(out var mouse) || !area.Contains(mouse)) { Stop(); return; }

        // RAWINPUT: a header with two numbers and two handles, then the mouse's flags, buttons and wheel.
        const int Input = 0x10000003, WheelTurned = 0x400;
        int header = 8 + 2 * IntPtr.Size;
        var data = new byte[128];
        int size = data.Length;
        if (GetRawInputData(input, Input, data, ref size, header) < header + 8) return;
        if (BitConverter.ToInt32(data, 0) != 0 || (BitConverter.ToUInt16(data, header + 4) & WheelTurned) == 0) return;

        turned += BitConverter.ToInt16(data, header + 6); // fine wheels report parts of a notch
        int notches = turned / Notch;
        turned -= notches * Notch;
        if (notches != 0) Turned?.Invoke(notches);
    }

    public void Dispose()
    {
        Stop();
        DestroyHandle();
    }

    /// <summary>Where the icon is on the screen, or null if Windows doesn't say.</summary>
    public static Rectangle? AreaOf(Forms.NotifyIcon icon)
    {
        // Windows knows the icon by a window and a number that NotifyIcon keeps to itself.
        object Field(string name) => typeof(Forms.NotifyIcon).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(icon);
        if (!(Field("window") is Forms.NativeWindow window) || !(Field("id") is int id)) return null;
        var which = new IconIdentifier { Size = Marshal.SizeOf(typeof(IconIdentifier)), Window = window.Handle, Id = id };
        return Shell_NotifyIconGetRect(ref which, out var edges) == 0 ? Rectangle.FromLTRB(edges.Left, edges.Top, edges.Right, edges.Bottom) : (Rectangle?)null;
    }

    const int InputSink = 0x100, Remove = 1;

    static bool Register(int flags, IntPtr window)
    {
        var mouse = new[] { new RawInputDevice { UsagePage = 1, Usage = 2, Flags = flags, Window = window } };
        return RegisterRawInputDevices(mouse, 1, Marshal.SizeOf(typeof(RawInputDevice)));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RawInputDevice { public ushort UsagePage, Usage; public int Flags; public IntPtr Window; }

    [StructLayout(LayoutKind.Sequential)]
    struct IconIdentifier { public int Size; public IntPtr Window; public int Id; public Guid Guid; }

    [StructLayout(LayoutKind.Sequential)]
    struct Edges { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RawInputDevice[] devices, int count, int size);

    [DllImport("user32.dll")]
    static extern int GetRawInputData(IntPtr input, int command, byte[] data, ref int size, int headerSize);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("shell32.dll")]
    static extern int Shell_NotifyIconGetRect(ref IconIdentifier icon, out Edges area);
}
