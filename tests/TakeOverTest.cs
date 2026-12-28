using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

/// <summary>Taking over Windows' icons, with a window that passes for the taskbar and the real mouse and keyboard.</summary>
static class TakeOverTest
{
    static int bad;
    static readonly List<string> reached = new List<string>(); // what the taskbar still got

    static void Is(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
        if (!ok) bad++;
    }

    static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static TaskbarItem Item(string name, int x, int y, int width, int height, string id = "SystemTrayIcon") =>
        new TaskbarItem { Kind = "SystemTray.AccentButton", Id = id, Name = name, Area = new Rectangle(x, y, width, height) };

    static string Found(params TaskbarItem[] items) => string.Join(" ", SystemIcons.Find(items).Select(a => $"{a.Target}:{a.Area.X},{a.Area.Y},{a.Area.Width}x{a.Area.Height}"));

    static void Names()
    {
        // As read on a computer with Windows 11 26H2.
        var own = Item("扬声器：50%", 10, 0, 36, 48, "NotifyItemIcon");
        string both = "Network:100,0,36x48 Sound:136,0,36x48";
        Is(Found(own, Item("任务栏输入指示 英语模式", 60, 0, 36, 48), Item("网络 网络 2\nInternet 访问", 100, 0, 36, 48), Item("音量 远程音频: 100%", 136, 0, 36, 48), Item("时钟 上午 7:53", 172, 0, 85, 48)) == both, "two buttons");
        Is(Found(Item("网络 Sound Bar\nInternet 访问", 100, 0, 36, 48), Item("音量 Network Audio: 50%", 136, 0, 36, 48)) == both, "names that mislead");
        Is(Found(Item("麦克风 网络会议 正在使用你的麦克风", 60, 0, 36, 48)) == "", "another icon that mentions the network");
        Is(Found(Item("Network Home\nInternet access", 100, 0, 36, 48), Item("Volume Speakers: 50%", 136, 0, 36, 48)) == both, "English");
        Is(Found(Item("网络 家 Internet 访问 音量 扬声器: 50%", 100, 0, 72, 48)) == both, "one button for both");
        Is(Found(Item("网络 家 音量 扬声器: 50% 电池 80%", 100, 0, 108, 48)) == "Network:100,0,36x48 Sound:136,0,72x48", "one button with the battery");
        Is(Found(Item("网络 家 音量 扬声器: 50%", 0, 900, 48, 80)) == "Network:0,900,48x40 Sound:0,940,48x40", "one button on a taskbar at the side");
        Is(Found(own) == "", "nothing but programs");
    }

    static void Mouse(int x, int y, int down, int up)
    {
        SetCursorPos(x, y);
        mouse_event(1, 0, 0, 0, IntPtr.Zero);
        Pump(60);
        mouse_event(down, 0, 0, 0, IntPtr.Zero);
        Pump(60);
        mouse_event(up, 0, 0, 0, IntPtr.Zero);
        Pump(700);
    }

    static void Left(int x) => Mouse(x, 720, 2, 4);
    static void Right(int x) => Mouse(x, 720, 8, 16);

    static void WinA()
    {
        const int Up = 2;
        keybd_event(0x5B, 0, 1, IntPtr.Zero);
        keybd_event((byte)'A', 0, 0, IntPtr.Zero);
        keybd_event((byte)'A', 0, Up, IntPtr.Zero);
        keybd_event(0x5B, 0, Up | 1, IntPtr.Zero);
        Pump(700);
    }

    public static int Run()
    {
        Names();
        UiLanguage.Chosen = "zh";
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var call = new WindowCall((window, message, w, l) =>
        {
            if (message == 0x202 || message == 0x205) reached.Add((message == 0x202 ? "left " : "right ") + ((int)l & 0xffff));
            return DefWindowProc(window, message, w, l);
        });
        var kind = new WindowKind { Call = call, Name = "Shell_TrayWnd", Back = (IntPtr)6 };
        // On a thread of its own, as the real taskbar belongs to another program.
        var bar = new System.Threading.Thread(() =>
        {
            RegisterClass(ref kind);
            CreateWindowEx(0x08000008, "Shell_TrayWnd", "", unchecked((int)0x90000000), 0, 700, 900, 48, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Forms.Application.Run();
        }) { IsBackground = true };
        bar.Start();
        var icons = new List<IconArea> { new IconArea { Target = Target.Network, Area = new Rectangle(600, 700, 36, 48) }, new IconArea { Target = Target.Sound, Area = new Rectangle(636, 700, 36, 48) } };
        const int Network = 618, Sound = 654, Elsewhere = 100;

        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.txt");
        var settings = new Settings(file);
        Is(!settings.TakesOver && !settings.HidesOwnIcons, "off at first");
        IconTakeOver takeOver = null;
        var brightness = new FakeBrightness();
        using (var tray = new Tray(new Fake(), brightness, settings, () => { }, null, null, () => takeOver?.Update()))
        using (var network = new NetworkIcon(new FakeQuick(), settings, new FakeNotices(), () => { }, () => { }))
        using (takeOver = new IconTakeOver(settings, tray, network, () => icons))
        {
            T Of<T>(object from, string name) => (T)from.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(from);
            var sound = Of<PopupWindow>(tray, "popup");
            var quick = Of<QuickWindow>(network, "window");
            var ownSound = Of<Forms.NotifyIcon>(tray, "icon");
            var ownNetwork = Of<Forms.NotifyIcon>(network, "icon");
            ContextMenu Menu(object of) => Of<ContextMenu>(of, "opened");
            string Open() => (sound.IsVisible ? "sound " : "") + (quick.IsVisible ? "quick " : "") + (Menu(tray)?.IsOpen == true ? "soundmenu " : "") + (Menu(network)?.IsOpen == true ? "networkmenu " : "");
            Pump(1500);

            Left(Network);
            Is(Open() == "" && reached.Count == 1, "off: Windows gets the click");
            reached.Clear();

            // Turned on in the menu.
            var menu = new TrayMenu(new Fake(), brightness, settings, () => { }, () => { }, () => { }, null, () => takeOver.Update()).Open();
            Pump(300);
            var items = ((MenuItem)menu.Items[2]).Items.OfType<MenuItem>().ToDictionary(i => ((TextBlock)i.Header).Text);
            MenuItem take = items["接管系统图标"], hide = items["隐藏自身图标"];
            void Tap(MenuItem item) { item.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent)); Pump(500); }
            Is(!take.IsChecked && !hide.IsEnabled, "both unticked, the second greyed out");
            Tap(take);
            Is(take.IsChecked && hide.IsEnabled && settings.TakesOver, "ticked");
            menu.IsOpen = false;
            Pump(600);

            Left(Network);
            Is(Open() == "quick ", "left on the network: " + Open());
            Is(GetForegroundWindow() == new WindowInteropHelper(quick).Handle, "it has the focus");
            Left(Network);
            Is(Open() == "", "again closes it: " + Open());
            Left(Sound);
            Is(Open() == "sound ", "left on the sound: " + Open());
            Left(Network);
            Is(Open() == "quick ", "from one to the other: " + Open());
            Right(Sound);
            Is(Open() == "soundmenu ", "right on the sound: " + Open());
            Right(Network);
            Is(Open() == "networkmenu ", "right on the network: " + Open());
            Left(Sound);
            Is(Open() == "sound ", "a left click closes the menu: " + Open());
            WinA();
            Is(Open() == "quick ", "Win+A: " + Open());
            WinA();
            Is(Open() == "", "Win+A again: " + Open());
            Is(reached.Count == 0, "Windows got none of it: " + string.Join(", ", reached));
            Left(Elsewhere);
            Right(Elsewhere);
            Is(string.Join(", ", reached) == $"left {Elsewhere}, right {Elsewhere}", "the rest of the taskbar works: " + string.Join(", ", reached));
            reached.Clear();

            Is(ownSound.Visible && ownNetwork.Visible, "own icons are there");
            Tap(hide);
            Is(!ownSound.Visible && !ownNetwork.Visible && hide.IsChecked, "own icons are hidden");
            var saved = new Settings(file);
            Is(saved.TakesOver && saved.HidesOwnIcons, "both are saved");
            icons = new List<IconArea>();
            Pump(5000);
            SetCursorPos(300, 720);
            mouse_event(1, 0, 0, 0, IntPtr.Zero);
            Pump(12500);
            Is(ownSound.Visible && ownNetwork.Visible, "Windows' icons gone: own ones come back");
            icons = new List<IconArea> { new IconArea { Target = Target.Network, Area = new Rectangle(500, 700, 36, 48) }, new IconArea { Target = Target.Sound, Area = new Rectangle(536, 700, 36, 48) } };
            Pump(2600);
            Is(!ownSound.Visible, "found again: hidden again");
            reached.Clear();
            Left(518);
            Is(Open() == "quick " && reached.Count == 0, "the new place counts: " + Open());
            Left(518);
            Tap(take);
            Is(ownSound.Visible && ownNetwork.Visible && !hide.IsEnabled, "turned off: own icons are there");
            Left(518);
            Is(Open() == "" && reached.Count == 1, "turned off: Windows gets the click");
        }
        GC.KeepAlive(call);
        Console.WriteLine("bad " + bad);
        return bad;
    }

    delegate IntPtr WindowCall(IntPtr window, int message, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowKind { public int Style; public WindowCall Call; public int More, MoreStill; public IntPtr Program, Icon, Cursor, Back; public string Menu, Name; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WindowKind kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int more, string kind, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr program, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
}
