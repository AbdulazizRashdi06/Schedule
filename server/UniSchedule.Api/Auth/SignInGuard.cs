using System.Security.Cryptography;
using Altcha;
using Altcha.AspNetCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UniSchedule.Api.Data;
using UniSchedule.Api.Teachers;

namespace UniSchedule.Api.Auth;

/// <summary>One per request. Never replaces a rate limit, a password check or an emailed code.</summary>
internal sealed class SignInGuard(SignInActivity activity, IAltchaService captcha, AppDb db,
    IOptions<EmailOptions> email, ILogger<SignInGuard> logger)
{
    public const string NoticeKind = "mass-sign-in";
    static readonly object Binding = new();
    SignInSource? source;

    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<SignInActivity>();
        services.AddScoped<SignInGuard>();
        // No external service or deployment secrets. Restarting discards both keys and the local replay store.
        services.AddAltcha(o =>
        {
            o.HmacSignatureSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            o.HmacKeySignatureSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            o.Challenge.Expires = TimeSpan.FromMinutes(2);
            // Keep the checkbox usable on phones. The existing hard caps still apply to every request.
            o.Challenge.CounterMin = 1200;
            o.Challenge.CounterMax = 2400;
            o.ReplayProtection = true;
            o.ConfigureChallenge = (http, challenge) =>
                challenge.Data = new Dictionary<string, object?> { ["binding"] = http?.Items[Binding] };
        });
    }

    public async Task<IResult?> CheckAsync(HttpContext http, SignInArea area, string account, bool trusted, string? proof)
    {
        if (trusted) return null;
        var browser = SignInCookies.ExistingLoginClient(http);
        // The first code request sets the browser cookie itself. Dashboard logins have no code request.
        if (browser is null && area == SignInArea.Dashboard) browser = SignInCookies.LoginClient(http);
        var attempt = new SignInSource(area, browser ?? "", ClientAddress.Key(http), activity.Fingerprint(account));
        source = attempt;
        if (browser is null || !activity.NeedsCheck(attempt)) return null;

        // Sign an opaque context. A proof is for one browser, network, action and destination only.
        var binding = activity.Fingerprint($"{browser}|{attempt.Network}|{http.Request.Path}|{attempt.Target}");
        if (proof is { Length: > 0 and <= 2048 })
        {
            var result = await captcha.VerifyAsync(proof, null, http.RequestAborted);
            if (result.Verified && result.Payload?.Challenge?.Parameters.Data is { } data &&
                data.TryGetValue("binding", out var value) && value.GetString() == binding)
                return null;
        }

        http.Items[Binding] = binding;
        http.Response.Headers.CacheControl = "no-store";
        var challenge = captcha.CreateChallenge(http);
        return Results.Json(new { error = "Complete the security check to continue.", captcha = challenge },
            AltchaJson.SerializerOptions, statusCode: StatusCodes.Status403Forbidden);
    }

    public async Task RecordAsync(SignInEvent outcome, string? issuedTo = null)
    {
        if (source is not { } attempt) return;
        if (issuedTo is not null) attempt = attempt with { Browser = issuedTo };
        if (attempt.Browser.Length == 0 || activity.Record(attempt, outcome) is not { } alert) return;

        // Reuse Classy's durable staff outbox. The activity lock admits one writer per area per hour.
        var tag = $"{NoticeKind}-{alert.Area}";
        logger.LogWarning("Unusual {Area} sign-ins: {Summary}", alert.Area, alert.Body);
        try
        {
            if (await db.TeachNotices.AnyAsync(n => n.Kind == NoticeKind && n.Tag == tag && n.ExpiresAt > alert.At,
                    CancellationToken.None)) return;
            TeachNotice Notice(string audience) => new()
            {
                Audience = audience, Kind = NoticeKind, Tag = tag, CreatedAt = alert.At,
                ExpiresAt = alert.At + SignInActivity.Cooldown, Title = alert.Title, Body = alert.Body, Url = "/admin",
            };
            // Queue both in one transaction with independent delivery claims. No network I/O on sign-in.
            db.TeachNotices.Add(Notice(TeachNotice.Staff));
            if (email.Value.SignInAlertAddress is not null) db.TeachNotices.Add(Notice(TeachNotice.AlertMail));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is DbUpdateException or System.Data.Common.DbException)
        {
            // A problem delivering the alert must never change a sign-in decision.
            logger.LogError("Could not queue the {Area} sign-in alert ({ErrorType}).", alert.Area, e.GetType().Name);
        }
    }
}
