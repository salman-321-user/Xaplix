using System.Diagnostics;
using System.Text;

namespace Xaplix.Helpers;

public static class ProcessRunner
{
    /// <summary>Runs a console program hidden and returns its exit code and output. Exit code -1 means it timed out.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string fileName, string arguments, int timeoutMs)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = Process.Start(psi);
        if (process is null)
        {
            return (-1, string.Empty);
        }

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Already exited.
            }

            return (-1, string.Empty);
        }

        var output = await outputTask;
        var error = await errorTask;
        return (process.ExitCode, string.IsNullOrWhiteSpace(output) ? error : output);
    }

    /// <summary>Runs a PowerShell script hidden and returns what it printed.</summary>
    public static async Task<string> RunPowerShellAsync(string script, int timeoutMs)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var (_, output) = await RunAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            timeoutMs);
        return output;
    }
}
