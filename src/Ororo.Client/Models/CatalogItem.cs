using System.Text.Json.Serialization;

namespace Ororo.Client.Models;

/// <summary>
/// Fields shared by movie and show list items. Every field is optional; the API is parsed leniently.
/// </summary>
public abstract class CatalogItem
{
    /// <summary>Gets or sets the Ororo id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the IMDb id, digits only (no <c>tt</c> prefix).</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the IMDb rating.</summary>
    [JsonConverter(typeof(LenientDoubleConverter))]
    public double? ImdbRating { get; set; }

    /// <summary>Gets or sets the year. A string in the API, and may be empty.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Year { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string? Desc { get; set; }

    /// <summary>Gets or sets the backdrop image URL.</summary>
    public string? BackdropUrl { get; set; }

    /// <summary>Gets or sets the poster image URL.</summary>
    public string? PosterThumb { get; set; }

    /// <summary>Gets or sets the genres.</summary>
    public List<string>? ArrayGenres { get; set; }

    /// <summary>Gets or sets the ISO country codes.</summary>
    public List<string>? ArrayCountries { get; set; }

    /// <summary>Gets or sets the resolution class, "HD" or "SD".</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Resolution { get; set; }

    /// <summary>Gets or sets the length in minutes.</summary>
    [JsonConverter(typeof(LenientIntConverter))]
    public int? Length { get; set; }

    /// <summary>Gets or sets the last update time, Unix seconds.</summary>
    [JsonConverter(typeof(LenientLongConverter))]
    public long? UpdatedAt { get; set; }

    /// <summary>Gets or sets the popularity score (shows; movie details).</summary>
    [JsonConverter(typeof(LenientDoubleConverter))]
    public double? UserPopularity { get; set; }

    /// <summary>Gets or sets the slug.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Slug { get; set; }

    /// <summary>Gets the year as a number, if it parses.</summary>
    [JsonIgnore]
    public int? YearNumber =>
        int.TryParse(Year, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var y) && y > 1800 && y < 3000 ? y : null;

    /// <summary>Gets the IMDb id in <c>tt0000000</c> form, or null.</summary>
    [JsonIgnore]
    public string? ImdbTag
    {
        get
        {
            var digits = ImdbId?.Trim();
            if (string.IsNullOrEmpty(digits))
            {
                return null;
            }

            if (digits.StartsWith("tt", StringComparison.OrdinalIgnoreCase))
            {
                digits = digits[2..];
            }

            if (digits.Length == 0 || !digits.All(char.IsAsciiDigit) || digits.All(c => c == '0'))
            {
                return null;
            }

            return "tt" + digits.PadLeft(7, '0');
        }
    }
}
