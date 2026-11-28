using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Loads and atomically saves <see cref="SyncState"/>.</summary>
public interface ISyncStateStore
{
    /// <summary>Loads the state (a new one if missing or unreadable).</summary>
    /// <returns>The state.</returns>
    SyncState Load();

    /// <summary>Saves the state atomically.</summary>
    /// <param name="state">The state.</param>
    void Save(SyncState state);
}

/// <summary>File-backed state store.</summary>
public sealed class SyncStateStore : ISyncStateStore
{
    /// <summary>The state file name.</summary>
    public const string FileName = "SyncState.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Lazy<string> _path;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();

    /// <summary>Initializes a new instance of the <see cref="SyncStateStore"/> class.</summary>
    /// <param name="directory">The plugin data directory.</param>
    /// <param name="logger">Logger.</param>
    public SyncStateStore(string directory, ILogger<SyncStateStore> logger)
        : this(() => directory, logger)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SyncStateStore"/> class with a lazily resolved directory.</summary>
    /// <param name="directory">Returns the plugin data directory (called on first use).</param>
    /// <param name="logger">Logger.</param>
    public SyncStateStore(Func<string> directory, ILogger<SyncStateStore> logger)
    {
        _path = new Lazy<string>(() => System.IO.Path.Combine(directory(), FileName));
        _logger = logger;
    }

    /// <summary>Gets the state file path.</summary>
    public string FilePath => _path.Value;

    /// <inheritdoc />
    public SyncState Load()
    {
        lock (_lock)
        {
            if (!File.Exists(FilePath))
            {
                return new SyncState();
            }

            try
            {
                var bytes = File.ReadAllBytes(FilePath);
                var state = JsonSerializer.Deserialize<SyncState>(bytes, Json) ?? new SyncState();
                state.Movies ??= [];
                state.Shows ??= [];
                state.History ??= [];
                state.Genres ??= [];
                state.Countries ??= [];
                foreach (var show in state.Shows.Values)
                {
                    show.Episodes ??= [];
                }

                if (state.SchemaVersion < SyncState.CurrentSchemaVersion)
                {
                    File.Copy(FilePath, FilePath + ".bak", overwrite: true);
                    // Future migrations go here; version 0 needs no changes.
                    state.SchemaVersion = SyncState.CurrentSchemaVersion;
                    Save(state);
                }

                return state;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Keep the unreadable file for inspection and start over. Starting over never deletes
                // anything: removals only consider titles that are in the state.
                var aside = FilePath + ".corrupt";
                _logger.LogWarning("Ororo sync state was unreadable ({Error}); moved it to {Path} and starting fresh.", ex.Message, aside);
                try
                {
                    File.Move(FilePath, aside, overwrite: true);
                }
                catch (IOException)
                {
                }

                return new SyncState();
            }
        }
    }

    /// <inheritdoc />
    public void Save(SyncState state)
    {
        lock (_lock)
        {
            var dir = System.IO.Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(state, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }
}
