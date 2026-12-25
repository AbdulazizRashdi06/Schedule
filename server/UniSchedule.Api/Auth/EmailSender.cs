using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;

namespace UniSchedule.Api.Auth;

public sealed class EmailOptions
{
    /// <summary>"log" (codes go to the server log) or "resend".</summary>
    public string Provider { get; set; } = "log";
    public string? ResendApiKey { get; set; }
    /// <summary>Sender, e.g. "Classy &lt;schedule@example.com&gt;". Its domain must be verified in Resend.</summary>
    public string? From { get; set; }
    /// <summary>One university ID selected by the operator, independent of the accounts in an incident.</summary>
    public string? SignInAlertStudentId { get; set; }
    internal string? SignInAlertAddress => StudentIds.Normalize(SignInAlertStudentId) is { } id ? StudentIds.EmailFor(id) : null;
}

public interface IEmailSender
{
    Task SendSignInCodeAsync(string email, string code, CancellationToken ct);

    /// <summary>Tells a staff address that was removed from Classy, in its own mailbox, that it can't sign in.
    /// Does nothing unless a sender implements it.</summary>
    Task SendCannotSignInAsync(string email, CancellationToken ct) => Task.CompletedTask;

    /// <summary>False keeps the delivery pending for the next retry. Never accepts an address from a login request.</summary>
    Task<bool> TrySendSignInAlertAsync(string title, string summary, DateTimeOffset at, int noticeId, CancellationToken ct);
}

/// <summary>No email provider configured: codes go to the server log (docker compose logs api).</summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> log) : IEmailSender
{
    public Task SendSignInCodeAsync(string email, string code, CancellationToken ct)
    {
        log.LogWarning("Sign-in code for {Email}: {Code}", email, code);
        return Task.CompletedTask;
    }

    public Task SendCannotSignInAsync(string email, CancellationToken ct)
    {
        log.LogWarning("Told {Email} it can't sign in (the address is blocked)", email);
        return Task.CompletedTask;
    }

    public Task<bool> TrySendSignInAlertAsync(string title, string summary, DateTimeOffset at, int noticeId, CancellationToken ct)
    {
        log.LogWarning("Classy security alert (log only) {Title}. {Summary}", title, summary);
        return Task.FromResult(true);
    }
}

/// <summary>Sends through Resend's HTTP API.</summary>
public sealed class ResendEmailSender(HttpClient http, IOptions<EmailOptions> options, ILogger<ResendEmailSender> log) : IEmailSender
{
    public async Task SendSignInCodeAsync(string email, string code, CancellationToken ct)
    {
        var text = $"Your Classy code is {code}\n\nIt expires in 10 minutes. If you didn't ask for it, ignore this email.";
        var html = $"""
            <div style="font-family:system-ui,sans-serif;max-width:420px;margin:auto;padding:24px">
              <p style="font-size:15px;color:#333">Your Classy sign-in code:</p>
              <p style="font-size:34px;font-weight:700;letter-spacing:8px;margin:12px 0">{code}</p>
              <p style="font-size:13px;color:#777">It expires in 10 minutes. If you didn't ask for it, ignore this email.</p>
            </div>
            """;
        await SendAsync(email, $"{code} is your Classy code", html, text, ct);
    }

    public Task SendCannotSignInAsync(string email, CancellationToken ct)
    {
        const string line = "This email can't sign in to Classy. Ask the Classy team.";
        const string why = "Someone asked for a Classy sign-in code for this address. If it wasn't you, ignore this email.";
        var html = $"""
            <div style="font-family:system-ui,sans-serif;max-width:420px;margin:auto;padding:24px">
              <p style="font-size:15px;color:#333">{line}</p>
              <p style="font-size:13px;color:#777">{why}</p>
            </div>
            """;
        return SendAsync(email, "Classy sign-in", html, $"{line}\n\n{why}", ct);
    }

    public async Task<bool> TrySendSignInAlertAsync(string title, string summary, DateTimeOffset at, int noticeId, CancellationToken ct)
    {
        // A deployment may have disabled email alerts since the notice was queued.
        if (options.Value.SignInAlertAddress is not { } email) return true;
        var when = at.ToOffset(TimeSpan.FromHours(4)).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + " Oman time";
        const string dashboard = "https://classy.om/admin";
        var text = $"{title}\n{when}\n\n{summary}\n\nReview Needs attention on the Classy dashboard.\n{dashboard}";
        var html = $"""
            <div style="font-family:system-ui,sans-serif;max-width:460px;margin:auto;background:#f8f3ea;color:#0b1957;padding:24px;border-radius:20px">
              <p style="margin:0;font-weight:700;color:#b42318">Classy security alert</p>
              <h1 style="font-size:23px;margin-bottom:6px">{WebUtility.HtmlEncode(title)}</h1>
              <p style="font-size:14px;color:#3a4675;margin-top:0">{when}</p>
              <p>{WebUtility.HtmlEncode(summary)}</p>
              <a href="{dashboard}" style="color:#0b1957;font-weight:700">Review Needs attention on the Classy dashboard</a>
            </div>
            """;
        // Reuse the same provider key if the worker restarts or a response gets lost.
        var key = $"classy-sign-in-{noticeId}-{at.ToUnixTimeMilliseconds()}";
        try
        {
            await SendAsync(email, $"Classy security alert · {title}", html, text, ct, key);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is EmailNotSentException or HttpRequestException or OperationCanceledException)
        {
            log.LogWarning("Sign-in alert {NoticeId} will retry while active ({ErrorType}).", noticeId, ex.GetType().Name);
            return false;
        }
    }

    async Task SendAsync(string email, string subject, string html, string text, CancellationToken ct, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(new { from = options.Value.From, to = new[] { email }, subject, html, text }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ResendApiKey);
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            // Provider errors may echo the destination or message.
            log.LogError("Resend refused an email with status {Status}.", (int)response.StatusCode);
            throw new EmailNotSentException();
        }
    }
}

public sealed class EmailNotSentException() : Exception("The email provider refused the message.");
