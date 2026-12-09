using System.Globalization;
using System.Resources;

namespace VncTray.Core;

public static class Loc
{
    public const string LanguageSystem = "system";
    public const string LanguageEnglish = "en";
    public const string LanguageRussian = "ru";
    public const string RepositoryUrl = "https://github.com/dmbaev/VNCManager";

    private static readonly ResourceManager Manager = new("VncTray.Resources.Strings", typeof(Loc).Assembly);

    public static string Get(string name) => Manager.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    public static string Format(string name, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(name), args);

    public static string NormalizeLanguage(string? language)
    {
        var value = (language ?? LanguageSystem).Trim().ToLowerInvariant();
        return value switch
        {
            "en" or "en-us" or "english" => LanguageEnglish,
            "ru" or "ru-ru" or "russian" => LanguageRussian,
            _ => LanguageSystem
        };
    }

    public static CultureInfo ResolveCulture(string? language) => NormalizeLanguage(language) switch
    {
        LanguageEnglish => CultureInfo.GetCultureInfo("en"),
        LanguageRussian => CultureInfo.GetCultureInfo("ru"),
        _ => CultureInfo.InstalledUICulture
    };

    public static void Apply(string? language)
    {
        var culture = ResolveCulture(language);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}
