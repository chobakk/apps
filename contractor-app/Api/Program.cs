using System.Security.Claims;
using System.Threading.RateLimiting;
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
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.RespectNullableAnnotations = Rules.Json.RespectNullableAnnotations);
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

var app = builder.Build();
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

app.MapPost("/api/login", async (Login login) =>
{
    string? contractor = null;
    if (database == null)
    {
        if (login is not { UserId: "demo", Password: "demo" }) return Results.Unauthorized();
    }
    else
    {
        // Passwords brought over from the old system can be shorter; those work in the office only, not from the internet.
        if (login.UserId.Trim() == "" || login.Password.Length < 8) return Results.Unauthorized();
        // SQL Server checks the password. Not pooled: a pooled connection would still open after the user was blocked.
        var asUser = new SqlConnectionStringBuilder(database) { IntegratedSecurity = false, UserID = login.UserId, Password = login.Password, Pooling = false };
        if (await SqlStore.Login(asUser.ConnectionString, allowAdmin: false) is not { } office) return Results.Unauthorized();
        if (!office && (contractor = await SqlStore.ContractorOf(database, login.UserId)) == "") return Results.BadRequest(new[] { "نام کاربری شما به هیچ پیمانکاری وصل نیست. از دفتر بخواهید آن را تنظیم کند." });
    }
    var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, login.UserId), contractor == null ? new(ClaimTypes.Role, "office") : new("contractor", contractor)], BearerTokenDefaults.AuthenticationScheme);
    return Results.SignIn(new ClaimsPrincipal(identity));
}).AllowAnonymous().RequireRateLimiting("login");

app.MapGet("/api/lookups", (IReportStore store) => store.GetLookups());
app.MapGet("/api/reports", (DateOnly from, DateOnly to, IReportStore store) => store.GetDays(from, to));
app.MapGet("/api/reports/{date}", (DateOnly date, IReportStore store) => store.Get(date));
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
tables.MapGet("", (string table, string? search, int? skip, IReportStore store) => store.GetRows(table, search ?? "", skip ?? 0));
tables.MapGet("/choices", (string table, IReportStore store) => store.GetChoices(table));
tables.MapPost("", async (string table, List<RowChange> changes, IReportStore store) =>
{
    if (Registers.Validate(Registers.Find(table), changes) is { Count: > 0 } errors) return Results.BadRequest(errors);
    await store.SaveRows(table, changes);
    return Results.Ok(true);
});

app.Run();

public partial class Program;
