using Jellyfin.Plugin.Ororo.Tasks;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>Queues <see cref="OroroSyncTask"/> through Jellyfin's task manager.</summary>
public sealed class SyncTrigger : ISyncTrigger
{
    private readonly ITaskManager _taskManager;

    /// <summary>Initializes a new instance of the <see cref="SyncTrigger"/> class.</summary>
    /// <param name="taskManager">The task manager.</param>
    public SyncTrigger(ITaskManager taskManager)
    {
        _taskManager = taskManager;
    }

    /// <inheritdoc />
    public void QueueSync() => _taskManager.QueueIfNotRunning<OroroSyncTask>();
}
