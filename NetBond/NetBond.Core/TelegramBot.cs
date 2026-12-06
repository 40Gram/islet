using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace NetBond;

/// <summary>What the bot answers: text plus optional buttons.</summary>
public sealed class BotReply
{
    public string Text = "";
    /// <summary>Buttons under the message: rows of (label, callback data).</summary>
    public List<List<(string label, string data)>>? Inline;
    /// <summary>Menu keyboard at the bottom; null = decided by the host.</summary>
    public string[][]? Keyboard;
    /// <summary>Remove the bottom keyboard (strangers).</summary>
    public bool RemoveKeyboard;

    public static implicit operator BotReply(string text) => new() { Text = text };
}

/// <summary>A file someone sent to the bot.</summary>
public sealed record BotMedia(string FileId, string FileName, long Size, string Kind);

/// <summary>One incoming message or button press.</summary>
public sealed record BotUpdate(long Chat, string Text, bool IsButton, string FromName, BotMedia? Media, long MessageId = 0);

/// <summary>Minimal Telegram bot (long polling): messages, buttons, files.</summary>
public sealed class TelegramBot
{
    public const long MaxDownload = 20L * 1024 * 1024; // Telegram lets bots download files up to 20 MB
    public const long MaxUpload = 50L * 1024 * 1024;   // and upload up to 50 MB

    readonly string _token;
    readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = true }) { Timeout = TimeSpan.FromMinutes(10) };
    readonly Func<BotUpdate, Task<BotReply?>> _onUpdate;
    readonly Action<string> _log;
    public string? Username { get; private set; }

    public TelegramBot(string token, Func<BotUpdate, Task<BotReply?>> onUpdate, Action<string> log)
    {
        _token = token.Trim();
        _onUpdate = onUpdate;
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
        try
        {
            using var me = JsonDocument.Parse(await _http.GetStringAsync(Url("getMe"), ct));
            Username = me.RootElement.GetProperty("result").GetProperty("username").GetString();
        }
        catch { }
        await SetCommands(ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(70));
                using var resp = await _http.GetAsync(Url($"getUpdates?timeout=50&offset={offset}&allowed_updates=%5B%22message%22,%22callback_query%22%5D"), cts.Token);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                if (!doc.RootElement.GetProperty("ok").GetBoolean())
                {
                    var desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : "?";
                    _log("Telegram: " + desc + (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized ? " (неверный токен бота)" : ""));
                    await Task.Delay(30_000, ct);
                    continue;
                }
                firstError = true;
                if (Username == null) _ = Task.Run(async () => { try { using var me = JsonDocument.Parse(await _http.GetStringAsync(Url("getMe"), ct)); Username = me.RootElement.GetProperty("result").GetProperty("username").GetString(); } catch { } });
                foreach (var u in doc.RootElement.GetProperty("result").EnumerateArray())
                {
                    offset = u.GetProperty("update_id").GetInt64() + 1;
                    var upd = Parse(u, ct);
                    if (upd == null) continue;
                    // each message on its own task: a slow download must not block the bot
                    _ = Task.Run(async () =>
                    {
                        BotReply? reply;
                        try { reply = await _onUpdate(upd); }
                        catch (Exception ex) { reply = "Ошибка: " + ex.Message; }
                        if (reply != null) await SendAsync(upd.Chat, reply, ct);
                    });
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

    BotUpdate? Parse(JsonElement u, CancellationToken ct)
    {
        if (u.TryGetProperty("callback_query", out var cb))
        {
            var data = cb.TryGetProperty("data", out var cd) ? cd.GetString() ?? "" : "";
            var chat = cb.GetProperty("message").GetProperty("chat").GetProperty("id").GetInt64();
            var id = cb.GetProperty("id").GetString();
            _ = _http.PostAsync(Url("answerCallbackQuery"), Json(new { callback_query_id = id }), ct);
            long mid = cb.GetProperty("message").TryGetProperty("message_id", out var mi) ? mi.GetInt64() : 0;
            return new BotUpdate(chat, data, true, Name(cb), null, mid);
        }
        if (!u.TryGetProperty("message", out var m)) return null;
        long c = m.GetProperty("chat").GetProperty("id").GetInt64();
        string text = m.TryGetProperty("text", out var t) ? t.GetString() ?? ""
                    : m.TryGetProperty("caption", out var cap) ? cap.GetString() ?? "" : "";
        BotMedia? media = null;
        if (m.TryGetProperty("photo", out var ph) && ph.GetArrayLength() > 0)
        {
            var big = ph[ph.GetArrayLength() - 1];
            media = new BotMedia(big.GetProperty("file_id").GetString()!, "", Size(big), "photo");
        }
        else
        {
            foreach (var kind in new[] { "video", "document", "video_note", "animation", "audio", "voice" })
                if (m.TryGetProperty(kind, out var f))
                {
                    var name = f.TryGetProperty("file_name", out var fn) ? fn.GetString() ?? "" : "";
                    media = new BotMedia(f.GetProperty("file_id").GetString()!, name, Size(f), kind);
                    break;
                }
        }
        if (media == null && text.Length == 0) return null;
        return new BotUpdate(c, text, false, Name(m), media, m.TryGetProperty("message_id", out var msgId) ? msgId.GetInt64() : 0);
    }

    static long Size(JsonElement f) => f.TryGetProperty("file_size", out var s) ? s.GetInt64() : 0;

    static string Name(JsonElement m)
    {
        if (!m.TryGetProperty("from", out var f)) return "";
        var n = f.TryGetProperty("first_name", out var fn) ? fn.GetString() ?? "" : "";
        if (f.TryGetProperty("username", out var un) && n.Length == 0) n = un.GetString() ?? "";
        return n;
    }

    /// <summary>Sends a message; returns its id (to edit or delete it later), or null.</summary>
    public async Task<long?> SendAsync(long chat, BotReply reply, CancellationToken ct = default)
    {
        object? markup = Markup(reply);
        try
        {
            object body = markup == null
                ? new { chat_id = chat, text = reply.Text, disable_web_page_preview = true }
                : new { chat_id = chat, text = reply.Text, disable_web_page_preview = true, reply_markup = markup };
            using var r = await _http.PostAsync(Url("sendMessage"), Json(body), ct);
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.Object && res.TryGetProperty("message_id", out var id))
                return id.GetInt64();
            return null;
        }
        catch (Exception ex) { _log("Telegram: не отправлено: " + ex.Message); return null; }
    }

    /// <summary>Replaces the text and buttons of a message the bot sent. false = could not (too old, deleted).</summary>
    public async Task<bool> EditAsync(long chat, long messageId, BotReply reply, CancellationToken ct = default)
    {
        try
        {
            var markup = Markup(reply) ?? new { inline_keyboard = Array.Empty<object>() };
            var body = new { chat_id = chat, message_id = messageId, text = reply.Text, disable_web_page_preview = true, reply_markup = markup };
            using var r = await _http.PostAsync(Url("editMessageText"), Json(body), ct);
            var text = await r.Content.ReadAsStringAsync(ct);
            return r.IsSuccessStatusCode || text.Contains("message is not modified");
        }
        catch { return false; }
    }

    public async Task DeleteAsync(long chat, long messageId, CancellationToken ct = default)
    {
        try { using var r = await _http.PostAsync(Url("deleteMessage"), Json(new { chat_id = chat, message_id = messageId }), ct); }
        catch { }
    }

    /// <summary>Commands shown in Telegram's menu button; null = the server bot's.</summary>
    public (string command, string description)[]? Commands;

    static object? Markup(BotReply reply)
    {
        object? markup = null;
        if (reply.Inline is { Count: > 0 })
            markup = new { inline_keyboard = reply.Inline.Select(row => row.Select(b => new { text = b.label, callback_data = b.data }).ToArray()).ToArray() };
        else if (reply.Keyboard != null)
            markup = new { keyboard = reply.Keyboard.Select(row => row.Select(l => new { text = l }).ToArray()).ToArray(), resize_keyboard = true, is_persistent = true };
        else if (reply.RemoveKeyboard)
            markup = new { remove_keyboard = true };
        return markup;
    }

    /// <summary>Downloads a file someone sent (max 20 MB, a Telegram limit for bots).</summary>
    public async Task DownloadAsync(string fileId, string dest, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await _http.GetStringAsync(Url("getFile?file_id=" + Uri.EscapeDataString(fileId)), ct));
        if (!doc.RootElement.GetProperty("ok").GetBoolean())
            throw new IOException(doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : "getFile failed");
        var path = doc.RootElement.GetProperty("result").GetProperty("file_path").GetString();
        using var resp = await _http.GetAsync($"{Api}/file/bot{_token}/{path}", HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var tmp = dest + ".part";
        await using (var f = File.Create(tmp))
            await (await resp.Content.ReadAsStreamAsync(ct)).CopyToAsync(f, ct);
        File.Move(tmp, dest, true);
    }

    /// <summary>Sends a file from disk (or by a file_id Telegram already has). Returns Telegram's file_id.</summary>
    public async Task<string?> SendFileAsync(long chat, string path, string? knownFileId, string caption, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        long size = new FileInfo(path).Length;
        string method, field;
        if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" && size <= 10 * 1024 * 1024) { method = "sendPhoto"; field = "photo"; }
        else if (ext is ".mp4" or ".mov" or ".m4v") { method = "sendVideo"; field = "video"; }
        else { method = "sendDocument"; field = "document"; }
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(chat.ToString()), "chat_id");
        if (caption.Length > 0) form.Add(new StringContent(caption), "caption");
        FileStream? fs = null;
        try
        {
            if (knownFileId != null) form.Add(new StringContent(knownFileId), field);
            else
            {
                if (size > MaxUpload) return null;
                fs = File.OpenRead(path);
                var sc = new StreamContent(fs);
                sc.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                form.Add(sc, field, Path.GetFileName(path));
            }
            using var resp = await _http.PostAsync(Url(method), form, ct);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.GetProperty("ok").GetBoolean()) return null;
            var res = doc.RootElement.GetProperty("result");
            if (res.TryGetProperty("photo", out var ph) && ph.GetArrayLength() > 0) return ph[ph.GetArrayLength() - 1].GetProperty("file_id").GetString();
            if (res.TryGetProperty(field, out var f) && f.TryGetProperty("file_id", out var id)) return id.GetString();
            return null;
        }
        catch (Exception ex) { _log("Telegram: файл не отправлен: " + ex.Message); return null; }
        finally { fs?.Dispose(); }
    }

    async Task SetCommands(CancellationToken ct)
    {
        var cmds = (Commands ?? new[] { ("menu", "Показать кнопки"), ("status", "Состояние сервера"), ("photos", "Мои фото") })
            .Select(c => (object)new { command = c.command, description = c.description }).ToArray();
        try { using var r = await _http.PostAsync(Url("setMyCommands"), Json(new { commands = cmds }), ct); } catch { }
    }
}
