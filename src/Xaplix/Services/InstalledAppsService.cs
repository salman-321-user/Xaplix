using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>Reads the programs installed on the PC and starts their uninstallers.</summary>
public static partial class InstalledAppsService
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>Reads the uninstall list Windows keeps (the same one Settings shows). Runs on a background thread.</summary>
    public static List<InstalledApp> GetApps()
    {
        var sources = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
        };

        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, view) in sources)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(UninstallPath);
                if (uninstall is null)
                {
                    continue;
                }

                foreach (var keyName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var key = uninstall.OpenSubKey(keyName);
                        if (key is not null && Read(key, new UninstallKey(hive, view, $@"{UninstallPath}\{keyName}")) is { } app
                            && seen.Add(app.Name + "|" + app.Version))
                        {
                            apps.Add(app);
                        }
                    }
                    catch
                    {
                        // Unreadable entry: skip it.
                    }
                }
            }
            catch
            {
                // This part of the registry can't be read.
            }
        }

        return apps;
    }

    private static InstalledApp? Read(RegistryKey key, UninstallKey location)
    {
        var name = (key.GetValue("DisplayName") as string)?.Trim();
        var uninstall = (key.GetValue("UninstallString") as string)?.Trim();

        // Hidden parts of other programs, updates and patches are not shown, just like in Windows Settings.
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(uninstall)
            || key.GetValue("SystemComponent") is int and 1
            || key.GetValue("ParentKeyName") is string { Length: > 0 }
            || key.GetValue("ReleaseType") is string release && (release.Contains("Update", StringComparison.OrdinalIgnoreCase) || release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        long size = key.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : 0;

        DateTime? installed = null;
        if (key.GetValue("InstallDate") is string date
            && DateTime.TryParseExact(date.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            installed = parsed;
        }

        var icon = (key.GetValue("DisplayIcon") as string)?.Trim() ?? string.Empty;
        var folder = CleanFolder(key.GetValue("InstallLocation") as string)
            ?? GuessFolder(icon)
            ?? GuessFolder(ParseCommand(uninstall).File);

        return new InstalledApp(
            name,
            (key.GetValue("Publisher") as string)?.Trim() ?? string.Empty,
            (key.GetValue("DisplayVersion") as string)?.Trim() ?? string.Empty,
            installed,
            size,
            folder ?? string.Empty,
            uninstall,
            icon,
            location);
    }

    /// <summary>Adds up the size of every file in a folder. Runs on a background thread.</summary>
    public static long MeasureFolder(string folder, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        long total = 0;
        var files = new FileSystemEnumerable<long>(folder, (ref FileSystemEntry e) => e.Length, options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
        };

        try
        {
            foreach (var length in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                total += length;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // The folder changed while it was being read: keep the size so far.
        }

        return total;
    }

    /// <summary>True while the app is still in the Windows uninstall list.</summary>
    public static bool IsStillInstalled(UninstallKey key)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(key.Hive, key.View);
            using var sub = root.OpenSubKey(key.SubKeyPath);
            return sub is not null;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Splits an uninstall command into the program and its arguments.
    /// Windows Installer entries often say "install" (/I); they are changed to "remove" (/X).
    /// </summary>
    public static (string File, string Arguments) ParseCommand(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        string file, args;

        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            file = end > 1 ? text[1..end] : text.Trim('"');
            args = end > 1 ? text[(end + 1)..].Trim() : string.Empty;
        }
        else
        {
            int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            int split = exe > 0 ? exe + 4 : text.IndexOf(' ');
            if (split <= 0 || split >= text.Length)
            {
                file = text;
                args = string.Empty;
            }
            else
            {
                file = text[..split];
                args = text[split..].Trim();
            }
        }

        if (Path.GetFileName(file).StartsWith("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            args = MsiInstallSwitch().Replace(args, "/X");
        }

        return (file, args);
    }

    [GeneratedRegex(@"(?<=^|\s)/I(?=\s*\{)", RegexOptions.IgnoreCase)]
    private static partial Regex MsiInstallSwitch();

    private static string? CleanFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        var path = Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"')).TrimEnd('\\');
        return IsAppFolder(path) && Directory.Exists(path) ? path : null;
    }

    /// <summary>The folder of a file the app installed, such as its icon or uninstaller.</summary>
    private static string? GuessFolder(string? fileReference)
    {
        if (string.IsNullOrWhiteSpace(fileReference))
        {
            return null;
        }

        var file = fileReference.Trim();
        int comma = file.LastIndexOf(',');
        if (comma > 0 && int.TryParse(file.AsSpan(comma + 1).Trim(), out _))
        {
            file = file[..comma];
        }

        try
        {
            var folder = Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(file.Trim().Trim('"')));
            return CleanFolder(folder);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Only a folder of its own inside Program Files or the user's app folders is measured.
    /// Shared folders (Windows, Program Files itself, installer caches) would give wrong sizes.
    /// </summary>
    private static bool IsAppFolder(string path)
    {
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Common Files"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Common Files"),
        };

        if (path.Length < 4 || path.Contains("Package Cache", StringComparison.OrdinalIgnoreCase)
            || (path + "\\").Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool insideRoot = false;
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            if (string.Equals(path, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return false; // The shared folder itself.
            }

            if (path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                insideRoot = true;
            }
        }

        return insideRoot;
    }
}
