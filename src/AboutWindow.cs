using System;
using System.Diagnostics;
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

/// <summary>The about window: version, start at login, and the way to the program's GitHub page.</summary>
sealed class AboutWindow : Window
{
    const double ShadowSpace = 32;

    readonly Theme theme = Theme.Read();
    readonly Func<Task<Version>> findNewest;
    readonly TextBlock updateText;
    bool checking, updateFound;

    public AboutWindow(Func<bool> startsAtLogin, Action<bool> setStartsAtLogin, Func<Task<Version>> findNewest)
    {
        this.findNewest = findNewest;
        Title = "关于 EmAudio";
        Width = 400 + 2 * ShadowSpace;
        Height = 300 + 2 * ShadowSpace;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Font;
        FontSize = Theme.FontSize;
        Foreground = theme.Text;
        UseLayoutRounding = true;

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
        AutomationProperties.SetName(close, "关闭");
        DockPanel.SetDock(close, Dock.Right);
        title.Children.Add(close);
        title.Children.Add(Text("关于", 14, theme.SubtleText, new Thickness(12, 0, 0, 0)));

        var name = Text("EmAudio", 24, theme.Text, default);
        name.FontWeight = FontWeights.Bold;
        var names = Row(29, 16, name,
            Text(Updates.Current.ToString(3), 12, theme.SubtleText, new Thickness(20, 0, 10, 0)),
            Text("edit by xinvii", 12, theme.SubtleText, new Thickness(20, 0, 10, 0)));

        var atLogin = Switch(startsAtLogin());
        atLogin.Checked += (s, e) => SetLogin(setStartsAtLogin, true);
        atLogin.Unchecked += (s, e) => SetLogin(setStartsAtLogin, false);
        AutomationProperties.SetName(atLogin, "开机自动启动");
        var login = Row(41, 16, Text("开机自动启动", 14, theme.Text, new Thickness(0, 0, 10, 0)), atLogin);

        updateText = Text("检查更新", 14, theme.Text, new Thickness(12, 0, 12, 0));
        var links = Row(36, 16,
            Link(Text("GitHub", 14, theme.Text, new Thickness(12, 0, 12, 0)), () => OpenPage(Updates.Page), 0),
            Link(Text("反馈", 14, theme.Text, new Thickness(12, 0, 12, 0)), () => OpenPage(Updates.FeedbackPage), 8),
            Link(updateText, CheckForUpdate, 8));

        var body = new StackPanel { Margin = new Thickness(4, 4, 4, 0) };
        body.Children.Add(title);
        body.Children.Add(Mark());
        body.Children.Add(names);
        body.Children.Add(login);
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
        Content = root;
        Loaded += (s, e) => Motion.FadeIn(root, Motion.Normal);
        PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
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
        updateText.Text = "正在检查…";
        try
        {
            var newest = await findNewest();
            updateFound = newest > Updates.Current;
            updateText.Text = updateFound ? "下载 " + newest : newest == null ? "还没有发布版本" : "已是最新版本";
        }
        catch (Exception) // no network, or GitHub's hourly limit
        {
            updateText.Text = "检查失败，重试";
        }
        checking = false;
    }

    static void OpenPage(string address) => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });

    void SetLogin(Action<bool> set, bool on)
    {
        try { set(on); }
        catch (Exception error) { MessageBox.Show(this, "没能更改开机自动启动：" + error.Message, "EmAudio"); }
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

    ToggleButton Switch(bool on)
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        var back = new FrameworkElementFactory(typeof(Border), "back");
        back.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        back.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        back.SetValue(Border.BorderBrushProperty, theme.Track);
        back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var knob = new FrameworkElementFactory(typeof(Ellipse), "knob");
        knob.SetValue(WidthProperty, 14.0);
        knob.SetValue(HeightProperty, 14.0);
        knob.SetValue(MarginProperty, new Thickness(1));
        knob.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        knob.SetValue(Shape.FillProperty, theme.SubtleText);
        grid.AppendChild(back);
        grid.AppendChild(knob);
        var isOn = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        isOn.Setters.Add(new Setter(Border.BackgroundProperty, theme.Accent, "back"));
        isOn.Setters.Add(new Setter(Border.BorderBrushProperty, theme.Accent, "back"));
        isOn.Setters.Add(new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Right, "knob"));
        isOn.Setters.Add(new Setter(Shape.FillProperty, Brushes.White, "knob"));
        var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = grid };
        template.Triggers.Add(isOn);
        return new ToggleButton { Width = 32, Height = 16, IsChecked = on, Template = template, VerticalAlignment = VerticalAlignment.Center };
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
