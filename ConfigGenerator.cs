using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UnityNodeMonitor;

public static class ConfigGenerator
{
    public static async Task<int> RunAsync(string adbPath)
    {
        Console.WriteLine("Discovering connected devices...");

        var serials = await GetSerialsAsync(adbPath);

        if (serials.Count == 0)
        {
            Console.WriteLine("No authorized devices found. Make sure devices are connected and ADB is on PATH.");
            return 1;
        }

        Console.WriteLine($"Found {serials.Count} device(s) — querying device names...");
        Console.WriteLine();

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var serial in serials)
        {
            var name = await GetDeviceNameAsync(adbPath, serial);
            labels[serial] = name;
            Console.WriteLine($"  {serial}  →  {name}");
        }

        var (existingBotToken, existingChatId) = ReadExistingTelegramSettings();

        var config = new
        {
            Monitor = new
            {
                AdbPath = adbPath,
                PollIntervalMinutes = 5,
                MaxConcurrentDevices = 5,
                DeviceLabels = labels
            },
            Telegram = new
            {
                BotToken = existingBotToken,
                ChatId = existingChatId
            },
            Logging = new
            {
                LogLevel = new
                {
                    Default = "Information",
                    MicrosoftHostingLifetime = "Information"
                }
            }
        };

        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        // Fix key casing that JsonNamingPolicy.CamelCase would mangle
        json = json
            .Replace("\"microsoftHostingLifetime\"", "\"Microsoft.Hosting.Lifetime\"")
            .Replace("\"logLevel\"", "\"LogLevel\"")
            .Replace("\"logging\"", "\"Logging\"")
            .Replace("\"monitor\"", "\"Monitor\"")
            .Replace("\"telegram\"", "\"Telegram\"")
            .Replace("\"adbPath\"", "\"AdbPath\"")
            .Replace("\"pollIntervalMinutes\"", "\"PollIntervalMinutes\"")
            .Replace("\"maxConcurrentDevices\"", "\"MaxConcurrentDevices\"")
            .Replace("\"deviceLabels\"", "\"DeviceLabels\"")
            .Replace("\"botToken\"", "\"BotToken\"")
            .Replace("\"chatId\"", "\"ChatId\"")
            .Replace("\"default\"", "\"Default\"");

        var outputPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        await File.WriteAllTextAsync(outputPath, json);

        Console.WriteLine();
        Console.WriteLine($"Written: {outputPath}");
        Console.WriteLine("You can rename the labels in DeviceLabels to anything you like, then start the service.");
        return 0;
    }

    private static async Task<string> GetDeviceNameAsync(string adbPath, string serial)
    {
        // Try custom device name first (user-visible name set in Android settings)
        var customName = await RunShellAsync(adbPath, serial, "settings get global device_name");
        if (!string.IsNullOrWhiteSpace(customName) && customName != "null")
            return Sanitize(customName);

        // Fall back to model name
        var model = await RunShellAsync(adbPath, serial, "getprop ro.product.model");
        if (!string.IsNullOrWhiteSpace(model))
            return Sanitize(model);

        return serial;
    }

    private static async Task<string> RunShellAsync(string adbPath, string serial, string shellCmd)
    {
        var psi = new ProcessStartInfo
        {
            FileName = adbPath,
            Arguments = $"-s {serial} shell {shellCmd}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var cts = new CancellationTokenSource(5_000);
        var output = await process.StandardOutput.ReadToEndAsync(cts.Token);
        await process.WaitForExitAsync(cts.Token);
        return output.Trim();
    }

    private static async Task<List<string>> GetSerialsAsync(string adbPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = adbPath,
            Arguments = "devices",
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Where(line => line.Contains("\tdevice"))
            .Select(line => line.Split('\t')[0].Trim())
            .ToList();
    }

    private static string Sanitize(string name) =>
        name.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static (string BotToken, string ChatId) ReadExistingTelegramSettings()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path))
            return (string.Empty, string.Empty);

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path));
            var telegram = node?["Telegram"];
            var token = telegram?["BotToken"]?.GetValue<string>() ?? string.Empty;
            var chatId = telegram?["ChatId"]?.GetValue<string>() ?? string.Empty;
            return (token, chatId);
        }
        catch
        {
            return (string.Empty, string.Empty);
        }
    }
}
