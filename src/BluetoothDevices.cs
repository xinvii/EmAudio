using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

enum BluetoothKind { Other, Sound, Mouse, Keyboard, Phone }

sealed class BluetoothPeer
{
    /// <summary>What Windows calls the device as a whole, whichever kinds of Bluetooth it uses.</summary>
    public Guid Container;
    public string Name;
    public bool Connected;
    public BluetoothKind Kind;
    /// <summary>Whether it plays or records sound. Only these can be connected and disconnected by a program.</summary>
    public bool HasSound;
}

/// <summary>The paired Bluetooth devices.</summary>
static class BluetoothDevices
{
    const string Connected = "System.Devices.Aep.IsConnected", ContainerId = "System.Devices.Aep.ContainerId", Category = "System.Devices.Aep.Category",
        Major = "System.Devices.Aep.Bluetooth.Cod.Major", Minor = "System.Devices.Aep.Bluetooth.Cod.Minor";

    public static List<BluetoothPeer> List()
    {
        var found = new List<DeviceInformation>();
        foreach (string selector in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) })
            found.AddRange(Runtime.Wait(DeviceInformation.FindAllAsync(selector, new[] { Connected, ContainerId, Category, Major, Minor }, DeviceInformationKind.AssociationEndpoint)));
        var sounds = BluetoothSound.Containers();
        return found.Where(device => !string.IsNullOrWhiteSpace(device.Name))
            .GroupBy(device => Read(device, ContainerId) is Guid id && id != Guid.Empty ? id.ToString() : device.Id)
            .Select(same => Join(same.ToList(), sounds))
            .OrderByDescending(peer => peer.Connected).ThenBy(peer => peer.Name, StringComparer.CurrentCulture).ToList();
    }

    static BluetoothPeer Join(List<DeviceInformation> same, HashSet<Guid> sounds)
    {
        var container = same.Select(device => Read(device, ContainerId)).OfType<Guid>().FirstOrDefault();
        var kind = same.Select(KindOf).FirstOrDefault(k => k != BluetoothKind.Other);
        bool sound = sounds.Contains(container);
        return new BluetoothPeer
        {
            Container = container,
            Name = same[0].Name,
            Connected = same.Any(device => Read(device, Connected) is bool connected && connected),
            Kind = kind == BluetoothKind.Other && sound ? BluetoothKind.Sound : kind,
            HasSound = sound,
        };
    }

    static object Read(DeviceInformation device, string property) => device.Properties.TryGetValue(property, out object value) ? value : null;

    static BluetoothKind KindOf(DeviceInformation device)
    {
        int Number(string property) => Read(device, property) is IConvertible value ? Convert.ToInt32(value) : 0;
        string categories = Read(device, Category) is IEnumerable<string> names ? string.Join(" ", names) : "";
        return KindOf(Number(Major), Number(Minor), categories);
    }

    /// <summary>Reads the class that a device tells about itself, or else the categories that Windows puts it into.</summary>
    internal static BluetoothKind KindOf(int major, int minor, string categories)
    {
        const int Phone = 2, Sound = 4, Peripheral = 5, Keyboard = 0x10, Pointer = 0x20; // from the Bluetooth assigned numbers
        if (major == Phone) return BluetoothKind.Phone;
        if (major == Sound) return BluetoothKind.Sound;
        if (major == Peripheral && (minor & Keyboard) != 0) return BluetoothKind.Keyboard;
        if (major == Peripheral && (minor & Pointer) != 0) return BluetoothKind.Mouse;
        bool Has(string part) => categories.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        if (Has("Audio")) return BluetoothKind.Sound;
        if (Has("Keyboard")) return BluetoothKind.Keyboard;
        if (Has("Mouse") || Has("Input.")) return BluetoothKind.Mouse;
        return Has("Phone") ? BluetoothKind.Phone : BluetoothKind.Other;
    }
}

/// <summary>Connects and disconnects Bluetooth headphones and speakers through their sound driver, whose interface is documented.</summary>
static class BluetoothSound
{
    const int EveryState = 0xF, BothFlows = 2;

    /// <summary>The devices that the sound driver knows, also while they aren't connected.</summary>
    public static HashSet<Guid> Containers()
    {
        var containers = new HashSet<Guid>();
        foreach (var (container, control) in Controls())
        {
            containers.Add(container);
            Marshal.ReleaseComObject(control);
        }
        return containers;
    }

    public static void Connect(Guid container, bool connect)
    {
        const int Reconnect = 0, Disconnect = 1, Get = 1;
        int result = -1;
        // A headset can have several, for music and for calls.
        foreach (var (id, control) in Controls())
        {
            if (id == container)
            {
                var property = new KsProperty { Set = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"), Id = connect ? Reconnect : Disconnect, Flags = Get };
                int answer = control.KsProperty(ref property, Marshal.SizeOf(property), IntPtr.Zero, 0, out _);
                if (result < 0) result = answer;
            }
            Marshal.ReleaseComObject(control);
        }
        if (result < 0) throw new InvalidOperationException(UiLanguage.Text("蓝牙设备没有响应。", "The Bluetooth device didn't respond."));
    }

    static IEnumerable<(Guid, IKsControl)> Controls()
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        if (devices.EnumAudioEndpoints(BothFlows, EveryState, out var list) != 0 || list.GetCount(out uint count) != 0) yield break;
        for (uint i = 0; i < count; i++)
        {
            if (list.Item(i, out var device) != 0) continue;
            var control = ControlOf(devices, device);
            if (control != null) yield return (ContainerOf(device), control);
        }
    }

    /// <summary>The control of the Bluetooth driver behind a sound device, or null when it has another driver.</summary>
    static IKsControl ControlOf(IMMDeviceEnumerator devices, IMMDevice device)
    {
        var topologyId = typeof(IDeviceTopology).GUID;
        const int InProcess = 1;
        if (device.Activate(ref topologyId, InProcess, IntPtr.Zero, out object topology) != 0
            || ((IDeviceTopology)topology).GetConnector(0, out var connector) != 0
            || connector.GetConnectedTo(out var other) != 0
            || ((IPart)other).GetTopologyObject(out var driver) != 0
            || driver.GetDeviceId(out string id) != 0
            || id == null || id.IndexOf(@"\\?\bth", StringComparison.OrdinalIgnoreCase) < 0
            || devices.GetDevice(id, out var filter) != 0) return null;
        var controlId = typeof(IKsControl).GUID;
        return filter.Activate(ref controlId, InProcess, IntPtr.Zero, out object control) == 0 ? (IKsControl)control : null;
    }

    static Guid ContainerOf(IMMDevice device)
    {
        const ushort VT_CLSID = 72;
        if (device.OpenPropertyStore(0, out var store) != 0) return Guid.Empty;
        var key = new PropertyKey { Format = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), Id = 2 };
        if (store.GetValue(ref key, out var value) != 0) return Guid.Empty;
        try { return value.Type == VT_CLSID ? (Guid)Marshal.PtrToStructure(value.Pointer, typeof(Guid)) : Guid.Empty; }
        finally { PropVariantClear(ref value); }
    }

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);
}

[StructLayout(LayoutKind.Sequential)]
struct KsProperty
{
    public Guid Set;
    public int Id, Flags;
}

[ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IKsControl
{
    [PreserveSig] int KsProperty(ref KsProperty property, int size, IntPtr data, int dataSize, out int returned);
    // The other methods aren't used.
}

[ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceTopology
{
    [PreserveSig] int GetConnectorCount(out uint count);
    [PreserveSig] int GetConnector(uint index, out IConnector connector);
    [PreserveSig] int GetSubunitCount(out uint count);
    [PreserveSig] int GetSubunit(uint index, out IntPtr subunit);
    [PreserveSig] int GetPartById(uint id, out IntPtr part);
    [PreserveSig] int GetDeviceId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IConnector
{
    [PreserveSig] int GetType(out int type);
    [PreserveSig] int GetDataFlow(out int flow);
    [PreserveSig] int ConnectTo(IntPtr connector);
    [PreserveSig] int Disconnect();
    [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
    [PreserveSig] int GetConnectedTo(out IConnector connector);
}

// Only GetTopologyObject is called; the entries before it keep it at the right position in the vtable.
[ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPart
{
    void GetName();
    void GetLocalId();
    void GetGlobalId();
    void GetPartType();
    void GetSubType();
    void GetControlInterfaceCount();
    void GetControlInterface();
    void EnumPartsIncoming();
    void EnumPartsOutgoing();
    [PreserveSig] int GetTopologyObject(out IDeviceTopology topology);
}
