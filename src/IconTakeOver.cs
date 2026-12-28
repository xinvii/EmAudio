using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

/// <summary>
/// Has Windows' own network and sound icons, and Win+A, open this program's panels and menus, if the user wants that.
/// Nothing in Windows is changed: clicks on the icons are kept from it while the program runs.
/// </summary>
sealed class IconTakeOver : IDisposable
{
    readonly Settings settings;
    readonly Tray tray;
    readonly NetworkIcon network;
    readonly Func<List<IconArea>> locate;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    InputTakeOver input;
    Finder finder;

    /// <param name="locate">Finds Windows' icons. Called on another thread. Without it, the real ones are looked for.</param>
    public IconTakeOver(Settings settings, Tray tray, NetworkIcon network, Func<List<IconArea>> locate = null)
    {
        this.locate = locate ?? SystemIcons.Locate;
        this.settings = settings;
        this.tray = tray;
        this.network = network;
        Update();
    }

    /// <summary>To be called when the settings changed.</summary>
    public void Update()
    {
        if (settings.TakesOver && input == null)
        {
            var mine = input = new InputTakeOver();
            input.Clicked += (icon, button) => Later(mine, () => OnClick(icon, button));
            input.WinA += () => Later(mine, () => Open(network.Toggle));
            finder = new Finder(locate, mine.SetAreas, () => Later(mine, ShowOwnIcons));
            var finding = finder;
            input.Hovered += icon =>
            {
                finding.LookNow(); // the icons move when others come and go
                if (icon?.Target == Target.Sound) Later(mine, tray.Expect);
            };
        }
        else if (!settings.TakesOver) Stop();
        ShowOwnIcons();
    }

    void Later(InputTakeOver from, Action action) => dispatcher.BeginInvoke(new Action(() =>
    {
        if (input == from) action(); // and not turned off meanwhile
    }));

    void ShowOwnIcons()
    {
        // As long as Windows' icons aren't found, this program's own are the only way in.
        bool hide = settings.TakesOver && settings.HidesOwnIcons && finder?.Found == true;
        tray.HideIcon(hide);
        network.HideIcon(hide);
    }

    void OnClick(IconArea icon, Forms.MouseButtons button)
    {
        bool sound = icon.Target == Target.Sound;
        if (button == Forms.MouseButtons.Left) Open(sound ? (Func<Window>)tray.Toggle : network.Toggle);
        else
        {
            CloseMenus();
            // An open panel would take the focus back from the menu while it closes.
            tray.HidePanel();
            network.HidePanel();
            EarnForeground();
            if (sound) tray.OpenMenu(icon.Area);
            else network.OpenMenu(icon.Area);
        }
    }

    void Open(Func<Window> toggle)
    {
        CloseMenus();
        EarnForeground();
        var shown = toggle();
        if (shown == null) return;
        // Without the foreground, the panel wouldn't notice a click elsewhere and would stay open.
        var window = new WindowInteropHelper(shown).Handle;
        if (GetForegroundWindow() == window) return;
        EarnForeground();
        SetForegroundWindow(window);
    }

    // A menu closes at a click elsewhere, but doesn't get to know of one that was taken over.
    void CloseMenus()
    {
        tray.CloseMenu();
        network.CloseMenu();
        System.Windows.Input.Mouse.Capture(null); // closes the menus inside a panel
    }

    /// <summary>
    /// Windows gives the foreground only to the program that the last input was for, and a click that was taken over
    /// was for none. So this program makes an input itself: a movement of the mouse by nothing.
    /// </summary>
    static void EarnForeground() => mouse_event(1, 0, 0, 0, IntPtr.Zero);

    void Stop()
    {
        finder?.Dispose();
        input?.Dispose();
        finder = null;
        input = null;
    }

    public void Dispose() => Stop();

    [DllImport("user32.dll")] static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>
    /// Keeps track of where Windows' icons are, on a thread of its own. As Windows needs about a tenth of a second to tell, it is
    /// asked when the mouse comes to the taskbar, when the taskbar changes, and otherwise only every half a minute.
    /// </summary>
    sealed class Finder : IDisposable
    {
        const int Look = 2000, Settle = 200, Rarely = 30000, GiveUp = 10000;

        readonly Action<IconArea[], System.Drawing.Rectangle[]> tell;
        readonly Action changed;
        readonly Func<List<IconArea>> locate;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool stopped, asked, found;

        /// <summary>Whether both icons were found lately.</summary>
        public bool Found => found;

        public Finder(Func<List<IconArea>> locate, Action<IconArea[], System.Drawing.Rectangle[]> tell, Action changed)
        {
            this.locate = locate;
            this.tell = tell;
            this.changed = changed;
            var thread = new Thread(Work) { IsBackground = true, Name = "Taskbar" };
            thread.SetApartmentState(ApartmentState.MTA); // as Windows asks of programs that read others' windows
            thread.Start();
        }

        public void LookNow()
        {
            asked = true;
            wake.Set();
        }

        void Work()
        {
            var icons = new List<IconArea>();
            var known = new Dictionary<IntPtr, System.Drawing.Rectangle>();
            DateTime readAt = DateTime.MinValue, foundAt = DateTime.MinValue;
            while (!stopped)
            {
                bool moving = false;
                try
                {
                    var taskbars = SystemIcons.Taskbars();
                    if (asked || icons.Count == 0 || !Same(taskbars, known) || DateTime.UtcNow - readAt > TimeSpan.FromMilliseconds(Rarely))
                    {
                        asked = false;
                        icons = locate();
                        known = SystemIcons.Taskbars();
                        moving = !Same(taskbars, known); // it was sliding in or out while it was read
                        readAt = DateTime.UtcNow;
                    }
                }
                catch (Exception) { icons = new List<IconArea>(); } // the taskbar can be gone for a moment
                if (stopped) return;
                tell(icons.ToArray(), known.Values.ToArray());

                bool both = icons.Any(i => i.Target == Target.Network) && icons.Any(i => i.Target == Target.Sound);
                if (both) foundAt = DateTime.UtcNow;
                bool next = both || found && DateTime.UtcNow - foundAt < TimeSpan.FromMilliseconds(GiveUp);
                if (next != found)
                {
                    found = next;
                    changed();
                }
                wake.WaitOne(moving ? Settle : Look);
            }
        }

        static bool Same(Dictionary<IntPtr, System.Drawing.Rectangle> one, Dictionary<IntPtr, System.Drawing.Rectangle> other) =>
            one.Count == other.Count && one.All(t => other.TryGetValue(t.Key, out var area) && area == t.Value);

        public void Dispose()
        {
            stopped = true;
            wake.Set();
        }
    }
}
