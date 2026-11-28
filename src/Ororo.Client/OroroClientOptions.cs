namespace Ororo.Client;

/// <summary>Login for the Ororo API.</summary>
/// <param name="Username">The Ororo account email.</param>
/// <param name="Password">The password.</param>
public sealed record OroroCredentials(string Username, string Password)
{
    /// <summary>Gets a value indicating whether both parts are set.</summary>
    public bool IsComplete => !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrEmpty(Password);

    /// <inheritdoc />
    public override string ToString() => $"OroroCredentials({Username}, {Redaction.Mask})";
}

/// <summary>Options for <see cref="OroroClient"/>.</summary>
public sealed class OroroClientOptions
{
    /// <summary>The name of the <see cref="System.Net.Http.IHttpClientFactory"/> client.</summary>
    public const string HttpClientName = "Ororo";

    /// <summary>Environment variable that replaces the API base URLs (testing only, e.g. the e2e fake server).</summary>
    public const string BaseUrlOverrideVariable = "JELLYFIN_PLUGIN_ORORO_API_BASE";

    /// <summary>Gets the default API base URLs, tried in order with failover.</summary>
    public static IReadOnlyList<Uri> DefaultBaseUrls { get; } =
    [
        new Uri("https://front.ororo.tv/api/v2/"),
        new Uri("https://front.ororo-mirror.tv/api/v2/"),
    ];

    /// <summary>Gets or sets the API base URLs.</summary>
    public IReadOnlyList<Uri> BaseUrls { get; set; } = DefaultBaseUrls;

    /// <summary>Gets or sets the plugin version for the User-Agent.</summary>
    public string Version { get; set; } = "0.1.0";

    /// <summary>Gets or sets the timeout for the whole-catalogue calls.</summary>
    public TimeSpan CatalogTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets the timeout for every other call.</summary>
    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets or sets the number of attempts for retryable failures (429, 5xx, timeouts).</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Gets the User-Agent header value.</summary>
    public string UserAgent => $"Jellyfin-Plugin-Ororo/{Version} (+https://github.com/prathviraj080/jellyfin-plugin-ororo)";

    /// <summary>
    /// Builds options honouring <see cref="BaseUrlOverrideVariable"/> (comma-separated URLs).
    /// </summary>
    /// <param name="version">The plugin version.</param>
    /// <returns>The options.</returns>
    public static OroroClientOptions FromEnvironment(string version)
    {
        var options = new OroroClientOptions { Version = version };
        var overrideValue = Environment.GetEnvironmentVariable(BaseUrlOverrideVariable);
        if (!string.IsNullOrWhiteSpace(overrideValue))
        {
            var urls = overrideValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(u => Uri.TryCreate(u.EndsWith('/') ? u : u + "/", UriKind.Absolute, out var uri) ? uri : null)
                .OfType<Uri>()
                .ToList();
            if (urls.Count > 0)
            {
                options.BaseUrls = urls;
            }
        }

        return options;
    }

    /// <summary>
    /// Whether a URL may receive the account's Basic login: only Ororo's own hosts (or the configured base hosts).
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns>True when the host is trusted.</returns>
    public bool IsTrustedHost(Uri url)
    {
        if (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
        {
            return false;
        }

        var host = url.Host;
        if (BaseUrls.Any(b => string.Equals(b.Host, host, StringComparison.OrdinalIgnoreCase) && b.Scheme == url.Scheme && b.Port == url.Port))
        {
            return true;
        }

        return url.Scheme == Uri.UriSchemeHttps && (IsDomainOrSub(host, "ororo.tv") || IsDomainOrSub(host, "ororo-mirror.tv"));
    }

    private static bool IsDomainOrSub(string host, string domain) =>
        string.Equals(host, domain, StringComparison.OrdinalIgnoreCase)
        || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
}
