using System;
using System.Drawing;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

/// <summary>The second icon next to the clock, which shows the network. Left click opens the quick settings, right click a small menu.</summary>
sealed class NetworkIcon : IDisposable
{
    readonly IQuickSettings quick;
    readonly Settings settings;
    readonly QuickWindow window;
    readonly Forms.NotifyIcon icon;
    readonly DispatcherTimer refresh;
    Icon picture;
    string shown;
    bool closing, reading, readAgain, disposed, hidden;
    System.Windows.Controls.ContextMenu opened;
    readonly Action exit, about;

    public NetworkIcon(IQuickSettings quick, Settings settings, INotices notices, Action exit, Action about)
    {
        this.quick = quick;
        this.settings = settings;
        this.exit = exit;
        this.about = about;
        window = new QuickWindow(quick, settings, notices);
        icon = new Forms.NotifyIcon();
        window.FocusEnded += () => Announce(UiLanguage.Text("专注结束", "Focus is over"), UiLanguage.Text("专注时间到了，休息一下吧。", "Time is up. Take a break."));
        Show(new NetworkState());
        icon.MouseDown += (s, e) => closing = window.IsVisible || DateTime.UtcNow - window.ClosedAt < TimeSpan.FromMilliseconds(500);
        icon.MouseClick += (s, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            // Pressing the button on the icon already closes an open panel, so the press decides what the click means.
            if (closing) window.HidePanel();
            else window.ShowPanel();
        };
        icon.MouseUp += (s, e) =>
        {
            if (e.Button != Forms.MouseButtons.Right) return;
            OpenMenu(TrayWheel.AreaOf(icon));
        };
        window.Dispatcher.BeginInvoke(new Action(window.WarmUp), DispatcherPriority.ApplicationIdle);

        // Windows tells when a connection comes or goes, but not how strong the Wi-Fi is.
        refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
        refresh.Tick += (s, e) => Read();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        ShowOrHide();
    }

    /// <summary>Shows the icon if the user wants it.</summary>
    public void ShowOrHide()
    {
        icon.Visible = settings.ShowsNetwork && !hidden;
        refresh.IsEnabled = settings.ShowsNetwork;
        if (settings.ShowsNetwork) OnNetworkChanged(this, EventArgs.Empty);
        else window.HideAtOnce();
    }

    /// <summary>Hides the icon although the user wants it, because another one does its work.</summary>
    public void HideIcon(bool hide)
    {
        if (hidden == hide) return;
        hidden = hide;
        icon.Visible = settings.ShowsNetwork && !hidden;
    }

    /// <summary>Opens the quick settings, or closes them, for a click that didn't take the focus from them. Returns the panel if it opens.</summary>
    public Window Toggle()
    {
        if (window.IsVisible)
        {
            window.HidePanel();
            return null;
        }
        window.ShowPanel();
        return window;
    }

    /// <summary>Hides the panel before a menu opens. Hiding it later would take the focus from the menu and close it.</summary>
    public void HidePanel() => window.HideAtOnce();

    /// <summary>Opens the menu over the icon that was clicked.</summary>
    public void OpenMenu(Rectangle? over)
    {
        HidePanel();
        opened = NetworkMenu.Open(Open, about, exit, over);
    }

    public void CloseMenu()
    {
        if (opened != null) opened.IsOpen = false;
        opened = null;
    }

    void Announce(string title, string text)
    {
        const int Shown = 10000;
        bool lent = !icon.Visible; // only an icon that is there can announce something
        if (lent) icon.Visible = true;
        icon.ShowBalloonTip(Shown, title, text, Forms.ToolTipIcon.None);
        if (!lent) return;
        var after = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Shown) };
        after.Tick += (s, e) =>
        {
            after.Stop();
            if (!disposed) icon.Visible = settings.ShowsNetwork && !hidden;
        };
        after.Start();
    }

    // Always by way of the window's thread, also at the start, or what follows the reading would go on in the background.
    void OnNetworkChanged(object sender, EventArgs e) => window.Dispatcher.BeginInvoke(new Action(Read));

    void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) window.Dispatcher.BeginInvoke(new Action(Read)); // the taskbar can ask for another size
    }

    async void Open(string address)
    {
        try { await Task.Run(() => quick.Open(address)); }
        catch (Exception e) { System.Windows.MessageBox.Show(UiLanguage.Text("操作没有成功：", "That didn't work: ") + e.Message, "EmAudio"); }
    }

    async void Read()
    {
        if (!settings.ShowsNetwork) return;
        if (reading)
        {
            readAgain = true;
            return;
        }
        reading = true;
        NetworkState state = null;
        try { state = await Task.Run(quick.ReadNetwork); }
        catch (Exception) { } // the icon keeps what it showed
        reading = false;
        if (disposed) return;
        if (state != null) Show(state);
        if (!readAgain) return;
        readAgain = false;
        Read();
    }

    void Show(NetworkState state)
    {
        string text = Describe(state);
        icon.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text; // NotifyIcon allows 63 characters
        int size = Forms.SystemInformation.SmallIconSize.Width;
        string key = state.Kind + " " + state.Bars + " " + size;
        if (key == shown) return;
        shown = key;
        var old = picture;
        icon.Icon = picture = Draw(ArtOf(state), size);
        old?.Dispose();
    }

    static QuickArt ArtOf(NetworkState state)
    {
        switch (state.Kind)
        {
            case NetworkKind.Wifi: return QuickArt.Wifi(state.Bars);
            case NetworkKind.Wired: return QuickArt.Wired;
            default: return QuickArt.NoNetwork;
        }
    }

    static string Describe(NetworkState state)
    {
        if (state.Kind == NetworkKind.None) return UiLanguage.Text("未连接网络", "Not connected");
        string access = state.HasInternet ? UiLanguage.Text("Internet 访问", "Internet access") : UiLanguage.Text("无法访问 Internet", "No internet access");
        string name = string.IsNullOrEmpty(state.Name) ? UiLanguage.Text("网络", "Network") : state.Name;
        int room = 62 - access.Length;
        return (name.Length > room ? name.Substring(0, room - 1) + "…" : name) + "\n" + access;
    }

    /// <summary>The longer side of what is drawn, in an icon of 16.</summary>
    const double Extent = 14;

    /// <summary>
    /// Draws the icon in white, like the other one, on nothing. What is drawn is 14 of the icon's 16 wide or high,
    /// in the middle. Icons that take each other's place pass the space that all of them take, so that none jumps.
    /// </summary>
    internal static Icon Draw(QuickArt art, int size, Rect? space = null)
    {
        var bounds = space ?? art.Bounds;
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            // Whole pixels, so that the outer edges are sharp.
            double extent = size - 2 * Math.Round(size * (16 - Extent) / 32);
            double scale = extent / Math.Max(bounds.Width, bounds.Height);
            context.PushTransform(new MatrixTransform(scale, 0, 0, scale,
                size / 2.0 - scale * (bounds.X + bounds.Width / 2), size / 2.0 - scale * (bounds.Y + bounds.Height / 2)));
            art.Draw(context, System.Windows.Media.Brushes.White);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var pixels = new int[size * size];
        bitmap.CopyPixels(pixels, size * 4, 0);
        // Everything in it is white, so only the opacity counts.
        for (int i = 0; i < pixels.Length; i++) pixels[i] |= 0xFFFFFF;
        return LevelIcon.ToIcon(pixels, size);
    }

    public void Dispose()
    {
        disposed = true;
        window.StopFocus();
        refresh.Stop();
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        icon.Visible = false;
        icon.Dispose();
        picture?.Dispose();
    }
}
