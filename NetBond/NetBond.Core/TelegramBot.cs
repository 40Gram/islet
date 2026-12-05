using System.Text;
using System.Text.Json;

namespace NetBond;

/// <summary>What the bot answers: text plus optional buttons under the message.</summary>
public sealed class BotReply
{
    public string Text = "";
    /// <summary>Buttons under the message: rows of (label, callback data).</summary>
    public List<List<(string label, string data)>>? Inline;
    /// <summary>Show the big menu keyboard at the bottom (owners) or remove it (strangers).</summary>
    public bool? Menu = true;

    public static implicit operator BotReply(string text) => new() { Text = text };
}

/// <summary>Minimal Telegram bot (long polling): text messages and button presses.</summary>
public sealed class TelegramBot
{
    readonly string _token;
    readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = true }) { Timeout = TimeSpan.FromSeconds(70) };
    /// <summary>(chat, text or button data, isButton) → reply.</summary>
    readonly Func<long, string, bool, Task<BotReply?>> _onMessage;
    readonly Action<string> _log;
    readonly string[][] _menu;

    public TelegramBot(string token, string[][] menu, Func<long, string, bool, Task<BotReply?>> onMessage, Action<string> log)
    {
        _token = token.Trim();
        _menu = menu;
        _onMessage = onMessage;
        _log = log;
    }

    // NETBOND_TG_API: only for tests with a fake Telegram
    static readonly string Api = Environment.GetEnvironmentVariable("NETBOND_TG_API") ?? "https://api.telegram.org";
    string Url(string method) => $"{Api}/bot{_token}/{method}";

    static StringContent Json(object o) => new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");

    public async Task RunAsync(CancellationToken ct)
    {
        long offset = 0;
        bool firstError = true;
        await SetCommands(ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var resp = await _http.GetAsync(Url($"getUpdates?timeout=50&offset={offset}&allowed_updates=%5B%22message%22,%22callback_query%22%5D"), ct);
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
                    long chat; string text; bool button = false;
                    if (u.TryGetProperty("callback_query", out var cb))
                    {
                        button = true;
                        text = cb.TryGetProperty("data", out var cd) ? cd.GetString() ?? "" : "";
                        chat = cb.GetProperty("message").GetProperty("chat").GetProperty("id").GetInt64();
                        try { using var r = await _http.PostAsync(Url("answerCallbackQuery"), Json(new { callback_query_id = cb.GetProperty("id").GetString() }), ct); } catch { }
                    }
                    else if (u.TryGetProperty("message", out var m) && m.TryGetProperty("text", out var t))
                    {
                        text = t.GetString() ?? "";
                        chat = m.GetProperty("chat").GetProperty("id").GetInt64();
                    }
                    else continue;
                    BotReply? reply;
                    try { reply = await _onMessage(chat, text, button); }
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

    public async Task SendAsync(long chat, BotReply reply, CancellationToken ct = default)
    {
        object? markup = null;
        if (reply.Inline is { Count: > 0 })
            markup = new { inline_keyboard = reply.Inline.Select(row => row.Select(b => new { text = b.label, callback_data = b.data }).ToArray()).ToArray() };
        else if (reply.Menu == true)
            markup = new { keyboard = _menu.Select(row => row.Select(l => new { text = l }).ToArray()).ToArray(), resize_keyboard = true, is_persistent = true };
        else if (reply.Menu == false)
            markup = new { remove_keyboard = true };
        try
        {
            object body = markup == null
                ? new { chat_id = chat, text = reply.Text, disable_web_page_preview = true }
                : new { chat_id = chat, text = reply.Text, disable_web_page_preview = true, reply_markup = markup };
            using var r = await _http.PostAsync(Url("sendMessage"), Json(body), ct);
        }
        catch (Exception ex) { _log("Telegram: не отправлено: " + ex.Message); }
    }

    async Task SetCommands(CancellationToken ct)
    {
        var cmds = new object[]
        {
            new { command = "menu", description = "Показать кнопки" },
            new { command = "status", description = "Состояние сервера" },
            new { command = "add", description = "Ключ для друга: /add Имя" },
            new { command = "keys", description = "Ключи" },
        };
        try { using var r = await _http.PostAsync(Url("setMyCommands"), Json(new { commands = cmds }), ct); } catch { }
    }
}
