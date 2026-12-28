using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

/// <summary>The panel above the taskbar: a page for the chosen tab, the tabs, and the volume.</summary>
sealed class PopupWindow : SlidingPanel
{
    const double JumpWidth = 48;

    const double MaxListHeight = 350;
    const double RowGap = 2;
    /// <summary>The tabs fill the same width with and without the brightness, which needs less than its share.</summary>
    const double TabWidth = 82, NarrowTabWidth = 66, BrightnessTabWidth = 62;
    const double TabGap = 2;

    readonly IAudio audio;
    /// <summary>For reading on background threads.</summary>
    readonly Lazy<IAudio> background;
    readonly PeakReader peaks;
    readonly IBrightness brightness;
    readonly Settings settings;
    /// <summary>The card with what is played, or null.</summary>
    readonly MediaCard card;
    readonly DispatcherTimer refresh;
    readonly List<MixerRow> mixerRows = new List<MixerRow>();
    /// <summary>The green bars beside the devices, by device, if they are to be shown.</summary>
    Dictionary<string, PeakBar> deviceBars = new Dictionary<string, PeakBar>();
    /// <summary>When the loudness was last read, or null while it isn't shown.</summary>
    TimeSpan? peaksReadAt;

    /// <summary>The parts that slide to their new place when the panel is rebuilt, by what they stand for.</summary>
    readonly Dictionary<string, FrameworkElement> parts = new Dictionary<string, FrameworkElement>();
    /// <summary>Holds the page and the tabs, which are rebuilt. The volume below them stays, so that it holds still.</summary>
    Decorator upperPart;
    StackPanel page;
    Grid volumeRow, brightnessRow;
    LevelSlider slider, brightnessSlider;
    TextBlock volumeText, brightnessText, brightnessTabText;
    Path muteIcon;
    Tab tab;
    List<Tab> tabs = new List<Tab>(); // those shown, from left to right
    readonly Dictionary<Tab, FrameworkElement> tabButtons = new Dictionary<Tab, FrameworkElement>();
    Grid tabBar;
    Border tabMark;
    TabDrag tabDrag;
    string shownState, outputId, inputId, error;
    bool showAllOutputs, showAllInputs, muted, reading;
    int updates;
    Tab shownTab;
    string shownChoice;
    Guid spatialFormat;
    bool settingSpatial;
    DeviceDrag drag;
    ContextMenu deviceMenu;
    KeyValuePair<string, Point>? liftedFrom;
    bool chevronUp = true;

    public PopupWindow(IAudio audio, IBrightness brightness, Settings settings, IMedia media = null)
    {
        this.audio = audio;
        background = new Lazy<IAudio>(audio.OpenAnother);
        peaks = new PeakReader(background);
        this.brightness = brightness;
        this.settings = settings;
        KeyDown += (s, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (drag != null) EndDrag(false);
            else if (tabDrag != null) EndTabDrag(false);
            else HidePanel();
        };
        MouseMove += (s, e) =>
        {
            if (drag != null) MoveDrag(e.GetPosition(root).Y);
            if (tabDrag != null) MoveTabDrag(e.GetPosition(tabBar).X);
        };
        MouseLeftButtonUp += (s, e) =>
        {
            if (drag != null) EndDrag(true);
            if (tabDrag != null) EndTabDrag(true);
        };
        LostMouseCapture += (s, e) =>
        {
            if (IsMouseCaptured) return;
            if (drag != null) EndDrag(false);
            if (tabDrag != null) EndTabDrag(false);
        };

        if (media != null) holder.Children.Add(card = new MediaCard(media) { Opened = () => Opened });

        // Picks up devices plugged in and volume changed elsewhere while the panel is open.
        refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        refresh.Tick += (s, e) => UpdateInBackground();
    }

    protected override void OnShowing()
    {
        if (settings.ShowsBrightness) brightness.Refresh();
    }

    protected override void OnShown()
    {
        refresh.Start();
        if (settings.ShowsMedia) card?.Start();
    }

    /// <summary>To be called when the panel may open soon, to read what takes a while.</summary>
    public void Expect()
    {
        if (settings.ShowsMedia && !IsVisible) card?.Read();
    }

    /// <summary>The font of the small texts, which belongs to the window's own font.</summary>
    public FontFamily SmallFont { get; set; } = Theme.SmallFont;

    protected override double Above => card?.Visibility == Visibility.Visible ? MediaCard.High + MediaCard.Below : 0;

    protected override void Prepare()
    {
        ReadTheme();
        tab = Tab.Output; // always, so that switching the output stays two clicks
        showAllOutputs = showAllInputs = false;
        shownState = null;
        error = null;

        // Everything is made anew, because the colours and the language can have changed.
        upperPart = new Decorator();
        volumeRow = VolumeRow();
        brightnessRow = BrightnessRow();
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        panel.Children.Add(upperPart);
        panel.Children.Add(new Border { Height = 1, Background = theme.Border });
        panel.Children.Add(volumeRow);
        panel.Children.Add(brightnessRow);
        frame.Child = panel;

        if (settings.ShowsMedia) card?.Prepare(theme, SmallFont);
        else card?.Clear();
        TakePlace();
        Update();
    }

    protected override void OnHiding()
    {
        if (drag != null) EndDrag(false);
        if (tabDrag != null) EndTabDrag(false);
        if (deviceMenu != null) deviceMenu.IsOpen = false;
        refresh.Stop();
        card?.Stop();
        ShowPeaks(false);
    }

    /// <summary>What the panel shows, as read at one moment.</summary>
    sealed class Reading
    {
        public string OutputId, InputId;
        public List<AudioDevice> Devices = new List<AudioDevice>();
        public List<AppVolume> Apps = new List<AppVolume>();
    }

    static Reading Read(IAudio audio, Flow? devices, bool apps)
    {
        var reading = new Reading { OutputId = audio.GetDefaultId(Flow.Output), InputId = audio.GetDefaultId(Flow.Input) };
        if (devices != null) reading.Devices = audio.List(devices.Value);
        if (apps) reading.Apps = audio.Apps.List();
        return reading;
    }

    Flow? ListedDevices => ShowsDevices ? PageFlow : (Flow?)null;

    /// <summary>Reads what the current tab shows, and rebuilds the panel only when something in it changed.</summary>
    void Update()
    {
        if (drag != null || tabDrag != null) return; // what is dragged must hold still under the mouse
        updates++;
        FindTabs();
        var reading = new Reading();
        var formats = new List<SpatialFormat>();
        string spatialNote = null;
        try
        {
            reading = Read(audio, ListedDevices, tab == Tab.Mixer);
            outputId = reading.OutputId;
            inputId = reading.InputId;
            if (tab == Tab.Spatial) formats = ReadSpatialFormats(out spatialNote);
        }
        catch (Exception e)
        {
            outputId = inputId = null;
            error = UiLanguage.Text("读取声音设备失败：", "Couldn't read the sound devices: ") + e.Message;
        }

        // Rebuilding on every tick would lose the hover, the focus and a slider being dragged.
        var devices = Visible(reading.Devices);
        string state = StateOf(devices, reading.Apps, formats, spatialNote);
        bool changed = state != shownState;
        if (changed)
        {
            shownState = state;
            Build(devices, reading.Apps, formats, spatialNote);
        }
        ShowValues(reading.Apps);
        if (changed && tab == Tab.Mixer && IsVisible) UpdateInBackground(); // which also finds the programs' meters
    }

    /// <summary>
    /// Does the same from time to time without being asked. Reading everything can take longer than a picture
    /// lasts, so it happens on another thread, or moving things would halt each time.
    /// </summary>
    async void UpdateInBackground()
    {
        if (tab == Tab.Spatial)
        {
            Update();
            return;
        }
        if (reading || drag != null || tabDrag != null) return;
        reading = true;
        int before = updates;
        Flow? listed = ListedDevices;
        bool mixer = tab == Tab.Mixer;
        Reading found = null;
        try { found = await Task.Run(() => Read(background.Value, listed, mixer)); }
        catch (Exception) { } // reading it again below tells what is wrong
        reading = false;
        if (updates != before || !IsVisible || closing || drag != null || tabDrag != null) return; // out of date
        if (found != null)
        {
            FindTabs();
            outputId = found.OutputId;
            inputId = found.InputId;
            if (StateOf(Visible(found.Devices), found.Apps, new List<SpatialFormat>(), null) == shownState)
            {
                ShowValues(found.Apps);
                return;
            }
        }
        Update();
    }

    void FindTabs()
    {
        bool hasBrightness = settings.ShowsBrightness && brightness.CanControl;
        tabs = Tabs.Parse(settings.TabOrder).Where(t => t != Tab.Brightness || hasBrightness).ToList();
        if (!tabs.Contains(tab)) tab = Tab.Output; // the monitor was unplugged
    }

    string StateOf(List<AudioDevice> devices, List<AppVolume> apps, List<SpatialFormat> formats, string spatialNote) =>
        string.Join("\n", devices.Select(d => d.Id + "\t" + d.Name + "\t" + settings.IsFavourite(d))
            .Concat(apps.Select(a => a.Id).OrderBy(id => id, StringComparer.Ordinal)) // a name can change at any time, such as a window's title
            .Concat(formats.Select(f => f.Id + "\t" + f.Name))
            .Concat(new[] { tab.ToString(), Tabs.Format(tabs), outputId, inputId, spatialFormat.ToString(), spatialNote, error, showAllOutputs.ToString(), showAllInputs.ToString() }));

    /// <summary>Shows what can change without rebuilding the panel.</summary>
    void ShowValues(List<AppVolume> apps)
    {
        foreach (var app in apps) mixerRows.FirstOrDefault(row => row.Id == app.Id)?.Show(app);
        UpdateVolume();
        UpdateBrightness();
        ShowPeaks((tab == Tab.Mixer || settings.ShowsActivity) && IsVisible && !closing);
    }

    /// <summary>Follows how loud the programs in the mixer and the devices are, picture by picture.</summary>
    void ShowPeaks(bool show)
    {
        var none = new string[0];
        string current = DefaultId(PageFlow);
        peaks.Follow(
            show && settings.ShowsActivity ? deviceBars.Keys.Concat(current == null ? none : new[] { current }).Distinct().ToArray() : none,
            show ? mixerRows.Select(row => row.Id).ToArray() : none);
        if (show == (peaksReadAt != null)) return;
        peaksReadAt = show ? TimeSpan.Zero : (TimeSpan?)null;
        if (show) CompositionTarget.Rendering += UpdatePeaks;
        else CompositionTarget.Rendering -= UpdatePeaks;
    }

    void UpdatePeaks(object sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        double passed = (now - peaksReadAt.Value).TotalSeconds;
        if (passed < 0.012) return; // enough for a fast monitor, and the event can come twice for one picture
        peaksReadAt = now;
        passed = Math.Min(passed, 0.1);
        foreach (var row in mixerRows) row.ShowPeak(peaks.OfApp(row.Id), passed);
        if (!settings.ShowsActivity) return;
        string current = DefaultId(PageFlow);
        float loudness = current == null || muted ? 0 : peaks.OfDevice(current);
        slider.Peak = PeakBar.Step(slider.Peak, loudness, passed);
        foreach (var bar in deviceBars)
            bar.Value.Peak = PeakBar.Step(bar.Value.Peak, bar.Key == current ? loudness : peaks.OfDevice(bar.Key), passed);
    }

    /// <summary>The page that belongs to a tab. The brightness has none of its own and keeps the outputs in sight.</summary>
    static Tab PageOf(Tab tab) => tab == Tab.Brightness ? Tab.Output : tab;

    bool ShowsDevices => PageOf(tab) == Tab.Output || tab == Tab.Input;

    /// <summary>The devices that the current page and its volume slider are about.</summary>
    Flow PageFlow => tab == Tab.Input ? Flow.Input : Flow.Output;

    /// <summary>The devices to show: all but the hidden ones. A hidden device still shows while it is in use.</summary>
    List<AudioDevice> Visible(List<AudioDevice> devices) =>
        devices.Where(d => !settings.IsHidden(d) || d.Id == DefaultId(PageFlow)).ToList();

    /// <summary>What is chosen on the current page, to tell when the accent has to move to another row.</summary>
    string PageChoice => tab == Tab.Spatial ? spatialFormat.ToString() : DefaultId(PageFlow);

    string DefaultId(Flow flow) => flow == Flow.Output ? outputId : inputId;

    void Build(List<AudioDevice> devices, List<AppVolume> apps, List<SpatialFormat> formats, string spatialNote)
    {
        bool animate = IsVisible && !closing;
        double oldHeight = holder.ActualHeight;
        var oldPlaces = animate ? parts.ToDictionary(part => part.Key, part => PlaceOf(part.Value)) : null;
        if (drag != null && oldPlaces != null) oldPlaces.Remove(DeviceKey(drag.Device)); // the lifted copy moves instead
        if (oldPlaces != null && liftedFrom != null) oldPlaces[liftedFrom.Value.Key] = liftedFrom.Value.Value;
        parts.Clear();

        var oldBars = deviceBars;
        deviceBars = new Dictionary<string, PeakBar>();
        mixerRows.Clear();
        page = new StackPanel { Margin = new Thickness(4, 4, 4, 8 - RowGap) }; // each row has the gap below it
        if (ShowsDevices) AddDevices(PageFlow, devices);
        foreach (var bar in deviceBars) if (oldBars.TryGetValue(bar.Key, out var old)) bar.Value.Peak = old.Peak;
        if (tab == Tab.Mixer) AddApps(apps);
        if (tab == Tab.Spatial) AddSpatial(formats, spatialNote);
        if (error != null) page.Children.Add(Note(error));
        var upper = new StackPanel();
        upper.Children.Add(page);
        upper.Children.Add(TabBar());
        upperPart.Child = upper;
        volumeRow.IsEnabled = DefaultId(PageFlow) != null;
        volumeRow.Visibility = tab == Tab.Brightness ? Visibility.Collapsed : Visibility.Visible;
        brightnessRow.Visibility = tab == Tab.Brightness ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(slider, tab == Tab.Input ? UiLanguage.Text("麦克风音量", "Microphone volume") : UiLanguage.Text("音量", "Volume"));

        if (animate) AnimateChange(oldHeight, oldPlaces);
        shownTab = tab;
        shownChoice = PageChoice;
    }

    /// <summary>Lets the rebuilt panel grow or shrink from its old height, and its parts slide from their old places.</summary>
    void AnimateChange(double oldHeight, Dictionary<string, Point> oldPlaces)
    {
        holder.BeginAnimation(HeightProperty, null);
        UpdateLayout();
        if (Math.Abs(holder.ActualHeight - oldHeight) > 0.5)
            Motion.Run(holder, HeightProperty, oldHeight, holder.ActualHeight, Motion.Slow, Motion.Settle);

        bool samePage = PageOf(shownTab) == PageOf(tab);
        foreach (var part in parts)
        {
            if (!samePage && part.Key != TabKey) continue; // the page moves as a whole
            if (part.Key == AccentKey && shownChoice == PageChoice) continue; // it moves along with its row
            if (oldPlaces.TryGetValue(part.Key, out var old))
            {
                var offset = old - PlaceOf(part.Value);
                if (offset.Length > 0.5) Motion.SlideFrom(part.Value, offset, Motion.Slow);
            }
            else if (part.Key != AccentKey) Motion.FadeIn(part.Value, Motion.Normal);
        }
        if (samePage) return;
        Motion.SlideFrom(page, new Vector(tabs.IndexOf(tab) > tabs.IndexOf(shownTab) ? 32 : -32, 0), Motion.Slow);
        Motion.FadeIn(page, Motion.Fast); // short, or the panel looks empty for a moment
    }

    const string TabKey = "tab", AccentKey = "accent", MoreKey = "more", HintKey = "hint";
    static string DeviceKey(AudioDevice device) => "device " + device.Id;

    T Part<T>(string key, T element) where T : FrameworkElement
    {
        parts[key] = element;
        return element;
    }

    /// <summary>Where a part is drawn, measured from the panel's bottom edge, which stays put.</summary>
    Point PlaceOf(FrameworkElement part) =>
        part.IsDescendantOf(holder) ? part.TranslatePoint(new Point(0, -holder.ActualHeight), holder) : new Point();

    static string TabName(Tab tab)
    {
        switch (tab)
        {
            case Tab.Brightness: return UiLanguage.Text("亮度", "Brightness");
            case Tab.Output: return UiLanguage.Text("输出", "Output");
            case Tab.Input: return UiLanguage.Text("输入", "Input");
            case Tab.Mixer: return UiLanguage.Text("合成", "Mixer");
            default: return UiLanguage.Text("空间音效", "Spatial");
        }
    }

    double WidthOf(Tab target) =>
        target == Tab.Brightness ? BrightnessTabWidth : tabs.Contains(Tab.Brightness) ? NarrowTabWidth : TabWidth;

    /// <summary>Where a tab starts when the tabs are in the given order.</summary>
    double LeftOf(Tab target, List<Tab> order) => order.TakeWhile(t => t != target).Sum(t => WidthOf(t) + TabGap);

    UIElement TabBar()
    {
        tabBar = new Grid { Height = 32, Margin = new Thickness(12, 0, 12, 0) };
        tabButtons.Clear();
        brightnessTabText = null;
        // Fixed places, so that rounding to whole pixels can't make one tab or gap wider than another.
        T Place<T>(Tab target, T element) where T : FrameworkElement
        {
            element.Width = WidthOf(target);
            element.HorizontalAlignment = HorizontalAlignment.Left;
            element.Margin = new Thickness(LeftOf(target, tabs), 0, 0, 0);
            tabBar.Children.Add(element);
            return element;
        }

        tabMark = Part(TabKey, Place(tab, new Border { Background = theme.Hover, CornerRadius = new CornerRadius(4, 4, 0, 0) }));
        foreach (var target in tabs)
        {
            bool selected = target == tab;
            var button = FlatButton(TabLabel(target, selected ? theme.Text : theme.SubtleText), false, new CornerRadius(4, 4, 0, 0));
            AutomationProperties.SetName(button, TabName(target) + (selected ? UiLanguage.Text("，已选中", ", selected") : ""));
            button.Click += (s, e) => { tab = target; error = null; Update(); };
            if (target == Tab.Brightness) button.MouseWheel += (s, e) => TurnBrightness(e.Delta);
            MakeDraggable(button, target);
            tabButtons[target] = Part("tab " + target, Place(target, button));
        }
        return tabBar;
    }

    FrameworkElement TabLabel(Tab target, Brush colour)
    {
        var text = new TextBlock
        {
            Text = target == Tab.Brightness ? brightness.Percent.ToString() : TabName(target),
            Foreground = colour,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        if (target == Tab.Brightness)
        {
            label.Children.Add(Glyph(Sun(colour)));
            text.Margin = new Thickness(6, 0, 0, 0);
            brightnessTabText = text;
        }
        label.Children.Add(text);
        return label;
    }

    static Path Sun(Brush colour) => new Path
    {
        Data = Icons.Brightness,
        Stroke = colour,
        StrokeThickness = 1,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
    };

    /// <summary>A tab being dragged to another place in the tab bar.</summary>
    sealed class TabDrag
    {
        public Tab Tab;
        public List<Tab> Order;
        /// <summary>Where on the tab the mouse took hold.</summary>
        public double Grip;
        public readonly Dictionary<Tab, TranslateTransform> Shifts = new Dictionary<Tab, TranslateTransform>();
    }

    void MakeDraggable(Button button, Tab target)
    {
        Point? pressed = null;
        button.PreviewMouseLeftButtonDown += (s, e) => pressed = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (s, e) => pressed = null;
        button.PreviewMouseMove += (s, e) =>
        {
            if (pressed == null || tabDrag != null || e.LeftButton != MouseButtonState.Pressed) return;
            if (Math.Abs(e.GetPosition(button).X - pressed.Value.X) < 6) return;
            BeginTabDrag(target, pressed.Value.X, e.GetPosition(tabBar).X);
            pressed = null;
            e.Handled = true;
        };
    }

    void BeginTabDrag(Tab target, double grip, double mouse)
    {
        // Takes the mouse from the tab, which therefore isn't clicked. This already raises mouse
        // events, so it has to come before the drag exists.
        if (!CaptureMouse()) return;
        tabDrag = new TabDrag { Tab = target, Order = tabs.ToList(), Grip = grip };
        foreach (var button in tabButtons) button.Value.RenderTransform = tabDrag.Shifts[button.Key] = new TranslateTransform();
        tabMark.RenderTransform = tabDrag.Shifts[tab]; // the mark goes wherever its tab goes
        // An opaque background hides the tabs that it passes over. The chosen tab has one already.
        var back = tabMark;
        if (target != tab)
        {
            back = new Border
            {
                Background = theme.Hover,
                CornerRadius = new CornerRadius(4, 4, 0, 0),
                Width = WidthOf(target),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(LeftOf(target, tabs), 0, 0, 0),
                RenderTransform = tabDrag.Shifts[target],
            };
            tabBar.Children.Add(back);
        }
        Panel.SetZIndex(back, 1);
        Panel.SetZIndex(tabButtons[target], 2);
        MoveTabDrag(mouse);
    }

    void MoveTabDrag(double mouse)
    {
        var order = tabDrag.Order;
        double width = WidthOf(tabDrag.Tab);
        double most = tabs.Sum(t => WidthOf(t) + TabGap) - TabGap - width;
        double left = Math.Max(0, Math.Min(mouse - tabDrag.Grip, most));
        tabDrag.Shifts[tabDrag.Tab].X = left - LeftOf(tabDrag.Tab, tabs);

        // It changes places with a tab once it covers half of it. Judged by where the tabs will come to rest, not by where they are sliding.
        int index = order.IndexOf(tabDrag.Tab);
        double Middle(Tab other) => LeftOf(other, order) + WidthOf(other) / 2;
        int to = index;
        while (to > 0 && left < Middle(order[to - 1])) to--;
        if (to == index) while (to < order.Count - 1 && left + width > Middle(order[to + 1])) to++;
        if (to == index) return;
        order.RemoveAt(index);
        order.Insert(to, tabDrag.Tab);
        foreach (var other in order.Where(t => t != tabDrag.Tab))
        {
            var shift = tabDrag.Shifts[other];
            double from = shift.X, target = LeftOf(other, order) - LeftOf(other, tabs);
            if (Math.Abs(from - target) < 0.5) continue;
            shift.X = target;
            Motion.Run(shift, TranslateTransform.XProperty, from, target, Motion.Slow, Motion.Settle);
        }
    }

    void EndTabDrag(bool drop)
    {
        var ended = tabDrag;
        tabDrag = null;
        ReleaseMouseCapture();
        if (drop && !ended.Order.SequenceEqual(tabs))
        {
            try { settings.SetTabOrder(Tabs.Format(Tabs.Reorder(Tabs.Parse(settings.TabOrder), ended.Order))); }
            catch (Exception e) { error = UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message; }
        }
        // Built anew, every tab slides from where it is now to its place.
        shownState = null;
        Update();
    }

    /// <summary>
    /// Adds the other devices if open, then the row that opens them, then the favourites.
    /// So the list opens upwards, and that row and the favourites stay where they are.
    /// </summary>
    void AddDevices(Flow flow, List<AudioDevice> devices)
    {
        if (devices.Count == 0 && error == null) page.Children.Add(Note(flow == Flow.Output ? UiLanguage.Text("没有可用的输出设备", "No output device available") : UiLanguage.Text("没有可用的麦克风", "No microphone available")));
        if (devices.Count == 0) return;
        bool IsPinned(AudioDevice d) => drag != null && d.Id == drag.Device.Id ? drag.ToPinned : settings.IsFavourite(d);
        var pinned = devices.Where(IsPinned).ToList();
        var others = devices.Where(d => !IsPinned(d)).ToList();

        // With no favourite connected, the other devices are all there is to choose from.
        bool expanded = drag != null ? drag.Expanded : IsExpanded(flow, devices);
        if (expanded) page.Children.Add(Scrolling(others.Select(device => DeviceRow(flow, device)), others.Count * (44 + RowGap)));
        if (pinned.Count > 0 || drag != null)
        {
            string noun = flow == Flow.Output ? UiLanguage.Text("其他设备", "Other devices") : UiLanguage.Text("其他麦克风", "Other microphones");
            // Name the device in use when it would otherwise be out of sight.
            string inUse = expanded ? null : others.FirstOrDefault(d => d.Id == DefaultId(flow))?.Name;
            bool target = drag != null && !drag.ToPinned && !expanded;
            page.Children.Add(WithGap(Part(MoreKey, MoreRow(inUse != null ? noun + UiLanguage.Text("：", ": ") + inUse : noun + " (" + others.Count + ")", expanded, target, () =>
            {
                if (flow == Flow.Output) showAllOutputs = !showAllOutputs;
                else showAllInputs = !showAllInputs;
            }))));
        }
        foreach (var device in pinned) page.Children.Add(WithGap(DeviceRow(flow, device)));
        if (pinned.Count == 0 && drag != null) page.Children.Add(WithGap(Part(HintKey, DropHint())));
    }

    bool IsExpanded(Flow flow, List<AudioDevice> devices) =>
        !devices.Any(settings.IsFavourite) || (flow == Flow.Output ? showAllOutputs : showAllInputs);

    FrameworkElement DropHint() => new Border
    {
        Height = 44,
        BorderBrush = theme.Border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Child = new TextBlock
        {
            Text = UiLanguage.Text("拖到这里，设为常用", "Drop here to add to favorites"),
            Foreground = theme.SubtleText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    /// <summary>A device being dragged between the favourites and the other devices.</summary>
    sealed class DeviceDrag
    {
        public AudioDevice Device;
        public List<AudioDevice> Devices;
        public bool ToPinned, Expanded;
        /// <summary>The copy of the row that follows the mouse, and where on it the mouse took hold.</summary>
        public FrameworkElement Lifted;
        public TranslateTransform Position;
        public double Grip;
    }

    /// <summary>Starts a drag once the mouse has moved far enough from where it pressed the row.</summary>
    void MakeDraggable(Button button, Flow flow, AudioDevice device)
    {
        Point? pressed = null;
        button.PreviewMouseLeftButtonDown += (s, e) => pressed = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (s, e) => pressed = null;
        button.PreviewMouseMove += (s, e) =>
        {
            if (pressed == null || drag != null || e.LeftButton != MouseButtonState.Pressed) return;
            if ((e.GetPosition(button) - pressed.Value).Length < 6) return;
            BeginDrag(button, flow, device, pressed.Value.Y, e.GetPosition(root).Y);
            pressed = null;
            e.Handled = true;
        };
    }

    void BeginDrag(Button row, Flow flow, AudioDevice device, double grip, double mouse)
    {
        List<AudioDevice> devices;
        try { devices = Visible(audio.List(flow)); }
        catch (Exception) { return; } // the next refresh reports it
        if (devices.All(d => d.Id != device.Id)) return;

        error = null;
        var lifted = new Border
        {
            Width = row.ActualWidth,
            Background = theme.Hover,
            BorderBrush = theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = IconRow(44, KindIcon(device.Kind), 16, RowText(device.Name)),
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Direction = 270, Opacity = 0.35 },
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(row.TranslatePoint(new Point(), root).X, 0, 0, 0),
            IsHitTestVisible = false,
        };
        // Takes the mouse from the row, which therefore isn't clicked. This already raises mouse
        // events, so it has to come before the drag exists.
        if (!CaptureMouse()) return;
        drag = new DeviceDrag
        {
            Device = device,
            Devices = devices,
            ToPinned = settings.IsFavourite(device),
            Expanded = IsExpanded(flow, devices),
            Lifted = lifted,
            Position = new TranslateTransform(),
            Grip = grip,
        };
        lifted.RenderTransform = drag.Position;
        root.Children.Add(lifted);
        Build(devices, new List<AppVolume>(), new List<SpatialFormat>(), null);
        UpdateVolume();
        MoveDrag(mouse);
    }

    void MoveDrag(double mouse)
    {
        double bottom = root.ActualHeight - Gap;
        double top = bottom - holder.ActualHeight;
        drag.Position.Y = Math.Max(top, Math.Min(mouse - drag.Grip, bottom - 44));

        // Judged by where the row between the groups will come to rest, not by where it is sliding.
        // It moves away from the mouse when the device changes groups, so it can't flicker back and forth.
        var more = parts[MoreKey];
        double moreTop = bottom + PlaceOf(more).Y - ((more.RenderTransform as TranslateTransform)?.Y ?? 0);
        bool toPinned = mouse > moreTop + more.ActualHeight;
        if (toPinned == drag.ToPinned) return;
        drag.ToPinned = toPinned;
        Build(drag.Devices, new List<AppVolume>(), new List<SpatialFormat>(), null);
        UpdateVolume();
    }

    void EndDrag(bool drop)
    {
        var ended = drag;
        var lifted = ended.Lifted.TranslatePoint(new Point(0, -holder.ActualHeight), holder);
        drag = null;
        ReleaseMouseCapture();
        root.Children.Remove(ended.Lifted);
        if (drop && ended.ToPinned != settings.IsFavourite(ended.Device))
        {
            try { settings.SetFavourite(ended.Device, ended.ToPinned); }
            catch (Exception e) { error = UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message; }
        }
        // A list that was open stays open, also when it had only been open for want of a favourite.
        if (PageFlow == Flow.Output) showAllOutputs = ended.Expanded;
        else showAllInputs = ended.Expanded;
        // The row takes over from the lifted copy and slides into its place from there.
        liftedFrom = new KeyValuePair<string, Point>(DeviceKey(ended.Device), lifted);
        shownState = null;
        Update();
        liftedFrom = null;
    }

    void AddApps(List<AppVolume> apps)
    {
        if (apps.Count == 0 && error == null) page.Children.Add(Note(UiLanguage.Text("现在没有程序在使用声音", "No program is using sound right now")));
        foreach (var app in apps)
        {
            var row = new MixerRow(app, theme);
            row.LevelChosen += level => Change(() => audio.Apps.SetLevel(app.Id, level));
            row.MuteChosen += mute => Change(() => audio.Apps.SetMuted(app.Id, mute));
            mixerRows.Add(row);
        }
        page.Children.Add(Scrolling(mixerRows.Select(row => Part("app " + row.Id, row.Element)), mixerRows.Count * (56 + RowGap)));
    }

    /// <summary>The formats for the output device, or a note on why there are none.</summary>
    List<SpatialFormat> ReadSpatialFormats(out string note)
    {
        note = null;
        if (outputId == null)
        {
            note = UiLanguage.Text("没有可用的输出设备", "No output device available");
            return new List<SpatialFormat>();
        }
        try
        {
            spatialFormat = audio.GetSpatialFormat(outputId);
            var formats = audio.ListSpatialFormats(outputId);
            if (formats.Count == 0) note = UiLanguage.Text("此设备不支持空间音效", "This device doesn't support spatial sound");
            return formats;
        }
        catch (Exception)
        {
            note = UiLanguage.Text("无法读取空间音效", "Couldn't read the spatial sound");
            return new List<SpatialFormat>();
        }
    }

    void AddSpatial(List<SpatialFormat> formats, string note)
    {
        if (note != null)
        {
            var row = IconRow(44, Icons.Spatial, 16, RowText(note));
            page.Children.Add(WithGap(WithJump(row, UiLanguage.Text("空间音效", "Spatial sound"), SpatialApps.SettingsOfDevice)));
        }
        foreach (var format in formats)
        {
            var choice = ChoiceRow(format.Id == Guid.Empty ? Icons.Headphones : Icons.Spatial, format.Name, format.Id == spatialFormat);
            ((Grid)choice.Content).ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(JumpWidth) }); // keeps the name clear of the button
            choice.Click += (s, e) => SetSpatialFormat(format.Id);
            page.Children.Add(WithGap(Part("spatial " + format.Id, WithJump(choice, format.Name, () => SpatialApps.SettingsOf(format)))));
        }
    }

    /// <summary>
    /// Puts a button on the right end of a row that opens the settings it belongs to. It lies beside the row, not in it,
    /// so that only one of them is highlighted under the mouse.
    /// </summary>
    Grid WithJump(FrameworkElement row, string name, Func<ProcessStartInfo> target)
    {
        var arrow = new Path
        {
            Data = Icons.Jump,
            Stroke = theme.Track,
            StrokeThickness = 1.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var jump = FlatButton(Glyph(arrow), false);
        jump.Width = JumpWidth;
        jump.HorizontalAlignment = HorizontalAlignment.Right;
        void Colour(object sender, EventArgs e) => arrow.Stroke = jump.IsMouseOver || jump.IsKeyboardFocused ? theme.Text : theme.Track;
        jump.MouseEnter += Colour;
        jump.MouseLeave += Colour;
        jump.GotKeyboardFocus += Colour;
        jump.LostKeyboardFocus += Colour;
        jump.Click += (s, e) => Change(() => Process.Start(target()));
        AutomationProperties.SetName(jump, UiLanguage.Text("打开设置：", "Open settings: ") + name);

        var grid = new Grid();
        grid.Children.Add(row);
        grid.Children.Add(jump);
        return grid;
    }

    async void SetSpatialFormat(Guid format)
    {
        if (settingSpatial) return; // Windows is still busy with the last click
        settingSpatial = true;
        error = null;
        try { await audio.SetSpatialFormatAsync(outputId, format); }
        catch (Exception e) { error = UiLanguage.Text("切换失败：", "Couldn't switch: ") + e.GetBaseException().Message; }
        settingSpatial = false;
        if (IsVisible) Update();
    }

    static FrameworkElement WithGap(FrameworkElement row)
    {
        row.Margin = new Thickness(0, 0, 0, RowGap);
        return row;
    }

    /// <summary>A list that scrolls when it is too high. Otherwise its rows can slide in and out of it.</summary>
    static UIElement Scrolling(IEnumerable<FrameworkElement> rows, double height)
    {
        var list = new StackPanel();
        foreach (var row in rows) list.Children.Add(WithGap(row));
        if (height <= MaxListHeight) return list;
        return new ScrollViewer
        {
            Content = list,
            MaxHeight = MaxListHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        };
    }

    /// <summary>
    /// A row to choose something with. The one in use is highlighted and has the accent mark. A bar for the loudness
    /// lies on that mark, or stands alone in its place on the other rows.
    /// </summary>
    Button ChoiceRow(Geometry icon, string name, bool current, PeakBar loudness = null)
    {
        var row = IconRow(44, icon, 16, RowText(name));
        var mark = new Grid { Width = 3, Height = 18, HorizontalAlignment = HorizontalAlignment.Left };
        if (current) mark.Children.Add(new Border { Background = theme.Accent, CornerRadius = new CornerRadius(1.5) });
        if (loudness != null) mark.Children.Add(loudness);
        row.Children.Add(current ? Part(AccentKey, mark) : mark);

        var button = FlatButton(row, current);
        ShowNameWhenCut(button, name);
        AutomationProperties.SetName(button, name + (current ? UiLanguage.Text("，正在使用", ", in use") : ""));
        return button;
    }

    FrameworkElement DeviceRow(Flow flow, AudioDevice device)
    {
        bool current = device.Id == DefaultId(flow);
        // Every device has one, not only the one in use, to find where sound is going or coming from.
        var loudness = settings.ShowsActivity ? deviceBars[device.Id] = new PeakBar { Upright = true } : null;
        var button = ChoiceRow(KindIcon(device.Kind), device.Name, current, loudness);
        MakeDraggable(button, flow, device);
        button.MouseRightButtonUp += (s, e) =>
        {
            if (drag != null) return;
            e.Handled = true;
            deviceMenu = DeviceMenu.Open(this, theme, () =>
                Change(() => Process.Start(new ProcessStartInfo(DeviceMenu.PageOf(device)) { UseShellExecute = true })));
        };
        if (drag != null && drag.Device.Id == device.Id) button.Opacity = 0.3; // marks where it would land
        button.Click += (s, e) =>
        {
            error = null;
            try { audio.SetDefault(flow, device.Id); }
            catch (Exception ex) { error = UiLanguage.Text("切换失败：", "Couldn't switch: ") + ex.Message; }
            Update();
        };
        return Part(DeviceKey(device), button);
    }

    /// <summary>Shows the full name on hover, but only where the row is too narrow for it.</summary>
    static void ShowNameWhenCut(Button button, string name)
    {
        button.ToolTip = name;
        button.ToolTipOpening += (s, e) =>
        {
            var text = (FrameworkElement)((Grid)button.Content).Children[1];
            var wanted = new TextBlock { Text = name, FontFamily = button.FontFamily, FontSize = button.FontSize };
            wanted.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            e.Handled = wanted.DesiredSize.Width <= text.ActualWidth + 0.5;
        };
    }

    FrameworkElement MoreRow(string label, bool expanded, bool highlighted, Action toggle)
    {
        var text = RowText(label);
        text.Foreground = theme.SubtleText;
        var row = IconRow(20, Icons.ChevronDown, 11, text);
        var chevron = (FrameworkElement)row.Children[0];
        bool up = !expanded; // it points to where the list goes
        var turn = new RotateTransform(up ? 180 : 0);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = turn;
        if (up != chevronUp && IsVisible) Motion.Run(turn, RotateTransform.AngleProperty, up ? 0 : 180, turn.Angle, Motion.Normal, Motion.Settle);
        chevronUp = up;
        var button = FlatButton(row, highlighted);
        AutomationProperties.SetName(button, label + (expanded ? UiLanguage.Text("，已展开", ", expanded") : ""));
        button.Click += (s, e) => { toggle(); Update(); };
        return button;
    }

    Grid VolumeRow()
    {
        var row = new Grid { Height = 44, Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent }; // the wheel works anywhere on the row
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

        muteIcon = new Path { Fill = theme.Text };
        var mute = FlatButton(Glyph(muteIcon), false);
        AutomationProperties.SetName(mute, UiLanguage.Text("静音", "Mute"));
        mute.Click += (s, e) => Change(() => audio.SetMuted(DefaultId(PageFlow), !muted));
        row.Children.Add(mute);

        slider = new LevelSlider { VerticalAlignment = VerticalAlignment.Center };
        slider.LevelChosen += level => Change(() => audio.SetVolume(DefaultId(PageFlow), level));
        row.MouseWheel += (s, e) => slider.Value += e.Delta > 0 ? 2 : -2;
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);

        volumeText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(volumeText, 2);
        row.Children.Add(volumeText);
        return row;
    }

    /// <summary>The row that takes the volume's place while the brightness is chosen.</summary>
    Grid BrightnessRow()
    {
        var row = new Grid { Height = 44, Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
        row.Resources[SliderTrack.AccentKey] = theme.Text; // tells it apart from the volume
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        row.Children.Add(Glyph(Sun(theme.Text)));

        brightnessSlider = new LevelSlider { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(brightnessSlider, UiLanguage.Text("亮度", "Brightness"));
        brightnessSlider.ShowLevel(brightness.Percent);
        brightnessSlider.LevelChosen += level =>
        {
            brightness.Set((int)Math.Round(level * 100));
            UpdateBrightness();
        };
        row.MouseWheel += (s, e) => TurnBrightness(e.Delta);
        Grid.SetColumn(brightnessSlider, 1);
        row.Children.Add(brightnessSlider);

        brightnessText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(brightnessText, 2);
        row.Children.Add(brightnessText);
        return row;
    }

    void TurnBrightness(int wheel) => brightnessSlider.Value += wheel > 0 ? 2 : -2;

    void UpdateBrightness()
    {
        int percent = brightness.Percent;
        brightnessSlider.ShowLevel(percent);
        brightnessText.Text = percent.ToString();
        if (brightnessTabText != null) brightnessTabText.Text = percent.ToString();
    }

    void Change(Action change)
    {
        try { change(); }
        catch (Exception e) { error = UiLanguage.Text("操作没有成功：", "That didn't work: ") + e.Message; }
        Update();
    }

    /// <summary>Shows a volume that was just changed elsewhere, without waiting for the next refresh.</summary>
    public void ShowVolume()
    {
        if (IsVisible && !closing) UpdateVolume();
    }

    void UpdateVolume()
    {
        string id = DefaultId(PageFlow);
        int percent = 0;
        muted = false;
        if (id != null)
        {
            try
            {
                var (level, isMuted) = audio.GetVolume(id);
                muted = isMuted;
                percent = (int)Math.Round(level * 100);
                slider.ShowLevel(percent);
                volumeText.Text = percent.ToString();
            }
            catch (Exception)
            {
                volumeText.Text = "–"; // the device can vanish between listing it and reading it
            }
        }
        else
        {
            slider.ShowLevel(0);
            volumeText.Text = "";
        }
        bool silent = muted || percent == 0;
        muteIcon.Data = tab == Tab.Input ? (silent ? Icons.MicrophoneMuted : Icons.Microphone)
            : silent ? Icons.Muted : percent < 50 ? Icons.VolumeLow : Icons.VolumeHigh;
    }

    TextBlock Note(string text) => new TextBlock
    {
        Text = text,
        Foreground = theme.SubtleText,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(12, 8, 12, 10),
    };

    static Geometry KindIcon(DeviceKind kind)
    {
        switch (kind)
        {
            case DeviceKind.Headphones: return Icons.Headphones;
            case DeviceKind.Display: return Icons.Display;
            case DeviceKind.Microphone: return Icons.Microphone;
            default: return Icons.Speaker;
        }
    }

    /// <summary>A row with an icon in a 44-wide column and text beside it.</summary>
    Grid IconRow(double height, Geometry icon, double iconSize, UIElement text)
    {
        var row = new Grid { Height = height };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(Glyph(icon, theme.Text, iconSize));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    static TextBlock RowText(string text) => new TextBlock
    {
        Text = text,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(0, 0, 12, 0),
    };

    static UIElement Glyph(Geometry icon, Brush brush, double size = 16) => Glyph(new Path { Data = icon, Fill = brush }, size);

    /// <summary>Centres an icon drawn on the 16-unit grid, scaled to the given size.</summary>
    internal static UIElement Glyph(Path path, double size = 16)
    {
        var grid = new Canvas { Width = 16, Height = 16 };
        grid.Children.Add(path);
        return new Viewbox
        {
            Child = grid,
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    Button FlatButton(UIElement content, bool selected) => FlatButton(content, selected, new CornerRadius(4));

    Button FlatButton(UIElement content, bool selected, CornerRadius corners) => FlatButton(theme, content, selected, corners);

    internal static Button FlatButton(Theme theme, UIElement content, bool selected, CornerRadius corners, Brush hover = null, Brush rest = null)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(Panel.BackgroundProperty, Brushes.Transparent); // clickable between the icon and the text
        if (rest != null)
        {
            var under = new FrameworkElementFactory(typeof(Border));
            under.SetValue(Border.CornerRadiusProperty, corners);
            under.SetValue(Border.BackgroundProperty, rest);
            grid.AppendChild(under);
        }
        var back = new FrameworkElementFactory(typeof(Border), "back");
        back.SetValue(Border.CornerRadiusProperty, corners);
        back.SetValue(Border.BackgroundProperty, hover ?? theme.Hover);
        back.SetValue(OpacityProperty, selected ? 1.0 : 0.0);
        grid.AppendChild(back);
        grid.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = grid };
        if (!selected)
            foreach (var property in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty })
            {
                var trigger = new Trigger { Property = property, Value = true };
                trigger.EnterActions.Add(FadeBack(1));
                trigger.ExitActions.Add(FadeBack(0));
                template.Triggers.Add(trigger);
            }
        return new ClickButton { Content = content, Template = template, Foreground = theme.Text, FocusVisualStyle = null };
    }

    /// <summary>
    /// A button that takes the keyboard focus with the Tab key, but not with a click. A click often rebuilds the panel,
    /// and the focus would be lost along with the button.
    /// </summary>
    sealed class ClickButton : Button
    {
        public ClickButton() => InputMethod.SetIsInputMethodSuspended(this, true);

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focusable = false;
            try { base.OnMouseLeftButtonDown(e); }
            finally { Focusable = true; }
        }
    }

    static BeginStoryboard FadeBack(double opacity)
    {
        var fade = new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(Motion.Enabled ? Motion.Fast : 0));
        Storyboard.SetTargetName(fade, "back");
        Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
        return new BeginStoryboard { Storyboard = new Storyboard { Children = { fade } } };
    }
}
