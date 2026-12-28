using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

enum Target { Network, Sound }

/// <summary>A place on the taskbar that belongs to one of Windows' own icons.</summary>
sealed class IconArea
{
    public Target Target;
    public Rectangle Area;
    /// <summary>Windows told where the icon is. Otherwise the place is a share of the button that holds all of them.</summary>
    public bool Exact;
}

/// <summary>One thing on the taskbar, as Windows describes it to screen readers.</summary>
sealed class TaskbarItem
{
    public string Name = "", Id = "", Kind = "";
    public Rectangle Area;
}

static class SystemIcons
{
    static readonly string[] NetworkWords = { "网络", "以太网", "WLAN", "Wi-Fi", "Internet", "Network", "Ethernet" };
    static readonly string[] SoundWords = { "音量", "扬声器", "声音", "耳机", "静音", "Volume", "Speaker", "Headphone", "Sound" };
    static readonly string[] BatteryWords = { "电池", "电量", "Battery" };

    /// <summary>Where the network and the sound icon are. Slow, and not to be called from a thread that shows windows.</summary>
    public static List<IconArea> Locate()
    {
        var found = Find(Read(false));
        // Where Windows describes the icons in another way, all that is on the taskbar has to be looked through.
        return found.Count > 0 ? found : Find(Read(true));
    }

    static List<TaskbarItem> Read(bool everything)
    {
        var items = new List<TaskbarItem>();
        var automation = new CUIAutomation();
        var cache = automation.CreateCacheRequest();
        cache.AddProperty(30005); // Name
        cache.AddProperty(30011); // AutomationId
        cache.AddProperty(30012); // ClassName
        cache.AddProperty(30001); // BoundingRectangle
        if (everything) cache.TreeFilter = automation.RawViewCondition; // with the parts inside a button
        var which = everything ? automation.CreateTrueCondition() : automation.CreatePropertyCondition(30011, "SystemTrayIcon");
        foreach (var taskbar in Taskbars().Keys)
        {
            var found = automation.ElementFromHandle(taskbar)?.FindAllBuildCache(TreeScope.TreeScope_Descendants, which, cache);
            if (found == null) continue;
            for (int i = 0; i < found.Length; i++)
            {
                var one = found.GetElement(i);
                var edges = one.CachedBoundingRectangle;
                items.Add(new TaskbarItem
                {
                    Name = one.CachedName ?? "",
                    Id = one.CachedAutomationId ?? "",
                    Kind = one.CachedClassName ?? "",
                    Area = Rectangle.FromLTRB(edges.left, edges.top, edges.right, edges.bottom),
                });
            }
        }
        return items;
    }

    /// <summary>Whether it is one of Windows' own icons and not the icon or the button of a program.</summary>
    public static bool IsWindowsOwn(TaskbarItem item) =>
        item.Id != "NotifyItemIcon" && !item.Kind.StartsWith("Taskbar.") && item.Kind.StartsWith("SystemTray.");

    /// <summary>Finds the network and the sound icon among what is on the taskbar.</summary>
    public static List<IconArea> Find(IEnumerable<TaskbarItem> items)
    {
        var areas = new List<IconArea>();
        var shared = new List<TaskbarItem>();
        var own = items.Where(i => IsWindowsOwn(i) && i.Area.Width > 0 && i.Area.Height > 0).ToList();
        // The names begin with what the icon is. After that come names that the user or a maker gave, which can hold any word.
        bool separate = own.Any(i => Starts(i, SoundWords));
        foreach (var item in own)
        {
            bool network = Starts(item, NetworkWords), sound = Starts(item, SoundWords);
            if (network && !separate && Has(item, SoundWords)) shared.Add(item);
            else if (network || sound) areas.Add(new IconArea { Target = network ? Target.Network : Target.Sound, Area = item.Area, Exact = true });
        }
        foreach (var button in shared)
        {
            if (areas.Any(a => !a.Exact && button.Area.IntersectsWith(a.Area))) continue; // the same button, described twice
            areas.RemoveAll(a => button.Area.Contains(a.Area));
            // Windows' order is network, sound, battery, from the left or from the top.
            int parts = Has(button, BatteryWords) ? 3 : 2;
            var whole = button.Area;
            bool upright = whole.Height > whole.Width;
            int length = upright ? whole.Height : whole.Width, first = length / parts;
            areas.Add(new IconArea { Target = Target.Network, Area = upright ? new Rectangle(whole.X, whole.Y, whole.Width, first) : new Rectangle(whole.X, whole.Y, first, whole.Height) });
            areas.Add(new IconArea { Target = Target.Sound, Area = upright ? new Rectangle(whole.X, whole.Y + first, whole.Width, length - first) : new Rectangle(whole.X + first, whole.Y, length - first, whole.Height) });
        }
        return areas;
    }

    static bool Starts(TaskbarItem item, string[] words) => words.Any(w => item.Name.StartsWith(w, StringComparison.OrdinalIgnoreCase));

    static bool Has(TaskbarItem item, string[] words) => words.Any(w => item.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);

    /// <summary>The taskbars' windows and where they are.</summary>
    public static Dictionary<IntPtr, Rectangle> Taskbars()
    {
        var taskbars = new Dictionary<IntPtr, Rectangle>();
        foreach (var kind in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, kind, null); window != IntPtr.Zero; window = FindWindowEx(IntPtr.Zero, window, kind, null))
                if (GetWindowRect(window, out var edges)) taskbars[window] = Rectangle.FromLTRB(edges.Left, edges.Top, edges.Right, edges.Bottom);
        return taskbars;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Edges { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr window, out Edges edges);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
}
