using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// Reads which spatial sound format a playback device uses. Windows lets only the format's own
/// app change it, so changing it is left to the Windows settings page.
/// </summary>
static class SpatialSound
{
    static readonly Dictionary<string, string> Names = new Dictionary<string, string>
    {
        ["WindowsSonic"] = "Windows Sonic for Headphones",
        ["DolbyAtmosForHeadphones"] = "Dolby Atmos for Headphones",
        ["DolbyAtmosForHomeTheater"] = "Dolby Atmos for home theater",
        ["DolbyAtmosForSpeakers"] = "Dolby Atmos for built-in speakers",
        ["DTSHeadphoneX"] = "DTS Headphone:X",
        ["DTSXUltra"] = "DTS:X Ultra",
        ["DTSXForHomeTheater"] = "DTS:X for home theater",
    };

    public static string Describe(string deviceId)
    {
        try
        {
            // The Windows Runtime wants the device's interface path, which is built from its id.
            string path = @"\\?\SWD#MMDEVAPI#" + deviceId + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
            var type = Runtime("SpatialAudioDeviceConfiguration");
            object device = type.GetMethod("GetForDeviceId").Invoke(null, new object[] { path });
            if (!(bool)type.GetProperty("IsSpatialAudioSupported").GetValue(device)) return "此设备不支持";

            var format = Parse((string)type.GetProperty("DefaultSpatialAudioFormat").GetValue(device));
            if (format == Guid.Empty) return "关闭";

            var formats = Runtime("SpatialAudioFormatSubtype");
            foreach (var name in Names)
            {
                // Newer formats are missing from older versions of Windows.
                var property = formats.GetProperty(name.Key, BindingFlags.Public | BindingFlags.Static);
                if (property != null && Parse((string)property.GetValue(null)) == format) return name.Value;
            }
            return "其他音效";
        }
        catch (Exception)
        {
            return "无法读取";
        }
    }

    // Loaded by name, so the program needs no Windows SDK reference to build.
    static Type Runtime(string name) =>
        Type.GetType("Windows.Media.Audio." + name + ", Windows.Media, ContentType=WindowsRuntime", true);

    static Guid Parse(string text) => Guid.TryParse(text, out var guid) ? guid : Guid.Empty;
}
