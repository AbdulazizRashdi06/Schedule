using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace UniSchedule.Tests;

public partial class FriendTests
{
    const string SelectedCampus = Campus + "/selected";

    static async Task<int> Connect(HttpClient owner, HttpClient friend)
    {
        (await Request(friend, await Invite(owner))).EnsureSuccessStatusCode();
        var id = (await List(owner)).GetProperty("incoming")[0].GetProperty("id").GetInt32();
        (await owner.PostAsync($"{Root}/{id}/accept", null)).EnsureSuccessStatusCode();
        return id;
    }

    static Task<HttpResponseMessage> SelectFriends(HttpClient owner, int[] friendIds, int[]? previousFriendIds = null) =>
        owner.PutAsJsonAsync(SelectedCampus, new { kind = "study", minutes = 60, friendIds, previousFriendIds });

    static async Task<JsonElement> VisibleStatus(HttpClient viewer, int link) =>
        (await List(viewer)).GetProperty("friends").EnumerateArray()
            .Single(f => f.GetProperty("id").GetInt32() == link).GetProperty("campus");

    [Fact]
    public async Task Selected_friends_are_identified_by_their_link_and_only_the_author_sees_the_audience()
    {
        using var app = new ClockedApi();
        var a = await Student("25-9201", app.Browser());
        var b = await Student("25-9202", app.Browser());
        var c = await Student("25-9203", app.Browser());
        var d = await Student("25-9204", app.Browser());
        // Identical aliases, and a different party sent each request.
        var ab = await Connect(a, b);
        var ac = await Connect(c, a);
        (await Share(a)).EnsureSuccessStatusCode();
        (await SelectFriends(a, [ac, ab])).EnsureSuccessStatusCode();
        var mine = (await List(a)).GetProperty("campus");
        Assert.Equal(new[] { ab, ac }, mine.GetProperty("friendIds").Deserialize<int[]>());
        Assert.Equal("study", mine.GetProperty("kind").GetString());
        Assert.Equal(0, await app.Db(db => db.CampusStatuses.CountAsync()));
        var visible = await VisibleStatus(b, ab);
        Assert.Equal(new[] { "expires", "kind" }, visible.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("study", visible.GetProperty("kind").GetString());
        Assert.True(JsonElement.DeepEquals(visible, await VisibleStatus(c, ac)));
        var ad = await Connect(a, d);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(d, ad)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(a, ab)).ValueKind);
        (await Rename(b, "Nova")).EnsureSuccessStatusCode();
        Assert.Equal("study", (await VisibleStatus(b, ab)).GetProperty("kind").GetString());

        (await SelectFriends(a, [ac], [ac, ab])).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(b, ab)).ValueKind);
        Assert.Equal("study", (await VisibleStatus(c, ac)).GetProperty("kind").GetString());
        // Neither a stale editor nor a pre-selection client can accidentally publish it to all friends.
        Assert.Equal(HttpStatusCode.Conflict, (await Share(a)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SelectFriends(a, [ad], [ab, ac])).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(d, ad)).ValueKind);

        (await a.PutAsJsonAsync(Campus, new { kind = "lunch", minutes = 30, previousFriendIds = new[] { ac } })).EnsureSuccessStatusCode();
        Assert.Equal(0, await app.Db(db => db.CampusShares.CountAsync()));
        Assert.Equal(JsonValueKind.Null, (await List(a)).GetProperty("campus").GetProperty("friendIds").ValueKind);
        Assert.Equal("lunch", (await VisibleStatus(d, ad)).GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Invalid_or_stale_recipient_lists_never_fall_back_to_all_friends()
    {
        using var app = new ClockedApi();
        var a = await Student("25-9211", app.Browser());
        var b = await Student("25-9212", app.Browser());
        var c = await Student("25-9213", app.Browser());
        var d = await Student("25-9214", app.Browser());
        var ab = await Connect(a, b);
        var ac = await Connect(a, c);
        var cd = await Connect(c, d);
        (await Request(d, await Invite(a))).EnsureSuccessStatusCode();
        var pending = (await List(a)).GetProperty("incoming")[0].GetProperty("id").GetInt32();
        (await SelectFriends(a, [ab])).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SelectFriends(app.Browser(), [ab])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(SelectedCampus, new { kind = "coffee", minutes = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(Campus, new { kind = "coffee", minutes = 30, friendIds = new[] { ab } })).StatusCode);
        foreach (int[] invalid in new int[][] { [], [ac, ac], [ac, -1], [ac, cd], [ac, pending] })
            Assert.Equal(HttpStatusCode.BadRequest, (await SelectFriends(a, invalid, [ab])).StatusCode);
        (await a.PostAsJsonAsync($"{Root}/{pending}/block", new { groupIds = Array.Empty<int>() })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await SelectFriends(a, [pending], [ab])).StatusCode);
        Assert.Equal("study", (await VisibleStatus(b, ab)).GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(c, ac)).ValueKind);
        Assert.Equal(1, await app.Db(db => db.CampusShares.CountAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Losing_a_friend_revokes_both_directions_and_reconnecting_does_not_restore_access(bool block)
    {
        using var app = new ClockedApi();
        var a = await Student("25-9221", app.Browser());
        var b = await Student("25-9222", app.Browser());
        var c = await Student("25-9223", app.Browser());
        var ab = await Connect(a, b);
        var ac = await Connect(a, c);
        (await SelectFriends(a, [ab, ac])).EnsureSuccessStatusCode();
        (await SelectFriends(b, [ab])).EnsureSuccessStatusCode();
        if (block)
            (await b.PostAsJsonAsync($"{Root}/{ab}/block", new { groupIds = Array.Empty<int>() })).EnsureSuccessStatusCode();
        else
            (await b.DeleteAsync($"{Root}/{ab}?state=accepted")).EnsureSuccessStatusCode();
        Assert.Equal(1, await app.Db(db => db.CampusShares.CountAsync()));
        Assert.Equal(JsonValueKind.Null, (await List(b)).GetProperty("campus").ValueKind);
        Assert.Equal(new[] { ac }, (await List(a)).GetProperty("campus").GetProperty("friendIds").Deserialize<int[]>());
        if (block) (await b.DeleteAsync($"{Root}/{ab}?state=blocked")).EnsureSuccessStatusCode();
        var reconnected = await Connect(a, b);
        Assert.NotEqual(ab, reconnected);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(b, reconnected)).ValueKind);
        (await c.DeleteAsync($"{Root}/{ac}?state=accepted")).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await List(a)).GetProperty("campus").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(b, reconnected)).ValueKind);
    }

    [Fact]
    public async Task Private_status_obeys_clear_invisible_and_exact_expiry_even_before_cleanup()
    {
        using var app = new ClockedApi();
        var a = await Student("25-9231", app.Browser());
        var b = await Student("25-9232", app.Browser());
        var ab = await Connect(a, b);
        (await SelectFriends(a, [ab])).EnsureSuccessStatusCode();
        (await a.DeleteAsync(Campus)).EnsureSuccessStatusCode();
        Assert.Equal(0, await app.Db(db => db.CampusShares.CountAsync()));
        (await SelectFriends(a, [ab])).EnsureSuccessStatusCode();
        (await SelectFriends(b, [ab])).EnsureSuccessStatusCode();
        (await b.PutAsJsonAsync(Root + "/profile", new { pause = "always" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await SelectFriends(b, [ab])).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(b, ab)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(a, ab)).ValueKind);
        (await b.PutAsJsonAsync(Root + "/profile", new { pause = "off" })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(a, ab)).ValueKind);
        app.Time.Advance(TimeSpan.FromHours(1) - TimeSpan.FromMilliseconds(1));
        Assert.Equal("study", (await VisibleStatus(b, ab)).GetProperty("kind").GetString());
        app.Time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(JsonValueKind.Null, (await VisibleStatus(b, ab)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await List(a)).GetProperty("campus").ValueKind);
        (await Share(a)).EnsureSuccessStatusCode();
        Assert.Equal(0, await app.Db(db => db.CampusShares.CountAsync()));
    }
}
