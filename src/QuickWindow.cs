using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

/// <summary>The quick settings: tiles that switch things or open a list above them, which the user can add, remove and drag into any order.</summary>
sealed class QuickWindow : SlidingPanel
{
    const double TileHeight = 62, TileGap = 4, TilesWidth = 342, Edge = 8, BottomEdge = 4;
    /// <summary>The space beside a tile's icon and text, and the smallest text that a name which doesn't fit may get.</summary>
    const double TilePadding = 8, LeastFontSize = 10;
    /// <summary>The space between the favourite tiles and the others, with a line in the middle.</summary>
    const double SectionGap = 9;
    const double RowHeight = 44, RowGap = 2;
    /// <summary>The height of six rows, after which the lists of networks and devices scroll.</summary>
    const double LongList = 6 * (RowHeight + RowGap);
    /// <summary>How long a switch still shows what was asked of it, although Windows says otherwise.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    /// <summary>How long the panel stays without the mouse once a window that it opened has taken the focus, and how long to wait for that window.</summary>
    static readonly TimeSpan Stay = TimeSpan.FromSeconds(1.5), WindowPatience = TimeSpan.FromSeconds(10);

    /// <summary>The font of the small texts, which belongs to the window's own font.</summary>
    public FontFamily SmallFont { get; set; } = Theme.SmallFont;

    readonly IQuickSettings quick;
    readonly Settings settings;
    readonly DispatcherTimer refresh, leave;
    /// <summary>Until when the loss of the focus is taken for the work of a window that was opened from here.</summary>
    DateTime leavesUntil;
    /// <summary>When the mouse was last over the panel, while a window that was opened from it has the focus.</summary>
    DateTime mouseLeftAt;
    /// <summary>The page of the Windows settings that was opened last.</summary>
    string openedPage;
    ContextMenu menu;

    // What was last read, which stays for the next time that the panel opens.
    Dictionary<Tile, TileState> states = new Dictionary<Tile, TileState>();
    readonly Dictionary<Tile, QuickList> lists = new Dictionary<Tile, QuickList>();
    bool readingTiles, readingList;
    DateTime listReadAt;

    // What was asked of Windows and isn't done yet.
    readonly Dictionary<Tile, Pending> pendingTiles = new Dictionary<Tile, Pending>();
    readonly Dictionary<string, Pending> pendingRows = new Dictionary<string, Pending>();
    readonly Dictionary<string, string> busyRows = new Dictionary<string, string>();

    /// <summary>The tile whose list is open.</summary>
    Tile? open;
    readonly CalendarPanels calendar;
    readonly FocusTimer focus;
    /// <summary>The row that shows a password box or a button below it.</summary>
    string expandedRow;
    string password = "", error, shownList;

    readonly Dictionary<Tile, TileView> views = new Dictionary<Tile, TileView>();
    List<Tile> order;
    /// <summary>How many of the first tiles are the favourites.</summary>
    int favourites;
    /// <summary>While the line below the favourites is dragged: how many they were.</summary>
    int? dividerFrom;
    TileDrag drag;
    Canvas tiles;
    Border divider;
    TranslateTransform dividerPlace;
    /// <summary>The height that the space of the tiles has, or is moving to.</summary>
    double tilesHeight;
    Border listPlace, tilesPlace;
    ScrollViewer scroller;
    RotateTransform chevronTurn;
    Button chevron;

    sealed class Pending
    {
        /// <summary>1 or 0 for on or off, or the number of the option in a row with radio buttons.</summary>
        public int Value;
        /// <summary>When Windows had done what was asked, or null until then.</summary>
        public DateTime? DoneAt;
    }

    sealed class TileView
    {
        public Button Button;
        public Border Back;
        public Decorator Icon;
        public TextBlock Text;
        /// <summary>Tells that the tile opens a list or a window, or null.</summary>
        public Decorator Arrow;
        /// <summary>The whole name, when the tile has no room for it, or null.</summary>
        public string WholeName;
        public readonly TranslateTransform Place = new TranslateTransform();
        public bool? On;
    }

    /// <summary>A tile being dragged to another place.</summary>
    sealed class TileDrag
    {
        public Tile Tile;
        public List<Tile> Order;
        public int Favourites;
        /// <summary>Where on the tile the mouse took hold.</summary>
        public Vector Grip;
    }

    /// <summary>Where the tiles go, and where the favourites and all of them end.</summary>
    sealed class Arrangement
    {
        public readonly Dictionary<Tile, Point> Places = new Dictionary<Tile, Point>();
        public double FavouritesEnd, End;
    }

    /// <summary>The timer that was started in the calendar has run out.</summary>
    public event Action FocusEnded;

    public QuickWindow(IQuickSettings quick, Settings settings, INotices notices)
    {
        this.quick = quick;
        this.settings = settings;
        focus = new FocusTimer(notices);
        focus.Ended += () => FocusEnded?.Invoke();
        calendar = new CalendarPanels(PanelWidth, settings, notices, focus, address => Open(address), ShowError, () => Opened);
        holder.Children.Add(calendar);
        frame.SizeChanged += (s, e) => GiveRoom();
        KeyDown += (s, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (drag != null) EndDrag(false);
            else if (dividerFrom != null) EndDivider(false);
            else if (expandedRow != null) Expand(null);
            else HidePanel();
        };
        MouseMove += (s, e) => { if (drag != null) MoveDrag(e.GetPosition(tiles)); };
        MouseLeftButtonUp += (s, e) => { if (drag != null) EndDrag(true); };
        LostMouseCapture += (s, e) => { if (!IsMouseCaptured && drag != null) EndDrag(false); };
        refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (s, e) => Read();
        leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        leave.Tick += (s, e) =>
        {
            if (IsActive) leave.Stop(); // the user came back to it
            else if (MouseIsOver) mouseLeftAt = DateTime.UtcNow;
            else if (DateTime.UtcNow - mouseLeftAt >= Stay) HidePanel();
        };
        // What has a menu of its own, such as a tile, doesn't let this happen.
        frame.MouseRightButtonUp += (s, e) =>
        {
            if (drag != null || dividerFrom != null || listPlace.IsMouseOver) return;
            e.Handled = true;
            menu = new TileMenu().Open(this, theme, SmallFont, ShownNameOf, tile => order.Contains(tile), SetThere, () => settings.TilesPerRow, SetTilesPerRow);
        };
    }

    /// <summary>The calendar and the notifications can take the whole height.</summary>
    protected override double MostHeight => double.PositiveInfinity;

    protected override double Above => calendar.Reach;

    void GiveRoom() => calendar.SetRoom(Height - 2 * Gap - frame.ActualHeight);

    /// <summary>Puts back what a running timer changed, at the end of the program.</summary>
    public void StopFocus() => focus.StopAtOnce();

    protected override void Prepare()
    {
        calendar.Close(false);
        ReadTheme();
        open = null;
        expandedRow = shownList = error = null;
        password = "";
        pendingTiles.Clear();
        pendingRows.Clear();
        // A text can be in the language that was chosen before.
        lists.Clear();
        Build();
        TakePlace();
        if (!settings.CalendarOpen || !order.Contains(Tile.Calendar)) return;
        GiveRoom();
        calendar.Open(false);
    }

    /// <summary>Makes everything in the panel, in the present colours and without the open list.</summary>
    void Build()
    {
        listPlace = new Border { ClipToBounds = true };
        tiles = new Canvas { Width = TilesWidth, HorizontalAlignment = HorizontalAlignment.Left };
        dividerFrom = null;
        divider = Divider();
        var tilesSpace = new Grid();
        tilesSpace.Children.Add(divider);
        tilesSpace.Children.Add(tiles);
        tilesPlace = new Border { ClipToBounds = true, Padding = new Thickness(Edge, Edge, 0, 0), Child = tilesSpace };
        // While a tile is dragged, the panel can grow and move under the still mouse.
        tilesPlace.SizeChanged += (s, e) => { if (drag != null) MoveDrag(Mouse.GetPosition(tiles)); };
        chevron = Chevron();
        var panel = new StackPanel();
        panel.Children.Add(listPlace);
        panel.Children.Add(tilesPlace);
        panel.Children.Add(chevron);
        frame.Child = panel;

        order = QuickTiles.Parse(settings.TileOrder, settings.RemovedTiles);
        views.Clear();
        foreach (var tile in order) AddTile(tile);
        favourites = settings.FavouriteTiles is int count ? Math.Max(1, Math.Min(count, order.Count)) : RowEnds()[0];
        PlaceTiles(false);
        ShowTiles();
        calendar.Prepare(theme, SmallFont);
    }

    /// <summary>Makes the panel anew when Windows has other colours now, which can also be chosen here.</summary>
    void FollowTheme()
    {
        if (drag != null || dividerFrom != null || password != "" || Theme.Read().IsLike(theme)) return;
        ReadTheme();
        Build();
        shownList = null;
        ShowList(false);
    }

    protected override void OnShown()
    {
        refresh.Start();
        if (calendar.IsOpen) calendar.Start();
        Read();
    }

    protected override void OnHiding()
    {
        if (drag != null) EndDrag(false);
        EndDivider(false);
        if (menu != null) menu.IsOpen = false;
        leave.Stop();
        leavesUntil = default;
        refresh.Stop();
        calendar.Stop();
        password = "";
    }

    // Windows that open from here

    /// <summary>To be called before something opens a window, which will take the focus from the panel.</summary>
    void ExpectWindow()
    {
        leave.Stop();
        leavesUntil = DateTime.UtcNow + WindowPatience;
    }

    /// <summary>The panel stays beside a window that was opened from it while the mouse is over it, and for a moment after, so that a second click can close that again.</summary>
    protected override bool StaysWithoutFocus()
    {
        if (leave.IsEnabled) return true;
        if (DateTime.UtcNow > leavesUntil) return false;
        leavesUntil = default;
        mouseLeftAt = DateTime.UtcNow;
        leave.Start();
        return true;
    }

    /// <summary>Asked of Windows, as WPF can miss that the mouse leaves a window without the focus.</summary>
    bool MouseIsOver
    {
        get
        {
            var mouse = System.Windows.Forms.Cursor.Position;
            return new Rect(holder.PointToScreen(new Point(0, -Above)), holder.PointToScreen(new Point(holder.ActualWidth, holder.ActualHeight))).Contains(mouse.X, mouse.Y);
        }
    }

    /// <summary>Opens a page. The second time in a row, it closes the window of the Windows settings instead, if that is still open.</summary>
    async void Open(string address, bool canClose = true)
    {
        ExpectWindow();
        bool again = canClose && address == openedPage && address.StartsWith("ms-settings:"), closed = false;
        bool done = await Do(() =>
        {
            closed = again && quick.CloseSettings();
            if (!closed) quick.Open(address);
        });
        openedPage = done && !closed ? address : null;
        if (!done || closed) leavesUntil = default;
    }

    /// <summary>Opens the menu with the way to a page of the Windows settings.</summary>
    void OpenPageMenu(string page, MouseButtonEventArgs e)
    {
        if (drag != null || dividerFrom != null) return;
        e.Handled = true;
        menu = DeviceMenu.Open(this, theme, UiLanguage.Text("系统设置", "Windows settings"), () => Open(page, false));
    }

    void OpenCalendarMenu(MouseButtonEventArgs e)
    {
        if (drag != null || dividerFrom != null) return;
        e.Handled = true;
        menu = DeviceMenu.OpenForCalendar(this, theme, SmallFont, address => Open(address, false));
    }

    // The tiles

    void AddTile(Tile tile)
    {
        var view = new TileView { Icon = new Decorator { HorizontalAlignment = HorizontalAlignment.Left }, Text = new TextBlock { FontFamily = SmallFont, Height = 16, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) } };
        var content = new StackPanel { Margin = new Thickness(TilePadding, 0, TilePadding, 0), VerticalAlignment = VerticalAlignment.Center };
        if (ArrowOf(tile) != null)
        {
            view.Arrow = new Decorator { HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0.5 };
            var top = new Grid();
            top.Children.Add(view.Icon);
            top.Children.Add(view.Arrow);
            content.Children.Add(top);
        }
        else content.Children.Add(view.Icon);
        content.Children.Add(view.Text);
        view.Back = new Border { CornerRadius = new CornerRadius(4), Child = content };
        view.Icon.Child = QuickTiles.IconOf(tile).Element(theme.Text);
        if (view.Arrow != null) view.Arrow.Child = ArrowOf(tile).Element(theme.Text);
        view.Button = PopupWindow.FlatButton(theme, view.Back, false, new CornerRadius(4), theme.TileHover, theme.Tile);
        view.Button.Height = TileHeight;
        view.Button.FontFamily = FontFamily;
        view.Button.FontSize = FontSize;
        NameTile(tile, view);
        view.Button.RenderTransform = view.Place;
        view.Button.Click += (s, e) => Press(tile);
        view.Button.MouseRightButtonUp += (s, e) =>
        {
            if (tile == Tile.Calendar) OpenCalendarMenu(e);
            else OpenPageMenu(QuickTiles.PageOf(tile), e);
        };
        MakeDraggable(view.Button, tile);
        views[tile] = view;
        tiles.Children.Add(view.Button);
    }

    /// <summary>All tiles are equally wide: 65 when there are five in a row, 82 when there are four.</summary>
    double TileWidth => Math.Floor((TilesWidth + TileGap) / settings.TilesPerRow) - TileGap;

    /// <summary>What a tile is called here. Five in a row have no room for the longer names.</summary>
    string ShownNameOf(Tile tile) => settings.TilesPerRow == 5 ? QuickTiles.ShortNameOf(tile) : QuickTiles.NameOf(tile);

    /// <summary>
    /// Gives a tile its width and its name, in a smaller text if that doesn't fit otherwise. When it doesn't
    /// fit in the smallest one either, the tile gets its short name, and as a last resort that is cut off.
    /// </summary>
    void NameTile(Tile tile, TileView view)
    {
        view.Button.Width = TileWidth;
        // On a scaled screen the text and its space are rounded to whole pixels, which can take up to 1.
        double room = TileWidth - 2 * TilePadding - 1;
        string whole = QuickTiles.NameOf(tile);
        bool Fits(string name)
        {
            for (double size = Theme.SmallFontSize; size >= LeastFontSize; size--)
            {
                var sample = new TextBlock { Text = name, FontFamily = SmallFont, FontSize = size };
                sample.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                view.Text.Text = name;
                view.Text.FontSize = size;
                if (sample.DesiredSize.Width <= room) return true;
            }
            return false;
        }
        bool fits = Fits(ShownNameOf(tile)) || Fits(QuickTiles.ShortNameOf(tile));
        view.WholeName = fits && view.Text.Text == whole ? null : whole;
    }

    /// <summary>Shows four or five tiles in a row. The favourites stay the same ones, with a row more if they need it.</summary>
    void SetTilesPerRow(int count)
    {
        if (count == settings.TilesPerRow) return;
        settings.SetTilesPerRow(count);
        foreach (var pair in views) NameTile(pair.Key, pair.Value);
        SaveTiles();
        ShowTiles();
        PlaceTiles(true);
    }

    /// <summary>
    /// Where the tiles go in the given order, row by row. The first ones are
    /// the favourites, which stay when the panel is folded; the others start a row of their own below them.
    /// </summary>
    Arrangement Arrange(List<Tile> order, int favourites)
    {
        var result = new Arrangement();
        double y = 0;
        int column = 0;
        for (int i = 0; i < order.Count; i++)
        {
            if (i == favourites)
            {
                column = 0;
                y += TileHeight + SectionGap;
            }
            else if (column == settings.TilesPerRow)
            {
                column = 0;
                y += TileHeight + TileGap;
            }
            if (i < favourites) result.FavouritesEnd = y + TileHeight;
            result.Places[order[i]] = new Point(column * (TileWidth + TileGap), y);
            result.End = y + TileHeight;
            column++;
        }
        return result;
    }

    /// <summary>After how many tiles each row ends when there is no division.</summary>
    List<int> RowEnds()
    {
        var places = Arrange(order, order.Count).Places;
        return Enumerable.Range(1, order.Count).Where(i => i == order.Count || places[order[i]].Y > places[order[i - 1]].Y).ToList();
    }

    /// <summary>Moves all tiles but the dragged one to their places.</summary>
    void PlaceTiles(bool animate)
    {
        var shown = drag?.Order ?? order;
        int count = drag?.Favourites ?? favourites;
        var arranged = Arrange(shown, count);
        for (int i = 0; i < shown.Count; i++)
        {
            var view = views[shown[i]];
            // What the folded panel hides can't be reached with the keyboard either.
            view.Button.IsTabStop = !settings.TilesFolded || i < count;
            if (shown[i] == drag?.Tile) continue;
            var place = arranged.Places[shown[i]];
            Move(view.Place, TranslateTransform.XProperty, view.Place.X, place.X, animate);
            Move(view.Place, TranslateTransform.YProperty, view.Place.Y, place.Y, animate);
        }

        // Without tiles below it, the line only shows while something can be dragged there.
        bool divided = count < shown.Count, moving = drag != null || dividerFrom != null;
        divider.Visibility = divided || moving ? Visibility.Visible : Visibility.Collapsed;
        Move(dividerPlace, TranslateTransform.YProperty, dividerPlace.Y, arranged.FavouritesEnd, animate);
        double end = settings.TilesFolded ? arranged.FavouritesEnd
            : divided || !moving ? arranged.End
            : arranged.FavouritesEnd + SectionGap + (drag != null ? TileHeight : 0);
        tilesHeight = Edge + end;
        double old = tilesPlace.ActualHeight;
        tilesPlace.BeginAnimation(HeightProperty, null);
        tilesPlace.Height = tilesHeight;
        if (animate && Math.Abs(tilesHeight - old) > 0.5) Motion.Run(tilesPlace, HeightProperty, old, tilesHeight, Motion.Slow, Motion.Settle);
    }

    /// <summary>The line below the favourites, which can be dragged to take whole rows in or out.</summary>
    Border Divider()
    {
        var line = new Border { Height = 1, Background = theme.Border };
        var place = new Border
        {
            Height = SectionGap,
            Width = TilesWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent, // so that the mouse finds it
            Cursor = Cursors.SizeNS,
            ToolTip = UiLanguage.Text("拖动可以调整常用区", "Drag to change how many rows stay when folded"),
            Child = line,
            RenderTransform = dividerPlace = new TranslateTransform(),
        };
        void Colour()
        {
            bool held = place.IsMouseOver || dividerFrom != null;
            line.Background = held ? theme.SubtleText : theme.Border;
        }
        place.MouseEnter += (s, e) => Colour();
        place.MouseLeave += (s, e) => Colour();
        place.MouseLeftButtonDown += (s, e) =>
        {
            if (drag != null || settings.TilesFolded || !place.CaptureMouse()) return;
            dividerFrom = favourites;
            Colour();
        };
        place.MouseMove += (s, e) =>
        {
            if (dividerFrom == null) return;
            double mouse = e.GetPosition(tiles).Y - SectionGap / 2;
            var nearest = RowEnds().Append(favourites).OrderBy(count => Math.Abs(Arrange(order, count).FavouritesEnd - mouse)).First();
            if (nearest == favourites) return;
            favourites = nearest;
            PlaceTiles(true);
        };
        place.MouseLeftButtonUp += (s, e) => EndDivider(true);
        place.LostMouseCapture += (s, e) =>
        {
            EndDivider(false);
            Colour();
        };
        return place;
    }

    void EndDivider(bool keep)
    {
        if (dividerFrom == null) return;
        int from = dividerFrom.Value;
        dividerFrom = null;
        divider.ReleaseMouseCapture();
        if (!keep) favourites = from;
        else if (favourites != from) SaveTiles();
        PlaceTiles(true);
    }

    void SaveTiles()
    {
        try { settings.SetTiles(QuickTiles.Format(order), QuickTiles.Removed(order), favourites); }
        catch (Exception e) { ShowError(UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message); }
    }

    /// <summary>Adds a tile at the end or takes it away. The last one stays, as there would be nothing left to click.</summary>
    void SetThere(Tile tile, bool there)
    {
        if (there == order.Contains(tile) || !there && order.Count == 1) return;
        if (there)
        {
            AddTile(tile);
            order.Add(tile);
            var place = Arrange(order, favourites).Places[tile];
            views[tile].Place.X = place.X;
            views[tile].Place.Y = place.Y;
            Motion.FadeIn(views[tile].Button, Motion.Normal);
        }
        else
        {
            if (open == tile) OpenList(null);
            if (tile == Tile.Calendar && settings.CalendarOpen) ShowCalendar(false);
            if (order.IndexOf(tile) < favourites) favourites = Math.Max(1, favourites - 1);
            order.Remove(tile);
            tiles.Children.Remove(views[tile].Button);
            views.Remove(tile);
        }
        SaveTiles();
        ShowTiles();
        // Folded, the new tile would be out of sight.
        if (there && settings.TilesFolded) Fold(false);
        else PlaceTiles(true);
    }

    static void Move(TranslateTransform shift, DependencyProperty property, double from, double to, bool animate)
    {
        shift.SetValue(property, to);
        if (!animate) shift.BeginAnimation(property, null);
        else if (Math.Abs(from - to) > 0.5) Motion.Run(shift, property, from, to, Motion.Slow, Motion.Settle);
    }

    TileState StateOf(Tile tile) => QuickTiles.IsPage(tile) ? new TileState { Page = QuickTiles.PageOf(tile) } : states.TryGetValue(tile, out var state) ? state : new TileState();

    bool IsOn(Tile tile) => tile == Tile.Calendar ? settings.CalendarOpen : Expect(pendingTiles, tile, StateOf(tile).On ? 1 : 0) == 1;

    /// <summary>What a switch shows: what it was turned to, or else what Windows says.</summary>
    static int Expect<T>(Dictionary<T, Pending> pending, T key, int actual) => pending.TryGetValue(key, out var wanted) ? wanted.Value : actual;

    /// <summary>Goes back to what Windows says, once that was read after the change and agrees with it, or takes too long to.</summary>
    static void Settle<T>(Dictionary<T, Pending> pending, DateTime readAt, Func<T, int> actual)
    {
        foreach (var pair in pending.ToList())
        {
            var done = pair.Value.DoneAt;
            if (done != null && readAt > done && (actual(pair.Key) == pair.Value.Value || readAt - done > Patience)) pending.Remove(pair.Key);
        }
    }

    /// <summary>Lets a switch show what is asked of it while that is done. When it fails, the switch goes back.</summary>
    async Task Turn<T>(Dictionary<T, Pending> pending, T key, int value, Action action)
    {
        var wanted = pending[key] = new Pending { Value = value };
        error = null;
        ShowTiles();
        ShowList();
        if (await Do(action)) wanted.DoneAt = DateTime.UtcNow;
        else if (pending.TryGetValue(key, out var last) && last == wanted) pending.Remove(key);
        ReadAgain();
    }

    static QuickArt ArrowOf(Tile tile) => QuickTiles.HasList(tile) ? QuickArt.ChevronUp : QuickTiles.LeadsAway(tile) ? QuickArt.Jump : null;

    void ShowTiles()
    {
        foreach (var pair in views)
        {
            var view = pair.Value;
            var state = StateOf(pair.Key);
            bool on = IsOn(pair.Key);
            string name = QuickTiles.NameOf(pair.Key);
            view.Back.Background = on ? theme.Accent : open == pair.Key || drag?.Tile == pair.Key ? theme.TileHover : Brushes.Transparent;
            if (view.On != on)
            {
                view.On = on;
                view.Text.Foreground = on ? Brushes.White : theme.Text;
                view.Icon.Child = QuickTiles.IconOf(pair.Key).Element(view.Text.Foreground);
                if (view.Arrow != null) view.Arrow.Child = ArrowOf(pair.Key).Element(view.Text.Foreground);
            }
            view.Back.Opacity = state.Exists ? 1 : 0.4;
            view.Button.ToolTip = !state.Exists ? UiLanguage.Text("这台电脑不支持", "Not available on this computer")
                : QuickTiles.IsPage(pair.Key) ? UiLanguage.Text("打开 Windows 设置", "Open the Windows settings")
                : state.Page != null ? UiLanguage.Text("在 Windows 设置里打开或关闭", "Turn on or off in the Windows settings") : null;
            if (view.WholeName != null) view.Button.ToolTip = view.WholeName + (view.Button.ToolTip is string tip ? "\n" + tip : "");
            AutomationProperties.SetName(view.Button, name + (on ? UiLanguage.Text("，已打开", ", on") : ""));
        }
    }

    void Press(Tile tile)
    {
        error = null;
        var state = StateOf(tile);
        if (tile == Tile.Calendar) ShowCalendar(!settings.CalendarOpen);
        else if (QuickTiles.HasList(tile)) OpenList(open == tile ? (Tile?)null : tile);
        else if (!state.Exists) ShowError(UiLanguage.Text("这台电脑不支持", "This computer doesn't support ") + QuickTiles.NameOf(tile) + UiLanguage.Text("。", "."));
        else if (state.Page != null) Open(state.Page);
        else Turn(tile);
    }

    async void Turn(Tile tile)
    {
        bool on = !IsOn(tile);
        if (on && QuickTiles.LeadsAway(tile)) ExpectWindow();
        await Turn(pendingTiles, tile, on ? 1 : 0, () => quick.SwitchTile(tile, on));
    }

    /// <summary>Does something in the background. When it fails, the panel says why.</summary>
    async Task<bool> Do(Action action)
    {
        try
        {
            await Task.Run(action);
            return true;
        }
        catch (Exception e)
        {
            ShowError(UiLanguage.Text("操作没有成功：", "That didn't work: ") + e.GetBaseException().Message);
            return false;
        }
    }

    void ShowError(string text)
    {
        error = text;
        ShowList();
    }

    Button Chevron()
    {
        var line = new Path
        {
            Data = Geometry.Parse("M0.5 5.5L8 0.5 15.5 5.5"),
            Stroke = theme.Text,
            StrokeThickness = 1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 16,
            Height = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Opacity = 0.5,
        };
        line.RenderTransform = chevronTurn = new RotateTransform(settings.TilesFolded ? 0 : 180); // it points to where the panel goes
        var button = PopupWindow.FlatButton(theme, line, false, new CornerRadius(4), Brushes.Transparent);
        // Only the arrow itself answers to the mouse and the keyboard.
        void Light()
        {
            double from = line.Opacity;
            line.Opacity = button.IsMouseOver || button.IsKeyboardFocused ? 1 : 0.5;
            Motion.Run(line, OpacityProperty, from, line.Opacity, Motion.Fast, Motion.Settle);
        }
        button.MouseEnter += (s, e) => Light();
        button.MouseLeave += (s, e) => Light();
        button.IsKeyboardFocusedChanged += (s, e) => Light();
        button.Height = 20;
        button.Margin = new Thickness(Edge, TileGap, Edge, BottomEdge);
        button.Click += (s, e) => Fold(!settings.TilesFolded);
        NameChevron(button);
        return button;
    }

    static string FoldName(bool folded) => folded ? UiLanguage.Text("展开", "Show more") : UiLanguage.Text("折叠", "Show less");

    void NameChevron(Button button) => AutomationProperties.SetName(button, FoldName(settings.TilesFolded));

    void Fold(bool folded)
    {
        try { settings.SetTilesFolded(folded); }
        catch (Exception e) { ShowError(UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message); }
        double from = chevronTurn.Angle;
        chevronTurn.Angle = folded ? 0 : 180;
        Motion.Run(chevronTurn, RotateTransform.AngleProperty, from, chevronTurn.Angle, Motion.Normal, Motion.Settle);
        NameChevron(chevron);
        PlaceTiles(true);
        shownList = null; // it can have more or less room now
        ShowList();
    }

    // Dragging

    /// <summary>Starts a drag once the mouse has moved far enough from where it pressed the tile.</summary>
    void MakeDraggable(Button button, Tile tile)
    {
        Point? pressed = null;
        button.PreviewMouseLeftButtonDown += (s, e) => pressed = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (s, e) => pressed = null;
        button.PreviewMouseMove += (s, e) =>
        {
            if (pressed == null || drag != null || e.LeftButton != MouseButtonState.Pressed) return;
            var moved = e.GetPosition(button) - pressed.Value;
            if (moved.Length < 6) return;
            BeginDrag(tile, (Vector)pressed.Value, e.GetPosition(tiles));
            pressed = null;
            e.Handled = true;
        };
    }

    void BeginDrag(Tile tile, Vector grip, Point mouse)
    {
        // Takes the mouse from the tile, which therefore isn't clicked. This already raises mouse
        // events, so it has to come before the drag exists.
        if (!CaptureMouse()) return;
        drag = new TileDrag { Tile = tile, Order = order.ToList(), Favourites = favourites, Grip = grip };
        Panel.SetZIndex(views[tile].Button, 1);
        ShowTiles();
        PlaceTiles(true); // there can be more room now
        MoveDrag(mouse);
    }

    void MoveDrag(Point mouse)
    {
        var view = views[drag.Tile];
        var place = mouse - drag.Grip;
        double lowest = tilesHeight - Edge - TileHeight;
        place.X = Math.Max(0, Math.Min(place.X, TilesWidth - view.Button.Width));
        place.Y = Math.Max(0, Math.Min(place.Y, lowest));
        view.Place.BeginAnimation(TranslateTransform.XProperty, null);
        view.Place.BeginAnimation(TranslateTransform.YProperty, null);
        view.Place.X = place.X;
        view.Place.Y = place.Y;

        // It belongs to the favourites while it is above the line. One of them has to stay, and folded
        // the others would be out of sight.
        var others = drag.Order.Where(tile => tile != drag.Tile).ToList();
        bool isFavourite = drag.Order.IndexOf(drag.Tile) < drag.Favourites;
        int otherFavourites = drag.Favourites - (isFavourite ? 1 : 0);
        bool above = place.Y + TileHeight / 2 < Arrange(drag.Order, drag.Favourites).FavouritesEnd + SectionGap / 2;
        bool favourite = above || settings.TilesFolded || otherFavourites == 0;
        int count = otherFavourites + (favourite ? 1 : 0);

        // It takes the place that it would come to rest nearest to. Judged by where the tiles end up, not by where
        // they are sliding, and with some preference for the present place, so that it can't flicker between two.
        double Distance(List<Tile> order) => (Arrange(order, count).Places[drag.Tile] - place).Length;
        var best = drag.Order;
        double nearest = favourite == isFavourite ? Distance(best) - 6 : double.MaxValue;
        for (int i = favourite ? 0 : otherFavourites; i <= (favourite ? otherFavourites : others.Count); i++)
        {
            var candidate = others.ToList();
            candidate.Insert(i, drag.Tile);
            double distance = Distance(candidate);
            if (distance >= nearest) continue;
            nearest = distance;
            best = candidate;
        }
        if (count == drag.Favourites && best.SequenceEqual(drag.Order)) return;
        drag.Order = best;
        drag.Favourites = count;
        PlaceTiles(true);
    }

    void EndDrag(bool drop)
    {
        var ended = drag;
        drag = null;
        ReleaseMouseCapture();
        Panel.SetZIndex(views[ended.Tile].Button, 0);
        if (drop && (ended.Favourites != favourites || !ended.Order.SequenceEqual(order)))
        {
            order = ended.Order;
            favourites = ended.Favourites;
            SaveTiles();
        }
        PlaceTiles(true);
        ShowTiles();
    }

    // Reading

    /// <summary>Reads everything in the background, unless that is still going on.</summary>
    void Read()
    {
        ReadTiles();
        ReadList(false);
        if (calendar.IsOpen) calendar.Read();
    }

    async void ReadTiles()
    {
        if (readingTiles) return;
        readingTiles = true;
        var started = DateTime.UtcNow;
        try { states = await Task.Run(quick.ReadTiles); }
        catch (Exception) { } // each tile keeps what it showed
        readingTiles = false;
        Settle(pendingTiles, started, tile => StateOf(tile).On ? 1 : 0);
        await Opened;
        if (!IsVisible || closing) return;
        FollowTheme();
        ShowTiles();
        ShowList();
    }

    async void ReadList(bool now)
    {
        if (readingList || open == null) return;
        // The lists change seldom, and finding the Bluetooth devices takes some work.
        if (!now && DateTime.UtcNow - listReadAt < TimeSpan.FromSeconds(3)) return;
        readingList = true;
        var tile = open.Value;
        var started = DateTime.UtcNow;
        QuickList found;
        try { found = await Task.Run(() => quick.ReadList(tile)); }
        catch (Exception e) { found = new QuickList { Note = UiLanguage.Text("读取失败：", "Couldn't read: ") + e.GetBaseException().Message }; }
        readingList = false;
        listReadAt = DateTime.UtcNow;
        lists[tile] = found;
        Settle(pendingRows, started, id => found.Rows.FirstOrDefault(row => row.Id == id) is QuickRow row ? ValueOf(row) : 0);
        if (!IsVisible || closing) return;
        ShowList();
        if (open != null && open != tile) ReadList(true); // another list was opened meanwhile
    }

    void ReadAgain()
    {
        if (!IsVisible || closing) return;
        ReadTiles();
        ReadList(true);
    }

    /// <summary>Shows or hides the calendar and the notifications. They stay so until the tile is clicked again, also when the panel is closed meanwhile.</summary>
    void ShowCalendar(bool show)
    {
        try { settings.SetCalendarOpen(show); }
        catch (Exception e) { error = UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message; }
        if (show)
        {
            GiveRoom();
            calendar.Open(true);
            calendar.Start();
        }
        else calendar.Close(true);
        ShowTiles();
        ShowList();
    }

    // The list

    void OpenList(Tile? tile)
    {
        open = tile;
        expandedRow = null;
        password = "";
        ShowTiles();
        ShowList();
        ReadList(true);
    }

    void Expand(string row)
    {
        expandedRow = row;
        password = "";
        ShowList();
    }

    /// <summary>Shows the open list, and makes it anew only when something in it changed.</summary>
    void ShowList(bool animate = true)
    {
        QuickList list = null;
        if (open != null) lists.TryGetValue(open.Value, out list);
        var rows = list?.Rows ?? new List<QuickRow>();
        // A row that is gone can't stay open, except that a network can drop out of the list for a moment.
        if (expandedRow != null && password == "" && list != null && rows.All(row => row.Id != expandedRow)) expandedRow = null;
        string state = string.Join("\n", rows.Select(row => string.Join("\t", row.Id, row.Name, row.Group, DetailOf(row), row.Current, row.Action, Value(row), row.Page))
            .Concat(new[] { open?.ToString(), list == null ? "reading" : list.Note, open == null ? null : IsOn(open.Value).ToString(), expandedRow, error }));
        if (state == shownList) return;
        // Making it anew would take the cursor out of the password box.
        if (expandedRow != null && password != "" && error == null) return;
        shownList = state;

        double offset = scroller?.VerticalOffset ?? 0;
        double old = listPlace.ActualHeight;
        PasswordBox box = null;
        if (open == null && error == null)
        {
            listPlace.Height = 0;
            var gone = listPlace.Child;
            void Clear()
            {
                if (open != null || error != null || listPlace.Child != gone) return;
                listPlace.Child = null;
                scroller = null;
            }
            if (IsVisible && old > 0) Motion.Run(listPlace, HeightProperty, old, 0, Motion.Slow, Motion.Settle, Clear);
            else Clear();
            return;
        }

        var content = new StackPanel { Margin = new Thickness(4, 4, 4, 0), VerticalAlignment = VerticalAlignment.Top };
        if (open != null)
        {
            var lines = new StackPanel();
            string group = null;
            foreach (var row in rows)
            {
                if (row.Group != group && row.Group != null) lines.Children.Add(Heading(row.Group));
                group = row.Group;
                lines.Children.Add(Row(row));
                if (row.Id == expandedRow) lines.Children.Add(row.Action == RowAction.AskPassword ? PasswordLine(row, out box) : DisconnectLine(row));
            }
            if (list == null) lines.Children.Add(Note(UiLanguage.Text("正在读取…", "Reading…"), null));
            else if (list.Note != null) lines.Children.Add(Note(list.Note, list.NotePage));
            scroller = new ScrollViewer
            {
                Content = lines,
                MaxHeight = MaxListHeight(open.Value),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
            };
            content.Children.Add(scroller);
        }
        if (error != null) content.Children.Add(Note(error, null));
        if (open != null) content.Children.Add(Footer(open.Value));
        content.Children.Add(new Border { Height = 1, Background = theme.Border, Margin = new Thickness(0, RowGap, 0, 0) });

        listPlace.Child = content;
        listPlace.Height = double.NaN;
        listPlace.BeginAnimation(HeightProperty, null);
        if (!IsVisible) return;
        UpdateLayout();
        scroller?.ScrollToVerticalOffset(offset);
        if (animate && Math.Abs(listPlace.ActualHeight - old) > 0.5) Motion.Run(listPlace, HeightProperty, old, listPlace.ActualHeight, Motion.Slow, Motion.Settle);
        box?.Focus();
    }

    /// <summary>The space that the screen leaves for the rows, and for long lists that of six rows.</summary>
    double MaxListHeight(Tile tile)
    {
        const double Others = 2 * Gap + 4 + RowHeight + 3 * RowGap + 60; // the footer, and room for a note
        double room = Math.Max(RowHeight * 2, Height - Others - tilesHeight - chevron.Height - TileGap - BottomEdge);
        return tile == Tile.Wlan || tile == Tile.Bluetooth ? Math.Min(LongList, room) : room;
    }

    /// <summary>What a row's switch or radio buttons say, as Windows has it.</summary>
    static int ValueOf(QuickRow row) => row.Options != null ? row.Picked : row.On ? 1 : 0;

    /// <summary>The same as it is to be shown.</summary>
    int Value(QuickRow row) => row.Action == RowAction.Switch || row.Action == RowAction.Pick ? Expect(pendingRows, row.Id, ValueOf(row)) : ValueOf(row);

    string DetailOf(QuickRow row) => busyRows.TryGetValue(row.Id, out string busy) ? busy : row.Detail;

    static T WithGap<T>(T row) where T : FrameworkElement
    {
        row.Margin = new Thickness(0, 0, 0, RowGap);
        return row;
    }

    FrameworkElement Heading(string text) => WithGap(new Border
    {
        Height = 28,
        Child = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 12, 0) },
    });

    FrameworkElement Row(QuickRow row)
    {
        bool on = row.Options == null && Value(row) == 1;
        string detail = DetailOf(row);
        var grid = new Grid { Height = RowHeight };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.Icon?.Width > 16 ? 62 : 44) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (row.Icon != null) grid.Children.Add(row.Icon.Element(theme.Text));
        var name = new TextBlock { Text = row.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        FrameworkElement end = null;
        if (row.Action == RowAction.Switch) end = new SwitchMark(theme, on);
        else if (row.Options != null) end = Options(row);
        else if (detail != null) end = new TextBlock { Text = detail, FontFamily = SmallFont, FontSize = Theme.SmallFontSize, Foreground = theme.SubtleText, VerticalAlignment = VerticalAlignment.Center };
        if (end != null)
        {
            end.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(end, 2);
            grid.Children.Add(end);
        }
        if (row.Options != null) return WithGap(AsPage(grid, row)); // its options are to be clicked, not the row
        if (row.Current) grid.Children.Add(new Border { Width = 3, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Background = theme.Accent, CornerRadius = new CornerRadius(1.5) });

        var button = PopupWindow.FlatButton(theme, grid, row.Current || row.Id == expandedRow, new CornerRadius(4));
        if (row.Action == RowAction.OpenPage) button.ToolTip = UiLanguage.Text("在 Windows 设置里打开", "Open in the Windows settings");
        AutomationProperties.SetName(button, row.Name + (row.Action == RowAction.Switch ? (on ? UiLanguage.Text("，已打开", ", on") : UiLanguage.Text("，已关闭", ", off"))
            : detail != null ? UiLanguage.Text("，", ", ") + detail : row.Current ? UiLanguage.Text("，正在使用", ", in use") : ""));
        button.Click += (s, e) => Press(row);
        return WithGap(AsPage(button, row));
    }

    /// <summary>Gives a row the menu with the way to its page of the Windows settings.</summary>
    FrameworkElement AsPage(FrameworkElement element, QuickRow row)
    {
        if (open == null) return element;
        string page = row.Page ?? QuickTiles.PageOf(open.Value);
        if (element is Panel panel) panel.Background = Brushes.Transparent; // so that the mouse finds it
        element.MouseRightButtonUp += (s, e) => OpenPageMenu(page, e);
        return element;
    }

    /// <summary>The radio buttons of a row, each with its text.</summary>
    FrameworkElement Options(QuickRow row)
    {
        const double Between = 14, BesideMark = 6, Reach = 4; // Reach: how far the space to click goes beyond the texts
        var options = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < row.Options.Length; i++)
        {
            int option = i;
            bool chosen = Value(row) == i;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Reach, 0, Reach, 0) };
            content.Children.Add(new RadioMark(theme, chosen));
            content.Children.Add(new TextBlock { Text = row.Options[i], VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(BesideMark, 0, 0, 0) });
            var button = PopupWindow.FlatButton(theme, content, false, new CornerRadius(4));
            button.Height = 28;
            button.Margin = new Thickness(i == 0 ? 0 : Between - 2 * Reach, 0, i == row.Options.Length - 1 ? -Reach : 0, 0);
            AutomationProperties.SetName(button, row.Name + UiLanguage.Text("，", ", ") + row.Options[i] + (chosen ? UiLanguage.Text("，已选择", ", chosen") : ""));
            button.Click += (s, e) => Pick(open.Value, row, option);
            options.Children.Add(button);
        }
        return options;
    }

    async void Pick(Tile tile, QuickRow row, int option)
    {
        if (Value(row) == option) return;
        var wanted = new QuickRow { Id = row.Id, Name = row.Name, Action = row.Action, Options = row.Options, Picked = option };
        await Turn(pendingRows, row.Id, option, () => quick.Choose(tile, wanted, null));
    }

    void Press(QuickRow row)
    {
        if (open == null || busyRows.ContainsKey(row.Id)) return; // Windows is still busy with the last click
        // A reading that changes nothing to see doesn't make the row anew, so it can hold an old one.
        if (lists.TryGetValue(open.Value, out var list)) row = list.Rows.FirstOrDefault(newer => newer.Id == row.Id) ?? row;
        error = null;
        switch (row.Action)
        {
            case RowAction.AskPassword:
            case RowAction.Disconnect:
                Expand(expandedRow == row.Id ? null : row.Id);
                break;
            case RowAction.OpenPage:
                Open(row.Page);
                break;
            case RowAction.Switch:
                TurnRow(open.Value, row);
                break;
            default:
                Choose(open.Value, row, null, row.Current ? null : UiLanguage.Text("正在连接…", "Connecting…"));
                break;
        }
    }

    async void TurnRow(Tile tile, QuickRow row)
    {
        var wanted = new QuickRow { Id = row.Id, Name = row.Name, Action = row.Action, On = Value(row) == 0 };
        if (wanted.On && tile == Tile.Accessibility) ExpectWindow(); // most of these are programs with a window
        await Turn(pendingRows, row.Id, wanted.On ? 1 : 0, () => quick.Choose(tile, wanted, null));
    }

    async void Choose(Tile tile, QuickRow row, string password, string busy)
    {
        if (tile == Tile.Project) busy = null; // it happens at once
        expandedRow = null;
        this.password = "";
        if (busy != null) busyRows[row.Id] = busy;
        ShowList();
        await Do(() => quick.Choose(tile, row, password));
        busyRows.Remove(row.Id);
        if (IsVisible && !closing) ShowList();
        ReadAgain();
    }

    FrameworkElement PasswordLine(QuickRow row, out PasswordBox box)
    {
        var typed = box = new PasswordBox
        {
            Password = password,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = theme.Text,
            CaretBrush = theme.Text,
            SelectionBrush = theme.Accent,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 0, 6, 0),
            FontFamily = FontFamily,
            FontSize = FontSize,
            FocusVisualStyle = null,
        };
        InputMethod.SetIsInputMethodSuspended(typed, true);
        AutomationProperties.SetName(typed, UiLanguage.Text("密码", "Password"));
        var hint = new TextBlock { Text = UiLanguage.Text("输入网络密码", "Network password"), Foreground = theme.SubtleText, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        hint.Visibility = password == "" ? Visibility.Visible : Visibility.Collapsed;
        typed.PasswordChanged += (s, e) =>
        {
            password = typed.Password;
            hint.Visibility = password == "" ? Visibility.Visible : Visibility.Collapsed;
        };
        void Connect()
        {
            if (password.Length > 0) Choose(Tile.Wlan, row, password, UiLanguage.Text("正在连接…", "Connecting…"));
        }
        typed.KeyDown += (s, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Connect();
        };
        var field = new Grid();
        field.Children.Add(hint);
        field.Children.Add(typed);
        return Line(new Border { Height = 32, BorderBrush = theme.Track, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = field },
            UiLanguage.Text("连接", "Connect"), Connect);
    }

    FrameworkElement DisconnectLine(QuickRow row) => Line(null, UiLanguage.Text("断开连接", "Disconnect"),
        () => Choose(open.Value, row, null, UiLanguage.Text("正在断开…", "Disconnecting…")));

    /// <summary>What opens below a row: something to fill in, if anything, and a button.</summary>
    FrameworkElement Line(FrameworkElement field, string text, Action pressed)
    {
        var label = new Border
        {
            Background = theme.Accent,
            CornerRadius = new CornerRadius(4),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) },
        };
        var button = PopupWindow.FlatButton(theme, label, false, new CornerRadius(4));
        button.Height = 32;
        button.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(button, text);
        button.Click += (s, e) => pressed();
        var grid = new Grid { Height = RowHeight };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (field != null)
        {
            field.Margin = new Thickness(44, 0, 8, 0);
            grid.Children.Add(field);
        }
        Grid.SetColumn(button, 1);
        button.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(button);
        return WithGap(grid);
    }

    /// <summary>A text of any length, which opens a page of the Windows settings if one is given.</summary>
    FrameworkElement Note(string text, string page)
    {
        var note = new TextBlock { Text = text, Foreground = theme.SubtleText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 12, 12, 12) };
        if (page == null) return note;
        var button = PopupWindow.FlatButton(theme, note, false, new CornerRadius(4));
        AutomationProperties.SetName(button, text);
        button.Click += (s, e) => Open(page);
        return button;
    }

    /// <summary>The last row of a list, with the way to the Windows settings.</summary>
    FrameworkElement Footer(Tile tile)
    {
        var grid = new Grid { Height = RowHeight };
        string text = FooterText(tile, out string page);
        if (tile != Tile.Wlan && tile != Tile.Bluetooth)
        {
            var label = new TextBlock { Text = text, FontFamily = SmallFont, FontSize = Theme.SmallFontSize, Foreground = theme.SubtleText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 12, 0) };
            grid.Children.Add(Clickable(label, text, () => Open(page)));
            if (tile != Tile.Display) return grid;
            var again = IconButton(QuickArt.Refresh, UiLanguage.Text("刷新", "Refresh"), () => Scan(tile));
            again.HorizontalAlignment = HorizontalAlignment.Right;
            again.Margin = new Thickness(0, 0, 8, 0);
            grid.Children.Add(again);
            return grid;
        }

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bool on = IsOn(tile);
        string name = QuickTiles.NameOf(tile);
        var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 0) };
        left.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        left.Children.Add(new SwitchMark(theme, on));
        var toggle = Clickable(left, name + (on ? UiLanguage.Text("，开关已打开", ", switched on") : UiLanguage.Text("，开关已关闭", ", switched off")), () => Turn(tile));
        toggle.Height = 36;
        toggle.Margin = new Thickness(6, 0, 0, 0);
        toggle.IsEnabled = StateOf(tile).Exists;
        toggle.Opacity = toggle.IsEnabled ? 1 : 0.4;
        grid.Children.Add(toggle);

        var middle = new StackPanel { Orientation = Orientation.Horizontal };
        if (tile == Tile.Wlan) middle.Children.Add(IconButton(QuickArt.SpeedTest, UiLanguage.Text("执行速度测试", "Run a speed test"), () => Open(NetworkMenu.SpeedTest)));
        var refresh = IconButton(QuickArt.Refresh, UiLanguage.Text("刷新", "Refresh"), () => Scan(tile));
        if (tile == Tile.Wlan) refresh.Margin = new Thickness(8, 0, 0, 0);
        middle.Children.Add(refresh);
        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);

        var more = Clickable(new TextBlock { Text = text, FontFamily = SmallFont, FontSize = Theme.SmallFontSize, Foreground = theme.SubtleText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) }, text, () => Open(page));
        more.Height = 36;
        Grid.SetColumn(more, 2);
        grid.Children.Add(more);
        return grid;
    }

    static string FooterText(Tile tile, out string page)
    {
        page = QuickTiles.PageOf(tile);
        switch (tile)
        {
            case Tile.Wlan: return UiLanguage.Text("更多Wifi设置", "More Wi-Fi settings");
            case Tile.Bluetooth: return UiLanguage.Text("更多蓝牙设置", "More Bluetooth settings");
            case Tile.Accessibility: return UiLanguage.Text("更多辅助功能设置", "More accessibility settings");
            case Tile.Colours: return UiLanguage.Text("更多颜色设置", "More color settings");
            case Tile.Advanced: return UiLanguage.Text("更多高级设置", "More advanced settings");
            case Tile.Power: return UiLanguage.Text("更多电源设置", "More power settings");
            default: return UiLanguage.Text("更多显示设置", "More display settings");
        }
    }

    Button Clickable(FrameworkElement content, string name, Action pressed)
    {
        var button = PopupWindow.FlatButton(theme, content, false, new CornerRadius(4));
        AutomationProperties.SetName(button, name);
        button.Click += (s, e) =>
        {
            error = null;
            pressed();
        };
        return button;
    }

    Button IconButton(QuickArt icon, string name, Action pressed)
    {
        var button = Clickable(icon.Element(theme.Text), name, pressed);
        button.Width = button.Height = 36;
        button.ToolTip = name;
        return button;
    }

    async void Scan(Tile tile)
    {
        await Do(() => quick.Scan(tile));
        ReadAgain();
    }
}
