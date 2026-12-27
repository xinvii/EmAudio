using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Forms = System.Windows.Forms;

/// <summary>
/// Lets the tray icon show how loud the output device is. It works on a thread of its own, because the
/// taskbar can take a while to accept a picture, and the panel must not stand still for that.
/// </summary>
sealed class LiveIcon : IDisposable
{
    // The taskbar has no use for more pictures a second; in silence it is enough to notice the next sound soon.
    const int Lively = 66, Quiet = 200;

    readonly Forms.NotifyIcon icon;
    readonly Func<IAudio> openAudio;
    readonly Func<bool> followsVolume;
    readonly LevelIcon pictures;
    readonly Forms.NativeWindow window;
    readonly IconData target;
    readonly FieldInfo shownIcon;
    readonly ManualResetEvent stop = new ManualResetEvent(false);
    readonly Thread thread;

    /// <summary>What is shown at this moment.</summary>
    public int Picture { get; private set; }

    /// <summary>How loud it was at the last reading, from 0 to 1.</summary>
    public double Loudness { get; private set; }

    /// <param name="openAudio">Called on the thread, which needs an object of its own.</param>
    /// <param name="followsVolume">Whether the system volume limits how far the green goes.</param>
    /// <param name="loudness">Where to begin.</param>
    public LiveIcon(Forms.NotifyIcon icon, LevelIcon pictures, Func<IAudio> openAudio, Func<bool> followsVolume, double loudness)
    {
        this.icon = icon;
        this.pictures = pictures;
        this.openAudio = openAudio;
        this.followsVolume = followsVolume;
        Loudness = loudness;
        Picture = LevelIcon.PictureFor(loudness);
        icon.Icon = pictures[Picture];

        // Windows knows the icon by a window and a number that NotifyIcon keeps to itself.
        object Field(string name) => FieldOf(name)?.GetValue(icon);
        shownIcon = FieldOf("icon");
        window = Field("window") as Forms.NativeWindow;
        if (Field("id") is int id) target = new IconData { Size = Marshal.SizeOf(typeof(IconData)), Id = id, Flags = HasIcon };
        thread = new Thread(Work) { IsBackground = true, Name = "Tray icon" };
        thread.Start();
    }

    static FieldInfo FieldOf(string name) => typeof(Forms.NotifyIcon).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

    void Work()
    {
        try
        {
            var audio = openAudio();
            string device = null;
            DateTime readAt = DateTime.UtcNow, deviceReadAt = DateTime.MinValue;
            while (!stop.WaitOne(Loudness > 0 ? Lively : Quiet))
            {
                var now = DateTime.UtcNow;
                double passed = Math.Max(0, Math.Min((now - readAt).TotalSeconds, 0.3));
                readAt = now;
                float peak = 0;
                try
                {
                    if (now - deviceReadAt >= TimeSpan.FromSeconds(0.5))
                    {
                        deviceReadAt = now;
                        device = audio.GetDefaultId(Flow.Output);
                    }
                    peak = ReadPeak(audio, device);
                }
                catch (Exception) { device = null; } // it can vanish at any time
                Loudness = PeakBar.Step(Loudness, peak, passed);
                // Every change makes the taskbar draw, so only when it can be seen.
                int next = LevelIcon.PictureFor(Loudness);
                if (next == Picture) continue;
                if (Show(pictures[next])) Picture = next; // or it is tried again
            }
        }
        finally { pictures.Dispose(); }
    }

    float ReadPeak(IAudio audio, string device)
    {
        float peak = device == null ? 0 : audio.ReadPeak(device);
        if (peak <= 0) return 0;
        // The device tells how loud the programs are together, before its own volume.
        var (level, muted) = audio.GetVolume(device);
        return muted ? 0 : followsVolume() ? peak * level : peak;
    }

    /// <summary>Returns whether the taskbar accepted the picture.</summary>
    bool Show(Icon picture)
    {
        if (window == null || target == null) return false;
        // NotifyIcon sends its picture again with every new tooltip, so it has to know the current one.
        shownIcon?.SetValue(icon, picture);
        target.Window = window.Handle; // it is only made when the icon is first shown
        target.Icon = picture.Handle;
        return Shell_NotifyIcon(Modify, target);
    }

    /// <summary>Stops following the sound. The caller then gives the tray icon another picture.</summary>
    public void Dispose()
    {
        stop.Set();
        thread.Join(1000); // no longer, in case the taskbar hangs
    }

    const int Modify = 1, HasIcon = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    sealed class IconData
    {
        public int Size;
        public IntPtr Window;
        public int Id, Flags, Message;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public int InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    static extern bool Shell_NotifyIcon(int message, IconData data);
}
