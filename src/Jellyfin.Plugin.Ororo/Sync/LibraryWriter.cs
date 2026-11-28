using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Ororo.Client;

namespace Jellyfin.Plugin.Ororo.Sync;

/// <summary>Result of writing one file.</summary>
public enum WriteOutcome
{
    /// <summary>The bytes on disk were already identical; nothing was touched.</summary>
    Unchanged,

    /// <summary>The file was created or replaced.</summary>
    Written,
}

/// <summary>
/// Writes .strm/.nfo files atomically and idempotently under the managed root, and deletes only our own files
/// (§7.4.3, §7.4.5).
/// </summary>
public sealed class LibraryWriter
{
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="LibraryWriter"/> class.</summary>
    /// <param name="root">The managed root.</param>
    /// <param name="logger">Logger.</param>
    public LibraryWriter(string root, ILogger logger)
    {
        Root = Path.GetFullPath(root);
        _logger = logger;
    }

    /// <summary>Gets the managed root.</summary>
    public string Root { get; }

    /// <summary>Gets the number of files written since construction.</summary>
    public int FilesWritten { get; private set; }

    /// <summary>Gets the number of files deleted since construction.</summary>
    public int FilesDeleted { get; private set; }

    /// <summary>SHA-256 of some byte arrays, hex.</summary>
    /// <param name="parts">The parts, in order.</param>
    /// <returns>Lower-case hex hash.</returns>
    public static string Hash(params byte[][] parts)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var p in parts)
        {
            sha.AppendData(BitConverter.GetBytes(p.Length));
            sha.AppendData(p);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>
    /// Makes sure the root exists with its marker and the Movies/Shows folders. Refuses to adopt an existing,
    /// non-empty folder that has no marker.
    /// </summary>
    /// <exception cref="InvalidOperationException">The folder exists, isn't empty and isn't ours.</exception>
    public void EnsureRoot()
    {
        var marker = Path.Combine(Root, SafetyGuard.MarkerFileName);
        if (Directory.Exists(Root) && !File.Exists(marker) && Directory.EnumerateFileSystemEntries(Root).Any())
        {
            throw new InvalidOperationException(
                $"The folder {Root} already exists, isn't empty and has no {SafetyGuard.MarkerFileName} marker. Choose an empty folder for the Ororo library.");
        }

        Directory.CreateDirectory(Root);
        if (!File.Exists(marker))
        {
            File.WriteAllText(marker, "This folder is managed by the Jellyfin Ororo.tv (unofficial) plugin. Files here are created and removed automatically.\n");
        }

        Directory.CreateDirectory(Path.Combine(Root, Naming.MoviesFolder));
        Directory.CreateDirectory(Path.Combine(Root, Naming.ShowsFolder));
    }

    /// <summary>Gets the absolute path for a root-relative path, refusing anything outside the root.</summary>
    /// <param name="relativePath">Root-relative path.</param>
    /// <returns>The absolute path.</returns>
    public string Resolve(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(Root, relativePath));
        if (!SafetyGuard.IsUnder(Root, full))
        {
            throw new InvalidOperationException("Refusing a path outside the managed root.");
        }

        return full;
    }

    /// <summary>Whether a root-relative file exists.</summary>
    /// <param name="relativePath">The path.</param>
    /// <returns>True if it exists.</returns>
    public bool Exists(string relativePath) => File.Exists(Resolve(relativePath));

    /// <summary>Writes a file unless identical bytes are already there.</summary>
    /// <param name="relativePath">Root-relative path.</param>
    /// <param name="content">The bytes.</param>
    /// <returns>What happened.</returns>
    public WriteOutcome Write(string relativePath, byte[] content)
    {
        var full = Resolve(relativePath);
        var ext = Path.GetExtension(full);
        if (!string.Equals(ext, ".strm", StringComparison.OrdinalIgnoreCase) && !string.Equals(ext, ".nfo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only .strm and .nfo files are written.");
        }

        if (File.Exists(full))
        {
            var info = new FileInfo(full);
            if (info.Length == content.Length && File.ReadAllBytes(full).AsSpan().SequenceEqual(content))
            {
                return WriteOutcome.Unchanged;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        File.WriteAllBytes(tmp, content);
        File.Move(tmp, full, overwrite: true);
        FilesWritten++;
        return WriteOutcome.Written;
    }

    /// <summary>Deletes one of our files, if the guard allows.</summary>
    /// <param name="relativePath">Root-relative path.</param>
    /// <returns>True if deleted.</returns>
    public bool DeleteFile(string relativePath)
    {
        var full = Resolve(relativePath);
        if (!File.Exists(full))
        {
            return false;
        }

        if (!SafetyGuard.CanDeleteFile(Root, full))
        {
            _logger.LogWarning("Ororo: not deleting {Path}: not a file this plugin manages.", Redaction.Redact(full));
            return false;
        }

        File.Delete(full);
        FilesDeleted++;
        return true;
    }

    /// <summary>
    /// Deletes our files inside a folder (recursively), then removes the folders that are left empty, bottom-up.
    /// Anything else in the folder (and its parents) stays.
    /// </summary>
    /// <param name="relativeFolder">Root-relative folder.</param>
    /// <returns>Number of files deleted.</returns>
    public int DeleteFolder(string relativeFolder)
    {
        var full = Resolve(relativeFolder);
        if (!Directory.Exists(full))
        {
            return 0;
        }

        if (!SafetyGuard.IsManagedRoot(Root))
        {
            _logger.LogWarning("Ororo: not deleting anything: {Root} has no {Marker} marker.", Root, SafetyGuard.MarkerFileName);
            return 0;
        }

        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(full, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (SafetyGuard.CanDeleteFile(Root, file))
            {
                File.Delete(file);
                deleted++;
            }
        }

        FilesDeleted += deleted;
        RemoveEmptyDirectories(full);
        return deleted;
    }

    /// <summary>Removes empty folders from <paramref name="fullFolder"/> downwards, then its empty parents.</summary>
    /// <param name="fullFolder">Absolute folder.</param>
    public void RemoveEmptyDirectories(string fullFolder)
    {
        if (!Directory.Exists(fullFolder))
        {
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(fullFolder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
                     .OrderByDescending(d => d.Length))
        {
            if (SafetyGuard.CanRemoveDirectory(Root, dir))
            {
                Directory.Delete(dir);
            }
        }

        var current = fullFolder;
        while (SafetyGuard.CanRemoveDirectory(Root, current))
        {
            Directory.Delete(current);
            current = Path.GetDirectoryName(current)!;
        }
    }
}
