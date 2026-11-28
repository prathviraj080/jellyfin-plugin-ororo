using System.Globalization;
using System.Text;
using System.Xml;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Renders Kodi/Jellyfin NFO files with <see cref="XmlWriter"/> (§7.5.3).</summary>
public static class NfoWriter
{
    /// <summary>
    /// Bump when the rendered NFO format changes: every NFO is then rewritten once (§14, "render version").
    /// 2 = marker comment, studio/tag, stream details.
    /// </summary>
    public const int TemplateVersion = 2;

    /// <summary>The comment that identifies NFOs written by this plugin (anything else is Jellyfin's or the user's).</summary>
    public const string Marker = "written by jellyfin-plugin-ororo";

    private static readonly XmlWriterSettings Settings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = true,
        IndentChars = "  ",
        NewLineChars = "\n",
        NewLineHandling = NewLineHandling.Replace,
        OmitXmlDeclaration = false,
    };

    /// <summary>Renders <c>movie.nfo</c>.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="artwork">Whether to link Ororo's artwork.</param>
    /// <returns>UTF-8 bytes.</returns>
    public static byte[] Movie(CatalogItem movie, bool artwork) => Movie(movie, artwork, mark: false);

    /// <summary>Renders <c>movie.nfo</c>.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="artwork">Whether to link Ororo's artwork.</param>
    /// <param name="mark">Whether to add the "Ororo.tv" studio and tag.</param>
    /// <returns>UTF-8 bytes.</returns>
    public static byte[] Movie(CatalogItem movie, bool artwork, bool mark) => Render(w =>
    {
        w.WriteStartElement("movie");
        WriteCommon(w, movie, mark);
        if (movie.ImdbTag is { } imdb)
        {
            UniqueId(w, "imdb", imdb, isDefault: true);
        }

        UniqueId(w, "ororo", "movie-" + Id(movie.Id), isDefault: movie.ImdbTag is null);
        WriteStreamDetails(w, movie.Resolution, movie.Length);
        if (artwork)
        {
            WriteArtwork(w, movie);
        }

        w.WriteEndElement();
    });

    /// <summary>Renders <c>tvshow.nfo</c>.</summary>
    /// <param name="show">The show.</param>
    /// <param name="artwork">Whether to link Ororo's artwork.</param>
    /// <returns>UTF-8 bytes.</returns>
    public static byte[] Show(Show show, bool artwork) => Show(show, artwork, mark: false);

    /// <summary>Renders <c>tvshow.nfo</c>.</summary>
    /// <param name="show">The show.</param>
    /// <param name="artwork">Whether to link Ororo's artwork.</param>
    /// <param name="mark">Whether to add the "Ororo.tv" studio and tag.</param>
    /// <returns>UTF-8 bytes.</returns>
    public static byte[] Show(Show show, bool artwork, bool mark) => Render(w =>
    {
        w.WriteStartElement("tvshow");
        WriteCommon(w, show, mark);
        if (show.Ended is { } ended)
        {
            Element(w, "status", ended ? "Ended" : "Continuing");
        }

        var tmdb = show.TmdbId?.Trim();
        var hasTmdb = !string.IsNullOrEmpty(tmdb) && tmdb.All(char.IsAsciiDigit) && tmdb.Any(c => c != '0');
        if (hasTmdb)
        {
            UniqueId(w, "tmdb", tmdb!, isDefault: true);
        }

        if (show.ImdbTag is { } imdb)
        {
            UniqueId(w, "imdb", imdb, isDefault: !hasTmdb);
        }

        UniqueId(w, "ororo", "show-" + Id(show.Id), isDefault: !hasTmdb && show.ImdbTag is null);
        if (artwork)
        {
            WriteArtwork(w, show);
        }

        w.WriteEndElement();
    });

    /// <summary>Renders an episode NFO (<c>&lt;episodedetails&gt;</c>).</summary>
    /// <param name="episode">The episode.</param>
    /// <param name="slot">Its slot.</param>
    /// <param name="showTitle">The show title.</param>
    /// <returns>UTF-8 bytes.</returns>
    public static byte[] Episode(Episode episode, EpisodeSlot slot, string? showTitle) => Episode(episode, slot, showTitle, null);

    /// <summary>Renders an episode NFO (<c>&lt;episodedetails&gt;</c>).</summary>
    /// <param name="episode">The episode.</param>
    /// <param name="slot">Its slot.</param>
    /// <param name="showTitle">The show title.</param>
    /// <param name="showLength">The show's typical episode length in minutes (Ororo has no per-episode length).</param>
    /// <returns>UTF-8 bytes.</returns>
    public static byte[] Episode(Episode episode, EpisodeSlot slot, string? showTitle, int? showLength) => Render(w =>
    {
        w.WriteStartElement("episodedetails");
        Element(w, "title", slot.Title);
        Element(w, "showtitle", showTitle);
        Element(w, "season", slot.Season.ToString(CultureInfo.InvariantCulture));
        Element(w, "episode", slot.Episode.ToString(CultureInfo.InvariantCulture));
        if (slot.EpisodeEnd is { } end)
        {
            Element(w, "episodenumberend", end.ToString(CultureInfo.InvariantCulture));
        }

        Element(w, "plot", episode.Plot);
        if (DateOnly.TryParseExact(episode.Airdate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var aired))
        {
            Element(w, "aired", aired.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (showLength is > 0 and { } len)
        {
            Element(w, "runtime", len.ToString(CultureInfo.InvariantCulture));
        }

        UniqueId(w, "ororo", "episode-" + Id(episode.Id), isDefault: true);
        WriteStreamDetails(w, episode.Resolution, showLength);
        w.WriteEndElement();
    });

    /// <summary>Whether a file's content was written by this plugin.</summary>
    /// <param name="path">The NFO path.</param>
    /// <returns>True if it carries <see cref="Marker"/>.</returns>
    public static bool IsOurs(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            var head = new char[512];
            var n = reader.ReadBlock(head, 0, head.Length);
            return new string(head, 0, n).Contains(Marker, StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Removes characters that XML 1.0 can't hold.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Clean text.</returns>
    public static string XmlSafe(string text)
    {
        if (text.All(XmlConvert.IsXmlChar))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (XmlConvert.IsXmlChar(c))
            {
                sb.Append(c);
            }
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c))
            {
                sb.Append(c).Append(text[i + 1]);
                i++;
            }
        }

        return sb.ToString();
    }

    /// <summary>The studio and tag that mark Ororo titles in every client.</summary>
    public const string SourceMark = "Ororo.tv";

    private static void WriteCommon(XmlWriter w, CatalogItem item, bool mark)
    {
        Element(w, "title", item.Name);
        if (item.YearNumber is { } year)
        {
            Element(w, "year", year.ToString(CultureInfo.InvariantCulture));
        }

        Element(w, "plot", item.Desc);
        if (item.ImdbRating is { } rating && rating > 0)
        {
            Element(w, "rating", rating.ToString("0.0", CultureInfo.InvariantCulture));
        }

        foreach (var g in (item.ArrayGenres ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Element(w, "genre", g.Trim());
        }

        foreach (var c in (item.ArrayCountries ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Element(w, "country", c.Trim());
        }

        if (item.Length is > 0 and { } length)
        {
            Element(w, "runtime", length.ToString(CultureInfo.InvariantCulture));
        }

        if (mark)
        {
            // First studio, so detail pages read "Ororo.tv, …"; the tag allows filtering and per-user blocking.
            Element(w, "studio", SourceMark);
            Element(w, "tag", SourceMark);
        }
    }

    /// <summary>
    /// Kodi-style stream details, so apps can show 1080p / H.264 / AAC before the first play probes the stream. Ororo
    /// serves H.264 + AAC stereo; "HD" is written as 1080p and "SD" as 480p (approximate: the first play probes the real values).
    /// </summary>
    private static void WriteStreamDetails(XmlWriter w, string? resolution, int? lengthMinutes)
    {
        var (width, height) = resolution?.Trim().ToUpperInvariant() switch
        {
            "HD" => (1920, 1080),
            "SD" => (854, 480),
            _ => (0, 0),
        };
        w.WriteStartElement("fileinfo");
        w.WriteStartElement("streamdetails");
        w.WriteStartElement("video");
        Element(w, "codec", "h264");
        if (height > 0)
        {
            Element(w, "width", width.ToString(CultureInfo.InvariantCulture));
            Element(w, "height", height.ToString(CultureInfo.InvariantCulture));
        }

        if (lengthMinutes is > 0 and { } minutes)
        {
            Element(w, "durationinseconds", (minutes * 60).ToString(CultureInfo.InvariantCulture));
        }

        w.WriteEndElement();
        w.WriteStartElement("audio");
        Element(w, "codec", "aac");
        Element(w, "channels", "2");
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void WriteArtwork(XmlWriter w, CatalogItem item)
    {
        if (IsHttpUrl(item.PosterThumb))
        {
            w.WriteStartElement("thumb");
            w.WriteAttributeString("aspect", "poster");
            w.WriteString(XmlSafe(item.PosterThumb!));
            w.WriteEndElement();
        }

        if (IsHttpUrl(item.BackdropUrl))
        {
            w.WriteStartElement("fanart");
            Element(w, "thumb", item.BackdropUrl);
            w.WriteEndElement();
        }
    }

    private static bool IsHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    private static void UniqueId(XmlWriter w, string type, string value, bool isDefault)
    {
        w.WriteStartElement("uniqueid");
        w.WriteAttributeString("type", type);
        if (isDefault)
        {
            w.WriteAttributeString("default", "true");
        }

        w.WriteString(XmlSafe(value));
        w.WriteEndElement();
    }

    private static void Element(XmlWriter w, string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        w.WriteElementString(name, XmlSafe(value.Trim()));
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static byte[] Render(Action<XmlWriter> body)
    {
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, Settings))
        {
            w.WriteStartDocument(standalone: true);
            w.WriteComment(" " + Marker + " ");
            body(w);
            w.WriteEndDocument();
        }

        ms.WriteByte((byte)'\n');
        return ms.ToArray();
    }
}
