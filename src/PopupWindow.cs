using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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

/// <summary>
/// The panel above the taskbar: a page for the chosen tab, the tabs, and the volume.
/// The window itself is transparent and keeps its size, so that the panel can move and grow smoothly inside it.
/// </summary>
sealed class PopupWindow : Window
{
    enum Tab { Output, Input, Mixer, Spatial }

    const double PanelWidth = 360;
    const double Gap = 12;
    const double MaxListHeight = 350;
    const double RowGap = 2;
    const double TabWidth = 82;
    const double TabGap = 2;
    const double MaxHeightOnScreen = 900;
    const double ShadowSpace = 32;

    readonly IAudio audio;
    readonly Settings settings;
    readonly DispatcherTimer refresh;
    readonly List<MixerRow> mixerRows = new List<MixerRow>();

    Theme theme;
    readonly Grid root = new Grid();
    /// <summary>The visible panel: the shadow and the frame around the content.</summary>
    readonly Grid holder = new Grid();
    readonly TranslateTransform slide = new TranslateTransform();
    readonly Border shadow, frame;
    /// <summary>The parts that slide to their new place when the panel is rebuilt, by what they stand for.</summary>
    readonly Dictionary<string, FrameworkElement> parts = new Dictionary<string, FrameworkElement>();
    StackPanel panel, page;
    LevelSlider slider;
    TextBlock volumeText;
    Path muteIcon;
    Tab tab;
    string shownState, outputId, inputId, error;
    bool showAllOutputs, showAllInputs, muted, closing;
    Tab shownTab;
    string shownDefault;
    DeviceDrag drag;
    KeyValuePair<string, Point>? liftedFrom;
    bool chevronUp = true;

    /// <summary>When the panel last closed, so a click on the tray icon can tell "close" from "open".</summary>
    public DateTime ClosedAt { get; private set; }

    public PopupWindow(IAudio audio, Settings settings)
    {
        this.audio = audio;
        this.settings = settings;
        Title = "EmAudio";
        Width = ShadowSpace + PanelWidth + Gap;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = Theme.Font;
        FontSize = Theme.FontSize;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(SlimScrollBar.Style);

        shadow = new Border
        {
            CornerRadius = new CornerRadius(8),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = 0.28 },
        };
        frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true };
        holder.Width = PanelWidth;
        holder.HorizontalAlignment = HorizontalAlignment.Right;
        holder.VerticalAlignment = VerticalAlignment.Bottom;
        holder.Margin = new Thickness(0, 0, Gap, Gap);
        holder.RenderTransform = slide;
        holder.Children.Add(shadow);
        holder.Children.Add(frame);
        root.Children.Add(holder);
        Content = root;

        Deactivated += (s, e) => HidePanel();
        KeyDown += (s, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (drag != null) EndDrag(false);
            else HidePanel();
        };
        MouseMove += (s, e) => { if (drag != null) MoveDrag(e.GetPosition(root).Y); };
        MouseLeftButtonUp += (s, e) => { if (drag != null) EndDrag(true); };
        LostMouseCapture += (s, e) => { if (drag != null && !IsMouseCaptured) EndDrag(false); };

        // Picks up devices plugged in and volume changed elsewhere while the panel is open.
        refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        refresh.Tick += (s, e) => Update();
    }

    /// <summary>Builds and lays out the hidden panel once, so the first click doesn't wait for WPF to load.</summary>
    public void WarmUp()
    {
        if (IsVisible) return;
        new WindowInteropHelper(this).EnsureHandle();
        Prepare();
        root.Measure(new Size(Width, Height));
    }

    public void ShowPanel()
    {
        bool returning = IsVisible; // clicked again while it was sliding away
        double from = slide.Y;
        closing = false;
        holder.IsHitTestVisible = true;
        if (!returning)
        {
            Prepare();
            // A hidden window isn't laid out, so the panel's height is only known once it is shown.
            // It stays invisible until then, or it would flash up in its final place.
            holder.Opacity = 0;
            Show();
            root.InvalidateMeasure();
            holder.InvalidateMeasure();
            UpdateLayout();
            from = SlideDistance;
            holder.Opacity = 1;
            Motion.FadeIn(holder, Motion.Fast);
        }
        Motion.Run(slide, TranslateTransform.YProperty, from, 0, Motion.Slow, Motion.Settle);
        Activate();
        refresh.Start();
    }

    void Prepare()
    {
        theme = Theme.Read();
        Foreground = theme.Text;
        shadow.Background = frame.Background = theme.Background;
        frame.BorderBrush = theme.Border;
        Resources[SliderTrack.AccentKey] = theme.Accent;
        Resources[SliderTrack.RestKey] = theme.Track;
        Resources[SliderTrack.RingKey] = theme.Light ? Brushes.White : theme.Border;
        Resources[SlimScrollBar.ThumbKey] = theme.Track;
        tab = Tab.Output; // always, so that switching the output stays two clicks
        showAllOutputs = showAllInputs = false;
        shownState = null;
        error = null;

        var area = SystemParameters.WorkArea;
        Height = Math.Min(area.Height, MaxHeightOnScreen);
        Left = area.Right - Width;
        Top = area.Bottom - Height; // ends at the taskbar, so the panel seems to slide out from behind it
        Update();
    }

    /// <summary>How far down the panel has to move to be out of sight.</summary>
    double SlideDistance => holder.ActualHeight + Gap;

    public void HidePanel()
    {
        if (!IsVisible || closing) return;
        if (drag != null) EndDrag(false);
        refresh.Stop();
        ClosedAt = DateTime.UtcNow;
        closing = true;
        holder.IsHitTestVisible = false;
        double from = slide.Y;
        Motion.Run(slide, TranslateTransform.YProperty, from, SlideDistance, Motion.Normal, Motion.Leave, FinishHiding);
    }

    /// <summary>Hides the panel without waiting for it to slide away.</summary>
    public void HideAtOnce()
    {
        HidePanel();
        FinishHiding();
    }

    void FinishHiding()
    {
        if (!closing) return;
        closing = false;
        Hide();
    }

    /// <summary>Reads what the current tab shows, and rebuilds the panel only when something in it changed.</summary>
    void Update()
    {
        if (drag != null) return; // the list must hold still under the mouse
        var devices = new List<AudioDevice>();
        var apps = new List<AppVolume>();
        string spatial = null;
        try
        {
            outputId = audio.GetDefaultId(Flow.Output);
            inputId = audio.GetDefaultId(Flow.Input);
            if (tab == Tab.Output || tab == Tab.Input) devices = Visible(PageFlow);
            if (tab == Tab.Mixer) apps = audio.Apps.List();
            if (tab == Tab.Spatial) spatial = outputId == null ? "没有可用的输出设备" : audio.DescribeSpatialSound(outputId);
        }
        catch (Exception e)
        {
            outputId = inputId = null;
            error = "读取声音设备失败：" + e.Message;
        }

        // Rebuilding on every tick would lose the hover, the focus and a slider being dragged.
        string state = string.Join("\n", devices.Select(d => d.Id + "\t" + d.Name + "\t" + settings.IsFavourite(d))
            .Concat(apps.Select(a => a.Id).OrderBy(id => id, StringComparer.Ordinal)) // a name can change at any time, such as a window's title
            .Concat(new[] { tab.ToString(), outputId, inputId, spatial, error, showAllOutputs.ToString(), showAllInputs.ToString() }));
        if (state != shownState)
        {
            shownState = state;
            Build(devices, apps, spatial);
        }
        foreach (var app in apps) mixerRows.FirstOrDefault(row => row.Id == app.Id)?.Show(app);
        UpdateVolume();
    }

    /// <summary>The devices that the current page and its volume slider are about.</summary>
    Flow PageFlow => tab == Tab.Input ? Flow.Input : Flow.Output;

    /// <summary>The devices to show: all but the hidden ones. A hidden device still shows while it is in use.</summary>
    List<AudioDevice> Visible(Flow flow) =>
        audio.List(flow).Where(d => !settings.IsHidden(d) || d.Id == DefaultId(flow)).ToList();

    string DefaultId(Flow flow) => flow == Flow.Output ? outputId : inputId;

    void Build(List<AudioDevice> devices, List<AppVolume> apps, string spatial)
    {
        bool animate = IsVisible && !closing;
        double oldHeight = holder.ActualHeight;
        var oldPlaces = animate ? parts.ToDictionary(part => part.Key, part => PlaceOf(part.Value)) : null;
        if (drag != null && oldPlaces != null) oldPlaces.Remove(DeviceKey(drag.Device)); // the lifted copy moves instead
        if (oldPlaces != null && liftedFrom != null) oldPlaces[liftedFrom.Value.Key] = liftedFrom.Value.Value;
        parts.Clear();

        mixerRows.Clear();
        panel = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        page = new StackPanel { Margin = new Thickness(4, 4, 4, 8 - RowGap) }; // each row has the gap below it
        if (tab == Tab.Output || tab == Tab.Input) AddDevices(PageFlow, devices);
        if (tab == Tab.Mixer) AddApps(apps);
        if (tab == Tab.Spatial) AddSpatial(spatial);
        if (error != null) page.Children.Add(Note(error));
        panel.Children.Add(page);
        panel.Children.Add(TabBar());
        panel.Children.Add(new Border { Height = 1, Background = theme.Border });
        panel.Children.Add(VolumeRow());
        frame.Child = panel;

        if (animate) AnimateChange(oldHeight, oldPlaces);
        shownTab = tab;
        shownDefault = DefaultId(PageFlow);
    }

    /// <summary>Lets the rebuilt panel grow or shrink from its old height, and its parts slide from their old places.</summary>
    void AnimateChange(double oldHeight, Dictionary<string, Point> oldPlaces)
    {
        holder.BeginAnimation(HeightProperty, null);
        UpdateLayout();
        if (Math.Abs(holder.ActualHeight - oldHeight) > 0.5)
            Motion.Run(holder, HeightProperty, oldHeight, holder.ActualHeight, Motion.Slow, Motion.Settle);

        bool samePage = shownTab == tab;
        foreach (var part in parts)
        {
            if (!samePage && part.Key != TabKey) continue; // the page moves as a whole
            if (part.Key == AccentKey && shownDefault == DefaultId(PageFlow)) continue; // it moves along with its row
            if (oldPlaces.TryGetValue(part.Key, out var old))
            {
                var offset = old - PlaceOf(part.Value);
                if (offset.Length > 0.5) Motion.SlideFrom(part.Value, offset, Motion.Slow);
            }
            else if (part.Key != AccentKey) Motion.FadeIn(part.Value, Motion.Normal);
        }
        if (samePage) return;
        Motion.SlideFrom(page, new Vector(tab > shownTab ? 32 : -32, 0), Motion.Slow);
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

    UIElement TabBar()
    {
        var names = new[] { "输出", "输入", "合成", "空间音效" };
        var bar = new Grid { Height = 32, Margin = new Thickness(12, 0, 12, 0) };
        var mark = Part(TabKey, new Border { Background = theme.Hover, CornerRadius = new CornerRadius(4, 4, 0, 0) });
        Grid.SetColumn(mark, (int)tab * 2);
        bar.Children.Add(mark);
        for (int i = 0; i < names.Length; i++)
        {
            var target = (Tab)i;
            bool selected = target == tab;
            var text = new TextBlock
            {
                Text = names[i],
                Foreground = selected ? theme.Text : theme.SubtleText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var button = FlatButton(text, false, new CornerRadius(4, 4, 0, 0));
            AutomationProperties.SetName(button, names[i] + (selected ? "，已选中" : ""));
            button.Click += (s, e) => { tab = target; error = null; Update(); };
            // Fixed widths, so that rounding to whole pixels can't make one tab or gap wider than another.
            if (i > 0) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TabGap) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TabWidth) });
            Grid.SetColumn(button, i * 2);
            bar.Children.Add(button);
        }
        return bar;
    }

    /// <summary>
    /// Adds the other devices if open, then the row that opens them, then the favourites.
    /// So the list opens upwards, and that row and the favourites stay where they are.
    /// </summary>
    void AddDevices(Flow flow, List<AudioDevice> devices)
    {
        if (devices.Count == 0 && error == null) page.Children.Add(Note(flow == Flow.Output ? "没有可用的输出设备" : "没有可用的麦克风"));
        if (devices.Count == 0) return;
        bool IsPinned(AudioDevice d) => drag != null && d.Id == drag.Device.Id ? drag.ToPinned : settings.IsFavourite(d);
        var pinned = devices.Where(IsPinned).ToList();
        var others = devices.Where(d => !IsPinned(d)).ToList();

        // With no favourite connected, the other devices are all there is to choose from.
        bool expanded = drag != null ? drag.Expanded : IsExpanded(flow, devices);
        if (expanded) page.Children.Add(Scrolling(others.Select(device => DeviceRow(flow, device)), others.Count * (44 + RowGap)));
        if (pinned.Count > 0 || drag != null)
        {
            string noun = flow == Flow.Output ? "其他设备" : "其他麦克风";
            // Name the device in use when it would otherwise be out of sight.
            string inUse = expanded ? null : others.FirstOrDefault(d => d.Id == DefaultId(flow))?.Name;
            bool target = drag != null && !drag.ToPinned && !expanded;
            page.Children.Add(WithGap(Part(MoreKey, MoreRow(inUse != null ? noun + "：" + inUse : noun + " (" + others.Count + ")", expanded, target, () =>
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
            Text = "拖到这里，设为常用",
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
        try { devices = Visible(flow); }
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
        Build(devices, new List<AppVolume>(), null);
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
        Build(drag.Devices, new List<AppVolume>(), null);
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
            catch (Exception e) { error = "没有保存成功：" + e.Message; }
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
        if (apps.Count == 0 && error == null) page.Children.Add(Note("现在没有程序在使用声音"));
        foreach (var app in apps)
        {
            var row = new MixerRow(app, theme);
            row.LevelChosen += level => Change(() => audio.Apps.SetLevel(app.Id, level));
            row.MuteChosen += mute => Change(() => audio.Apps.SetMuted(app.Id, mute));
            mixerRows.Add(row);
        }
        page.Children.Add(Scrolling(mixerRows.Select(row => Part("app " + row.Id, row.Element)), mixerRows.Count * (56 + RowGap)));
    }

    void AddSpatial(string current)
    {
        page.Children.Add(WithGap(IconRow(44, Icons.Spatial, 16, RowText("当前：" + current))));

        var row = IconRow(44, Icons.Settings, 16, RowText("系统声音设置"));
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        var open = Glyph(Icons.Open, theme.SubtleText);
        Grid.SetColumn(open, 2);
        row.Children.Add(open);
        var button = FlatButton(row, false);
        AutomationProperties.SetName(button, "系统声音设置");
        // This page of the default output device is where Windows keeps the spatial sound choice.
        button.Click += (s, e) => Change(() => Process.Start(new ProcessStartInfo("ms-settings:sound-defaultoutputproperties") { UseShellExecute = true }));
        page.Children.Add(WithGap(button));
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

    FrameworkElement DeviceRow(Flow flow, AudioDevice device)
    {
        bool current = device.Id == DefaultId(flow);
        var row = IconRow(44, KindIcon(device.Kind), 16, RowText(device.Name));
        if (current)
            row.Children.Add(Part(AccentKey, new Border
            {
                Background = theme.Accent,
                Width = 3,
                Height = 18,
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = HorizontalAlignment.Left,
            }));

        var button = FlatButton(row, current);
        ShowNameWhenCut(button, device.Name);
        MakeDraggable(button, flow, device);
        if (drag != null && drag.Device.Id == device.Id) button.Opacity = 0.3; // marks where it would land
        AutomationProperties.SetName(button, device.Name + (current ? "，正在使用" : ""));
        button.Click += (s, e) =>
        {
            error = null;
            try { audio.SetDefault(flow, device.Id); }
            catch (Exception ex) { error = "切换失败：" + ex.Message; }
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
        AutomationProperties.SetName(button, label + (expanded ? "，已展开" : ""));
        button.Click += (s, e) => { toggle(); Update(); };
        return button;
    }

    UIElement VolumeRow()
    {
        var row = new Grid { Height = 44, Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent }; // the wheel works anywhere on the row
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        row.IsEnabled = DefaultId(PageFlow) != null;

        muteIcon = new Path { Fill = theme.Text };
        var mute = FlatButton(Glyph(muteIcon), false);
        AutomationProperties.SetName(mute, "静音");
        mute.Click += (s, e) => Change(() => audio.SetMuted(DefaultId(PageFlow), !muted));
        row.Children.Add(mute);

        slider = new LevelSlider { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, tab == Tab.Input ? "麦克风音量" : "音量");
        slider.LevelChosen += level => Change(() => audio.SetVolume(DefaultId(PageFlow), level));
        row.MouseWheel += (s, e) => slider.Value += e.Delta > 0 ? 2 : -2;
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);

        volumeText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(volumeText, 2);
        row.Children.Add(volumeText);
        return row;
    }

    void Change(Action change)
    {
        try { change(); }
        catch (Exception e) { error = "操作没有成功：" + e.Message; }
        Update();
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

    internal static Button FlatButton(Theme theme, UIElement content, bool selected, CornerRadius corners)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(Panel.BackgroundProperty, Brushes.Transparent); // clickable between the icon and the text
        var back = new FrameworkElementFactory(typeof(Border), "back");
        back.SetValue(Border.CornerRadiusProperty, corners);
        back.SetValue(Border.BackgroundProperty, theme.Hover);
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
        return new Button { Content = content, Template = template, Foreground = theme.Text, FocusVisualStyle = null };
    }

    static BeginStoryboard FadeBack(double opacity)
    {
        var fade = new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(Motion.Enabled ? Motion.Fast : 0));
        Storyboard.SetTargetName(fade, "back");
        Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
        return new BeginStoryboard { Storyboard = new Storyboard { Children = { fade } } };
    }
}
