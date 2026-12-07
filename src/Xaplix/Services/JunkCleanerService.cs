using System.IO;
using System.IO.Enumeration;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

public readonly record struct CleanResult(long FreedBytes, int DeletedFiles, int FailedFiles);

/// <summary>Finds and removes junk files. Files that are in use are skipped, never forced.</summary>
public static class JunkCleanerService
{
    private const string SystemGroup = "Windows";
    private const string BrowserGroup = "Browsers";

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static List<JunkCategory> CreateCategories()
    {
        var day = TimeSpan.FromHours(24);

        var list = new List<JunkCategory>
        {
            new("Temporary files",
                "Files apps left in your temp folder (older than 24 hours).",
                SystemGroup, "", requiresAdmin: false,
                () => new[] { new JunkTarget(Path.GetTempPath(), MinAge: day) }),

            new("Windows temporary files",
                "Temporary files created by Windows and installers (older than 24 hours).",
                SystemGroup, "", requiresAdmin: true,
                () => new[] { new JunkTarget(Path.Combine(WindowsDir, "Temp"), MinAge: day) }),

            new("Thumbnail cache",
                "Cached picture previews. Windows rebuilds them when needed.",
                SystemGroup, "", requiresAdmin: false,
                () => new[] { new JunkTarget(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db", Recursive: false) }),

            new("Crash dumps & error reports",
                "Memory dumps and Windows Error Reporting files from apps that crashed.",
                SystemGroup, "", requiresAdmin: false,
                () => new[]
                {
                    new JunkTarget(Path.Combine(Local, "CrashDumps")),
                    new JunkTarget(Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive")),
                    new JunkTarget(Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue")),
                    new JunkTarget(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive")),
                    new JunkTarget(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue")),
                    new JunkTarget(Path.Combine(WindowsDir, "Minidump")),
                }),

            new("Windows Update cache",
                "Update files Windows already downloaded (older than 3 days).",
                SystemGroup, "", requiresAdmin: true,
                () => new[] { new JunkTarget(Path.Combine(WindowsDir, @"SoftwareDistribution\Download"), MinAge: TimeSpan.FromDays(3)) }),

            new("Delivery Optimization cache",
                "Update pieces Windows keeps to share with other PCs.",
                SystemGroup, "", requiresAdmin: true,
                () => new[] { new JunkTarget(Path.Combine(WindowsDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")) }),

            new("DirectX shader cache",
                "Graphics shaders saved by games and apps. They are rebuilt automatically.",
                SystemGroup, "", requiresAdmin: false,
                () => new[] { new JunkTarget(Path.Combine(Local, "D3DSCache")) }),

            new("Recycle Bin",
                "Files you have deleted but not yet removed for good.",
                SystemGroup, "", requiresAdmin: false,
                () => Array.Empty<JunkTarget>(),
                JunkKind.RecycleBin,
                defaultSelected: false),
        };

        AddChromiumBrowser(list, "Google Chrome", Path.Combine(Local, @"Google\Chrome\User Data"), "chrome");
        AddChromiumBrowser(list, "Microsoft Edge", Path.Combine(Local, @"Microsoft\Edge\User Data"), "msedge");
        AddChromiumBrowser(list, "Brave", Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data"), "brave");

        var operaRoaming = Path.Combine(Roaming, @"Opera Software\Opera Stable");
        if (Directory.Exists(operaRoaming))
        {
            list.Add(new JunkCategory("Opera cache",
                "Web pages and images Opera saved to load sites faster. Your logins and history are kept.",
                BrowserGroup, "", requiresAdmin: false,
                () => new[]
                {
                    new JunkTarget(Path.Combine(Local, @"Opera Software\Opera Stable\Cache")),
                    new JunkTarget(Path.Combine(operaRoaming, "Code Cache")),
                    new JunkTarget(Path.Combine(operaRoaming, "GPUCache")),
                },
                lockingProcess: "opera"));
        }

        var firefoxProfiles = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(firefoxProfiles))
        {
            list.Add(new JunkCategory("Mozilla Firefox cache",
                "Web pages and images Firefox saved to load sites faster. Your logins and history are kept.",
                BrowserGroup, "", requiresAdmin: false,
                () => SafeDirectories(firefoxProfiles)
                    .SelectMany(p => new[]
                    {
                        new JunkTarget(Path.Combine(p, "cache2")),
                        new JunkTarget(Path.Combine(p, "startupCache")),
                    })
                    .ToList(),
                lockingProcess: "firefox"));
        }

        return list;
    }

    /// <summary>A category for every file in one folder, whatever its age. Used by the temp folder buttons.</summary>
    public static JunkCategory CreateFolderCategory(string name, string folder) =>
        new(name, string.Empty, SystemGroup, string.Empty, requiresAdmin: false,
            () => new[] { new JunkTarget(folder) });

    private static void AddChromiumBrowser(List<JunkCategory> list, string name, string userDataDir, string processName)
    {
        if (!Directory.Exists(userDataDir))
        {
            return;
        }

        list.Add(new JunkCategory($"{name} cache",
            $"Web pages and images {name} saved to load sites faster. Your logins and history are kept.",
            BrowserGroup, "", requiresAdmin: false,
            () => ChromiumCacheTargets(userDataDir),
            lockingProcess: processName));
    }

    private static List<JunkTarget> ChromiumCacheTargets(string userDataDir)
    {
        var targets = new List<JunkTarget>();
        foreach (var profile in SafeDirectories(userDataDir))
        {
            var folderName = Path.GetFileName(profile);
            bool isProfile = folderName == "Default"
                || folderName == "Guest Profile"
                || folderName.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase);
            if (!isProfile)
            {
                continue;
            }

            targets.Add(new JunkTarget(Path.Combine(profile, "Cache")));
            targets.Add(new JunkTarget(Path.Combine(profile, "Code Cache")));
            targets.Add(new JunkTarget(Path.Combine(profile, "GPUCache")));
        }

        targets.Add(new JunkTarget(Path.Combine(userDataDir, "GrShaderCache")));
        targets.Add(new JunkTarget(Path.Combine(userDataDir, "ShaderCache")));
        return targets;
    }

    private static string[] SafeDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetDirectories(path) : Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static EnumerationOptions Options(bool recursive) => new()
    {
        RecurseSubdirectories = recursive,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        // Include hidden and system files, but never follow junctions or symbolic links.
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    /// <summary>Finds the junk files of a category. Runs on a background thread.</summary>
    /// <remarks>
    /// Reads name, size and date straight from the directory listing, so no FileInfo
    /// object (and no extra disk query) is needed per file.
    /// </remarks>
    public static (List<FileEntry> Files, long TotalSize) Scan(JunkCategory category, CancellationToken cancellationToken = default)
    {
        var result = new List<FileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalSize = 0;
        var now = DateTime.UtcNow;

        foreach (var target in category.GetTargets())
        {
            if (!Directory.Exists(target.Folder))
            {
                continue;
            }

            var options = Options(target.Recursive);
            var pattern = target.Pattern;
            var newestAllowed = target.MinAge is { } minAge ? now - minAge : DateTime.MaxValue;

            var files = new FileSystemEnumerable<FileEntry>(
                target.Folder,
                (ref FileSystemEntry entry) => new FileEntry(entry.ToFullPath(), entry.Length),
                options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                    !entry.IsDirectory
                    && entry.LastWriteTimeUtc.UtcDateTime <= newestAllowed
                    && (pattern == "*" || FileSystemName.MatchesSimpleExpression(pattern, entry.FileName, ignoreCase: true)),
            };

            try
            {
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (seen.Add(file.Path))
                    {
                        result.Add(file);
                        totalSize += file.Size;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // The folder went away or became unreadable mid-scan: keep what was found.
            }
        }

        return (result, totalSize);
    }

    /// <summary>Deletes the files found by the last scan. Runs on a background thread.</summary>
    /// <param name="toRecycleBin">Move the files to the Recycle Bin instead of deleting them, so they can be restored.</param>
    public static CleanResult Clean(JunkCategory category, bool toRecycleBin = false, CancellationToken cancellationToken = default)
    {
        if (category.Kind == JunkKind.RecycleBin)
        {
            var (size, count) = SystemInfoService.GetRecycleBinInfo();
            if (count == 0)
            {
                return new CleanResult(0, 0, 0);
            }

            int hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null,
                NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);
            return hr == 0 ? new CleanResult(size, (int)count, 0) : new CleanResult(0, 0, (int)count);
        }

        long freed = 0;
        int deleted = 0;
        int failed = 0;

        if (toRecycleBin)
        {
            var paths = category.Files.Select(f => f.Path).ToList();
            RecycleBin.Send(paths);
            foreach (var entry in category.Files)
            {
                if (File.Exists(entry.Path))
                {
                    failed++;
                }
                else
                {
                    freed += entry.Size;
                    deleted++;
                }
            }

            return new CleanResult(freed, deleted, failed);
        }

        foreach (var entry in category.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryDelete(entry.Path))
            {
                freed += entry.Size;
                deleted++;
            }
            else
            {
                failed++;
            }
        }

        foreach (var target in category.GetTargets().Where(t => t.Recursive))
        {
            RemoveEmptyFolders(target);
        }

        return new CleanResult(freed, deleted, failed);
    }

    /// <summary>
    /// Deletes one file with a single call in the usual case. Only a read-only file needs a second try.
    /// A file that is already gone counts as deleted. A file in use or protected is left alone.
    /// </summary>
    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) == 0)
                {
                    return false; // Protected, not read-only.
                }

                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                File.Delete(path);
                return true;
            }
            catch
            {
                return false;
            }
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch
        {
            return false; // In use.
        }
    }

    /// <summary>Removes empty sub folders left behind (never the target folder itself).</summary>
    private static void RemoveEmptyFolders(JunkTarget target)
    {
        if (!Directory.Exists(target.Folder))
        {
            return;
        }

        List<DirectoryInfo> folders;
        try
        {
            folders = new DirectoryInfo(target.Folder)
                .EnumerateDirectories("*", Options(recursive: true))
                .OrderByDescending(d => d.FullName.Length) // deepest first
                .ToList();
        }
        catch
        {
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var folder in folders)
        {
            try
            {
                if (target.MinAge is { } minAge && now - folder.LastWriteTimeUtc < minAge)
                {
                    continue;
                }

                if (!folder.EnumerateFileSystemInfos().Any())
                {
                    folder.Delete(recursive: false);
                }
            }
            catch
            {
                // In use: skip.
            }
        }
    }
}
