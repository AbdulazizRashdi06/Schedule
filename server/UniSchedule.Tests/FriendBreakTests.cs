using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UniSchedule.Api.Data;
using UniSchedule.Api.Students;

namespace UniSchedule.Tests;

public class FriendBreakTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    static Busy.Block Class(int start, int end) => new(start, end, "class", "room", true);
    static Busy.Block Slot(int start, int end) => new(start, end, "private", "place", false);

    [Fact]
    public void Only_intersections_with_thirty_minutes_left_qualify()
    {
        List<Busy.Block> mine = [Class(480, 570), Slot(630, 670), Class(780, 870)];
        List<Busy.Block> theirs = [Class(510, 600), Class(720, 810)];
        Assert.Equal(new FriendBreaks.Window("10:00", "10:30"), FriendBreaks.Next(mine, theirs, new(10, 0, 0)));
        Assert.Equal(new FriendBreaks.Window("11:10", "12:00"), FriendBreaks.Next(mine, theirs, new(10, 0, 1)));
        Assert.Null(FriendBreaks.Next(mine, theirs, new(11, 30, 1)));
    }

    [Fact]
    public void No_gap_if_an_edge_class_is_cancelled_or_replaced_by_a_personal_slot()
    {
        List<Busy.Block> mine = [Class(480, 570), Class(780, 870)];
        Assert.Null(FriendBreaks.Next(mine, [], TimeSpan.Zero));
        Assert.Null(FriendBreaks.Next(mine, [Class(480, 570)], TimeSpan.Zero));
        Assert.Null(FriendBreaks.Next(mine, [Slot(480, 570), Class(780, 870)], TimeSpan.Zero));
        Assert.Null(FriendBreaks.Next([Class(480, 570), Slot(780, 870)], mine, TimeSpan.Zero));
    }

    sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Dated_classes_follow_Oman_today_but_holidays_incomplete_setup_and_stale_picks_hide_breaks()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var today = new DateOnly(2026, 10, 18);
        var now = new DateTimeOffset(2026, 10, 17, 21, 0, 0, TimeSpan.Zero);
        var sem = new Semester { IsCurrent = true, Week1Start = today, LastWeek = 12 };
        var course = new Course { Semester = sem, Code = "TEST" };
        var section = new Section
        {
            Course = course, Number = "1",
            Meetings = [
                new() { Date = today, Start = new(8, 0), End = new(9, 30) },
                new() { Date = today, Start = new(12, 0), End = new(13, 30) }
            ]
        };
        db.Sections.Add(section);
        await db.SaveChangesAsync();
        Student Enrolled(string id) => new()
        {
            UniversityId = id, Email = id + "@example.test", SetupStep = "done", SetupCompletedAt = now, SetupSemesterId = sem.Id,
            Picks = [new() { Course = course, Section = section }]
        };
        var me = Enrolled("25-8001");
        var friend = Enrolled("25-8002");
        db.Students.AddRange(me, friend);
        await db.SaveChangesAsync();
        db.CustomSlots.Add(new CustomSlot { StudentId = friend.Id, SemesterId = sem.Id, Date = today, Start = new(9, 30), End = new(10, 0) });
        await db.SaveChangesAsync();
        Task<Dictionary<int, FriendBreaks.Window>> Read(int days = 0) =>
            FriendBreaks.ForAsync(db, me.Id, [friend.Id], new Clock(now.AddDays(days)), config, default);

        Assert.Equal(new FriendBreaks.Window("10:00", "12:00"), (await Read())[friend.Id]);
        Assert.Empty(await Read(7));
        friend.SetupStep = "core";
        await db.SaveChangesAsync();
        Assert.Empty(await Read());
        friend.SetupStep = "done";
        me.Picks.Single().SectionRemoved = true;
        await db.SaveChangesAsync();
        Assert.Empty(await Read());
        me.Picks.Single().SectionRemoved = false;
        db.DaysOff.Add(new DayOff { SemesterId = sem.Id, Date = today });
        await db.SaveChangesAsync();
        Assert.Empty(await Read());
    }
}
