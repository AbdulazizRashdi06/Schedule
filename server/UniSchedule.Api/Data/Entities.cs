using System.ComponentModel.DataAnnotations.Schema;

namespace UniSchedule.Api.Data;

public enum CourseType { Core, LS, Elective }

public enum AdminRole { Rsa, Owner }

/// <summary>Anyone with a valid university ID. Owners are students with <see cref="IsOwner"/>.</summary>
public class Student
{
    public int Id { get; set; }
    /// <summary>"24-0161".</summary>
    public string UniversityId { get; set; } = "";
    public string Email { get; set; } = "";
    public bool IsOwner { get; set; }
    public int? MajorId { get; set; }
    public Major? Major { get; set; }
    /// <summary>Study year: 0 is the foundation year, then 1–5.</summary>
    public int? Year { get; set; }

    /// <summary>The semester the setup steps below belong to (null while nothing is published).</summary>
    public int? SetupSemesterId { get; set; }
    /// <summary>major, year, core, ls, electives, done, or waiting (nothing published yet).</summary>
    public string? SetupStep { get; set; }
    public DateTimeOffset? SetupCompletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    /// <summary>Secret in the student's calendar feed link (calendar apps can't sign in). Null until they first ask for the link.</summary>
    public string? CalendarToken { get; set; }
    /// <summary>Minutes before each class to send a reminder; null = no reminders.</summary>
    public int? RemindMinutes { get; set; }
    /// <summary>No notification when one of their classes changes (on by default once notifications are allowed).</summary>
    public bool MuteChanges { get; set; }
    public List<Pick> Picks { get; set; } = [];
}

/// <summary>A day with no classes in a semester (a public holiday, a break): weekly classes skip it everywhere.</summary>
public class DayOff
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>"National Day".</summary>
    public string Name { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A class session a student marked as missed, for their own absence count. Private to them.</summary>
public class Absence
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public int CourseId { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly Start { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A browser or installed app that accepts the student's notifications (Web Push).</summary>
public class PushSubscription
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Dashboard account with a username and password (RSA staff, or an owner without a student ID).</summary>
public class AdminUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public AdminRole Role { get; set; }
    public bool MustChangePassword { get; set; } = true;
    /// <summary>Wrong passwords since <see cref="FailedSince"/>; tries older than 15 minutes don't count.</summary>
    public int FailedLogins { get; set; }
    public DateTimeOffset? FailedSince { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    /// <summary>Goes up when the password is changed or reset: sign-ins from before then stop working.</summary>
    public int SessionVersion { get; set; }
}

public class LoginCode
{
    public int Id { get; set; }
    public string UniversityId { get; set; } = "";
    public string CodeHash { get; set; } = "";
    /// <summary>SHA-256 of the browser's sign-in cookie: only the browser that asked for the code can use it.</summary>
    public string ClientHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public int Attempts { get; set; }
}

public class Semester
{
    public int Id { get; set; }
    /// <summary>"Winter 2026".</summary>
    public string Name { get; set; } = "";
    /// <summary>Winter, Spring or Summer.</summary>
    public string Term { get; set; } = "";
    public int Year { get; set; }
    /// <summary>The published semester students see. At most one.</summary>
    public bool IsCurrent { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>The Sunday teaching week 1 starts on. Null = the first week with dated classes.</summary>
    public DateOnly? Week1Start { get; set; }
    /// <summary>The last teaching week's number, e.g. 14. Null = the last week with dated classes.</summary>
    public int? LastWeek { get; set; }
    public List<Course> Courses { get; set; } = [];

    /// <summary>The academic year starts with the winter semester. Spring 2027 belongs to 2026/27.</summary>
    [NotMapped]
    public int AcademicStartYear => Term.Equals("Winter", StringComparison.OrdinalIgnoreCase) ? Year : Year - 1;
}

/// <summary>One independently replaceable, reviewed exam table. No uploaded PDF or draft is stored.</summary>
public class FinalSchedule
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    public string Name { get; set; } = "";
    public string ExamsJson { get; set; } = "[]";
    public DateTimeOffset PublishedAt { get; set; }
}

public class Major
{
    public int Id { get; set; }
    /// <summary>Short code used in uploads, e.g. "CS".</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Family code, e.g. "COMP" for AI, CS and CYS. Majors in one family share their courses; null = on its own.</summary>
    public string? Family { get; set; }
    /// <summary>Electives this major allows on top of those the upload lists for it (by course code, so they survive semesters).</summary>
    public List<MajorElective> Electives { get; set; } = [];
}

public class MajorElective
{
    public int MajorId { get; set; }
    public Major Major { get; set; } = null!;
    public string CourseCode { get; set; } = "";
}

public class Course
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    public Semester Semester { get; set; } = null!;
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public CourseType Type { get; set; }
    /// <summary>Study year a core course belongs to (0 = foundation); null for LS and most electives.</summary>
    public int? Year { get; set; }
    public int? Credits { get; set; }
    public List<CourseMajor> Majors { get; set; } = [];
    public List<Section> Sections { get; set; } = [];
}

public class CourseMajor
{
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int MajorId { get; set; }
    public Major Major { get; set; } = null!;
}

public class Section
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    /// <summary>"1", "2", "L1".</summary>
    public string Number { get; set; } = "";
    public string Instructor { get; set; } = "";
    public List<Meeting> Meetings { get; set; } = [];
    /// <summary>Last edit of a published section; drives the "Changed" badge.</summary>
    public DateTimeOffset? ChangedAt { get; set; }
    public string? ChangeSummary { get; set; }
}

public class Meeting
{
    public int Id { get; set; }
    public int SectionId { get; set; }
    /// <summary>0 = Sunday … 6 = Saturday.</summary>
    public int Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public string Room { get; set; } = "";
    /// <summary>A class on one date only (timetables that change week to week). Null = every week on <see cref="Day"/>.</summary>
    public DateOnly? Date { get; set; }
}

/// <summary>A course a student takes this semester, and the section they picked (null until they pick one).</summary>
public class Pick
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int? SectionId { get; set; }
    public Section? Section { get; set; }
    /// <summary>The picked section was removed by a re-upload; the student needs to pick again.</summary>
    public bool SectionRemoved { get; set; }
    /// <summary>When the student last opened this class (clears the "Changed" badge).</summary>
    public DateTimeOffset? SeenAt { get; set; }
}

/// <summary>
/// A course ticked for students of one major (or one family) and study year when setup starts.
/// A major's own defaults for a year replace its family's; with neither, the course's Year and majors from the upload decide.
/// </summary>
public class CourseDefault
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int? MajorId { get; set; }
    /// <summary>Set instead of <see cref="MajorId"/> for a family default.</summary>
    public string? Family { get; set; }
    public int Year { get; set; }
}

/// <summary>A student's own slot (study time, gym, a meeting): every week on <see cref="Day"/>, or once on <see cref="Date"/>.</summary>
public class CustomSlot
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public int SemesterId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>0 = Sunday … 6 = Saturday (the date's weekday for a dated slot).</summary>
    public int Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public DateOnly? Date { get; set; }
    public string Place { get; set; } = "";
    /// <summary>Private note; only the student sees it.</summary>
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A note on a class: the whole course (<see cref="Date"/> null) or one session date of the author's section.
/// Private notes are the author's only; public ones are seen by classmates with the author's university ID.
/// </summary>
public class ClassNote
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    /// <summary>The section a session note belongs to (null for a whole-course note).</summary>
    public int? SectionId { get; set; }
    public Section? Section { get; set; }
    public DateOnly? Date { get; set; }
    public string Text { get; set; } = "";
    public bool IsPublic { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int ReportCount { get; set; }
    /// <summary>Set when staff hide a public note; students no longer see it.</summary>
    public DateTimeOffset? HiddenAt { get; set; }
}

/// <summary>One student's report of a public note (each student reports a note once).</summary>
public class NoteReport
{
    public int NoteId { get; set; }
    public int StudentId { get; set; }
}

/// <summary>A secret the Classy Sync browser extension sends to push the EduWave timetable. Only its SHA-256 is stored.</summary>
public class SyncToken
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    /// <summary>
    /// Also allowed to send students' enrollments (GUtech IT's push). Off for the Classy Sync extension's tokens,
    /// which only ever send the timetable.
    /// </summary>
    public bool CanSendEnrollments { get; set; }
}

/// <summary>A timetable the extension fetched from EduWave, waiting for staff to check and apply it like an upload.</summary>
public class PendingSync
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    /// <summary>The upload rows as JSON (<see cref="UniSchedule.Api.Schedule.ScheduleRow"/>).</summary>
    public string RowsJson { get; set; } = "";
    /// <summary>Course codes EduWave didn't answer for; their classes were kept as they were.</summary>
    public string Failed { get; set; } = "";
    public int Courses { get; set; }
    public int Classes { get; set; }
    public string Source { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
    public string? AppliedBy { get; set; }
}

/// <summary>
/// An outside API Classy reads, set up by owners: the whole timetable (<c>timetable</c>), or one student's courses
/// (<c>student-courses</c>, its URL holding <c>{studentId}</c>). Fields map the API's names to Classy's.
/// </summary>
public class Connection
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>An auth header to send, such as Authorization or X-Api-Key. Its value is stored encrypted.</summary>
    public string HeaderName { get; set; } = "";
    public string HeaderSecret { get; set; } = "";
    /// <summary>Where the list sits in the JSON reply, such as "data.items"; empty when the reply is the list.</summary>
    public string ListPath { get; set; } = "";
    /// <summary>JSON object: Classy field to path inside each item, e.g. {"code":"course.code","room":"location"}.</summary>
    public string FieldsJson { get; set; } = "{}";
    public bool Enabled { get; set; }
    /// <summary>Timetable only: fetch it every morning as a pending sync.</summary>
    public bool AutoDaily { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastResult { get; set; }
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A course GUtech says a student takes this semester, pushed with a sync token; offered as "Get my courses".</summary>
public class Enrollment
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    public string UniversityId { get; set; } = "";
    public string CourseCode { get; set; } = "";
    public string Section { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>
/// Students who want to see when they're all free (<c>friends</c>), or who share a car to uni (<c>car</c>).
/// People join only through the invite link; members see each other by the name they typed, never by university ID.
/// </summary>
public class StudyGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "friends";
    public string InviteCode { get; set; } = "";
    public int CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Car groups: minutes from home to uni, and how early to arrive before the first class.</summary>
    public int TravelMinutes { get; set; } = 30;
    public int ArriveEarlyMinutes { get; set; } = 10;
    public List<GroupMember> Members { get; set; } = [];
}

public class GroupMember
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public StudyGroup Group { get; set; } = null!;
    public int StudentId { get; set; }
    public string DisplayName { get; set; } = "";
    /// <summary>Off: the group only sees when this member is busy. On: also which class, when and where.</summary>
    public bool ShowClasses { get; set; }
    public DateTimeOffset JoinedAt { get; set; }
}

/// <summary>A "Rate Classy" message staff push to students. The newest open one is shown; pushing another closes it.</summary>
public class FeedbackPrompt
{
    public int Id { get; set; }
    public string Message { get; set; } = "";
    public string By { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>A student's answer to a prompt: a 1–5 rating and comment, or "Not now". One per student per prompt.</summary>
public class FeedbackResponse
{
    public int Id { get; set; }
    public int PromptId { get; set; }
    public int StudentId { get; set; }
    public int? Rating { get; set; }
    public string? Comment { get; set; }
    public bool Dismissed { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>A problem a student reported from the menu: free text plus the page they were on.</summary>
public class ProblemReport
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public string Text { get; set; } = "";
    public string? Page { get; set; }
    public DateTimeOffset At { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>A site-wide switch or value owners change in the dashboard, such as whether the public timetable API is on.</summary>
public class AppSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One applied upload, for "Recent uploads" on the dashboard home.</summary>
public class UploadLog
{
    public int Id { get; set; }
    public int SemesterId { get; set; }
    /// <summary>The uploaded file's name, or "Pasted rows".</summary>
    public string FileName { get; set; } = "";
    /// <summary>Username or university ID of whoever applied it.</summary>
    public string By { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Removed { get; set; }
}
