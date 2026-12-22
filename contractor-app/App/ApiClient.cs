using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ContractorApp.Core;

namespace ContractorApp.App;

class ApiClient(Uri address) : IReportStore, IAccount
{
    record Token(string AccessToken);

    readonly HttpClient _http = new() { BaseAddress = address, Timeout = TimeSpan.FromSeconds(20) };

    public async Task Login(string userId, string password)
    {
        var token = await Send<Token>(() => _http.PostAsJsonAsync("/api/login", new Login(userId, password), Rules.Json),
            "نام کاربری یا رمز عبور درست نیست.");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
    }

    public Task<Lookups> GetLookups() => Send<Lookups>(() => _http.GetAsync("/api/lookups"));
    public Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to) =>
        Send<List<DaySummary>>(() => _http.GetAsync($"/api/reports?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"));
    public Task<DailyReport> Get(DateOnly date) => Send<DailyReport>(() => _http.GetAsync($"/api/reports/{date:yyyy-MM-dd}"));
    public Task<string> GetNumber(DateOnly date) => Send<string>(() => _http.GetAsync($"/api/reports/{date:yyyy-MM-dd}/number"));
    public Task<DailyReport> Save(DailyReport report) =>
        Send<DailyReport>(() => _http.PutAsJsonAsync($"/api/reports/{report.ReportDate:yyyy-MM-dd}", report, Rules.Json));

    public Task<RowPage> GetRows(string table, string search, int skip, string sort = "") =>
        Send<RowPage>(() => _http.GetAsync($"/api/tables/{table}?search={Uri.EscapeDataString(search)}&skip={skip}&sort={sort}"));
    public Task<List<Choice>> GetChoices(string table) => Send<List<Choice>>(() => _http.GetAsync($"/api/tables/{table}/choices"));
    public Task SaveRows(string table, List<RowChange> changes) => Send<bool>(() => _http.PostAsJsonAsync($"/api/tables/{table}", changes, Rules.Json));

    public Task ChangePassword(string oldPassword, string newPassword) => Send<bool>(() => _http.PostAsJsonAsync("/api/password", new PasswordChange(oldPassword, newPassword), Rules.Json));

    static async Task<T> Send<T>(Func<Task<HttpResponseMessage>> call, string unauthorized = "زمان ورود شما تمام شده است. از منوی کناری «خروج و تغییر کاربر» را بزنید و دوباره وارد شوید.")
    {
        try
        {
            using var response = await call();
            switch (response.StatusCode)
            {
                case HttpStatusCode.Conflict: throw new ConflictException();
                case HttpStatusCode.Unauthorized: throw new StoreException(unauthorized);
                case HttpStatusCode.TooManyRequests: throw new StoreException("تعداد تلاش‌ها زیاد بود. یک دقیقه دیگر دوباره امتحان کنید.");
                case HttpStatusCode.Forbidden: throw new StoreException("شما به این بخش دسترسی ندارید.");
                case HttpStatusCode.BadRequest: throw new StoreException(string.Join(" ", (await response.Content.ReadFromJsonAsync<string[]>(Rules.Json))!));
            }
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(Rules.Json))!;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new StoreException("ارتباط با سرور برقرار نشد. اتصال اینترنت را بررسی کنید و دوباره تلاش کنید.", e);
        }
    }
}
