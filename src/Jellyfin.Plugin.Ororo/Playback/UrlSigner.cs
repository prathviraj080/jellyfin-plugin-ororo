using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.Ororo.Playback;

/// <summary>Kinds of playable items.</summary>
public static class PlayKind
{
    /// <summary>A movie.</summary>
    public const string Movie = "movie";

    /// <summary>An episode.</summary>
    public const string Episode = "episode";

    /// <summary>Whether <paramref name="kind"/> is valid.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>True if valid.</returns>
    public static bool IsValid(string? kind) => kind is Movie or Episode;
}

/// <summary>
/// Signs play URLs: <c>sig = base64url(HMAC-SHA256(secret, "v1|{kind}|{id}"))</c>, truncated to 22 characters
/// (128 bits), compared in constant time (§7.6.2).
/// </summary>
public sealed class UrlSigner
{
    /// <summary>The scheme version written into URLs.</summary>
    public const string Version = "1";

    /// <summary>Signature length in characters.</summary>
    public const int SignatureLength = 22;

    private readonly Func<string> _secret;

    /// <summary>Initializes a new instance of the <see cref="UrlSigner"/> class.</summary>
    /// <param name="secret">Reads the current base64 secret.</param>
    public UrlSigner(Func<string> secret)
    {
        _secret = secret;
    }

    /// <summary>Computes the signature.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The Ororo id.</param>
    /// <returns>The signature.</returns>
    public string Sign(string kind, int id)
    {
        var key = Convert.FromBase64String(_secret());
        var message = Encoding.UTF8.GetBytes("v" + Version + "|" + kind + "|" + id.ToString(CultureInfo.InvariantCulture));
        var mac = HMACSHA256.HashData(key, message);
        return Base64Url(mac)[..SignatureLength];
    }

    /// <summary>Checks a signature in constant time.</summary>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The id.</param>
    /// <param name="version">The <c>v</c> parameter.</param>
    /// <param name="signature">The <c>sig</c> parameter.</param>
    /// <returns>True if valid.</returns>
    public bool Verify(string? kind, int id, string? version, string? signature)
    {
        if (!PlayKind.IsValid(kind) || id <= 0 || version != Version || string.IsNullOrEmpty(signature) || signature.Length != SignatureLength)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Sign(kind!, id));
        var actual = Encoding.ASCII.GetBytes(signature);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>Builds the full play URL.</summary>
    /// <param name="baseUrl">The server base URL (no trailing slash needed).</param>
    /// <param name="kind">movie or episode.</param>
    /// <param name="id">The id.</param>
    /// <returns>The URL.</returns>
    public string BuildPlayUrl(string baseUrl, string kind, int id) =>
        baseUrl.TrimEnd('/') + "/Ororo/Play/" + kind + "/" + id.ToString(CultureInfo.InvariantCulture)
        + "?v=" + Version + "&sig=" + Sign(kind, id);

    /// <summary>A short fingerprint of the secret, to detect rotation (not reversible).</summary>
    /// <returns>Hex fingerprint.</returns>
    public string Fingerprint() =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("ororo-fp|" + _secret())))[..16];

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
