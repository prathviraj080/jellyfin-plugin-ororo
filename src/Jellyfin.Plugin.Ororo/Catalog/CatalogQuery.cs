using Jellyfin.Plugin.Ororo.Configuration;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Catalog;

/// <summary>Filters and sort orders over catalogue items (steps 2 and 3 of §7.3).</summary>
public static class CatalogQuery
{
    /// <summary>Gets the "newest" timestamp: movies use updated_at, shows newest_video ?? updated_at.</summary>
    /// <param name="item">The item.</param>
    /// <returns>Unix seconds, or 0.</returns>
    public static long NewestKey(CatalogItem item) =>
        item is Show s ? s.NewestVideo ?? s.UpdatedAt ?? 0 : item.UpdatedAt ?? 0;

    /// <summary>Checks an item against the filters.</summary>
    /// <param name="item">The item.</param>
    /// <param name="f">The filters.</param>
    /// <returns>True if it passes.</returns>
    public static bool Matches(CatalogItem item, CatalogFilters? f)
    {
        if (f is null)
        {
            return true;
        }

        var genres = item.ArrayGenres ?? [];
        if (f.IncludeGenres is { Length: > 0 } inc
            && !genres.Any(g => inc.Contains(g, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (f.ExcludeGenres is { Length: > 0 } exc
            && genres.Any(g => exc.Contains(g, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (f.Countries is { Length: > 0 } countries
            && !(item.ArrayCountries ?? []).Any(c => countries.Contains(c, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (f.YearFrom is not null || f.YearTo is not null)
        {
            var year = item.YearNumber;
            if (year is null || year < f.YearFrom || year > f.YearTo)
            {
                return false;
            }
        }

        if (f.MinImdbRating is { } minRating && (item.ImdbRating ?? 0) < minRating)
        {
            return false;
        }

        if (f.Resolution != ResolutionFilter.Any
            && !string.Equals(item.Resolution, f.Resolution.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (f.MinLength is not null || f.MaxLength is not null)
        {
            var length = item.Length;
            if (length is null || length < f.MinLength || length > f.MaxLength)
            {
                return false;
            }
        }

        if (item is Show show && f.ShowStatus != ShowStatusFilter.Any)
        {
            var ended = show.Ended == true;
            if ((f.ShowStatus == ShowStatusFilter.Ended) != ended)
            {
                return false;
            }
        }

        if (f.AddedSinceUtc is { } since)
        {
            var sinceUnix = new DateTimeOffset(DateTime.SpecifyKind(since, DateTimeKind.Utc)).ToUnixTimeSeconds();
            if (NewestKey(item) < sinceUnix)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Sorts items. Ties are broken by id, descending.</summary>
    /// <typeparam name="T">Item type.</typeparam>
    /// <param name="items">The items.</param>
    /// <param name="sort">The sort order.</param>
    /// <param name="descending">Whether to sort descending.</param>
    /// <returns>A new sorted list.</returns>
    public static List<T> Sort<T>(IEnumerable<T> items, SortOrder sort, bool descending)
        where T : CatalogItem
    {
        IOrderedEnumerable<T> ordered = sort switch
        {
            SortOrder.Title => descending
                ? items.OrderByDescending(i => i.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(i => i.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase),
            _ => descending
                ? items.OrderByDescending(i => NumericKey(i, sort))
                : items.OrderBy(i => NumericKey(i, sort)),
        };
        return ordered.ThenByDescending(i => i.Id).ToList();
    }

    private static double NumericKey(CatalogItem item, SortOrder sort) => sort switch
    {
        SortOrder.ReleaseYear => item.YearNumber ?? 0,
        SortOrder.ImdbRating => item.ImdbRating ?? 0,
        SortOrder.Popularity => item.UserPopularity ?? 0,
        _ => NewestKey(item),
    };
}
