using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main()
    {
        Settings.TakeOverOldName();
        var settings = new Settings(Settings.DefaultPath);
        UiLanguage.Chosen = settings.Language;
        using (new Mutex(true, "EmAudio.SingleInstance", out bool first))
        {
            if (!first)
            {
                MessageBox.Show(UiLanguage.Text("EmAudio 已经在运行，请在任务栏上的时钟旁边找它的图标。", "EmAudio is already running. Look for its icon next to the clock on the taskbar."), "EmAudio");
                return;
            }
            Settings.RefreshLoginEntry();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // Windows fades menus in, and while that lasts the texts behind them show through.
            app.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true; // one failed click shouldn't take the tray icon away
                MessageBox.Show(UiLanguage.Text("出错了：", "Something went wrong: ") + e.Exception.Message, "EmAudio");
            };
            using (var brightness = new WindowsBrightness(Settings.DefaultPath + ".checking-monitors"))
            {
                NetworkIcon network = null;
                IconTakeOver takeOver = null;
                using (var tray = new Tray(new WindowsAudio(), brightness, settings, app.Shutdown, () => network?.ShowOrHide(), new WindowsMedia(), () => takeOver?.Update()))
                using (network = new NetworkIcon(new WindowsQuickSettings(settings), settings, new WindowsNotices(), app.Shutdown, tray.ShowAbout))
                using (takeOver = new IconTakeOver(settings, tray, network)) app.Run();
            }
        }
    }
}

/// <summary>The icon next to the clock. Left click opens the panel, right click a small menu.</summary>
sealed class Tray : IDisposable
{
    readonly IAudio audio;
    readonly Settings settings;
    readonly PopupWindow popup;
    readonly TrayMenu menu;
    readonly Forms.NotifyIcon icon;
    readonly TrayWheel wheel;
    AboutWindow about;
    System.Windows.Controls.ContextMenu opened;
    DateTime tooltipReadAt;
    bool closing, tooltipWaits;
    Icon plainIcon; // null while the icon is live
    LiveIcon live; // null while it isn't
    SystemSoundIcon sound; // null while the icon isn't the system's
    int iconSize;

    public Tray(IAudio audio, IBrightness brightness, Settings settings, Action exit, Action showNetwork = null, IMedia media = null, Action takeOver = null)
    {
        this.audio = audio;
        this.settings = settings;
        popup = new PopupWindow(audio, brightness, settings, media);

        menu = new TrayMenu(audio, brightness, settings, DrawIcon, ShowAbout, exit, showNetwork, takeOver);
        icon = new Forms.NotifyIcon { Text = "EmAudio" };
        DrawIcon();
        icon.Visible = true;
        icon.MouseDown += (s, e) => closing = popup.IsVisible || DateTime.UtcNow - popup.ClosedAt < TimeSpan.FromMilliseconds(500);
        icon.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) OnClick(); };
        icon.MouseUp += (s, e) =>
        {
            if (e.Button != Forms.MouseButtons.Right) return;
            OpenMenu(TrayWheel.AreaOf(icon));
        };
        wheel = new TrayWheel(() => TrayWheel.AreaOf(icon));
        wheel.Turned += ChangeVolume;
        icon.MouseMove += (s, e) =>
        {
            wheel.MouseIsOver();
            UpdateTooltip();
        };
        popup.Dispatcher.BeginInvoke(new Action(popup.WarmUp), DispatcherPriority.ApplicationIdle);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    void OnClick()
    {
        // Pressing the button on the icon already closes an open panel by taking the focus away,
        // so what the click means is decided at the press. Otherwise the panel would open again.
        if (closing) popup.HidePanel();
        else popup.ShowPanel();
    }

    /// <summary>Opens the panel, or closes an open one, for a click that didn't take the focus from it. Returns the panel if it opens.</summary>
    public Window Toggle()
    {
        if (popup.IsVisible)
        {
            popup.HidePanel();
            return null;
        }
        popup.ShowPanel();
        return popup;
    }

    /// <summary>Hides the panel before a menu opens. Hiding it later would take the focus from the menu and close it.</summary>
    public void HidePanel() => popup.HideAtOnce();

    /// <summary>Opens the menu over the icon that was clicked.</summary>
    public void OpenMenu(Rectangle? over)
    {
        HidePanel();
        opened = menu.Open(over);
    }

    public void CloseMenu()
    {
        if (opened != null) opened.IsOpen = false;
        opened = null;
    }

    /// <summary>To be called when the panel may open soon.</summary>
    public void Expect() => popup.Expect();

    public void HideIcon(bool hide)
    {
        if (icon.Visible == hide) icon.Visible = !hide;
    }

    public void ShowAbout()
    {
        if (about == null)
        {
            about = new AboutWindow(settings.SetLanguage, Updates.FindNewestAsync);
            about.Closed += (s, e) => about = null;
            about.Show();
        }
        about.Activate();
    }

    void ChangeVolume(int notches)
    {
        try
        {
            string id = audio.GetDefaultId(Flow.Output);
            if (id == null) return;
            double percent = Math.Round(audio.GetVolume(id).Level * 100) + notches * 2; // as the wheel does in the panel
            audio.SetVolume(id, (float)(Math.Max(0, Math.Min(100, percent)) / 100));
        }
        catch (Exception) { } // the device can vanish at any time; the tooltip then says so
        popup.ShowVolume();
        // Reading the device names takes a while, so the tooltip comes after drawing the slider,
        // and only once for several steps of the wheel.
        if (tooltipWaits) return;
        tooltipWaits = true;
        popup.Dispatcher.BeginInvoke(new Action(() =>
        {
            tooltipWaits = false;
            ShowTooltip();
        }), DispatcherPriority.Background);
    }

    void UpdateTooltip()
    {
        if (DateTime.UtcNow - tooltipReadAt < TimeSpan.FromSeconds(1)) return;
        ShowTooltip();
        popup.Expect(); // the mouse is on the icon, so a click may follow
    }

    /// <summary>Shows the output device and its volume.</summary>
    void ShowTooltip()
    {
        tooltipReadAt = DateTime.UtcNow;
        string name, volume = "";
        try
        {
            string id = audio.GetDefaultId(Flow.Output);
            name = audio.List(Flow.Output).FirstOrDefault(d => d.Id == id)?.Name ?? UiLanguage.Text("没有可用的输出设备", "No output device available");
            if (id != null)
            {
                var (level, muted) = audio.GetVolume(id);
                volume = UiLanguage.Text("：", ": ") + Math.Round(level * 100) + "%" + (muted ? UiLanguage.Text("（已静音）", " (muted)") : "");
            }
        }
        catch (Exception)
        {
            name = "EmAudio";
        }
        int room = 63 - volume.Length; // NotifyIcon allows 63 characters
        icon.Text = (name.Length > room ? name.Substring(0, room - 1) + "…" : name) + volume;
    }

    void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        popup.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Forms.SystemInformation.SmallIconSize.Width != iconSize) DrawIcon();
        }));
    }

    /// <summary>Draws the icon anew, in the size that the taskbar asks for and the colours that the user chose.</summary>
    void DrawIcon()
    {
        iconSize = Forms.SystemInformation.SmallIconSize.Width;
        double loudness = live?.Loudness ?? 0;
        live?.Dispose();
        live = null;
        sound?.Dispose();
        sound = null;
        Icon old = plainIcon;
        plainIcon = null;
        if (settings.LiveIcon)
        {
            using (var mark = ReadImage("tray-dark.png"))
                live = new LiveIcon(icon, new LevelIcon(mark, iconSize, Color.White), audio.OpenAnother, () => settings.LiveIconFollowsVolume, loudness);
        }
        else if (settings.SystemSoundIcon)
        {
            int look = 0;
            try { look = SystemSoundIcon.Read(audio); }
            catch (Exception) { } // the thread tries again
            icon.Icon = plainIcon = SystemSoundIcon.Draw(look, iconSize);
            SystemSoundIcon mine = null;
            mine = sound = new SystemSoundIcon(audio.OpenAnother, look, next => popup.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (sound != mine) return; // the user chose another icon meanwhile
                var last = plainIcon;
                icon.Icon = plainIcon = SystemSoundIcon.Draw(next, iconSize);
                last?.Dispose();
            })));
        }
        else
        {
            using (var mark = ReadImage(settings.ColouredIcon ? "tray-light.png" : "tray-dark.png")) plainIcon = LevelIcon.Scale(mark, iconSize);
            icon.Icon = plainIcon;
        }
        old?.Dispose();
    }

    static Bitmap ReadImage(string name)
    {
        using (var file = typeof(Tray).Assembly.GetManifestResourceStream(name))
        using (var image = Image.FromStream(file)) return new Bitmap(image);
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        wheel.Dispose();
        live?.Dispose();
        sound?.Dispose();
        sound = null;
        icon.Visible = false;
        icon.Dispose();
        plainIcon?.Dispose();
    }

}
