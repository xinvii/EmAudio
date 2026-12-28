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

    public override string ToString() => $"类={Kind} 标识={Id} 名称={Name.Replace("\r", " ").Replace("\n", " / ")} 位置={Area.X},{Area.Y} {Area.Width}x{Area.Height}";
}

static class SystemIcons
{
    static readonly string[] NetworkWords = { "网络", "以太网", "WLAN", "Wi-Fi", "Internet", "Network", "Ethernet" };
    static readonly string[] SoundWords = { "音量", "扬声器", "声音", "耳机", "静音", "Volume", "Speaker", "Headphone", "Sound" };
    static readonly string[] BatteryWords = { "电池", "电量", "Battery" };

    /// <summary>Everything on the taskbars. Slow, and not to be called from a thread that shows windows.</summary>
    public static List<TaskbarItem> Read()
    {
        var items = new List<TaskbarItem>();
        var automation = new CUIAutomation();
        var cache = automation.CreateCacheRequest();
        cache.AddProperty(30005); // Name
        cache.AddProperty(30011); // AutomationId
        cache.AddProperty(30012); // ClassName
        cache.AddProperty(30001); // BoundingRectangle
        cache.TreeFilter = automation.RawViewCondition; // with the parts inside a button
        foreach (var taskbar in Taskbars())
        {
            var found = automation.ElementFromHandle(taskbar)?.FindAllBuildCache(TreeScope.TreeScope_Descendants, automation.CreateTrueCondition(), cache);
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
        foreach (var item in items.Where(i => IsWindowsOwn(i) && i.Area.Width > 0 && i.Area.Height > 0))
        {
            bool network = Has(item, NetworkWords), sound = Has(item, SoundWords);
            if (network && sound) shared.Add(item);
            else if (network || sound) areas.Add(new IconArea { Target = network ? Target.Network : Target.Sound, Area = item.Area, Exact = true });
        }
        foreach (var button in shared)
        {
            // Parts of this button that Windows describes one by one are better than a share of it.
            if (areas.Any(a => a.Exact && a.Target == Target.Network && button.Area.Contains(a.Area)) &&
                areas.Any(a => a.Exact && a.Target == Target.Sound && button.Area.Contains(a.Area))) continue;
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

    static bool Has(TaskbarItem item, string[] words) => words.Any(w => item.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);

    static IEnumerable<IntPtr> Taskbars()
    {
        foreach (var kind in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, kind, null); window != IntPtr.Zero; window = FindWindowEx(IntPtr.Zero, window, kind, null))
                yield return window;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
}
