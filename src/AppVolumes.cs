using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

/// <summary>One program in the volume mixer. A program with several audio streams is one entry.</summary>
sealed class AppVolume
{
    /// <summary>Tells the entries apart: "system" for Windows' own sounds, otherwise made from the program's path.</summary>
    public string Id;
    public bool IsSystem => Id == AppVolumes.SystemId;
    public string Name;
    // For finding the icon. The paths are null when unknown.
    public string ExePath, IconPath;
    public uint ProcessId;
    public float Level;
    public bool Muted;
}

interface IAppVolumes
{
    List<AppVolume> List();
    void SetLevel(string id, float level);
    void SetMuted(string id, bool muted);
    /// <summary>How loud a program is at this moment, from 0 to 1, before its volume is applied. Quick enough to ask many times a second.</summary>
    float ReadPeak(string id);
}

/// <summary>Reads and changes the volume of each program, on every playback device.</summary>
sealed class AppVolumes : IAppVolumes
{
    public const string SystemId = "system";
    const int Expired = 2;

    readonly Func<IEnumerable<IAudioSessionManager2>> openManagers;
    readonly AppNames names;
    /// <summary>The meters of each program's streams as last listed, because finding the streams takes too long to do for every reading.</summary>
    volatile Dictionary<string, List<IAudioMeterInformation>> meters = new Dictionary<string, List<IAudioMeterInformation>>();

    public AppVolumes(AppNames names, Func<IEnumerable<IAudioSessionManager2>> openManagers)
    {
        this.names = names;
        this.openManagers = openManagers;
    }

    public List<AppVolume> List()
    {
        var programs = Sessions().GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).ToList();
        meters = programs.ToDictionary(group => group.Key, group => group.Select(s => s.Volume).OfType<IAudioMeterInformation>().ToList());
        return programs
            .Select(group =>
            {
                var volumes = group.Select(s => Read(s.Volume)).ToList();
                return new AppVolume
                {
                    Id = group.Key,
                    Name = group.First().Name,
                    ExePath = group.First().ExePath,
                    IconPath = group.First().IconPath,
                    ProcessId = group.First().ProcessId,
                    Level = volumes.Max(v => v.Level),
                    Muted = volumes.All(v => v.Muted),
                };
            })
            .OrderBy(app => app.Id != SystemId) // Windows' own sounds first, as in its mixer
            .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public float ReadPeak(string id)
    {
        if (!meters.TryGetValue(id, out var streams)) return 0;
        // A stream that has ended since the list was read answers with an error.
        return streams.Select(meter => meter.GetPeakValue(out float peak) < 0 ? 0 : peak).DefaultIfEmpty().Max();
    }

    public void SetLevel(string id, float level) =>
        Each(id, volume => Marshal.ThrowExceptionForHR(volume.SetMasterVolume(level, IntPtr.Zero)));

    public void SetMuted(string id, bool muted) =>
        Each(id, volume => Marshal.ThrowExceptionForHR(volume.SetMute(muted, IntPtr.Zero)));

    void Each(string id, Action<ISimpleAudioVolume> change)
    {
        foreach (var session in Sessions().Where(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)).ToList())
            change(session.Volume);
    }

    static (float Level, bool Muted) Read(ISimpleAudioVolume volume)
    {
        Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out var level));
        Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
        return (level, muted);
    }

    IEnumerable<(string Id, string Name, string ExePath, string IconPath, uint ProcessId, ISimpleAudioVolume Volume)> Sessions()
    {
        var titles = AppNames.WindowTitles();
        foreach (var manager in openManagers())
        {
            Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out var sessions));
            Marshal.ThrowExceptionForHR(sessions.GetCount(out int count));
            for (int i = 0; i < count; i++)
            {
                // A session can end between counting and opening it.
                if (sessions.GetSession(i, out var session) < 0) continue;
                var control = (IAudioSessionControl2)session;
                if (control.GetState(out int state) < 0 || state == Expired) continue;
                var volume = (ISimpleAudioVolume)session;

                if (control.IsSystemSoundsSession() == 0)
                {
                    yield return (SystemId, UiLanguage.Text("系统声音", "System sounds"), null, null, 0, volume);
                    continue;
                }
                // GetProcessId reports streams shared by several processes with a success code other than 0.
                if (control.GetProcessId(out uint processId) < 0 || processId == 0) continue;
                string path = ProcessPath.Read(processId);
                if (control.GetIconPath(out string icon) < 0) icon = null;
                string given = control.GetDisplayName(out string text) < 0 ? null : AppNames.OfSession(text);
                titles.TryGetValue(processId, out string title);

                // The processes of one program are one entry, unless Windows shows them under names of their own:
                // one service process can play several devices, and each window of a program can be another process.
                string id = path ?? "pid:" + processId;
                if (given != null) id += "|" + given;
                else if (title != null) id += "|" + processId;
                yield return (id, given ?? names.OfProgram(processId, path, title), path, icon, processId, volume);
            }
        }
    }
}
