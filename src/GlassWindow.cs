using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

/// <summary>
/// Lets a window be transparent without AllowsTransparency, with which WPF copies every picture from the graphics card
/// to the memory and back. Here Windows puts the window on the screen straight from the graphics card.
/// </summary>
static class GlassWindow
{
    /// <summary>To be called once the window has its handle, before it is first shown.</summary>
    public static void Apply(Window window)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        IntPtr handle = source.Handle;
        Set(handle, 33, 1); // DWMWA_WINDOW_CORNER_PREFERENCE: not rounded, as the panel inside is
        Set(handle, 34, unchecked((int)0xFFFFFFFE)); // DWMWA_BORDER_COLOR: none
        // Blurring what is behind an area without any size makes Windows heed the transparency and blur nothing.
        IntPtr nowhere = CreateRectRgn(0, 0, -1, -1);
        var blur = new BlurBehind { Flags = 3, Enable = true, Region = nowhere };
        DwmEnableBlurBehindWindow(handle, ref blur);
        DeleteObject(nowhere);
    }

    /// <summary>Keeps a window off the screen while it draws, though Windows takes it for shown.</summary>
    public static void Cloak(Window window, bool cloaked) => Set(new WindowInteropHelper(window).Handle, 13, cloaked ? 1 : 0); // DWMWA_CLOAK

    /// <summary>Cuts off what is above the given height from the top, so that clicks there reach what is behind. Without a height, the window is whole again.</summary>
    public static void CutAbove(Window window, double? top)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        if (source == null) return;
        IntPtr region = IntPtr.Zero;
        if (top != null)
        {
            var scale = source.CompositionTarget.TransformToDevice;
            region = CreateRectRgn(0, (int)Math.Floor(top.Value * scale.M22), (int)Math.Ceiling(window.ActualWidth * scale.M11) + 1, (int)Math.Ceiling(window.ActualHeight * scale.M22) + 1);
        }
        if (SetWindowRgn(source.Handle, region, false) == 0) DeleteObject(region); // otherwise it now belongs to Windows
    }

    static void Set(IntPtr window, int attribute, int value) => DwmSetWindowAttribute(window, attribute, ref value, 4);

    [StructLayout(LayoutKind.Sequential)]
    struct BlurBehind
    {
        public int Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Enable;
        public IntPtr Region;
        [MarshalAs(UnmanagedType.Bool)] public bool OnMaximized;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(IntPtr window, ref BlurBehind blur);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
}
