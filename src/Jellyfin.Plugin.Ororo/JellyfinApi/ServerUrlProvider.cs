using Jellyfin.Plugin.Ororo.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// §7.6.3. Auto mode: the URL the admin reached Jellyfin on (recorded by the settings page, which honours
/// Jellyfin's published server URL), else Jellyfin's own local URL. Custom mode overrides both.
/// </summary>
public sealed class ServerUrlProvider : IServerUrlProvider
{
    private readonly IServerApplicationHost _host;
    private readonly IServerConfigurationManager _config;
    private readonly IPluginContext _context;

    /// <summary>Initializes a new instance of the <see cref="ServerUrlProvider"/> class.</summary>
    /// <param name="host">The server host.</param>
    /// <param name="config">Server configuration.</param>
    /// <param name="context">Plugin context.</param>
    public ServerUrlProvider(IServerApplicationHost host, IServerConfigurationManager config, IPluginContext context)
    {
        _host = host;
        _config = config;
        _context = context;
    }

    /// <inheritdoc />
    public string GetBaseUrl()
    {
        var c = _context.Configuration;
        if (c.BaseUrlMode == BaseUrlMode.Custom && IsHttpUrl(c.CustomBaseUrl))
        {
            return c.CustomBaseUrl.Trim().TrimEnd('/');
        }

        return GetAutoBaseUrl();
    }

    /// <inheritdoc />
    public string GetAutoBaseUrl()
    {
        var detected = _context.Configuration.DetectedBaseUrl;
        if (IsHttpUrl(detected) && IsUsefulHost(new Uri(detected.Trim()).Host))
        {
            return detected.Trim().TrimEnd('/');
        }

        return LocalUrl();
    }

    /// <inheritdoc />
    public string? DetectFromRequest(Microsoft.AspNetCore.Http.HttpRequest request)
    {
        // 1. Jellyfin's own idea of its address for this client (honours the published server URL).
        var smart = _host.GetSmartApiUrl(request);
        if (IsHttpUrl(smart) && IsUsefulHost(new Uri(smart).Host))
        {
            return smart.Trim().TrimEnd('/');
        }

        // 2. The address the admin's browser used (e.g. http://192.168.1.10:8096).
        if (request.Host.HasValue && IsUsefulHost(request.Host.Host))
        {
            return request.Scheme + "://" + request.Host.Value + BasePath();
        }

        // 3. Nothing usable (Docker bridge or loopback only): Auto falls back to Jellyfin's local URL.
        return null;
    }

    /// <summary>
    /// Whether a host is worth writing into .strm files: not loopback, and not a Docker bridge address
    /// (172.16.0.0/12), which LAN clients can't reach.
    /// </summary>
    /// <param name="host">Host name or IP.</param>
    /// <returns>True if usable.</returns>
    public static bool IsUsefulHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            return true;
        }

        if (System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any))
        {
            return false;
        }

        var b = ip.MapToIPv4().GetAddressBytes();
        return !(ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && b[0] == 172 && b[1] >= 16 && b[1] <= 31);
    }

    /// <summary>Jellyfin's own loopback URL: <c>http://localhost:{port}{baseUrl}</c>.</summary>
    /// <returns>The URL.</returns>
    public string LocalUrl()
    {
        var network = _config.GetNetworkConfiguration();
        var basePath = BasePath();
        var port = _host.HttpPort > 0 ? _host.HttpPort : network.InternalHttpPort;
        return "http://localhost:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + basePath;
    }

    private string BasePath()
    {
        var basePath = _config.GetNetworkConfiguration().BaseUrl?.Trim().TrimEnd('/') ?? string.Empty;
        return basePath.Length > 0 && !basePath.StartsWith('/') ? "/" + basePath : basePath;
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
}
