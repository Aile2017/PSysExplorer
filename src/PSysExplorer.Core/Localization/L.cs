using System.Globalization;
using System.Resources;

namespace PSysExplorer.Core.Localization;

/// <summary>
/// Display text in the chosen UI language.
/// The English text itself is the key: <c>Strings.ja.resx</c> maps it to Japanese,
/// and text without a translation is shown in English.
/// </summary>
public static class L
{
    private static readonly ResourceManager Resources =
        new("PSysExplorer.Core.Localization.Strings", typeof(L).Assembly);

    private static readonly CultureInfo JapaneseCulture = CultureInfo.GetCultureInfo("ja");

    /// <summary>The UI language. Set it once at startup; text already shown is not changed.</summary>
    public static UiLanguage Language { get; set; } = DetectLanguage();

    public static bool IsJapanese => Language == UiLanguage.Japanese;

    /// <summary>The language of the Windows display (Japanese if it is Japanese, otherwise English).</summary>
    public static UiLanguage DetectLanguage() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja" ? UiLanguage.Japanese : UiLanguage.English;

    /// <summary>The text for <paramref name="english"/> in the UI language.</summary>
    public static string T(string english) => Translate(english, Language);

    /// <summary>The text for <paramref name="english"/> in <paramref name="language"/>.</summary>
    public static string Translate(string english, UiLanguage language)
    {
        if (language != UiLanguage.Japanese)
            return english;
        try
        {
            return Resources.GetString(english, JapaneseCulture) ?? english;
        }
        catch (MissingManifestResourceException)
        {
            return english;
        }
    }

    /// <summary><see cref="T"/> with <see cref="string.Format(string, object?[])"/> placeholders ({0}, {1:N0}, ...).</summary>
    public static string F(string english, params object?[] args) => string.Format(T(english), args);

}

public enum UiLanguage
{
    English,
    Japanese,
}
