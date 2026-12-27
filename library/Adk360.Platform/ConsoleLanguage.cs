// The language an app shows. The console says two things: the language of its menus, and the region (its locale). Its
// menus come in 16 languages, so a console in Finland or Denmark has them in English, say, and its region tells the
// language its user reads. The console's own apps go by both (Viaplay, Netflix), and so does this, as Silverdash360 does:
// first the region's language where it comes before the menus', then the menus' language as spoken in the region (pt-BR),
// then that language alone (pt).
//
// .NET can't tell: its CurrentUICulture on the console is the invariant culture, as the runtime has no cultures' data
// there, and makes no culture by name. So these are codes, not CultureInfos.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace Adk360.Platform;

/// <summary>
/// The console's language and region, and the language they suggest an app shows. On a PC, Windows' language and region.
/// All of it can be read before <see cref="XboxApp.Run{TApp}"/>.
/// </summary>
/// <remarks>
/// Languages are codes such as <c>en</c>, <c>pt-BR</c> or <c>zh-Hant</c>, regions two letters such as <c>FI</c>. .NET's
/// own <see cref="CultureInfo.CurrentUICulture"/> is the invariant culture on the console, whatever its language.
/// </remarks>
/// <example>
/// <code>
/// string language = ConsoleLanguage.Choose(new[] { "en", "fi", "pt-BR" });   // of those the app has, the best; else the first
/// </code>
/// </example>
public static class ConsoleLanguage
{
    // xam.xex's, by ordinal: XamGetLanguage gives an XC_LANGUAGE_*, XamGetLocale an XC_LOCALE_*, both from 1. Not
    // XGetLanguage (#973), which knows only the first nine and gives English on a console set to Polish, say.
    [DllImport("xam.xex", EntryPoint = "#978")] static extern uint XamGetLanguage();
    [DllImport("xam.xex", EntryPoint = "#1193")] static extern uint XamGetLocale();

    // XC_LANGUAGE_* to a language.
    static readonly string[] languages =
    {
        null, "en", "ja", "de", "fr", "es", "it", "ko", "zh-Hant", "pt", "zh-Hans", "pl", "ru", "sv", "tr", "nb", "nl", "zh-Hans",
    };

    // XC_LOCALE_* to its country.
    static readonly string[] regions =
    {
        null, "AU", "AT", "BE", "BR", "CA", "CL", "CN", "CO", "CZ", "DK", "FI", "FR", "DE", "GR", "HK", "HU", "IN", "IE", "IT",
        "JP", "KR", "MX", "NL", "NZ", "NO", "PL", "PT", "SG", "SK", "ZA", "ES", "SE", "CH", "TW", "GB", "US", "RU", null, "TR",
        "AR", "SA", "IL", "AE",
    };

    // The regions whose language comes before the menus': those the console has no menus for, and Sweden and Norway.
    static readonly Dictionary<string, string> regionLanguages = new()
    {
        ["SE"] = "sv", ["NO"] = "nb", ["DK"] = "da", ["FI"] = "fi", ["GR"] = "el", ["HU"] = "hu", ["SK"] = "sk", ["CZ"] = "cs",
    };

    // Spoken: the country whose kind of the language it is, the region on the console; on a PC the language's own first, as
    // pt-PT is another Portuguese than pt-BR whatever the PC's region.
    static readonly Lazy<(string Language, string Region, string Spoken, bool Console)> settings = new(Read);

    /// <summary>
    /// The language of the console's menus: <c>en</c>, <c>ja</c>, <c>de</c>, <c>fr</c>, <c>es</c>, <c>it</c>, <c>ko</c>,
    /// <c>zh-Hant</c>, <c>pt</c>, <c>zh-Hans</c>, <c>pl</c>, <c>ru</c>, <c>sv</c>, <c>tr</c>, <c>nb</c> or <c>nl</c>. On a
    /// PC, the language Windows shows, which can be any. Null when it isn't known.
    /// </summary>
    public static string Language => settings.Value.Language;

    /// <summary>
    /// The console's region, as its country's two letters, such as <c>FI</c> or <c>US</c>; null when it isn't known.
    /// </summary>
    public static string Region => settings.Value.Region;

    /// <summary>
    /// The language the two suggest: the region's own in Sweden, Norway, Denmark, Finland, Greece, Hungary, Slovakia and
    /// the Czech Republic (<c>fi</c> on a console in Finland with English menus), the menus' elsewhere; <c>en</c> when
    /// neither is known. An app with only some languages takes <see cref="Choose"/>'s answer instead.
    /// </summary>
    public static string Suggested =>
        settings.Value is { Console: true, Region: { } region } && regionLanguages.TryGetValue(region, out string own) ? own : Language ?? "en";

    /// <summary>
    /// The languages that suit the console, best first: the region's own where it comes first (<see cref="Suggested"/>),
    /// the menus' as spoken in the region (<c>pt-BR</c>), then the menus' alone (<c>pt</c>, and <c>zh</c> after
    /// <c>zh-Hant</c>). None when neither is known.
    /// </summary>
    public static IReadOnlyList<string> Candidates => Rank(Language, settings.Value.Spoken, settings.Value.Console);

    /// <summary>
    /// The best of the languages an app has: the first of <see cref="Candidates"/> that's among them, whatever the
    /// letters' case, as the app writes it; the first of <paramref name="available"/> when none is.
    /// </summary>
    /// <param name="available">The codes of the languages the app has, the one to fall back on first.</param>
    /// <exception cref="ArgumentException"><paramref name="available"/> is empty.</exception>
    public static string Choose(IReadOnlyCollection<string> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        if (available.Count == 0)
            throw new ArgumentException("the app has no languages to choose from", nameof(available));
        return Candidates.Select(c => available.FirstOrDefault(a => string.Equals(a, c, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(a => a != null) ?? available.First();
    }

    internal static IReadOnlyList<string> Rank(string language, string region, bool console)
    {
        var ranked = new List<string>();
        // Windows has every language, so what it shows is what its user chose.
        if (console && region != null && regionLanguages.TryGetValue(region, out string own))
            ranked.Add(own);
        if (language != null)
        {
            int dash = language.IndexOf('-');
            if (dash < 0 && region != null)
                ranked.Add($"{language}-{region}");
            ranked.Add(language);
            if (dash > 0)
                ranked.Add(language[..dash]);
        }
        return ranked.Distinct().ToArray();
    }

    internal static string LanguageOf(uint id) => id < languages.Length ? languages[id] : null;
    internal static string RegionOf(uint id) => id < regions.Length ? regions[id] : null;

    static (string, string, string, bool) Read()
    {
        try
        {
            string menus = LanguageOf(XamGetLanguage());
            uint locale = 0;
            try
            {
                locale = XamGetLocale();
            }
            catch (EntryPointNotFoundException)
            {
                // A XAM without it (an emulator's): the region stays unknown.
            }
            string region = RegionOf(locale);
            return (menus, region, region, true);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // A PC.
            string region = null;
            try
            {
                region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            }
            catch (ArgumentException)
            {
                // No region set.
            }
            (string language, string own) = Parse(CultureInfo.CurrentUICulture.Name);
            return (language, region, own ?? region, false);
        }
    }

    // A culture's name to its language, Chinese by its script and Norwegian as nb, and its country if it has one.
    internal static (string Language, string Region) Parse(string culture)
    {
        if (culture.Length == 0)
            return (null, null);
        string[] parts = culture.Split('-');
        string region = parts.Length > 1 && parts[^1].Length == 2 ? parts[^1].ToUpperInvariant() : null;
        string language = parts[0] switch
        {
            "zh" => parts.Contains("Hant") || !parts.Contains("Hans") && region is "TW" or "HK" or "MO" ? "zh-Hant" : "zh-Hans",
            "no" or "nn" => "nb",
            string other => other,
        };
        return (language, region);
    }
}
