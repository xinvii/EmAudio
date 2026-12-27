using System;
using System.Drawing;
using System.Threading;
using System.Windows;

/// <summary>
/// Lets the tray icon look like Windows' own sound icon: a speaker that shows whether the output device is
/// muted, silent, low or high. It asks for the volume on a thread of its own, as anything can change it.
/// </summary>
sealed class SystemSoundIcon : IDisposable
{
    const int Pause = 200;

    static readonly QuickArt[] Looks = { QuickArt.SoundMuted, QuickArt.SoundOff, QuickArt.SoundLow, QuickArt.SoundHigh };

    /// <summary>The space that the loud speaker takes, which is the largest of them.</summary>
    static readonly Rect Space = QuickArt.SoundHigh.Bounds;

    readonly Func<IAudio> openAudio;
    readonly Action<int> changed;
    readonly ManualResetEvent stop = new ManualResetEvent(false);
    readonly Thread thread;

    /// <param name="openAudio">Called on the thread, which needs an object of its own.</param>
    /// <param name="shown">The look that is shown now, or -1.</param>
    /// <param name="changed">Called on the thread with the new look.</param>
    public SystemSoundIcon(Func<IAudio> openAudio, int shown, Action<int> changed)
    {
        this.openAudio = openAudio;
        this.changed = changed;
        thread = new Thread(() => Work(shown)) { IsBackground = true, Name = "Sound icon" };
        thread.Start();
    }

    /// <summary>Which look belongs to a volume from 0 to 1. The panel changes its speaker at the same volumes.</summary>
    public static int LookFor(float level, bool muted)
    {
        double percent = Math.Round(level * 100);
        return muted ? 0 : percent <= 0 ? 1 : percent < 50 ? 2 : 3;
    }

    public static int Read(IAudio audio)
    {
        string device = audio.GetDefaultId(Flow.Output);
        if (device == null) return 0;
        var (level, muted) = audio.GetVolume(device);
        return LookFor(level, muted);
    }

    public static Icon Draw(int look, int size) => NetworkIcon.Draw(Looks[look], size, Space);

    void Work(int shown)
    {
        IAudio audio = null;
        do
        {
            try
            {
                if (audio == null) audio = openAudio();
                int look = Read(audio);
                if (look == shown) continue;
                shown = look;
                changed(look);
            }
            catch (Exception) { } // the device can vanish at any time; the next reading finds another
        }
        while (!stop.WaitOne(Pause));
    }

    public void Dispose()
    {
        stop.Set();
        thread.Join(1000);
    }
}
