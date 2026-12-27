using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;

/// <summary>A Wi-Fi network in reach.</summary>
sealed class WlanNetwork
{
    public string Name;
    /// <summary>The name of the saved profile, or null for a network that was never used.</summary>
    public string Profile;
    public byte[] Ssid;
    /// <summary>From 0 to 100.</summary>
    public int Signal;
    public bool Connected, Secured;
    /// <summary>What a new profile calls its kind of security, or null when a password alone isn't enough.</summary>
    public string Authentication;
}

/// <summary>Finds and joins Wi-Fi networks with Windows' documented Native Wifi functions.</summary>
static class Wlan
{
    /// <summary>Thrown when Windows keeps the networks to itself, because they tell where the computer is.</summary>
    public sealed class NeedsLocationException : Exception { }

    /// <summary>The networks in reach, each once: the one in use first, then by signal.</summary>
    public static List<WlanNetwork> List()
    {
        using (var client = new Client())
            return client.Adapters().SelectMany(client.Networks).GroupBy(network => network.Name)
                .Select(same => Join(same.ToList()))
                .OrderByDescending(network => network.Connected).ThenByDescending(network => network.Signal).ToList();
    }

    /// <summary>Windows lists a network once for each profile and once without. Joins them into one.</summary>
    static WlanNetwork Join(List<WlanNetwork> same)
    {
        var best = same.OrderByDescending(network => network.Connected).ThenByDescending(network => network.Profile != null).ThenByDescending(network => network.Signal).First();
        best.Signal = same.Max(network => network.Signal);
        return best;
    }

    public static void Scan()
    {
        using (var client = new Client())
            foreach (var adapter in client.Adapters())
            {
                var id = adapter;
                Check(WlanScan(client.Handle, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
            }
        Thread.Sleep(3000); // the results come in little by little; Windows asks drivers to be done within 4 seconds
    }

    public static void Disconnect()
    {
        using (var client = new Client())
            foreach (var adapter in client.Adapters())
            {
                var id = adapter;
                Check(WlanDisconnect(client.Handle, ref id, IntPtr.Zero));
            }
    }

    /// <summary>Joins a network and waits until that has worked or failed.</summary>
    public static void Connect(string name, string password)
    {
        using (var client = new Client())
            foreach (var adapter in client.Adapters())
            {
                var found = client.Networks(adapter).Where(network => network.Name == name).ToList();
                if (found.Count == 0) continue;
                var target = Join(found);
                string profile = target.Profile;
                bool isNew = profile == null;
                if (isNew) profile = client.Save(adapter, target, password);
                bool connected = false;
                try { connected = client.Join(adapter, profile); }
                finally { if (!connected && isNew) client.Forget(adapter, profile); } // or Windows would go on trying a wrong password
                if (connected) return;
                throw new InvalidOperationException(password != null
                    ? UiLanguage.Text("没有连上，请检查密码。", "Couldn't connect. Check the password.")
                    : UiLanguage.Text("没有连上这个网络。", "Couldn't connect to this network."));
            }
        throw new InvalidOperationException(UiLanguage.Text("找不到这个网络了。", "This network is no longer in reach."));
    }

    /// <summary>The description of a network that Windows wants before it can join it.</summary>
    internal static string ProfileXml(string name, byte[] ssid, string authentication, string password)
    {
        string text = SecurityElement.Escape(name), hex = BitConverter.ToString(ssid).Replace("-", "");
        string key = password == null ? "" : "<sharedKey><keyType>" + (IsRawKey(password) ? "networkKey" : "passPhrase") + "</keyType><protected>false</protected><keyMaterial>" + SecurityElement.Escape(password) + "</keyMaterial></sharedKey>";
        // Windows reads the name as UTF-8, so it only goes with the bytes if they are that.
        string ssidName = Encoding.UTF8.GetBytes(name).SequenceEqual(ssid) ? "<name>" + text + "</name>" : "";
        string encryption = authentication == "open" ? "none" : "AES";
        return "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">"
            + "<name>" + text + "</name><SSIDConfig><SSID><hex>" + hex + "</hex>" + ssidName + "</SSID></SSIDConfig>"
            + "<connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security><authEncryption>"
            + "<authentication>" + authentication + "</authentication><encryption>" + encryption + "</encryption><useOneX>false</useOneX></authEncryption>"
            + key + "</security></MSM></WLANProfile>";
    }

    /// <summary>
    /// The name that a network's bytes stand for. Nothing tells how they are encoded: most are UTF-8, but older
    /// routers in China use GBK. Chinese text in GBK is hardly ever valid UTF-8, so that is tried first.
    /// </summary>
    /// <param name="system">What Windows uses for programs without Unicode.</param>
    internal static string NameOf(byte[] ssid, Encoding system)
    {
        const int Gb18030 = 54936; // GBK and more
        // A code page for western languages can read any bytes, though as the wrong letters.
        int own = system.IsSingleByte && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? Gb18030 : system.CodePage;
        foreach (int page in new[] { Encoding.UTF8.CodePage, own, Gb18030 })
        {
            try { return Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(ssid); }
            catch (DecoderFallbackException) { }
        }
        return Encoding.UTF8.GetString(ssid);
    }

    /// <summary>Whether it is the key itself, as 64 hexadecimal digits, and not a password.</summary>
    static bool IsRawKey(string password) => password.Length == 64 && password.All(Uri.IsHexDigit);

    static string AuthenticationOf(int algorithm)
    {
        switch (algorithm)
        {
            case 1: return "open";
            case 4: return "WPAPSK";
            case 7: return "WPA2PSK";
            case 9: return "WPA3SAE";
            case 10: return "OWE";
            default: return null; // needs a user name or a certificate, or is long out of use
        }
    }

    static void Check(int error)
    {
        const int AccessDenied = 5;
        if (error == AccessDenied) throw new NeedsLocationException();
        if (error != 0) throw new Win32Exception(error);
    }

    sealed class Client : IDisposable
    {
        public readonly IntPtr Handle;

        public Client() => Check(WlanOpenHandle(2, IntPtr.Zero, out _, out Handle));

        public void Dispose() => WlanCloseHandle(Handle, IntPtr.Zero);

        public List<Guid> Adapters()
        {
            const int Size = 532; // an id, a description of 256 characters and a state
            Check(WlanEnumInterfaces(Handle, IntPtr.Zero, out var list));
            try
            {
                return Enumerable.Range(0, Marshal.ReadInt32(list))
                    .Select(i => (Guid)Marshal.PtrToStructure(list + 8 + i * Size, typeof(Guid))).ToList();
            }
            finally { WlanFreeMemory(list); }
        }

        public List<WlanNetwork> Networks(Guid adapter)
        {
            int size = Marshal.SizeOf(typeof(AvailableNetwork));
            Check(WlanGetAvailableNetworkList(Handle, ref adapter, 0, IntPtr.Zero, out var list));
            try
            {
                return Enumerable.Range(0, Marshal.ReadInt32(list))
                    .Select(i => (AvailableNetwork)Marshal.PtrToStructure(list + 8 + i * size, typeof(AvailableNetwork)))
                    .Where(network => network.SsidLength > 0 && network.BssType == Infrastructure) // no hidden ones, which have no name
                    .Select(Read).ToList();
            }
            finally { WlanFreeMemory(list); }
        }

        static WlanNetwork Read(AvailableNetwork network)
        {
            const int IsConnected = 1, HasProfile = 2;
            var ssid = network.Ssid.Take((int)Math.Min(32, network.SsidLength)).ToArray();
            return new WlanNetwork
            {
                Name = NameOf(ssid, Encoding.Default),
                Ssid = ssid,
                Profile = (network.Flags & HasProfile) != 0 ? network.ProfileName : null,
                Signal = network.Signal,
                Connected = (network.Flags & IsConnected) != 0,
                Secured = network.Secured && network.Authentication != 10, // OWE is encrypted, but asks for nothing
                Authentication = AuthenticationOf(network.Authentication),
            };
        }

        /// <summary>Saves a profile for a new network and returns its name.</summary>
        public string Save(Guid adapter, WlanNetwork network, string password)
        {
            const int AllUsers = 0, ForUser = 2;
            if (network.Authentication == null) throw new InvalidOperationException(UiLanguage.Text("这个网络只能在 Windows 设置里连接。", "This network can only be joined in the Windows settings."));
            string profile = ProfileXml(network.Name, network.Ssid, network.Authentication, network.Secured ? password : null);
            int error = WlanSetProfile(Handle, ref adapter, AllUsers, profile, null, false, IntPtr.Zero, out _);
            if (error == 5) error = WlanSetProfile(Handle, ref adapter, ForUser, profile, null, false, IntPtr.Zero, out _);
            if (error == 1206) throw new InvalidOperationException(UiLanguage.Text("密码的格式不对，应为 8 到 63 个字符。", "That can't be the password. It has 8 to 63 characters."));
            if (error != 0) throw new Win32Exception(error);
            return network.Name;
        }

        public void Forget(Guid adapter, string profile) => WlanDeleteProfile(Handle, ref adapter, profile, IntPtr.Zero);

        /// <summary>Joins the network of a saved profile. Returns whether that has worked.</summary>
        public bool Join(Guid adapter, string profile)
        {
            const int Connected = 1, Disconnected = 4;
            var how = new ConnectionParameters { Profile = profile, BssType = Infrastructure };
            Check(WlanConnect(Handle, ref adapter, ref how, IntPtr.Zero));
            Thread.Sleep(500); // until then it can still be in the network before
            var end = DateTime.UtcNow.AddSeconds(25);
            int idle = 0;
            while (DateTime.UtcNow < end)
            {
                int state = StateOf(adapter, out string current);
                if (state == Connected && current == profile) return true;
                idle = state == Disconnected ? idle + 1 : 0;
                if (idle >= 8) return false; // it has given up
                Thread.Sleep(250);
            }
            return false;
        }

        int StateOf(Guid adapter, out string profile)
        {
            const int CurrentConnection = 7;
            profile = null;
            if (WlanQueryInterface(Handle, ref adapter, CurrentConnection, IntPtr.Zero, out _, out var data, IntPtr.Zero) != 0) return 4; // not connected to anything
            try
            {
                profile = Marshal.PtrToStringUni(data + 8); // after the state and the way it was joined
                return Marshal.ReadInt32(data);
            }
            finally { WlanFreeMemory(data); }
        }
    }

    const int Infrastructure = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct AvailableNetwork
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProfileName;
        public uint SsidLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Ssid;
        public int BssType, BssCount;
        public int Connectable, Reason, PhyTypeCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public int[] PhyTypes;
        public int MorePhyTypes, Signal;
        [MarshalAs(UnmanagedType.Bool)] public bool Secured;
        public int Authentication, Cipher, Flags, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ConnectionParameters
    {
        public int Mode; // 0: by profile
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public IntPtr Ssid, Stations;
        public int BssType, Flags;
    }

    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version, IntPtr reserved, out int negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanGetAvailableNetworkList(IntPtr handle, ref Guid adapter, int flags, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr handle, ref Guid adapter, IntPtr ssid, IntPtr data, IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern int WlanConnect(IntPtr handle, ref Guid adapter, ref ConnectionParameters how, IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern int WlanDisconnect(IntPtr handle, ref Guid adapter, IntPtr reserved);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanSetProfile(IntPtr handle, ref Guid adapter, int flags, string xml, string security, bool overwrite, IntPtr reserved, out int reason);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanDeleteProfile(IntPtr handle, ref Guid adapter, string profile, IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr handle, ref Guid adapter, int what, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
}
