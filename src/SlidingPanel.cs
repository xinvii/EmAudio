using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

/// <summary>
/// A panel that slides out from behind the taskbar, in the corner with the icons next to the clock, and closes when it loses the focus.
/// The window itself is transparent and keeps its size, so that the panel can move and grow smoothly inside it.
/// While the panel holds still, the empty part of the window above it is cut off, or it would take the clicks there.
/// </summary>
abstract class SlidingPanel : Window
{
    protected const double PanelWidth = 360;
    protected const double Gap = 12;
    const double ShadowSpace = PanelShadow.Reach;

    protected Theme theme;
    protected readonly Grid root = new Grid();
    /// <summary>The visible panel: the shadow and the frame around the content.</summary>
    protected readonly Grid holder = new Grid();
    protected readonly Border frame;
    protected bool closing;
    /// <summary>How far what hangs above the panel reaches beyond it.</summary>
    protected virtual double Above => 0;
    /// <summary>The most that the window may take of the screen's height.</summary>
    protected virtual double MostHeight => 900;
    readonly TranslateTransform slide = new TranslateTransform();
    /// <summary>The side of the screen that the panel comes from. At the top, it still comes from the bottom.</summary>
    Edge edge = Edge.Bottom;
    PanelShadow shadow;
    /// <summary>Waits until the panel has held still for a moment.</summary>
    readonly DispatcherTimer still = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
    double height;
    bool isCut;
    /// <summary>Set until the first picture of the opened panel is drawn.</summary>
    EventHandler firstPicture;
    TaskCompletionSource<bool> opening = new TaskCompletionSource<bool>();

    /// <summary>When the panel last closed, so a click on the tray icon can tell "close" from "open".</summary>
    public DateTime ClosedAt { get; private set; }

    protected SlidingPanel()
    {
        Title = "EmAudio";
        Width = ShadowSpace + PanelWidth + Gap;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = Theme.Font;
        FontSize = Theme.FontSize;
        UseLayoutRounding = true;
        // Otherwise WPF sets the input method up anew with every change of focus, and its taskbar icon flickers.
        // Everything that can take the focus needs this, as it isn't inherited.
        InputMethod.SetIsInputMethodSuspended(this, true);
        Resources.MergedDictionaries.Add(SlimScrollBar.Style);

        frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true };
        holder.Width = PanelWidth;
        holder.VerticalAlignment = VerticalAlignment.Bottom;
        holder.RenderTransform = slide;
        holder.Children.Add(frame);
        root.Children.Add(holder);
        Content = root;
        SourceInitialized += (s, e) => GlassWindow.Apply(this);
        still.Tick += (s, e) => CutToSize();
        // Whatever a press starts has the room already, and the window doesn't change while a menu is open.
        PreviewMouseDown += (s, e) => MakeRoom();
        LayoutUpdated += (s, e) =>
        {
            if (IsVisible && Math.Abs(holder.ActualHeight + Above - height) > 0.1) MakeRoom();
        };

        Deactivated += (s, e) => { if (!StaysWithoutFocus()) HidePanel(); };
    }

    /// <summary>Asked when the panel loses the focus. If the answer is yes, the panel has to be hidden later.</summary>
    protected virtual bool StaysWithoutFocus() => false;

    /// <summary>Makes the content anew, because the colours and the language can have changed.</summary>
    protected abstract void Prepare();

    /// <summary>Called each time the panel is asked for, also while it is still sliding away.</summary>
    protected virtual void OnShowing() { }
    protected virtual void OnShown() { }
    protected virtual void OnHiding() { }

    /// <summary>Reads the colours and gives them to the frame.</summary>
    protected void ReadTheme()
    {
        theme = Theme.Read();
        Foreground = theme.Text;
        frame.Background = theme.Background;
        holder.Children.Remove(shadow);
        holder.Children.Insert(0, shadow = new PanelShadow(theme.Background));
        frame.BorderBrush = theme.Border;
        Resources[SliderTrack.AccentKey] = theme.Accent;
        Resources[SliderTrack.RestKey] = theme.Track;
        Resources[SliderTrack.RingKey] = theme.Light ? Brushes.White : theme.Border;
        Resources[SlimScrollBar.ThumbKey] = theme.Track;
    }

    /// <summary>Puts the window into the corner of the screen with the icons next to the clock. At a taskbar on the left or right, they are at its lower end.</summary>
    protected void TakePlace()
    {
        edge = TaskbarEdge.Find();
        if (edge == Edge.Top) edge = Edge.Bottom;
        bool left = edge == Edge.Left;
        holder.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        holder.Margin = new Thickness(left ? Gap : 0, 0, left ? 0 : Gap, Gap);
        // The window ends at the taskbar, so the panel seems to slide out from behind it.
        var area = SystemParameters.WorkArea;
        Height = Math.Min(area.Height, MostHeight);
        Left = left ? area.Left : area.Right - Width;
        Top = area.Bottom - Height;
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
        OnShowing();
        if (IsVisible) // clicked again while it was sliding away
        {
            bool waits = firstPicture != null;
            closing = false;
            holder.IsHitTestVisible = true;
            if (!waits) SlideIn(SlideNow);
            Activate();
            if (!waits) OnShown();
            return;
        }
        closing = false;
        holder.IsHitTestVisible = true;
        opening = new TaskCompletionSource<bool>();
        Prepare();
        // The first picture takes the longest, and the slide would jump if it started before. So the panel is first drawn
        // in its place, too faint to be seen, but not wholly transparent, as WPF would leave that out.
        // The window stays off the screen meanwhile, as Windows would show its last picture from before.
        slide.BeginAnimation(TranslateTransform.XProperty, null);
        slide.BeginAnimation(TranslateTransform.YProperty, null);
        holder.BeginAnimation(OpacityProperty, null);
        holder.Opacity = 0.01;
        GlassWindow.Cloak(this, true);
        MakeRoom();
        Show();
        // A hidden window isn't laid out, so the panel's height is only known once it is shown.
        root.InvalidateMeasure();
        holder.InvalidateMeasure();
        UpdateLayout();
        KeepAsPicture(true);
        AfterFirstPicture(() =>
        {
            GlassWindow.Cloak(this, false);
            holder.Opacity = 1;
            Motion.FadeIn(holder, Motion.Fast);
            SlideIn(SlideDistance);
        });
        Activate();
        OnShown();
    }

    /// <summary>Does something as soon as WPF has drawn what there is now.</summary>
    void AfterFirstPicture(Action then)
    {
        TimeSpan? first = null;
        firstPicture = (s, e) =>
        {
            // The event comes before each picture, and sometimes twice.
            var time = ((RenderingEventArgs)e).RenderingTime;
            if (first == null) first = time;
            if (time == first) return;
            StopWaiting();
            then();
        };
        CompositionTarget.Rendering += firstPicture;
    }

    void StopWaiting()
    {
        CompositionTarget.Rendering -= firstPicture;
        firstPicture = null;
    }

    void SlideIn(double from)
    {
        KeepAsPicture(true);
        Motion.Run(slide, SlideDirection, from, 0, Motion.Slow, Motion.Settle, () =>
        {
            if (closing) return;
            KeepAsPicture(false);
            opening.TrySetResult(true);
        });
    }

    /// <summary>Ends when the panel no longer slides in. What was read meanwhile waits for that, as showing it would hold up the slide.</summary>
    protected Task Opened => opening.Task;

    /// <summary>While the panel slides, WPF moves one picture of it instead of drawing all its parts each time.</summary>
    void KeepAsPicture(bool keep) =>
        holder.CacheMode = keep ? new BitmapCache(VisualTreeHelper.GetDpi(this).PixelsPerDip) { SnapsToDevicePixels = true } : null;

    bool Sideways => edge == Edge.Left || edge == Edge.Right;
    DependencyProperty SlideDirection => Sideways ? TranslateTransform.XProperty : TranslateTransform.YProperty;
    double SlideNow => Sideways ? slide.X : slide.Y;

    /// <summary>How far the panel has to move to be out of sight: down, or to the side of the taskbar, which is negative on the left.</summary>
    double SlideDistance => !Sideways ? holder.ActualHeight + Above + Gap : (PanelWidth + Gap + ShadowSpace) * (edge == Edge.Left ? -1 : 1);

    /// <summary>Gives the panel the whole window to move and grow in, until it holds still again.</summary>
    void MakeRoom()
    {
        height = holder.ActualHeight + Above;
        if (isCut) GlassWindow.CutAbove(this, null);
        isCut = false;
        still.Stop();
        still.Start();
    }

    void CutToSize()
    {
        if (Mouse.Captured != null) return; // something is dragged, or a menu is open; asked again later
        still.Stop();
        if (!IsVisible || closing) return;
        GlassWindow.CutAbove(this, Math.Max(0, ActualHeight - Gap - height - ShadowSpace));
        isCut = true;
    }

    public void HidePanel()
    {
        if (!IsVisible || closing) return;
        OnHiding();
        ClosedAt = DateTime.UtcNow;
        closing = true;
        holder.IsHitTestVisible = false;
        if (firstPicture != null) // nothing was to be seen yet
        {
            FinishHiding();
            return;
        }
        KeepAsPicture(true);
        Motion.Run(slide, SlideDirection, SlideNow, SlideDistance, Motion.Normal, Motion.Leave, FinishHiding);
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
        if (firstPicture != null) StopWaiting();
        closing = false;
        still.Stop();
        Hide();
        KeepAsPicture(false);
        opening.TrySetResult(false);
    }
}
