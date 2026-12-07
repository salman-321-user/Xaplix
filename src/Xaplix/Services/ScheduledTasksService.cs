using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>
/// Apps that start at sign-in or boot through Task Scheduler (many updaters hide there).
/// Tasks of Windows itself (the \Microsoft folder) are left out.
/// </summary>
public static class ScheduledTasksService
{
    private const int TriggerBoot = 8;
    private const int TriggerLogon = 9;
    private const int ActionExec = 0;
    private const int EnumHidden = 1;

    private static readonly StartupSource TaskSource =
        new("Scheduled task", RegistryHive.LocalMachine, null, null, string.Empty);

    public static List<StartupItem> GetItems()
    {
        var items = new List<StartupItem>();
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
        {
            return items;
        }

        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            Collect(service.GetFolder("\\"), items);
        }
        catch
        {
            // Task Scheduler not available: show the other startup items.
        }
        finally
        {
            Marshal.FinalReleaseComObject(service);
        }

        return items;
    }

    private static void Collect(dynamic folder, List<StartupItem> items)
    {
        string folderPath = folder.Path;
        if (folderPath.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (dynamic task in folder.GetTasks(EnumHidden))
        {
            try
            {
                dynamic definition = task.Definition;
                bool atStart = false;
                foreach (dynamic trigger in definition.Triggers)
                {
                    int kind = trigger.Type;
                    if (kind is TriggerBoot or TriggerLogon)
                    {
                        atStart = true;
                        break;
                    }
                }

                if (!atStart)
                {
                    continue;
                }

                string command = string.Empty, file = string.Empty;
                foreach (dynamic action in definition.Actions)
                {
                    if ((int)action.Type == ActionExec)
                    {
                        file = Environment.ExpandEnvironmentVariables(((string?)action.Path ?? string.Empty).Trim('"'));
                        string args = action.Arguments ?? string.Empty;
                        command = string.IsNullOrEmpty(args) ? $"\"{file}\"" : $"\"{file}\" {args}";
                        break;
                    }
                }

                if (string.IsNullOrEmpty(file))
                {
                    continue;
                }

                string name = task.Name;
                items.Add(new StartupItem(name, command, file, Publisher(file), TaskSource, string.Empty, (bool)task.Enabled)
                {
                    TaskPath = (string)task.Path,
                });
            }
            catch
            {
                // A task we can't read: skip it.
            }
        }

        foreach (dynamic sub in folder.GetFolders(0))
        {
            Collect(sub, items);
        }
    }

    /// <summary>Turns a task on or off. Throws UnauthorizedAccessException for tasks that need administrator rights.</summary>
    public static void SetEnabled(string taskPath, bool enabled)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service")!;
        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            dynamic task = service.GetFolder("\\").GetTask(taskPath);
            task.Enabled = enabled;
        }
        catch (COMException ex) when ((uint)ex.HResult == 0x80070005)
        {
            throw new UnauthorizedAccessException(ex.Message, ex);
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        finally
        {
            Marshal.FinalReleaseComObject(service);
        }
    }

    private static string Publisher(string path)
    {
        try
        {
            var company = File.Exists(path) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(path).CompanyName : null;
            return string.IsNullOrWhiteSpace(company) ? "Unknown publisher" : company.Trim();
        }
        catch
        {
            return "Unknown publisher";
        }
    }
}
