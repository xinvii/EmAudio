using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

/// <summary>A spatial sound format, such as Windows Sonic. An empty id means off.</summary>
sealed class SpatialFormat
{
    public Guid Id;
    public string Name;
}

/// <summary>
/// Reads and changes the spatial sound format of a playback device with Windows' own API. Its documentation
/// allows a change only to the app that owns the format, but Windows 11 also accepts it from other programs.
/// </summary>
static class SpatialSound
{
    static readonly Guid WindowsSonic = new Guid("B53D940C-B846-4831-9F76-D102B9B725A0");

    static readonly Dictionary<Guid, string> Names = new Dictionary<Guid, string>
    {
        [WindowsSonic] = "Windows Sonic for Headphones",
        [new Guid("1459AC38-3875-49BF-BB59-0FE80F4D395D")] = "Dolby Atmos for Headphones",
        [new Guid("A289735D-FA3E-4E35-9D7D-B6F896ACB2E7")] = "Dolby Atmos for home theater",
        [new Guid("4C81E564-C8EF-4AD9-9F2C-9EF995533790")] = "Dolby Atmos for built-in speakers",
        [new Guid("4444ACB0-8DC0-4C2C-A0D8-2C76DB470F86")] = "DTS Headphone:X",
        [new Guid("ADAFD3C6-AC4C-404A-836A-9615E9060564")] = "DTS:X Ultra",
        [new Guid("10201B4A-3322-4967-BF40-2CAA9BAFCA44")] = "DTS:X for home theater",
    };

    /// <summary>The formats that can be chosen for a device, "off" first. Empty when it supports none.</summary>
    public static List<SpatialFormat> List(string deviceId)
    {
        object device = Open(deviceId);
        var type = DeviceType;
        var formats = new List<SpatialFormat>();
        if (!(bool)type.GetProperty("IsSpatialAudioSupported").GetValue(device)) return formats;

        var isSupported = type.GetMethod("IsSpatialAudioFormatSupported");
        bool Supported(Guid id) => (bool)isSupported.Invoke(device, new object[] { Text(id) });

        formats.AddRange(ReadRecords(deviceId).Select(record => Parse(record, Supported)).Where(f => f != null));
        // Windows Sonic is part of Windows, so it is there even if the records can't be read.
        if (formats.All(f => f.Id != WindowsSonic) && Supported(WindowsSonic)) formats.Insert(0, Format(WindowsSonic));
        var current = Current(device);
        if (current != Guid.Empty && formats.All(f => f.Id != current)) formats.Add(Format(current));
        formats.Insert(0, Format(Guid.Empty));
        return formats.GroupBy(f => f.Id).Select(same => same.First()).ToList();
    }

    public static Guid GetCurrent(string deviceId) => Current(Open(deviceId));

    public static async Task SetAsync(string deviceId, Guid format)
    {
        object device = Open(deviceId);
        if (Current(device) == format) return; // setting it again would interrupt the sound
        object operation = DeviceType.GetMethod("SetDefaultSpatialAudioFormatAsync").Invoke(device, new object[] { Text(format) });

        var resultType = Runtime("SetDefaultSpatialAudioFormatResult");
        // The same as "await operation", which would need a Windows SDK reference to build.
        var asTask = Type.GetType("System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", true)
            .GetMethods().Single(m => m.Name == "AsTask" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
        var task = (Task)asTask.MakeGenericMethod(resultType).Invoke(null, new[] { operation });
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10))) != task) throw new TimeoutException(UiLanguage.Text("Windows 没有响应。", "Windows didn't respond."));
        await task;

        object result = task.GetType().GetProperty("Result").GetValue(task);
        int status = Convert.ToInt32(resultType.GetProperty("Status").GetValue(result));
        if (status != 0) throw new InvalidOperationException(Explain(status));
    }

    /// <summary>The meaning of Windows' SetDefaultSpatialAudioFormatStatus.</summary>
    static string Explain(int status)
    {
        switch (status)
        {
            case 1: return UiLanguage.Text("Windows 不允许从这里切换，请用系统声音设置。", "Windows doesn't allow switching from here. Use its sound settings.");
            case 2: return UiLanguage.Text("这个音效的许可已过期。", "This effect's license has expired.");
            case 3: return UiLanguage.Text("这个音效没有安装，或没有此设备的许可。", "This effect isn't installed or isn't licensed for this device.");
            case 4: return UiLanguage.Text("此设备不支持这个音效。", "This device doesn't support this effect.");
            default: return UiLanguage.Text("Windows 没能切换这个音效。", "Windows couldn't switch to this effect.");
        }
    }

    /// <summary>
    /// Reads one of the records in which Windows keeps the formats it offers for a device. Their layout is not
    /// documented: a name, and further on the format's id followed by a number that is 0 while it is not installed.
    /// </summary>
    internal static SpatialFormat Parse(byte[] record, Func<Guid, bool> isSupported)
    {
        const int nameAt = 8, usualIdAt = 776, idLength = 16;
        int at = -1;
        if (record.Length >= usualIdAt + idLength && IsFormat(IdAt(record, usualIdAt), isSupported)) at = usualIdAt;
        for (int i = nameAt; at < 0 && i + idLength <= record.Length; i += 4)
            if (Names.ContainsKey(IdAt(record, i)) && IsFormat(IdAt(record, i), isSupported)) at = i;
        if (at < 0) return null;

        int installedAt = at + idLength;
        if (record.Length >= installedAt + 4 && BitConverter.ToInt32(record, installedAt) == 0) return null;
        string name = Encoding.Unicode.GetString(record, nameAt, (at - nameAt) / 2 * 2).Split('\0')[0].Trim();
        return Format(IdAt(record, at), name);
    }

    static bool IsFormat(Guid id, Func<Guid, bool> isSupported) => id != Guid.Empty && isSupported(id);

    static Guid IdAt(byte[] record, int at)
    {
        var bytes = new byte[16];
        Array.Copy(record, at, bytes, 0, 16);
        return new Guid(bytes);
    }

    static SpatialFormat Format(Guid id, string windowsName = null) => new SpatialFormat
    {
        Id = id,
        Name = id == Guid.Empty ? UiLanguage.Text("关闭", "Off") : Names.TryGetValue(id, out var name) ? name : string.IsNullOrEmpty(windowsName) ? UiLanguage.Text("其他音效", "Other effect") : windowsName,
    };

    static List<byte[]> ReadRecords(string deviceId)
    {
        // A device's id is "{0.0.0.00000000}.{guid}", and its registry key is the last part.
        string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\" + deviceId.Substring(deviceId.LastIndexOf('.') + 1) + @"\Properties";
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var properties = machine.OpenSubKey(key))
        {
            if (properties == null) return new List<byte[]>();
            return properties.GetValueNames()
                .Where(name => name.StartsWith("{a45429a4-aa63-4480-b7f8-3f2552daee93}", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => properties.GetValue(name) as byte[]).Where(record => record != null).ToList();
        }
    }

    static Type DeviceType => Runtime("SpatialAudioDeviceConfiguration");

    static object Open(string deviceId)
    {
        // The Windows Runtime wants the device's interface path, which is built from its id.
        string path = @"\\?\SWD#MMDEVAPI#" + deviceId + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
        return DeviceType.GetMethod("GetForDeviceId").Invoke(null, new object[] { path });
    }

    // The format that was chosen. The active one can differ for a while.
    static Guid Current(object device) =>
        Guid.TryParse((string)DeviceType.GetProperty("DefaultSpatialAudioFormat").GetValue(device), out var id) ? id : Guid.Empty;

    static string Text(Guid id) => id.ToString("B").ToUpperInvariant();

    // Loaded by name, so the program needs no Windows SDK reference to build.
    static Type Runtime(string name) =>
        Type.GetType("Windows.Media.Audio." + name + ", Windows.Media, ContentType=WindowsRuntime", true);
}
