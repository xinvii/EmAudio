using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

/// <summary>The card above the panel with what a program plays, and the buttons to pause it and to go to the next or previous one.</summary>
sealed class MediaCard : Grid
{
    /// <summary>The card's height, and the space between it and the panel.</summary>
    public const double High = 144, Below = 8;
    const double ButtonSize = 36, LineHeight = 18;
    /// <summary>How long what was read may still be shown at the next opening, before it is read again.</summary>
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);
    /// <summary>How long a program has to do what a button asked of it, before the card shows again what Windows says.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    readonly IMedia media;
    readonly DispatcherTimer refresh;
    Theme theme;
    FontFamily smallFont;
    List<Playing> list = new List<Playing>();
    DateTime readAt;
    bool reading, readAgain, isOpen;
    string shownState;
    /// <summary>The one that the user went to with the arrow, or null to follow Windows.</summary>
    string chosen;
    /// <summary>What the user asked for with the middle button and hasn't come true yet.</summary>
    (string Id, bool Plays, DateTime Until)? wanted;

    public MediaCard(IMedia media)
    {
        this.media = media;
        Height = High;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(0, -(High + Below), 0, 0); // it hangs above the panel, and moves along with it
        Visibility = Visibility.Collapsed;
        refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (s, e) => Read();
    }

    /// <summary>To be called before the panel opens, as the colours and the language can have changed.</summary>
    public void Prepare(Theme theme, FontFamily smallFont)
    {
        this.theme = theme;
        this.smallFont = smallFont;
        chosen = null;
        wanted = null;
        shownState = null;
        if (DateTime.UtcNow - readAt > Fresh) list.Clear();
        ShowCard();
    }

    /// <summary>Ends when the panel has slid in. A new card waits for that, as making it would hold up the slide.</summary>
    public Func<Task> Opened { get; set; } = () => Task.CompletedTask;

    /// <summary>Follows the programs from now on.</summary>
    public void Start()
    {
        isOpen = true;
        refresh.Start();
        Read();
    }

    public void Stop()
    {
        isOpen = false;
        refresh.Stop();
    }

    /// <summary>Takes the card away without waiting for a reading.</summary>
    public void Clear()
    {
        Stop();
        list.Clear();
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Reads what is played in the background, also before the panel opens, so that the card is there with it.</summary>
    public void Read() => Dispatcher.BeginInvoke(new Action(ReadNow)); // so that what follows the reading surely comes back to this thread

    async void ReadNow()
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
            try { list = await Task.Run(media.List); }
            catch (Exception) { list = new List<Playing>(); }
            readAt = DateTime.UtcNow;
            if (isOpen) await Opened();
            if (isOpen) ShowCard();
        }
        while (readAgain);
        reading = false;
    }

    /// <summary>The one to show: what the user went to, or else what Windows takes for the current one.</summary>
    Playing Shown => list.FirstOrDefault(playing => playing.Id == chosen) ?? list.FirstOrDefault(playing => playing.IsCurrent)
        ?? list.FirstOrDefault(playing => playing.IsPlaying) ?? list.FirstOrDefault();

    bool Plays(Playing playing)
    {
        if (wanted == null || wanted.Value.Id != playing.Id) return playing.IsPlaying;
        if (wanted.Value.Plays == playing.IsPlaying || DateTime.UtcNow > wanted.Value.Until) wanted = null;
        return wanted?.Plays ?? playing.IsPlaying;
    }

    void ShowCard()
    {
        if (theme == null) return;
        var playing = Shown;
        if (playing == null)
        {
            shownState = null;
            Visibility = Visibility.Collapsed;
            return;
        }
        bool plays = Plays(playing);
        // Made anew only when something in it changed, or the buttons would lose the hover and the focus.
        string state = string.Join("\n", playing.Id, playing.App, playing.Title, playing.Artist, plays, playing.CanToggle, playing.CanGoBack, playing.CanGoOn, list.Count > 1,
            playing.Icon?.GetHashCode(), playing.Cover?.GetHashCode());
        if (state == shownState) return;
        shownState = state;
        bool appears = Visibility != Visibility.Visible;
        Children.Clear();
        Children.Add(new PanelShadow(theme.Background));
        var rows = new StackPanel { Margin = new Thickness(18, 12, 18, 10) };
        rows.Children.Add(AppRow(playing));
        rows.Children.Add(Content(playing));
        rows.Children.Add(Buttons(playing, plays));
        Children.Add(new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = theme.Border, Background = theme.Background, Child = rows });
        Visibility = Visibility.Visible;
        if (appears && isOpen) Motion.FadeIn(this, Motion.Normal);
    }

    TextBlock Text(string text, bool small) => new TextBlock
    {
        Text = text,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Foreground = small ? theme.SubtleText : theme.Text,
        FontFamily = small ? smallFont : TextElement.GetFontFamily(this), // given here, as the text is measured before it is in the card
        FontSize = small ? Theme.SmallFontSize : Theme.FontSize,
    };

    FrameworkElement AppRow(Playing playing)
    {
        var row = new DockPanel { Height = 24 };
        var icon = MixerRow.AppIcon(playing.Icon, theme);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (list.Count > 1)
        {
            var next = Button(QuickArt.ChevronRight, UiLanguage.Text("切换到下一个应用", "Next app"), 24, () => GoOnFrom(playing), theme.Hover);
            DockPanel.SetDock(next, Dock.Right);
            row.Children.Add(next);
        }
        var name = Text(playing.App, true);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(10, 0, 10, 0);
        row.Children.Add(name);
        return row;
    }

    FrameworkElement Content(Playing playing)
    {
        const double Wide = 322, Beside = 12, Most = 40;
        var row = new DockPanel { Height = Most, Margin = new Thickness(0, 10, 0, 10) };
        double room = Wide;
        if (playing.Cover != null)
        {
            // Songs have square covers, videos wide ones. Both fill their place.
            bool isWide = playing.Cover.Width > playing.Cover.Height * 1.2;
            var cover = new Border
            {
                Width = isWide ? 64 : 40,
                Height = isWide ? 36 : 40,
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(Beside, 0, 0, 0),
                Background = new ImageBrush(playing.Cover) { Stretch = Stretch.UniformToFill },
            };
            RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(cover, Dock.Right);
            row.Children.Add(cover);
            room -= cover.Width + Beside;
        }
        var title = Text(playing.Title, false);
        title.FontWeight = FontWeights.SemiBold;
        title.LineHeight = LineHeight;
        title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var texts = new StackPanel();
        texts.Children.Add(title);
        string whole = playing.Title + (playing.Artist == null ? "" : "\n" + playing.Artist);
        // Two lines of the title leave no room for the artist, who is then in the tooltip.
        if (title.DesiredSize.Width > room)
        {
            CutToTwoLines(title, room);
            texts.ToolTip = whole;
        }
        else if (playing.Artist != null)
        {
            var artist = Text(playing.Artist, true);
            artist.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(artist);
            texts.ToolTip = whole;
        }
        row.Children.Add(texts);
        return row;
    }

    /// <summary>Lets a text go on in a second line, and ends it there with an ellipsis if it is longer still.</summary>
    static void CutToTwoLines(TextBlock text, double width)
    {
        string whole = text.Text;
        text.TextTrimming = TextTrimming.None;
        text.TextWrapping = TextWrapping.Wrap;
        text.Width = width;
        bool Fits()
        {
            text.Measure(new Size(width, double.PositiveInfinity));
            return text.DesiredSize.Height <= 2 * LineHeight + 1;
        }
        if (Fits()) return;
        int fits = 0, tooLong = whole.Length;
        while (tooLong - fits > 1)
        {
            int middle = (fits + tooLong) / 2;
            text.Text = whole.Substring(0, middle).TrimEnd() + "…";
            if (Fits()) fits = middle;
            else tooLong = middle;
        }
        if (fits > 0 && char.IsHighSurrogate(whole[fits - 1])) fits--; // half a character
        text.Text = whole.Substring(0, fits).TrimEnd() + "…";
    }

    FrameworkElement Buttons(Playing playing, bool plays)
    {
        const double Between = 30;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        void Add(QuickArt art, string name, bool can, Action pressed)
        {
            var button = Button(art, name, ButtonSize, pressed);
            button.IsEnabled = can;
            button.Opacity = can ? 1 : 0.4;
            if (row.Children.Count > 0) button.Margin = new Thickness(Between, 0, 0, 0);
            row.Children.Add(button);
        }
        Add(QuickArt.Previous, UiLanguage.Text("上一个", "Previous"), playing.CanGoBack, () => Press(playing, MediaKey.Previous));
        Add(plays ? QuickArt.Pause : QuickArt.Play, plays ? UiLanguage.Text("暂停", "Pause") : UiLanguage.Text("播放", "Play"), playing.CanToggle, () =>
        {
            wanted = (playing.Id, !plays, DateTime.UtcNow + Patience);
            Press(playing, MediaKey.Toggle);
        });
        Add(QuickArt.Next, UiLanguage.Text("下一个", "Next"), playing.CanGoOn, () => Press(playing, MediaKey.Next));
        return row;
    }

    Button Button(QuickArt art, string name, double size, Action pressed, Brush rest = null)
    {
        var button = PopupWindow.FlatButton(theme, art.Element(theme.Text), false, new CornerRadius(4), rest == null ? null : theme.TileHover, rest);
        button.Width = button.Height = size;
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
        button.Click += (s, e) => pressed();
        return button;
    }

    void GoOnFrom(Playing playing)
    {
        int at = list.FindIndex(other => other.Id == playing.Id);
        chosen = list.Count == 0 ? null : list[(at + 1) % list.Count].Id;
        ShowCard();
    }

    async void Press(Playing playing, MediaKey key)
    {
        chosen = playing.Id; // or the card would leave for another program that plays when this one is paused
        ShowCard();
        try { await Task.Run(() => media.Press(playing.Id, key)); }
        catch (Exception) { wanted = null; } // the card shows what Windows says
        if (isOpen) Read();
    }
}
