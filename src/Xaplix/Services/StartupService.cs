using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>
/// Lists apps that start with Windows and enables or disables them the same way Task Manager does
/// (using the StartupApproved registry keys), so nothing is deleted and every change can be undone.
/// </summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Key = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private static IEnumerable<StartupSource> Sources()
    {
        yield return new StartupSource("Registry · current user", RegistryHive.CurrentUser, RunKey, null, ApprovedKey + "Run");
        yield return new StartupSource("Registry · all users", RegistryHive.LocalMachine, RunKey, null, ApprovedKey + "Run");
        yield return new StartupSource("Registry · all users (32-bit)", RegistryHive.LocalMachine, Run32Key, null, ApprovedKey + "Run32");
        yield return new StartupSource("Startup folder · current user", RegistryHive.CurrentUser, null,
            Environment.GetFolderPath(Environment.SpecialFolder.Startup), ApprovedKey + "StartupFolder");
        yield return new StartupSource("Startup folder · all users", RegistryHive.LocalMachine, null,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), ApprovedKey + "StartupFolder");
    }

    private static RegistryKey OpenHive(RegistryHive hive) => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    public static List<StartupItem> GetItems()
    {
        var items = new List<StartupItem>();

        foreach (var source in Sources())
        {
            try
            {
                if (source.RunKeyPath is not null)
                {
                    using var hive = OpenHive(source.Hive);
                    using var key = hive.OpenSubKey(source.RunKeyPath);
                    if (key is null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(valueName))
                        {
                            continue;
                        }

                        var command = key.GetValue(valueName)?.ToString() ?? string.Empty;
                        var path = ExtractExecutablePath(command);
                        items.Add(new StartupItem(valueName, command, path, GetPublisher(path), source, valueName,
                            IsApproved(source, valueName)));
                    }
                }
                else if (!string.IsNullOrEmpty(source.FolderPath) && Directory.Exists(source.FolderPath))
                {
                    foreach (var file in Directory.GetFiles(source.FolderPath))
                    {
                        var fileName = Path.GetFileName(file);
                        if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                            ? ResolveShortcut(file) ?? file
                            : file;

                        items.Add(new StartupItem(Path.GetFileNameWithoutExtension(file), target, target,
                            GetPublisher(target), source, fileName, IsApproved(source, fileName)));
                    }
                }
            }
            catch
            {
                // A source we cannot read: skip it and show the rest.
            }
        }

        return items;
    }

    /// <summary>Enables or disables a startup item. Throws UnauthorizedAccessException for all-users items without admin rights.</summary>
    public static void SetEnabled(StartupItem item, bool enabled)
    {
        using var hive = OpenHive(item.Source.Hive);
        using var key = hive.CreateSubKey(item.Source.ApprovedKeyPath, writable: true);

        // 12 bytes: first byte 0x02 = enabled, 0x03 = disabled; bytes 4-11 = time it was disabled.
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
        {
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        }

        key.SetValue(item.ApprovedValueName, data, RegistryValueKind.Binary);
    }

    private static bool IsApproved(StartupSource source, string valueName)
    {
        try
        {
            using var hive = OpenHive(source.Hive);
            using var key = hive.OpenSubKey(source.ApprovedKeyPath);
            if (key?.GetValue(valueName) is byte[] data && data.Length > 0)
            {
                return (data[0] & 1) == 0; // even = enabled, odd = disabled
            }
        }
        catch
        {
            // Treat as enabled.
        }

        return true;
    }

    private static string ExtractExecutablePath(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : text.Trim('"');
        }

        int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0)
        {
            return text[..(exe + 4)];
        }

        int space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }

    private static string GetPublisher(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var company = FileVersionInfo.GetVersionInfo(path).CompanyName;
                if (!string.IsNullOrWhiteSpace(company))
                {
                    return company.Trim();
                }
            }
        }
        catch
        {
            // No version info.
        }

        return "Unknown publisher";
    }

    private static string? ResolveShortcut(string shortcutPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return null;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            string target = shortcut.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
    }
}
