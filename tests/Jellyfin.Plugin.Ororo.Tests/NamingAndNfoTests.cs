using System.Text;
using Jellyfin.Plugin.Ororo.Sync;
using Ororo.Client.Models;

namespace Jellyfin.Plugin.Ororo.Tests;

public class NamingTests
{
    [Theory]
    [InlineData("Mission: Impossible", "Mission - Impossible")]
    [InlineData("AC/DC \\ Live | Tour", "AC-DC - Live - Tour")]
    [InlineData("What If?", "What If")]
    [InlineData("<Tag> \"Quote\" *star*", "Tag Quote star")]
    [InlineData("  spaces   everywhere  ", "spaces everywhere")]
    [InlineData("Trailing dots...", "Trailing dots")]
    [InlineData("tab\tand\nnewline", "tab and newline")]
    [InlineData("", "")]
    public void Clean(string input, string expected) => Assert.Equal(expected, Naming.Clean(input));

    [Fact]
    public void Clean_limits_utf8_bytes_without_splitting_characters()
    {
        var s = Naming.Clean(new string('é', 100)); // 2 bytes each
        Assert.True(Encoding.UTF8.GetByteCount(s) <= 120);
        Assert.Equal(60, s.Length);
        var emoji = Naming.Clean(string.Concat(Enumerable.Repeat("😀", 40))); // 4 bytes each
        Assert.Equal(30, emoji.EnumerateRunes().Count());
    }

    [Fact]
    public void Movie_names()
    {
        var m = new Movie { Id = 7578, Name = "The Example: Movie", Year = "2023", ImdbId = "6718170" };
        Assert.Equal("The Example - Movie (2023) [imdbid-tt6718170]", Naming.MovieFolder(m));
        Assert.Equal("The Example - Movie (2023)", Naming.MovieFileBase(m));
        Assert.Equal("Untitled", Naming.MovieFolder(new Movie { Id = 1, Name = "Untitled" }));
        Assert.Equal("Ororo 5", Naming.MovieFolder(new Movie { Id = 5, Name = "???" }));
        var longName = new Movie { Id = 2, Name = new string('x', 300), Year = "2020", ImdbId = "1" };
        var folder = Naming.MovieFolder(longName);
        Assert.True(Encoding.UTF8.GetByteCount(folder) <= 120);
        Assert.EndsWith(" (2020) [imdbid-tt0000001]", folder, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_folder_hints()
    {
        Assert.Equal("S (2019) [tmdbid-80443]", Naming.ShowFolder(new Show { Name = "S", Year = "2019", TmdbId = "80443", ImdbId = "1" }));
        Assert.Equal("S [imdbid-tt0000001]", Naming.ShowFolder(new Show { Name = "S", ImdbId = "1" }));
        Assert.Equal("S", Naming.ShowFolder(new Show { Name = "S", TmdbId = "" }));
    }

    [Fact]
    public void Collisions_get_a_deterministic_suffix_by_id()
    {
        var names = Naming.AllocateNames([(30, "Same (2020)"), (10, "Same (2020)"), (20, "Other")], new Dictionary<int, string>());
        Assert.Equal("Same (2020)", names[10]);
        Assert.Equal("Same (2020) [ororo-30]", names[30]);
        Assert.Equal("Other", names[20]);
    }

    [Fact]
    public void Existing_paths_are_stable()
    {
        // Title 30 was written first and owns the plain name; a lower id appearing later must not take it.
        var existing = new Dictionary<int, string> { [30] = "Same (2020)" };
        var names = Naming.AllocateNames([(10, "Same (2020)"), (30, "Same (2020)")], existing);
        Assert.Equal("Same (2020)", names[30]);
        Assert.Equal("Same (2020) [ororo-10]", names[10]);
    }

    [Fact]
    public void A_folder_on_disk_is_never_handed_to_another_title_in_the_same_run()
    {
        // Title 1 was renamed (its stored folder no longer matches); title 2 now wants that old name.
        var existing = new Dictionary<int, string> { [1] = "Old Name" };
        var names = Naming.AllocateNames([(1, "New Name"), (2, "Old Name")], existing);
        Assert.Equal("New Name", names[1]);
        Assert.Equal("Old Name [ororo-2]", names[2]);
    }

    [Fact]
    public void Episode_slots()
    {
        var eps = new List<Episode>
        {
            new() { Id = 1, Season = 1, Number = "1", Name = "Pilot" },
            new() { Id = 2, Season = 1, Number = "3-4", Name = "Double" },
            new() { Id = 3, Season = 1, Number = "Bonus", Name = "Extra", Airdate = "2020-02-01" },
            new() { Id = 4, Season = 1, Number = "Recap", Airdate = "2020-01-01" },
            new() { Id = 5, Season = 0, Number = "2", Name = "Xmas" },
            new() { Id = 6, Season = null, Number = "7" },
        };
        var slots = Naming.AssignSlots(eps).ToDictionary(s => s.Episode.Id, s => s.Slot);
        Assert.Equal(new EpisodeSlot(1, 1, null, "Pilot"), slots[1]);
        Assert.Equal(new EpisodeSlot(1, 3, 4, "Double"), slots[2]);
        Assert.Equal(new EpisodeSlot(0, 3, null, "Recap"), slots[4]); // specials numbered after real special 2, by airdate
        Assert.Equal(new EpisodeSlot(0, 4, null, "Bonus - Extra"), slots[3]);
        Assert.Equal(new EpisodeSlot(0, 2, null, "Xmas"), slots[5]);
        Assert.Equal(new EpisodeSlot(1, 7, null, "Episode 7"), slots[6]);

        Assert.Equal("Show S01E03-E04", Naming.EpisodeFileBase("Show", slots[2]));
        Assert.Equal("Show: The S01E01", Naming.EpisodeFileBase("Show: The", slots[1]).Replace(" - ", ": ", StringComparison.Ordinal));
        Assert.Equal("Season 01", Naming.SeasonFolder(1));
        Assert.Equal("Specials", Naming.SeasonFolder(0));
    }
}

public class NfoWriterTests
{
    private static string Golden(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", name)).ReplaceLineEndings("\n");

    private static string Text(byte[] b) => Encoding.UTF8.GetString(b);

    [Fact]
    public void Movie_golden()
    {
        var f = FakeOroro.FromFixtures();
        var movie = f.Movies.Single(m => m.Id == 7578);
        Assert.Equal(Golden("movie.nfo"), Text(NfoWriter.Movie(movie, artwork: true)));
    }

    [Fact]
    public void Movie_without_artwork_or_imdb()
    {
        var text = Text(NfoWriter.Movie(new Movie { Id = 100, Name = "Odd & <odd>" }, artwork: false));
        Assert.Contains("<title>Odd &amp; &lt;odd&gt;</title>", text, StringComparison.Ordinal);
        Assert.Contains("<uniqueid type=\"ororo\" default=\"true\">movie-100</uniqueid>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("imdb", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<thumb", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_golden()
    {
        var f = FakeOroro.FromFixtures();
        Assert.Equal(Golden("tvshow.nfo"), Text(NfoWriter.Show(f.Details[1713], artwork: true)));
    }

    [Fact]
    public void Episode_golden()
    {
        var ep = new Episode { Id = 51818, Name = "Double Bill", Plot = "Two in one.", Season = 1, Number = "3-4", Airdate = "2019-07-15" };
        var slot = Naming.AssignSlots([ep])[0].Slot;
        Assert.Equal(Golden("episode.nfo"), Text(NfoWriter.Episode(ep, slot, "The Loudest Example")));
    }

    [Fact]
    public void Mark_adds_studio_and_tag()
    {
        var text = Text(NfoWriter.Movie(new Movie { Id = 1, Name = "X" }, artwork: false, mark: true));
        Assert.Contains("<studio>Ororo.tv</studio>", text, StringComparison.Ordinal);
        Assert.Contains("<tag>Ororo.tv</tag>", text, StringComparison.Ordinal);
        Assert.Contains("<tag>Ororo.tv</tag>", Text(NfoWriter.Show(new Show { Id = 1, Name = "S" }, artwork: false, mark: true)), StringComparison.Ordinal);
        Assert.DoesNotContain("<genre>Ororo", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_characters_are_stripped()
    {
        var text = Text(NfoWriter.Movie(new Movie { Id = 1, Name = "Bad\u0001Name\u0000", Desc = "ok\u000B" }, artwork: false));
        Assert.Contains("<title>BadName</title>", text, StringComparison.Ordinal);
    }
}
