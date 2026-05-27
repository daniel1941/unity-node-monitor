using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace UnityNodeMonitor;

public sealed class TelegramNotifier(IOptions<TelegramOptions> options, ILogger<TelegramNotifier> logger)
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly TelegramOptions _opts = options.Value;

    public async Task SendAsync(string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_opts.BotToken))
        {
            logger.LogWarning("Telegram BotToken not configured — skipping notification");
            return;
        }

        var url = $"https://api.telegram.org/bot{_opts.BotToken}/sendMessage";
        try
        {
            var resp = await _http.PostAsJsonAsync(url,
                new { chat_id = _opts.ChatId, text = message, parse_mode = "HTML" }, ct);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send Telegram message");
        }
    }
}
