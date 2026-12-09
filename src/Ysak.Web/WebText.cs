using System.Globalization;

namespace Ysak.Web;

public static class WebText
{
    public const string CookieName = "ysak-language";
    public static IReadOnlyList<string> Languages { get; } = Array.AsReadOnly(new[] { "en", "ru" });
    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
    public static string T(string english, string russian) => Language == "ru" ? russian : english;

    private static readonly AsyncLocal<string?> PageUrl = new();
    public static string ReturnUrl
    {
        get => PageUrl.Value ?? "/solutions";
        set => PageUrl.Value = value;
    }
}
