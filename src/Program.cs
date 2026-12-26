using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main()
    {
        using (new Mutex(true, "EmAudio.SingleInstance", out bool first))
        {
            if (!first)
            {
                MessageBox.Show("EmAudio 已经在运行，请在任务栏右侧找它的图标。", "EmAudio");
                return;
            }
            Settings.TakeOverOldName();
            Settings.RefreshLoginEntry();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true; // one failed click shouldn't take the tray icon away
                MessageBox.Show("出错了：" + e.Exception.Message, "EmAudio");
            };
            using (new Tray(new WindowsAudio(), new Settings(Settings.DefaultPath), app.Shutdown)) app.Run();
        }
    }
}

/// <summary>The icon next to the clock. Left click opens the panel, right click a small menu.</summary>
sealed class Tray : IDisposable
{
    readonly IAudio audio;
    readonly PopupWindow popup;
    readonly TrayMenu menu;
    readonly Forms.NotifyIcon icon;
    readonly TrayWheel wheel;
    AboutWindow about;
    DateTime tooltipReadAt;
    bool closing;

    public Tray(IAudio audio, Settings settings, Action exit)
    {
        this.audio = audio;
        popup = new PopupWindow(audio, settings);

        menu = new TrayMenu(audio, settings, ShowAbout, exit);
        icon = new Forms.NotifyIcon { Text = "EmAudio" };
        DrawIcon();
        icon.Visible = true;
        icon.MouseDown += (s, e) => closing = popup.IsVisible || DateTime.UtcNow - popup.ClosedAt < TimeSpan.FromMilliseconds(500);
        icon.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Toggle(); };
        icon.MouseUp += (s, e) =>
        {
            if (e.Button != Forms.MouseButtons.Right) return;
            popup.HideAtOnce(); // hiding it later would take the focus from the menu and close it
            menu.Open();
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

    void Toggle()
    {
        // Pressing the button on the icon already closes an open panel by taking the focus away,
        // so what the click means is decided at the press. Otherwise the panel would open again.
        if (closing) popup.HidePanel();
        else popup.ShowPanel();
    }

    void ShowAbout()
    {
        if (about == null)
        {
            about = new AboutWindow(() => Settings.StartsAtLogin, on => Settings.StartsAtLogin = on, Updates.FindNewestAsync);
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
        ShowTooltip();
    }

    void UpdateTooltip()
    {
        if (DateTime.UtcNow - tooltipReadAt >= TimeSpan.FromSeconds(1)) ShowTooltip();
    }

    /// <summary>Shows the output device and its volume.</summary>
    void ShowTooltip()
    {
        tooltipReadAt = DateTime.UtcNow;
        string name, volume = "";
        try
        {
            string id = audio.GetDefaultId(Flow.Output);
            name = audio.List(Flow.Output).FirstOrDefault(d => d.Id == id)?.Name ?? "没有可用的输出设备";
            if (id != null)
            {
                var (level, muted) = audio.GetVolume(id);
                volume = "：" + Math.Round(level * 100) + "%" + (muted ? "（已静音）" : "");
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
        if (e.Category == UserPreferenceCategory.General) popup.Dispatcher.BeginInvoke(new Action(DrawIcon));
    }

    void DrawIcon()
    {
        // Scaled to the size the taskbar asks for, in the colour that suits the taskbar.
        int size = Forms.SystemInformation.SmallIconSize.Width;
        using (var file = typeof(Tray).Assembly.GetManifestResourceStream(Theme.Read().Light ? "tray-light.png" : "tray-dark.png"))
        using (var mark = Image.FromStream(file))
        using (var bitmap = new Bitmap(size, size))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(mark, 0, 0, size, size);
            IntPtr handle = bitmap.GetHicon();
            var old = icon.Icon;
            using (var borrowed = Icon.FromHandle(handle)) icon.Icon = (Icon)borrowed.Clone();
            old?.Dispose();
            DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        wheel.Dispose();
        icon.Visible = false;
        icon.Dispose();
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);
}
