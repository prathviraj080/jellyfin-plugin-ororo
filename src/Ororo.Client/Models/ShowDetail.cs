using System.Text.Json.Serialization;

namespace Ororo.Client.Models;

/// <summary><c>GET /shows/{id}</c>: a show plus its episodes.</summary>
public sealed class ShowDetail : Show
{
    /// <summary>Gets or sets the number of seasons.</summary>
    [JsonConverter(typeof(LenientIntConverter))]
    public int? Seasons { get; set; }

    /// <summary>Gets or sets the episodes.</summary>
    public List<Episode>? Episodes { get; set; }
}

/// <summary>An episode in a show detail response.</summary>
/// <remarks>The API's <c>info</c> object (smil/original source paths) is deliberately not modelled: it must never be used.</remarks>
public class Episode
{
    /// <summary>Gets or sets the Ororo episode id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the episode title.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the plot.</summary>
    public string? Plot { get; set; }

    /// <summary>Gets or sets the season number; 0 means specials.</summary>
    [JsonConverter(typeof(LenientIntConverter))]
    public int? Season { get; set; }

    /// <summary>Gets or sets the episode number. A string: may be a range or non-numeric.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Number { get; set; }

    /// <summary>Gets or sets the resolution class.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Resolution { get; set; }

    /// <summary>Gets or sets the air date (yyyy-MM-dd).</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Airdate { get; set; }

    /// <summary>Gets or sets the last update time, Unix seconds.</summary>
    [JsonConverter(typeof(LenientLongConverter))]
    public long? UpdatedAt { get; set; }

    /// <summary>Gets or sets the available resolutions (relative, unsigned paths: never used directly).</summary>
    public Dictionary<string, string>? Versions { get; set; }
}
