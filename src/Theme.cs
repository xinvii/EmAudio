using System.Windows.Media;
using Microsoft.Win32;

/// <summary>Colours that follow the taskbar's light or dark setting and the user's accent colour.</summary>
sealed class Theme
{
    public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
    public const double FontSize = 14;

    /// <summary>For the lesser texts of the quick settings, as in the panel of Windows: tile names, states and links are 12 there, the rows of a list 14.</summary>
    public static readonly FontFamily SmallFont = new FontFamily("Segoe UI Variable Small, Segoe UI, Microsoft YaHei UI");
    public const double SmallFontSize = 12;

    public bool Light;
    public Brush Background, Border, Text, SubtleText, Hover, Track, Accent;
    /// <summary>The quick settings' tiles, and those under the mouse or with their list open.</summary>
    public Brush Tile, TileHover;

    public static Theme Read()
    {
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        bool light = Registry.GetValue(personalize, "SystemUsesLightTheme", 0) is int value && value != 0;
        return new Theme
        {
            Light = light,
            Background = Solid(light ? 0xFFF3F3F3 : 0xFF242424),
            Border = Solid(light ? 0xFFD0D0D0 : 0xFF454545),
            Text = Solid(light ? 0xFF1A1A1A : 0xFFFFFFFF),
            SubtleText = Solid(light ? 0xFF5F5F5F : 0xFFC0C0C0),
            Hover = Solid(light ? 0xFFE6E6E6 : 0xFF343434),
            Track = Solid(light ? 0xFF8A8A8A : 0xFF9A9A9A),
            Tile = Solid(light ? 0xFFE9E9E9 : 0xFF2D2D2D),
            TileHover = Solid(light ? 0xFFD0D0D0 : 0xFF454545),
            Accent = new SolidColorBrush(ReadAccent(light)),
        };
    }

    /// <summary>Whether another one has the same colours.</summary>
    public bool IsLike(Theme other) => Light == other.Light && ((SolidColorBrush)Accent).Color == ((SolidColorBrush)other.Accent).Color;

    static Color ReadAccent(bool light)
    {
        // AccentPalette holds eight RGBA shades, lightest first. Windows 11 uses a light shade
        // on dark panels and a dark one on light panels.
        const string accent = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
        if (Registry.GetValue(accent, "AccentPalette", null) is byte[] palette && palette.Length >= 32)
        {
            int i = (light ? 4 : 1) * 4;
            return Color.FromRgb(palette[i], palette[i + 1], palette[i + 2]);
        }
        return light ? Color.FromRgb(0x00, 0x5F, 0xB8) : Color.FromRgb(0x4C, 0xC2, 0xFF);
    }

    static Brush Solid(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }
}
