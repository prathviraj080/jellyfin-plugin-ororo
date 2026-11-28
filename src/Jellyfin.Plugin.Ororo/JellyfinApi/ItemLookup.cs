using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>Reads Jellyfin favourites on Ororo items (§7.8 "Jellyfin favourites" preset).</summary>
public sealed class ItemLookup : IFavoritesSource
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
}
