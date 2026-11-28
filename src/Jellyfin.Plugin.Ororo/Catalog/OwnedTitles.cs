using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Catalog;

/// <summary>IMDb and TMDB ids of movies and shows in the user's other (non-Ororo) libraries.</summary>
public sealed class OwnedTitles
{
    /// <summary>Gets an empty set.</summary>
    public static OwnedTitles None { get; } = new();

    /// <summary>Gets IMDb ids (<c>tt…</c>), lower-case.</summary>
    public HashSet<string> Imdb { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets TMDB ids of movies.</summary>
    public HashSet<string> TmdbMovies { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets TMDB ids of series.</summary>
    public HashSet<string> TmdbShows { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the number of known ids.</summary>
    public int Count => Imdb.Count + TmdbMovies.Count + TmdbShows.Count;

    /// <summary>Whether a catalogue item is already owned.</summary>
    /// <param name="item">The item.</param>
    /// <returns>True if a library outside the Ororo folder has it.</returns>
    public bool Contains(CatalogItem item)
    {
        if (item.ImdbTag is { } imdb && Imdb.Contains(imdb))
        {
            return true;
        }

        return item is Show show && show.TmdbId is { Length: > 0 } tmdb && TmdbShows.Contains(tmdb.Trim());
    }
}
