using System;
using System.Linq;
using System.Net.NetworkInformation;
using Windows.Networking.Connectivity;

/// <summary>Finds out how the computer is connected.</summary>
static class NetworkReader
{
    public static NetworkState Read()
    {
        try { return Profiles.Read(); }
        catch (Exception) { return ReadAdapters(); }
    }

    /// <summary>A simpler answer for when Windows has none.</summary>
    static NetworkState ReadAdapters()
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces().Where(a => a.OperationalStatus == OperationalStatus.Up
            && a.NetworkInterfaceType != NetworkInterfaceType.Loopback && a.NetworkInterfaceType != NetworkInterfaceType.Tunnel).FirstOrDefault(a => a.GetIPProperties().GatewayAddresses.Count > 0);
        if (adapter == null) return new NetworkState();
        bool wifi = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        return new NetworkState { Kind = wifi ? NetworkKind.Wifi : NetworkKind.Wired, Bars = wifi ? 4 : 0, Name = adapter.Name, HasInternet = true };
    }

    /// <summary>Apart from the rest, which must also work where Windows can't load this.</summary>
    static class Profiles
    {
        public static NetworkState Read()
        {
            const uint Ethernet = 6;
            var connected = NetworkInformation.GetConnectionProfiles().Where(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None).ToList();
            var profile = NetworkInformation.GetInternetConnectionProfile() ?? connected.FirstOrDefault();
            if (profile == null) return new NetworkState();
            bool internet = profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
            // Behind a VPN, the icon still shows how the computer itself is connected.
            if (!profile.IsWlanConnectionProfile && profile.NetworkAdapter?.IanaInterfaceType != Ethernet)
                profile = connected.FirstOrDefault(p => p.IsWlanConnectionProfile) ?? profile;
            return new NetworkState
            {
                Kind = profile.IsWlanConnectionProfile ? NetworkKind.Wifi : NetworkKind.Wired,
                Bars = profile.IsWlanConnectionProfile ? Math.Max(1, Math.Min(4, (int)(profile.GetSignalBars() ?? 4))) : 0,
                Name = profile.ProfileName,
                HasInternet = internet,
            };
        }
    }
}
