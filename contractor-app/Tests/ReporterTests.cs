using System.Net;
using System.Text.Json;
using ContractorApp.Core;

public sealed class ReporterTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    readonly Server _server = new();

    public void Dispose() => Directory.Delete(_folder, true);

    class Server : HttpMessageHandler
    {
        public readonly List<JsonElement> Got = [];
        public Func<(HttpStatusCode, string)> Answer = () => (HttpStatusCode.OK, """{"ok":true,"blocked":false,"update":null,"announcements":[]}""");
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Assert.Equal("anon", Assert.Single(request.Headers.GetValues("apikey")));
            Assert.Null(request.Headers.Authorization);
            lock (Got) Got.Add(JsonDocument.Parse(request.Content!.ReadAsStream(cancel)).RootElement);
            await Task.Yield();
            var (status, text) = Answer();
            return new(status) { Content = new StringContent(text) };
        }
    }

    Reporter New(string url = "https://manager.test/report") => new(new HttpClient(_server), url, "anon", "contractor", "key", "1.4.0", _folder);

    async Task<Reporter> Started()
    {
        var (reporter, changed) = (New(), new TaskCompletionSource());
        reporter.Changed += () => changed.TrySetResult();
        reporter.Start();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return reporter;
    }

    string[] Waiting => Directory.GetFiles(_folder, "manager-*.json");

    [Theory]
    [InlineData("windows", "4c4c4544-0042-3510-8056-b4c04f4d3132", "51b9b45bad1766ecfda704a6d084377a580f02fc1daf128109fff6f26271592c")]
    [InlineData("android", "9774d56d682e549c", "ab3bab36fedf3e99585057a189e0421cc0725530d45b9f6a5128e2764453f1e5")]
    public void Device_codes_follow_the_contract(string kind, string raw, string expected) => Assert.Equal(expected, Reporter.Hash(kind, raw));

    [Fact]
    public async Task Without_an_address_nothing_is_sent_or_kept()
    {
        var reporter = New("");
        reporter.Start();
        reporter.SaveCrash(new Exception(), "test");
        await Task.Delay(200);
        Assert.Empty(_server.Got);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
        Assert.False(reporter.State.Blocked);
    }

    [Fact]
    public async Task The_start_is_reported()
    {
        await Started();
        var got = _server.Got[0];
        Assert.Equal("open", got.GetProperty("type").GetString());
        Assert.Matches("^[0-9a-f]{64}$", got.GetProperty("device").GetString());
        Assert.Equal(("1.4.0", "fa", 1), (got.GetProperty("version").GetString(), got.GetProperty("lang").GetString(), got.GetProperty("v").GetInt32()));
        Assert.False(got.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task A_block_stays_until_the_manager_lifts_it()
    {
        _server.Answer = () => (HttpStatusCode.OK, """{"ok":true,"blocked":true}""");
        Assert.True((await Started()).State.Blocked);
        Assert.True(New().State.Blocked);
        foreach (var refused in new[] { (HttpStatusCode.OK, """{"ok":false,"blocked":false,"error":"busy"}"""), (HttpStatusCode.BadGateway, "x"), (HttpStatusCode.OK, "<html>") })
        {
            _server.Answer = () => refused;
            var offline = New();
            Assert.False(await offline.SendFeedback("x", ""));
            Assert.True(offline.State.Blocked);
        }
        _server.Answer = () => (HttpStatusCode.OK, """{"ok":true,"blocked":false}""");
        Assert.False((await Started()).State.Blocked);
        Assert.False(New().State.Blocked);
    }

    [Fact]
    public async Task Announcements_show_once_and_fall_back_to_English()
    {
        _server.Answer = () => (HttpStatusCode.OK, """{"ok":true,"blocked":false,"new":1,"update":{"latest":null,"required":true,"message":{"en":"Faster"}},"announcements":[{"id":12,"title":{"en":"Closed","fa":"تعطیل"},"body":{}},{"id":13,"title":{"en":"Hi"}}]}""");
        var reporter = await Started();
        Assert.Equal((true, "Faster"), (reporter.State.UpdateRequired, reporter.State.UpdateMessage));
        Assert.Equal(["تعطیل", "Hi"], reporter.State.Announcements!.Select(a => a.Title));
        reporter.Seen(reporter.State.Announcements![0]);
        Assert.Equal(13, Assert.Single(reporter.State.Announcements!).Id);
        Assert.Equal(13, Assert.Single((await Started()).State.Announcements!).Id);
    }

    [Fact]
    public async Task A_crash_waits_for_the_next_start_and_holds_no_user_data()
    {
        try { File.ReadAllText(Path.Combine(_folder, "ali@example.com 1234567")); }
        catch (Exception e) { New().SaveCrash(new InvalidOperationException("secret", e), "test"); }
        var text = File.ReadAllText(Assert.Single(Waiting));
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("example.com", text);
        Assert.DoesNotContain("ReporterTests.cs", text);
        await Started();
        for (var i = 0; i < 50 && Waiting.Length > 0; i++) await Task.Delay(50);
        Assert.Empty(Waiting);
        var data = _server.Got.Single(g => g.GetProperty("type").GetString() == "crash").GetProperty("data");
        Assert.Equal(("InvalidOperationException > FileNotFoundException", "1.4.0"), (data.GetProperty("error").GetString(), data.GetProperty("version").GetString()));
        Assert.Contains("A_crash_waits", data.GetProperty("stack").GetString());
    }

    [Fact]
    public async Task Feedback_waits_when_offline_and_keeps_its_id()
    {
        _server.Answer = () => throw new HttpRequestException();
        Assert.False(await New().SendFeedback(new string('ا', 3999) + "😀", "a\0b"));
        Assert.Single(Waiting);
        _server.Answer = () => (HttpStatusCode.OK, """{"ok":true,"blocked":false}""");
        await Started();
        for (var i = 0; i < 50 && Waiting.Length > 0; i++) await Task.Delay(50);
        Assert.Empty(Waiting);
        var sent = _server.Got.Where(g => g.GetProperty("type").GetString() == "feedback").ToList();
        Assert.Equal(2, sent.Count);
        Assert.Equal(sent[0].GetProperty("id").GetString(), sent[1].GetProperty("id").GetString());
        Assert.Equal((3999, "ab"), (sent[1].GetProperty("data").GetProperty("text").GetString()!.Length, sent[1].GetProperty("data").GetProperty("contact").GetString()));
    }

    [Fact]
    public async Task What_the_server_will_never_take_is_dropped_and_the_pile_stays_small()
    {
        foreach (var refused in new[] { (HttpStatusCode.BadRequest, ""), (HttpStatusCode.OK, """{"ok":false,"error":"bad_request"}""") })
        {
            _server.Answer = () => refused;
            Assert.False(await New().SendFeedback("x", ""));
            Assert.Empty(Waiting);
        }
        for (var i = 0; i < 7; i++) New().SaveCrash(new Exception(), "test");
        Assert.Equal(5, Waiting.Length);
    }
}
