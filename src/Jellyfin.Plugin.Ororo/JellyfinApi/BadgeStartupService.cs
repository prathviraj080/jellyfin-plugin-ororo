using MediaBrowser.Controller;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// After Jellyfin has started, runs one badge pass, so an upgraded badge format (or a label set while the server was
/// down) applies without waiting for the next sync. Cheap when everything is current.
/// </summary>
public sealed class BadgeStartupService : IHostedService
{
    private readonly IServerApplicationHost _host;
    private readonly ILibraryGateway _libraries;
    private readonly IPluginContext _context;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Initializes a new instance of the <see cref="BadgeStartupService"/> class.</summary>
    /// <param name="host">Server host.</param>
    /// <param name="libraries">Library gateway.</param>
    /// <param name="context">Plugin context.</param>
    /// <param name="logger">Logger.</param>
    public BadgeStartupService(IServerApplicationHost host, ILibraryGateway libraries, IPluginContext context, ILogger<BadgeStartupService> logger)
    {
        _host = host;
        _libraries = libraries;
        _context = context;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = Task.Run(RunAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken) => await _stop.CancelAsync().ConfigureAwait(false);

    private async Task RunAsync()
    {
        try
        {
            while (!_host.CoreStartupHasCompleted)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), _stop.Token).ConfigureAwait(false);
            }

            // Let Jellyfin's own startup work settle first.
            await Task.Delay(TimeSpan.FromSeconds(60), _stop.Token).ConfigureAwait(false);
            await _libraries.ApplyBadgesAsync(_context.EffectiveRootPath(), _stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Ororo: badge pass at startup failed: {Error}", ex.Message);
        }
    }
}
