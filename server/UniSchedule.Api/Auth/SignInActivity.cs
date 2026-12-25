using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace UniSchedule.Api.Auth;

internal enum SignInArea { Student, Teacher, Dashboard }
internal enum SignInEvent { CodeSent, Wrong, Success }
internal readonly record struct SignInSource(SignInArea Area, string Browser, string Network, string Target);

/// <summary>
/// Short, bounded histories for the single Classy instance. A high volume of visits or an IP shared by
/// lots of users is never enough. Count only sent codes and completed credential checks on unfamiliar devices.
/// </summary>
internal sealed class SignInActivity(TimeProvider clock) : IDisposable
{
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan Cooldown = TimeSpan.FromHours(1);
    internal const int BrowserFailures = 15, BrowserTargets = 5, MailTargets = 40;
    const int MaxEvents = 128;

    readonly Lock gate = new();
    readonly MemoryCache histories = new(new MemoryCacheOptions { SizeLimit = 20_000 });
    readonly Dictionary<SignInArea, DateTimeOffset> lastAlert = [];
    readonly byte[] secret = RandomNumberGenerator.GetBytes(32);

    // The random key lasts only as long as the counters. Never store addresses, names or student IDs in alerts.
    internal string Fingerprint(string value) =>
        Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(value)));

    internal sealed record Alert(SignInArea Area, string Scope, int Count, int Targets, bool Mail, DateTimeOffset At)
    {
        public string Title => $"Unusual {Area.ToString().ToLowerInvariant()} sign-in activity";
        public string Body => Mail
            ? $"One browser requested codes for {Targets} different accounts within five minutes."
            : $"{Count} failed sign-ins across {Targets} different accounts from one {Scope} within five minutes.";
    }

    readonly record struct Sample(DateTimeOffset At, string Target, SignInEvent Event);
    readonly record struct Bucket(SignInArea Area, bool Network, string Key);
    readonly record struct Counts(int Wrong, int Targets, int Success, int MailTargets)
    {
        // A classroom making occasional mistakes, a single locked account or a burst of successful logins
        // should not cause a check. The mail-only signal requires many *different* destinations.
        public bool BrowserAlarm => Wrong >= BrowserFailures && Targets >= BrowserTargets && Wrong >= 9 * Success;
        public bool MailAlarm => MailTargets >= SignInActivity.MailTargets && Success == 0;

        // Require overwhelming failure across many accounts. Teacher sign-ins already have a lower hard limit.
        public bool NetworkAlarm(SignInArea area) =>
            Wrong >= (area == SignInArea.Teacher ? 25 : 60) && Targets >= (area == SignInArea.Teacher ? 8 : 15) && Wrong >= 19 * Success;
    }

    // Called only under gate. Expiry uses the same clock as the rest of sign-in, including in tests.
    Counts Read(Bucket bucket, DateTimeOffset now, Sample? add = null)
    {
        if (!histories.TryGetValue(bucket, out List<Sample>? items) || items is null)
        {
            if (add is null) return default;
            items = [];
            histories.Set(bucket, items, new MemoryCacheEntryOptions { Size = 1, SlidingExpiration = Window });
        }
        items.RemoveAll(x => x.At <= now - Window);
        if (add is { } sample)
        {
            if (items.Count >= MaxEvents) items.RemoveAt(0);
            items.Add(sample);
        }
        int wrong = 0, success = 0, sent = 0;
        foreach (var s in items)
        {
            if (s.Event == SignInEvent.Wrong) wrong++;
            else if (s.Event == SignInEvent.Success) success++;
            else sent++;
        }
        int Distinct(SignInEvent kind) => items.Where(x => x.Event == kind).Select(x => x.Target).Distinct().Count();
        return new(wrong, wrong >= 4 ? Distinct(SignInEvent.Wrong) : 0, success,
            sent >= MailTargets && success == 0 ? Distinct(SignInEvent.CodeSent) : 0);
    }

    public bool NeedsCheck(SignInSource source)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var browser = Read(new(source.Area, false, source.Browser), now);
            if (browser.BrowserAlarm || browser.MailAlarm) return true;
            // Even during a network-wide incident, leave unrelated people on campus Wi-Fi alone.
            return browser.Wrong >= 4 && browser.Targets >= 2 && browser.Success == 0 &&
                Read(new(source.Area, true, source.Network), now).NetworkAlarm(source.Area);
        }
    }

    public Alert? Record(SignInSource source, SignInEvent outcome)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var sample = new Sample(now, source.Target, outcome);
            var browser = Read(new(source.Area, false, source.Browser), now, sample);
            var network = outcome == SignInEvent.CodeSent || source.Network == "unknown"
                ? default : Read(new(source.Area, true, source.Network), now, sample);
            if (outcome == SignInEvent.Success ||
                lastAlert.TryGetValue(source.Area, out var last) && now - last < Cooldown) return null;

            Alert? alert = browser.BrowserAlarm
                ? new(source.Area, "browser", browser.Wrong, browser.Targets, false, now)
                : browser.MailAlarm
                    ? new(source.Area, "browser", browser.MailTargets, browser.MailTargets, true, now)
                    : network.NetworkAlarm(source.Area)
                        ? new(source.Area, "network", network.Wrong, network.Targets, false, now)
                        : null;
            if (alert is not null) lastAlert[source.Area] = now;
            return alert;
        }
    }

    public void Dispose() => histories.Dispose();
}
