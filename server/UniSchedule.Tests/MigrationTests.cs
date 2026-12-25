using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using UniSchedule.Api.Data;

namespace UniSchedule.Tests;

/// <summary>The teacher, Connections and finals migrations only add tables. Existing student data stays in place.</summary>
public sealed class MigrationTests : IDisposable
{
    static readonly string[] NewTables =
    [
        "BlockedEmails", "ClassChanges", "OfficeHours", "TeachNotices", "TeacherNames", "TeacherPushSubscriptions",
        "TeacherSections", "TeacherSeens", "TeacherSlots", "Teachers", "FriendLinks", "FriendProfiles", "CampusStatuses",
        "ReusableInvites", "FriendInviteUses", "CampusShares", "FinalSchedules",
    ];

    readonly SqliteConnection conn = new("Data Source=:memory:");
    readonly AppDb db;

    public MigrationTests()
    {
        conn.Open();
        db = new AppDb(new DbContextOptionsBuilder<AppDb>().UseSqlite(conn).Options);
    }

    public void Dispose()
    {
        db.Dispose();
        conn.Dispose();
    }

    /// <summary>Every table and index with the SQL that made it.</summary>
    Dictionary<string, string> Schema()
    {
        using var command = conn.CreateCommand();
        command.CommandText = "SELECT type || ' ' || name, COALESCE(sql, '') FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'";
        using var reader = command.ExecuteReader();
        var schema = new Dictionary<string, string>();
        while (reader.Read()) schema[reader.GetString(0)] = reader.GetString(1);
        return schema;
    }

    [Fact]
    public void A_database_from_before_teachers_keeps_its_students_picks_and_devices()
    {
        var migrator = db.GetService<IMigrator>();
        migrator.Migrate("S1AuthBinding");
        Assert.DoesNotContain("table Teachers", Schema().Keys);

        var semester = new Semester { Name = "Fall 2026", Term = "Fall", Year = 2026, IsCurrent = true, CreatedAt = DateTimeOffset.UtcNow };
        var student = new Student { UniversityId = "24-0161", Email = "24-0161@student.gutech.edu.om", CreatedAt = DateTimeOffset.UtcNow, RemindMinutes = 15 };
        db.AddRange(semester, student);
        db.SaveChanges();
        var course = new Course { SemesterId = semester.Id, Code = "CS201", Name = "Data Structures", Type = CourseType.Core, Year = 2 };
        course.Sections.Add(new Section { Number = "1", Instructor = "Karim Hadad", Meetings = [new() { Day = 0, Start = new(8, 0), End = new(9, 30), Room = "B105" }] });
        db.Courses.Add(course);
        db.SaveChanges();
        db.StudyGroups.Add(new StudyGroup
        {
            Name = "Existing car", Kind = "car", InviteCode = "existing", CreatedById = student.Id,
            Members = [new GroupMember { StudentId = student.Id, DisplayName = "Driver", ShowClasses = true }]
        });
        db.Picks.Add(new Pick { StudentId = student.Id, CourseId = course.Id, SectionId = course.Sections[0].Id });
        db.PushSubscriptions.Add(new PushSubscription { StudentId = student.Id, Endpoint = "https://push.example/device", P256dh = "p", Auth = "a", CreatedAt = DateTimeOffset.UtcNow });
        db.LoginCodes.Add(new LoginCode { UniversityId = "24-0161", CodeHash = "h", ClientHash = "c", CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10) });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var before = Schema();

        migrator.Migrate();

        // Nothing that was there changed: not a column, not an index, not a rebuilt table.
        var after = Schema();
        foreach (var (name, sql) in before) Assert.Equal(sql, after[name]);
        // What is new is the new tables and their indexes.
        var added = after.Keys.Except(before.Keys).ToList();
        Assert.Equal(NewTables.Select(t => "table " + t).Order(), added.Where(k => k.StartsWith("table ")).Order());
        Assert.All(added.Where(k => !k.StartsWith("table ")), k => Assert.Contains(NewTables, t => after[k].Contains($"ON \"{t}\"")));

        Assert.Equal("Winter 2026", db.Semesters.Single(s => s.Id == semester.Id).Name);
        var kept = db.Students.Single();
        Assert.Equal(("24-0161", "24-0161@student.gutech.edu.om", (int?)15), (kept.UniversityId, kept.Email, kept.RemindMinutes));
        var pick = db.Picks.Single();
        Assert.Equal((student.Id, course.Id, course.Sections[0].Id), (pick.StudentId, pick.CourseId, pick.SectionId));
        Assert.Equal("https://push.example/device", db.PushSubscriptions.Single().Endpoint);
        Assert.Equal("Karim Hadad", db.Sections.Single().Instructor);
        Assert.Single(db.Meetings);
        Assert.Single(db.LoginCodes);
        var group = db.StudyGroups.Include(g => g.Members).Single();
        Assert.Equal("existing", group.InviteCode);
        Assert.Equal("Driver", group.Members.Single().DisplayName);
        Assert.True(group.Members.Single().ShowClasses);
        Assert.Empty(db.FriendProfiles);
        Assert.Empty(db.FriendLinks);
        Assert.Empty(db.CampusStatuses);
        Assert.Empty(db.CampusShares);
        Assert.Empty(db.ReusableInvites);
        Assert.Empty(db.FriendInviteUses);
        Assert.Empty(db.Teachers);
        Assert.Empty(db.ClassChanges);
        Assert.Empty(db.FinalSchedules);
        Assert.False(db.AppSettings.Any(x => x.Key == "finals.active-semester"));
    }

    [Fact]
    public async Task Winter_rename_keeps_the_active_term_final_exams_and_teaching_dates_in_place()
    {
        var migrator = db.GetService<IMigrator>();
        migrator.Migrate("FinalsMode");
        var fall = new Semester { Name = "Fall 2026", Term = "Fall", Year = 2026, IsCurrent = true };
        var spring = new Semester { Name = "Spring 2027", Term = "Spring", Year = 2027 };
        var previous = new Semester { Name = "Fall 2025", Term = "Fall", Year = 2025, Week1Start = new(2025, 9, 7), LastWeek = 15 };
        db.AddRange(fall, spring, previous);
        db.SaveChanges();
        var catalog = new FinalSchedule { Name = "Bachelor", SemesterId = fall.Id, ExamsJson = "[{}]" };
        db.AddRange(catalog,
            new AppSetting { Key = "finals.active-semester", Value = fall.Id.ToString() },
            new AppSetting { Key = "push.publish.pending", Value = fall.Name },
            new AppSetting { Key = "unrelated", Value = fall.Name });
        db.SaveChanges();
        db.ChangeTracker.Clear();

        migrator.Migrate();
        var winter = db.Semesters.AsNoTracking().Single(s => s.IsCurrent);
        Assert.Equal((fall.Id, "Winter", "Winter 2026", 2026),
            (winter.Id, winter.Term, winter.Name, winter.AcademicStartYear));
        Assert.Equal(new DateOnly(2026, 8, 30), (await UniSchedule.Api.Schedule.SemesterWeeks.TeachingAsync(db, winter, default)).First);
        var earlier = db.Semesters.AsNoTracking().Single(s => s.Id == previous.Id);
        Assert.Equal(("Winter 2025", previous.Week1Start, previous.LastWeek), (earlier.Name, earlier.Week1Start, earlier.LastWeek));
        var next = db.Semesters.AsNoTracking().Single(s => s.Id == spring.Id);
        Assert.Equal(("Spring 2027", "Spring", 2026), (next.Name, next.Term, next.AcademicStartYear));
        var exams = db.FinalSchedules.AsNoTracking().Single();
        Assert.Equal((catalog.Id, fall.Id, catalog.ExamsJson), (exams.Id, exams.SemesterId, exams.ExamsJson));
        var settings = db.AppSettings.AsNoTracking().ToDictionary(s => s.Key, s => s.Value);
        Assert.Equal(fall.Id.ToString(), settings["finals.active-semester"]);
        Assert.Equal("Winter 2026", settings["push.publish.pending"]);
        Assert.Equal("Fall 2026", settings["unrelated"]);

        migrator.Migrate("FinalsMode");
        Assert.Equal("Fall 2026", db.Semesters.Single(s => s.IsCurrent).Name);
        Assert.Equal("Fall 2026", db.AppSettings.Single(s => s.Key == "push.publish.pending").Value);
        Assert.Equal(fall.Id, db.FinalSchedules.Single().SemesterId);
    }

    [Fact]
    public void Teachers_connections_and_finals_only_create_tables_and_indexes()
    {
        var all = db.GetService<IMigrationsAssembly>();
        // The subsequent term rename changes labels only and has a separate round-trip test.
        var ids = all.Migrations.Keys.Order().TakeWhile(id => !id.EndsWith("_WinterSemester")).ToList();
        Assert.EndsWith("_FinalsMode", ids[^1]);
        Assert.EndsWith("_SelectedCampusFriends", ids[^2]);
        Assert.EndsWith("_ReusableFriendInvites", ids[^3]);
        Assert.EndsWith("_CampusMode", ids[^4]);
        Assert.EndsWith("_StudentFriends", ids[^5]);
        Assert.EndsWith("_Teachers", ids[^6]);
        Assert.EndsWith("_S1AuthBinding", ids[^7]);
        Assert.Single(ids, id => id.EndsWith("_Teachers"));

        var up = ids.TakeLast(6).SelectMany(id => all.CreateMigration(all.Migrations[id], db.Database.ProviderName!).UpOperations).ToList();
        Assert.All(up, o => Assert.True(o is CreateTableOperation or CreateIndexOperation, $"{o.GetType().Name} is not additive."));
        Assert.Equal(NewTables.Order(), up.OfType<CreateTableOperation>().Select(o => o.Name).Order());
        Assert.All(up.OfType<CreateIndexOperation>(), o => Assert.Contains(o.Table, NewTables));
        // The model and the migrations agree: there is nothing left to migrate.
        db.Database.Migrate();
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Campus_mode_preserves_existing_connections_and_starts_off()
    {
        db.GetService<IMigrator>().Migrate("StudentFriends");
        var a = new Student { UniversityId = "25-9511", Email = "a@example.test" };
        var b = new Student { UniversityId = "25-9512", Email = "b@example.test" };
        db.AddRange(a, b);
        db.SaveChanges();
        db.AddRange(new FriendProfile { StudentId = a.Id, Alias = "Sun", PausedUntil = DateTimeOffset.MaxValue },
            new FriendProfile { StudentId = b.Id, Alias = "Sky", InviteHash = "old", InviteExpiresAt = DateTimeOffset.UtcNow.AddHours(1) },
            new FriendLink { SenderId = a.Id, RecipientId = b.Id, State = "accepted", SenderNickname = "Blue" });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var before = Schema();

        db.Database.Migrate();

        var after = Schema();
        foreach (var (name, sql) in before) Assert.Equal(sql, after[name]);
        Assert.True(db.FriendProfiles.Single(p => p.StudentId == a.Id).PausedUntil > DateTimeOffset.UtcNow);
        Assert.Equal("Blue", db.FriendLinks.Single(l => l.State == "accepted").SenderNickname);
        Assert.Empty(db.CampusStatuses);
        var kept = db.FriendProfiles.Include(p => p.ReusableInvite).Single(p => p.StudentId == b.Id);
        Assert.Equal("old", kept.InviteHash);
        Assert.Null(kept.ReusableInvite);
    }

    [Fact]
    public void Selecting_friends_preserves_existing_all_friend_statuses_without_copying_them()
    {
        db.GetService<IMigrator>().Migrate("ReusableFriendInvites");
        var student = new Student { UniversityId = "25-9513", Email = "demo@example.test" };
        db.Students.Add(student);
        db.SaveChanges();
        var expires = DateTimeOffset.UtcNow.AddMinutes(30);
        db.FriendProfiles.Add(new FriendProfile
        {
            StudentId = student.Id, Alias = "Luna",
            CampusStatus = new CampusStatus { Kind = "study", ExpiresAt = expires }
        });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var before = Schema();

        db.Database.Migrate();

        var after = Schema();
        foreach (var (name, sql) in before) Assert.Equal(sql, after[name]);
        var status = db.CampusStatuses.Single();
        Assert.Equal(student.Id, status.StudentId);
        Assert.Equal("study", status.Kind);
        Assert.Equal(expires.ToUnixTimeMilliseconds(), status.ExpiresAt.ToUnixTimeMilliseconds());
        Assert.Empty(db.CampusShares);
    }

    [Fact]
    public void The_new_tables_keep_one_live_holder_per_name_and_one_live_change_per_session()
    {
        db.Database.Migrate();
        var semester = new Semester { Name = "Winter 2026", Term = "Winter", Year = 2026, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(semester);
        db.SaveChanges();
        var course = new Course { SemesterId = semester.Id, Code = "CS201", Name = "Data Structures", Type = CourseType.Core, Year = 2 };
        course.Sections.Add(new Section { Number = "1", Instructor = "Karim Hadad" });
        db.Courses.Add(course);
        UniSchedule.Api.Teachers.Teacher a = new() { Email = "a.b@gutech.edu.om" }, b = new() { Email = "c.d@gutech.edu.om" }, assistant = new(), second = new();
        db.AddRange(a, b, assistant, second);
        // Many accounts without an email (student profiles) and many without a student (staff) sit side by side.
        db.SaveChanges();
        var section = course.Sections[0].Id;

        UniSchedule.Api.Teachers.ClassChange Change(string kind, DateTimeOffset? ended = null) => new()
        {
            SemesterId = semester.Id, SectionId = section, GroupId = Guid.NewGuid().ToString("N"), Kind = kind,
            OrigDate = kind == "extra" ? null : new DateOnly(2026, 11, 29), OrigStart = kind == "extra" ? null : new TimeOnly(8, 0), EndedAt = ended,
        };
        // History and extra classes don't count; a second live change on the session does.
        db.AddRange(Change("cancel", DateTimeOffset.UtcNow), Change("cancel", DateTimeOffset.UtcNow), Change("extra"), Change("extra"), Change("cancel"));
        db.SaveChanges();
        db.Add(Change("move"));
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        db.ChangeTracker.Clear();

        // A section going takes its live rows' link with it, never the log.
        db.Sections.Where(s => s.Id == section).ExecuteDelete();
        Assert.Equal(5, db.ClassChanges.Count(c => c.SectionId == null));
        // A teacher going takes their names, and leaves the log.
        db.Teachers.Where(t => t.Id == a.Id).ExecuteDelete();
        Assert.Equal(3, db.Teachers.Count());
    }
}
