using Jellyfin.Plugin.Ororo.Configuration;

namespace Jellyfin.Plugin.Ororo.JellyfinApi;

/// <summary>
/// <see cref="IPluginContext"/> backed by the Jellyfin plugin instance. Every member is read lazily: Jellyfin builds
/// some services (e.g. subtitle providers) before the plugin instance exists.
/// </summary>
public sealed class PluginContext : IPluginContext
{
    private static Plugin P => Plugin.Instance ?? throw new InvalidOperationException("The Ororo plugin isn't loaded.");

    /// <inheritdoc />
    public PluginConfiguration Configuration => P.Configuration;

    /// <inheritdoc />
    public string DataFolderPath => P.DataFolderPath;

    /// <inheritdoc />
    public string DefaultRootPath => Path.Combine(P.JellyfinDataPath, "ororo");

    /// <inheritdoc />
    public string Version => typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <inheritdoc />
    public void SaveConfiguration(PluginConfiguration configuration) => P.Save(configuration);
}
