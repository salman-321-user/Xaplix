using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

public static class SystemInfoService
{
    public static string GetOsName()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var product = key?.GetValue("ProductName") as string ?? "Windows";
            var display = key?.GetValue("DisplayVersion") as string;
            var build = key?.GetValue("CurrentBuild") as string;

            // Windows 11 still reports "Windows 10" in ProductName; the build number tells them apart.
            if (int.TryParse(build, out var buildNumber) && buildNumber >= 22000)
            {
                product = product.Replace("Windows 10", "Windows 11");
            }

            var text = string.IsNullOrEmpty(display) ? product : $"{product} {display}";
            return string.IsNullOrEmpty(build) ? text : $"{text} (build {build})";
        }
        catch
        {
            return Environment.OSVersion.VersionString;
        }
    }

    public static string GetCpuName()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = (key?.GetValue("ProcessorNameString") as string)?.Trim();
            return string.IsNullOrEmpty(name) ? "Unknown processor" : name;
        }
        catch
        {
            return "Unknown processor";
        }
    }

    public static (ulong Total, ulong Available, uint LoadPercent) GetMemory()
    {
        var status = new NativeMethods.MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>(),
        };

        return NativeMethods.GlobalMemoryStatusEx(ref status)
            ? (status.ullTotalPhys, status.ullAvailPhys, status.dwMemoryLoad)
            : (0UL, 0UL, 0U);
    }

    public static TimeSpan GetUptime() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public static List<DriveItem> GetDrives()
    {
        var drives = new List<DriveItem>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                {
                    drives.Add(new DriveItem(drive.Name, drive.VolumeLabel, drive.TotalSize, drive.TotalFreeSpace));
                }
            }
            catch
            {
                // Drive went away or is locked (e.g. BitLocker): skip it.
            }
        }

        return drives;
    }

    public static (long Size, long Count) GetRecycleBinInfo()
    {
        var info = new NativeMethods.SHQUERYRBINFO { cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>() };
        return NativeMethods.SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }
}

/// <summary>Measures total CPU usage between two calls.</summary>
public sealed class CpuUsageSampler
{
    private ulong _lastIdle;
    private ulong _lastTotal;

    public double Sample()
    {
        if (!NativeMethods.GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return 0;
        }

        // Kernel time already includes idle time.
        ulong idle = idleTime.Value;
        ulong total = kernelTime.Value + userTime.Value;

        bool first = _lastTotal == 0;
        ulong idleDelta = idle - _lastIdle;
        ulong totalDelta = total - _lastTotal;
        _lastIdle = idle;
        _lastTotal = total;

        if (first || totalDelta == 0)
        {
            return 0;
        }

        return Math.Clamp((1.0 - (double)idleDelta / totalDelta) * 100.0, 0, 100);
    }
}
