using System;
using System.Linq;
using Windows.Devices.Radios;

/// <summary>The switches of the computer's Wi-Fi and Bluetooth.</summary>
static class Radios
{
    /// <summary>Whether it is on, or null when the computer has none.</summary>
    public static bool? IsOn(RadioKind kind) => Find(kind) is Radio radio ? radio.State == RadioState.On : (bool?)null;

    public static void Set(RadioKind kind, bool on)
    {
        var access = Runtime.Wait(Radio.RequestAccessAsync());
        var radio = Find(kind) ?? throw new InvalidOperationException(UiLanguage.Text("这台电脑没有这个设备。", "This computer doesn't have one."));
        if (access == RadioAccessStatus.Allowed) access = Runtime.Wait(radio.SetStateAsync(on ? RadioState.On : RadioState.Off));
        if (access != RadioAccessStatus.Allowed)
            throw new InvalidOperationException(UiLanguage.Text("Windows 不允许应用控制无线设备，请在“隐私和安全性 > 无线电收发器”里允许。",
                "Windows doesn't let apps control radios. Allow it under Privacy & security > Radios."));
    }

    static Radio Find(RadioKind kind) => Runtime.Wait(Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == kind);
}
