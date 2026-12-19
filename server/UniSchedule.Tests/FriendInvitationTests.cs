using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace UniSchedule.Tests;

public partial class FriendTests
{
    const string Invitation = Root + "/invite";
    static Task<HttpResponseMessage> Rename(HttpClient c, string alias, string previousAlias = "Ash") =>
        c.PutAsJsonAsync(Root + "/alias", new { alias, previousAlias });
    static Task<JsonElement> Reusable(HttpClient c) => Read(c.PostAsync(Invitation + "?reusable=true", null));

    static async Task<JsonElement> Read(Task<HttpResponseMessage> response) => await Read(await response);

    [Fact]
    public async Task Changing_alias_preserves_friends_private_nicknames_status_and_active_links()
    {
        var a = await Student("25-9101");
        var b = await Student("25-9102");
        var c = await Student("25-9103");
        (await Request(b, await Invite(a))).EnsureSuccessStatusCode();
        var id = (await List(a)).GetProperty("incoming")[0].GetProperty("id").GetInt32();
        (await a.PostAsync($"{Root}/{id}/accept", null)).EnsureSuccessStatusCode();
        (await b.PutAsJsonAsync($"{Root}/{id}/nickname", new { nickname = "Local" })).EnsureSuccessStatusCode();
        (await Share(a)).EnsureSuccessStatusCode();
        var token = await Invite(a);
        var before = await List(a);
        foreach (var invalid in new[] { "", "ab", "abcdefghI", "Ab3", "S é", "مريم" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Rename(a, invalid)).StatusCode);
        (await Rename(a, "Moonbeam")).EnsureSuccessStatusCode();
        var me = await List(a);
        Assert.Equal("Moonbeam", me.GetProperty("alias").GetString());
        Assert.True(JsonElement.DeepEquals(before.GetProperty("campus"), me.GetProperty("campus")));
        var friend = (await List(b)).GetProperty("friends")[0];
        Assert.Equal(id, friend.GetProperty("id").GetInt32());
        Assert.Equal("Moonbeam", friend.GetProperty("alias").GetString());
        Assert.Equal("Local", friend.GetProperty("nickname").GetString());
        var preview = await Read(c.PostAsJsonAsync(Invitation + "/preview", new { token }));
        Assert.Equal("Moonbeam", preview.GetProperty("alias").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Rename(a, "Stale")).StatusCode);
        // Old clients still send their cached alias with a pause. No stale device can undo either change.
        (await a.PutAsJsonAsync(Root + "/profile", new { alias = "Ash", pause = "always" })).EnsureSuccessStatusCode();
        Assert.Equal("Moonbeam", (await List(a)).GetProperty("alias").GetString());
        (await Rename(a, "Ash", "Moonbeam")).EnsureSuccessStatusCode();
        Assert.Equal("always", (await List(a)).GetProperty("pause").GetString());
        (await a.PutAsJsonAsync(Root + "/profile", new { pause = "off" })).EnsureSuccessStatusCode();
        Assert.Equal("Ash", (await List(a)).GetProperty("alias").GetString());
    }

    [Fact]
    public async Task Reusable_link_is_owner_recoverable_and_allows_one_request_per_student_until_replaced()
    {
        using var app = new ClockedApi();
        var a = await Student("25-9111", app.Browser());
        var b = await Student("25-9112", app.Browser());
        var c = await Student("25-9113", app.Browser());
        var d = await Student("25-9114", app.Browser());
        var invite = await Reusable(a);
        var token = invite.GetProperty("token").GetString()!;
        Assert.True(invite.GetProperty("reusable").GetBoolean());
        Assert.Equal(app.Time.GetUtcNow().AddDays(1).ToUnixTimeMilliseconds(), invite.GetProperty("expires").GetInt64());
        Assert.DoesNotContain(token, await app.Db(db => db.ReusableInvites.Select(x => x.ProtectedToken).SingleAsync()));
        Assert.DoesNotContain(token, (await List(a)).GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(Invitation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(a, token)).StatusCode);
        var results = await Task.WhenAll(Request(b, token), Request(c, token), Request(b, token));
        Assert.Equal(2, results.Count(r => r.IsSuccessStatusCode));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.NotFound);
        var overview = await List(a);
        Assert.True(overview.GetProperty("inviteReusable").GetBoolean());
        Assert.Equal(2, overview.GetProperty("incoming").GetArrayLength());
        Assert.Empty(overview.GetProperty("friends").EnumerateArray());
        var reopened = await a.GetAsync(Invitation);
        Assert.True(reopened.Headers.CacheControl?.NoStore);
        Assert.True(JsonElement.DeepEquals(invite, await Read(reopened)));
        var bid = (await List(b)).GetProperty("outgoing")[0].GetProperty("id").GetInt32();
        var cid = (await List(c)).GetProperty("outgoing")[0].GetProperty("id").GetInt32();
        (await a.DeleteAsync($"{Root}/{bid}?state=pending")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await Request(b, token)).StatusCode);
        (await a.PostAsync($"{Root}/{cid}/accept", null)).EnsureSuccessStatusCode();
        Assert.Single((await List(a)).GetProperty("friends").EnumerateArray());

        var next = (await Reusable(a)).GetProperty("token").GetString()!;
        Assert.Equal(0, await app.Db(db => db.FriendInviteUses.CountAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await Request(d, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(c, next)).StatusCode);
        (await Request(b, next)).EnsureSuccessStatusCode();
        (await a.DeleteAsync(Invitation)).EnsureSuccessStatusCode();
        Assert.Equal(0, await app.Db(db => db.FriendInviteUses.CountAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await Request(d, next)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(Invitation)).StatusCode);
        Assert.Single((await List(a)).GetProperty("incoming").EnumerateArray());
    }

    [Fact]
    public async Task Reusable_links_expire_do_not_bypass_blocks_and_never_change_the_single_use_default()
    {
        using var app = new ClockedApi();
        var a = await Student("25-9121", app.Browser());
        var b = await Student("25-9122", app.Browser());
        var c = await Student("25-9123", app.Browser());
        var token = (await Reusable(a)).GetProperty("token").GetString()!;
        (await Request(b, token)).EnsureSuccessStatusCode();
        var id = (await List(a)).GetProperty("incoming")[0].GetProperty("id").GetInt32();
        (await a.PostAsJsonAsync($"{Root}/{id}/block", new { groupIds = Array.Empty<int>() })).EnsureSuccessStatusCode();
        token = (await Reusable(a)).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.NotFound, (await Request(b, token)).StatusCode);
        app.Time.Advance(TimeSpan.FromDays(1));
        Assert.False((await List(a)).GetProperty("inviteReusable").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Request(c, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(Invitation)).StatusCode);
        var old = (await Reusable(a)).GetProperty("token").GetString()!;
        var single = await Invite(a);
        Assert.Equal(HttpStatusCode.NotFound, (await Request(c, old)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync(Invitation)).StatusCode);
        Assert.False((await List(a)).GetProperty("inviteReusable").GetBoolean());
        (await Request(c, single)).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await List(a)).GetProperty("inviteExpires").ValueKind);
    }
}
