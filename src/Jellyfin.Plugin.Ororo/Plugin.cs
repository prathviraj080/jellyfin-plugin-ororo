using System.Globalization;
using Jellyfin.Plugin.Ororo.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.Ororo;

/// <summary>The Ororo.tv (unofficial) plugin.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>The permanent plugin id. Never change it.</summary>
    public const string PluginGuid = "e60dfb0e-aca0-441c-a662-c202436bfd22";

    /// <summary>The display name.</summary>
    public const string PluginName = "Ororo.tv (unofficial)";

    private readonly IApplicationPaths _paths;

    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    /// <param name="applicationPaths">Application paths.</param>
    /// <param name="xmlSerializer">XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        _paths = applicationPaths;
        Instance = this;
        MigrateConfiguration();
    }

    /// <summary>Gets the running instance.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => PluginName;

    /// <inheritdoc />
    public override Guid Id => Guid.Parse(PluginGuid);

    /// <inheritdoc />
    public override string Description =>
        "Unofficial. Adds Ororo.tv movies and shows as Jellyfin libraries, streamed on demand with your own paid Ororo subscription. No telemetry.";

    /// <summary>Gets the Jellyfin data path.</summary>
    public string JellyfinDataPath => _paths.DataPath;

    /// <summary>Gets the plugin version as a short string.</summary>
    public string VersionString => Version.ToString(3);

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        var ns = GetType().Namespace;
        return
        [
            new PluginPageInfo
            {
                Name = "Ororo",
                DisplayName = "Ororo.tv",
                EmbeddedResourcePath = ns + ".Configuration.configPage.html",
            },
            new PluginPageInfo
            {
                Name = "ororo.js",
                EmbeddedResourcePath = ns + ".Configuration.configPage.js",
            },
        ];
    }

    /// <summary>Saves the configuration (public wrapper).</summary>
    /// <param name="configuration">The configuration.</param>
    public void Save(PluginConfiguration configuration) => UpdateConfiguration(configuration);

    private void MigrateConfiguration()
    {
        var config = Configuration;
        var before = config.SchemaVersion;
        if (!ConfigMigrator.Migrate(config))
        {
            return;
        }

        // Keep a copy of the old file when the schema actually changed.
        if (before != config.SchemaVersion && File.Exists(ConfigurationFilePath))
        {
            File.Copy(ConfigurationFilePath, ConfigurationFilePath + ".bak-v" + before.ToString(CultureInfo.InvariantCulture), overwrite: true);
        }

        SaveConfiguration(config);
    }
}
