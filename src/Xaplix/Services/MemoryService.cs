using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>Finds apps running in the background and frees memory.</summary>
public static class MemoryService
{
    // Never offered for closing: drivers' helpers (sound, touchpad, graphics), security software and shared Windows parts.
    private static readonly string[] ProtectedKeywords =
    {
        "audio", "realtek", "rtkaud", "nahimic", "waves", "dolby", "synaptics", "syntp", "elan", "touchpad", "precision",
        "nvcontainer", "nvdisplay", "nvidia web helper", "radeonsoftware", "amdrs", "cnext", @"amd\cim", "atiedx", "igfx", "intel(r) graphics", "igcc",
        "avast", "avg", "kaspersky", "avp", "norton", "mcafee", "eset", "ekrn", "egui", "bitdefender", "malwarebytes", "mbam",
        "sophos", "webroot", "trend micro", "windows defender", "securityhealth", "avira", "panda", "comodo", "f-secure",
        "msedgewebview2", "microsoftedgeupdate" /* Edge keeps itself updated as a scheduled task */, "xaplix",
        "keyboard", "logioptions", "logi_", "razer", "corsair", "steelseries", "hotkey", "battery", "power manager",
        "vmware", "virtualbox", "vbox", "hyper-v", "teamviewer_service", "anydesk", "vpn", "openvpn", "wireguard", "nordvpn",
    };

    // Names of processes that only check for updates, report crashes or help another app.
    private static readonly string[] HelperKeywords =
    {
        "update", "updater", "crashpad", "crashhandler", "crashreport", "reporter", "telemetry", "helper", "notifier", "launcher",
    };

    private sealed record ProcInfo(int Id, int ParentId, string Path, string ExeName);

    /// <summary>Lists the user's apps that have no window open. Runs on a background thread.</summary>
    public static List<BackgroundApp> FindBackgroundApps()
    {
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        int ownId = Environment.ProcessId;
        NativeMethods.ProcessIdToSessionId((uint)ownId, out var session);

        // 1. Every process in this user's session that runs from outside the Windows folder.
        var candidates = new Dictionary<int, ProcInfo>();
        foreach (var (id, parentId, exe) in SnapshotProcesses())
        {
            if (id == ownId || id <= 4
                || !NativeMethods.ProcessIdToSessionId((uint)id, out var s) || s != session
                || GetPath(id) is not { } path
                || path.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase)
                || IsProtected(path))
            {
                continue;
            }

            candidates[id] = new ProcInfo(id, parentId, path, exe);
        }

        // 2. Join each process with its parent and with copies of the same program,
        //    so an open app's helper processes count as part of that open app.
        var groups = new UnionFind(candidates.Keys);
        var byPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in candidates.Values)
        {
            if (candidates.ContainsKey(p.ParentId))
            {
                groups.Union(p.Id, p.ParentId);
            }

            if (byPath.TryGetValue(p.Path, out var first))
            {
                groups.Union(p.Id, first);
            }
            else
            {
                byPath[p.Path] = p.Id;
            }
        }

        // 3. Groups with a visible window are apps the user has open: leave them alone.
        var openApps = new HashSet<int>();
        foreach (var id in GetProcessesWithWindows())
        {
            if (candidates.ContainsKey(id))
            {
                openApps.Add(groups.Find(id));
            }
        }

        var memory = GetWorkingSets();
        var startupPaths = GetStartupPaths();

        var result = new List<BackgroundApp>();
        foreach (var group in candidates.Values.GroupBy(p => groups.Find(p.Id)))
        {
            if (openApps.Contains(group.Key))
            {
                continue;
            }

            var members = group.ToList();

            // The program the group is named after is the one that started the others.
            var root = members.FirstOrDefault(p => !candidates.ContainsKey(p.ParentId)) ?? members[0];
            long bytes = members.Sum(p => memory.GetValueOrDefault(p.Id));

            bool helper = members.All(p => HelperKeywords.Any(k => p.ExeName.Contains(k, StringComparison.OrdinalIgnoreCase)));
            bool startsWithWindows = members.Any(p => startupPaths.Contains(p.Path));

            var reason = startsWithWindows ? "Starts with Windows"
                : helper ? "Updater or helper"
                : "Running in the background";

            result.Add(new BackgroundApp(
                FriendlyName(root.Path),
                Path.GetFileNameWithoutExtension(root.ExeName),
                root.Path,
                members.Select(p => p.Id).ToList(),
                bytes,
                reason,
                recommended: startsWithWindows || helper,
                IconHelper.Load(root.Path)));
        }

        return result.OrderByDescending(a => a.IsRecommended).ThenByDescending(a => a.MemoryBytes).ToList();
    }

    /// <summary>Ends every process of the app. Returns how many could not be ended.</summary>
    public static int Close(BackgroundApp app)
    {
        int failed = 0;
        foreach (var id in app.ProcessIds)
        {
            try
            {
                using var process = Process.GetProcessById(id);

                // The id may have been reused by a new, unrelated process since the list was made.
                if (!string.Equals(process.ProcessName, app.ProcessName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(GetPath(id), app.Path, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                process.Kill(entireProcessTree: false);
                process.WaitForExit(3000);
            }
            catch (ArgumentException)
            {
                // Already closed.
            }
            catch
            {
                failed++;
            }
        }

        return failed;
    }

    /// <summary>
    /// Asks every running app to hand back memory it is not using right now.
    /// Windows gives it back as soon as the app needs it again. Returns the number of apps trimmed.
    /// </summary>
    public static int TrimWorkingSets()
    {
        int trimmed = 0;
        foreach (var (id, _, _) in SnapshotProcesses())
        {
            if (id <= 4)
            {
                continue;
            }

            var handle = NativeMethods.OpenProcess(
                NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION | NativeMethods.PROCESS_SET_QUOTA, false, (uint)id);
            if (handle == IntPtr.Zero)
            {
                continue; // Protected or belongs to another user.
            }

            try
            {
                if (NativeMethods.EmptyWorkingSet(handle))
                {
                    trimmed++;
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        return trimmed;
    }

    private static bool IsProtected(string path)
    {
        var name = Path.GetFileName(path);
        var folder = Path.GetDirectoryName(path) ?? string.Empty;
        foreach (var keyword in ProtectedKeywords)
        {
            if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase) || folder.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string FriendlyName(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            // The description names the program; the product name is often just "Windows" or the vendor.
            var name = info.FileDescription?.Trim();
            if (name is not null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^4];
            }

            if (name is not null && (name.Length > 60 || name.Contains('\\')))
            {
                name = null;
            }

            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }
        catch
        {
            // No version information.
        }

        return Path.GetFileNameWithoutExtension(path);
    }

    private static HashSet<string> GetStartupPaths()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var item in StartupService.GetItems())
            {
                if (item.IsEnabled && !string.IsNullOrEmpty(item.FilePath))
                {
                    set.Add(item.FilePath);
                }
            }
        }
        catch
        {
            // The startup list is only used to explain why an app is running.
        }

        return set;
    }

    private static Dictionary<int, long> GetWorkingSets()
    {
        var map = new Dictionary<int, long>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    map[process.Id] = process.WorkingSet64;
                }
                catch
                {
                    // Exited.
                }
            }
        }

        return map;
    }

    /// <summary>Ids of processes that own a top-level window the user can see.</summary>
    private static HashSet<int> GetProcessesWithWindows()
    {
        var ids = new HashSet<int>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (NativeMethods.IsWindowVisible(hwnd)
                && NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) == IntPtr.Zero
                && NativeMethods.GetWindowTextLengthW(hwnd) > 0
                && !NativeMethods.IsCloaked(hwnd))
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                ids.Add((int)pid);
            }

            return true;
        }, IntPtr.Zero);
        return ids;
    }

    private static string? GetPath(int id)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)id);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            uint size = (uint)buffer.Length;
            return NativeMethods.QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>All processes with their parent, read in one call.</summary>
    private static List<(int Id, int ParentId, string ExeName)> SnapshotProcesses()
    {
        var list = new List<(int, int, string)>();
        var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
        {
            return list;
        }

        try
        {
            var entry = new NativeMethods.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>() };
            if (NativeMethods.Process32FirstW(snapshot, ref entry))
            {
                do
                {
                    list.Add(((int)entry.th32ProcessID, (int)entry.th32ParentProcessID, entry.szExeFile));
                }
                while (NativeMethods.Process32NextW(snapshot, ref entry));
            }
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }

        return list;
    }

    private sealed class UnionFind
    {
        private readonly Dictionary<int, int> _parent = new();

        public UnionFind(IEnumerable<int> ids)
        {
            foreach (var id in ids)
            {
                _parent[id] = id;
            }
        }

        public int Find(int id)
        {
            while (_parent[id] != id)
            {
                _parent[id] = _parent[_parent[id]];
                id = _parent[id];
            }

            return id;
        }

        public void Union(int a, int b)
        {
            int ra = Find(a), rb = Find(b);
            if (ra != rb)
            {
                _parent[ra] = rb;
            }
        }
    }
}
