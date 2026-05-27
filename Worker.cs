using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace UnityNodeMonitor;

public sealed class Worker(
    AdbRunner adb,
    HealthChecker checker,
    DeviceStateTracker tracker,
    TelegramNotifier notifier,
    IOptions<MonitorOptions> options,
    ILogger<Worker> logger) : BackgroundService
{
    private readonly MonitorOptions _opts = options.Value;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("UnityNodeMonitor started — polling every {Minutes} min, max {Max} concurrent",
            _opts.PollIntervalMinutes, _opts.MaxConcurrentDevices);

        tracker.LoadFromDisk();

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_opts.PollIntervalMinutes));

        do { await RunCycleAsync(ct); }
        while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        if (_opts.DeviceLabels.Count == 0)
        {
            logger.LogWarning("DeviceLabels is empty — no devices configured. Run --init to generate appsettings.json.");
            return;
        }

        var connectedSerials = (await GetConnectedSerialsAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var configuredSerials = _opts.DeviceLabels.Keys.ToList();

        logger.LogInformation("Cycle start — {Configured} configured, {Connected} connected",
            configuredSerials.Count, connectedSerials.Count);

        // Devices in config but not visible in adb devices → immediately fail without ADB check.
        var offlineResults = configuredSerials
            .Where(s => !connectedSerials.Contains(s))
            .Select(s => new DeviceHealthResult(s, false, "Device not connected / not visible in adb devices"))
            .ToList();

        // Devices in config AND connected → run UI health check in parallel.
        using var semaphore = new SemaphoreSlim(_opts.MaxConcurrentDevices, _opts.MaxConcurrentDevices);

        var tasks = configuredSerials
            .Where(s => connectedSerials.Contains(s))
            .Select(async serial =>
            {
                await semaphore.WaitAsync(ct);
                try { return await checker.CheckAsync(serial, ct); }
                finally { semaphore.Release(); }
            }).ToArray();

        var results = (await Task.WhenAll(tasks)).Concat(offlineResults).ToArray();

        foreach (var result in results)
        {
            var label = GetLabel(result.Serial);
            var previous = tracker.Update(result.Serial, result.IsHealthy);
            bool stateChanged = previous is null || previous.IsHealthy != result.IsHealthy;

            var sinceText = previous is not null
                ? $" (since {previous.Since:yyyy-MM-dd HH:mm:ss})"
                : string.Empty;

            logger.LogInformation("[{Label}] {Status} — {Reason}{Since}",
                label, result.IsHealthy ? "OK" : "FAIL", result.Reason, sinceText);

            if (!stateChanged) continue;

            // First time we see this device and it's healthy — no alert needed.
            if (previous is null && result.IsHealthy) continue;

            var msg = result.IsHealthy
                ? $"🟢 <b>{label}</b> — recovered\n⏰ {DateTime.Now:yyyy-MM-dd HH:mm:ss}"
                : $"🔴 <b>{label}</b> — issue detected\n❌ {result.Reason}\n⏰ {DateTime.Now:yyyy-MM-dd HH:mm:ss}";

            await notifier.SendAsync(msg, ct);
        }

        logger.LogInformation("Cycle done — {Ok} OK, {Fail} FAIL",
            results.Count(r => r.IsHealthy), results.Count(r => !r.IsHealthy));
    }

    private async Task<List<string>> GetConnectedSerialsAsync(CancellationToken ct)
    {
        var (_, output) = await adb.RunAsync("devices", 10_000, ct);
        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Where(line => line.Contains("\tdevice"))
            .Select(line => line.Split('\t')[0].Trim())
            .ToList();
    }

    private string GetLabel(string serial) =>
        _opts.DeviceLabels.TryGetValue(serial, out var label) ? label : serial;
}
