using System;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

/// <summary>The mobile hotspot, which shares the present connection.</summary>
static class Hotspot
{
    public static TileState Read()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        if (profile == null) return new TileState(); // nothing to share, so it is off
        if (NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.DisabledByHardwareLimitation)
            return new TileState { Exists = false };
        return new TileState { On = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile).TetheringOperationalState == TetheringOperationalState.On };
    }

    public static void Set(bool on)
    {
        var profile = NetworkInformation.GetInternetConnectionProfile()
            ?? throw new InvalidOperationException(UiLanguage.Text("现在没有网络连接可以共享。", "There is no connection to share right now."));
        var manager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
        var result = Runtime.Wait(on ? manager.StartTetheringAsync() : manager.StopTetheringAsync(), 30);
        if (result.Status != TetheringOperationStatus.Success)
            throw new InvalidOperationException(UiLanguage.Text("移动热点没有切换成功", "Couldn't switch the mobile hotspot") + " (" + result.Status + ")");
    }
}
