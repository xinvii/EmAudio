using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

/// <summary>The notifications of all programs, one group for each, and the buttons to clear them and not to be disturbed.</summary>
sealed class NoticeCard : PanelCard
{
    /// <summary>The height of the row with the buttons and the frame, and the least that is of use above it.</summary>
    const double BarHeight = 46, LeastList = 60;
    const string AccessPage = "ms-settings:privacy-notifications", QuietPage = "ms-settings:notifications";
    /// <summary>How long Windows has to do what was asked, before the card shows again what it says.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    readonly INotices notices;
    readonly Action<string> open, showError;
    NoticeList list;
    string failure, shownState;
    bool reading, readAgain, isOpen;
    double room = double.PositiveInfinity;
    ScrollViewer scroller;
    /// <summary>The programs whose older notifications are shown, and the notifications of which only the title is.</summary>
    readonly HashSet<string> opened = new HashSet<string>();
    readonly HashSet<uint> folded = new HashSet<uint>();
    /// <summary>What was cleared here, and until when it isn't shown although Windows still has it.</summary>
    readonly Dictionary<uint, DateTime> removed = new Dictionary<uint, DateTime>();
    (bool On, DateTime Until)? wantedQuiet;

    /// <param name="open">Opens an address.</param>
    /// <param name="showError">Says what went wrong, or null when it no longer matters.</param>
    public NoticeCard(INotices notices, Action<string> open, Action<string> showError)
    {
        this.notices = notices;
        this.open = open;
        this.showError = showError;
    }

    /// <summary>To be called before the card shows, and when the colours have changed.</summary>
    public void Prepare(Theme theme, FontFamily smallFont)
    {
        Take(theme, smallFont);
        shownState = null;
        ShowCard();
    }

    /// <summary>Ends when the panel has slid in. A new card waits for that, as making it would hold up the slide.</summary>
    public Func<Task> Opened { get; set; } = () => Task.CompletedTask;

    public void Start()
    {
        isOpen = true;
        opened.Clear();
        folded.Clear();
        Read();
    }

    public void Stop() => isOpen = false;

    /// <summary>Says how high the card may be. The rest scrolls, and where nothing is left of it the card goes.</summary>
    public void SetRoom(double height)
    {
        room = height;
        Visibility = height < BarHeight + LeastList ? Visibility.Collapsed : Visibility.Visible;
        if (scroller != null) scroller.MaxHeight = Math.Max(0, room - BarHeight);
    }

    public async void Read()
    {
        if (reading)
        {
            readAgain = true;
            return;
        }
        reading = true;
        do
        {
            readAgain = false;
            try
            {
                list = await Task.Run(notices.Read);
                failure = null;
            }
            catch (Exception e)
            {
                list = null;
                failure = UiLanguage.Text("读取通知失败：", "Couldn't read the notifications: ") + e.GetBaseException().Message;
            }
            if (isOpen) await Opened();
            if (isOpen) ShowCard();
        }
        while (readAgain && isOpen);
        reading = false;
    }

    bool? Quiet
    {
        get
        {
            if (wantedQuiet != null && (wantedQuiet.Value.On == list?.Quiet || DateTime.UtcNow > wantedQuiet.Value.Until)) wantedQuiet = null;
            return wantedQuiet?.On ?? list?.Quiet;
        }
    }

    List<Notice> Shown()
    {
        var all = list?.Items ?? new List<Notice>();
        foreach (var pair in removed.ToList())
            if (DateTime.UtcNow > pair.Value) removed.Remove(pair.Key);
        return all.Where(notice => !removed.ContainsKey(notice.Id)).ToList();
    }

    static string GroupOf(Notice notice) => notice.AppId ?? notice.App;

    void ShowCard()
    {
        if (theme == null) return;
        var shown = Shown();
        var quiet = Quiet;
        string note = failure ?? (list == null ? UiLanguage.Text("正在读取…", "Reading…")
            : !list.Allowed ? UiLanguage.Text("Windows 要先允许应用访问通知，才能在这里显示。点这里打开设置。", "Windows has to let apps read notifications first. Click here for the settings.")
            : shown.Count == 0 ? UiLanguage.Text("没有新通知", "No new notifications") : null);
        // Made anew only when something in it changed, or the buttons would lose the hover and the focus.
        string state = string.Join("\n", shown.Select(notice => string.Join("\t", notice.Id, notice.App, notice.Title, notice.Text, TimeOf(notice), folded.Contains(notice.Id), notice.Icon?.GetHashCode())))
            + "\n" + string.Join(",", opened) + "\n" + quiet + "\n" + note;
        if (state == shownState) return;
        shownState = state;
        double offset = scroller?.VerticalOffset ?? 0;

        var lines = new StackPanel();
        // The programs in the order of their newest notification.
        foreach (var group in shown.GroupBy(GroupOf)) lines.Children.Add(Group(group.ToList()));
        if (note != null) lines.Children.Add(Note(note, failure == null && list?.Allowed == false ? AccessPage : null));
        scroller = new ScrollViewer { Content = lines, MaxHeight = Math.Max(0, room - BarHeight), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var rows = new StackPanel();
        rows.Children.Add(scroller);
        rows.Children.Add(Bar(shown, quiet));
        Fill(rows);
        UpdateLayout();
        scroller.ScrollToVerticalOffset(offset);
    }

    FrameworkElement Note(string text, string page)
    {
        var note = Text(text, false, true);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(Side, 16, Side, 4);
        if (page == null) return note;
        var button = PopupWindow.FlatButton(theme, note, false, new CornerRadius(4));
        AutomationProperties.SetName(button, text);
        button.Click += (s, e) => open(page);
        return button;
    }

    FrameworkElement Bar(List<Notice> shown, bool? quiet)
    {
        var bar = new DockPanel { Height = BarHeight - 2, Margin = new Thickness(Side, 0, Side, 0), LastChildFill = false };
        var title = Text(UiLanguage.Text("通知", "Notifications"));
        title.FontWeight = FontWeights.SemiBold;
        bar.Children.Add(title);
        string all = UiLanguage.Text("全部清除", "Clear all");
        var clear = Button(null, all, all, () => Remove(Shown()));
        clear.Margin = new Thickness(8, 0, 0, 0);
        Enable(clear, shown.Count > 0);
        bar.Children.Add(At(Dock.Right, clear));
        string name = quiet == null ? UiLanguage.Text("勿扰设置", "Do not disturb settings")
            : quiet.Value ? UiLanguage.Text("关闭勿扰", "Turn off do not disturb") : UiLanguage.Text("打开勿扰", "Turn on do not disturb");
        bar.Children.Add(At(Dock.Right, Button(QuickArt.DoNotDisturb, null, name, TurnQuiet, quiet == true)));
        return bar;
    }

    FrameworkElement Group(List<Notice> group)
    {
        var panel = new StackPanel();
        var newest = group[0];
        var top = new DockPanel { Height = 40, Margin = new Thickness(Side, 0, Side, 0) };
        var icon = MixerRow.AppIcon(newest.Icon, theme);
        icon.Width = 16;
        top.Children.Add(At(Dock.Left, icon));
        var name = Text(newest.App, true);
        name.Margin = new Thickness(10, 0, 0, 0);
        top.Children.Add(name);
        panel.Children.Add(top);

        var cards = new StackPanel { Margin = new Thickness(4, 0, 4, 2) };
        string id = GroupOf(newest);
        bool all = opened.Contains(id);
        foreach (var notice in all ? group : group.Take(1).ToList())
        {
            Button more = null;
            if (group.Count > 1 && notice == (all ? group.Last() : newest))
            {
                string text = all ? UiLanguage.Text("收起", "Show less") : UiLanguage.Text("+" + (group.Count - 1) + " 个通知", "+" + (group.Count - 1) + " more");
                more = Button(null, text, text, () =>
                {
                    if (!opened.Remove(id)) opened.Add(id);
                    ShowCard();
                });
                more.HorizontalAlignment = HorizontalAlignment.Left;
            }
            cards.Children.Add(Card(notice, more));
        }
        panel.Children.Add(cards);
        return panel;
    }

    static string TimeOf(Notice notice)
    {
        string time = notice.Time.ToString("t"); // as the user has it in Windows
        int days = (DateTime.Today - notice.Time.Date).Days;
        return days <= 0 ? time : days == 1 ? UiLanguage.Text("昨天 ", "Yesterday ") + time : notice.Time.ToString("d") + " " + time;
    }

    FrameworkElement Card(Notice notice, Button more)
    {
        bool isFolded = folded.Contains(notice.Id);
        var times = new DockPanel { Height = 20, LastChildFill = false };
        times.Children.Add(Text(TimeOf(notice), true, true));
        var fold = Mark(isFolded ? QuickArt.ChevronUp : QuickArt.ChevronDown, isFolded ? UiLanguage.Text("展开", "Show more") : UiLanguage.Text("折叠", "Show less"), () =>
        {
            if (!folded.Remove(notice.Id)) folded.Add(notice.Id);
            ShowCard();
        });
        fold.Margin = new Thickness(4, 0, 0, 0);
        times.Children.Add(fold);
        var remove = Mark(QuickArt.Dismiss, UiLanguage.Text("清除这条通知", "Clear this notification"), () => Remove(new List<Notice> { notice }));
        remove.Opacity = 0; // until the mouse or the keyboard comes near
        times.Children.Add(At(Dock.Right, remove));

        var texts = new StackPanel { Margin = new Thickness(0, isFolded ? 4 : 14, 0, more == null ? 4 : isFolded ? 10 : 16) };
        TextBlock Add(string text, bool subtle)
        {
            var block = Text(text, false, subtle);
            block.TextWrapping = isFolded ? TextWrapping.NoWrap : TextWrapping.Wrap;
            texts.Children.Add(block);
            return block;
        }
        Add(notice.Title, false);
        if (!isFolded && notice.Text != "") Add(notice.Text, true).Margin = new Thickness(0, 2, 0, 0);
        var content = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
        content.Children.Add(times);
        content.Children.Add(texts);
        if (more != null) content.Children.Add(more);

        var card = new Border { Background = theme.Tile, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 2), Child = content };
        void ShowRemove() => remove.Opacity = card.IsMouseOver || remove.IsKeyboardFocused ? 1 : 0;
        card.MouseEnter += (s, e) => ShowRemove();
        card.MouseLeave += (s, e) => ShowRemove();
        remove.IsKeyboardFocusedChanged += (s, e) => ShowRemove();
        if (notice.AppId == null) return card;
        // Only the program itself knows what belongs to its notification, so a click can just open the program.
        texts.Background = Brushes.Transparent;
        texts.Cursor = Cursors.Hand;
        texts.ToolTip = UiLanguage.Text("打开", "Open ") + notice.App;
        texts.MouseLeftButtonUp += (s, e) => open("shell:AppsFolder\\" + notice.AppId);
        return card;
    }

    /// <summary>A small button without a background of its own.</summary>
    Button Mark(QuickArt art, string name, Action pressed)
    {
        var button = PopupWindow.FlatButton(theme, art.Element(theme.Text), false, new CornerRadius(4));
        button.Width = button.Height = 20;
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
        button.Click += (s, e) => pressed();
        return button;
    }

    async void Remove(List<Notice> gone)
    {
        foreach (var notice in gone) removed[notice.Id] = DateTime.UtcNow + Patience;
        ShowCard();
        showError(null);
        var ids = gone.Select(notice => notice.Id).ToList();
        try { await Task.Run(() => notices.Remove(ids)); }
        catch (Exception e)
        {
            foreach (uint id in ids) removed.Remove(id);
            showError(UiLanguage.Text("没有清除成功：", "Couldn't clear: ") + e.GetBaseException().Message);
        }
        if (isOpen) Read();
    }

    async void TurnQuiet()
    {
        if (!(Quiet is bool quiet))
        {
            open(QuietPage);
            return;
        }
        wantedQuiet = (!quiet, DateTime.UtcNow + Patience);
        ShowCard();
        showError(null);
        try { await Task.Run(() => notices.SetQuiet(!quiet)); }
        catch (Exception e)
        {
            wantedQuiet = null;
            showError(UiLanguage.Text("操作没有成功：", "That didn't work: ") + e.GetBaseException().Message);
        }
        if (isOpen) Read();
    }
}
