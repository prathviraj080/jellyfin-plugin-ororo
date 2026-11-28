using Jellyfin.Plugin.Ororo.Sync;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.Ororo.Tasks;

/// <summary>Scheduled task: sync the Ororo catalogue into the managed library. Default: daily at 03:00.</summary>
public sealed class OroroSyncTask : IScheduledTask
{
    private readonly SyncEngine _engine;

    /// <summary>Initializes a new instance of the <see cref="OroroSyncTask"/> class.</summary>
    /// <param name="engine">The sync engine.</param>
    public OroroSyncTask(SyncEngine engine)
    {
        _engine = engine;
    }

    /// <inheritdoc />
    public string Name => "Sync Ororo.tv catalogue";

    /// <inheritdoc />
    public string Key => "OroroSync";

    /// <inheritdoc />
    public string Description => "Adds, updates and removes Ororo.tv movies and shows in the Ororo libraries, following the plugin settings.";

    /// <inheritdoc />
    public string Category => "Ororo.tv";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _engine.RunAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(3).Ticks,
        },
    ];
}
