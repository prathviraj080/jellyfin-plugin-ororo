using System.Security.Cryptography;

namespace Jellyfin.Plugin.Ororo.Configuration;

/// <summary>
/// Upgrades older configurations, fills in missing values and generates the signing secret.
/// </summary>
public static class ConfigMigrator
{
    /// <summary>Migrates <paramref name="config"/> in place.</summary>
    /// <param name="config">The configuration.</param>
    /// <returns>True if anything changed and the config should be saved.</returns>
    public static bool Migrate(PluginConfiguration config)
    {
        var changed = false;

        if (config.SchemaVersion < 1)
        {
            // Version 0 = a config written before schema versioning (never released). Defaults apply.
            config.SchemaVersion = 1;
            changed = true;
        }

        // Future: if (config.SchemaVersion < 2) { ...; config.SchemaVersion = 2; changed = true; }

        changed |= Normalize(config);

        if (!IsValidSecret(config.SigningSecret))
        {
            config.SigningSecret = NewSecret();
            changed = true;
        }

        return changed;
    }

    /// <summary>Creates a new random signing secret.</summary>
    /// <returns>Base64 of 32 random bytes.</returns>
    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Checks that a secret decodes to at least 32 bytes.</summary>
    /// <param name="secret">The secret.</param>
    /// <returns>True if valid.</returns>
    public static bool IsValidSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        var buffer = new byte[64];
        return Convert.TryFromBase64String(secret, buffer, out var written) && written >= 32;
    }

    private static bool Normalize(PluginConfiguration c)
    {
        var changed = false;
        if (c.Movies is null)
        {
            c.Movies = new SelectionOptions();
            changed = true;
        }

        if (c.Shows is null)
        {
            c.Shows = new SelectionOptions();
            changed = true;
        }

        foreach (var s in new[] { c.Movies, c.Shows })
        {
            if (s.Filters is null)
            {
                s.Filters = new CatalogFilters();
                changed = true;
            }

            s.Filters.IncludeGenres ??= [];
            s.Filters.ExcludeGenres ??= [];
            s.Filters.Countries ??= [];
            if (s.Limit is < 0)
            {
                s.Limit = null;
                changed = true;
            }
        }

        if (c.AlwaysInclude is null)
        {
            c.AlwaysInclude = [];
            changed = true;
        }

        if (c.AlwaysExclude is null)
        {
            c.AlwaysExclude = [];
            changed = true;
        }

        c.Username ??= string.Empty;
        c.Password ??= string.Empty;
        c.RootPath ??= string.Empty;
        c.CustomBaseUrl ??= string.Empty;
        c.DetectedBaseUrl ??= string.Empty;
        c.PosterBadgeText ??= string.Empty;

        if (c.MaxTitlesPerRun < 0)
        {
            c.MaxTitlesPerRun = 0;
            changed = true;
        }

        if (c.DeleteThresholdPercent is < 0 or > 100)
        {
            c.DeleteThresholdPercent = 10;
            changed = true;
        }

        if (c.RemovalGraceDays < 0)
        {
            c.RemovalGraceDays = 7;
            changed = true;
        }

        return changed;
    }
}
