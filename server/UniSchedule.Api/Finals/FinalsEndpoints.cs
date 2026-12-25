using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UniSchedule.Api.Admin;
using UniSchedule.Api.Auth;
using UniSchedule.Api.Data;
using static UniSchedule.Api.Finals.FinalsCatalog;

namespace UniSchedule.Api.Finals;

internal static class FinalsEndpoints
{
    internal sealed record Toggle(string? Revision, bool Enabled);
    internal sealed record Withdrawal(string? Revision);

    internal static void MapFinals(this RouteGroupBuilder api)
    {
        var staff = api.MapGroup("/admin/semesters/{semesterId:int}/finals").RequireAuthorization(Session.StaffPolicy);
        staff.MapGet("/", async (int semesterId, AppDb db, CancellationToken ct) =>
        {
            var semester = await db.Semesters.FindAsync([semesterId], ct);
            return semester is null ? Errors.NotFound() : Results.Ok(await Read(db, semester, ct));
        });
        staff.MapPost("/pdf", Upload).WithMetadata(new RequestSizeLimitAttribute(AdminEndpoints.MaxUploadBytes + 64 * 1024));
        staff.MapGet("/winter-2026", (int semesterId, AppDb db, CancellationToken ct) => Winter(semesterId, db, false, ct));
        staff.MapGet("/winter-2026.pdf", (int semesterId, AppDb db, CancellationToken ct) => Winter(semesterId, db, true, ct));

        staff.MapPost("/review", async (int semesterId, Draft body, AppDb db, HttpContext http, CancellationToken ct) =>
        {
            var semester = await db.Semesters.FindAsync([semesterId], ct);
            if (semester is null) return Errors.NotFound();
            var board = await Read(db, semester, ct);
            if (body.Revision != board.Revision) return StaffEdit.Changed("The finals schedule or course list");
            return Results.Ok(Check(board, body, Actor(http)));
        }).WithMetadata(new RequestSizeLimitAttribute(AdminEndpoints.MaxUploadBytes));

        staff.MapPost("/publish", (int semesterId, Draft body, AppDb db, HttpContext http, TimeProvider clock, CancellationToken ct) =>
            Change(db, semesterId, body.Revision, http, ct, async (semester, board, _) =>
            {
                var review = Check(board, body, Actor(http));
                if (review.ReviewRevision is null) return Errors.BadRequest("Check the exam rows before publishing.");
                if (review.ReviewRevision != body.ReviewRevision) return StaffEdit.Changed("The reviewed exams");
                FinalSchedule target;
                if (body.Id is int id)
                    target = await db.FinalSchedules.SingleAsync(s => s.Id == id && s.SemesterId == semester.Id, ct);
                else
                {
                    target = new FinalSchedule { SemesterId = semester.Id };
                    db.FinalSchedules.Add(target);
                }
                target.Name = body.Name!.Trim();
                target.ExamsJson = JsonSerializer.Serialize(body.Exams!.Select(e => e with
                {
                    Codes = e.Codes.Select(c => c.Trim()).ToArray(), Title = e.Title.Trim(),
                    Examiner = e.Examiner.Trim(), Room = e.Room.Trim(),
                }));
                target.PublishedAt = clock.GetUtcNow();
                return null;
            })).WithMetadata(new RequestSizeLimitAttribute(AdminEndpoints.MaxUploadBytes));

        staff.MapPut("/mode", (int semesterId, Toggle body, AppDb db, HttpContext http, TimeProvider clock, CancellationToken ct) =>
            Change(db, semesterId, body.Revision, http, ct, async (semester, board, manager) =>
            {
                if (body.Enabled && !semester.IsCurrent)
                    return Errors.BadRequest("Activate Finals Mode on the current semester.");
                if (body.Enabled && board.Schedules.Length == 0)
                    return Errors.BadRequest("Publish a finals schedule before activating Finals Mode.");
                if (body.Enabled == board.Enabled) return null;
                var setting = await db.AppSettings.FindAsync([ActiveSemester], ct);
                if (!body.Enabled) db.AppSettings.Remove(setting!);
                else
                {
                    if (setting == null) db.AppSettings.Add(setting = new AppSetting { Key = ActiveSemester });
                    setting.Value = semester.Id.ToString();
                    setting.UpdatedAt = clock.GetUtcNow();
                    setting.UpdatedBy = manager;
                }
                return null;
            }));

        staff.MapPost("/{id:int}/withdraw", (int semesterId, int id, Withdrawal body, AppDb db, HttpContext http, CancellationToken ct) =>
            Change(db, semesterId, body.Revision, http, ct, async (semester, board, _) =>
            {
                var set = await db.FinalSchedules.SingleOrDefaultAsync(s => s.SemesterId == semester.Id && s.Id == id, ct);
                if (set is null) return Errors.NotFound();
                db.FinalSchedules.Remove(set);
                if (board.Enabled && board.Schedules.Length == 1)
                    await db.AppSettings.Where(a => a.Key == ActiveSemester).ExecuteDeleteAsync(ct);
                return null;
            }));

        api.MapGet("/me/finals", async (AppDb db, CancellationToken ct) =>
        {
            var schedules = await Active(db, null, ct);
            return schedules.Length == 0 ? Errors.NotFound("Finals Mode is off.") : Results.Ok(new { schedules });
        }).RequireAuthorization(Session.StudentPolicy);
    }

    static string Actor(HttpContext http) => $"{http.User.Kind()}:{http.User.Id()}";

    static async Task<IResult> Winter(int semesterId, AppDb db, bool source, CancellationToken ct)
    {
        var semester = await db.Semesters.FindAsync([semesterId], ct);
        if (!HasWinterSchedule(semester)) return Errors.NotFound();
        return source ? Results.File(FinalsPdf.Winter, "application/pdf") : Extract(FinalsPdf.Winter, ct);
    }

    // Re-read eligibility, course codes and every schedule under the same lock used to publish.
    static async Task<IResult> Change(AppDb db, int semesterId, string? revision, HttpContext http, CancellationToken ct,
        Func<Semester, Board, string, Task<IResult?>> apply)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var manager = await OwnerEndpoints.CurrentManager(http, db, ct);
        if (manager == null) return Errors.Forbidden(OwnerEndpoints.AccountChanged);
        var semester = await db.Semesters.FindAsync([semesterId], ct);
        if (semester is null) return Errors.NotFound();
        var board = await Read(db, semester, ct);
        if (board.Revision != revision) return StaffEdit.Changed("The finals schedule or course list");
        if (await apply(semester, board, manager) is { } error) return error;
        await db.SaveChangesAsync(ct);
        var result = await Read(db, semester, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(result);
    }

    static async Task<IResult> Upload(int semesterId, HttpRequest request, AppDb db, CancellationToken ct)
    {
        if (!await db.Semesters.AnyAsync(s => s.Id == semesterId, ct)) return Errors.NotFound();
        if (!request.HasFormContentType || request.ContentLength > AdminEndpoints.MaxUploadBytes + 64 * 1024)
            return Errors.BadRequest("Choose one PDF up to 5 MB.");
        IFormCollection form;
        try { form = await request.ReadFormAsync(ct); }
        catch (InvalidDataException) { return Errors.BadRequest("Choose one PDF up to 5 MB."); }
        if (form.Files.Count != 1 || form.Files.GetFile("file") is not { Length: > 0 and <= AdminEndpoints.MaxUploadBytes } file
            || !file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return Errors.BadRequest("Choose one PDF up to 5 MB.");
        using var input = new MemoryStream((int)file.Length);
        await file.CopyToAsync(input, ct);
        return Extract(input.ToArray(), ct);
    }

    // Only staff can parse a PDF. Bound concurrent work and never send parser internals to the browser.
    static readonly SemaphoreSlim Reading = new(2);

    static IResult Extract(byte[] bytes, CancellationToken ct)
    {
        if (!Reading.Wait(0, ct)) return Errors.TooMany("Other schedules are being read. Try again in a moment.");
        try { return Results.Ok(FinalsPdf.Read(bytes, ct)); }
        catch (InvalidDataException e) { return Errors.BadRequest(e.Message); }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            return Errors.BadRequest("Couldn’t read that PDF. Use an unlocked exam table with selectable text.");
        }
        finally { Reading.Release(); }
    }
}
