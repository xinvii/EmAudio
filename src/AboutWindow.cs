using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

/// <summary>The about window: version, language, and the way to the program's GitHub page.</summary>
sealed class AboutWindow : Window
{
    const double ShadowSpace = 32;

    readonly Theme theme = Theme.Read();
    readonly Func<Task<Version>> findNewest;
    readonly Action<string> saveLanguage;
    TextBlock updateText;
    ContextMenu languageMenu;
    DateTime languageMenuLeftAt;
    bool checking, updateFound;

    public AboutWindow(Action<string> saveLanguage, Func<Task<Version>> findNewest)
    {
        this.saveLanguage = saveLanguage;
        this.findNewest = findNewest;
        Width = 400 + 2 * ShadowSpace;
        Height = 274 + 2 * ShadowSpace;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Font;
        FontSize = Theme.FontSize;
        Foreground = theme.Text;
        UseLayoutRounding = true;
        InputMethod.SetIsInputMethodSuspended(this, true); // see PopupWindow
        Content = Build();
        Loaded += (s, e) => Motion.FadeIn((FrameworkElement)Content, Motion.Normal);
        PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && languageMenu?.IsOpen != true) Close(); };
    }

    /// <summary>Builds what the window shows, in the language in use.</summary>
    FrameworkElement Build()
    {
        Title = UiLanguage.Text("关于 EmAudio", "About EmAudio");
        var title = new DockPanel { Height = 32, Background = Brushes.Transparent };
        title.MouseLeftButtonDown += (s, e) => DragMove();
        var close = PopupWindow.FlatButton(theme, PopupWindow.Glyph(new Path
        {
            Data = Geometry.Parse("M3.5,3.5 L12.5,12.5 M12.5,3.5 L3.5,12.5"),
            Stroke = theme.Text,
            StrokeThickness = 1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        }), false, new CornerRadius(4));
        close.Width = 32;
        close.Click += (s, e) => Close();
        AutomationProperties.SetName(close, UiLanguage.Text("关闭", "Close"));
        DockPanel.SetDock(close, Dock.Right);
        title.Children.Add(close);
        title.Children.Add(Text(UiLanguage.Text("关于", "About"), 14, theme.SubtleText, new Thickness(12, 0, 0, 0)));

        var names = Row(33, 6, ProgramName(),
            Text(Updates.Current.ToString(3), 12, theme.SubtleText, new Thickness(10, 0, 10, 0)),
            Text("edit by xinvii", 12, theme.SubtleText, default));

        var language = Row(41, 6, LanguageButton());

        updateText = Text(UiLanguage.Text("检查更新", "Check for updates"), 14, theme.Text, new Thickness(12, 0, 12, 0));
        var links = Row(36, 6,
            Link(Text("GitHub", 14, theme.Text, new Thickness(12, 0, 12, 0)), () => OpenPage(Updates.Page), 0),
            Link(Text(UiLanguage.Text("反馈", "Feedback"), 14, theme.Text, new Thickness(12, 0, 12, 0)), () => OpenPage(Updates.FeedbackPage), 8),
            Link(updateText, CheckForUpdate, 8));

        var body = new StackPanel { Margin = new Thickness(4, 4, 4, 0) };
        body.Children.Add(title);
        body.Children.Add(Mark());
        body.Children.Add(names);
        body.Children.Add(language);
        body.Children.Add(links);

        var root = new Grid { Margin = new Thickness(ShadowSpace) };
        root.Children.Add(new Border
        {
            Background = theme.Background,
            CornerRadius = new CornerRadius(8),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = 0.28 },
        });
        root.Children.Add(new Border
        {
            Background = theme.Background,
            BorderBrush = theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = body,
        });
        return root;
    }

    /// <summary>How far the language button reaches beyond its text, to have room for the highlight.</summary>
    const double LanguagePadding = 8;

    Button LanguageButton()
    {
        string inUse = UiLanguage.IsChinese ? ChineseName : EnglishName;
        string label = UiLanguage.Text("语言：", "Language: ");
        var name = Text(inUse, 14, theme.Text, new Thickness(0, 0, LanguagePadding, 0));
        var texts = new StackPanel { Orientation = Orientation.Horizontal };
        texts.Children.Add(Text(label.TrimEnd(), 14, theme.Text, new Thickness(LanguagePadding, 0, label.EndsWith(" ") ? 4 : 0, 0)));
        texts.Children.Add(name);
        var button = PopupWindow.FlatButton(theme, texts, false, new CornerRadius(4));
        button.Height = 32;
        AutomationProperties.SetName(button, label + inUse);
        // The press that begins a click already closes an open menu, so what the click means is decided at the press.
        bool closes = false;
        button.PreviewMouseLeftButtonDown += (s, e) => closes = DateTime.UtcNow - languageMenuLeftAt < TimeSpan.FromMilliseconds(200);
        button.Click += (s, e) =>
        {
            if (!closes) OpenLanguageMenu(button, name);
            closes = false;
        };
        return button;
    }

    // Each language goes by its own name, so that everyone finds theirs.
    const string ChineseName = "简体中文", EnglishName = "English";

    /// <summary>Opens the menu below the button, its texts in line with the name of the language in use.</summary>
    void OpenLanguageMenu(Button button, TextBlock name)
    {
        const double border = 1, padding = 8, itemPadding = 8, between = 4;
        languageMenu = SmallMenu.Create(this, theme.Background, theme.Border, new Thickness(padding), small: false);
        void Add(string name, string language)
        {
            var item = SmallMenu.Item(name, theme, 19, 4, itemPadding, () => ChooseLanguage(language));
            if (languageMenu.Items.Count > 0) item.Margin = new Thickness(0, between, 0, 0);
            languageMenu.Items.Add(item);
            if (language == UiLanguage.Chosen) languageMenu.Opened += (s, e) => item.Focus(); // which highlights it
        }
        Add(UiLanguage.Text("系统设置", "System default"), null);
        Add(ChineseName, UiLanguage.Chinese);
        Add(EnglishName, UiLanguage.English);
        languageMenu.PlacementTarget = button;
        languageMenu.Placement = PlacementMode.Bottom;
        languageMenu.HorizontalOffset = name.TranslatePoint(new Point(), button).X - SmallMenu.ShadowSpace - border - padding - itemPadding;
        languageMenu.VerticalOffset = -SmallMenu.ShadowSpace;
        Mouse.AddPreviewMouseDownOutsideCapturedElementHandler(languageMenu, (s, e) => languageMenuLeftAt = DateTime.UtcNow);
        languageMenu.IsOpen = true;
    }

    void ChooseLanguage(string language)
    {
        if (language == UiLanguage.Chosen) return;
        UiLanguage.Chosen = language;
        updateFound = false; // the new button starts from the beginning
        Content = Build();
        try { saveLanguage(language); }
        catch (Exception error) { MessageBox.Show(this, UiLanguage.Text("没能保存语言：", "Couldn't save the language: ") + error.Message, "EmAudio"); }
    }

    async void CheckForUpdate()
    {
        if (checking) return;
        if (updateFound)
        {
            OpenPage(Updates.DownloadPage);
            return;
        }
        checking = true;
        updateText.Text = UiLanguage.Text("正在检查…", "Checking…");
        try
        {
            var newest = await findNewest();
            updateFound = newest > Updates.Current;
            updateText.Text = updateFound ? UiLanguage.Text("下载 ", "Download ") + newest : newest == null ? UiLanguage.Text("还没有发布版本", "No release yet") : UiLanguage.Text("已是最新版本", "Up to date");
        }
        catch (Exception) // no network, or GitHub's hourly limit
        {
            updateText.Text = UiLanguage.Text("检查失败，重试", "Failed, try again");
        }
        checking = false;
    }

    static void OpenPage(string address) => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });

    /// <summary>The program's name in the design's typeface, Parisienne, as outlines, because Windows doesn't have it.</summary>
    UIElement ProgramName()
    {
        using (var outlines = new StreamReader(typeof(AboutWindow).Assembly.GetManifestResourceStream("about-name.txt")))
        {
            var name = new Path { Data = Geometry.Parse("F1 " + outlines.ReadToEnd()), Fill = theme.Text, Width = 93, Height = 33 };
            AutomationProperties.SetName(name, "EmAudio");
            return name;
        }
    }

    UIElement Mark()
    {
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.StreamSource = typeof(AboutWindow).Assembly.GetManifestResourceStream(theme.Light ? "about-light.png" : "about-dark.png");
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.EndInit();
        var image = new Image { Source = picture, Width = 88, Height = 88 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    Button Link(TextBlock text, Action open, double gap)
    {
        var button = PopupWindow.FlatButton(theme, text, false, new CornerRadius(4));
        button.Margin = new Thickness(gap, 0, 0, 0);
        button.Click += (s, e) => open();
        return button;
    }

    static StackPanel Row(double height, double above, params UIElement[] parts)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Height = height,
            Margin = new Thickness(0, above, 0, 0),
        };
        foreach (var part in parts) row.Children.Add(part);
        return row;
    }

    static TextBlock Text(string text, double size, Brush brush, Thickness margin) => new TextBlock
    {
        Text = text,
        FontSize = size,
        Foreground = brush,
        Margin = margin,
        VerticalAlignment = VerticalAlignment.Center,
    };
}
