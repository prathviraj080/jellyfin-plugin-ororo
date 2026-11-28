using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Ororo.Tests;

/// <summary>Enforces rule §2.7: Jellyfin types only in JellyfinApi/ and the standard entry points.</summary>
public partial class ArchitectureTests
{
    private static readonly string[] AllowedOutsideJellyfinApi =
    [
        "Plugin.cs",
        "PluginServiceRegistrator.cs",
        "Configuration/PluginConfiguration.cs",
        "Tasks/OroroSyncTask.cs",
        "Subtitles/OroroSubtitleProvider.cs",
    ];

    private static string RepoRoot => Path.GetDirectoryName(Path.GetDirectoryName(UrlSignerTests.FindRepoFile("src/Jellyfin.Plugin.Ororo/Plugin.cs")))!.Replace("/src", string.Empty, StringComparison.Ordinal);

    [Fact]
    public void Jellyfin_types_stay_behind_the_gateways()
    {
        var src = Path.Combine(RepoRoot, "src", "Jellyfin.Plugin.Ororo");
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(src, f).Replace('\\', '/'))
            .Where(rel => !rel.StartsWith("JellyfinApi/", StringComparison.Ordinal) && !AllowedOutsideJellyfinApi.Contains(rel))
            .Where(rel => JellyfinUsing().IsMatch(File.ReadAllText(Path.Combine(src, rel))))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Client_project_has_no_jellyfin_or_third_party_packages()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ororo.Client", "Ororo.Client.csproj"));
        Assert.DoesNotContain("PackageReference", csproj, StringComparison.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot, "src", "Ororo.Client"), "*.cs", SearchOption.AllDirectories))
        {
            Assert.DoesNotMatch(JellyfinUsing(), File.ReadAllText(file));
        }
    }

    [Fact]
    public void Plugin_ships_no_third_party_runtime_packages()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot, "src", "Jellyfin.Plugin.Ororo", "Jellyfin.Plugin.Ororo.csproj"));
        foreach (Match m in PackageRef().Matches(csproj))
        {
            // Jellyfin's own packages, or a library Jellyfin already ships (SkiaSharp), never bundled.
            Assert.True(m.Groups[1].Value.StartsWith("Jellyfin.", StringComparison.Ordinal) || m.Groups[1].Value == "SkiaSharp", m.Groups[1].Value);
        }

        Assert.Contains("<ExcludeAssets>runtime</ExcludeAssets>", csproj, StringComparison.Ordinal);
    }

    [Fact]
    public void Never_uses_original_source_files()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("\"original\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Original {", text, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"^\s*using\s+(MediaBrowser|Jellyfin\.(Data|Database|Extensions|Common|Controller|Model))\b", RegexOptions.Multiline)]
    private static partial Regex JellyfinUsing();

    [GeneratedRegex(@"PackageReference\s+Include=""([^""]+)""")]
    private static partial Regex PackageRef();
}
