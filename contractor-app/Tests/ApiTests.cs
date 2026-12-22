using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ContractorApp.Core;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;

public class ApiTests
{
    // No report exists this far ahead, so the test starts from an empty day.
    const string Day = "/api/reports/2090-01-01";

    static HttpClient Anonymous() => new WebApplicationFactory<Program>().CreateClient();

    static async Task<HttpClient> LoggedIn()
    {
        var http = Anonymous();
        var token = await (await http.PostAsJsonAsync("/api/login", new Login("demo", "demo"))).Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("accessToken").GetString());
        return http;
    }

    [Theory]
    [InlineData("/api/lookups")]
    [InlineData(Day)]
    [InlineData("/api/reports?from=2026-01-01&to=2026-02-01")]
    [InlineData("/api/tables/Tbl_Kala")]
    public async Task Everything_but_login_needs_a_token(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().GetAsync(url)).StatusCode);

    [Theory]
    [InlineData("demo", "wrong")]
    [InlineData("nobody", "demo")]
    public async Task Wrong_login_is_refused(string user, string password) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().PostAsJsonAsync("/api/login", new Login(user, password))).StatusCode);

    [Fact]
    public async Task Login_attempts_are_limited()
    {
        var http = Anonymous();
        for (var i = 0; i < 10; i++) await http.PostAsJsonAsync("/api/login", new Login("demo", "wrong"));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.PostAsJsonAsync("/api/login", new Login("demo", "demo"))).StatusCode);
    }

    // The test server does not say by itself that a request made this way has a body.
    class HasBody : IHttpRequestBodyDetectionFeature { public bool CanHaveBody => true; }

    [Fact]
    public async Task Wrong_passwords_for_one_account_lock_it_from_every_address()
    {
        using var factory = new WebApplicationFactory<Program>();
        var app = factory.Server;
        async Task<int> Try(int from, string user, string password)
        {
            var body = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Login(user, password), Rules.Json));
            return (await app.SendAsync(http =>
            {
                (http.Request.Method, http.Request.Scheme, http.Request.Path, http.Request.ContentType, http.Request.ContentLength, http.Request.Body) = ("POST", "https", "/api/login", "application/json", body.Length, new MemoryStream(body));
                http.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
                http.Connection.RemoteIpAddress = new IPAddress([10, 0, 0, (byte)from]);
            })).Response.StatusCode;
        }
        foreach (var (i, name) in new[] { "demo", "DEMO", "demo ", " demo", "démo", "ｄemo", "demo", "demo", "demo", "demo" }.Index()) Assert.Equal(401, await Try(i, name, "wrong"));
        Assert.Equal(429, await Try(99, "demo", "demo"));
        Assert.Equal(401, await Try(98, "other", "wrong"));
    }

    [Fact]
    public async Task Saves_lists_and_refuses_an_outdated_copy()
    {
        var http = await LoggedIn();
        var report = (await http.GetFromJsonAsync<DailyReport>(Day, Rules.Json))!;
        Assert.Equal(0, report.Version);

        Assert.StartsWith("DR-", await http.GetFromJsonAsync<string>(Day + "/number"));
        report.ReportNo = "DR-9";
        report.ManPower.Add(new ManPower { JobId = 1, LocalDay = 2, LocalRest = 5 });
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync(Day, report)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PutAsJsonAsync(Day, report)).StatusCode);

        var saved = (await http.GetFromJsonAsync<DailyReport>(Day, Rules.Json))!;
        Assert.Equal((1, "DR-9"), (saved.Version, saved.ReportNo));
        var days = await http.GetFromJsonAsync<List<DaySummary>>("/api/reports?from=2090-01-01&to=2090-01-01", Rules.Json);
        Assert.Equal(new DaySummary(new(2090, 1, 1), "DR-9", 2), Assert.Single(days!));
    }

    [Fact]
    public async Task Rows_come_sorted_and_unknown_columns_are_refused()
    {
        var http = await LoggedIn();
        var page = (await http.GetFromJsonAsync<RowPage>("/api/tables/Tbl_WareHouseInput?sort=-Qty", Rules.Json))!;
        Assert.Equal(["24500", "18200", "480", "120"], page.Rows.Select(r => r.Values[2]));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/tables/Tbl_WareHouseInput?sort=Password")).StatusCode);
    }

    [Fact]
    public async Task Register_rows_are_saved_checked_and_guarded()
    {
        var http = await LoggedIn();
        const string url = "/api/tables/Tbl_Contractor";
        Task<HttpResponseMessage> Post(params RowChange[] changes) => http.PostAsJsonAsync(url, changes);

        Assert.Equal(HttpStatusCode.OK, (await Post(new RowChange(0, "", ["Test one", "Civil", ""]))).StatusCode);
        var row = Assert.Single((await http.GetFromJsonAsync<RowPage>(url + "?search=test%20one", Rules.Json))!.Rows);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new RowChange(row.Id, row.Version, [new string('x', 51), "", ""]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(new RowChange(row.Id, row.Version, ["Test two", "", ""]))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(new RowChange(row.Id, row.Version, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/tables/Tbl_Users")).StatusCode);
    }

    [Theory]
    [InlineData("/api/login", "{}")]
    [InlineData("/api/login", "null")]
    [InlineData("/api/password", "{}")]
    [InlineData("/api/tables/Tbl_Contractor", "[{\"id\":1}]")]
    public async Task Requests_with_missing_parts_are_refused(string url, string json) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await (await LoggedIn()).PostAsync(url, new StringContent(json, new MediaTypeHeaderValue("application/json")))).StatusCode);

    [Fact]
    public async Task One_save_cannot_bring_endless_rows()
    {
        var rows = Enumerable.Repeat(new RowChange(0, "", ["x", "", ""]), Rules.MaxLines + 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await (await LoggedIn()).PostAsJsonAsync("/api/tables/Tbl_Contractor", rows)).StatusCode);
    }

    [Theory]
    [InlineData("""{"reportDate":"2090-01-01","reportNo":""}""")]
    [InlineData("""{"reportDate":"2090-01-02","reportNo":"DR-1"}""")]
    [InlineData("""{"reportDate":"2090-01-01","reportNo":"DR-1","narratives":null}""")]
    public async Task Bad_reports_are_refused(string json)
    {
        var http = await LoggedIn();
        var content = new StringContent(json, new MediaTypeHeaderValue("application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsync(Day, content)).StatusCode);
    }
}
