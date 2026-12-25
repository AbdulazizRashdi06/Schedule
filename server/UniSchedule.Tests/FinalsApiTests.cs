using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UniSchedule.Api.Auth;
using UniSchedule.Api.Data;
using UniSchedule.Api.Finals;
using UniSchedule.Api.Planner;
using static UniSchedule.Tests.TeacherTestKit;

namespace UniSchedule.Tests;

public sealed class FinalsApiTests
{
    static string FinalsPath(int semesterId) => $"/api/admin/semesters/{semesterId}/finals";

    static object Exam(string[] codes, string title, string date, string start = "09:00", string end = "11:00",
        string examiner = "Dr. Examiner", string room = "Hall A", int? page = 1) =>
        new { codes, title, date, start, end, examiner, room, page };

    static string Revision(JsonElement board) => board.GetProperty("revision").GetString()!;

    static string[] Strings(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    static async Task<JsonElement> Board(HttpClient client, int semesterId) =>
        await Json(await client.GetAsync(FinalsPath(semesterId)));

    static async Task<JsonElement> Review(HttpClient client, int semesterId, string? revision, int? id, string name, object[] exams) =>
        await Json(await client.PostAsJsonAsync(FinalsPath(semesterId) + "/review", new { revision, id, name, exams }));

    static Task<HttpResponseMessage> PostPublish(HttpClient client, int semesterId, string? revision, int? id, string name,
        object[] exams, string? reviewRevision) =>
        client.PostAsJsonAsync(FinalsPath(semesterId) + "/publish", new { revision, id, name, exams, reviewRevision });

    static async Task<JsonElement> ReviewAndPublish(HttpClient client, int semesterId, string revision, int? id, string name, object[] exams)
    {
        var review = await Review(client, semesterId, revision, id, name, exams);
        Assert.Empty(review.GetProperty("problems").EnumerateArray());
        var reviewRevision = review.GetProperty("reviewRevision").GetString();
        Assert.False(string.IsNullOrEmpty(reviewRevision));
        return await Json(await PostPublish(client, semesterId, revision, id, name, exams, reviewRevision));
    }

    static Task<HttpResponseMessage> PutMode(HttpClient client, int semesterId, bool enabled, string? revision) =>
        client.PutAsJsonAsync(FinalsPath(semesterId) + "/mode", new { enabled, revision });

    static Task<HttpResponseMessage> PostWithdraw(HttpClient client, int semesterId, int scheduleId, string? revision) =>
        client.PostAsJsonAsync($"{FinalsPath(semesterId)}/{scheduleId}/withdraw", new { revision });

    static async Task Conflict(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("stale_edit", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Only_owners_and_rsa_can_manage_finals_and_only_students_can_read_their_finals()
    {
        using var w = await TeachWorld.Create();
        var path = FinalsPath(w.Semester);
        var exam = new[] { Exam(["CS2201"], "Data Structures", "2027-01-10") };

        // Make Students[1] a batch rep to confirm planner reps still cannot manage finals.
        await w.Db(async db =>
        {
            db.BatchRepAssignments.Add(new BatchRepAssignment
            {
                StudentId = w.StudentRowIds[1],
                HomeFamily = "CS",
                AssignedBy = "test",
                AssignedAt = w.Time.GetUtcNow(),
            });
            var tempRsa = new AdminUser
            {
                Username = "finals-temp-rsa",
                Role = AdminRole.Rsa,
                MustChangePassword = true,
                CreatedAt = w.Time.GetUtcNow(),
            };
            tempRsa.PasswordHash = AuthEndpoints.HashPassword(tempRsa, TeachWorld.Password);
            db.AdminUsers.Add(tempRsa);
            await db.SaveChangesAsync();
        });
        var tempRsaClient = await SignInAdmin(w.Browser(), "finals-temp-rsa", TeachWorld.Password);
        var guest = w.Browser();

        async Task AssertAdminDenied(HttpClient client, HttpStatusCode expected, string rev, int scheduleId)
        {
            Assert.Equal(expected, (await client.GetAsync(path)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync(path + "/winter-2026")).StatusCode);
            Assert.Equal(expected, (await client.GetAsync(path + "/winter-2026.pdf")).StatusCode);
            Assert.Equal(expected, (await client.PostAsync(path + "/pdf", new MultipartFormDataContent())).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync(path + "/review", new { revision = rev, id = (int?)null, name = "A", exams = exam })).StatusCode);
            Assert.Equal(expected, (await PostPublish(client, w.Semester, rev, null, "A", exam, "rev")).StatusCode);
            Assert.Equal(expected, (await PutMode(client, w.Semester, true, rev)).StatusCode);
            Assert.Equal(expected, (await PostWithdraw(client, w.Semester, scheduleId, rev)).StatusCode);
        }

        var initial = await Board(w.Owner, w.Semester);
        var rev = Revision(initial);

        await AssertAdminDenied(guest, HttpStatusCode.Unauthorized, rev, 1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/me/finals")).StatusCode);

        await AssertAdminDenied(w.Students[0], HttpStatusCode.Forbidden, rev, 1);
        await AssertAdminDenied(w.Students[1], HttpStatusCode.Forbidden, rev, 1);
        await AssertAdminDenied(w.Teacher1, HttpStatusCode.Forbidden, rev, 1);
        await AssertAdminDenied(tempRsaClient, HttpStatusCode.Forbidden, rev, 1);

        // RSA can read, review, publish, toggle and withdraw just like Owner.
        Assert.Equal(rev, Revision(await Board(w.Rsa, w.Semester)));
        var published = await ReviewAndPublish(w.Rsa, w.Semester, rev, null, "RSA Schedule", exam);
        var scheduleId = Assert.Single(published.GetProperty("schedules").EnumerateArray()).GetProperty("id").GetInt32();
        var enabled = await Json(await PutMode(w.Rsa, w.Semester, true, Revision(published)));
        Assert.True(enabled.GetProperty("enabled").GetBoolean());

        // Student endpoint is student-only even when Finals Mode is on.
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Owner.GetAsync("/api/me/finals")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Rsa.GetAsync("/api/me/finals")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Teacher1.GetAsync("/api/me/finals")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Students[1].GetAsync("/api/me/finals")).StatusCode);

        // Owner can withdraw RSA's schedule.
        var afterWithdraw = await Json(await PostWithdraw(w.Owner, w.Semester, scheduleId, Revision(enabled)));
        Assert.Empty(afterWithdraw.GetProperty("schedules").EnumerateArray());
        Assert.False(afterWithdraw.GetProperty("enabled").GetBoolean());

        // Unknown semester returns 404 across admin endpoints.
        const int missing = 999999;
        var missingPath = FinalsPath(missing);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.GetAsync(missingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.PostAsJsonAsync(missingPath + "/review", new { revision = rev, id = (int?)null, name = "X", exams = exam })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostPublish(w.Owner, missing, rev, null, "X", exam, "rev")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutMode(w.Owner, missing, true, rev)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostWithdraw(w.Owner, missing, 1, rev)).StatusCode);
    }

    [Fact]
    public async Task Staff_revoked_after_authentication_cannot_activate_finals()
    {
        var gate = new BeforeLock();
        using var w = await TeachWorld.Create(configure: b => b.ConfigureTestServices(s =>
            s.ConfigureDbContext<AppDb>(o => o.AddInterceptors(gate))));
        var board = await ReviewAndPublish(w.Owner, w.Semester, Revision(await Board(w.Owner, w.Semester)),
            null, "Winter", [Exam(["CS2201"], "Data structures", "2027-01-03")]);
        gate.Once = () => w.Db(db => db.AdminUsers.Where(a => a.Username == TeachWorld.RsaName)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.MustChangePassword, true)));
        Assert.Equal(HttpStatusCode.Forbidden, (await PutMode(w.Rsa, w.Semester, true, Revision(board))).StatusCode);
        Assert.False((await Board(w.Owner, w.Semester)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Prepared_and_uploaded_pdf_create_identical_drafts_and_never_publish_on_read()
    {
        using var w = await TeachWorld.Create();
        var path = FinalsPath(w.Semester);
        using var response = await w.Owner.GetAsync(path);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var original = await Json(response);
        Assert.Equal(FinalsPdf.Winter.Length > 0, original.GetProperty("winter2026").GetBoolean());

        async Task<HttpResponseMessage> Upload(byte[] bytes, string name = "exams.pdf")
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", name } };
            return await w.Rsa.PostAsync(path + "/pdf", form);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload([])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload("%PDF-corrupt"u8.ToArray())).StatusCode);
        var sample = FinalsPdfTests.SampleTable();
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(sample, "wrong.csv")).StatusCode);
        var preview = await Json(await Upload(sample));
        Assert.Equal(3, preview.GetProperty("exams").GetArrayLength());
        Assert.Equal(Revision(original), Revision(await Board(w.Owner, w.Semester)));
        if (FinalsPdf.Winter.Length == 0)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.GetAsync(path + "/winter-2026")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await w.Rsa.GetAsync(path + "/winter-2026.pdf")).StatusCode);
            return;
        }
        var prepared = await Json(await w.Owner.GetAsync(path + "/winter-2026"));
        Assert.Equal(FinalsPdf.Winter, await w.Rsa.GetByteArrayAsync(path + "/winter-2026.pdf"));
        var uploaded = await Json(await Upload(FinalsPdf.Winter, "reissued.PDF"));
        Assert.Equal(prepared.GetRawText(), uploaded.GetRawText());
        Assert.Equal(95, uploaded.GetProperty("exams").GetArrayLength());
        Assert.Equal(37, uploaded.GetProperty("exams").EnumerateArray().Count(e => e.GetProperty("end").GetString() == "14:00"));
        Assert.Equal(Revision(original), Revision(await Board(w.Owner, w.Semester)));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);

        // The three students picked different aliases of the same printed exam.
        var published = await ReviewAndPublish(w.Owner, w.Semester, Revision(original), null, "Bachelor",
            [.. uploaded.GetProperty("exams").EnumerateArray().Cast<object>()]);
        await Json(await PutMode(w.Owner, w.Semester, true, Revision(published)));
        string[] expectedCodes = ["BE 1 101", "IBSM 1 101", "LOG 1 101"];
        for (var i = 0; i < expectedCodes.Length; i++)
        {
            var timetable = await Json(await w.Students[i].GetAsync("/api/me/timetable"));
            var exam = Assert.Single(timetable.GetProperty("finals").GetProperty("exams").EnumerateArray());
            Assert.Equal("Business Mathematics 1", exam.GetProperty("title").GetString());
            Assert.Equal([expectedCodes[i]], Strings(exam.GetProperty("codes")));
        }
    }

    [Fact]
    public async Task Switching_semesters_restores_classes_without_discarding_either_semesters_exams()
    {
        using var w = await TeachWorld.Create();
        var spring = await Json(await w.Owner.PostAsJsonAsync("/api/admin/semesters", new { term = "Spring", year = 2027 }));
        var id = spring.GetProperty("id").GetInt32();
        await w.Db(async db =>
        {
            db.Courses.Add(new Course { SemesterId = id, Code = "CS2000", Name = "Spring course", Sections = [new Section { Number = "1" }] });
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.GetAsync(FinalsPath(id) + "/winter-2026.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.GetAsync(FinalsPath(id) + "/winter-2026")).StatusCode);
        var current = await ReviewAndPublish(w.Owner, w.Semester, Revision(await Board(w.Owner, w.Semester)),
            null, "Winter", [Exam(["CS2201"], "Data structures", "2027-01-03")]);
        await Json(await PutMode(w.Owner, w.Semester, true, Revision(current)));
        var springSet = await ReviewAndPublish(w.Owner, id, Revision(await Board(w.Owner, id)),
            null, "Spring", [Exam(["CS2000"], "Spring course", "2027-05-03")]);
        // Editing or turning off an inactive semester must not affect the live one.
        await Json(await PutMode(w.Owner, id, false, Revision(springSet)));
        Assert.True((await Board(w.Owner, w.Semester)).GetProperty("enabled").GetBoolean());
        foreach (var semesterId in new[] { id, w.Semester })
        {
            await Json(await w.Owner.PostAsync($"/api/admin/semesters/{semesterId}/publish", null));
            var board = await Board(w.Owner, semesterId);
            Assert.True(board.GetProperty("isCurrent").GetBoolean());
            Assert.False(board.GetProperty("enabled").GetBoolean());
            Assert.Single(board.GetProperty("schedules").EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);
        }
    }

    [Fact]
    public async Task Multiple_schedules_can_be_added_replaced_independently_and_isolated_per_semester()
    {
        using var w = await TeachWorld.Create();
        var initial = await Board(w.Owner, w.Semester);
        Assert.False(initial.GetProperty("enabled").GetBoolean());
        Assert.True(initial.GetProperty("isCurrent").GetBoolean());
        Assert.Empty(initial.GetProperty("schedules").EnumerateArray());
        var courseCodes = Strings(initial.GetProperty("courseCodes"));
        Assert.Contains("BE1101", courseCodes);
        Assert.Contains("CS2201", courseCodes);
        Assert.Contains("LS1001", courseCodes);
        var rev0 = Revision(initial);
        Assert.False(string.IsNullOrWhiteSpace(rev0));

        // 1. Owner adds Schedule A.
        var examsA = new[]
        {
            Exam(["CS2201"], "Data Structures", "2027-01-10", "09:00", "11:00", "Dr. Huda", "Hall 1", 1),
            Exam(["BE1101", "IBSM1101", "LOG1101"], "Business Economics", "2027-01-12", "12:00", "14:00", "Salim", "Hall 2", 2),
        };
        var reviewA = await Review(w.Owner, w.Semester, rev0, null, "Undergrad Finals", examsA);
        Assert.Empty(reviewA.GetProperty("problems").EnumerateArray());
        Assert.Empty(reviewA.GetProperty("unmatched").EnumerateArray());
        Assert.Equal(2, reviewA.GetProperty("added").GetInt32());
        Assert.Equal(0, reviewA.GetProperty("removed").GetInt32());
        Assert.Equal(0, reviewA.GetProperty("changed").GetInt32());

        var boardA = await Json(await PostPublish(w.Owner, w.Semester, rev0, null, "Undergrad Finals", examsA,
            reviewA.GetProperty("reviewRevision").GetString()));
        var revA = Revision(boardA);
        Assert.NotEqual(rev0, revA);
        Assert.False(boardA.GetProperty("enabled").GetBoolean());
        var schedA = Assert.Single(boardA.GetProperty("schedules").EnumerateArray());
        var schedAId = schedA.GetProperty("id").GetInt32();
        Assert.True(schedAId > 0);
        Assert.Equal("Undergrad Finals", schedA.GetProperty("name").GetString());
        Assert.False(string.IsNullOrWhiteSpace(schedA.GetProperty("publishedAt").GetString()));
        Assert.Equal(2, schedA.GetProperty("exams").GetArrayLength());
        Assert.Equal(1, schedA.GetProperty("exams")[0].GetProperty("page").GetInt32());

        // 2. RSA adds Schedule B (including an unmatched code, which is reported without blocking).
        w.Time.Advance(TimeSpan.FromMinutes(5));
        var examsB = new[]
        {
            Exam(["LS1001"], "Academic English", "2027-01-14", "09:00", "11:00", "Language Dept", "Hall 3", 1),
            Exam(["VIS900"], "Visiting Seminar", "2027-01-15", "10:00", "12:00", "Guest", "Hall 4", null),
        };
        var reviewB = await Review(w.Rsa, w.Semester, revA, null, "Life Skills Finals", examsB);
        Assert.Empty(reviewB.GetProperty("problems").EnumerateArray());
        Assert.Equal(["VIS900"], Strings(reviewB.GetProperty("unmatched")));
        Assert.Equal(2, reviewB.GetProperty("added").GetInt32());
        Assert.Equal(0, reviewB.GetProperty("removed").GetInt32());
        Assert.Equal(0, reviewB.GetProperty("changed").GetInt32());

        var boardAB = await Json(await PostPublish(w.Rsa, w.Semester, revA, null, "Life Skills Finals", examsB,
            reviewB.GetProperty("reviewRevision").GetString()));
        var revAB = Revision(boardAB);
        Assert.NotEqual(revA, revAB);
        var schedulesAB = boardAB.GetProperty("schedules").EnumerateArray().ToArray();
        Assert.Equal(2, schedulesAB.Length);
        var schedBBefore = schedulesAB.Single(s => s.GetProperty("name").GetString() == "Life Skills Finals");
        var schedBId = schedBBefore.GetProperty("id").GetInt32();
        Assert.NotEqual(schedAId, schedBId);

        // 3. Owner replaces only Schedule A: 1 changed, 1 removed, 1 added; Schedule B stays untouched.
        w.Time.Advance(TimeSpan.FromMinutes(5));
        var replacedA = new[]
        {
            Exam(["BE1101", "IBSM1101", "LOG1101"], "Business Economics", "2027-01-12", "12:00", "14:00", "Salim", "Hall 9", 2),
            Exam(["CS2201-L"], "Data Structures Lab", "2027-01-13", "08:30", "10:30", "Lab Staff", "Lab L2", 1),
        };
        var reviewReplace = await Review(w.Owner, w.Semester, revAB, schedAId, "Undergrad Finals", replacedA);
        Assert.Empty(reviewReplace.GetProperty("problems").EnumerateArray());
        Assert.Equal(1, reviewReplace.GetProperty("added").GetInt32());
        Assert.Equal(1, reviewReplace.GetProperty("removed").GetInt32());
        Assert.Equal(1, reviewReplace.GetProperty("changed").GetInt32());

        var boardAfterReplace = await Json(await PostPublish(w.Owner, w.Semester, revAB, schedAId, "Undergrad Finals", replacedA,
            reviewReplace.GetProperty("reviewRevision").GetString()));
        var revAfterReplace = Revision(boardAfterReplace);
        Assert.NotEqual(revAB, revAfterReplace);
        var schedulesAfter = boardAfterReplace.GetProperty("schedules").EnumerateArray().ToArray();
        Assert.Equal(2, schedulesAfter.Length);
        var schedAAfter = schedulesAfter.Single(s => s.GetProperty("id").GetInt32() == schedAId);
        var schedBAfter = schedulesAfter.Single(s => s.GetProperty("id").GetInt32() == schedBId);
        Assert.Equal("Hall 9", schedAAfter.GetProperty("exams")[0].GetProperty("room").GetString());
        Assert.Equal(schedBBefore.GetRawText(), schedBAfter.GetRawText());

        // 4. A second non-current semester has an independent revision and cannot cross-contaminate.
        var otherSemester = (await Json(await w.Owner.PostAsJsonAsync("/api/admin/semesters", new { term = "Spring", year = 2027 })))
            .GetProperty("id").GetInt32();
        var otherBoard0 = await Board(w.Owner, otherSemester);
        Assert.False(otherBoard0.GetProperty("isCurrent").GetBoolean());
        Assert.False(otherBoard0.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(revAfterReplace, Revision(otherBoard0));

        var otherPublished = await ReviewAndPublish(w.Owner, otherSemester, Revision(otherBoard0), null, "Spring Finals",
            [Exam(["SP101"], "Spring Course", "2027-05-20")]);
        var otherScheduleId = Assert.Single(otherPublished.GetProperty("schedules").EnumerateArray()).GetProperty("id").GetInt32();

        // Current semester revision and schedules are unaffected by the other semester's publish.
        Assert.Equal(revAfterReplace, Revision(await Board(w.Owner, w.Semester)));
        Assert.Equal(2, (await Board(w.Owner, w.Semester)).GetProperty("schedules").GetArrayLength());

        // Enabling Finals Mode on a non-current semester is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await PutMode(w.Owner, otherSemester, true, Revision(otherPublished))).StatusCode);
        Assert.False((await Board(w.Owner, otherSemester)).GetProperty("enabled").GetBoolean());

        // Cross-semester withdrawal is refused.
        Assert.Equal(HttpStatusCode.NotFound, (await PostWithdraw(w.Owner, w.Semester, otherScheduleId, revAfterReplace)).StatusCode);
    }

    [Fact]
    public void Replacing_a_schedule_identifies_the_right_sitting_even_if_earlier_rows_were_removed()
    {
        var first = new ExamRow(["CS210"], "Systems", "2027-01-10", "09:00", "11:00");
        var second = first with { Date = "2027-01-11" };
        var moved = first with { Codes = ["CS211"], Title = "Databases" };
        var before = new ScheduleView(1, "Bachelor", [first, second, moved], DateTimeOffset.UtcNow);
        var board = new FinalsCatalog.Board("r", false, true, [before], ["CS210", "CS211"], false);
        var review = FinalsCatalog.Check(board,
            new("r", 1, before.Name, [moved with { Date = "2027-01-12" }, second]), "owner");
        Assert.Equal((0, 1, 1), (review.Added, review.Changed, review.Removed));
        Assert.Contains(new FinalsCatalog.Difference(1, null), review.Differences);
        Assert.Contains(new FinalsCatalog.Difference(3, 1), review.Differences);
    }

    [Fact]
    public async Task Stale_revisions_and_tampered_or_cross_actor_publishes_are_rejected()
    {
        using var w = await TeachWorld.Create();
        var rev0 = Revision(await Board(w.Owner, w.Semester));
        Assert.Equal(rev0, Revision(await Board(w.Rsa, w.Semester)));

        var firstExams = new[] { Exam(["CS2201"], "Data Structures", "2027-01-10") };
        var secondExams = new[] { Exam(["LS1001"], "Academic English", "2027-01-14", "09:00", "11:00", "Dept", "Hall A", 1) };

        // Missing revision is rejected as stale on every write endpoint.
        await Conflict(await w.Owner.PostAsJsonAsync(FinalsPath(w.Semester) + "/review",
            new { revision = (string?)null, id = (int?)null, name = "First", exams = firstExams }));
        await Conflict(await PostPublish(w.Owner, w.Semester, null, null, "First", firstExams, "rev"));
        await Conflict(await PutMode(w.Owner, w.Semester, true, null));

        // Owner publishes; RSA's rev0 is now stale for review, publish, mode and withdraw.
        var board1 = await ReviewAndPublish(w.Owner, w.Semester, rev0, null, "First", firstExams);
        var rev1 = Revision(board1);
        var scheduleId = Assert.Single(board1.GetProperty("schedules").EnumerateArray()).GetProperty("id").GetInt32();

        await Conflict(await w.Rsa.PostAsJsonAsync(FinalsPath(w.Semester) + "/review",
            new { revision = rev0, id = (int?)null, name = "Second", exams = secondExams }));
        await Conflict(await PostPublish(w.Rsa, w.Semester, rev0, null, "Second", secondExams, "rev"));
        await Conflict(await PutMode(w.Rsa, w.Semester, true, rev0));
        await Conflict(await PostWithdraw(w.Rsa, w.Semester, scheduleId, rev0));

        // Owner reviews Schedule 2 against rev1.
        var review = await Review(w.Owner, w.Semester, rev1, null, "Second", secondExams);
        var reviewRev = review.GetProperty("reviewRevision").GetString();
        Assert.False(string.IsNullOrEmpty(reviewRev));

        // Tampered publish bodies or mismatched review tokens are rejected with 409.
        await Conflict(await PostPublish(w.Owner, w.Semester, rev1, null, "Second", secondExams, null));
        await Conflict(await PostPublish(w.Owner, w.Semester, rev1, null, "Second", secondExams, "wrong-review-token"));
        await Conflict(await PostPublish(w.Owner, w.Semester, rev1, null, "Renamed After Review", secondExams, reviewRev));
        await Conflict(await PostPublish(w.Owner, w.Semester, rev1, scheduleId, "Second", secondExams, reviewRev));
        var tamperedExams = new[] { Exam(["LS1001"], "Academic English", "2027-01-14", "09:00", "11:00", "Dept", "Hall Z", 1) };
        await Conflict(await PostPublish(w.Owner, w.Semester, rev1, null, "Second", tamperedExams, reviewRev));

        // Another staff actor cannot replay Owner's reviewRevision.
        await Conflict(await PostPublish(w.Rsa, w.Semester, rev1, null, "Second", secondExams, reviewRev));

        // None of the rejected writes changed the board.
        var still = await Board(w.Owner, w.Semester);
        Assert.Equal(rev1, Revision(still));
        Assert.Single(still.GetProperty("schedules").EnumerateArray());

        // Changing the semester's course list invalidates rev1 for subsequent writes.
        await w.Db(async db =>
        {
            db.Courses.Add(new Course { SemesterId = w.Semester, Code = "NEW401", Name = "New Course", Type = CourseType.Elective, Year = 4 });
            await db.SaveChangesAsync();
        });
        await Conflict(await PostPublish(w.Owner, w.Semester, rev1, null, "Second", secondExams, reviewRev));
        await Conflict(await PutMode(w.Owner, w.Semester, true, rev1));
        Assert.NotEqual(rev1, Revision(await Board(w.Owner, w.Semester)));
    }

    [Fact]
    public async Task Duplicate_slots_duplicate_names_and_invalid_rows_are_flagged_in_review()
    {
        using var w = await TeachWorld.Create();
        var rev0 = Revision(await Board(w.Owner, w.Semester));

        // 1. Same course code at the same date and start time within one draft (case/whitespace insensitive) is a blocking problem.
        var intraDuplicate = new[]
        {
            Exam(["CS2201"], "Data Structures", "2027-01-10", "09:00", "11:00"),
            Exam(["  cs 2201  "], "Data Structures Duplicate", "2027-01-10", "09:00", "10:30"),
        };
        var intraReview = await Review(w.Owner, w.Semester, rev0, null, "Intra Dup", intraDuplicate);
        Assert.Equal(JsonValueKind.Null, intraReview.GetProperty("reviewRevision").ValueKind);
        var intraProblem = Assert.Single(intraReview.GetProperty("problems").EnumerateArray());
        Assert.Equal(2, intraProblem.GetProperty("row").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostPublish(w.Owner, w.Semester, rev0, null, "Intra Dup", intraDuplicate, null)).StatusCode);

        // 2. Same course code at two different times is allowed with a warning.
        var twoSittings = new[]
        {
            Exam(["CS2201"], "Data Structures Part 1", "2027-01-10", "09:00", "11:00"),
            Exam(["cs 2201"], "Data Structures Part 2", "2027-01-12", "09:00", "11:00"),
        };
        var multiReview = await Review(w.Owner, w.Semester, rev0, null, "Two Sittings", twoSittings);
        Assert.Empty(multiReview.GetProperty("problems").EnumerateArray());
        Assert.False(string.IsNullOrEmpty(multiReview.GetProperty("reviewRevision").GetString()));
        Assert.NotEmpty(multiReview.GetProperty("warnings").EnumerateArray());

        // Publish a clean first schedule.
        var mainExams = new[] { Exam(["CS2201"], "Data Structures", "2027-01-10", "09:00", "11:00") };
        var board1 = await ReviewAndPublish(w.Owner, w.Semester, rev0, null, "Main Finals", mainExams);
        var rev1 = Revision(board1);
        var mainId = Assert.Single(board1.GetProperty("schedules").EnumerateArray()).GetProperty("id").GetInt32();

        // 3. Cross-schedule duplicate (same normalized code, date, start) blocks a new schedule.
        var crossDuplicate = new[] { Exam(["cs 2201"], "Data Structures", "2027-01-10", "09:00", "12:00") };
        var crossReview = await Review(w.Owner, w.Semester, rev1, null, "Other Finals", crossDuplicate);
        Assert.Equal(JsonValueKind.Null, crossReview.GetProperty("reviewRevision").ValueKind);
        Assert.Contains(crossReview.GetProperty("problems").EnumerateArray(), p => p.GetProperty("row").GetInt32() == 1);

        // 4. Cross-schedule same code at a different time warns instead of blocking.
        var crossDifferentTime = new[] { Exam(["CS2201"], "Data Structures Retake", "2027-01-16", "09:00", "11:00") };
        var crossWarn = await Review(w.Owner, w.Semester, rev1, null, "Retake Finals", crossDifferentTime);
        Assert.Empty(crossWarn.GetProperty("problems").EnumerateArray());
        Assert.False(string.IsNullOrEmpty(crossWarn.GetProperty("reviewRevision").GetString()));
        Assert.NotEmpty(crossWarn.GetProperty("warnings").EnumerateArray());

        // 5. Duplicate schedule name (case-insensitive, trimmed) blocks adding a new schedule.
        var dupName = await Review(w.Owner, w.Semester, rev1, null, "  main finals  ",
            [Exam(["LS1001"], "Academic English", "2027-01-14")]);
        Assert.Equal(JsonValueKind.Null, dupName.GetProperty("reviewRevision").ValueKind);
        Assert.Contains(dupName.GetProperty("problems").EnumerateArray(), p => p.GetProperty("row").GetInt32() == 0);

        // 6. Replacing the existing schedule with its own name and slot does not self-conflict.
        var selfReplace = await Review(w.Owner, w.Semester, rev1, mainId, "Main Finals",
            [Exam(["CS2201"], "Data Structures", "2027-01-10", "09:00", "11:00", "Dr. Huda", "Hall B", 1)]);
        Assert.Empty(selfReplace.GetProperty("problems").EnumerateArray());
        Assert.False(string.IsNullOrEmpty(selfReplace.GetProperty("reviewRevision").GetString()));
        Assert.Equal(1, selfReplace.GetProperty("changed").GetInt32());

        // 7. Invalid exam rows report 1-based row numbers and cannot be published.
        var invalidRows = new[]
        {
            Exam([], "No Code", "2027-01-11", "09:00", "11:00"),
            Exam(["LS1001"], " ", "2027-01-11", "09:00", "11:00"),
            Exam(["BE1101"], "Bad Date", "2027-99-99", "09:00", "11:00"),
            Exam(["LOG1101"], "Reversed Time", "2027-01-11", "14:00", "12:00"),
        };
        var invalidReview = await Review(w.Owner, w.Semester, rev1, null, "Invalid Rows", invalidRows);
        Assert.Equal(JsonValueKind.Null, invalidReview.GetProperty("reviewRevision").ValueKind);
        var badRows = invalidReview.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("row").GetInt32()).ToHashSet();
        Assert.Equal([1, 2, 3, 4], badRows.Order().ToArray());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostPublish(w.Owner, w.Semester, rev1, null, "Invalid Rows", invalidRows, null)).StatusCode);
    }

    [Fact]
    public async Task Finals_mode_toggle_requires_published_exams_and_last_withdrawal_turns_it_off()
    {
        using var w = await TeachWorld.Create();
        var rev0 = Revision(await Board(w.Owner, w.Semester));

        // Cannot enable without published schedules.
        Assert.Equal(HttpStatusCode.BadRequest, (await PutMode(w.Owner, w.Semester, true, rev0)).StatusCode);
        Assert.False((await Board(w.Owner, w.Semester)).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);
        Assert.False((await Json(await w.Students[0].GetAsync("/api/me/timetable"))).TryGetProperty("finals", out _));

        // Publish two schedules; mode remains off until explicitly enabled.
        var board1 = await ReviewAndPublish(w.Owner, w.Semester, rev0, null, "Schedule A",
            [Exam(["CS2201"], "Data Structures", "2027-01-10")]);
        var idA = Assert.Single(board1.GetProperty("schedules").EnumerateArray()).GetProperty("id").GetInt32();
        var board2 = await ReviewAndPublish(w.Owner, w.Semester, Revision(board1), null, "Schedule B",
            [Exam(["BE1101"], "Business Economics", "2027-01-11")]);
        var idB = board2.GetProperty("schedules").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Schedule B")
            .GetProperty("id").GetInt32();

        Assert.False(board2.GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);
        Assert.False((await Json(await w.Students[0].GetAsync("/api/me/timetable"))).TryGetProperty("finals", out _));

        // Turn Finals Mode on: students see both schedules and personal timetable finals.
        var enabled = await Json(await PutMode(w.Owner, w.Semester, true, Revision(board2)));
        Assert.True(enabled.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(Revision(board2), Revision(enabled));

        var meFinals = await Json(await w.Students[0].GetAsync("/api/me/finals"));
        Assert.Equal(["Schedule A", "Schedule B"],
            meFinals.GetProperty("schedules").EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToArray());
        Assert.True((await Json(await w.Students[0].GetAsync("/api/me/timetable"))).TryGetProperty("finals", out _));

        // Turn Finals Mode off: schedules stay published on admin board, but students get 404 and no timetable finals.
        var disabled = await Json(await PutMode(w.Owner, w.Semester, false, Revision(enabled)));
        Assert.False(disabled.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, disabled.GetProperty("schedules").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);
        Assert.False((await Json(await w.Students[0].GetAsync("/api/me/timetable"))).TryGetProperty("finals", out _));

        // Turn back on, withdraw first schedule: mode stays enabled with remaining schedule.
        var reenabled = await Json(await PutMode(w.Owner, w.Semester, true, Revision(disabled)));
        var afterFirst = await Json(await PostWithdraw(w.Owner, w.Semester, idA, Revision(reenabled)));
        Assert.True(afterFirst.GetProperty("enabled").GetBoolean());
        Assert.Equal(idB, Assert.Single(afterFirst.GetProperty("schedules").EnumerateArray()).GetProperty("id").GetInt32());
        var remainingMe = await Json(await w.Students[0].GetAsync("/api/me/finals"));
        Assert.Equal("Schedule B", Assert.Single(remainingMe.GetProperty("schedules").EnumerateArray()).GetProperty("name").GetString());

        // Withdraw last schedule: mode automatically turns off and cannot be re-enabled empty.
        var afterLast = await Json(await PostWithdraw(w.Owner, w.Semester, idB, Revision(afterFirst)));
        Assert.Empty(afterLast.GetProperty("schedules").EnumerateArray());
        Assert.False(afterLast.GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await w.Students[0].GetAsync("/api/me/finals")).StatusCode);
        Assert.False((await Json(await w.Students[0].GetAsync("/api/me/timetable"))).TryGetProperty("finals", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await PutMode(w.Owner, w.Semester, true, Revision(afterLast))).StatusCode);
    }

    [Fact]
    public async Task Personal_finals_match_by_normalized_code_deduplicate_shared_rows_ignore_title_only_matches_and_preserve_classes_and_picks()
    {
        using var w = await TeachWorld.Create();

        // Add two courses with the exact same title ("Calculus I") but different codes,
        // give Students[0] a second code from the shared Business Economics exam plus MATH101,
        // and add two dedicated students for no-match and same-title-different-code checks.
        var noMatchStudent = await w.SignInStudent("26-7091");
        var titleOnlyStudent = await w.SignInStudent("26-7092");

        await w.Db(async db =>
        {
            var major = await db.Majors.FirstAsync(m => m.Code == "CS");
            var math101 = new Course
            {
                SemesterId = w.Semester,
                Code = "MATH101",
                Name = "Calculus I",
                Type = CourseType.Core,
                Year = 1,
                Sections = [new Section { Number = "1", Meetings = [new Meeting { Day = 3, Start = new(10, 0), End = new(11, 30), Room = "M101" }] }],
            };
            var math102 = new Course
            {
                SemesterId = w.Semester,
                Code = "MATH102",
                Name = "Calculus I",
                Type = CourseType.Core,
                Year = 1,
                Sections = [new Section { Number = "1", Meetings = [new Meeting { Day = 4, Start = new(10, 0), End = new(11, 30), Room = "M102" }] }],
            };
            db.Courses.AddRange(math101, math102);
            await db.SaveChangesAsync();

            // Students[0] already has BE1101 + CS2201. Add IBSM1101 (second code on same shared exam) and MATH101.
            var ibsmSection = await db.Sections.FirstAsync(s => s.Course.SemesterId == w.Semester && s.Course.Code == "IBSM1101" && s.Number == "1");
            db.Picks.Add(new Pick { StudentId = w.StudentRowIds[0], CourseId = ibsmSection.CourseId, SectionId = ibsmSection.Id });
            db.Picks.Add(new Pick { StudentId = w.StudentRowIds[0], CourseId = math101.Id, SectionId = math101.Sections[0].Id });

            // noMatchStudent picks only LS1001 (no exam published for LS1001).
            var lsSection = await db.Sections.FirstAsync(s => s.Course.SemesterId == w.Semester && s.Course.Code == "LS1001" && s.Number == "1");
            var sNoMatch = await db.Students.SingleAsync(s => s.UniversityId == "26-7091");
            sNoMatch.MajorId = major.Id; sNoMatch.Year = 1; sNoMatch.SetupSemesterId = w.Semester; sNoMatch.SetupStep = "done"; sNoMatch.SetupCompletedAt = w.Time.GetUtcNow();
            db.Picks.Add(new Pick { StudentId = sNoMatch.Id, CourseId = lsSection.CourseId, SectionId = lsSection.Id });

            // titleOnlyStudent picks only MATH101 ("Calculus I").
            var sTitleOnly = await db.Students.SingleAsync(s => s.UniversityId == "26-7092");
            sTitleOnly.MajorId = major.Id; sTitleOnly.Year = 1; sTitleOnly.SetupSemesterId = w.Semester; sTitleOnly.SetupStep = "done"; sTitleOnly.SetupCompletedAt = w.Time.GetUtcNow();
            db.Picks.Add(new Pick { StudentId = sTitleOnly.Id, CourseId = math101.Id, SectionId = math101.Sections[0].Id });

            await db.SaveChangesAsync();
        });

        // Snapshot Students[0]'s picks and timetable structure before finals are published or enabled.
        var picksBefore = (await Json(await w.Students[0].GetAsync("/api/me/picks"))).GetRawText();
        var timetableBefore = await Json(await w.Students[0].GetAsync("/api/me/timetable"));
        Assert.False(timetableBefore.TryGetProperty("finals", out _));
        static (string Classes, string NeedsSection, string Clashes, string Slots, string Span) CoreTimetable(JsonElement t) => (
            t.GetProperty("classes").GetRawText(),
            t.GetProperty("needsSection").GetRawText(),
            t.GetProperty("clashes").GetRawText(),
            t.GetProperty("slots").GetRawText(),
            t.GetProperty("span").GetRawText());
        var beforeCore = CoreTimetable(timetableBefore);

        // Publish two schedules spanning two weeks:
        // - Schedule 1 (week of Sun 2027-01-10): shared BE/IBSM/LOG row with mixed case/spaces, plus padded lowercase cs 2201.
        // - Schedule 2 (week of Sun 2027-01-17): MATH102 ("Calculus I"), same title as MATH101 but different code.
        var rev0 = Revision(await Board(w.Owner, w.Semester));
        var board1 = await ReviewAndPublish(w.Owner, w.Semester, rev0, null, "Week 1 Finals",
        [
            Exam(["be 1101", "IBSM 1101", "log1101"], "Business Economics", "2027-01-11", "09:00", "11:00", "Salim", "Hall A", 1),
            Exam(["  cs 2201  "], "Data Structures", "2027-01-13", "12:00", "14:00", "Dr. Huda", "Hall B", 2),
        ]);
        var board2 = await ReviewAndPublish(w.Owner, w.Semester, Revision(board1), null, "Week 2 Finals",
        [
            Exam(["MATH102"], "Calculus I", "2027-01-19", "09:00", "11:00", "Dr. Noor", "Hall C", 1),
        ]);
        var sched2Id = board2.GetProperty("schedules").EnumerateArray()
            .Single(s => s.GetProperty("name").GetString() == "Week 2 Finals").GetProperty("id").GetInt32();
        var enabled = await Json(await PutMode(w.Owner, w.Semester, true, Revision(board2)));

        // 1. Students[0] picked BE1101, IBSM1101, CS2201 and MATH101:
        //    - shared row appears ONCE even though both BE1101 and IBSM1101 match
        //    - cs 2201 matches CS2201 case/whitespace insensitively
        //    - MATH102 ("Calculus I") is NOT matched by title alone
        //    - original picks and classes are completely preserved
        var timetableEnabled = await Json(await w.Students[0].GetAsync("/api/me/timetable"));
        Assert.Equal(picksBefore, (await Json(await w.Students[0].GetAsync("/api/me/picks"))).GetRawText());
        Assert.Equal(beforeCore, CoreTimetable(timetableEnabled));

        var finals0 = timetableEnabled.GetProperty("finals");
        Assert.Equal(["2027-01-10", "2027-01-17"], Strings(finals0.GetProperty("weeks")));
        var exams0 = finals0.GetProperty("exams").EnumerateArray().ToArray();
        Assert.Equal(2, exams0.Length);

        Assert.Equal("Business Economics", exams0[0].GetProperty("title").GetString());
        Assert.Equal("2027-01-11", exams0[0].GetProperty("date").GetString());
        Assert.Equal("09:00", exams0[0].GetProperty("start").GetString());
        Assert.Equal("11:00", exams0[0].GetProperty("end").GetString());
        Assert.Equal("Salim", exams0[0].GetProperty("examiner").GetString());
        Assert.Equal("Hall A", exams0[0].GetProperty("room").GetString());
        Assert.Equal(["be 1101", "IBSM 1101"], Strings(exams0[0].GetProperty("codes")));

        Assert.Equal("Data Structures", exams0[1].GetProperty("title").GetString());
        Assert.Equal("2027-01-13", exams0[1].GetProperty("date").GetString());
        Assert.Equal(["cs 2201"], Strings(exams0[1].GetProperty("codes")));

        // 2. Students[1] picked IBSM1101 and CS2201 -> gets the shared row once with only IBSM 1101, plus CS2201.
        var exams1 = (await Json(await w.Students[1].GetAsync("/api/me/timetable")))
            .GetProperty("finals").GetProperty("exams").EnumerateArray().ToArray();
        Assert.Equal(2, exams1.Length);
        Assert.Equal(["IBSM 1101"], Strings(exams1[0].GetProperty("codes")));
        Assert.Equal(["cs 2201"], Strings(exams1[1].GetProperty("codes")));

        // 3. Student who picked MATH101 ("Calculus I") gets 0 exams when only MATH102 ("Calculus I") is scheduled.
        var titleOnlyFinals = (await Json(await titleOnlyStudent.GetAsync("/api/me/timetable"))).GetProperty("finals");
        Assert.Empty(titleOnlyFinals.GetProperty("exams").EnumerateArray());
        Assert.Equal(["2027-01-10", "2027-01-17"], Strings(titleOnlyFinals.GetProperty("weeks")));

        // 4. Student with no matching exam gets empty personal exams, full exam weeks, and still receives all active schedules on /api/me/finals.
        var noMatchFinals = (await Json(await noMatchStudent.GetAsync("/api/me/timetable"))).GetProperty("finals");
        Assert.Empty(noMatchFinals.GetProperty("exams").EnumerateArray());
        Assert.Equal(["2027-01-10", "2027-01-17"], Strings(noMatchFinals.GetProperty("weeks")));
        var allSchedules = (await Json(await noMatchStudent.GetAsync("/api/me/finals"))).GetProperty("schedules").EnumerateArray().ToArray();
        Assert.Equal(2, allSchedules.Length);
        Assert.Equal(3, allSchedules.Sum(s => s.GetProperty("exams").GetArrayLength()));

        // 5. Adding an exam with code "math 101" (different title) matches titleOnlyStudent by code.
        var replaced2 = await ReviewAndPublish(w.Owner, w.Semester, Revision(enabled), sched2Id, "Week 2 Finals",
        [
            Exam(["MATH102"], "Calculus I", "2027-01-19", "09:00", "11:00", "Dr. Noor", "Hall C", 1),
            Exam(["math 101"], "Completely Different Exam Title", "2027-01-20", "10:00", "12:00", "Dr. Ali", "Hall D", 1),
        ]);
        var matchedNow = Assert.Single((await Json(await titleOnlyStudent.GetAsync("/api/me/timetable")))
            .GetProperty("finals").GetProperty("exams").EnumerateArray());
        Assert.Equal("Completely Different Exam Title", matchedNow.GetProperty("title").GetString());
        Assert.Equal(["math 101"], Strings(matchedNow.GetProperty("codes")));

        // 6. Disabling Finals Mode removes timetable.finals while keeping picks and classes intact.
        await Json(await PutMode(w.Owner, w.Semester, false, Revision(replaced2)));
        var timetableDisabled = await Json(await w.Students[0].GetAsync("/api/me/timetable"));
        Assert.False(timetableDisabled.TryGetProperty("finals", out _));
        Assert.Equal(picksBefore, (await Json(await w.Students[0].GetAsync("/api/me/picks"))).GetRawText());
        Assert.Equal(beforeCore, CoreTimetable(timetableDisabled));
    }
}
