using System.Text.Json.Serialization;

namespace Ororo.Client.Models;

/// <summary>A show from <c>GET /shows</c>.</summary>
public class Show : CatalogItem
{
    /// <summary>Gets or sets a value indicating whether the show has ended.</summary>
    [JsonConverter(typeof(LenientBoolConverter))]
    public bool? Ended { get; set; }

    /// <summary>Gets or sets the TMDB id (string; may be empty).</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? TmdbId { get; set; }

    /// <summary>Gets or sets the time the newest episode was added, Unix seconds.</summary>
    [JsonConverter(typeof(LenientLongConverter))]
    public long? NewestVideo { get; set; }
}

/// <summary>Response wrapper for <c>GET /shows</c>.</summary>
internal sealed class ShowList
{
    public List<Show>? Shows { get; set; }
}
