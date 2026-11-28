using System.Globalization;

namespace Jellyfin.Plugin.Ororo.Subtitles;

/// <summary>ISO 639-1 → ISO 639-2 (terminology and bibliographic) for the languages Ororo uses.</summary>
public static class LanguageCodes
{
    // (639-1, 639-2/T, 639-2/B). B differs from T for a handful of languages; Jellyfin may use either.
    private static readonly Dictionary<string, (string T, string B)> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = ("eng", "eng"),
        ["es"] = ("spa", "spa"),
        ["fr"] = ("fra", "fre"),
        ["de"] = ("deu", "ger"),
        ["it"] = ("ita", "ita"),
        ["pt"] = ("por", "por"),
        ["ru"] = ("rus", "rus"),
        ["uk"] = ("ukr", "ukr"),
        ["pl"] = ("pol", "pol"),
        ["cs"] = ("ces", "cze"),
        ["sk"] = ("slk", "slo"),
        ["nl"] = ("nld", "dut"),
        ["sv"] = ("swe", "swe"),
        ["no"] = ("nor", "nor"),
        ["nb"] = ("nob", "nob"),
        ["da"] = ("dan", "dan"),
        ["fi"] = ("fin", "fin"),
        ["tr"] = ("tur", "tur"),
        ["el"] = ("ell", "gre"),
        ["he"] = ("heb", "heb"),
        ["ar"] = ("ara", "ara"),
        ["fa"] = ("fas", "per"),
        ["hi"] = ("hin", "hin"),
        ["ja"] = ("jpn", "jpn"),
        ["ko"] = ("kor", "kor"),
        ["zh"] = ("zho", "chi"),
        ["ro"] = ("ron", "rum"),
        ["hu"] = ("hun", "hun"),
        ["bg"] = ("bul", "bul"),
        ["hr"] = ("hrv", "hrv"),
        ["sr"] = ("srp", "srp"),
        ["sl"] = ("slv", "slv"),
        ["et"] = ("est", "est"),
        ["lv"] = ("lav", "lav"),
        ["lt"] = ("lit", "lit"),
        ["vi"] = ("vie", "vie"),
        ["th"] = ("tha", "tha"),
        ["id"] = ("ind", "ind"),
        ["ms"] = ("msa", "may"),
        ["ka"] = ("kat", "geo"),
        ["hy"] = ("hye", "arm"),
        ["is"] = ("isl", "ice"),
        ["mk"] = ("mkd", "mac"),
        ["sq"] = ("sqi", "alb"),
        ["eu"] = ("eus", "baq"),
        ["ca"] = ("cat", "cat"),
        ["be"] = ("bel", "bel"),
        ["kk"] = ("kaz", "kaz"),
    };

    /// <summary>Gets the ISO 639-2/T code for an ISO 639-1 code.</summary>
    /// <param name="twoLetter">The two-letter code (region suffixes like <c>pt-BR</c> are ignored).</param>
    /// <returns>The three-letter code, or null if unknown.</returns>
    public static string? ToThreeLetter(string? twoLetter)
    {
        var code = Normalize(twoLetter);
        if (code is null)
        {
            return null;
        }

        if (Map.TryGetValue(code, out var v))
        {
            return v.T;
        }

        try
        {
            var name = new CultureInfo(code).ThreeLetterISOLanguageName;
            return string.IsNullOrEmpty(name) || name == "ivl" ? null : name;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Whether an Ororo language code matches a Jellyfin request language (two- or three-letter, T or B).</summary>
    /// <param name="ororoLang">Ororo's ISO 639-1 code.</param>
    /// <param name="requested">The requested language.</param>
    /// <returns>True on a match, or when nothing was requested.</returns>
    public static bool Matches(string? ororoLang, string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return true;
        }

        var code = Normalize(ororoLang);
        if (code is null)
        {
            return false;
        }

        var r = requested.Trim();
        if (string.Equals(code, Normalize(r), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Map.TryGetValue(code, out var v))
        {
            return string.Equals(r, v.T, StringComparison.OrdinalIgnoreCase) || string.Equals(r, v.B, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(r, ToThreeLetter(code), StringComparison.OrdinalIgnoreCase);
    }

    private static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var c = code.Trim();
        var dash = c.IndexOfAny(['-', '_']);
        return (dash > 0 ? c[..dash] : c).ToLowerInvariant();
    }
}
