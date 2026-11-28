using System.Globalization;
using System.Text;
using System.Xml;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Renders Kodi/Jellyfin NFO files with <see cref="XmlWriter"/> (§7.5.3).</summary>
public static class NfoWriter
{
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
    public static byte[] Movie(CatalogItem movie, bool artwork) => Render(w =>
    {
        w.WriteStartElement("movie");
        WriteCommon(w, movie);
        if (movie.ImdbTag is { } imdb)
        {
            UniqueId(w, "imdb", imdb, isDefault: true);
        }

        UniqueId(w, "ororo", "movie-" + Id(movie.Id), isDefault: movie.ImdbTag is null);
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
    public static byte[] Show(Show show, bool artwork) => Render(w =>
    {
        w.WriteStartElement("tvshow");
        WriteCommon(w, show);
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
    public static byte[] Episode(Episode episode, EpisodeSlot slot, string? showTitle) => Render(w =>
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

        UniqueId(w, "ororo", "episode-" + Id(episode.Id), isDefault: true);
        w.WriteEndElement();
    });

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

    private static void WriteCommon(XmlWriter w, CatalogItem item)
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
            body(w);
            w.WriteEndDocument();
        }

        ms.WriteByte((byte)'\n');
        return ms.ToArray();
    }
}
