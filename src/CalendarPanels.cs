using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

/// <summary>The notifications and the calendar, which hang above the quick settings while their tile is on, and move along with them.</summary>
sealed class CalendarPanels : Canvas
{
    const double Between = 8;

    readonly StackPanel stack = new StackPanel();
    readonly NoticeCard notices;
    readonly CalendarCard calendar;
    double room = double.PositiveInfinity;

    /// <param name="open">Opens an address.</param>
    /// <param name="opened">Ends when the panel has slid in.</param>
    public CalendarPanels(double width, Settings settings, INotices notices, FocusTimer focus, Action<string> open, Action<string> showError, Func<Task> opened)
    {
        this.notices = new NoticeCard(notices, open, showError) { Margin = new Thickness(0, 0, 0, Between), Opened = opened };
        calendar = new CalendarCard(settings, focus, showError);
        calendar.UnfoldedOrFolded += Fit;
        // A canvas without height takes no room itself, and lets the stack grow upwards from the panel's edge.
        VerticalAlignment = VerticalAlignment.Top;
        Height = 0;
        stack.Width = width;
        stack.Children.Add(this.notices);
        stack.Children.Add(calendar);
        SetBottom(stack, Between);
        Children.Add(stack);
        Visibility = Visibility.Collapsed;
    }

    public bool IsOpen { get; private set; }

    /// <summary>How far this reaches beyond the panel.</summary>
    public double Reach => IsOpen ? stack.ActualHeight + Between : 0;

    /// <summary>Makes everything in the present colours and language.</summary>
    public void Prepare(Theme theme, FontFamily smallFont)
    {
        calendar.Prepare(theme, smallFont, IsOpen);
        notices.Prepare(theme, smallFont);
    }

    /// <summary>Shows the cards. Start has to follow once they are to be seen.</summary>
    public void Open(bool animate)
    {
        if (IsOpen) return;
        IsOpen = true;
        Visibility = Visibility.Visible;
        Fit();
        if (!animate)
        {
            stack.BeginAnimation(OpacityProperty, null);
            stack.Opacity = 1;
            return;
        }
        Motion.FadeIn(stack, Motion.Normal);
        Motion.SlideFrom(stack, new Vector(0, 24), Motion.Slow);
    }

    /// <summary>Starts the work in the background.</summary>
    public void Start()
    {
        notices.Start();
        calendar.Start();
    }

    public void Close(bool animate)
    {
        if (!IsOpen) return;
        IsOpen = false;
        Stop();
        void Gone()
        {
            if (!IsOpen) Visibility = Visibility.Collapsed;
        }
        if (animate) Motion.Run(stack, OpacityProperty, 1, 0, Motion.Fast, Motion.Leave, Gone);
        else Gone();
    }

    /// <summary>Ends the work in the background, while the cards are still to be seen.</summary>
    public void Stop()
    {
        notices.Stop();
        calendar.Stop();
    }

    public void Read()
    {
        calendar.Follow();
        notices.Read();
    }

    /// <summary>Says how much room there is above the panel. The calendar comes first, and the notifications get the rest.</summary>
    public void SetRoom(double height)
    {
        room = height - Between;
        Fit();
    }

    void Fit()
    {
        // Where a list of the panel needs nearly the whole screen, the cards wait until it closes.
        calendar.Visibility = room < CalendarCard.FoldedHeight ? Visibility.Collapsed : Visibility.Visible;
        calendar.SetFits(room >= CalendarCard.FoldedHeight + CalendarCard.MonthHeight);
        notices.SetRoom(room - calendar.FullHeight - Between);
    }
}
