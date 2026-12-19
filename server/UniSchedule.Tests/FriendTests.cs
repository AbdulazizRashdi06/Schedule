using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UniSchedule.Api.Data;

namespace UniSchedule.Tests;

public class FriendTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    const string Root = "/api/me/friends";
    static async Task<JsonElement> Read(HttpResponseMessage response) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    static Task<JsonElement> List(HttpClient c) => c.GetFromJsonAsync<JsonElement>(Root);

    async Task<HttpClient> Student(string universityId, HttpClient? browser = null)
    {
        var c = browser ?? factory.Client();
        var code = (await Read(await c.PostAsJsonAsync("/api/auth/request-code", new { universityId }))).GetProperty("testCode").GetString();
        (await c.PostAsJsonAsync("/api/auth/verify", new { universityId, code })).EnsureSuccessStatusCode();
        (await c.PutAsJsonAsync(Root + "/profile", new { alias = "Ash", pause = "off" })).EnsureSuccessStatusCode();
        return c;
    }

    static async Task<string> Invite(HttpClient c) =>
        (await Read(await c.PostAsync(Root + "/invite", null))).GetProperty("token").GetString()!;
    static Task<HttpResponseMessage> Request(HttpClient c, string token) => c.PostAsJsonAsync(Root + "/request", new { token });

    [Fact]
    public async Task Single_use_mutual_approval_and_private_names()
    {
        var a = await Student("25-9011");
        var b = await Student("25-9012");
        var outsider = await Student("25-9013");
        foreach (var alias in new[] { "ab", "abcdefghi", "abc1", "Éve" })
            Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(Root + "/profile", new { alias, pause = "off" })).StatusCode);
        var old = await Invite(a);
        var token = await Invite(a);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(b, old)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(a, token)).StatusCode);
        (await Request(b, token)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await Request(outsider, token)).StatusCode);
        var inbox = await List(a);
        Assert.Empty(inbox.GetProperty("friends").EnumerateArray());
        var id = inbox.GetProperty("incoming")[0].GetProperty("id").GetInt32();
        var path = $"{Root}/{id}";
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync(path + "/accept", null)).StatusCode);
        (await a.PostAsync(path + "/accept", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.DeleteAsync(path + "?state=accepted")).StatusCode);
        (await a.PutAsJsonAsync(path + "/nickname", new { nickname = "Local" })).EnsureSuccessStatusCode();
        Assert.Equal("Local", (await List(a)).GetProperty("friends")[0].GetProperty("nickname").GetString());
        Assert.Null((await List(b)).GetProperty("friends")[0].GetProperty("nickname").GetString());
        (await a.PutAsJsonAsync(Root + "/profile", new { alias = "Ash", pause = "always" })).EnsureSuccessStatusCode();
        Assert.Equal("always", (await List(a)).GetProperty("pause").GetString());
        (await b.DeleteAsync(path + "?state=accepted")).EnsureSuccessStatusCode();
        Assert.Empty((await List(a)).GetProperty("friends").EnumerateArray());
    }

    [Fact]
    public async Task Block_requires_exact_confirmation_and_forbids_group_reentry_either_way()
    {
        var a = await Student("25-9021");
        var b = await Student("25-9022");
        var car = await Read(await b.PostAsJsonAsync("/api/me/groups", new { name = "Car", kind = "car", displayName = "One" }));
        var groupId = car.GetProperty("id").GetInt32();
        static string Url(JsonElement group) => "/api/groups/invite/" + group.GetProperty("inviteCode").GetString();
        var join = new { displayName = "Two" };
        (await a.PostAsJsonAsync(Url(car) + "/join", join)).EnsureSuccessStatusCode();
        Assert.Empty((await List(a)).GetProperty("friends").EnumerateArray());
        (await Request(b, await Invite(a))).EnsureSuccessStatusCode();
        var id = (await List(a)).GetProperty("incoming")[0].GetProperty("id").GetInt32();
        var path = $"{Root}/{id}";
        (await a.PostAsync(path + "/accept", null)).EnsureSuccessStatusCode();
        var overlap = await Read(await a.GetAsync(path + "/overlap"));
        Assert.Equal(groupId, overlap.GetProperty("groups")[0].GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync(path + "/block", new { groupIds = Array.Empty<int>() })).StatusCode);
        (await a.GetAsync($"/api/me/groups/{groupId}")).EnsureSuccessStatusCode();
        (await a.PostAsJsonAsync(path + "/block", new { groupIds = new[] { groupId } })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/api/me/groups/{groupId}")).StatusCode);
        (await b.GetAsync($"/api/me/groups/{groupId}/rides")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync(path + "?state=accepted")).StatusCode);
        var blockedToken = await Invite(a);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsJsonAsync(Root + "/invite/preview", new { token = blockedToken })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(b, blockedToken)).StatusCode);
        var other = await Read(await a.PostAsJsonAsync("/api/me/groups", new { name = "Study", kind = "friends", displayName = "Two" }));
        foreach (var (client, group) in new[] { (a, car), (b, other) })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url(group))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Url(group) + "/join", join)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await a.DeleteAsync(path + "?state=accepted")).StatusCode);
        (await a.DeleteAsync(path + "?state=blocked")).EnsureSuccessStatusCode();
        Assert.Empty((await List(b)).GetProperty("friends").EnumerateArray());
        (await a.GetAsync(Url(car))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Expired_and_concurrently_redeemed_invites_and_account_cleanup()
    {
        var a = await Student("25-9031");
        var b = await Student("25-9032");
        var c = await Student("25-9033");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var owner = await db.Students.Where(s => s.UniversityId == "25-9031").Select(s => s.Id).SingleAsync();
        var token = await Invite(a);
        await db.FriendProfiles.Where(p => p.StudentId == owner)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.InviteExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.NotFound, (await Request(b, token)).StatusCode);
        token = await Invite(a);
        var responses = await Task.WhenAll(Request(b, token), Request(c, token));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NotFound);
        Assert.Single((await List(a)).GetProperty("incoming").EnumerateArray());
        await db.Students.Where(s => s.Id == owner).ExecuteDeleteAsync();
        Assert.False(await db.FriendProfiles.AnyAsync(p => p.StudentId == owner));
        Assert.False(await db.FriendLinks.AnyAsync(l => l.SenderId == owner || l.RecipientId == owner));
    }

    [Fact]
    public async Task Preview_reveals_only_the_alias_and_does_not_consume_the_link()
    {
        var a = await Student("25-9041");
        var b = await Student("25-9042");
        var token = await Invite(a);
        Task<HttpResponseMessage> Preview() => b.PostAsJsonAsync(Root + "/invite/preview", new { token });
        var response = await Preview();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var preview = await Read(response);
        Assert.Single(preview.EnumerateObject());
        Assert.Equal("Ash", preview.GetProperty("alias").GetString());
        Assert.Empty((await List(a)).GetProperty("incoming").EnumerateArray());
        Assert.True((await List(a)).GetProperty("inviteExpires").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        (await a.DeleteAsync(Root + "/invite")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await Preview()).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(b, token)).StatusCode);
        token = await Invite(a);
        (await Preview()).EnsureSuccessStatusCode();
        (await Request(b, token)).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await List(a)).GetProperty("inviteExpires").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await Preview()).StatusCode);
    }

    [Fact]
    public async Task Only_the_shared_gap_is_visible_and_invisible_mode_lasts_until_Oman_midnight()
    {
        using var app = new ClockedApi();
        var now = app.Time.GetUtcNow();
        // Move forward so the test client's real-time cookie jar accepts the sign-in cookies.
        var before = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1).AddHours(7.5), TimeSpan.Zero);
        var today = DateOnly.FromDateTime(before.UtcDateTime);
        var sunday = today.AddDays(-(int)today.DayOfWeek);
        app.Time.Advance(before - now);
        var a = await Student("25-9051", app.Browser());
        var b = await Student("25-9052", app.Browser());
        await app.Db(async db =>
        {
            var semester = new Semester { IsCurrent = true, Week1Start = sunday, LastWeek = 12 };
            var course = new Course { Semester = semester, Code = "PRIVATE" };
            var section = new Section
            {
                Course = course, Number = "1", Meetings = [
                    new() { Date = today, Start = new(9, 45), End = new(11, 15), Room = "Hidden" },
                    new() { Date = today, Start = new(12, 15), End = new(13, 45) }]
            };
            db.Sections.Add(section);
            await db.SaveChangesAsync();
            foreach (var student in await db.Students.ToListAsync())
            {
                student.SetupStep = "done";
                student.SetupSemesterId = semester.Id;
                student.SetupCompletedAt = before;
                student.Picks.Add(new Pick { Course = course, Section = section });
            }
            return await db.SaveChangesAsync();
        });
        (await Request(b, await Invite(a))).EnsureSuccessStatusCode();
        var id = (await List(a)).GetProperty("incoming")[0].GetProperty("id").GetInt32();
        (await a.PostAsync($"{Root}/{id}/accept", null)).EnsureSuccessStatusCode();
        var visible = await List(b);
        Assert.Equal(690, visible.GetProperty("minute").GetInt32());
        var friend = visible.GetProperty("friends")[0];
        Assert.Equal(new[] { "alias", "id", "nickname", "sharedBreak" }, friend.EnumerateObject().Select(p => p.Name).Order());
        var gap = friend.GetProperty("sharedBreak");
        Assert.Equal(2, gap.EnumerateObject().Count());
        Assert.Equal("11:15", gap.GetProperty("start").GetString());
        Assert.Equal("12:15", gap.GetProperty("end").GetString());

        (await a.PutAsJsonAsync(Root + "/profile", new { alias = "Ash", pause = "today" })).EnsureSuccessStatusCode();
        foreach (var client in new[] { a, b })
            Assert.Equal(JsonValueKind.Null, (await List(client)).GetProperty("friends")[0].GetProperty("sharedBreak").ValueKind);
        Assert.Equal("off", (await List(b)).GetProperty("pause").GetString());
        app.Time.Advance(TimeSpan.FromMinutes(749));
        Assert.Equal("today", (await List(a)).GetProperty("pause").GetString());
        app.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("off", (await List(a)).GetProperty("pause").GetString());
    }
}
