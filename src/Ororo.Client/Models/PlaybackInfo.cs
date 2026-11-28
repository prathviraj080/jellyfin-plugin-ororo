using System.Text.Json.Serialization;

namespace Ororo.Client.Models;

/// <summary>
/// <c>GET /movies/{id}</c> or <c>GET /episodes/{id}</c>: the playback fields. The URLs are signed and
/// account-bound: treat them as secrets and never log them unredacted.
/// </summary>
public sealed class PlaybackInfo
{
    /// <summary>Gets or sets the id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the show name (episodes only).</summary>
    public string? ShowName { get; set; }

    /// <summary>Gets or sets the signed HLS master playlist URL.</summary>
    public string? Url { get; set; }

    /// <summary>Gets or sets the signed progressive MP4 URL (best resolution).</summary>
    public string? DownloadUrl { get; set; }

    /// <summary>Gets or sets the subtitle tracks.</summary>
    public List<SubtitleTrack>? Subtitles { get; set; }

    /// <summary>Gets or sets the available resolutions, when the API lists them.</summary>
    public Dictionary<string, string>? Versions { get; set; }

    /// <summary>Gets or sets the YouTube trailer id.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Trailer { get; set; }

    /// <summary>Gets or sets the slug.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Slug { get; set; }
}

/// <summary>A WebVTT subtitle track.</summary>
public sealed class SubtitleTrack
{
    /// <summary>Gets or sets the ISO 639-1 language code.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Lang { get; set; }

    /// <summary>Gets or sets the absolute URL of the .vtt file.</summary>
    public string? Url { get; set; }
}
