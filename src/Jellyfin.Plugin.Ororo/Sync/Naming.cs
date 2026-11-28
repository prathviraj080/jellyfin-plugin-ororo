using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Where one episode goes: season, episode number(s), and the title to show.</summary>
/// <param name="Season">Season number; 0 = specials.</param>
/// <param name="Episode">Episode number.</param>
/// <param name="EpisodeEnd">Last episode of a multi-episode file, or null.</param>
/// <param name="Title">Episode title for the NFO.</param>
public sealed record EpisodeSlot(int Season, int Episode, int? EpisodeEnd, string Title);

/// <summary>File and folder names (§7.5.1, §7.5.2).</summary>
public static partial class Naming
{
    /// <summary>Maximum UTF-8 bytes per path component.</summary>
    public const int MaxComponentBytes = 120;

    /// <summary>The movies folder under the managed root.</summary>
    public const string MoviesFolder = "Movies";

    /// <summary>The shows folder under the managed root.</summary>
    public const string ShowsFolder = "Shows";

    /// <summary>The specials folder name inside a show.</summary>
    public const string SpecialsFolder = "Specials";

    /// <summary>Cleans text for use in a file name.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maxBytes">Maximum UTF-8 bytes.</param>
    /// <returns>A safe name (may be empty).</returns>
    public static string Clean(string? text, int maxBytes = MaxComponentBytes)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormC))
        {
            switch (ch)
            {
                case ':':
                    sb.Append(" - ");
                    break;
                case '/':
                case '\\':
                case '|':
                    sb.Append('-');
                    break;
                case '<':
                case '>':
                case '"':
                case '?':
                case '*':
                    break;
                default:
                    sb.Append(char.IsControl(ch) ? ' ' : ch);
                    break;
            }
        }

        var s = WhitespaceRegex().Replace(sb.ToString(), " ").Trim();
        s = DashRunRegex().Replace(s, " - ");
        s = TruncateUtf8(s, maxBytes);
        return s.TrimEnd('.', ' ').TrimStart(' ');
    }

    /// <summary>Truncates to at most <paramref name="maxBytes"/> UTF-8 bytes without splitting a character.</summary>
    /// <param name="s">The text.</param>
    /// <param name="maxBytes">The byte limit.</param>
    /// <returns>The truncated text.</returns>
    public static string TruncateUtf8(string s, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(s) <= maxBytes)
        {
            return s;
        }

        var sb = new StringBuilder();
        var bytes = 0;
        foreach (var rune in s.EnumerateRunes())
        {
            var n = rune.Utf8SequenceLength;
            if (bytes + n > maxBytes)
            {
                break;
            }

            sb.Append(rune.ToString());
            bytes += n;
        }

        return sb.ToString();
    }

    /// <summary>Movie file base name: <c>{Title} ({Year})</c>.</summary>
    /// <param name="movie">The movie.</param>
    /// <returns>The base name.</returns>
    public static string MovieFileBase(CatalogItem movie) => TitleWithYear(movie, string.Empty);

    /// <summary>Movie folder: <c>{Title} ({Year}) [imdbid-tt…]</c>.</summary>
    /// <param name="movie">The movie.</param>
    /// <returns>The folder name.</returns>
    public static string MovieFolder(CatalogItem movie)
    {
        var hint = movie.ImdbTag is { } imdb ? " [imdbid-" + imdb + "]" : string.Empty;
        return TitleWithYear(movie, hint);
    }

    /// <summary>Show folder: <c>{Title} ({Year}) [tmdbid-…]</c>, falling back to the IMDb hint, then none.</summary>
    /// <param name="show">The show.</param>
    /// <returns>The folder name.</returns>
    public static string ShowFolder(Show show)
    {
        var tmdb = show.TmdbId?.Trim();
        string hint;
        if (!string.IsNullOrEmpty(tmdb) && tmdb.All(char.IsAsciiDigit) && tmdb.Any(c => c != '0'))
        {
            hint = " [tmdbid-" + tmdb + "]";
        }
        else if (show.ImdbTag is { } imdb)
        {
            hint = " [imdbid-" + imdb + "]";
        }
        else
        {
            hint = string.Empty;
        }

        return TitleWithYear(show, hint);
    }

    /// <summary>The suffix that makes a colliding folder name unique.</summary>
    /// <param name="id">The Ororo id.</param>
    /// <returns>The suffix.</returns>
    public static string CollisionSuffix(int id) => " [ororo-" + id.ToString(CultureInfo.InvariantCulture) + "]";

    /// <summary>
    /// Allocates folder names deterministically. Folders already on disk (in <paramref name="existing"/>) stay
    /// reserved for their owner this run, and keep their name while the title's base name is unchanged.
    /// Remaining collisions get <see cref="CollisionSuffix"/>, assigned in id order.
    /// </summary>
    /// <param name="wanted">Ids and their base folder names.</param>
    /// <param name="existing">Ids and the folder names stored in the state.</param>
    /// <returns>Folder name per wanted id.</returns>
    public static Dictionary<int, string> AllocateNames(
        IEnumerable<(int Id, string BaseName)> wanted,
        IReadOnlyDictionary<int, string> existing)
    {
        var taken = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, name) in existing.OrderBy(e => e.Key))
        {
            if (!string.IsNullOrEmpty(name))
            {
                taken.TryAdd(name, id);
            }
        }

        var result = new Dictionary<int, string>();
        var pending = new List<(int Id, string BaseName)>();
        foreach (var (id, baseName) in wanted.OrderBy(w => w.Id))
        {
            if (existing.TryGetValue(id, out var stored)
                && (string.Equals(stored, baseName, StringComparison.Ordinal)
                    || string.Equals(stored, WithSuffix(baseName, id), StringComparison.Ordinal))
                && taken.TryGetValue(stored, out var owner) && owner == id)
            {
                result[id] = stored;
            }
            else
            {
                pending.Add((id, baseName));
            }
        }

        foreach (var (id, baseName) in pending)
        {
            var candidate = baseName;
            if (taken.TryGetValue(candidate, out var owner) && owner != id)
            {
                candidate = WithSuffix(baseName, id);
            }

            var n = 2;
            while (taken.TryGetValue(candidate, out owner) && owner != id)
            {
                candidate = WithSuffix(baseName, id) + " " + n.ToString(CultureInfo.InvariantCulture);
                n++;
            }

            taken[candidate] = id;
            result[id] = candidate;
        }

        return result;
    }

    /// <summary>Adds the collision suffix, keeping the component within the byte limit.</summary>
    /// <param name="baseName">The base name.</param>
    /// <param name="id">The id.</param>
    /// <returns>The suffixed name.</returns>
    public static string WithSuffix(string baseName, int id)
    {
        var suffix = CollisionSuffix(id);
        var room = MaxComponentBytes - Encoding.UTF8.GetByteCount(suffix);
        return TruncateUtf8(baseName, room).TrimEnd('.', ' ') + suffix;
    }

    /// <summary>The season folder: <c>Season 01</c>, or <c>Specials</c> for season 0.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The folder name.</returns>
    public static string SeasonFolder(int season) =>
        season == 0 ? SpecialsFolder : "Season " + season.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>Episode file base: <c>{Show} S01E02</c> or <c>{Show} S01E01-E02</c>.</summary>
    /// <param name="showTitle">The show title.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The file base name (no extension).</returns>
    public static string EpisodeFileBase(string showTitle, EpisodeSlot slot)
    {
        var code = "S" + slot.Season.ToString("00", CultureInfo.InvariantCulture)
            + "E" + slot.Episode.ToString("00", CultureInfo.InvariantCulture);
        if (slot.EpisodeEnd is { } end && end > slot.Episode)
        {
            code += "-E" + end.ToString("00", CultureInfo.InvariantCulture);
        }

        var room = MaxComponentBytes - Encoding.UTF8.GetByteCount(" " + code) - 16;
        var title = Clean(showTitle, room);
        return string.IsNullOrEmpty(title) ? code : title + " " + code;
    }

    /// <summary>
    /// Assigns each episode a slot. Numeric numbers map directly; <c>"1-2"</c> becomes a multi-episode file;
    /// anything else goes to Specials, numbered after the real specials in airdate order.
    /// </summary>
    /// <param name="episodes">The episodes.</param>
    /// <returns>Episode and slot pairs.</returns>
    public static List<(Episode Episode, EpisodeSlot Slot)> AssignSlots(IEnumerable<Episode> episodes)
    {
        var result = new List<(Episode, EpisodeSlot)>();
        var odd = new List<Episode>();
        var maxSpecial = 0;
        foreach (var ep in episodes)
        {
            var season = ep.Season is >= 0 ? ep.Season.Value : 1;
            var number = ep.Number?.Trim();
            var name = string.IsNullOrWhiteSpace(ep.Name) ? null : ep.Name.Trim();
            if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 0)
            {
                result.Add((ep, new EpisodeSlot(season, n, null, name ?? "Episode " + n.ToString(CultureInfo.InvariantCulture))));
                if (season == 0)
                {
                    maxSpecial = Math.Max(maxSpecial, n);
                }
            }
            else if (number is not null && RangeRegex().Match(number) is { Success: true } m
                     && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var a)
                     && int.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, out var b)
                     && b > a)
            {
                result.Add((ep, new EpisodeSlot(season, a, b, name ?? "Episodes " + number)));
                if (season == 0)
                {
                    maxSpecial = Math.Max(maxSpecial, b);
                }
            }
            else
            {
                odd.Add(ep);
            }
        }

        var index = maxSpecial;
        foreach (var ep in odd.OrderBy(e => e.Airdate ?? "9999", StringComparer.Ordinal).ThenBy(e => e.Id))
        {
            index++;
            var original = ep.Number?.Trim();
            var name = string.IsNullOrWhiteSpace(ep.Name) ? null : ep.Name.Trim();
            var title = (original, name) switch
            {
                (null or "", null) => "Special " + index.ToString(CultureInfo.InvariantCulture),
                (null or "", _) => name!,
                (_, null) => original,
                _ => original + " - " + name,
            };
            result.Add((ep, new EpisodeSlot(0, index, null, title)));
        }

        return result;
    }

    private static string TitleWithYear(CatalogItem item, string hint)
    {
        var year = item.YearNumber is { } y ? " (" + y.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty;
        var tail = year + hint;
        var room = MaxComponentBytes - Encoding.UTF8.GetByteCount(tail);
        var title = Clean(item.Name, room);
        if (string.IsNullOrEmpty(title))
        {
            title = "Ororo " + item.Id.ToString(CultureInfo.InvariantCulture);
        }

        return title + tail;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\s*-\s+-\s*")]
    private static partial Regex DashRunRegex();

    [GeneratedRegex(@"^(\d+)\s*[-–]\s*(\d+)$")]
    private static partial Regex RangeRegex();
}
