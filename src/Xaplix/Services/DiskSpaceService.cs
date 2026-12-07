using System.IO;
using System.IO.Enumeration;
using System.Security.Cryptography;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>Finds large files and duplicate files. Everything runs on background threads.</summary>
public static class DiskSpaceService
{
    private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');

    // Files in these folders belong to installed programs: they are shown, but never offered for deleting.
    private static readonly string[] ProgramFolders =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"),
        WindowsDir,
    };

    public static bool IsProtected(string path) =>
        ProgramFolders.Any(f => !string.IsNullOrEmpty(f) && path.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    private static EnumerationOptions Options => new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
    };

    /// <summary>The user folders where duplicate copies usually pile up.</summary>
    public static List<string> DefaultUserFolders()
    {
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        };
        return folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Finds the biggest files under a folder (or drive), and how much each top-level folder holds.
    /// The Windows folder and the Recycle Bin are skipped.
    /// </summary>
    public static (List<LargeFile> Files, List<FolderSize> Folders) FindLargeFiles(
        string root, long minSize, int maxResults, IProgress<int>? progress, CancellationToken token)
    {
        root = root.TrimEnd('\\') + "\\";
        var top = new PriorityQueue<LargeFile, long>();
        var folderSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        int scanned = 0;

        var files = new FileSystemEnumerable<(string Path, long Size, DateTime Modified, string TopFolder)>(
            root,
            (ref FileSystemEntry e) => (e.ToFullPath(), e.Length, e.LastWriteTimeUtc.LocalDateTime, TopFolderOf(root, e.Directory)),
            Options)
        {
            ShouldRecursePredicate = (ref FileSystemEntry e) => !IsSkippedFolder(e.ToFullPath()),
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
        };

        try
        {
            foreach (var (path, size, modified, topFolder) in files)
            {
                token.ThrowIfCancellationRequested();
                folderSizes[topFolder] = folderSizes.GetValueOrDefault(topFolder) + size;

                if (size >= minSize)
                {
                    top.Enqueue(new LargeFile(path, size, modified, IsProtected(path)), size);
                    if (top.Count > maxResults)
                    {
                        top.Dequeue(); // drop the smallest
                    }
                }

                if (++scanned % 2000 == 0)
                {
                    progress?.Report(scanned);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // A folder vanished mid-scan: keep what was found.
        }

        progress?.Report(scanned);

        var result = new List<LargeFile>(top.Count);
        while (top.Count > 0)
        {
            result.Add(top.Dequeue());
        }

        result.Reverse(); // biggest first
        long biggest = Math.Max(1, result.Count > 0 ? result[0].Size : 1);
        foreach (var file in result)
        {
            file.SizeShare = (double)file.Size / biggest;
        }

        var folders = folderSizes
            .OrderByDescending(f => f.Value)
            .Take(12)
            .Select(f => new FolderSize(f.Key.Length == 0 ? LooseFilesName(root) : f.Key, Path.Combine(root, f.Key), f.Value))
            .ToList();
        long biggestFolder = Math.Max(1, folders.Count > 0 ? folders[0].Size : 1);
        foreach (var folder in folders)
        {
            folder.SizeShare = (double)folder.Size / biggestFolder;
        }

        return (result, folders);
    }

    /// <summary>Name for the files that sit directly in the scanned folder, such as "Downloads (loose files)".</summary>
    private static string LooseFilesName(string root)
    {
        var name = Path.GetFileName(root.TrimEnd('\\'));
        return (string.IsNullOrEmpty(name) ? root.TrimEnd('\\') : name) + " (loose files)";
    }

    private static bool IsSkippedFolder(string path) =>
        path.Equals(WindowsDir, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(@"\System Volume Information", StringComparison.OrdinalIgnoreCase);

    private static string TopFolderOf(string root, ReadOnlySpan<char> directory)
    {
        if (directory.Length <= root.Length - 1)
        {
            return string.Empty; // a file directly in the root
        }

        var relative = directory[root.Length..];
        int slash = relative.IndexOf('\\');
        return (slash < 0 ? relative : relative[..slash]).ToString();
    }

    /// <summary>
    /// Finds files with identical contents. Files are compared by size first, then by a quick hash of their
    /// start and end, and only then by a full hash, so most files are never read in full.
    /// </summary>
    public static List<DuplicateGroup> FindDuplicates(
        IReadOnlyList<string> roots, long minSize, IProgress<string>? progress, CancellationToken token)
    {
        // 1. Every file, grouped by size.
        var bySize = new Dictionary<long, List<(string Path, DateTime Modified)>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (var root in roots)
        {
            var files = new FileSystemEnumerable<(string Path, long Size, DateTime Modified)>(
                root,
                (ref FileSystemEntry e) => (e.ToFullPath(), e.Length, e.LastWriteTimeUtc.LocalDateTime),
                Options)
            {
                ShouldRecursePredicate = (ref FileSystemEntry e) => !IsSkippedFolder(e.ToFullPath()),
                ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && e.Length >= minSize,
            };

            try
            {
                foreach (var (path, size, modified) in files)
                {
                    token.ThrowIfCancellationRequested();
                    if (!seen.Add(path))
                    {
                        continue;
                    }

                    if (!bySize.TryGetValue(size, out var list))
                    {
                        bySize[size] = list = new();
                    }

                    list.Add((path, modified));
                    if (++count % 2000 == 0)
                    {
                        progress?.Report($"Looking at files… {count:N0} so far");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Unreadable folder: skip it.
            }
        }

        var candidates = bySize.Where(g => g.Value.Count > 1).ToList();
        int total = candidates.Sum(c => c.Value.Count), done = 0;
        var groups = new List<DuplicateGroup>();

        // 2. Same size: compare a quick hash, then a full hash.
        foreach (var (size, files) in candidates)
        {
            token.ThrowIfCancellationRequested();
            foreach (var quick in GroupBy(files, f => QuickHash(f.Path, size)))
            {
                var sameFiles = size <= QuickBlock * 2
                    ? new[] { quick } // the quick hash already covered the whole file
                    : GroupBy(quick, f => FullHash(f.Path, token));

                foreach (var same in sameFiles)
                {
                    groups.Add(new DuplicateGroup(size, same
                        .OrderBy(f => f.Modified)
                        .Select(f => new DuplicateFile(f.Path, f.Modified, IsProtected(f.Path)))
                        .ToList()));
                }
            }

            done += files.Count;
            progress?.Report($"Comparing files… {done * 100 / Math.Max(1, total)}%");
        }

        // Keep the oldest copy (most likely the original); tick the others.
        foreach (var group in groups)
        {
            foreach (var file in group.Files.Skip(1))
            {
                file.IsSelected = true;
            }
        }

        return groups.OrderByDescending(g => g.WastedBytes).ToList();
    }

    private const int QuickBlock = 64 * 1024;

    private static IEnumerable<List<T>> GroupBy<T>(IEnumerable<T> items, Func<T, string?> key) =>
        items.Select(i => (Item: i, Key: key(i)))
            .Where(x => x.Key is not null)
            .GroupBy(x => x.Key!)
            .Where(g => g.Count() > 1)
            .Select(g => g.Select(x => x.Item).ToList());

    private static string? QuickHash(string path, long size)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            var buffer = new byte[(int)Math.Min(size, QuickBlock * 2)];
            int first = stream.ReadAtLeast(buffer.AsSpan(0, (int)Math.Min(size, QuickBlock)), (int)Math.Min(size, QuickBlock), false);
            if (size > QuickBlock * 2)
            {
                stream.Seek(-QuickBlock, SeekOrigin.End);
                stream.ReadAtLeast(buffer.AsSpan(QuickBlock), QuickBlock, false);
            }
            else if (size > QuickBlock)
            {
                stream.ReadAtLeast(buffer.AsSpan(first), buffer.Length - first, false);
            }

            return Convert.ToHexString(SHA256.HashData(buffer));
        }
        catch
        {
            return null; // In use or unreadable: not compared.
        }
    }

    private static string? FullHash(string path, CancellationToken token)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
