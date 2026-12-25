using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using UniSchedule.Api;
using UniSchedule.Api.Admin;
using UniSchedule.Api.Auth;
using UniSchedule.Api.Data;
using UniSchedule.Api.Finals;
using UniSchedule.Api.Schedule;
using UniSchedule.Api.Students;
using UniSchedule.Api.Analytics;
using System.Diagnostics;
using UniSchedule.Api.Planner;
using UniSchedule.Api.Teachers;

var builder = WebApplication.CreateBuilder(args.FirstOrDefault() == Cli.CreateAdmin ? [] : args);
var config = builder.Configuration;

// ---- Storage: one SQLite file, data protection keys next to it ----
var dbPath = Path.GetFullPath(config["Data:Path"] ?? Path.Combine(builder.Environment.ContentRootPath, "app-data", "schedule.db"));
var dataDir = Path.GetDirectoryName(dbPath)!;
Directory.CreateDirectory(dataDir);
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite($"Data Source={dbPath}"));
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(config["Data:KeysPath"] ?? Path.Combine(dataDir, "keys")))
    .SetApplicationName("UniSchedule");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient<PlannerAiClient>(c => c.Timeout = TimeSpan.FromSeconds(270));
builder.Services.AddHostedService<PlannerAiWorker>();
builder.Services.AddSingleton<UsageBuffer>();
builder.Services.AddHostedService<UsageRetention>();
// Notifications: reminders before class and alerts when a class changes.
builder.Services.AddHttpClient("push", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<PushSender>();
if (!builder.Environment.IsEnvironment("Testing")) builder.Services.AddHostedService<NotificationWorker>();
// Outside APIs (timetable, student courses) that owners connect in the dashboard.
builder.Services.AddHttpClient<IConnectionFetcher, HttpConnectionFetcher>(c => c.Timeout = TimeSpan.FromSeconds(30))
    // The fetcher follows redirects itself, only on the same server, so a saved header value isn't sent elsewhere.
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
if (!builder.Environment.IsEnvironment("Testing")) builder.Services.AddHostedService<ConnectionScheduler>();
builder.Services.Configure<EmailOptions>(config.GetSection("Email"));
if (string.Equals(config["Email:Provider"], "resend", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddHttpClient<IEmailSender, ResendEmailSender>(c => c.Timeout = TimeSpan.FromSeconds(15));
else
    builder.Services.AddSingleton<IEmailSender, LogEmailSender>();

// ---- Sign-in: one cookie, roles checked against the database on each request ----
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "unischedule";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromDays(60);
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = Session.ValidateAsync;
        // An API: answer with status codes instead of redirecting to a login page.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
    });
builder.Services.AddAuthorizationBuilder()
    // Anyone signed in, except staff who still have to change their temporary password.
    .AddPolicy(Session.SignedInPolicy, p => p.RequireAuthenticatedUser().RequireAssertion(c => !c.User.HasClaim(x => x.Type == Session.MustChangeClaim)))
    .AddPolicy(Session.RepPolicy, p => p.RequireClaim(Session.RoleClaim, "owner", "batch-rep").RequireAssertion(c => !c.User.HasClaim(x => x.Type == Session.MustChangeClaim)))
    .AddPolicy(Session.StudentPolicy, p => p.RequireClaim(Session.KindClaim, "student"))
    // Staff with a temporary password may only change it.
    .AddPolicy(Session.StaffPolicy, p => p.RequireClaim(Session.RoleClaim, "owner", "rsa").RequireAssertion(c => !c.User.HasClaim(x => x.Type == Session.MustChangeClaim)))
    .AddPolicy(Session.OwnerPolicy, p => p.RequireClaim(Session.RoleClaim, "owner").RequireAssertion(c => !c.User.HasClaim(x => x.Type == Session.MustChangeClaim)));

SignInGuard.Register(builder.Services);
builder.Services.AddSingleton<WrongCodeLimiter>();
builder.Services.AddSingleton<TeacherCodeLimiter>();
builder.Services.AddSingleton<AuthEndpoints.AdminLoginTries>();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, ct) =>
        await ctx.HttpContext.Response.WriteAsJsonAsync(new { error = "Too many tries. Wait a minute and try again." }, ct);
    // Per client IP, per 5 minutes: only a flood guard. Everyone on campus Wi-Fi shares one IP, so the caps are high;
    // each university ID has its own tighter limits (see LoginCodes) and WrongCodeLimiter caps wrong codes per IP per hour.
    // RateLimits:RequestCode / RateLimits:Verify override the defaults.
    static RateLimitPartition<string> PerIp(HttpContext http, string key, int fallback) =>
        RateLimitPartition.GetFixedWindowLimiter(ClientAddress.Key(http), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = http.RequestServices.GetRequiredService<IConfiguration>().GetValue($"RateLimits:{key}", fallback),
            Window = TimeSpan.FromMinutes(5),
        });
    o.AddPolicy(AuthEndpoints.RequestCodeLimit, http => PerIp(http, "RequestCode", 1000));
    o.AddPolicy(AuthEndpoints.VerifyLimit, http => PerIp(http, "Verify", 2000));
    // Lower than the student cap: each request sends mail to a guessable staff mailbox. RateLimits:TeacherRequestCode overrides it.
    o.AddPolicy(AuthEndpoints.TeacherRequestCodeLimit, http => PerIp(http, "TeacherRequestCode", 60));
    o.AddPolicy(PublicTimetableEndpoints.Limit, http => PerIp(http, "PublicTimetable", 600));
});

// Behind Caddy on the Docker network: trust X-Forwarded-* only from there (private and loopback addresses), so a request
// that reaches the app any other way can't pick its own IP and slip past the per-IP rate limits.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    foreach (var net in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7" })
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
});
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = AdminEndpoints.MaxUploadBytes + 64 * 1024);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    await db.Database.MigrateAsync();
    if (args.FirstOrDefault() == Cli.CreateAdmin) return await Cli.RunCreateAdmin(db, args.Skip(1).ToArray());
    if (app.Environment.IsDevelopment()) await DevSeed.RunAsync(db, app.Environment, app.Logger);
}

app.UseForwardedHeaders();
app.UseDefaultFiles();
// The page is checked with the server on every visit (a cheap 304), so a deploy shows at once. The hashed scripts it
// loads keep the browser's usual caching.
var shell = new StaticFileOptions
{
    OnPrepareResponse = ctx => { if (ctx.File.Name == "index.html") ctx.Context.Response.Headers.CacheControl = "no-cache"; }
};
app.UseStaticFiles(shell);
app.UseRouting();
app.Use(async (http, next) =>
{
    var started = Stopwatch.GetTimestamp();
    var failed = false;
    try { await next(http); }
    catch when (!http.RequestAborted.IsCancellationRequested) { failed = true; throw; }
    finally
    {
        // Counted in memory only (written once a minute). A request the client walked away from isn't the server
        // failing, so it's left out rather than counted as an error.
        if (!http.RequestAborted.IsCancellationRequested) UsageAnalytics.Record(http, started, failed);
    }
});
// Another site (even a subdomain of ours) can't make a signed-in browser change things here.
app.Use(async (http, next) =>
{
    // Only the app's account-bound offline copy should outlive a schedule request.
    if (http.Request.Path.StartsWithSegments("/api")) http.Response.Headers.CacheControl = "no-store";
    if (CrossSite.IsForeign(http.Request))
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        await http.Response.WriteAsJsonAsync(new { error = "That request came from another site." });
        return;
    }
    await next(http);
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var api = app.MapGroup("/api");
api.MapGet("/health", () => Results.Ok(new { ok = true }));
api.MapAuth();
api.MapStudent();
api.MapFinals();
api.MapPersonal();
api.MapAdmin();
api.MapOwner();
api.MapFeedback();
api.MapTeacherAdmin();
api.MapSync();
api.MapConnections();
api.MapGroups();
api.MapFriends();
api.MapPublicTimetable();
api.MapUsageAnalytics();
api.MapCalendar();
api.MapFreeRooms();
api.MapDaysOff();
api.MapAbsences();
api.MapNotifications();
api.MapPlanner();
api.MapTeach();
api.MapTeacherPages();
api.Map("/{**rest}", () => Errors.NotFound());

// Client-side routes (/, /setup, /admin/...) all load the app.
app.MapFallbackToFile("index.html", shell);

app.Run();
return 0;

public partial class Program;
