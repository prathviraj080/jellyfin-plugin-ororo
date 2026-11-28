using Jellyfin.Plugin.Ororo.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Ororo.Tests;

public sealed class LibraryWriterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ororo-writer-").FullName;

    private string Root => Path.Combine(_dir, "root");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private LibraryWriter Writer()
    {
        var w = new LibraryWriter(Root, NullLogger.Instance);
        w.EnsureRoot();
        return w;
    }

    [Fact]
    public void Creates_root_with_marker_and_folders()
    {
        Writer();
        Assert.True(File.Exists(Path.Combine(Root, ".ororo-managed")));
        Assert.True(Directory.Exists(Path.Combine(Root, "Movies")));
        Assert.True(Directory.Exists(Path.Combine(Root, "Shows")));
    }

    [Fact]
    public void Refuses_to_adopt_a_foreign_folder()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "family-photo.jpg"), "x");
        var w = new LibraryWriter(Root, NullLogger.Instance);
        Assert.Throws<InvalidOperationException>(w.EnsureRoot);
        Assert.False(File.Exists(Path.Combine(Root, ".ororo-managed")));
    }

    [Fact]
    public void Writes_are_idempotent_and_keep_mtime()
    {
        var w = Writer();
        Assert.Equal(WriteOutcome.Written, w.Write("Movies/A/a.strm", "http://x"u8.ToArray()));
        var file = Path.Combine(Root, "Movies/A/a.strm");
        var before = File.GetLastWriteTimeUtc(file);
        Thread.Sleep(20);
        Assert.Equal(WriteOutcome.Unchanged, w.Write("Movies/A/a.strm", "http://x"u8.ToArray()));
        Assert.Equal(before, File.GetLastWriteTimeUtc(file));
        Assert.Equal(1, w.FilesWritten);
        Assert.Equal(WriteOutcome.Written, w.Write("Movies/A/a.strm", "http://y"u8.ToArray()));
        Assert.Equal("http://y", File.ReadAllText(file));
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void Refuses_paths_outside_the_root_and_foreign_extensions()
    {
        var w = Writer();
        Assert.Throws<InvalidOperationException>(() => w.Write("../escape.strm", [1]));
        Assert.Throws<InvalidOperationException>(() => w.Write("Movies/A/evil.sh", [1]));
        Assert.Throws<InvalidOperationException>(() => w.Resolve(Path.Combine(_dir, "elsewhere", "x.nfo")));
    }

    [Fact]
    public void Deletes_only_its_own_files()
    {
        var w = Writer();
        w.Write("Movies/A/a.strm", [1]);
        w.Write("Movies/A/a.nfo", [1]);
        File.WriteAllText(Path.Combine(Root, "Movies/A/poster.jpg"), "user's file");
        Directory.CreateDirectory(Path.Combine(Root, "Movies/A/extras"));
        File.WriteAllText(Path.Combine(Root, "Movies/A/extras/a.tmp"), "leftover");

        var deleted = w.DeleteFolder("Movies/A");
        Assert.Equal(3, deleted); // .strm, .nfo, .tmp
        Assert.True(File.Exists(Path.Combine(Root, "Movies/A/poster.jpg")));
        Assert.False(Directory.Exists(Path.Combine(Root, "Movies/A/extras"))); // emptied, removed
        Assert.True(Directory.Exists(Path.Combine(Root, "Movies"))); // top folders stay

        File.Delete(Path.Combine(Root, "Movies/A/poster.jpg"));
        w.Write("Movies/A/a.strm", [1]);
        w.DeleteFolder("Movies/A");
        Assert.False(Directory.Exists(Path.Combine(Root, "Movies/A")));
        Assert.True(Directory.Exists(Path.Combine(Root, "Movies")));
    }

    [Fact]
    public void Deletes_nothing_without_the_marker()
    {
        var w = Writer();
        w.Write("Movies/A/a.strm", [1]);
        File.Delete(Path.Combine(Root, ".ororo-managed"));
        Assert.Equal(0, w.DeleteFolder("Movies/A"));
        Assert.False(w.DeleteFile("Movies/A/a.strm"));
        Assert.True(File.Exists(Path.Combine(Root, "Movies/A/a.strm")));
    }

    [Fact]
    public void Does_not_follow_symlinks_out_of_the_root()
    {
        var w = Writer();
        var outside = Path.Combine(_dir, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.nfo"), "precious");
        Directory.CreateDirectory(Path.Combine(Root, "Movies/L"));
        Directory.CreateSymbolicLink(Path.Combine(Root, "Movies/L/link"), outside);
        w.DeleteFolder("Movies/L");
        Assert.True(File.Exists(Path.Combine(outside, "keep.nfo")));
    }

    [Fact]
    public void Hash_is_stable_and_order_sensitive()
    {
        Assert.Equal(LibraryWriter.Hash([1, 2], [3]), LibraryWriter.Hash([1, 2], [3]));
        Assert.NotEqual(LibraryWriter.Hash([1, 2], [3]), LibraryWriter.Hash([1], [2, 3]));
        Assert.Equal(64, LibraryWriter.Hash([1]).Length);
    }
}

public class SafetyGuardTests
{
    private static GuardInput Ok() => new()
    {
        Current = new CatalogCounts { Movies = 1000, Shows = 500 },
        Previous = new CatalogCounts { Movies = 1000, Shows = 500 },
        PlannedRemovals = 5,
        ManagedTitles = 100,
        ThresholdPercent = 10,
    };

    [Fact]
    public void Allows_a_normal_run() => Assert.True(SafetyGuard.Evaluate(Ok()).Allowed);

    [Fact]
    public void Blocks_a_catalogue_drop_beyond_the_threshold()
    {
        var i = Ok();
        var drop = new GuardInput { Current = new CatalogCounts { Movies = 899, Shows = 500 }, Previous = i.Previous, PlannedRemovals = 1, ManagedTitles = 100, ThresholdPercent = 10 };
        var d = SafetyGuard.Evaluate(drop);
        Assert.False(d.Allowed);
        Assert.Contains("shrank", d.Reason, StringComparison.Ordinal);
        var small = new GuardInput { Current = new CatalogCounts { Movies = 901, Shows = 500 }, Previous = i.Previous, PlannedRemovals = 1, ManagedTitles = 100, ThresholdPercent = 10 };
        Assert.True(SafetyGuard.Evaluate(small).Allowed);
        var showsHalf = new GuardInput { Current = new CatalogCounts { Movies = 1000, Shows = 250 }, Previous = i.Previous, ThresholdPercent = 10 };
        Assert.False(SafetyGuard.Evaluate(showsHalf).Allowed);
    }

    [Fact]
    public void Ignores_kinds_not_fetched_and_first_runs()
    {
        Assert.True(SafetyGuard.Evaluate(new GuardInput { Current = new CatalogCounts { Movies = null, Shows = 1 }, Previous = new CatalogCounts { Movies = 1000, Shows = 1 } }).Allowed);
        Assert.True(SafetyGuard.Evaluate(new GuardInput { Current = new CatalogCounts { Movies = 1 }, Previous = null }).Allowed);
    }

    [Fact]
    public void Blocks_on_catalogue_errors_and_cancellation()
    {
        Assert.False(SafetyGuard.Evaluate(new GuardInput { CatalogErrors = true }).Allowed);
        Assert.False(SafetyGuard.Evaluate(new GuardInput { Cancelled = true }).Allowed);
    }

    [Fact]
    public void Blocks_too_many_removals()
    {
        Assert.True(SafetyGuard.Evaluate(new GuardInput { PlannedRemovals = 50, ManagedTitles = 100 }).Allowed);
        Assert.False(SafetyGuard.Evaluate(new GuardInput { PlannedRemovals = 51, ManagedTitles = 100 }).Allowed);
        Assert.True(SafetyGuard.Evaluate(new GuardInput { PlannedRemovals = 100, ManagedTitles = 1000 }).Allowed);
        Assert.False(SafetyGuard.Evaluate(new GuardInput { PlannedRemovals = 101, ManagedTitles = 1000 }).Allowed);
    }

    [Fact]
    public void Path_checks()
    {
        var dir = Directory.CreateTempSubdirectory("ororo-guard-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, SafetyGuard.MarkerFileName), "x");
            Assert.True(SafetyGuard.CanDeleteFile(dir, Path.Combine(dir, "Movies/a.strm")));
            Assert.True(SafetyGuard.CanDeleteFile(dir, Path.Combine(dir, "Movies/a.NFO")));
            Assert.False(SafetyGuard.CanDeleteFile(dir, Path.Combine(dir, "Movies/a.mkv")));
            Assert.False(SafetyGuard.CanDeleteFile(dir, Path.Combine(dir, SafetyGuard.MarkerFileName)));
            Assert.False(SafetyGuard.CanDeleteFile(dir, Path.Combine(dir, "../a.strm")));
            Assert.False(SafetyGuard.CanDeleteFile(dir + "-sibling", Path.Combine(dir + "-sibling", "a.strm")));
            Assert.False(SafetyGuard.IsUnder(dir, dir));
            Assert.False(SafetyGuard.IsUnder(dir, dir + "-sibling/x"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
