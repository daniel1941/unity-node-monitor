namespace UnityNodeMonitor;

public sealed class MonitorOptions
{
    public string AdbPath { get; set; } = "adb";
    public int PollIntervalMinutes { get; set; } = 5;
    public int MaxConcurrentDevices { get; set; } = 5;
    public Dictionary<string, string> DeviceLabels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string StateFilePath { get; set; } = "state.json";
}
