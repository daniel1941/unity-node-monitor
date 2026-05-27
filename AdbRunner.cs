using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace UnityNodeMonitor;

public sealed class AdbRunner(IOptions<MonitorOptions> options, ILogger<AdbRunner> logger)
{
    private readonly string _adb = options.Value.AdbPath;

    public async Task<(int ExitCode, string Output)> RunAsync(
        string args, int timeoutMs = 20_000, CancellationToken ct = default)
    {
        logger.LogDebug("adb {Args}", args);

        var psi = new ProcessStartInfo
        {
            FileName = _adb,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        var exited = await Task.WhenAny(
            process.WaitForExitAsync(ct),
            Task.Delay(timeoutMs, ct));

        if (!process.HasExited)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return (-1, "timed out");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return (process.ExitCode, string.IsNullOrWhiteSpace(stdout) ? stderr.Trim() : stdout.Trim());
    }
}
