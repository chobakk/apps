using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ContractorApp.Core;

/// <summary>Where reports for the developer's manager app go. Nothing here is secret: it can only submit reports. An empty Url switches everything off.</summary>
public static class ReportSettings
{
    public const string Url = "https://ezlmbhfqbwkiylagylrj.supabase.co/rest/v1/rpc/report", ApiKey = "sb_publishable_vIugnWSfIbBjua8WKs13rg_tmnWfXIT", App = "contractor", AppKey = "contractor_b439661533781c882b4861c9";
}

public record Announcement(long Id, string Title, string Body);

/// <summary>What the manager app last answered. Only Blocked outlives the program.</summary>
public record ManagerState(bool Blocked = false, bool UpdateRequired = false, string? UpdateMessage = null, IReadOnlyList<Announcement>? Announcements = null);

/// <summary>
/// Tells the developer's manager app that this device uses the program (device code and name, version, last use), sends crashes and feedback,
/// and brings back announcements, update messages and a block. Without internet nothing happens and nothing is shown.
/// </summary>
public sealed class Reporter(HttpClient http, string url, string apiKey, string app, string appKey, string version, string folder)
{
    enum Answer { Done, Drop, Keep }
    record Saved(bool Blocked, string? RandomId, HashSet<long> Seen);

    readonly Lock _gate = new();
    readonly string _file = Path.Combine(folder, "manager.json");
    Saved? _saved;
    string? _device;

    public bool Enabled => url != "";
    public ManagerState State { get => _state ??= new(Enabled && Read().Blocked); private set => _state = value; }
    volatile ManagerState? _state;
    /// <summary>State is new. Raised on a background thread.</summary>
    public event Action? Changed;

    public string Device => _device ??= RawId() is var (kind, raw) ? Hash(kind, raw) : Hash("random", RandomId());

    /// <summary>Reports the start and then every two minutes, in the background.</summary>
    public void Start()
    {
        if (!Enabled) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) SaveCrash(x, "unhandled"); };
        _ = Task.Run(async () =>
        {
            var (type, waiting) = ("open", true);
            while (true)
            {
                if (await Send(type) == Answer.Done && waiting)
                {
                    waiting = false;
                    await SendWaiting();
                }
                type = "beat";
                await Task.Delay(TimeSpan.FromMinutes(2));
            }
        });
    }

    /// <summary>Kept on disk and sent at the next start. Never throws.</summary>
    public void SaveCrash(Exception e, string where)
    {
        if (!Enabled) return;
        // Only types and methods: a message can hold the user's own data.
        var (error, stack) = ("", "");
        for (var x = e; x != null; x = x.InnerException)
        {
            error += (error == "" ? "" : " > ") + x.GetType().Name;
            stack += $"{x.GetType().FullName}\n{Regex.Replace(x.StackTrace ?? "", @" in .*?(:line |$)", " in *$1", RegexOptions.Multiline)}\n";
        }
        Save("crash", 5, new() { ["error"] = Cut(error, 300), ["stack"] = Cut(stack, 8000), ["where"] = where, ["version"] = version });
    }

    /// <summary>True when it has arrived. Otherwise it waits on disk for the next start.</summary>
    public async Task<bool> SendFeedback(string text, string contact)
    {
        Dictionary<string, string> data = new() { ["text"] = Cut(text.Trim(), 4000) };
        if (contact.Trim() != "") data["contact"] = Cut(contact.Trim(), 200);
        var (file, body) = Save("feedback", 20, data);
        return await SendItem("feedback", file, body) == Answer.Done;
    }

    /// <summary>An announcement is shown once on a device.</summary>
    public void Seen(Announcement a)
    {
        Write(Read() with { Seen = [.. Read().Seen, a.Id] });
        State = State with { Announcements = State.Announcements?.Where(x => x.Id != a.Id).ToList() };
        Changed?.Invoke();
    }

    (string File, string Body) Save(string type, int most, Dictionary<string, string> data)
    {
        var (id, body) = (Guid.NewGuid(), "");
        var file = Path.Combine(folder, $"manager-{type}-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{id}.json");
        body = JsonSerializer.Serialize(new { id, data });
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, body);
            foreach (var old in Waiting(type).SkipLast(most)) File.Delete(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (file, body);
    }

    string[] Waiting(string type) => [.. Directory.GetFiles(folder, $"manager-{type}-*.json").OrderBy(f => f, StringComparer.Ordinal)];

    async Task SendWaiting()
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var type in new[] { "crash", "feedback" })
                foreach (var file in Waiting(type))
                    if (await SendItem(type, file, File.ReadAllText(file)) == Answer.Keep) return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    async Task<Answer> SendItem(string type, string file, string body)
    {
        Answer answer;
        try
        {
            using var item = JsonDocument.Parse(body);
            answer = await Send(type, item.RootElement.GetProperty("id"), item.RootElement.GetProperty("data"));
        }
        // A file cut short by a power failure.
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { answer = Answer.Drop; }
        try { if (answer != Answer.Keep) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return answer;
    }

    async Task<Answer> Send(string type, JsonElement? id = null, JsonElement? data = null)
    {
        try
        {
            var platform = OperatingSystem.IsWindows() ? "windows" : "linux";
            Dictionary<string, object> body = new()
            {
                ["v"] = 1, ["app"] = app, ["key"] = appKey, ["type"] = type, ["device"] = Device,
                ["name"] = Environment.MachineName is { Length: > 0 } name ? Cut(name, 80) : platform,
                ["platform"] = platform, ["os"] = Os(), ["version"] = version, ["lang"] = "fa",
            };
            if (id != null) body["id"] = id;
            if (data != null) body["data"] = data;
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            request.Headers.TryAddWithoutValidation("apikey", apiKey);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.BadRequest) return Answer.Drop;
            if (response.StatusCode != HttpStatusCode.OK) return Answer.Keep;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var reply = json.RootElement;
            if (Get(reply, "ok")?.ValueKind != JsonValueKind.True) return Get(reply, "error") is { ValueKind: JsonValueKind.String } error && error.GetString() == "bad_request" ? Answer.Drop : Answer.Keep;
            Take(reply);
            return Answer.Done;
        }
        // No internet, a dead server or an answer that is no answer: the program goes on as if offline.
        catch (Exception) { return Answer.Keep; }
    }

    void Take(JsonElement reply)
    {
        var old = State;
        var blocked = Get(reply, "blocked")?.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => old.Blocked };
        var saved = Read();
        if (blocked != saved.Blocked) Write(saved with { Blocked = blocked });
        List<Announcement> news = [];
        if (Get(reply, "announcements") is { ValueKind: JsonValueKind.Array } list)
            foreach (var a in list.EnumerateArray())
                if (Get(a, "id") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var id) && !saved.Seen.Contains(id) && (Persian(a, "title") ?? "", Persian(a, "body") ?? "") is var (title, text) && title + text != "")
                    news.Add(new(id, title, text));
        var update = Get(reply, "update");
        State = new(blocked, update is { } u && Get(u, "required")?.ValueKind == JsonValueKind.True, update is { } m ? Persian(m, "message") : null, news);
        Changed?.Invoke();
    }

    static JsonElement? Get(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) ? value : null;

    /// <summary>The Persian text of a pair, or else the English one.</summary>
    static string? Persian(JsonElement of, string name) =>
        Get(of, name) is not { } pair ? null : new[] { "fa", "en" }.Select(l => Get(pair, l) is { ValueKind: JsonValueKind.String } t ? t.GetString() : null).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

    Saved Read()
    {
        lock (_gate)
        {
            if (_saved != null) return _saved;
            try { _saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            return _saved = _saved == null ? new(false, null, []) : _saved with { Seen = _saved.Seen ?? [] };
        }
    }

    void Write(Saved saved)
    {
        lock (_gate)
        {
            _saved = saved;
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(_file, JsonSerializer.Serialize(saved));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    string RandomId()
    {
        if (Read().RandomId is { } id) return id;
        id = Guid.NewGuid().ToString();
        Write(Read() with { RandomId = id });
        return id;
    }

    /// <summary>The system's own number of this installation. It never leaves the device as it is.</summary>
    static (string Kind, string Raw)? RawId()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return File.ReadAllText("/etc/machine-id").Trim() is { Length: > 0 } id ? ("linux", id) : null;
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid") is string guid && guid.Trim() != "" ? ("windows", guid.Trim().ToLowerInvariant()) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    public static string Hash(string kind, string raw)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes($"chobakk-manager:{kind}:{raw}"))).ToLowerInvariant();
    }

    static string Os() => !OperatingSystem.IsWindows() ? "Linux" : "Windows " + (Environment.OSVersion.Version switch
    {
        { Major: 10, Build: >= 22000 } => "11",
        { Major: 10 } => "10",
        { Major: 6, Minor: 1 } => "7",
        { Major: 6, Minor: 2 or 3 } => "8",
        var other => $"{other}",
    });

    /// <summary>The database takes no U+0000 and no half of a surrogate pair.</summary>
    static string Cut(string text, int most)
    {
        text = text.Replace("\0", "");
        if (text.Length <= most) return text;
        return text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];
    }
}
