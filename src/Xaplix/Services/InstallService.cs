using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace Xaplix.Services;

/// <summary>
/// Installs Xaplix for the current user (no administrator rights needed): copies the exe to
/// %LocalAppData%\Programs\Xaplix, adds Start Menu and desktop shortcuts, and registers it in
/// Windows Settings > Apps so it can be uninstalled from there. Also handles "start with Windows".
/// </summary>
public static class InstallService
{
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Xaplix";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Xaplix";

    /// <summary>Command-line switch used when Windows starts Xaplix at sign-in: open quietly in the tray.</summary>
    public const string TraySwitch = "--tray";
    public const string UninstallSwitch = "--uninstall";

    public static string InstallFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Xaplix");
    public static string InstalledExe => Path.Combine(InstallFolder, "Xaplix.exe");

    private static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Xaplix.lnk");
    private static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Xaplix.lnk");

    public static string CurrentExe => Environment.ProcessPath ?? InstalledExe;

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static bool IsInstalled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath);
            return key is not null && File.Exists(InstalledExe);
        }
    }

    public static bool IsRunningInstalledCopy =>
        string.Equals(Path.GetFullPath(CurrentExe), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Copies this exe into place and registers it. Returns the installed exe path.</summary>
    public static string Install(bool desktopShortcut)
    {
        Directory.CreateDirectory(InstallFolder);
        if (!IsRunningInstalledCopy)
        {
            File.Copy(CurrentExe, InstalledExe, overwrite: true);
        }

        CreateShortcut(StartMenuShortcut, InstalledExe);
        if (desktopShortcut)
        {
            CreateShortcut(DesktopShortcut, InstalledExe);
        }

        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
        {
            key.SetValue("DisplayName", "Xaplix");
            key.SetValue("DisplayVersion", Version);
            key.SetValue("Publisher", "Muhammad Salman Haider");
            key.SetValue("DisplayIcon", $"\"{InstalledExe}\",0");
            key.SetValue("InstallLocation", InstallFolder);
            key.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallSwitch}");
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("URLInfoAbout", UpdateService.ProjectPage);
            key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        // Point "start with Windows" at the installed copy.
        if (StartsWithWindows)
        {
            SetStartWithWindows(true, InstalledExe);
        }

        return InstalledExe;
    }

    /// <summary>Removes shortcuts, registry entries and (after Xaplix exits) the install folder.</summary>
    public static void Uninstall(bool removeSettings)
    {
        SetStartWithWindows(false);
        TryDelete(StartMenuShortcut);
        TryDelete(DesktopShortcut);
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // Already gone.
        }

        if (removeSettings)
        {
            try
            {
                Directory.Delete(SettingsService.Folder, recursive: true);
            }
            catch
            {
                // In use or already gone.
            }
        }

        // A running exe can't delete itself, so a hidden command prompt removes the folder once Xaplix has exited.
        if (Directory.Exists(InstallFolder))
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c ping 127.0.0.1 -n 5 > nul & rmdir /s /q \"{InstallFolder}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
    }

    // ---------- Start with Windows ----------

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string;
        }
    }

    public static void SetStartWithWindows(bool enabled, string? exe = null)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enabled)
        {
            exe ??= IsInstalled ? InstalledExe : CurrentExe;
            key.SetValue(RunValueName, $"\"{exe}\" {TraySwitch}");
        }
        else
        {
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    private static void CreateShortcut(string shortcutPath, string target)
    {
        // WScript.Shell is part of Windows and creates .lnk files without extra libraries.
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(shortcutPath);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.IconLocation = target + ",0";
            link.Description = "Clean, speed up and secure your PC";
            link.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Not there.
        }
    }
}
