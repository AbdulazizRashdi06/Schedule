using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UniSchedule.Api.Admin;
using UniSchedule.Api.Data;
using static UniSchedule.Api.Schedule.ScheduleImport;

namespace UniSchedule.Api.Finals;

internal sealed record ScheduleView(int Id, string Name, ExamRow[] Exams, DateTimeOffset PublishedAt);
internal sealed record PersonalFinals(ExamRow[] Exams, string[] Weeks, DateTimeOffset UpdatedAt);

internal static class FinalsCatalog
{
    // Only the current semester may be active. A missing setting always means classes.
    internal const string ActiveSemester = "finals.active-semester";

    // A PDF is reviewed and replaced as one unit. Store only the validated rows of each
    // published schedule. Course IDs and sections can change during a class reimport.
    static async Task<ScheduleView[]> Published(IQueryable<FinalSchedule> query, CancellationToken ct)
    {
        var sets = await query.AsNoTracking().OrderBy(s => s.Id).ToListAsync(ct);
        return sets.Select(s => new ScheduleView(s.Id, s.Name, JsonSerializer.Deserialize<ExamRow[]>(s.ExamsJson)!, s.PublishedAt)).ToArray();
    }

    // Check visibility and read the rows together, including when the semester or mode changes.
    internal static Task<ScheduleView[]> Active(AppDb db, int? semesterId, CancellationToken ct)
    {
        var active = db.Semesters.Where(s => s.IsCurrent && db.AppSettings.Any(a =>
            a.Key == ActiveSemester && a.Value == s.Id.ToString()));
        if (semesterId.HasValue) active = active.Where(s => s.Id == semesterId.Value);
        return Published(db.FinalSchedules.Where(s => active.Any(t => t.Id == s.SemesterId)), ct);
    }

    internal static PersonalFinals Personal(ScheduleView[] schedules, IEnumerable<string> picks)
    {
        var selected = picks.Select(CodeKey).ToHashSet();
        var weeks = new SortedSet<string>(StringComparer.Ordinal);
        var mine = new List<ExamRow>();
        foreach (var exam in schedules.SelectMany(s => s.Exams))
        {
            var date = DateOnly.ParseExact(exam.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            weeks.Add(date.AddDays(-(int)date.DayOfWeek).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            var codes = exam.Codes.Where(c => selected.Contains(CodeKey(c))).ToArray();
            if (codes.Length != 0) mine.Add(exam with { Codes = codes, Page = null });
        }
        return new(mine.OrderBy(e => e.Date, StringComparer.Ordinal).ThenBy(e => e.Start, StringComparer.Ordinal)
            .ThenBy(e => e.Title, StringComparer.Ordinal).ToArray(), [.. weeks], schedules.Max(s => s.PublishedAt));
    }

    internal sealed record Board(string Revision, bool Enabled, bool IsCurrent, ScheduleView[] Schedules,
        string[] CourseCodes, bool Winter2026);

    internal static bool HasWinterSchedule(Semester? semester) => semester is { Year: 2026, Term: "Winter" } && FinalsPdf.Winter.Length > 0;

    internal static async Task<Board> Read(AppDb db, Semester semester, CancellationToken ct)
    {
        var courses = await db.Courses.AsNoTracking().Where(c => c.SemesterId == semester.Id)
            .OrderBy(c => c.Code).Select(c => c.Code).ToArrayAsync(ct);
        var schedules = await Published(db.FinalSchedules.Where(s => s.SemesterId == semester.Id), ct);
        var enabled = semester.IsCurrent && await db.AppSettings.AnyAsync(a =>
            a.Key == ActiveSemester && a.Value == semester.Id.ToString(), ct);
        var revision = StaffEdit.EditRevision(new { semester.Id, semester.IsCurrent, semester.PublishedAt, enabled, courses, schedules });
        return new(revision, enabled, semester.IsCurrent, schedules, courses, HasWinterSchedule(semester));
    }

    internal sealed record Draft(string? Revision, int? Id, string? Name, ExamRow[]? Exams, string? ReviewRevision = null);
    internal sealed record Problem(int Row, string Message);
    // One-based row numbers refer to the published table and the draft respectively.
    internal sealed record Difference(int? Before, int? After);
    internal sealed record Review(string? ReviewRevision, List<Problem> Problems, string[] Unmatched,
        List<string> Warnings, List<Difference> Differences)
    {
        public int Added => Differences.Count(d => d.Before == null);
        public int Removed => Differences.Count(d => d.After == null);
        public int Changed => Differences.Count - Added - Removed;
    }

    static bool Valid(string? text, int limit) => text is not null && text.Length <= limit && !text.Any(char.IsControl);
    static bool Clock(string? text, out TimeOnly value) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    internal static Review Check(Board board, Draft draft, string actor)
    {
        var problems = new List<Problem>();
        var warnings = new List<string>();
        var missing = new Dictionary<string, string>();
        var matches = board.CourseCodes.GroupBy(CodeKey).ToDictionary(g => g.Key, g => g.Count());
        var replacement = board.Schedules.FirstOrDefault(s => s.Id == draft.Id);
        var others = board.Schedules.Where(s => s.Id != draft.Id).ToArray();
        if (draft.Id != null && replacement == null) problems.Add(new(0, "Select a schedule in this semester."));
        if (string.IsNullOrWhiteSpace(draft.Name) || !Valid(draft.Name, 100)) problems.Add(new(0, "Give the schedule a name of up to 100 characters."));
        else if (others.Any(s => s.Name.Equals(draft.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            problems.Add(new(0, "That schedule already exists. Select Replace PDF or give this schedule another name."));
        if (draft.Exams is not { Length: > 0 and <= FinalsPdf.MaxRows } exams)
            return new(null, [.. problems, new(0, $"Include 1 to {FinalsPdf.MaxRows} exams.")], [], [], []);
        if (others.Sum(s => s.Exams.Length) + exams.Length > 4000)
            problems.Add(new(0, "Use at most 4,000 exams across all schedules in a semester."));

        var slots = new HashSet<(string Code, string Date, string Start)>();
        var seen = new HashSet<string>();
        var multiple = new HashSet<string>();
        foreach (var exam in others.SelectMany(s => s.Exams))
            foreach (var code in exam.Codes)
            {
                slots.Add((CodeKey(code), exam.Date, exam.Start));
                seen.Add(CodeKey(code));
            }
        for (var i = 0; i < exams.Length; i++)
        {
            var e = exams[i];
            if (e is null || e.Codes is not { Length: > 0 and <= 30 } ||
                e.Codes.Any(c => string.IsNullOrWhiteSpace(c) || !Valid(c, 128) || c.IndexOfAny(['/', ',', ';']) >= 0))
            {
                problems.Add(new(i + 1, "Enter one or more course codes, separated by slashes."));
                continue;
            }
            if (string.IsNullOrWhiteSpace(e.Title) || !Valid(e.Title, 300) || !Valid(e.Examiner, 200) || !Valid(e.Room, 120) || e.Page is < 1 or > 40)
                problems.Add(new(i + 1, "Check the course name (required, up to 300 characters), examiner, room and source page."));
            else if (e.Examiner.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var first, var last]
                && first == last && first.Any(char.IsDigit))
                warnings.Add($"Row {i + 1} ({e.Codes[0]}) lists “{e.Examiner}” as examiner. Check the entry before publishing.");
            if (!DateOnly.TryParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date.Year is < 2000 or > 2100)
                problems.Add(new(i + 1, "Enter a valid exam date."));
            if (!Clock(e.Start, out var start) || !Clock(e.End, out var end) || end <= start)
                problems.Add(new(i + 1, "Check the times. End must be after start on the same day."));
            else if (start.Hour < 6 || end.Hour >= 22 || end - start > TimeSpan.FromHours(6))
                warnings.Add($"Row {i + 1} has unusual hours. Check AM and PM.");
            foreach (var code in e.Codes)
            {
                var k = CodeKey(code);
                if (!slots.Add((k, e.Date, e.Start))) problems.Add(new(i + 1, $"{code} already has an exam at this date and time."));
                else if (!seen.Add(k)) multiple.Add(code);
                if (!matches.TryGetValue(k, out var count)) missing.TryAdd(k, code);
                else if (count > 1) problems.Add(new(i + 1, $"{code} matches multiple courses. Check the semester’s course codes."));
            }
        }
        if (multiple.Count > 0) warnings.Add($"More than one exam time for {string.Join(", ", multiple)}. Check for an older schedule.");
        if (problems.Count > 0) return new(null, problems, [.. missing.Values], warnings, []);
        var token = StaffEdit.EditRevision(new { actor, board.Revision, draft.Id, draft.Name, exams });
        return new(token, problems, [.. missing.Values], warnings, Compare(replacement?.Exams ?? [], exams));
    }

    static List<Difference> Compare(ExamRow[] published, ExamRow[] draft)
    {
        // Match unchanged times first. Removing one of two sittings for the same codes must
        // not make the remaining exam appear to have moved.
        static string Key(ExamRow e) => string.Join("/", e.Codes.Select(CodeKey).Order(StringComparer.Ordinal));
        var previous = published.Select((row, i) => (row, number: i + 1)).GroupBy(x => Key(x.row))
            .ToDictionary(g => g.Key, g => g.OrderBy(x => (x.row.Date, x.row.Start)).ToList());
        var differences = new List<Difference>();
        var unmatched = new List<int>();
        for (int i = 0; i < draft.Length; i++)
        {
            var row = draft[i];
            if (!previous.TryGetValue(Key(row), out var group)) { differences.Add(new(null, i + 1)); continue; }
            var exact = group.FindIndex(x => x.row.Date == row.Date && x.row.Start == row.Start);
            if (exact < 0) { unmatched.Add(i); continue; }
            var (old, number) = group[exact];
            group.RemoveAt(exact);
            if ((old.Title, old.End, old.Examiner, old.Room) != (row.Title.Trim(), row.End, row.Examiner.Trim(), row.Room.Trim()))
                differences.Add(new(number, i + 1));
        }
        foreach (int i in unmatched.OrderBy(i => (draft[i].Date, draft[i].Start)))
        {
            var group = previous[Key(draft[i])];
            differences.Add(new(group.Count == 0 ? null : group[0].number, i + 1));
            if (group.Count > 0) group.RemoveAt(0);
        }
        foreach (var old in previous.Values.SelectMany(group => group)) differences.Add(new(old.number, null));
        return differences;
    }
}
