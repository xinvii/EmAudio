using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

sealed class AudioDevice
{
    public string Id;
    public string Name;
    public DeviceKind Kind;
}

enum DeviceKind { Speaker, Headphones, Display, Microphone }

/// <summary>Playback or recording; the values are Windows' EDataFlow.</summary>
enum Flow { Output = 0, Input = 1 }

interface IAudio
{
    /// <summary>Devices that are connected and enabled.</summary>
    List<AudioDevice> List(Flow flow);
    /// <summary>Id of the default device, or null when there is none.</summary>
    string GetDefaultId(Flow flow);
    void SetDefault(Flow flow, string id);
    /// <summary>Volume (0 to 1) and mute state of the given device.</summary>
    (float Level, bool Muted) GetVolume(string id);
    void SetVolume(string id, float level);
    void SetMuted(string id, bool muted);
    /// <summary>
    /// How loud a device is at this moment, from 0 to 1. Quick enough to ask many times a second.
    /// A microphone answers 0 unless some program is recording from it, because this doesn't switch it on.
    /// </summary>
    float ReadPeak(string id);
    /// <summary>Gives a background thread an object of its own, because Windows' sound objects belong to the kind of thread that made them.</summary>
    IAudio OpenAnother();
    /// <summary>The programs that are playing or ready to play sound, for the volume mixer.</summary>
    IAppVolumes Apps { get; }
    /// <summary>The spatial sound formats that a playback device can use, "off" first. Empty when it supports none.</summary>
    List<SpatialFormat> ListSpatialFormats(string id);
    /// <summary>The spatial sound format chosen for a playback device; an empty id means off.</summary>
    Guid GetSpatialFormat(string id);
    Task SetSpatialFormatAsync(string id, Guid format);
}

sealed class WindowsAudio : IAudio
{
    const int StateActive = 1;
    const int NotFound = unchecked((int)0x80070490);
    static readonly Role[] Roles = { Role.Console, Role.Multimedia, Role.Communications };

    readonly IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();

    readonly Dictionary<string, (IAudioMeterInformation Meter, LiveMeter Filter)> meters = new Dictionary<string, (IAudioMeterInformation, LiveMeter)>();
    readonly Stopwatch clock = Stopwatch.StartNew();

    public IAppVolumes Apps { get; }

    readonly AppNames names;

    public WindowsAudio() : this(new AppNames()) { }

    WindowsAudio(AppNames names)
    {
        this.names = names;
        Apps = new AppVolumes(names, () => List(Flow.Output).Select(d => (IAudioSessionManager2)Open(d.Id, typeof(IAudioSessionManager2))));
    }

    public IAudio OpenAnother() => new WindowsAudio(names.ForReading());

    public List<AudioDevice> List(Flow flow)
    {
        var result = new List<AudioDevice>();
        Check(enumerator.EnumAudioEndpoints((int)flow, StateActive, out var devices));
        Check(devices.GetCount(out var count));
        for (uint i = 0; i < count; i++)
        {
            Check(devices.Item(i, out var device));
            Check(device.GetId(out var id));
            Check(device.OpenPropertyStore(0, out var store));
            result.Add(new AudioDevice { Id = id, Name = ReadName(store), Kind = flow == Flow.Input ? DeviceKind.Microphone : ReadKind(store) });
        }
        return result;
    }

    public string GetDefaultId(Flow flow) => GetDefaultId(flow, Role.Multimedia);

    string GetDefaultId(Flow flow, Role role)
    {
        int hr = enumerator.GetDefaultAudioEndpoint((int)flow, role, out var device);
        if (hr == NotFound) return null;
        Check(hr);
        Check(device.GetId(out var id));
        return id;
    }

    public void SetDefault(Flow flow, string id)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        foreach (var role in Roles) Check(policy.SetDefaultEndpoint(id, role));
        // Trust what Windows reports afterwards, not the calls' return codes.
        if (Roles.Any(role => GetDefaultId(flow, role) != id))
            throw new InvalidOperationException(UiLanguage.Text("Windows 没有接受这次切换。", "Windows did not accept the change."));
    }

    public (float Level, bool Muted) GetVolume(string id)
    {
        var volume = OpenVolume(id);
        Check(volume.GetMasterVolumeLevelScalar(out var level));
        Check(volume.GetMute(out var muted));
        return (level, muted);
    }

    public void SetVolume(string id, float level) => Check(OpenVolume(id).SetMasterVolumeLevelScalar(level, IntPtr.Zero));

    public void SetMuted(string id, bool muted) => Check(OpenVolume(id).SetMute(muted, IntPtr.Zero));

    public float ReadPeak(string id)
    {
        try
        {
            if (!meters.TryGetValue(id, out var meter)) meters[id] = meter = ((IAudioMeterInformation)Open(id, typeof(IAudioMeterInformation)), new LiveMeter());
            Check(meter.Meter.GetPeakValue(out float peak));
            return meter.Filter.Filter(peak, clock.ElapsedMilliseconds);
        }
        catch (Exception) // it was unplugged; it needs a new meter when it comes back
        {
            meters.Remove(id);
            return 0;
        }
    }

    IAudioEndpointVolume OpenVolume(string id) => (IAudioEndpointVolume)Open(id, typeof(IAudioEndpointVolume));

    object Open(string id, Type service)
    {
        const int CLSCTX_ALL = 23;
        Check(enumerator.GetDevice(id, out var device));
        var iid = service.GUID;
        Check(device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var instance));
        return instance;
    }

    public List<SpatialFormat> ListSpatialFormats(string id) => SpatialSound.List(id);
    public Guid GetSpatialFormat(string id) => SpatialSound.GetCurrent(id);
    public Task SetSpatialFormatAsync(string id, Guid format) => SpatialSound.SetAsync(id, format);

    static string ReadName(IPropertyStore store)
    {
        const ushort VT_LPWSTR = 31;
        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        Check(store.GetValue(ref key, out var value));
        try { return value.Type == VT_LPWSTR ? Marshal.PtrToStringUni(value.Pointer) : UiLanguage.Text("未命名设备", "Unnamed device"); }
        finally { PropVariantClear(ref value); }
    }

    static DeviceKind ReadKind(IPropertyStore store)
    {
        const ushort VT_UI4 = 19;
        const int Headphones = 3, Headset = 5, DigitalDisplay = 9;
        var key = new PropertyKey { Format = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), Id = 0 };
        Check(store.GetValue(ref key, out var value));
        try
        {
            switch (value.Type == VT_UI4 ? (int)value.Pointer.ToInt64() : 0)
            {
                case Headphones: case Headset: return DeviceKind.Headphones;
                case DigitalDisplay: return DeviceKind.Display;
                default: return DeviceKind.Speaker;
            }
        }
        finally { PropVariantClear(ref value); }
    }

    static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);
}
