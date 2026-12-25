using System.Globalization;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using UniSchedule.Api.Finals;
using UniSchedule.Api.Schedule;

namespace UniSchedule.Tests;

// The public repository does not contain the staff-only PDF. Run the complete
// registrar table assertions whenever a private fixture is available.
public sealed class WinterPdfFactAttribute : FactAttribute
{
    public WinterPdfFactAttribute()
    {
        if (FinalsPdf.Winter.Length == 0) Skip = "Requires the private Winter 2026 source PDF.";
    }
}

public class FinalsPdfTests
{
    [WinterPdfFact]
    public void Winter_schedule_preserves_the_complete_table_including_wrapped_codes_and_dates()
    {
        var result = FinalsPdf.Read(FinalsPdf.Winter, default);
        Assert.Contains("37", Assert.Single(result.Warnings));
        var rows = result.Exams;
        Assert.Equal(95, rows.Count);
        Assert.Equal([28, 20, 26, 21], rows.GroupBy(e => e.Page).Select(g => g.Count()));
        Assert.Equal([17, 11, 11, 9, 14, 12, 10, 11], rows.GroupBy(e => e.Date).Select(g => g.Count()));
        Assert.Equal(121, rows.SelectMany(e => e.Codes).Select(ScheduleImport.CodeKey).Distinct().Count());
        Assert.Equal(21, rows.Count(e => e.Codes.Length > 1));
        Assert.Equal(5, rows.Count(e => e.Codes.Length == 3));
        Assert.Equal(32, rows.Count(e => e.Start == "09:00" && e.End == "11:00"));
        Assert.Equal(37, rows.Count(e => e.Start == "12:00" && e.End == "14:00"));
        Assert.Equal(26, rows.Count(e => e.Start == "15:00" && e.End == "17:00"));
        Assert.All(rows, e =>
        {
            Assert.NotEmpty(e.Title);
            Assert.NotEmpty(e.Examiner);
            Assert.Empty(e.Room);
            Assert.True(DateOnly.TryParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
            Assert.All(e.Codes, code => Assert.Matches(@"^[A-Z]+( [0-9]|-[A-Z]+) [0-9]{3}$", code));
        });
        Assert.Equal(["BE 1 101", "IBSM 1 101", "LOG 1 101"], rows[0].Codes);
        Assert.Equal(["LOG 4 134", "LOG 3 405"], rows[12].Codes);
        Assert.Equal(["IBSM 4 247", "IBSM-FE 349"], rows[18].Codes);
        Assert.Equal(["BE 1 104", "LOG 1 104", "IBSM 1 104"], rows[28].Codes);
        Assert.Equal("Microeconomics", rows[28].Title);
        Assert.Equal(["CS 1 101"], rows[29].Codes);
        Assert.Equal("2027-01-11", Assert.Single(rows, r => r.Title == "Photoshop").Date);
        var catalog = new[] { new ScheduleView(1, "Bachelor", [.. rows], DateTimeOffset.UtcNow) };
        var review = FinalsCatalog.Check(new("r", false, true, [], [], true), new("r", null, "Bachelor", [.. rows]), "staff");
        Assert.NotNull(review.ReviewRevision);
        Assert.Equal(95, review.Added);
        Assert.Contains("AI 4 106", Assert.Single(review.Warnings));
        Assert.Equal("CS4 CS4", rows[50].Examiner);
        var personal = FinalsCatalog.Personal(catalog, ["BE1101", "LOG 1 101", "CS1145", "eng 4 131"]);
        Assert.Equal(["2026-12-27", "2027-01-03", "2027-01-10"], personal.Weeks);
        Assert.Equal(["Business Mathematics 1", "Mathematics 1: Calculus", "Heat and Mass Transfer"], personal.Exams.Select(e => e.Title));
        Assert.Equal("09:00", personal.Exams[1].Start);
        Assert.Equal("15:00", Assert.Single(FinalsCatalog.Personal(catalog, ["AGEO1145"]).Exams).Start);
        Assert.Empty(FinalsCatalog.Personal(catalog, ["CS1145-L"]).Exams);
    }

    [WinterPdfFact]
    public void A_different_pdf_with_the_same_mistake_is_flagged_for_review_not_silently_corrected()
    {
        // A trailing line ending does not affect PDF contents, but changes the exact file identity.
        var result = FinalsPdf.Read([.. FinalsPdf.Winter, 10], default);
        Assert.Equal(37, result.Exams.Count(e => e.End == "02:00"));
        Assert.Equal(37, result.Warnings.Count);
        var draft = new FinalsCatalog.Draft("r", null, "New", [.. result.Exams]);
        var checkedRows = FinalsCatalog.Check(new("r", false, true, [], [], false), draft, "staff");
        Assert.Null(checkedRows.ReviewRevision);
        Assert.Equal(37, checkedRows.Problems.Count);
    }

    [Fact]
    public void Missing_or_substituted_source_is_unavailable()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pdf");
        Assert.Empty(FinalsPdf.ReadWinter(path));
        try
        {
            File.WriteAllBytes(path, new byte[289277]);
            Assert.Empty(FinalsPdf.ReadWinter(path));
        }
        finally { File.Delete(path); }
    }

    internal static byte[] SampleTable(string end = "14:00")
    {
        using var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var page = pdf.AddPage(650, 750);
        void Line(int y, params string[] values)
        {
            int[] x = [15, 125, 300, 390, 465, 555];
            for (int i = 0; i < values.Length; i++)
                if (values[i].Length > 0) page.AddText(values[i], 10, new(x[i], y), font);
        }
        Line(700, "Course Code", "Course Name", "Date", "Start", "End", "Room");
        Line(675, "CIV-201", "Structures", "2027-04-25", "9 AM", "11 AM", "B101");
        Line(650, "CS 1 010 / EN 1 010", "Introductory Computing", "26/Apr/27", "12:00", end, "A 24");
        Line(625, "ENG 201", "Dynamics", "2027-04-27", "13:00", "", "B102");

        return pdf.Build();
    }

    [Fact]
    public void Unrelated_noon_sitting_is_not_auto_corrected()
    {
        var result = FinalsPdf.Read(SampleTable("2:00 AM"), default);
        Assert.Equal("02:00", result.Exams[1].End);
        var review = FinalsCatalog.Check(new("r", false, true, [], [], false),
            new("r", null, "Another schedule", [result.Exams[1]]), "staff");
        Assert.Null(review.ReviewRevision);
        Assert.Equal(1, Assert.Single(review.Problems).Row);
    }

    [Fact]
    public void Another_text_table_keeps_rooms_and_incomplete_rows_for_review_without_printed_row_numbers()
    {
        var rows = FinalsPdf.Read(SampleTable(), default).Exams;
        Assert.Equal(3, rows.Count);
        Assert.Equal(["CIV-201"], rows[0].Codes);
        Assert.Equal(("09:00", "11:00", "B101"), (rows[0].Start, rows[0].End, rows[0].Room));
        Assert.Equal(["CS 1 010", "EN 1 010"], rows[1].Codes);
        Assert.Equal(("2027-04-26", "12:00", "14:00", "A 24"), (rows[1].Date, rows[1].Start, rows[1].End, rows[1].Room));
        Assert.Equal("", rows[2].End);
        var review = FinalsCatalog.Check(new("r", false, true, [], [], false),
            new("r", null, "Spring", [.. rows]), "staff");
        Assert.Equal(3, Assert.Single(review.Problems).Row);
        Assert.Null(review.ReviewRevision);
    }

    [Fact]
    public void Invalid_files_and_cancelled_imports_stop_before_publication()
    {
        Assert.Throws<InvalidDataException>(() => FinalsPdf.Read("not a pdf"u8.ToArray(), default));
        Assert.Throws<OperationCanceledException>(() => FinalsPdf.Read(SampleTable(), new CancellationToken(true)));
    }
}
