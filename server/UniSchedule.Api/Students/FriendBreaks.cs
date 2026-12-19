using Microsoft.EntityFrameworkCore;
using UniSchedule.Api.Data;
using UniSchedule.Api.Planner;
using UniSchedule.Api.Schedule;

namespace UniSchedule.Api.Students;

/// <summary>Today's first qualifying gap for each approved, visible friend. Only the intersection leaves the server.</summary>
public static class FriendBreaks
{
    public sealed record Window(string Start, string End);

    public static async Task<Dictionary<int, Window>> ForAsync(AppDb db, int viewer, IReadOnlyCollection<int> friendIds,
        TimeProvider clock, IConfiguration config, CancellationToken ct)
    {
        if (friendIds.Count == 0) return [];
        var now = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(4));
        // After the last possible start, skip loading schedules on every refresh.
        if (now.TimeOfDay.TotalMinutes + GroupEndpoints.MinFree > Busy.DayEnd) return [];
        var today = DateOnly.FromDateTime(now.DateTime);
        var semester = await StudentEndpoints.CurrentSemester(db, ct);
        // Even explicit dated meetings on an official holiday must not generate shared breaks.
        if (semester is null || await db.DaysOff.AnyAsync(d => d.SemesterId == semester.Id && d.Date == today, ct)) return [];

        var ids = friendIds.Append(viewer).Distinct().ToArray();
        var eligible = await db.Students.Where(s => ids.Contains(s.Id) &&
                s.SetupSemesterId == semester.Id && s.SetupStep == "done" && s.SetupCompletedAt != null &&
                s.Picks.Any(p => p.Course.SemesterId == semester.Id) &&
                !s.Picks.Any(p => p.Course.SemesterId == semester.Id && (p.SectionId == null || p.SectionRemoved)))
            .Select(s => s.Id).ToListAsync(ct);
        if (eligible.Count < 2 || !eligible.Contains(viewer)) return [];

        var busy = await Busy.ForAsync(db, eligible, semester, today, today, classesOnly: false,
            planner: await PlannerEngine.Enabled(db, config, ct), ct);
        if (!busy[viewer].TryGetValue(today, out var mine)) return [];
        var result = new Dictionary<int, Window>();
        foreach (var id in eligible)
            if (id != viewer && busy[id].TryGetValue(today, out var theirs) && Next(mine, theirs, now.TimeOfDay) is { } window)
                result.Add(id, window);
        return result;
    }

    internal static Window? Next(List<Busy.Block> mine, List<Busy.Block> theirs, TimeSpan now)
    {
        // A personal slot can interrupt a gap but can never establish that either student has classes around it.
        static (int FirstEnd, int LastStart)? Bounds(List<Busy.Block> blocks) =>
            blocks.FirstOrDefault(b => b.IsClass) is { } first && blocks.LastOrDefault(b => b.IsClass) is { } last &&
            first.End < last.Start ? (first.End, last.Start) : null;

        if (Bounds(mine) is not { } a || Bounds(theirs) is not { } b) return null;
        var from = Math.Max(a.FirstEnd, b.FirstEnd);
        var to = Math.Min(a.LastStart, b.LastStart);
        var earliestEnd = now.TotalMinutes + GroupEndpoints.MinFree;
        if (to < earliestEnd || to - from < GroupEndpoints.MinFree) return null;
        foreach (var span in Busy.Stretches(new() { [0] = mine, [1] = theirs }))
            if (span.BusyMembers.Count == 0 && span.Start >= from && span.End <= to &&
                span.End - span.Start >= GroupEndpoints.MinFree && span.End >= earliestEnd)
                return new($"{span.Start / 60:00}:{span.Start % 60:00}", $"{span.End / 60:00}:{span.End % 60:00}");
        return null;
    }
}
