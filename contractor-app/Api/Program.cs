using System.Security.Claims;
using System.Threading.RateLimiting;
using ContractorApp.Core;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<IReportStore>(new SampleStore(DateOnly.FromDateTime(DateTime.Today)));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.RespectNullableAnnotations = Rules.Json.RespectNullableAnnotations);
builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme).AddBearerToken(o => o.BearerTokenExpiration = TimeSpan.FromHours(12));
builder.Services.AddAuthorization(o => o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

// shortcut: one made-up user (demo / demo), read Tbl_AppUsers instead when the SQL Server store is added.
var hasher = new PasswordHasher<string>();
var users = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["demo"] = hasher.HashPassword("", "demo") };
var nobody = hasher.HashPassword("", Guid.NewGuid().ToString());

var app = builder.Build();
app.UseRateLimiter();

app.MapPost("/api/login", (Login login) =>
{
    // An unknown user costs the same time as a wrong password, so names cannot be guessed from the delay.
    var hash = users.GetValueOrDefault(login.UserId, nobody);
    if (hasher.VerifyHashedPassword("", hash, login.Password) == PasswordVerificationResult.Failed) return Results.Unauthorized();
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, login.UserId)], BearerTokenDefaults.AuthenticationScheme);
    return Results.SignIn(new ClaimsPrincipal(identity));
}).AllowAnonymous().RequireRateLimiting("login");

app.MapGet("/api/lookups", (IReportStore store) => store.GetLookups());
app.MapGet("/api/reports", (DateOnly from, DateOnly to, IReportStore store) => store.GetDays(from, to));
app.MapGet("/api/reports/{date}", (DateOnly date, IReportStore store) => store.Get(date));
app.MapPut("/api/reports/{date}", async (DateOnly date, DailyReport report, IReportStore store) =>
{
    if (report.ReportDate != date) return Results.BadRequest(new[] { "تاریخ گزارش با نشانی درخواست یکی نیست." });
    if (Rules.Validate(report) is { Count: > 0 } errors) return Results.BadRequest(errors);
    try { return Results.Ok(await store.Save(report)); }
    catch (ConflictException) { return Results.Conflict(); }
});

app.Run();

public partial class Program;
