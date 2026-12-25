using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using UniSchedule.Api.Data;

namespace UniSchedule.Api.Schedule;

/// <summary><paramref name="Date"/>: a class on that date only; null = every week.</summary>
public record ParsedMeeting(int Day, TimeOnly Start, TimeOnly End, string Room, DateOnly? Date = null)
{
    public static ParsedMeeting Of(Meeting m) => new(m.Day, m.Start, m.End, m.Room, m.Date);
}
public record ParsedSection(string Number, string Instructor, List<ParsedMeeting> Meetings);
public record ParsedCourse(string Code, string Name, CourseType Type, int? Year, int? Credits, List<string> Majors, List<ParsedSection> Sections);
public record RowIssue(int Line, string Message);

/// <summary>Validated upload, grouped by course and section.</summary>
public record ParsedSchedule(List<ParsedCourse> Courses, List<RowIssue> Errors, List<RowIssue> Warnings, int RowCount);

public record Change(string Kind, string Code, string? Section, string Detail);

public record ImportPreview(
    int Rows, int Courses, int Sections,
    List<RowIssue> Errors, List<RowIssue> Warnings, List<string> NewMajors,
    List<Change> Added, List<Change> Updated, List<Change> Removed,
    int StudentsAffected, bool CanApply,
    List<TeacherChangeEffect>? TeacherChanges = null);

/// <summary>
/// What applying would do to one teacher's change: <paramref name="Effect"/> is "dropped" (the university moved or
/// removed the class), "merged" (the timetable now shows what the teacher did) or "room-differs" (it stays, and the
/// teacher is told the university lists another room). <paramref name="What"/>: "Cancelled Tue 2 Dec 10:00".
/// </summary>
public record TeacherChangeEffect(string Effect, string Code, string Section, string What, string By);

public static class ScheduleImport
{
    public static string CodeKey(string code) => string.Concat(code.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    public static CourseType? ParseType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "core" or "c" or "required" or "major core" or "compulsory" => CourseType.Core,
        "ls" or "life skills" or "lifeskills" or "life skill" or "life-skills" or "general" => CourseType.LS,
        "elective" or "e" or "el" or "major elective" or "free elective" => CourseType.Elective,
        _ => null,
    };

    /// <summary>Year 0 in the file: "Foundation", "FY", "F" or "Foundation year".</summary>
    public static bool IsFoundation(string raw) => raw.Trim().ToLowerInvariant() is "foundation" or "foundation year" or "fy" or "f";

    public static List<string> SplitMajors(string raw) =>
        raw.Split([';', ',', '/', '|', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// <paramref name="families"/>: major families (FamilyCodesAsync). A family named where a major belongs is an error,
    /// since applying would make it a new major and the family's default courses would move to it.
    /// </summary>
    public static ParsedSchedule Parse(List<ScheduleRow> rows, IReadOnlySet<string>? families = null)
    {
        var errors = new List<RowIssue>();
        var warnings = new List<RowIssue>();
        var courses = new Dictionary<string, (ParsedCourse Course, Dictionary<string, ParsedSection> Sections)>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var rowErrors = new List<string>();
            if (row.Code.Length == 0) rowErrors.Add("course code is empty");
            if (row.Section.Length == 0) rowErrors.Add("section is empty");
            var type = row.Type.Length == 0 ? CourseType.Core : ParseType(row.Type);
            if (type is null) rowErrors.Add($"type \"{row.Type}\" should be Core, LS or Elective");
            DateOnly? date = null;
            List<int>? days;
            if (row.Date.Length > 0)
            {
                date = ParseDate(row.Date);
                if (date is null) rowErrors.Add($"can't read date \"{row.Date}\" (use 2026-09-21 or 21/09/2026)");
                days = date is null ? null : [(int)date.Value.DayOfWeek];
            }
            else
            {
                days = Timeslots.ParseDays(row.Days);
                if (days is null) rowErrors.Add(row.Days.Length == 0 ? "days are empty" : $"can't read days \"{row.Days}\"");
            }
            var time = Timeslots.ParseRangeLoose(row.Time);
            if (time is null) rowErrors.Add(row.Time.Length == 0 ? "time is empty" : $"can't read time \"{row.Time}\"");
            int? year = null;
            if (row.Year.Length > 0)
            {
                var digits = new string(row.Year.Where(char.IsAsciiDigit).ToArray());
                if (IsFoundation(row.Year)) year = 0;
                else if (int.TryParse(digits, out var y) && y is >= 0 and <= 6) year = y;
                else rowErrors.Add($"year \"{row.Year}\" should be Foundation or 1–5");
            }
            int? credits = int.TryParse(row.Credits, out var cr) && cr is > 0 and < 20 ? cr : null;
            var majors = SplitMajors(row.Majors);
            if (type == CourseType.Core && majors.Count == 0) rowErrors.Add("a core course needs a major");
            if (type != CourseType.LS && families is not null)
                foreach (var f in majors.Where(families.Contains)) rowErrors.Add($"\"{f}\" is a family of majors, not a major: list its majors instead");
            if (type == CourseType.Core && year is null) warnings.Add(new(row.Line, $"{row.Code}: core course has no year, so it won't be pre-ticked for anyone"));
            if (rowErrors.Count > 0)
            {
                // Named like the warnings, since the row number alone is easy to miscount.
                var where = row.Code.Length == 0 ? "" : row.Section.Length == 0 ? $"{row.Code}: " : $"{row.Code} section {row.Section}: ";
                errors.Add(new(row.Line, where + string.Join("; ", rowErrors)));
                continue;
            }
            if (row.Room.Length == 0) warnings.Add(new(row.Line, $"{row.Code} section {row.Section}: no room"));
            if (row.Instructor.Length == 0) warnings.Add(new(row.Line, $"{row.Code} section {row.Section}: no instructor"));

            var section = NormalizeSection(row.Section);
            if (!courses.TryGetValue(row.Code, out var entry))
            {
                var name = row.Name.Length > 0 ? row.Name : row.Code;
                entry = (new ParsedCourse(row.Code, name, type!.Value, year, credits, majors, []), new(StringComparer.OrdinalIgnoreCase));
                courses[row.Code] = entry;
            }
            else
            {
                var c = entry.Course;
                if (row.Name.Length > 0 && !string.Equals(c.Name, row.Name, StringComparison.OrdinalIgnoreCase) && c.Name != c.Code)
                    warnings.Add(new(row.Line, $"{row.Code}: name \"{row.Name}\" differs from earlier row (\"{c.Name}\"); using the first"));
                if (c.Type != type) warnings.Add(new(row.Line, $"{row.Code}: type differs from an earlier row; using {c.Type}"));
                foreach (var m in majors.Where(m => !c.Majors.Contains(m, StringComparer.OrdinalIgnoreCase))) c.Majors.Add(m);
            }
            if (!entry.Sections.TryGetValue(section, out var sec))
            {
                sec = new ParsedSection(section, row.Instructor, []);
                entry.Sections[section] = sec;
                entry.Course.Sections.Add(sec);
            }
            else if (row.Instructor.Length > 0 && sec.Instructor.Length > 0 && !string.Equals(sec.Instructor, row.Instructor, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(new(row.Line, $"{row.Code} section {section}: two instructors listed; using \"{sec.Instructor}\""));
            }
            else if (sec.Instructor.Length == 0 && row.Instructor.Length > 0)
            {
                var i = entry.Course.Sections.IndexOf(sec);
                sec = sec with { Instructor = row.Instructor };
                entry.Sections[section] = sec;
                entry.Course.Sections[i] = sec;
            }
            foreach (var d in days!)
            {
                var m = new ParsedMeeting(d, time!.Value.Start, time.Value.End, row.Room, date);
                if (sec.Meetings.Contains(m))
                {
                    if (date is null) warnings.Add(new(row.Line, $"{row.Code} section {section}: duplicate {Timeslots.DayNames[d]} meeting skipped"));
                    continue;
                }
                // Kept (a class can be listed in two rooms), but said, as the section editor won't add such a pair.
                if (sec.Meetings.Any(x => Overlap(x, m)))
                    warnings.Add(new(row.Line, $"{row.Code} section {section}: two meetings overlap on {(date is null ? Timeslots.DayNames[d] : date.Value.ToString("d MMM"))}"));
                sec.Meetings.Add(m);
            }
        }
        var list = courses.Values.Select(v => v.Course).OrderBy(c => c.Code).ToList();
        return new(list, errors, warnings, rows.Count);
    }

    static bool Overlap(ParsedMeeting a, ParsedMeeting b) =>
        a.Day == b.Day && a.Start < b.End && b.Start < a.End && (a.Date is null || b.Date is null || a.Date == b.Date);

    /// <summary>"2026-09-21", "21/09/2026", "21.09.2026" or EduWave's "Mon(21/09/2026)". Day first, as in Oman.</summary>
    public static DateOnly? ParseDate(string raw)
    {
        // [0-9], not \d: \d also matches Arabic-Indic digits, which int.Parse can't read.
        var iso = Regex.Match(raw, @"([0-9]{4})-([0-9]{1,2})-([0-9]{1,2})");
        if (iso.Success) return Make(int.Parse(iso.Groups[1].Value), int.Parse(iso.Groups[2].Value), int.Parse(iso.Groups[3].Value));
        var dmy = Regex.Match(raw, @"([0-9]{1,2})[/.\-]([0-9]{1,2})[/.\-]([0-9]{4})");
        return dmy.Success ? Make(int.Parse(dmy.Groups[3].Value), int.Parse(dmy.Groups[2].Value), int.Parse(dmy.Groups[1].Value)) : null;

        static DateOnly? Make(int y, int m, int d) => y is >= 2000 and <= 2100 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;
    }

    /// <summary>"01", "Sec 1", "S1" → "1"; anything else is kept as written.</summary>
    public static string NormalizeSection(string raw)
    {
        var t = raw.Trim();
        var lower = t.ToLowerInvariant();
        foreach (var prefix in new[] { "section", "sec.", "sec", "s" })
            if (lower.StartsWith(prefix) && lower.Length > prefix.Length && char.IsAsciiDigit(lower[prefix.Length..].TrimStart()[0]))
            { t = t[prefix.Length..].Trim(); break; }
        return int.TryParse(t, out var n) ? n.ToString() : t.ToUpperInvariant();
    }

    static string MeetingText(IEnumerable<ParsedMeeting> meetings)
    {
        var list = meetings.ToList();
        var weekly = string.Join(", ", list.Where(m => m.Date is null).OrderBy(m => m.Day).ThenBy(m => m.Start)
            .Select(m => $"{Timeslots.DayNames[m.Day]} {Timeslots.Format(m.Start)}–{Timeslots.Format(m.End)}{(m.Room.Length > 0 ? " " + m.Room : "")}"));
        var dated = list.Where(m => m.Date is not null).ToList();
        if (dated.Count == 0) return weekly;
        var span = $"{dated.Count} dated {(dated.Count == 1 ? "class" : "classes")}, {dated.Min(m => m.Date)!.Value:d MMM}–{dated.Max(m => m.Date)!.Value:d MMM}";
        return weekly.Length == 0 ? span : $"{weekly}; {span}";
    }

    static string Signature(IEnumerable<ParsedMeeting> meetings) =>
        string.Join("|", meetings.OrderBy(m => m.Date).ThenBy(m => m.Day).ThenBy(m => m.Start).Select(m => $"{m.Date}-{m.Day}-{m.Start}-{m.End}-{m.Room}"));

    /// <summary>Human summary of what changed in a section, e.g. "Room A101 → B202; Time Sun 08:00–09:15 → Mon 10:00–11:15".</summary>
    public static string? DescribeChange(string oldInstructor, IEnumerable<Meeting> oldMeetings, string newInstructor, IEnumerable<ParsedMeeting> newMeetings)
    {
        var oldList = oldMeetings.Select(ParsedMeeting.Of).ToList();
        var newList = newMeetings.ToList();
        var parts = new List<string>();
        if (oldList.Any(m => m.Date is not null) || newList.Any(m => m.Date is not null))
        {
            // Dated timetables: name the dates that changed rather than listing every class.
            var gone = oldList.Except(newList).ToList();
            var came = newList.Except(oldList).ToList();
            var dates = gone.Concat(came).Select(m => m.Date).Where(d => d is not null).Distinct().Order().Select(d => d!.Value.ToString("d MMM")).ToList();
            if (gone.Count + came.Count > 0)
                parts.Add(dates.Count == 0 ? "Times changed" : $"Changes on {string.Join(", ", dates.Take(4))}{(dates.Count > 4 ? $" and {dates.Count - 4} more" : "")}");
            if (!string.Equals(oldInstructor, newInstructor, StringComparison.Ordinal)) parts.Add($"Instructor: {(oldInstructor.Length > 0 ? oldInstructor : "none")} → {(newInstructor.Length > 0 ? newInstructor : "none")}");
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }
        // Sorted, so the same meetings listed in another order are no change.
        var oldSorted = oldList.OrderBy(m => m.Day).ThenBy(m => m.Start).ThenBy(m => m.End).ThenBy(m => m.Room, StringComparer.Ordinal).ToList();
        var newSorted = newList.OrderBy(m => m.Day).ThenBy(m => m.Start).ThenBy(m => m.End).ThenBy(m => m.Room, StringComparer.Ordinal).ToList();
        var oldTimes = string.Join(", ", oldSorted.Select(m => $"{Timeslots.DayNames[m.Day]} {Timeslots.Format(m.Start)}–{Timeslots.Format(m.End)}"));
        var newTimes = string.Join(", ", newSorted.Select(m => $"{Timeslots.DayNames[m.Day]} {Timeslots.Format(m.Start)}–{Timeslots.Format(m.End)}"));
        static string RoomText(string r) => r.Length > 0 ? r : "none";
        if (oldTimes != newTimes)
        {
            parts.Add($"Time: {oldTimes} → {newTimes}");
            var oldRooms = string.Join(", ", oldSorted.Select(m => m.Room).Where(r => r.Length > 0).Distinct().Order(StringComparer.Ordinal));
            var newRooms = string.Join(", ", newSorted.Select(m => m.Room).Where(r => r.Length > 0).Distinct().Order(StringComparer.Ordinal));
            if (oldRooms != newRooms) parts.Add($"Room: {RoomText(oldRooms)} → {RoomText(newRooms)}");
        }
        else
        {
            // Same times: compare each meeting's room, so moving one day's class to another room is caught.
            var moved = oldSorted.Zip(newSorted).Where(p => p.First.Room != p.Second.Room).ToList();
            if (moved.Count > 0 && moved.Count == oldSorted.Count && moved.Select(p => (p.First.Room, p.Second.Room)).Distinct().Count() == 1)
                parts.Add($"Room: {RoomText(moved[0].First.Room)} → {RoomText(moved[0].Second.Room)}");
            else if (moved.Count > 0)
                parts.Add("Room: " + string.Join(", ", moved.Select(p => $"{Timeslots.DayNames[p.First.Day]} {RoomText(p.First.Room)} → {RoomText(p.Second.Room)}")));
        }
        if (!string.Equals(oldInstructor, newInstructor, StringComparison.Ordinal)) parts.Add($"Instructor: {(oldInstructor.Length > 0 ? oldInstructor : "none")} → {(newInstructor.Length > 0 ? newInstructor : "none")}");
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    static async Task<List<Course>> LoadSemester(AppDb db, int semesterId, CancellationToken ct) =>
        await db.Courses.Where(c => c.SemesterId == semesterId)
            .Include(c => c.Majors).ThenInclude(cm => cm.Major)
            .Include(c => c.Sections).ThenInclude(s => s.Meetings)
            .AsSplitQuery()
            .ToListAsync(ct);

    /// <summary>Family codes that no major uses as its code or name, for Parse.</summary>
    public static async Task<IReadOnlySet<string>> FamilyCodesAsync(AppDb db, CancellationToken ct)
    {
        var majors = await db.Majors.ToListAsync(ct);
        return majors.Where(m => m.Family is not null).Select(m => m.Family!).Where(f => FindMajor(majors, f) is null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    static Major? FindMajor(List<Major> majors, string token) =>
        majors.FirstOrDefault(m => string.Equals(m.Code, token, StringComparison.OrdinalIgnoreCase))
        ?? majors.FirstOrDefault(m => string.Equals(m.Name, token, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Compares the upload with what the semester holds now, without saving anything. It also lists what applying
    /// would do to teachers' changes (<see cref="ImportPreview.TeacherChanges"/>): the same decision the apply makes,
    /// which decides again inside its own transaction.
    /// </summary>
    /// <param name="now">Left out: the system clock. Changes that are over by then are history and aren't listed.</param>
    public static async Task<ImportPreview> PreviewAsync(AppDb db, int semesterId, ParsedSchedule parsed, CancellationToken ct, DateTimeOffset? now = null)
    {
        var existing = await LoadSemester(db, semesterId, ct);
        // Normally there are no live changes, and nothing more is read.
        var live = (await db.ClassChanges.AsNoTracking().Where(c => c.SemesterId == semesterId && c.EndedAt == null && c.SectionId != null).ToListAsync(ct))
            .ToLookup(c => c.SectionId!.Value);
        var span = live.Count == 0 ? null : await SemesterSpan.ForAsync(db, await db.Semesters.AsNoTracking().FirstAsync(s => s.Id == semesterId, ct), ct);
        var effects = span is null ? null : new List<TeacherChangeEffect>();
        var at = now ?? DateTimeOffset.UtcNow;
        void Effects(Section sec, List<ParsedMeeting>? newMeetings)
        {
            if (span is not null && live[sec.Id].Any())
                effects!.AddRange(ClassChanges.Effects(live[sec.Id], sec.Meetings.Select(ParsedMeeting.Of).ToList(), newMeetings, span, at));
        }

        var majors = await db.Majors.ToListAsync(ct);
        var byCode = existing.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        var added = new List<Change>();
        var updated = new List<Change>();
        var removed = new List<Change>();
        var affectedSections = new HashSet<int>();
        var affectedCourses = new HashSet<int>();

        var newMajors = parsed.Courses.Where(c => c.Type != CourseType.LS).SelectMany(c => c.Majors)
            .Where(m => FindMajor(majors, m) is null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m).ToList();

        foreach (var pc in parsed.Courses)
        {
            if (!byCode.TryGetValue(pc.Code, out var course))
            {
                added.Add(new("course", pc.Code, null, $"{pc.Name} · {pc.Type} · {pc.Sections.Count} section{(pc.Sections.Count == 1 ? "" : "s")}"));
                continue;
            }
            var courseDiffs = new List<string>();
            if (course.Name != pc.Name) courseDiffs.Add($"name → {pc.Name}");
            if (course.Type != pc.Type) courseDiffs.Add($"type {course.Type} → {pc.Type}");
            if (course.Year != pc.Year) courseDiffs.Add($"year {course.Year?.ToString() ?? "–"} → {pc.Year?.ToString() ?? "–"}");
            if (course.Credits != pc.Credits) courseDiffs.Add($"credits {course.Credits?.ToString() ?? "–"} → {pc.Credits?.ToString() ?? "–"}");
            var oldMajors = course.Majors.Select(m => m.Major.Code).OrderBy(x => x).ToList();
            var newMajorCodes = pc.Type == CourseType.LS ? [] : pc.Majors.Select(m => FindMajor(majors, m)?.Code ?? m).OrderBy(x => x).ToList();
            if (!oldMajors.SequenceEqual(newMajorCodes, StringComparer.OrdinalIgnoreCase)) courseDiffs.Add($"majors {string.Join("/", oldMajors)} → {string.Join("/", newMajorCodes)}");
            if (courseDiffs.Count > 0) updated.Add(new("course", pc.Code, null, string.Join("; ", courseDiffs)));

            var sections = course.Sections.ToDictionary(s => s.Number, StringComparer.OrdinalIgnoreCase);
            foreach (var ps in pc.Sections)
            {
                if (!sections.TryGetValue(ps.Number, out var sec))
                {
                    added.Add(new("section", pc.Code, ps.Number, MeetingText(ps.Meetings)));
                    continue;
                }
                var change = DescribeChange(sec.Instructor, sec.Meetings, ps.Instructor, ps.Meetings);
                if (change is not null)
                {
                    updated.Add(new("section", pc.Code, ps.Number, change));
                    affectedSections.Add(sec.Id);
                    Effects(sec, ps.Meetings);
                }
            }
            foreach (var sec in course.Sections.Where(s => !pc.Sections.Any(ps => string.Equals(ps.Number, s.Number, StringComparison.OrdinalIgnoreCase))))
            {
                removed.Add(new("section", pc.Code, sec.Number, MeetingText(sec.Meetings.Select(ParsedMeeting.Of))));
                affectedSections.Add(sec.Id);
                Effects(sec, null);
            }
        }
        var withDefaults = (await db.CourseDefaults.Where(d => d.SemesterId == semesterId).Select(d => d.CourseId).Distinct().ToListAsync(ct)).ToHashSet();
        foreach (var course in existing.Where(c => !parsed.Courses.Any(pc => string.Equals(pc.Code, c.Code, StringComparison.OrdinalIgnoreCase))))
        {
            removed.Add(new("course", course.Code, null, withDefaults.Contains(course.Id)
                ? $"{course.Name} · its default-course settings are kept for when it comes back"
                : course.Name));
            affectedCourses.Add(course.Id);
            foreach (var sec in course.Sections) Effects(sec, null);
        }

        var studentsAffected = await db.Picks
            .Where(p => (p.SectionId != null && affectedSections.Contains(p.SectionId.Value)) || affectedCourses.Contains(p.CourseId))
            .Select(p => p.StudentId).Distinct().CountAsync(ct);

        return new(parsed.RowCount, parsed.Courses.Count, parsed.Courses.Sum(c => c.Sections.Count),
            parsed.Errors, parsed.Warnings, newMajors, added, updated, removed, studentsAffected,
            CanApply: parsed.Errors.Count == 0 && parsed.Courses.Count > 0,
            TeacherChanges: effects?.OrderBy(e => e.Code, StringComparer.Ordinal).ThenBy(e => e.Section, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Updates the semester to match the upload: only changed rows are touched, so students keep their picks.
    /// A removed section clears that pick and flags it; a removed course drops its picks.
    /// Changes to a published semester mark the section as "Changed" for students.
    /// Teachers' changes to single sessions follow the new timetable inside the same transaction (ClassChanges.ReconcileAsync):
    /// a class the university moved or removed drops the change, a room-only change keeps it, and a timetable that now
    /// shows what the teacher did merges with it quietly.
    /// </summary>
    public static async Task ApplyAsync(AppDb db, Semester semester, ParsedSchedule parsed, TimeProvider clock, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Changes are stamped once the write lock is held (SQLite's BEGIN IMMEDIATE), so change times follow commit order:
        // the notification worker announces up to the newest change it read and relies on none committing behind it.
        var now = clock.GetUtcNow();
        var majors = await db.Majors.ToListAsync(ct);
        var families = await FamilyCodesAsync(db, ct);
        foreach (var token in parsed.Courses.Where(c => c.Type != CourseType.LS).SelectMany(c => c.Majors).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // A family is never made a major (Parse refuses it); such a token is left out of the course's majors.
            if (FindMajor(majors, token) is not null || families.Contains(token)) continue;
            var major = new Major { Code = token.Length <= 8 ? token.ToUpperInvariant() : token, Name = token };
            db.Majors.Add(major);
            majors.Add(major);
        }
        await db.SaveChangesAsync(ct);

        var existing = await LoadSemester(db, semester.Id, ct);
        var byCode = existing.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        var markChanges = semester.IsCurrent;
        // Null when no teacher has anything on this semester: then none of the teacher steps below run.
        var tell = await ClassChanges.StartAsync(db, semester, now, ct);
        tell?.Remember(existing);

        // A section that goes away: students who picked it are told to pick another, and their notes on its sessions are
        // kept (as notes on the course's dates) instead of being deleted along with it.
        async Task DropSection(Course course, Section sec)
        {
            // Teachers' changes on it end before it goes.
            if (tell is not null) await ClassChanges.EndSectionAsync(db, course, sec, ClassChanges.DroppedRemoved, tell, now, ct);
            foreach (var pick in await db.Picks.Where(p => p.SectionId == sec.Id).ToListAsync(ct))
            {
                pick.SectionId = null;
                pick.Section = null;
                pick.SectionRemoved = true;
            }
            await db.ClassNotes.Where(n => n.SectionId == sec.Id).ExecuteUpdateAsync(u => u.SetProperty(n => n.SectionId, (int?)null), ct);
            // Notes already loaded in this context would otherwise be cascade-deleted with the section on save.
            foreach (var loaded in db.ChangeTracker.Entries<ClassNote>().Where(e => e.Entity.SectionId == sec.Id).ToList())
            {
                loaded.Entity.SectionId = null;
                loaded.Entity.Section = null;
            }
            course.Sections.Remove(sec);
            db.Sections.Remove(sec);
        }

        foreach (var course in existing.Where(c => !parsed.Courses.Any(pc => string.Equals(pc.Code, c.Code, StringComparison.OrdinalIgnoreCase))))
        {
            // A course someone picked isn't deleted out from under them: it stays with no sections, so they see that its
            // section went (instead of the class silently vanishing) and keep their notes. A later upload that has the
            // course again fills it back in. A course with default-course settings stays the same way, so the settings
            // apply again when it comes back (until then a course with no sections isn't ticked for anyone).
            if (await db.Picks.AnyAsync(p => p.CourseId == course.Id, ct) || await db.CourseDefaults.AnyAsync(d => d.CourseId == course.Id, ct))
                foreach (var sec in course.Sections.ToList()) await DropSection(course, sec);
            else
            {
                if (tell is not null)
                    foreach (var sec in course.Sections) await ClassChanges.EndSectionAsync(db, course, sec, ClassChanges.DroppedRemoved, tell, now, ct);
                db.Courses.Remove(course);
            }
        }

        foreach (var pc in parsed.Courses)
        {
            if (!byCode.TryGetValue(pc.Code, out var course))
            {
                course = new Course { SemesterId = semester.Id, Code = pc.Code };
                db.Courses.Add(course);
            }
            course.Name = pc.Name;
            course.Type = pc.Type;
            course.Year = pc.Year;
            course.Credits = pc.Credits;
            var wanted = pc.Type == CourseType.LS ? [] : pc.Majors.Select(m => FindMajor(majors, m)).OfType<Major>().DistinctBy(m => m.Id).ToList();
            course.Majors.RemoveAll(cm => !wanted.Any(w => w.Id == cm.MajorId));
            foreach (var m in wanted.Where(w => !course.Majors.Any(cm => cm.MajorId == w.Id)))
                course.Majors.Add(new CourseMajor { Major = m, MajorId = m.Id });

            foreach (var sec in course.Sections.Where(s => !pc.Sections.Any(ps => string.Equals(ps.Number, s.Number, StringComparison.OrdinalIgnoreCase))).ToList())
                await DropSection(course, sec);
            foreach (var ps in pc.Sections)
            {
                var sec = course.Sections.FirstOrDefault(s => string.Equals(s.Number, ps.Number, StringComparison.OrdinalIgnoreCase));
                var newMeetings = ps.Meetings;
                if (sec is null)
                {
                    course.Sections.Add(new Section
                    {
                        Number = ps.Number,
                        Instructor = ps.Instructor,
                        Meetings = ps.Meetings.Select(m => new Meeting { Day = m.Day, Start = m.Start, End = m.End, Room = m.Room, Date = m.Date }).ToList(),
                    });
                    continue;
                }
                var change = DescribeChange(sec.Instructor, sec.Meetings, ps.Instructor, newMeetings);
                if (change is null) continue;
                // Quiet: the section had teacher changes and students see the same sessions as before (the university
                // only caught up with what the teacher did), so nobody is told "changed".
                var quiet = tell is not null && await ClassChanges.ReconcileAsync(db, semester, course, sec, sec.Instructor, ps.Instructor,
                    sec.Meetings.Select(ParsedMeeting.Of).ToList(), newMeetings, change, tell, now, ct);
                sec.Instructor = ps.Instructor;
                db.Meetings.RemoveRange(sec.Meetings);
                sec.Meetings = ps.Meetings.Select(m => new Meeting { Day = m.Day, Start = m.Start, End = m.End, Room = m.Room, Date = m.Date }).ToList();
                if (markChanges && !quiet) { sec.ChangedAt = now; sec.ChangeSummary = change; }
            }
        }
        if (tell is not null) await ClassChanges.TellTeachersAsync(db, tell, now, ct);
        await db.SaveChangesAsync(ct);
        if (tell is not null) await ClassChanges.AfterApplyAsync(db, semester, tell, ct);
        await tx.CommitAsync(ct);
    }
}
