using System;
using System.Collections.Generic;
using System.Threading;

/// <summary>
/// Reads how loud devices and programs are on a thread of its own. The panel only picks up the latest
/// values, so its pictures never wait for Windows' sound service.
/// </summary>
sealed class PeakReader
{
    const int Pause = 10; // milliseconds between two readings

    readonly Lazy<IAudio> audio;
    readonly object gate = new object();
    string[] devices = { }, apps = { };
    bool started;
    volatile Dictionary<string, float> devicePeaks = new Dictionary<string, float>(), appPeaks = new Dictionary<string, float>();

    /// <param name="audio">Only used on background threads.</param>
    public PeakReader(Lazy<IAudio> audio) => this.audio = audio;

    /// <summary>Says what to read from now on. Nothing is read, and no time used, while both are empty.</summary>
    public void Follow(string[] devices, string[] apps)
    {
        lock (gate)
        {
            this.devices = devices;
            this.apps = apps;
            if (devices.Length + apps.Length == 0) return;
            if (!started) new Thread(Work) { IsBackground = true, Name = "Peaks" }.Start();
            started = true;
            Monitor.Pulse(gate);
        }
    }

    public float OfDevice(string id) => devicePeaks.TryGetValue(id, out float peak) ? peak : 0;
    public float OfApp(string id) => appPeaks.TryGetValue(id, out float peak) ? peak : 0;

    void Work()
    {
        while (true)
        {
            string[] devicesNow, appsNow;
            lock (gate)
            {
                while (devices.Length + apps.Length == 0)
                {
                    devicePeaks = appPeaks = new Dictionary<string, float>(); // or the old ones would show for a moment next time
                    Monitor.Wait(gate);
                }
                devicesNow = devices;
                appsNow = apps;
            }
            devicePeaks = Read(devicesNow, id => audio.Value.ReadPeak(id));
            appPeaks = Read(appsNow, id => audio.Value.Apps.ReadPeak(id));
            Thread.Sleep(Pause);
        }
    }

    static Dictionary<string, float> Read(string[] ids, Func<string, float> read)
    {
        var peaks = new Dictionary<string, float>();
        foreach (string id in ids)
        {
            try { peaks[id] = read(id); }
            catch (Exception) { peaks[id] = 0; } // it can vanish at any time
        }
        return peaks;
    }
}
