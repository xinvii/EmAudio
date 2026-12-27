using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

/// <summary>
/// A panel that slides out from behind the taskbar, above the icons next to the clock, and closes when it loses the focus.
/// The window itself is transparent and keeps its size, so that the panel can move and grow smoothly inside it.
/// </summary>
abstract class SlidingPanel : Window
{
    protected const double PanelWidth = 360;
    protected const double Gap = 12;
    const double ShadowSpace = 32;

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
    readonly Border shadow;

    /// <summary>When the panel last closed, so a click on the tray icon can tell "close" from "open".</summary>
    public DateTime ClosedAt { get; private set; }

    protected SlidingPanel()
    {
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
        // Otherwise WPF sets the input method up anew with every change of focus, and its taskbar icon flickers.
        // Everything that can take the focus needs this, as it isn't inherited.
        InputMethod.SetIsInputMethodSuspended(this, true);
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
        shadow.Background = frame.Background = theme.Background;
        frame.BorderBrush = theme.Border;
        Resources[SliderTrack.AccentKey] = theme.Accent;
        Resources[SliderTrack.RestKey] = theme.Track;
        Resources[SliderTrack.RingKey] = theme.Light ? Brushes.White : theme.Border;
        Resources[SlimScrollBar.ThumbKey] = theme.Track;
    }

    /// <summary>Puts the window into the corner of the screen.</summary>
    protected void TakePlace()
    {
        var area = SystemParameters.WorkArea;
        Height = Math.Min(area.Height, MostHeight);
        Left = area.Right - Width;
        Top = area.Bottom - Height; // ends at the taskbar, so the panel seems to slide out from behind it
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
        OnShowing();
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
        OnShown();
    }

    /// <summary>How far down the panel has to move to be out of sight.</summary>
    double SlideDistance => holder.ActualHeight + Above + Gap;

    public void HidePanel()
    {
        if (!IsVisible || closing) return;
        OnHiding();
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
}
