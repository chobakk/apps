using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ContractorApp.Core;

namespace ContractorApp.App;

class ApiClient(Uri address) : IReportStore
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
    public Task<int> Save(DailyReport report) =>
        Send<int>(() => _http.PutAsJsonAsync($"/api/reports/{report.ReportDate:yyyy-MM-dd}", report, Rules.Json));

    static async Task<T> Send<T>(Func<Task<HttpResponseMessage>> call, string unauthorized = "زمان ورود شما تمام شده است. برنامه را ببندید و دوباره وارد شوید.")
    {
        try
        {
            using var response = await call();
            switch (response.StatusCode)
            {
                case HttpStatusCode.Conflict: throw new ConflictException();
                case HttpStatusCode.Unauthorized: throw new StoreException(unauthorized);
                case HttpStatusCode.TooManyRequests: throw new StoreException("تعداد تلاش‌ها زیاد بود. یک دقیقه دیگر دوباره امتحان کنید.");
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
