using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>Reads Jellyfin favourites on Ororo items (§7.8) and the titles in the user's other libraries.</summary>
public sealed class ItemLookup : IFavoritesSource, IOwnedTitlesSource
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;

    /// <summary>Initializes a new instance of the <see cref="ItemLookup"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    public ItemLookup(ILibraryManager libraryManager, IUserManager userManager)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> GetFavoriteOroroIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in _userManager.GetUsers())
        {
            var items = _libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                IsFavorite = true,
                Recursive = true,
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            });
            foreach (var item in items)
            {
                if (item.ProviderIds.TryGetValue(OroroExternalId.ProviderKey, out var value) && !string.IsNullOrEmpty(value))
                {
                    ids.Add(value);
                }
            }
        }

        return ids;
    }

    /// <inheritdoc />
    public Catalog.OwnedTitles GetOwnedTitles(string root)
    {
        var owned = new Catalog.OwnedTitles();
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        });
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.Path) || Sync.SafetyGuard.IsUnder(root, item.Path))
            {
                continue;
            }

            if (item.ProviderIds.TryGetValue("Imdb", out var imdb) && !string.IsNullOrWhiteSpace(imdb))
            {
                owned.Imdb.Add(imdb.Trim());
            }

            if (item.ProviderIds.TryGetValue("Tmdb", out var tmdb) && !string.IsNullOrWhiteSpace(tmdb))
            {
                (item is MediaBrowser.Controller.Entities.TV.Series ? owned.TmdbShows : owned.TmdbMovies).Add(tmdb.Trim());
            }
        }

        return owned;
    }
}
