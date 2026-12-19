using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using UniSchedule.Api.Auth;
using UniSchedule.Api.Data;

namespace UniSchedule.Api.Students;

/// <summary>Friendship is independent of group membership. Only relationship IDs leave the server.</summary>
public static class FriendEndpoints
{
    public record ProfileBody(string? Alias, string? Pause);
    public record AliasBody(string? Alias, string? PreviousAlias);
    public record CampusBody(string? Kind, int Minutes);
    sealed record CampusView(string Kind, long Expires);
    public record RequestBody(string? Token);
    public record NicknameBody(string? Nickname);
    public record BlockBody(int[]? GroupIds);

    const string Pending = "pending", Accepted = "accepted", Blocked = "blocked";
    static readonly TimeSpan Oman = TimeSpan.FromHours(4);
    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
    static IDataProtector InviteProtector(IDataProtectionProvider protection, int studentId) =>
        protection.CreateProtector("Classy.ReusableFriendInvite.v1", studentId.ToString());
    static IResult InvalidInvite() => Errors.NotFound("This invitation isn't available. Ask for a new one.");
    static IResult InvalidAlias() => Errors.BadRequest("Use 3–8 English letters for your alias.");
    static string? ValidAlias(string? value) =>
        value?.Trim() is { Length: >= 3 and <= 8 } alias && alias.All(char.IsAsciiLetter) ? alias : null;

    // Whether a status is visible never depends on the timing of the cleanup worker.
    static CampusView? Active(CampusStatus? status, DateTimeOffset now) =>
        status is not null && status.ExpiresAt > now ? new(status.Kind, status.ExpiresAt.ToUnixTimeMilliseconds()) : null;

    // The preview and redemption use the same checks. Neither distinguishes expired,
    // blocked, already used, or self-invites. Never put the token in an API URL.
    static async Task<FriendProfile?> Inviter(AppDb db, int me, string? token, DateTimeOffset now, CancellationToken ct)
    {
        if (token is not { Length: 48 } || !token.All(char.IsAsciiHexDigit)) return null;
        var hash = Hash(token);
        var owner = await db.FriendProfiles.Include(p => p.ReusableInvite)
            .SingleOrDefaultAsync(x => x.InviteHash == hash && x.InviteExpiresAt > now, ct);
        if (owner is null || owner.StudentId == me) return null;
        var other = owner.StudentId;
        if (owner.ReusableInvite is not null &&
            await db.FriendInviteUses.AnyAsync(u => u.OwnerId == other && u.RequesterId == me, ct)) return null;
        var cutoff = now.AddDays(-14);
        var linked = await db.FriendLinks.AnyAsync(l => (l.State != Pending || l.CreatedAt > cutoff) &&
            ((l.SenderId == me && l.RecipientId == other) || (l.SenderId == other && l.RecipientId == me)), ct);
        return linked ? null : owner;
    }

    static IQueryable<FriendLink> Mine(AppDb db, int me, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-14);
        return db.FriendLinks.Where(l => (l.SenderId == me || (l.RecipientId == me && l.State != Blocked))
            && (l.State != Pending || l.CreatedAt > cutoff));
    }

    static IQueryable<StudyGroup> SharedGroups(AppDb db, int me, int other) =>
        db.StudyGroups.Where(g => g.Members.Any(m => m.StudentId == me) && g.Members.Any(m => m.StudentId == other));

    // An unapproved invite link must not allow its holder to discover the inviter's groups.
    static Task<FriendLink?> Blockable(AppDb db, int me, int id, DateTimeOffset now, CancellationToken ct) =>
        Mine(db, me, now).SingleOrDefaultAsync(l => l.Id == id &&
            (l.State == Accepted || (l.State == Pending && l.RecipientId == me)), ct);

    public static void MapFriends(this RouteGroupBuilder api)
    {
        var friends = api.MapGroup("/me/friends").RequireAuthorization(Session.StudentPolicy);
        friends.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (HttpMethods.IsGet(http.Request.Method) || http.Request.Path == "/api/me/friends/invite/preview")
                return await next(context);

            // SQLite takes a write lock before the first read. In particular two people cannot
            // redeem a single invitation, and a concurrent join cannot race a confirmed block.
            var db = http.RequestServices.GetRequiredService<AppDb>();
            var ct = http.RequestAborted;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await next(context);
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return result;
        });

        friends.MapGet("", async (HttpContext http, AppDb db, TimeProvider clock, IConfiguration config, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var now = clock.GetUtcNow();
            var profile = await db.FriendProfiles.Include(p => p.CampusStatus).Include(p => p.ReusableInvite)
                .SingleOrDefaultAsync(p => p.StudentId == me, ct);
            var setupDone = await db.Students.AnyAsync(s => s.Id == me && s.SetupStep == "done" &&
                s.SetupCompletedAt != null && db.Semesters.Any(sem => sem.IsCurrent && sem.Id == s.SetupSemesterId), ct);
            var pause = profile?.PausedUntil is { } until && until > now
                ? until.Year == 9999 ? "always" : "today"
                : "off";
            var links = await (from link in Mine(db, me, now)
                               join other in db.FriendProfiles on (link.SenderId == me ? link.RecipientId : link.SenderId) equals other.StudentId
                               orderby link.Id descending
                               select new { link, other.StudentId, other.Alias, other.PausedUntil, other.CampusStatus }).ToListAsync(ct);
            var visible = links.Where(x => x.link.State == Accepted && !(x.PausedUntil > now)).Select(x => x.StudentId).ToArray();
            Dictionary<int, FriendBreaks.Window> breaks = pause == "off" && visible.Length > 0
                ? await FriendBreaks.ForAsync(db, me, visible, clock, config, ct) : [];
            var asOf = clock.GetUtcNow();
            return Results.Ok(new
            {
                alias = profile?.Alias,
                setupDone,
                serverNow = asOf.ToUnixTimeMilliseconds(),
                campus = pause == "off" ? Active(profile?.CampusStatus, asOf) : null,
                minute = (int)now.ToOffset(Oman).TimeOfDay.TotalMinutes,
                inviteExpires = profile?.InviteExpiresAt is { } expires && expires > asOf ? expires.ToUnixTimeMilliseconds() : (long?)null,
                inviteReusable = profile?.ReusableInvite is not null && profile.InviteExpiresAt > asOf,
                pause,
                friends = links.Where(x => x.link.State == Accepted).Select(x => new
                {
                    x.link.Id, x.Alias,
                    nickname = x.link.SenderId == me ? x.link.SenderNickname : x.link.RecipientNickname,
                    campus = pause == "off" && !(x.PausedUntil > now) ? Active(x.CampusStatus, asOf) : null,
                    sharedBreak = breaks.GetValueOrDefault(x.StudentId)
                }),
                incoming = links.Where(x => x.link.State == Pending && x.link.RecipientId == me).Select(x => new { x.link.Id, x.Alias }),
                outgoing = links.Where(x => x.link.State == Pending && x.link.SenderId == me).Select(x => new { x.link.Id, x.Alias }),
                blocked = links.Where(x => x.link.State == Blocked).Select(x => new { x.link.Id, x.Alias })
            });
        });

        friends.MapPut("/profile", async (ProfileBody body, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var alias = ValidAlias(body.Alias);
            if (body.Alias is not null && alias is null) return InvalidAlias();
            if (body.Pause is not ("off" or "today" or "always")) return Errors.BadRequest("Choose a sharing setting.");
            var me = http.User.Id();
            var profile = await db.FriendProfiles.FindAsync([me], ct);
            if (profile is null)
            {
                if (alias is null) return InvalidAlias();
                profile = new FriendProfile { StudentId = me, Alias = alias };
                db.FriendProfiles.Add(profile);
            }
            // Older tabs also send an alias with every pause change. Don't undo a newer rename.
            profile.PausedUntil = body.Pause switch
            {
                "always" => DateTimeOffset.MaxValue,
                "today" => new DateTimeOffset(clock.GetUtcNow().ToOffset(Oman).Date.AddDays(1), Oman).ToUniversalTime(),
                _ => null
            };
            // Going invisible permanently ends this status, even if sharing resumes before its expiry.
            if (profile.PausedUntil is not null)
                await db.CampusStatuses.Where(s => s.StudentId == me).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        friends.MapPut("/alias", async (AliasBody body, HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var alias = ValidAlias(body.Alias);
            if (alias is null) return InvalidAlias();
            var profile = await db.FriendProfiles.FindAsync([http.User.Id()], ct);
            if (profile is null) return Errors.Conflict("Choose an alias first.");
            if (profile.Alias != body.PreviousAlias)
                return Errors.Conflict("Your alias changed on another screen. Check it and try again.");
            // This write must never turn off Invisible mode or affect an active status or invitation.
            profile.Alias = alias;
            return Results.NoContent();
        });

        friends.MapPut("/campus", async (CampusBody body, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            if (body.Kind is not ("coffee" or "study" or "lunch" or "chill"))
                return Errors.BadRequest("Choose a Campus Mode status.");
            if (body.Minutes is not (30 or 60 or 120))
                return Errors.BadRequest("Choose 30 minutes, 1 hour or 2 hours.");

            var me = http.User.Id();
            var profile = await db.FriendProfiles.Include(p => p.CampusStatus).SingleOrDefaultAsync(p => p.StudentId == me, ct);
            if (profile is null) return Errors.Conflict("Choose an alias first.");
            var now = clock.GetUtcNow();
            if (profile.PausedUntil > now) return Errors.Conflict("Turn off Invisible mode to share a status.");
            profile.CampusStatus ??= new CampusStatus { StudentId = me };
            profile.CampusStatus.Kind = body.Kind;
            profile.CampusStatus.ExpiresAt = now.AddMinutes(body.Minutes);
            return Results.NoContent();
        });

        friends.MapDelete("/campus", async (HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var me = http.User.Id();
            await db.CampusStatuses.Where(s => s.StudentId == me).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        friends.MapPost("/invite", async (bool? reusable, HttpContext http, AppDb db, IDataProtectionProvider protection,
            TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var profile = await db.FriendProfiles.FindAsync([me], ct);
            if (profile is null) return Errors.Conflict("Choose an alias first.");
            // Exactly one active link. Replacing it also forgets who used the old one.
            await db.ReusableInvites.Where(i => i.StudentId == me).ExecuteDeleteAsync(ct);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            profile.InviteHash = Hash(token);
            profile.InviteExpiresAt = clock.GetUtcNow().AddDays(1);
            if (reusable == true)
                profile.ReusableInvite = new ReusableInvite { StudentId = me, ProtectedToken = InviteProtector(protection, me).Protect(token) };
            return Results.Ok(new { token, expires = profile.InviteExpiresAt.Value.ToUnixTimeMilliseconds(), reusable = reusable == true });
        });

        // Only the owner can reopen a reusable code. Never put the token in the polling response.
        friends.MapGet("/invite", async (HttpContext http, AppDb db, IDataProtectionProvider protection,
            TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var profile = await db.FriendProfiles.Include(p => p.ReusableInvite).SingleOrDefaultAsync(p => p.StudentId == me, ct);
            if (profile?.ReusableInvite is null || profile.InviteExpiresAt is not { } expires || expires <= clock.GetUtcNow())
                return InvalidInvite();
            string token;
            try { token = InviteProtector(protection, me).Unprotect(profile.ReusableInvite.ProtectedToken); }
            catch (CryptographicException) { return InvalidInvite(); }
            if (profile.InviteHash != Hash(token)) return InvalidInvite();
            return Results.Ok(new { token, expires = expires.ToUnixTimeMilliseconds(), reusable = true });
        });

        friends.MapDelete("/invite", async (HttpContext http, AppDb db, CancellationToken ct) =>
        {
            var profile = await db.FriendProfiles.FindAsync([http.User.Id()], ct);
            if (profile is null) return Errors.NotFound();
            await db.ReusableInvites.Where(i => i.StudentId == profile.StudentId).ExecuteDeleteAsync(ct);
            profile.InviteHash = null;
            profile.InviteExpiresAt = null;
            return Results.NoContent();
        });

        friends.MapPost("/invite/preview", async (RequestBody body, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var owner = await Inviter(db, http.User.Id(), body.Token, clock.GetUtcNow(), ct);
            return owner is null ? InvalidInvite() : Results.Ok(new { owner.Alias });
        });

        friends.MapPost("/request", async (RequestBody body, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            if (!await db.FriendProfiles.AnyAsync(x => x.StudentId == me, ct)) return Errors.Conflict("Choose an alias first.");
            var now = clock.GetUtcNow();
            var owner = await Inviter(db, me, body.Token, now, ct);
            if (owner is null) return InvalidInvite();
            var other = owner.StudentId;
            var cutoff = now.AddDays(-14);
            await db.FriendLinks.Where(l => l.State == Pending && l.CreatedAt <= cutoff).ExecuteDeleteAsync(ct);
            if (owner.ReusableInvite is not null)
                db.FriendInviteUses.Add(new FriendInviteUse { OwnerId = other, RequesterId = me });
            else
            {
                owner.InviteHash = null;
                owner.InviteExpiresAt = null;
            }
            db.FriendLinks.Add(new FriendLink { SenderId = me, RecipientId = other, State = Pending, CreatedAt = now });
            return Results.NoContent();
        });

        friends.MapPost("/{id:int}/accept", async (int id, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var link = await Mine(db, me, clock.GetUtcNow()).SingleOrDefaultAsync(l =>
                l.Id == id && l.State == Pending && l.RecipientId == me, ct);
            if (link is null) return Errors.NotFound();
            link.State = Accepted;
            return Results.NoContent();
        });

        friends.MapPut("/{id:int}/nickname", async (int id, NicknameBody body, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var link = await Mine(db, me, clock.GetUtcNow()).SingleOrDefaultAsync(l => l.Id == id && l.State == Accepted, ct);
            if (link is null) return Errors.NotFound();
            var name = body.Nickname?.Trim();
            if (string.IsNullOrEmpty(name)) name = null;
            else if (name.Length > 30 || name.Any(char.IsControl)) return Errors.BadRequest("Use up to 30 characters for a nickname.");
            if (link.SenderId == me) link.SenderNickname = name;
            else link.RecipientNickname = name;
            return Results.NoContent();
        });

        friends.MapDelete("/{id:int}", async (int id, string state, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var link = await Mine(db, http.User.Id(), clock.GetUtcNow()).SingleOrDefaultAsync(l => l.Id == id, ct);
            if (link is null) return Errors.NotFound();
            // A stale Cancel or Remove in a second tab must never silently undo a block.
            if (link.State != state) return Errors.Conflict("This connection has changed. Refresh and try again.");
            db.FriendLinks.Remove(link);
            return Results.NoContent();
        });

        friends.MapGet("/{id:int}/overlap", async (int id, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var link = await Blockable(db, me, id, clock.GetUtcNow(), ct);
            if (link is null) return Errors.NotFound();
            var other = link.SenderId == me ? link.RecipientId : link.SenderId;
            var groups = await SharedGroups(db, me, other).OrderBy(g => g.Name).Select(g => new { g.Id, g.Name }).ToListAsync(ct);
            return Results.Ok(new { groups });
        });

        friends.MapPost("/{id:int}/block", async (int id, BlockBody body, HttpContext http, AppDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var me = http.User.Id();
            var link = await Blockable(db, me, id, clock.GetUtcNow(), ct);
            if (link is null) return Errors.NotFound();
            var other = link.SenderId == me ? link.RecipientId : link.SenderId;
            var groups = await SharedGroups(db, me, other).Select(g => g.Id).ToListAsync(ct);
            if (body.GroupIds is null || !groups.Order().SequenceEqual(body.GroupIds.Order()))
                return Errors.Conflict("Your shared groups changed. Review them again before blocking.");
            if (groups.Count > 0)
                await db.GroupMembers.Where(m => m.StudentId == me && groups.Contains(m.GroupId)).ExecuteDeleteAsync(ct);
            link.State = Blocked;
            link.SenderId = me;
            link.RecipientId = other;
            link.SenderNickname = link.RecipientNickname = null;
            return Results.NoContent();
        });
    }
}
