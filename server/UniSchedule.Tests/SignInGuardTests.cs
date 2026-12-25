using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UniSchedule.Api.Auth;
using UniSchedule.Api.Data;
using UniSchedule.Api.Teachers;
using static UniSchedule.Tests.TeacherTestKit;

namespace UniSchedule.Tests;

public class SignInGuardTests
{
    const string Network = "203.0.113.90", Id = "25-8901";

    // Use in-memory events on the browser that asked for the code. No burst of HTTP requests or email.
    static async Task Flag(TeachWorld w, SignInArea area, int count = 15)
    {
        var browser = await w.Db(db => db.LoginCodes.Select(c => c.ClientHash).Distinct().SingleAsync());
        var activity = w.Services.GetRequiredService<SignInActivity>();
        for (int i = 0; i < count; i++)
            activity.Record(new(area, browser, Network, $"account-{i % 5}"), SignInEvent.Wrong);
    }

    static async Task<string> Ask(HttpClient c, string id = Id) =>
        (await Json(await c.PostAsJsonAsync("/api/auth/request-code", new { universityId = id }))).GetProperty("testCode").GetString()!;

    static async Task<string> Challenge(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>();
        var captcha = data.GetProperty("captcha");
        Assert.False(string.IsNullOrEmpty(captcha.GetProperty("signature").GetString()));
        var binding = captcha.GetProperty("parameters").GetProperty("data").GetProperty("binding").GetString()!;
        Assert.Equal(64, binding.Length);
        Assert.DoesNotContain(Id, captcha.ToString());
        Assert.DoesNotContain(Network, captcha.ToString());
        return binding;
    }

    [Fact]
    public async Task A_challenge_costs_no_attempt_or_email_and_is_bound_to_the_action_and_account()
    {
        using var w = await TeachWorld.Create(seed: false);
        var c = w.Browser(Network);
        var code = await Ask(c);
        await Flag(w, SignInArea.Student);
        var verify = new { universityId = Id, code };
        var binding = await Challenge(await c.PostAsJsonAsync("/api/auth/verify", verify));
        var request = await Challenge(await c.PostAsJsonAsync("/api/auth/request-code", new { universityId = Id }));
        var other = await Challenge(await c.PostAsJsonAsync("/api/auth/verify", new { universityId = "25-8902", code }));
        Assert.NotEqual(binding, request);
        Assert.NotEqual(binding, other);
        foreach (var invalid in new[] { "bad proof", "e30=", new string('a', 2049) })
            Assert.Equal(binding, await Challenge(await c.PostAsJsonAsync("/api/auth/verify", new { universityId = Id, code, captcha = invalid })));
        Assert.Equal(1, w.Emails.Codes(StudentIds.EmailFor(Id)));
        Assert.Equal(0, await w.Db(db => db.LoginCodes.Select(x => x.Attempts).SingleAsync()));
        Assert.Empty(await w.Notices(TeachNotice.Staff));
        // The same network can still sign in. The original browser can use its unspent code after the quiet period.
        var neighbour = w.Browser(Network);
        const string otherId = "25-8903";
        var otherCode = await Ask(neighbour, otherId);
        await Json(await neighbour.PostAsJsonAsync("/api/auth/verify", new { universityId = otherId, code = otherCode }));
        w.Time.Advance(SignInActivity.Window);
        await Json(await c.PostAsJsonAsync("/api/auth/verify", verify));
    }

    [Fact]
    public async Task Trust_is_specific_to_the_account_and_malformed_or_stale_codes_do_not_tip_the_balance()
    {
        using var w = await TeachWorld.Create(seed: false);
        var c = await w.SignInStudent(Id, Network);
        await c.PostAsync("/api/auth/logout", null);
        await Flag(w, SignInArea.Student, 14);
        foreach (var code in new[] { "incomplete", "000000" })
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/auth/verify", new { universityId = "25-8902", code })).StatusCode);
        Assert.Empty(await w.Notices(TeachNotice.Staff));
        await Flag(w, SignInArea.Student, 1);
        await Challenge(await c.PostAsJsonAsync("/api/auth/request-code", new { universityId = "25-8902" }));
        w.Time.Advance(TimeSpan.FromMinutes(1));
        var trustedCode = await Ask(c);
        await Json(await c.PostAsJsonAsync("/api/auth/verify", new { universityId = Id, code = trustedCode }));
    }

    [Fact]
    public async Task A_teacher_challenge_releases_the_reserved_slot_and_never_discloses_or_resends_a_code()
    {
        using var w = await TeachWorld.Create(seed: false, configure: b => b.UseSetting("RateLimits:TeacherWrongCodesPerHour", "1"));
        var c = w.Browser(Network);
        const string email = "example.teacher@gutech.edu.om";
        var code = await RequestTeacherCode(c, w.Emails, email);
        await Flag(w, SignInArea.Teacher);
        await Challenge(await VerifyTeacher(c, email, code));
        await Challenge(await c.PostAsJsonAsync("/api/auth/teacher/request-code", new { email }));
        Assert.Equal(1, w.Emails.Codes(email));
        Assert.Equal(0, await w.Db(db => db.LoginCodes.Select(x => x.Attempts).SingleAsync()));
        w.Time.Advance(SignInActivity.Window);
        await Json(await VerifyTeacher(c, email, code));
    }

    [Fact]
    public async Task The_dashboard_checks_before_the_password_and_does_not_spend_a_try()
    {
        using var w = await TeachWorld.Create(seed: false);
        var c = w.Browser(Network);
        await Ask(c); // establish this browser
        await w.AddAdmin(TeachWorld.OwnerName, AdminRole.Owner);
        await Flag(w, SignInArea.Dashboard);
        var login = new { username = TeachWorld.OwnerName, password = TeachWorld.Password };
        await Challenge(await c.PostAsJsonAsync("/api/auth/admin-login", login));
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/stats")).StatusCode);
        Assert.Equal(0, await w.Db(db => db.AdminUsers.Select(x => x.FailedLogins).SingleAsync()));
        w.Time.Advance(SignInActivity.Window);
        await Json(await c.PostAsJsonAsync("/api/auth/admin-login", login));
    }
}
