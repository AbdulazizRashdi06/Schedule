using UniSchedule.Api.Auth;

namespace UniSchedule.Tests;

public class SignInActivityTests
{
    static readonly SignInSource Browser = new(SignInArea.Student, "browser", "campus", "one");

    [Fact]
    public void Busy_campus_wifi_and_a_single_problem_account_are_quiet()
    {
        using var activity = new SignInActivity(new ClockedApi.Clock());
        for (int i = 0; i < 300; i++)
        {
            var user = Browser with { Browser = $"browser-{i}", Target = $"user-{i}" };
            Assert.Null(activity.Record(user, SignInEvent.CodeSent));
            if (i % 3 == 0) Assert.Null(activity.Record(user, SignInEvent.Wrong));
            Assert.Null(activity.Record(user, SignInEvent.Success));
            Assert.False(activity.NeedsCheck(user));
        }
        for (int i = 0; i < 30; i++) Assert.Null(activity.Record(Browser, SignInEvent.Wrong));
        Assert.False(activity.NeedsCheck(Browser));
    }

    [Fact]
    public void A_check_needs_both_many_failures_and_multiple_accounts_and_expires()
    {
        var clock = new ClockedApi.Clock();
        using var activity = new SignInActivity(clock);
        for (int i = 0; i < 15; i++)
            Assert.Null(activity.Record(Browser with { Target = $"user-{i % 4}" }, SignInEvent.Wrong));
        Assert.False(activity.NeedsCheck(Browser));
        var alert = activity.Record(Browser, SignInEvent.Wrong);
        Assert.Equal("browser", alert?.Scope);
        Assert.Equal(5, alert?.Targets);
        Assert.True(activity.NeedsCheck(Browser));
        Assert.False(activity.NeedsCheck(Browser with { Area = SignInArea.Teacher }));
        Assert.False(activity.NeedsCheck(Browser with { Browser = "another" }));
        clock.Advance(SignInActivity.Window);
        Assert.False(activity.NeedsCheck(Browser));
    }

    [Fact]
    public void A_shared_computer_with_many_successful_sign_ins_is_quiet()
    {
        using var activity = new SignInActivity(new ClockedApi.Clock());
        for (int i = 0; i < 45; i++)
        {
            var user = Browser with { Target = $"user-{i}" };
            Assert.Null(activity.Record(user, SignInEvent.CodeSent));
            Assert.Null(activity.Record(user, SignInEvent.Wrong));
            Assert.Null(activity.Record(user, SignInEvent.Success));
        }
        Assert.False(activity.NeedsCheck(Browser));
    }

    [Fact]
    public void Mail_counts_distinct_recipients_only_and_never_combines_browsers()
    {
        using var activity = new SignInActivity(new ClockedApi.Clock());
        for (int i = 0; i < 2 * 39; i++)
            Assert.Null(activity.Record(Browser with { Target = $"user-{i % 39}" }, SignInEvent.CodeSent));
        Assert.False(activity.NeedsCheck(Browser));
        var other = Browser with { Browser = "other" };
        Assert.Null(activity.Record(other, SignInEvent.CodeSent));
        var alert = activity.Record(Browser, SignInEvent.CodeSent);
        Assert.True(alert?.Mail);
        Assert.Equal(40, alert?.Targets);
        Assert.True(activity.NeedsCheck(Browser));
        Assert.False(activity.NeedsCheck(other));
    }

    [Theory]
    [InlineData(false, 60)]
    [InlineData(true, 25)]
    public void A_network_alarm_only_challenges_browsers_with_their_own_pattern(bool teacher, int failures)
    {
        using var activity = new SignInActivity(new ClockedApi.Clock());
        var source = Browser with { Area = teacher ? SignInArea.Teacher : SignInArea.Student };
        for (int i = 1; i < failures; i++)
            Assert.Null(activity.Record(source with { Browser = $"browser-{i}", Target = $"user-{i}" }, SignInEvent.Wrong));
        var alert = activity.Record(source, SignInEvent.Wrong);
        Assert.Equal("network", alert?.Scope);
        Assert.Equal(failures, alert?.Count);
        Assert.False(activity.NeedsCheck(source));
        activity.Record(source, SignInEvent.Wrong);
        activity.Record(source, SignInEvent.Wrong);
        activity.Record(source, SignInEvent.Wrong);
        Assert.False(activity.NeedsCheck(source));
        activity.Record(source with { Target = "two" }, SignInEvent.Wrong);
        Assert.True(activity.NeedsCheck(source));
        Assert.False(activity.NeedsCheck(source with { Network = "home" }));
        Assert.False(activity.NeedsCheck(source with { Browser = "someone else" }));
    }

    [Fact]
    public void Concurrent_events_raise_one_alert_per_area_per_hour_without_silencing_checks()
    {
        var clock = new ClockedApi.Clock();
        using var activity = new SignInActivity(clock);
        int Alerts(SignInSource source) =>
            Enumerable.Range(0, 20).AsParallel().Count(i =>
                activity.Record(source with { Target = $"user-{i}" }, SignInEvent.Wrong) is not null);
        Assert.Equal(1, Alerts(Browser));
        Assert.Equal(1, Alerts(Browser with { Area = SignInArea.Dashboard }));
        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(0, Alerts(Browser));
        Assert.True(activity.NeedsCheck(Browser));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, Alerts(Browser));
    }
}
