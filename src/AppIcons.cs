using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>
/// Finds a program's icon in the places the Windows mixer uses: the one the program gave its sound,
/// the Store app's, the program file's, and the one of its window. The last also works for programs
/// whose file can't be read, such as one in another user's folder.
/// </summary>
static class AppIcons
{
    const int Size = 48; // enough for 16 units at 300% scaling

    static readonly Dictionary<string, ImageSource> known = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns null if no icon was found. That isn't remembered, as a window may still open.</summary>
    public static ImageSource Find(AppVolume app)
    {
        if (known.TryGetValue(app.Id, out var image)) return image;
        image = Try(() => FromReference(app.IconPath))
            ?? Try(() => FromStoreApp(app.ProcessId))
            ?? Try(() => FromFile(app.ExePath, 0))
            ?? Try(() => FromWindow(app.ProcessId));
        if (image != null) known[app.Id] = image;
        return image;
    }

    static ImageSource Try(Func<ImageSource> find)
    {
        try { return find(); }
        catch (Exception) { return null; } // the caller goes on to the next possible place
    }

    /// <summary>Reads a reference such as "@%SystemRoot%\some.dll,-203": a file and the icon's place in it.</summary>
    static ImageSource FromReference(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        string path = Environment.ExpandEnvironmentVariables(reference.TrimStart('@')).Trim('"');
        int comma = path.LastIndexOf(',');
        return comma > 0 && int.TryParse(path.Substring(comma + 1), out int index)
            ? FromFile(path.Substring(0, comma).Trim('"'), index)
            : FromFile(path, 0);
    }

    public static ImageSource FromFile(string path, int index)
    {
        if (path == null) return null;
        var icons = new IntPtr[1];
        if (PrivateExtractIcons(path, index, Size, Size, icons, null, 1, 0) != 1 || icons[0] == IntPtr.Zero) return null;
        try { return FromHandle(icons[0]); }
        finally { DestroyIcon(icons[0]); }
    }

    public static ImageSource FromWindow(uint processId)
    {
        if (processId == 0) return null;
        var windows = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint owner);
            if (owner == processId) windows.Add(window);
            return true;
        }, IntPtr.Zero);
        // An icon can be invalid, or its window can close meanwhile; then the next one may still do.
        // The icons belong to their windows, so they aren't destroyed here.
        return windows.OrderByDescending(IsWindowVisible).SelectMany(IconsOf)
            .Select(icon => Try(() => FromHandle(icon))).FirstOrDefault(image => image != null);
    }

    static IEnumerable<IntPtr> IconsOf(IntPtr window)
    {
        const int WM_GETICON = 0x7F, AbortIfHung = 2, ClassIcon = -14, ClassSmallIcon = -34;
        const int Big = 1, SmallOrDefault = 2;
        foreach (int kind in new[] { Big, SmallOrDefault })
            if (SendMessageTimeout(window, WM_GETICON, (IntPtr)kind, IntPtr.Zero, AbortIfHung, 100, out IntPtr icon) != IntPtr.Zero && icon != IntPtr.Zero)
                yield return icon;
        foreach (int kind in new[] { ClassIcon, ClassSmallIcon })
        {
            IntPtr icon = IntPtr.Size == 8 ? GetClassLongPtr(window, kind) : (IntPtr)GetClassLong(window, kind);
            if (icon != IntPtr.Zero) yield return icon;
        }
    }

    static ImageSource FromHandle(IntPtr icon)
    {
        var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();
        return image;
    }

    /// <summary>Store apps have their icon in the package; their program file often has none.</summary>
    static ImageSource FromStoreApp(uint processId)
    {
        string appId = ReadStoreAppId(processId);
        return appId == null ? null : OfApp(appId);
    }

    /// <summary>The icon of a program in the start menu, by the ID that Windows knows it by.</summary>
    public static ImageSource OfApp(string appId)
    {
        const int IconOnly = 4;
        var kind = typeof(IShellItemImageFactory).GUID;
        SHCreateItemFromParsingName("shell:AppsFolder\\" + appId, IntPtr.Zero, ref kind, out var item);
        item.GetImage(new PixelSize { Width = Size, Height = Size }, IconOnly, out IntPtr bitmap);
        try { return FromBitmap(bitmap); }
        finally { DeleteObject(bitmap); }
    }

    internal static string ReadStoreAppId(uint processId)
    {
        IntPtr process = ProcessPath.OpenProcess(ProcessPath.QueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var id = new StringBuilder(256);
            int length = id.Capacity;
            return GetApplicationUserModelId(process, ref length, id) == 0 ? id.ToString() : null;
        }
        finally { ProcessPath.CloseHandle(process); }
    }

    // WPF's own conversion from a bitmap handle loses the transparency.
    static ImageSource FromBitmap(IntPtr bitmap)
    {
        var header = new BitmapHeader { Size = 40, Width = Size, Height = -Size, Planes = 1, BitsPerPixel = 32 }; // negative: top row first
        var pixels = new byte[Size * Size * 4];
        IntPtr screen = GetDC(IntPtr.Zero);
        try { if (GetDIBits(screen, bitmap, 0, Size, pixels, ref header, 0) != Size) return null; }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        var image = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, pixels, Size * 4);
        image.Freeze();
        return image;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PixelSize { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, BitsPerPixel;
        public int Compression, ImageSize, XPerMeter, YPerMeter, ColoursUsed, ColoursImportant;
        public int Mask1, Mask2, Mask3; // room for the colour table that GetDIBits may write
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        void GetImage(PixelSize size, int flags, out IntPtr bitmap);
    }

    delegate bool WindowVisitor(IntPtr window, IntPtr parameter);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string name, IntPtr context, ref Guid kind, out IShellItemImageFactory item);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int PrivateExtractIcons(string file, int index, int width, int height, IntPtr[] icons, int[] ids, int count, int flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(WindowVisitor visitor, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, IntPtr lParam, int flags, int timeout, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetClassLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr context);

    [DllImport("gdi32.dll")]
    static extern int GetDIBits(IntPtr context, IntPtr bitmap, int start, int lines, byte[] pixels, ref BitmapHeader header, int usage);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr handle);
}
