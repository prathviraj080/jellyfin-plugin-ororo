using System.Text.RegularExpressions;

namespace Ororo.Client;

/// <summary>
/// Masks secrets in strings before they reach a log, a status message or an exception message:
/// <c>wmsAuthSign</c> tokens, <c>nimblesessionid</c> values, our own play-URL signatures,
/// <c>Authorization: Basic …</c> headers and <c>user:pass@</c> URL credentials.
/// </summary>
public static partial class Redaction
{
    /// <summary>The replacement text.</summary>
    public const string Mask = "***";

    /// <summary>Redacts every known secret pattern in <paramref name="text"/>.</summary>
    /// <param name="text">Text that may contain secrets.</param>
    /// <returns>The text with secrets masked.</returns>
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var s = QueryTokenRegex().Replace(text, m => m.Groups[1].Value + Mask);
        s = AuthHeaderRegex().Replace(s, m => m.Groups[1].Value + Mask);
        s = BareBasicRegex().Replace(s, "Basic " + Mask);
        s = UserInfoRegex().Replace(s, "$1" + Mask + ":" + Mask + "@");
        return s;
    }

    /// <summary>Redacts a URL. Returns an empty string for null.</summary>
    /// <param name="url">The URL.</param>
    /// <returns>The redacted URL.</returns>
    public static string Redact(Uri? url) => url is null ? string.Empty : Redact(url.OriginalString);

    // wmsAuthSign / nimblesessionid / sig / token-ish parameters, in query strings or path segments.
    [GeneratedRegex(@"((?:wmsAuthSign|nimblesessionid|sig|token|api_key|apikey|password)=)[^&\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QueryTokenRegex();

    [GeneratedRegex(@"(Authorization\s*[:=]\s*""?(?:Basic|Bearer|MediaBrowser)\s+)[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthHeaderRegex();

    [GeneratedRegex(@"\bBasic\s+(?!\*\*\*)[A-Za-z0-9+/]{6,}={0,2}", RegexOptions.CultureInvariant)]
    private static partial Regex BareBasicRegex();

    [GeneratedRegex(@"(\b[a-z][a-z0-9+.-]*://)[^/\s:@]+:[^/\s@]*@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserInfoRegex();
}
