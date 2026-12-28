using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

/// <summary>The tray icon's right-click menu, drawn in the panel's style.</summary>
sealed class TrayMenu : StyledMenu
{
    readonly IAudio audio;
    readonly IBrightness brightness;
    readonly Settings settings;
    readonly Action redrawIcon, about, exit, showNetwork, takeOver;

    public TrayMenu(IAudio audio, IBrightness brightness, Settings settings, Action redrawIcon, Action about, Action exit, Action showNetwork = null, Action takeOver = null)
    {
        this.audio = audio;
        this.brightness = brightness;
        this.redrawIcon = redrawIcon;
        this.settings = settings;
        this.about = about;
        this.exit = exit;
        this.showNetwork = showNetwork;
        this.takeOver = takeOver;
    }

    /// <summary>Opens the menu over the icon, whose place is given if Windows says it. It is rebuilt every time, because devices come and go.</summary>
    public ContextMenu Open(System.Drawing.Rectangle? icon = null)
    {
        var menu = Build();
        Show(menu, icon);
        return menu;
    }

    ContextMenu Build()
    {
        var theme = Theme.Read();
        var menu = Create(theme);
        menu.Items.Add(DeviceMenu(UiLanguage.Text("常用设备", "Favorite devices"), settings.IsFavourite, settings.SetFavourite));
        menu.Items.Add(DeviceMenu(UiLanguage.Text("隐藏的设备", "Hidden devices"), settings.IsHidden, settings.SetHidden));
        menu.Items.Add(MoreMenu());
        menu.Items.Add(Line());
        menu.Items.Add(Switch(UiLanguage.Text("开机自动启动", "Start at login"), () => Settings.StartsAtLogin, on => Settings.StartsAtLogin = on));
        menu.Items.Add(BrightnessItem(theme));
        menu.Items.Add(Switch(UiLanguage.Text("网络", "Network"), () => settings.ShowsNetwork, on =>
        {
            settings.SetShowsNetwork(on);
            showNetwork?.Invoke();
        }));
        // This opens a window, which takes the focus from the menu, so the menu closes.
        var aboutItem = Item(UiLanguage.Text("关于", "About"));
        aboutItem.StaysOpenOnClick = false;
        aboutItem.Click += (s, e) => about();
        menu.Items.Add(aboutItem);
        var quit = Item(UiLanguage.Text("退出 EmA", "Exit EmA"));
        quit.Click += (s, e) => exit();
        menu.Items.Add(quit);
        return menu;
    }

    /// <summary>The submenu with what the panel shows and how the icon looks.</summary>
    MenuItem MoreMenu()
    {
        var menu = Item(UiLanguage.Text("更多设置", "More settings"));
        Action tick = null;
        void Add(MenuItem item)
        {
            TickOnLeft(item);
            menu.Items.Add(item);
        }
        // The choices of an icon change each other, so all ticks are set anew after each.
        void AddIcon(string text, Func<bool> isOn, Action<bool> set)
        {
            var item = Item(text);
            tick += () => item.IsChecked = isOn();
            item.Click += (s, e) =>
            {
                Try(() =>
                {
                    set(!isOn());
                    redrawIcon();
                });
                tick();
            };
            Add(item);
        }
        Add(Switch(UiLanguage.Text("设备活动监视", "Device activity"), () => settings.ShowsActivity, settings.SetShowsActivity));
        Add(Switch(UiLanguage.Text("媒体卡片", "Media card"), () => settings.ShowsMedia, settings.SetShowsMedia));
        AddIcon(UiLanguage.Text("彩色托盘图标", "Colored tray icon"), () => settings.ColouredIcon, settings.SetColouredIcon);
        AddIcon(UiLanguage.Text("动态托盘图标", "Live tray icon"), () => settings.LiveIcon, settings.SetLiveIcon);
        AddIcon(UiLanguage.Text("系统声音图标", "System sound icon"), () => settings.SystemSoundIcon, settings.SetSystemSoundIcon);
        // The second only means something along with the first, and is greyed out without it.
        var hide = Item(UiLanguage.Text("隐藏自身图标", "Hide own icons"));
        void TickHide()
        {
            hide.IsEnabled = settings.TakesOver;
            hide.IsChecked = settings.TakesOver && settings.HidesOwnIcons;
        }
        Add(Switch(UiLanguage.Text("接管系统图标", "Take over system icons"), () => settings.TakesOver, on =>
        {
            settings.SetTakesOver(on);
            takeOver?.Invoke();
            TickHide();
        }));
        hide.Click += (s, e) =>
        {
            Try(() =>
            {
                settings.SetHidesOwnIcons(!settings.HidesOwnIcons);
                takeOver?.Invoke();
            });
            TickHide();
        };
        TickHide();
        Add(hide);
        var heading = Item(UiLanguage.Text("图标动态范围", "Live icon range"));
        heading.IsEnabled = false;
        heading.Resources["MarkWidth"] = 0.0;
        menu.Items.Add(heading);
        // One of the two is always chosen. They only matter to the live icon, and are greyed out without it.
        var volume = Item(UiLanguage.Text("系统音量限制", "Up to system volume"));
        var source = Item(UiLanguage.Text("音源应用限制", "Up to app volume"));
        tick += () =>
        {
            volume.IsEnabled = source.IsEnabled = settings.LiveIcon;
            volume.IsChecked = settings.LiveIcon && settings.LiveIconFollowsVolume;
            source.IsChecked = settings.LiveIcon && !settings.LiveIconFollowsVolume;
        };
        void Choose(bool followsVolume)
        {
            Try(() => settings.SetLiveIconFollowsVolume(followsVolume));
            tick();
        }
        volume.Click += (s, e) => Choose(true);
        source.Click += (s, e) => Choose(false);
        tick();
        Add(volume);
        Add(source);

        FitWidth(menu);
        return menu;
    }

    /// <summary>Shows or hides the brightness in the panel. Greyed out when no monitor can be controlled.</summary>
    MenuItem BrightnessItem(Theme theme)
    {
        // While looking for monitors is put off, the brightness doesn't show, whatever the setting says.
        var item = Switch(UiLanguage.Text("显示亮度控制", "Show brightness"), () => settings.ShowsBrightness && !brightness.IsPutOff, on =>
        {
            settings.SetShowsBrightness(on);
            if (on && brightness.IsPutOff) brightness.Detect();
        });
        if (!brightness.CanControl && !brightness.IsPutOff)
        {
            item.IsChecked = false;
            item.IsEnabled = false;
            item.Foreground = theme.Text;
            item.Opacity = 0.6;
        }
        return item;
    }

    /// <summary>A submenu that ticks devices on or off, and stays open so that several can be ticked.</summary>
    MenuItem DeviceMenu(string title, Func<AudioDevice, bool> isOn, Action<AudioDevice, bool> set)
    {
        var menu = Item(title);
        var ticks = new List<Action>();
        foreach (var flow in new[] { Flow.Output, Flow.Input })
        {
            List<AudioDevice> devices;
            try { devices = audio.List(flow); }
            catch (Exception) { continue; }
            if (devices.Count == 0) continue;
            if (menu.Items.Count > 0) menu.Items.Add(Line());
            var heading = Item(flow == Flow.Output ? UiLanguage.Text("输出", "Output") : UiLanguage.Text("输入", "Input"));
            heading.IsEnabled = false;
            TickOnLeft(heading);
            menu.Items.Add(heading);
            foreach (var device in devices)
            {
                var item = Item(device.Name);
                TickOnLeft(item);
                ticks.Add(() => item.IsChecked = isOn(device));
                item.Click += (s, e) =>
                {
                    Try(() => set(device, !isOn(device)));
                    item.IsChecked = isOn(device);
                };
                menu.Items.Add(item);
            }
        }
        FitWidth(menu, 274);
        // Read when opened, because a tick in one submenu can clear one in the other.
        menu.SubmenuOpened += (s, e) => ticks.ForEach(read => read());
        menu.IsEnabled = menu.Items.Count > 0;
        return menu;
    }
}
