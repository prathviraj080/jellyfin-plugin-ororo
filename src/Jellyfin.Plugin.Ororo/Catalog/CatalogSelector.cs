using Jellyfin.Plugin.Ororo.Configuration;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Catalog;

/// <summary>Input to <see cref="CatalogSelector.Select"/> for one kind.</summary>
public sealed class SelectionInput
{
    /// <summary>Gets or sets the full catalogue for this kind.</summary>
    public required IReadOnlyList<CatalogItem> Catalog { get; init; }

    /// <summary>Gets or sets sort, limit and filters.</summary>
    public required SelectionOptions Options { get; init; }

    /// <summary>Gets or sets ids that are always included.</summary>
    public IReadOnlySet<int> AlwaysInclude { get; init; } = new HashSet<int>();

    /// <summary>Gets or sets ids that are never included.</summary>
    public IReadOnlySet<int> AlwaysExclude { get; init; } = new HashSet<int>();

    /// <summary>Gets or sets ids that stay selected if already synced (e.g. Jellyfin favourites).</summary>
    public IReadOnlySet<int> KeepIfSynced { get; init; } = new HashSet<int>();

    /// <summary>Gets or sets titles to leave out because the user already owns them (overrides still win).</summary>
    public OwnedTitles Owned { get; init; } = OwnedTitles.None;

    /// <summary>Gets or sets already-synced ids and when each first fell out of the selection.</summary>
    public IReadOnlyDictionary<int, DateTime?> Synced { get; init; } = new Dictionary<int, DateTime?>();

    /// <summary>Gets or sets the current time.</summary>
    public DateTime NowUtc { get; init; } = DateTime.UtcNow;

    /// <summary>Gets or sets the removal grace period in days.</summary>
    public int GraceDays { get; init; } = 7;
}

/// <summary>Output of <see cref="CatalogSelector.Select"/>.</summary>
public sealed class SelectionResult
{
    /// <summary>Gets the titles to write or update, in priority order (newest first).</summary>
    public List<CatalogItem> Desired { get; } = [];

    /// <summary>Gets synced ids that are no longer selected but still inside their grace period.</summary>
    public List<int> Retained { get; } = [];

    /// <summary>Gets synced ids to remove (past grace, gone from Ororo, or excluded).</summary>
    public List<int> Remove { get; } = [];

    /// <summary>Gets the new firstUnselectedUtc for every synced id that stays (null = selected).</summary>
    public Dictionary<int, DateTime?> FirstUnselected { get; } = [];

    /// <summary>Gets or sets the number of catalogue titles left out because they're already owned.</summary>
    public int OwnedCount { get; set; }

    /// <summary>Gets or sets the number of catalogue titles that pass the filters.</summary>
    public int MatchingCount { get; set; }

    /// <summary>Gets or sets the number selected by steps 1–5 (before hysteresis).</summary>
    public int SelectedCount { get; set; }
}

/// <summary>Implements §7.3: filter, sort, limit, overrides and stable membership.</summary>
public static class CatalogSelector
{
    /// <summary>Hysteresis factor: a synced title stays while its rank is within Limit × this.</summary>
    public const double KeepFactor = 1.1;

    /// <summary>Steps 1–5 only: the titles the settings select right now, in sort order.</summary>
    /// <param name="input">Input (Synced and grace are ignored).</param>
    /// <param name="matching">Number of titles passing the filters.</param>
    /// <returns>The selected titles.</returns>
    public static List<CatalogItem> Preview(SelectionInput input, out int matching)
    {
        var ranked = Rank(input);
        matching = ranked.Count;
        var limit = input.Options.Limit;
        var selected = limit is { } l ? ranked.Take(l).ToList() : ranked;
        ApplyOverrides(input, selected);
        return selected;
    }

    /// <summary>Runs the full selection.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The result.</returns>
    public static SelectionResult Select(SelectionInput input)
    {
        var result = new SelectionResult();
        var ranked = Rank(input);
        result.MatchingCount = ranked.Count;
        result.OwnedCount = input.Owned.Count == 0 ? 0 : input.Catalog.Count(input.Owned.Contains);

        var limit = input.Options.Limit;
        var keepRank = limit is { } l ? (int)Math.Ceiling(l * KeepFactor) : int.MaxValue;

        var selected = new List<CatalogItem>();
        var selectedIds = new HashSet<int>();
        for (var i = 0; i < ranked.Count; i++)
        {
            var item = ranked[i];
            var rank = i + 1;
            var inLimit = limit is null || rank <= limit;
            var keptByHysteresis = !inLimit && rank <= keepRank && input.Synced.ContainsKey(item.Id);
            if (inLimit || keptByHysteresis)
            {
                selected.Add(item);
                selectedIds.Add(item.Id);
            }

            if (inLimit)
            {
                result.SelectedCount++;
            }
        }

        var byId = input.Catalog.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());

        // Step 5: overrides. Includes ignore filters and the limit; excludes always win.
        foreach (var id in input.AlwaysInclude.Concat(input.KeepIfSynced.Where(input.Synced.ContainsKey)))
        {
            if (!selectedIds.Contains(id) && byId.TryGetValue(id, out var item))
            {
                selected.Add(item);
                selectedIds.Add(id);
            }
        }

        selected.RemoveAll(i => input.AlwaysExclude.Contains(i.Id));
        selectedIds.ExceptWith(input.AlwaysExclude);

        result.Desired.AddRange(CatalogQuery.Sort(selected, SortOrder.Newest, descending: true));

        // Step 6: synced titles that are no longer selected leave only after the grace period.
        foreach (var (id, firstUnselected) in input.Synced)
        {
            if (selectedIds.Contains(id))
            {
                result.FirstUnselected[id] = null;
                continue;
            }

            if (input.AlwaysExclude.Contains(id))
            {
                result.Remove.Add(id);
                continue;
            }

            var since = firstUnselected ?? input.NowUtc;
            if (input.NowUtc - since >= TimeSpan.FromDays(Math.Max(0, input.GraceDays)))
            {
                result.Remove.Add(id);
            }
            else
            {
                result.Retained.Add(id);
                result.FirstUnselected[id] = since;
            }
        }

        result.Remove.Sort();
        result.Retained.Sort();
        return result;
    }

    private static List<CatalogItem> Rank(SelectionInput input)
    {
        var options = input.Options;
        var filtered = input.Catalog.Where(c => CatalogQuery.Matches(c, options.Filters) && !input.Owned.Contains(c));
        return CatalogQuery.Sort(filtered, options.Sort, options.SortDescending);
    }

    private static void ApplyOverrides(SelectionInput input, List<CatalogItem> selected)
    {
        var ids = selected.Select(s => s.Id).ToHashSet();
        foreach (var item in input.Catalog)
        {
            if (input.AlwaysInclude.Contains(item.Id) && ids.Add(item.Id))
            {
                selected.Add(item);
            }
        }

        selected.RemoveAll(i => input.AlwaysExclude.Contains(i.Id));
    }
}
