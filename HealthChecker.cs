using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace UnityNodeMonitor;

public sealed record DeviceHealthResult(string Serial, bool IsHealthy, string Reason);

public sealed class HealthChecker(AdbRunner adb, ILogger<HealthChecker> logger)
{
    private const string DeviceDumpPath = "/sdcard/unity_monitor_ui.xml";

    public async Task<DeviceHealthResult> CheckAsync(string serial, CancellationToken ct)
    {
        var localFile = Path.Combine(Path.GetTempPath(), $"unity_ui_{serial}.xml");

        var (dumpCode, dumpOutput) = await adb.RunAsync(
            $"-s {serial} shell uiautomator dump {DeviceDumpPath}", 30_000, ct);

        if (dumpCode != 0 || dumpOutput.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
            return Fail(serial, $"UI dump failed: {dumpOutput}");

        var (pullCode, pullOutput) = await adb.RunAsync(
            $"-s {serial} pull {DeviceDumpPath} \"{localFile}\"", 10_000, ct);

        if (pullCode != 0)
            return Fail(serial, $"Pull failed: {pullOutput}");

        return ParseXml(serial, localFile);
    }

    private DeviceHealthResult ParseXml(string serial, string xmlPath)
    {
        try
        {
            var texts = XDocument.Load(xmlPath)
                .Descendants()
                .Select(n => n.Attribute("text")?.Value)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t!)
                .ToList();

            logger.LogDebug("[{Serial}] UI texts: {Texts}", serial, string.Join(", ", texts));

            if (!texts.Contains("Active"))
                return Fail(serial, "Service Status is not Active");

            var connectedCount = texts.Count(t => t == "Connected");
            if (connectedCount >= 2)
                return new DeviceHealthResult(serial, true, "OK");

            // Find status labels shown instead of "Connected"
            var errorLabels = texts
                .Where(t => t.Contains("Error", StringComparison.OrdinalIgnoreCase)
                         || t.Contains("Disconnected", StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .ToList();

            // The error detail card (e.g. "Unable to resolve host...") is a long free-text node
            // that doesn't match any known short UI label — grab the first one.
            var errorDetail = texts.FirstOrDefault(t => t.Length > 40);

            var reason = errorLabels.Count > 0
                ? string.Join(" / ", errorLabels)
                : $"Only {connectedCount}/2 nodes connected";

            if (errorDetail is not null)
                reason += $"\n{errorDetail}";

            return Fail(serial, reason);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "XML parse error for {Serial}", serial);
            return Fail(serial, $"XML parse error: {ex.Message}");
        }
    }

    private static DeviceHealthResult Fail(string serial, string reason) =>
        new(serial, false, reason);
}
