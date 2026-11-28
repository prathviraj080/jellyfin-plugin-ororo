using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// Registers the "Ororo" provider id, so NFO <c>&lt;uniqueid type="ororo"&gt;</c> values are imported as
/// provider ids (§5, P0.6). Values look like <c>movie-123</c>, <c>show-45</c>, <c>episode-678</c>.
/// </summary>
public sealed class OroroExternalId : IExternalId
{
    /// <summary>The provider id key.</summary>
    public const string ProviderKey = "Ororo";

    /// <inheritdoc />
    public string ProviderName => "Ororo.tv";

    /// <inheritdoc />
    public string Key => ProviderKey;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => null;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is Movie or Series or Episode;
}
