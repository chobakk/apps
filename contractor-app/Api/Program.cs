using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using ContractorApp.Api;
using ContractorApp.Core;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);
// Set on the server only: environment variable ConnectionStrings__Database. Without it the API serves sample data to demo / demo.
var database = builder.Configuration.GetConnectionString("Database");
if (database == null)
{
    if (!builder.Environment.IsDevelopment()) throw new InvalidOperationException("ConnectionStrings__Database is not set.");
    builder.Services.AddSingleton<IReportStore>(new SampleStore(DateOnly.FromDateTime(DateTime.Today)));
}
else
{
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<IReportStore>(services =>
    {
        var user = services.GetRequiredService<IHttpContextAccessor>().HttpContext!.User;
        return new SqlStore(database, user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "", user.IsInRole("office") ? null : user.FindFirstValue("contractor") ?? "");
    });
}
builder.Services.ConfigureHttpJsonOptions(o => (o.SerializerOptions.RespectNullableAnnotations, o.SerializerOptions.RespectRequiredConstructorParameters) = (true, true));
builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme).AddBearerToken(o => o.BearerTokenExpiration = TimeSpan.FromHours(12));
builder.Services.AddAuthorization(o =>
{
    // What a contractor may reach is decided in SqlStore, which gets the name from the token.
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
// Updates__Folder can move it. The default is a place where an IIS application pool may write.
var updates = builder.Configuration["Updates:Folder"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ContractorApp", "updates");
builder.Services.AddSingleton(services => new UpdateMirror(new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, updates, services.GetRequiredService<ILogger<UpdateMirror>>()));
if (!builder.Environment.IsDevelopment()) builder.Services.AddHostedService(services => services.GetRequiredService<UpdateMirror>());

var app = builder.Build();
// Wrong passwords for one account, from any number of addresses.
var failures = PartitionedRateLimiter.Create<string, string>(user => RateLimitPartition.GetFixedWindowLimiter(user, _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(15) }));
// SQL Server may take "sa", "SA " and "sá" for one name, so they count as one here.
static string Account(string user) => string.Concat(user.Normalize(NormalizationForm.FormKD).Where(char.IsLetterOrDigit)).ToUpperInvariant();

// SQL Server itself checks the password. True for the office, false for a contractor, null when it is wrong.
async Task<bool?> Check(string user, string password)
{
    if (database == null) return user == "demo" && password == "demo" ? true : null;
    // Also keeps out the weaker passwords brought over from the old system; those work in the office only, not from the internet.
    Passwords.Check(user, password);
    if (user.Length is 0 or > 128 || Account(user) == "SA") return null;
    return await SqlStore.Login(AsUser(user, password));
}
// Not pooled: a pooled connection would still open after the user was blocked.
string AsUser(string user, string password) => new SqlConnectionStringBuilder(database) { IntegratedSecurity = false, UserID = user, Password = password, Pooling = false }.ConnectionString;

app.Use(async (http, next) =>
{
    try { await next(http); }
    catch (ConflictException) { http.Response.StatusCode = StatusCodes.Status409Conflict; }
    catch (StoreException e)
    {
        app.Logger.LogWarning(e, "Refused {Method} {Path}", http.Request.Method, http.Request.Path);
        await Results.BadRequest(new[] { e.Message }).ExecuteAsync(http);
    }
});
app.UseRateLimiter();
// Passwords and reports never travel in the clear, whatever the web server in front allows.
app.Use((http, next) => http.Request.IsHttps || app.Environment.IsDevelopment() || http.Connection.RemoteIpAddress is { } from && System.Net.IPAddress.IsLoopback(from)
    ? next(http) : Results.BadRequest(new[] { "این سرویس فقط با https کار می‌کند." }).ExecuteAsync(http));
// Someone who was blocked, or got another password, role or contractor, is out at once and not when the token ends.
app.Use(async (http, next) =>
{
    if (database != null && http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } user
        && await SqlStore.AccessChanged(database, user, new DateTime(long.Parse(http.User.FindFirstValue("since") ?? "0"))))
        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
    else await next(http);
});

app.MapPost("/api/login", async (Login login, HttpContext http) =>
{
    // Taken before the password is checked, so a change made meanwhile still counts.
    var (user, account, since) = (login.UserId.Trim(), Account(login.UserId), DateTime.UtcNow);
    using (var left = failures.AttemptAcquire(account, 0))
        if (!left.IsAcquired) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    if (await Check(user, login.Password) is not { } office)
    {
        failures.AttemptAcquire(account).Dispose();
        // Letters and digits only, so a name cannot add lines to the log.
        app.Logger.LogWarning("Failed login for {User} from {Address}", account.Length > 128 ? account[..128] : account, http.Connection.RemoteIpAddress);
        return Results.Unauthorized();
    }
    var contractor = office ? null : await SqlStore.ContractorOf(database!, user);
    if (contractor == "") return Results.BadRequest(new[] { "نام کاربری شما به هیچ پیمانکاری وصل نیست. از دفتر بخواهید آن را تنظیم کند." });
    if (database != null) await SqlStore.SignedIn(database, user, "اینترنت");
    var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user), new("since", $"{since.Ticks}"), contractor == null ? new(ClaimTypes.Role, "office") : new("contractor", contractor)], BearerTokenDefaults.AuthenticationScheme);
    return Results.SignIn(new ClaimsPrincipal(identity));
}).AllowAnonymous().RequireRateLimiting("login");

// Open to all: the app looks for updates before login, and the same files are public on GitHub.
app.MapGet(Updates.MirrorPath + "{file}", (string file, UpdateMirror mirror) =>
    mirror.Find(file) is { } path ? Results.File(path, "application/octet-stream", enableRangeProcessing: true) : Results.NotFound()).AllowAnonymous();

app.MapPost("/api/password", async (PasswordChange change, ClaimsPrincipal user) =>
{
    if (database == null) return Results.BadRequest(new[] { "در داده نمونه رمز عبور عوض نمی‌شود." });
    await Passwords.Change(AsUser(user.FindFirstValue(ClaimTypes.NameIdentifier)!, change.Old), change.New);
    return Results.Ok(true);
}).RequireRateLimiting("login");

app.MapGet("/api/lookups", (IReportStore store) => store.GetLookups());
app.MapGet("/api/reports", (DateOnly from, DateOnly to, IReportStore store) => store.GetDays(from, to));
app.MapGet("/api/reports/{date}", (DateOnly date, IReportStore store) => store.Get(date));
// As JSON: a bare string would go out as plain text.
app.MapGet("/api/reports/{date}/number", async (DateOnly date, IReportStore store) => Results.Json(await store.GetNumber(date)));
app.MapPut("/api/reports/{date}", async (DateOnly date, DailyReport report, IReportStore store) =>
{
    if (report.ReportDate != date) return Results.BadRequest(new[] { "تاریخ گزارش با نشانی درخواست یکی نیست." });
    if (Rules.Validate(report) is { Count: > 0 } errors) return Results.BadRequest(errors);
    return Results.Ok(await store.Save(report));
});

var tables = app.MapGroup("/api/tables/{table}").AddEndpointFilter((call, next) =>
{
    Registers.Find((string)call.HttpContext.Request.RouteValues["table"]!); // refuses any table that is not a register
    return next(call);
});
tables.MapGet("", (string table, string? search, int? skip, string? sort, IReportStore store) => store.GetRows(table, search ?? "", skip ?? 0, sort ?? ""));
tables.MapGet("/choices", (string table, IReportStore store) => store.GetChoices(table));
tables.MapPost("", async (string table, List<RowChange> changes, IReportStore store) =>
{
    if (Registers.Validate(Registers.Find(table), changes) is { Count: > 0 } errors) return Results.BadRequest(errors);
    await store.SaveRows(table, changes);
    return Results.Ok(true);
});

app.Run();

public partial class Program;
