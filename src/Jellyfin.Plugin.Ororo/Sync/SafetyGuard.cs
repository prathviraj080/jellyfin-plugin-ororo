using System.Globalization;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Facts about a run that decide whether removals may happen.</summary>
public sealed class GuardInput
{
    /// <summary>Gets or sets this run's catalogue counts (null for kinds not fetched).</summary>
    public CatalogCounts Current { get; init; } = new();

    /// <summary>Gets or sets the counts from the last good run.</summary>
    public CatalogCounts? Previous { get; init; }

    /// <summary>Gets or sets a value indicating whether fetching or parsing the catalogue produced errors.</summary>
    public bool CatalogErrors { get; init; }

    /// <summary>Gets or sets a value indicating whether the run was cancelled.</summary>
    public bool Cancelled { get; init; }

    /// <summary>Gets or sets the number of titles the run wants to remove.</summary>
    public int PlannedRemovals { get; init; }

    /// <summary>Gets or sets the number of titles currently managed.</summary>
    public int ManagedTitles { get; init; }

    /// <summary>Gets or sets the drop threshold in percent.</summary>
    public int ThresholdPercent { get; init; } = 10;
}

/// <summary>The guard's decision.</summary>
/// <param name="Allowed">Whether removals may go ahead.</param>
/// <param name="Reason">Why not, when blocked.</param>
public sealed record GuardDecision(bool Allowed, string? Reason)
{
    /// <summary>Gets an "allowed" decision.</summary>
    public static GuardDecision Allow { get; } = new(true, null);
}

/// <summary>
/// §7.4.5: blocks removals when something looks wrong, and makes sure only our own files under a marked root
/// are ever deleted.
/// </summary>
public static class SafetyGuard
{
    /// <summary>The marker file that identifies a managed root.</summary>
    public const string MarkerFileName = ".ororo-managed";

    /// <summary>Extensions the plugin may delete.</summary>
    public static IReadOnlyCollection<string> DeletableExtensions { get; } = [".strm", ".nfo", ".tmp"];

    /// <summary>Decides whether this run's removals may go ahead.</summary>
    /// <param name="input">The facts.</param>
    /// <returns>The decision.</returns>
    public static GuardDecision Evaluate(GuardInput input)
    {
        if (input.Cancelled)
        {
            return new GuardDecision(false, "the run was cancelled");
        }

        if (input.CatalogErrors)
        {
            return new GuardDecision(false, "the catalogue fetch had errors");
        }

        var threshold = Math.Clamp(input.ThresholdPercent, 0, 100);
        foreach (var (kind, now, before) in new[]
                 {
                     ("movie", input.Current.Movies, input.Previous?.Movies),
                     ("show", input.Current.Shows, input.Previous?.Shows),
                 })
        {
            if (now is { } n && before is { } b && b > 0)
            {
                var dropPercent = (b - n) * 100.0 / b;
                if (dropPercent > threshold)
                {
                    return new GuardDecision(
                        false,
                        string.Create(CultureInfo.InvariantCulture, $"the Ororo {kind} catalogue shrank by {dropPercent:0.#}% ({b} → {n}), more than the {threshold}% threshold"));
                }
            }
        }

        var maxRemovals = Math.Max(50, (int)Math.Ceiling(input.ManagedTitles * 0.10));
        if (input.PlannedRemovals > maxRemovals)
        {
            return new GuardDecision(
                false,
                string.Create(CultureInfo.InvariantCulture, $"{input.PlannedRemovals} titles would be removed, more than the limit of {maxRemovals}"));
        }

        return GuardDecision.Allow;
    }

    /// <summary>Whether <paramref name="root"/> carries the marker file.</summary>
    /// <param name="root">The root folder.</param>
    /// <returns>True if marked.</returns>
    public static bool IsManagedRoot(string root) =>
        !string.IsNullOrWhiteSpace(root) && File.Exists(Path.Combine(root, MarkerFileName));

    /// <summary>Whether <paramref name="path"/> resolves strictly inside <paramref name="root"/>.</summary>
    /// <param name="root">The root.</param>
    /// <param name="path">The path.</param>
    /// <returns>True if inside.</returns>
    public static bool IsUnder(string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        return full.StartsWith(fullRoot, StringComparison.Ordinal) && full.Length > fullRoot.Length;
    }

    /// <summary>Whether a file may be deleted: inside a marked root, one of our extensions, not a link.</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="file">The file.</param>
    /// <returns>True if deletion is allowed.</returns>
    public static bool CanDeleteFile(string root, string file)
    {
        if (!IsManagedRoot(root) || !IsUnder(root, file))
        {
            return false;
        }

        if (string.Equals(Path.GetFileName(file), MarkerFileName, StringComparison.Ordinal))
        {
            return false;
        }

        var ext = Path.GetExtension(file);
        if (!DeletableExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var info = new FileInfo(file);
        return !info.Exists || info.LinkTarget is null;
    }

    /// <summary>Whether a directory may be removed: inside a marked root, empty, and not a link.</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="directory">The directory.</param>
    /// <returns>True if removal is allowed.</returns>
    public static bool CanRemoveDirectory(string root, string directory)
    {
        if (!IsManagedRoot(root) || !IsUnder(root, directory))
        {
            return false;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var top = new[] { Naming.MoviesFolder, Naming.ShowsFolder }
            .Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, f))));
        if (top.Contains(full, StringComparer.Ordinal))
        {
            return false;
        }

        var info = new DirectoryInfo(full);
        return info.Exists && info.LinkTarget is null && !info.EnumerateFileSystemInfos().Any();
    }
}
