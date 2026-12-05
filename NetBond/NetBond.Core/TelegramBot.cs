using System.Text.Json;

namespace NetBond;

/// <summary>Minimal Telegram bot (long polling): receives text messages, sends replies.</summary>
public sealed class TelegramBot
{
    readonly string _token;
    readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = true }) { Timeout = TimeSpan.FromSeconds(70) };
    readonly Func<long, string, Task<string?>> _onMessage;
    readonly Action<string> _log;

    public TelegramBot(string token, Func<long, string, Task<string?>> onMessage, Action<string> log)
    {
        _token = token.Trim();
        _onMessage = onMessage;
        _log = log;
    }

    // NETBOND_TG_API: only for tests with a fake Telegram
    static readonly string Api = Environment.GetEnvironmentVariable("NETBOND_TG_API") ?? "https://api.telegram.org";
    string Url(string method) => $"{Api}/bot{_token}/{method}";

    public async Task RunAsync(CancellationToken ct)
    {
        long offset = 0;
        bool firstError = true;
        await SetCommands(ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var resp = await _http.GetAsync(Url($"getUpdates?timeout=50&offset={offset}&allowed_updates=%5B%22message%22%5D"), ct);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                if (!doc.RootElement.GetProperty("ok").GetBoolean())
                {
                    var desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : "?";
                    _log("Telegram: " + desc + (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized ? " (неверный токен бота)" : ""));
                    await Task.Delay(30_000, ct);
                    continue;
                }
                firstError = true;
                foreach (var u in doc.RootElement.GetProperty("result").EnumerateArray())
                {
                    offset = u.GetProperty("update_id").GetInt64() + 1;
                    if (!u.TryGetProperty("message", out var m) || !m.TryGetProperty("text", out var t)) continue;
                    long chat = m.GetProperty("chat").GetProperty("id").GetInt64();
                    string? reply;
                    try { reply = await _onMessage(chat, t.GetString() ?? ""); }
                    catch (Exception ex) { reply = "Ошибка: " + ex.Message; }
                    if (reply != null) await SendAsync(chat, reply, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (firstError) _log("Telegram недоступен: " + ex.Message + " (повторю позже)");
                firstError = false;
                try { await Task.Delay(15_000, ct); } catch { return; }
            }
        }
    }

    static StringContent Json(object o) =>
        new(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json");

    public async Task SendAsync(long chat, string text, CancellationToken ct = default)
    {
        try
        {
            using var r = await _http.PostAsync(Url("sendMessage"), Json(new { chat_id = chat, text, disable_web_page_preview = true }), ct);
        }
        catch (Exception ex) { _log("Telegram: не отправлено: " + ex.Message); }
    }

    async Task SetCommands(CancellationToken ct)
    {
        var cmds = new object[]
        {
            new { command = "status", description = "Состояние сервера" },
            new { command = "add", description = "Ключ для друга: /add Имя" },
            new { command = "keys", description = "Все ключи" },
            new { command = "del", description = "Забрать ключ: /del Имя" },
            new { command = "ip", description = "Адрес для подключения" },
            new { command = "log", description = "Последние события" },
            new { command = "reboot", description = "Перезагрузить компьютер" },
        };
        try { using var r = await _http.PostAsync(Url("setMyCommands"), Json(new { commands = cmds }), ct); } catch { }
    }
}
