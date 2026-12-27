using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

/// <summary>Today's date, the calendar of a month, which can be folded away, and the timer to work without being disturbed.</summary>
sealed class CalendarCard : PanelCard
{
    /// <summary>The height of the folded card, and that of what unfolds in it.</summary>
    public const double FoldedHeight = 2 * RowHeight + 3, MonthHeight = 339;
    const double RowHeight = 44, CellSize = 40, CellWidth = 50;
    const int Weeks = 6, ShortestFocus = 5, LongestFocus = 240, FocusStep = 5;

    readonly Settings settings;
    readonly FocusTimer focus;
    readonly DispatcherTimer second;
    readonly Action<string> showError;
    /// <summary>What the card was made for, and the first day of the month that it shows.</summary>
    DateTime today, month;
    bool fits = true;
    Border monthPlace;
    DockPanel focusRow;
    TextBlock focusText;

    public CalendarCard(Settings settings, FocusTimer focus, Action<string> showError)
    {
        this.settings = settings;
        this.focus = focus;
        this.showError = showError;
        second = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        second.Tick += (s, e) =>
        {
            if (focus.IsRunning) focusText.Text = Clock(focus.Left);
            else ShowFocus(); // it is over
        };
        MouseWheel += (s, e) =>
        {
            if (!monthPlace.IsMouseOver) return;
            e.Handled = true;
            GoTo(e.Delta > 0 ? -1 : 1);
        };
    }

    /// <summary>To be called before the card shows, and when the colours have changed.</summary>
    public void Prepare(Theme theme, FontFamily smallFont, bool keepsMonth)
    {
        Take(theme, smallFont);
        today = DateTime.Today;
        if (!keepsMonth) month = FirstOf(today);
        Build();
    }

    /// <summary>Goes on to the next day at midnight.</summary>
    public void Follow()
    {
        if (DateTime.Today == today) return;
        bool shown = month == FirstOf(today);
        today = DateTime.Today;
        if (shown) month = FirstOf(today);
        Build();
    }

    public void Start() => ShowFocus();

    public void Stop() => second.Stop();

    bool IsOpen => fits && !settings.CalendarFolded;

    /// <summary>The height that the card has, or is moving to.</summary>
    public double FullHeight => FoldedHeight + (IsOpen ? MonthHeight : 0);

    /// <summary>Says whether the screen has room for the month. Without, the card stays folded.</summary>
    public void SetFits(bool fits)
    {
        if (fits == this.fits) return;
        this.fits = fits;
        if (theme != null) Rebuild();
    }

    static DateTime FirstOf(DateTime day) => new DateTime(day.Year, day.Month, 1);

    void Build()
    {
        var rows = new StackPanel();
        rows.Children.Add(DateRow());
        rows.Children.Add(Line());
        var folding = new StackPanel();
        folding.Children.Add(MonthPanel());
        folding.Children.Add(Line());
        monthPlace = new Border { ClipToBounds = true, Height = IsOpen ? MonthHeight : 0, Child = folding, Background = Brushes.Transparent };
        monthPlace.IsEnabled = IsOpen; // what is folded away can't be reached with the keyboard either
        rows.Children.Add(monthPlace);
        rows.Children.Add(focusRow = new DockPanel { Height = RowHeight, Margin = new Thickness(Side, 0, Side, 0), LastChildFill = false });
        Fill(rows);
        ShowFocus();
    }

    FrameworkElement Line() => new Border { Height = 1, Background = theme.Border };

    FrameworkElement DateRow()
    {
        var row = new DockPanel { Height = RowHeight, Margin = new Thickness(Side, 0, Side, 0) };
        string lunar = LunarOf(today);
        if (lunar != null)
        {
            var right = At(Dock.Right, Text(lunar, true, true));
            right.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(right);
        }
        row.Children.Add(Text(NameOf(today)));
        return row;
    }

    /// <summary>Only a Chinese calendar has the lunar date too.</summary>
    static string LunarOf(DateTime day) => UiLanguage.Text("zh", null) == null ? null : Lunar.DateOf(day);

    static string NameOf(DateTime day) => UiLanguage.Text(day.Month + "月" + day.Day + "日, 星期" + "日一二三四五六"[(int)day.DayOfWeek], day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture));

    void Fold()
    {
        bool fold = IsOpen;
        try { settings.SetCalendarFolded(fold); }
        catch (Exception e) { showError(UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message); }
        if (!fold) month = FirstOf(today);
        Rebuild();
        UnfoldedOrFolded?.Invoke();
    }

    /// <summary>Makes the card anew, and lets the month move to its new height.</summary>
    void Rebuild()
    {
        double from = monthPlace?.ActualHeight ?? 0;
        Build();
        if (IsVisible && from != monthPlace.Height) Motion.Run(monthPlace, HeightProperty, from, monthPlace.Height, Motion.Slow, Motion.Settle);
    }

    /// <summary>The card gets another height from now on.</summary>
    public event Action UnfoldedOrFolded;

    // The month

    void GoTo(int months)
    {
        var next = month.AddMonths(months);
        if (next.Year < 1902 || next.Year > 2100) return;
        month = next;
        ShowMonth(months);
    }

    void ShowMonth(int direction)
    {
        var folding = (StackPanel)monthPlace.Child;
        folding.Children.RemoveAt(0);
        var panel = MonthPanel();
        folding.Children.Insert(0, panel);
        var days = (UIElement)panel.Children[panel.Children.Count - 1];
        Motion.SlideFrom(days, new Vector(0, 24 * Math.Sign(direction)), Motion.Slow);
        Motion.FadeIn(days, Motion.Normal);
    }

    StackPanel MonthPanel()
    {
        var panel = new StackPanel { Height = MonthHeight - 1 };
        var top = new DockPanel { Height = 48, Margin = new Thickness(Side - 6, 0, Side, 0), LastChildFill = false };
        var title = Text(UiLanguage.Text(month.Year + "年" + month.Month + "月", month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)));
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(6, 0, 6, 0);
        var back = Plain(title, title.Text + UiLanguage.Text("，回到本月", ", back to this month"), () =>
        {
            int away = month.CompareTo(FirstOf(today));
            if (away == 0) return;
            month = FirstOf(today);
            ShowMonth(-away);
        });
        back.Height = ButtonSize;
        top.Children.Add(back);
        // Each is 28 wide around an icon of 16, with 24 between the icons.
        var next = Plain(QuickArt.NextMonth.Element(theme.Text), UiLanguage.Text("下个月", "Next month"), () => GoTo(1));
        var last = Plain(QuickArt.LastMonth.Element(theme.Text), UiLanguage.Text("上个月", "Previous month"), () => GoTo(-1));
        foreach (var button in new[] { next, last }) button.Width = button.Height = ButtonSize;
        last.Margin = new Thickness(0, 0, 12, 0);
        top.Children.Add(At(Dock.Right, next));
        top.Children.Add(At(Dock.Right, last));
        panel.Children.Add(top);

        var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var names = Days(32);
        for (int i = 0; i < 7; i++)
        {
            int day = ((int)first + i) % 7;
            var name = Text(UiLanguage.Text("日一二三四五六".Substring(day, 1), CultureInfo.InvariantCulture.DateTimeFormat.ShortestDayNames[day]), true);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(name);
        }
        panel.Children.Add(names);

        var weeks = new StackPanel();
        var start = month.AddDays(-((month.DayOfWeek - first + 7) % 7));
        for (int week = 0; week < Weeks; week++)
        {
            var row = Days(CellSize);
            row.Margin = new Thickness(0, 0, 0, 2);
            for (int i = 0; i < 7; i++) row.Children.Add(Cell(start.AddDays(7 * week + i)));
            weeks.Children.Add(row);
        }
        panel.Children.Add(weeks);
        return panel;
    }

    static WrapPanel Days(double height) => new WrapPanel { ItemWidth = CellWidth, ItemHeight = height, Width = 7 * CellWidth, HorizontalAlignment = HorizontalAlignment.Center };

    Button Cell(DateTime day)
    {
        bool isToday = day == today, isOther = day.Month != month.Month;
        // On the light accent colour of the dark theme, the text is dark.
        var colour = isToday ? theme.Light ? Brushes.White : theme.Background : null;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        TextBlock Add(string text, double size, double height, bool subtle)
        {
            var block = Text(text, true);
            block.FontSize = size;
            block.Height = block.LineHeight = height;
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.HorizontalAlignment = HorizontalAlignment.Center;
            block.Foreground = colour ?? (subtle || isOther ? theme.SubtleText : theme.Text);
            texts.Children.Add(block);
            return block;
        }
        Add(day.Day.ToString(), Theme.FontSize, 17, false);
        string lunar = LunarOf(day);
        if (lunar != null) Add(Lunar.Below(day), 10, 13, true);
        if (isOther) texts.Opacity = 0.5;
        var button = PopupWindow.FlatButton(theme, texts, false, new CornerRadius(CellSize / 2), isToday ? theme.Accent : theme.Hover, isToday ? theme.Accent : Brushes.Transparent);
        button.Width = button.Height = CellSize;
        string name = NameOf(day) + (lunar == null ? "" : UiLanguage.Text("，", ", ") + lunar);
        button.ToolTip = name;
        AutomationProperties.SetName(button, name + (isToday ? UiLanguage.Text("，今天", ", today") : ""));
        button.Click += (s, e) => { if (isOther) GoTo(day < month ? -1 : 1); };
        return button;
    }

    Button Plain(FrameworkElement content, string name, Action pressed)
    {
        var button = PopupWindow.FlatButton(theme, content, false, new CornerRadius(4));
        AutomationProperties.SetName(button, name);
        button.Click += (s, e) => pressed();
        return button;
    }

    // The timer

    static string Clock(TimeSpan left)
    {
        int seconds = (int)Math.Ceiling(left.TotalSeconds);
        return seconds / 60 + ":" + (seconds % 60).ToString("00");
    }

    void ShowFocus()
    {
        focusRow.Children.Clear();
        bool runs = focus.IsRunning;
        second.IsEnabled = runs;
        int minutes = settings.FocusMinutes;
        void Change(int by)
        {
            try { settings.SetFocusMinutes(Math.Max(ShortestFocus, Math.Min(LongestFocus, minutes + by))); }
            catch (Exception e) { showError(UiLanguage.Text("没有保存成功：", "Couldn't save: ") + e.Message); }
            ShowFocus();
        }
        var less = Button(QuickArt.Minus, null, UiLanguage.Text("减少时间", "Less time"), () => Change(-FocusStep));
        var more = Button(QuickArt.Plus, null, UiLanguage.Text("增加时间", "More time"), () => Change(FocusStep));
        Enable(less, !runs && minutes > ShortestFocus);
        Enable(more, !runs && minutes < LongestFocus);
        focusText = Text(runs ? Clock(focus.Left) : "");
        if (runs) focusText.FontWeight = FontWeights.SemiBold;
        else
        {
            focusText.Inlines.Add(new Run(minutes.ToString()) { FontWeight = FontWeights.SemiBold });
            focusText.Inlines.Add(new Run(UiLanguage.Text(" 分钟", " min")));
        }
        focusText.TextAlignment = TextAlignment.Center;
        focusText.MinWidth = 48;
        focusText.Margin = new Thickness(12, 0, 12, 0);
        focusRow.Children.Add(less);
        focusRow.Children.Add(focusText);
        focusRow.Children.Add(more);
        if (fits)
        {
            bool open = IsOpen;
            var fold = Button(open ? QuickArt.ChevronDown : QuickArt.ChevronUp, null, open ? UiLanguage.Text("收起日历", "Hide the calendar") : UiLanguage.Text("展开日历", "Show the calendar"), Fold);
            fold.Margin = new Thickness(12, 0, 0, 0);
            focusRow.Children.Add(At(Dock.Right, fold));
        }
        string name = runs ? UiLanguage.Text("停止专注", "Stop focus") : UiLanguage.Text("开始专注", "Start focus");
        var start = Button(runs ? QuickArt.Stop : QuickArt.Play, name, name, () =>
        {
            if (focus.IsRunning) focus.Stop();
            else focus.Start(TimeSpan.FromMinutes(settings.FocusMinutes));
            ShowFocus();
        });
        focusRow.Children.Add(At(Dock.Right, start));
    }
}
