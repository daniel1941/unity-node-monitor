using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace UnityNodeMonitor;

public sealed record DeviceState(bool IsHealthy, DateTimeOffset Since);

public sealed class DeviceStateTracker(IOptions<MonitorOptions> options, ILogger<DeviceStateTracker> logger)
{
    private readonly string _stateFile = options.Value.StateFilePath;
    private readonly object _lock = new();
    private Dictionary<string, DeviceState> _states = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public void LoadFromDisk()
    {
        if (!File.Exists(_stateFile))
        {
            logger.LogInformation("No state file found at {Path} — starting fresh", _stateFile);
            return;
        }

        try
        {
            var json = File.ReadAllText(_stateFile);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, DeviceState>>(json, _json);
            if (loaded is not null)
            {
                lock (_lock) _states = new Dictionary<string, DeviceState>(loaded, StringComparer.OrdinalIgnoreCase);
                logger.LogInformation("Loaded state for {Count} device(s) from {Path}", loaded.Count, _stateFile);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load state file {Path} — starting fresh", _stateFile);
        }
    }

    // Returns previous DeviceState (null = first time we see this device).
    public DeviceState? Update(string serial, bool isHealthy)
    {
        lock (_lock)
        {
            _states.TryGetValue(serial, out var previous);
            bool stateChanged = previous is null || previous.IsHealthy != isHealthy;

            if (stateChanged)
            {
                _states[serial] = new DeviceState(isHealthy, DateTimeOffset.Now);
                SaveToDisk();
            }

            return previous;
        }
    }

    private void SaveToDisk()
    {
        try
        {
            var json = JsonSerializer.Serialize(_states, _json);
            File.WriteAllText(_stateFile, json);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to save state file {Path}", _stateFile);
        }
    }
}
