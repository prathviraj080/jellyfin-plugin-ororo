using Jellyfin.Plugin.Ororo.Catalog;
using Jellyfin.Plugin.Ororo.JellyfinApi;
using Jellyfin.Plugin.Ororo.Playback;
using Jellyfin.Plugin.Ororo.Sync;
using Jellyfin.Plugin.Ororo.Subtitles;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Subtitles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ororo.Client;

namespace Jellyfin.Plugin.Ororo;

/// <summary>
/// Registers the plugin's services. Scheduled tasks and external ids are discovered by Jellyfin; subtitle providers
/// must be registered here (found in the 12.4 e2e test: they aren't discovered).
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient(OroroClientOptions.HttpClientName, c =>
        {
            // Per-request timeouts are applied by OroroClient.
            c.Timeout = Timeout.InfiniteTimeSpan;
        });

        serviceCollection.AddHttpClient(StreamProxy.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(15),
                AllowAutoRedirect = true,
                AutomaticDecompression = System.Net.DecompressionMethods.None,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            });

        serviceCollection.AddSingleton<IPluginContext, PluginContext>();
        serviceCollection.AddSingleton(sp => OroroClientOptions.FromEnvironment(sp.GetRequiredService<IPluginContext>().Version));
        serviceCollection.AddSingleton<ISyncStateStore>(sp =>
            new SyncStateStore(() => sp.GetRequiredService<IPluginContext>().DataFolderPath, sp.GetRequiredService<ILogger<SyncStateStore>>()));
        serviceCollection.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<OroroClientOptions>();
            var store = sp.GetRequiredService<ISyncStateStore>();
            // Read lazily: this may be built before the plugin instance (and its data folder) exists.
            var selector = new DomainSelector(options.BaseUrls, TimeProvider.System, () => store.Load().LastGoodDomain);
            selector.ActiveChanged += (_, host) =>
            {
                var state = store.Load();
                state.LastGoodDomain = host;
                store.Save(state);
            };
            return selector;
        });
        serviceCollection.AddSingleton(_ => new RequestThrottle(maxConcurrency: 2));
        serviceCollection.AddSingleton<IOroroClient>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            var context = sp.GetRequiredService<IPluginContext>();
            return new OroroClient(
                () => factory.CreateClient(OroroClientOptions.HttpClientName),
                context.Credentials,
                sp.GetRequiredService<OroroClientOptions>(),
                sp.GetRequiredService<DomainSelector>(),
                sp.GetRequiredService<RequestThrottle>(),
                sp.GetRequiredService<ILogger<OroroClient>>());
        });
        serviceCollection.AddSingleton(sp => new UrlSigner(() => sp.GetRequiredService<IPluginContext>().Configuration.SigningSecret));
        serviceCollection.AddSingleton(sp => new CatalogCache(sp.GetRequiredService<IOroroClient>()));
        serviceCollection.AddSingleton(sp => new PlaybackCache(sp.GetRequiredService<IOroroClient>()));
        serviceCollection.AddSingleton<StreamResolver>();
        serviceCollection.AddSingleton<StreamProxy>();
        serviceCollection.AddSingleton(_ => new PlayRateLimiter());
        serviceCollection.AddSingleton<IServerUrlProvider, ServerUrlProvider>();
        serviceCollection.AddSingleton<BadgeApplier>();
        serviceCollection.AddHostedService<BadgeStartupService>();
        serviceCollection.AddSingleton<ILibraryGateway, LibraryGateway>();
        serviceCollection.AddSingleton<ItemLookup>();
        serviceCollection.AddSingleton<IFavoritesSource>(sp => sp.GetRequiredService<ItemLookup>());
        serviceCollection.AddSingleton<IOwnedTitlesSource>(sp => sp.GetRequiredService<ItemLookup>());
        serviceCollection.AddSingleton<ISyncTrigger, SyncTrigger>();
        serviceCollection.AddSingleton(sp => new SyncEngine(
            sp.GetRequiredService<IOroroClient>(),
            sp.GetRequiredService<ISyncStateStore>(),
            sp.GetRequiredService<IPluginContext>(),
            sp.GetRequiredService<IServerUrlProvider>(),
            sp.GetRequiredService<UrlSigner>(),
            sp.GetRequiredService<ILibraryGateway>(),
            sp.GetRequiredService<IFavoritesSource>(),
            sp.GetRequiredService<CatalogCache>(),
            sp.GetRequiredService<ILogger<SyncEngine>>(),
            TimeProvider.System,
            sp.GetRequiredService<IOwnedTitlesSource>()));
        serviceCollection.AddSingleton<ISubtitleProvider, OroroSubtitleProvider>();

        // Subtitles at playback start (not during scans): a filter on /Items/{id}/PlaybackInfo.
        serviceCollection.Configure<MvcOptions>(o => o.Filters.Add<PlaybackSubtitleFilter>());
    }
}
