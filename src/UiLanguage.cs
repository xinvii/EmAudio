using System.Globalization;

/// <summary>The language of the program's texts: Simplified Chinese or English.</summary>
static class UiLanguage
{
    public const string Chinese = "zh", English = "en";

    static readonly bool windowsIsChinese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";

    /// <summary>The language the user chose, or null to follow Windows.</summary>
    public static string Chosen;

    public static bool IsChinese => Chosen == null ? windowsIsChinese : Chosen == Chinese;

    /// <summary>A text in the language in use. Read it when it is shown, because the language can change at any time.</summary>
    public static string Text(string chinese, string english) => IsChinese ? chinese : english;
}
