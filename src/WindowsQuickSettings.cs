using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Devices.Radios;

/// <summary>The quick settings of the real Windows.</summary>
sealed class WindowsQuickSettings : IQuickSettings
{
    /// <summary>A tile's reading, which can go on while the others are shown already.</summary>
    sealed class Reading
    {
        public Func<TileState> Read;
        public Task<TileState> Running;
        public TileState Last;
    }

    readonly Dictionary<Tile, Reading> readings = new Dictionary<Tile, Reading>
    {
        [Tile.Wlan] = new Reading { Read = () => OfRadio(RadioKind.WiFi) },
        [Tile.Bluetooth] = new Reading { Read = () => OfRadio(RadioKind.Bluetooth) },
        [Tile.Display] = new Reading { Read = () => new TileState { On = Displays.List().Any(display => display.Active && !display.IsBuiltIn) } },
        [Tile.Airplane] = new Reading { Read = ReadAirplane },
        [Tile.Hotspot] = new Reading { Read = Hotspot.Read },
        [Tile.NightLight] = new Reading { Read = () => NightLight.IsOn is bool on ? new TileState { On = on } : new TileState { Page = "ms-settings:nightlight" } },
        [Tile.Captions] = new Reading { Read = () => new TileState { On = AccessTools.CaptionsAreOn, Exists = AccessTools.HasCaptions } },
        [Tile.Sharing] = new Reading { Read = () => new TileState { On = SharingIsOn, Page = "ms-settings:crossdevice" } },
        [Tile.Hdr] = new Reading { Read = () => Hdr.IsOn is bool on ? new TileState { On = on } : new TileState { Exists = false } },
        [Tile.EnergySaver] = new Reading { Read = () => new TileState { On = SavesEnergy, Page = PowerPage } },
    };

    readonly Settings settings;

    public WindowsQuickSettings(Settings settings) => this.settings = settings;

    const string PowerPage = "ms-settings:powersleep";

    public Dictionary<Tile, TileState> ReadTiles()
    {
        foreach (var reading in readings.Values)
            if (reading.Running == null || reading.Running.IsCompleted) reading.Running = Task.Run(reading.Read);
        // One that Windows answers slowly shows what it did before, and gets its turn the next time.
        try { Task.WaitAll(readings.Values.Select(reading => (Task)reading.Running).ToArray(), 1500); }
        catch (AggregateException) { }
        foreach (var reading in readings.Values)
            if (reading.Running.Status == TaskStatus.RanToCompletion) reading.Last = reading.Running.Result;
        return readings.Where(pair => pair.Value.Last != null).ToDictionary(pair => pair.Key, pair => pair.Value.Last);
    }

    static TileState OfRadio(RadioKind kind)
    {
        var on = Radios.IsOn(kind);
        return new TileState { On = on == true, Exists = on != null };
    }

    static TileState ReadAirplane()
    {
        try { return new TileState { On = AirplaneMode.IsOn }; }
        catch (Exception) { return new TileState { Page = "ms-settings:network-airplanemode" }; }
    }

    /// <summary>Whether others can send files to this computer. Only the Windows settings can change it.</summary>
    static bool SharingIsOn =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CDP", "NearShareChannelUserAuthzPolicy", 0) is int policy && policy != 0;

    static bool SavesEnergy => GetSystemPowerStatus(out var status) && status.SavesEnergy == 1;

    public void SwitchTile(Tile tile, bool on)
    {
        switch (tile)
        {
            case Tile.Wlan: Radios.Set(RadioKind.WiFi, on); break;
            case Tile.Bluetooth: Radios.Set(RadioKind.Bluetooth, on); break;
            case Tile.Airplane: AirplaneMode.Set(on); break;
            case Tile.Hotspot: Hotspot.Set(on); break;
            case Tile.NightLight: NightLight.Set(on); break;
            case Tile.Captions: AccessTools.SetCaptions(on); break;
            case Tile.Hdr: Hdr.Set(on); break;
        }
    }

    public QuickList ReadList(Tile tile)
    {
        switch (tile)
        {
            case Tile.Wlan: return ReadNetworks();
            case Tile.Bluetooth: return ReadBluetooth();
            case Tile.Display: return ReadDisplays();
            case Tile.Project: return ReadProjections();
            case Tile.Accessibility: return new QuickList { Rows = AccessTools.List() };
            case Tile.Colours: return new QuickList { Rows = WindowsColours.List(settings) };
            case Tile.Advanced: return new QuickList { Rows = AdvancedOptions.List() };
            case Tile.Power:
                return new QuickList
                {
                    Rows =
                    {
                        new QuickRow
                        {
                            Id = "saver", Icon = QuickArt.EnergySaver, Name = UiLanguage.Text("节能模式", "Energy saver"), Action = RowAction.OpenPage, Page = PowerPage,
                            Detail = SavesEnergy ? UiLanguage.Text("已开启", "On") : UiLanguage.Text("已关闭", "Off"),
                        },
                    },
                };
            default: return new QuickList();
        }
    }

    static string ConnectedText => UiLanguage.Text("已连接", "Connected");
    static string NotConnectedText => UiLanguage.Text("未连接", "Not connected");

    static QuickList ReadNetworks()
    {
        var radio = Radios.IsOn(RadioKind.WiFi);
        if (radio == null) return new QuickList { Note = UiLanguage.Text("这台电脑没有无线网卡。", "This computer has no Wi-Fi adapter.") };
        if (radio == false) return new QuickList { Note = UiLanguage.Text("WLAN 已关闭。", "Wi-Fi is off.") };
        List<WlanNetwork> networks;
        try { networks = Wlan.List(); }
        catch (Wlan.NeedsLocationException)
        {
            return new QuickList
            {
                Note = UiLanguage.Text("Windows 要先允许桌面应用访问位置，才能显示附近的网络。点这里打开设置。",
                    "Windows shows nearby networks only once desktop apps may access your location. Click to open the settings."),
                NotePage = "ms-settings:privacy-location",
            };
        }
        return new QuickList
        {
            Rows = networks.Select(network => new QuickRow
            {
                Id = network.Name,
                Name = network.Name + (network.Secured ? "" : UiLanguage.Text("（开放）", " (open)")),
                Icon = network.Secured ? QuickArt.LockedWifi(Bars(network.Signal)) : QuickArt.Wifi(Bars(network.Signal)),
                Current = network.Connected,
                Detail = network.Connected ? ConnectedText : null,
                Action = network.Connected ? RowAction.Disconnect
                    : network.Profile != null || !network.Secured && network.Authentication != null ? RowAction.Choose
                    : network.Authentication != null ? RowAction.AskPassword : RowAction.OpenPage,
                Page = "ms-settings:network-wifi",
            }).ToList(),
            Note = networks.Count == 0 ? UiLanguage.Text("没有找到网络。", "No networks found.") : null,
        };
    }

    static int Bars(int signal) => signal >= 75 ? 4 : signal >= 50 ? 3 : signal >= 25 ? 2 : 1;

    static QuickList ReadBluetooth()
    {
        var radio = Radios.IsOn(RadioKind.Bluetooth);
        if (radio == null) return new QuickList { Note = UiLanguage.Text("这台电脑没有蓝牙。", "This computer has no Bluetooth.") };
        if (radio == false) return new QuickList { Note = UiLanguage.Text("蓝牙已关闭。", "Bluetooth is off.") };
        const string Page = "ms-settings:bluetooth";
        var rows = BluetoothDevices.List().Select(peer => new QuickRow
        {
            Group = UiLanguage.Text("你的设备", "Your devices"),
            Id = peer.Container.ToString(),
            Name = peer.Name,
            Icon = IconOf(peer.Kind),
            Current = peer.Connected,
            Detail = peer.Connected ? ConnectedText : NotConnectedText,
            Action = !peer.HasSound ? RowAction.OpenPage : peer.Connected ? RowAction.Disconnect : RowAction.Choose,
            Page = Page,
        }).ToList();
        rows.Add(new QuickRow { Group = UiLanguage.Text("新设备", "New devices"), Id = "new", Name = UiLanguage.Text("添加设备", "Add a device"), Icon = QuickArt.Bluetooth, Action = RowAction.OpenPage, Page = Page });
        return new QuickList { Rows = rows };
    }

    static QuickArt IconOf(BluetoothKind kind)
    {
        switch (kind)
        {
            case BluetoothKind.Sound: return QuickArt.Headphones;
            case BluetoothKind.Mouse: return QuickArt.Mouse;
            case BluetoothKind.Keyboard: return QuickArt.Keyboard;
            case BluetoothKind.Phone: return QuickArt.Phone;
            default: return QuickArt.Bluetooth;
        }
    }

    static QuickList ReadDisplays()
    {
        var displays = Displays.List().Where(display => !display.IsBuiltIn).ToList();
        return new QuickList
        {
            Rows = displays.Select(display => new QuickRow
            {
                Id = display.Id,
                Name = display.Name,
                Icon = QuickArt.Display,
                Current = display.Active,
                Detail = display.Active ? ConnectedText : UiLanguage.Text("未使用", "Not in use"),
                Action = RowAction.OpenPage,
                Page = "ms-settings:display",
            }).ToList(),
            Note = displays.Count == 0 ? UiLanguage.Text("没有接外部显示器。", "No external display connected.") : null,
        };
    }

    static QuickList ReadProjections()
    {
        var current = Displays.Current();
        QuickRow Row(Projection way, QuickArt icon, string name) => new QuickRow { Id = way.ToString(), Icon = icon, Name = name, Current = way == current };
        return new QuickList
        {
            Rows =
            {
                Row(Projection.PcScreenOnly, QuickArt.PcScreenOnly, UiLanguage.Text("仅电脑屏幕", "PC screen only")),
                Row(Projection.Duplicate, QuickArt.Duplicate, UiLanguage.Text("复制", "Duplicate")),
                Row(Projection.Extend, QuickArt.Extend, UiLanguage.Text("扩展", "Extend")),
                Row(Projection.SecondScreenOnly, QuickArt.SecondScreenOnly, UiLanguage.Text("仅第二屏幕", "Second screen only")),
            },
        };
    }

    public void Choose(Tile tile, QuickRow row, string password)
    {
        switch (tile)
        {
            case Tile.Wlan:
                if (row.Action == RowAction.Disconnect) Wlan.Disconnect();
                else Wlan.Connect(row.Id, password);
                break;
            case Tile.Bluetooth:
                BluetoothSound.Connect(new Guid(row.Id), row.Action != RowAction.Disconnect);
                WaitForBluetooth(new Guid(row.Id), row.Action != RowAction.Disconnect);
                break;
            case Tile.Project:
                Displays.Use((Projection)Enum.Parse(typeof(Projection), row.Id));
                break;
            case Tile.Accessibility:
                AccessTools.Set(row.Id, row.On);
                break;
            case Tile.Colours:
                WindowsColours.Set(row, settings);
                break;
            case Tile.Advanced:
                AdvancedOptions.Set(row.Id, row.On);
                break;
        }
    }

    static void WaitForBluetooth(Guid device, bool connected)
    {
        var end = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < end)
        {
            if (BluetoothDevices.List().Any(peer => peer.Container == device && peer.Connected == connected)) return;
            System.Threading.Thread.Sleep(500);
        }
        throw new InvalidOperationException(connected ? UiLanguage.Text("没有连上，请确认设备已开机并在附近。", "Couldn't connect. Check that the device is on and nearby.")
            : UiLanguage.Text("没有断开。", "Couldn't disconnect."));
    }

    public void Scan(Tile tile)
    {
        if (tile != Tile.Wlan) return; // the others are read anew without it
        try { Wlan.Scan(); }
        catch (Wlan.NeedsLocationException) { } // the list says so
    }

    public NetworkState ReadNetwork() => NetworkReader.Read();

    public void Open(string address) => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();

    public bool CloseSettings() => SettingsWindow.Close();

    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus
    {
        public byte OnMains, BatteryFlag, Percent, SavesEnergy;
        public int SecondsLeft, SecondsFull;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus(out PowerStatus status);
}
