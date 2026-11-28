using Jellyfin.Plugin.Ororo.Configuration;

namespace Jellyfin.Plugin.Ororo.Catalog;

/// <summary>Named starting points for "What to sync". Applying one only changes selection settings.</summary>
public static class Presets
{
    /// <summary>Ororo's default: everything, newest first, added in batches.</summary>
    public const string Default = "default";

    /// <summary>The reference small-NAS profile (§13).</summary>
    public const string SmallNas = "small-nas";

    /// <summary>A taste: the newest 100 movies and 25 shows.</summary>
    public const string Sampler = "sampler";

    /// <summary>Gets the preset names.</summary>
    public static IReadOnlyList<string> Names { get; } = [Default, SmallNas, Sampler];

    /// <summary>Applies a preset to <paramref name="config"/>.</summary>
    /// <param name="config">The configuration.</param>
    /// <param name="name">The preset name.</param>
    /// <returns>False if the name is unknown.</returns>
    public static bool Apply(PluginConfiguration config, string name)
    {
        (int? movies, int? shows, int perRun) values = name?.Trim().ToLowerInvariant() switch
        {
            Default => (null, null, 500),
            SmallNas => (1000, 200, 250),
            Sampler => (100, 25, 500),
            _ => (-1, -1, -1),
        };
        if (values.perRun < 0)
        {
            return false;
        }

        config.EnableMovies = true;
        config.EnableShows = true;
        config.Movies = new SelectionOptions { Limit = values.movies };
        config.Shows = new SelectionOptions { Limit = values.shows };
        config.MaxTitlesPerRun = values.perRun;
        return true;
    }
}
