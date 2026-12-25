using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace UniSchedule.Api.Finals;

internal sealed record ExamRow(string[] Codes, string Title, string Date, string Start, string End,
    string Examiner = "", string Room = "", int? Page = null);

internal sealed record ExtractedFinals(List<ExamRow> Exams, List<string> Warnings);

/// <summary>Reads the registrar's text-based table. Extraction only produces an editable preview.</summary>
internal static class FinalsPdf
{
    internal const int MaxRows = 1000;
    const int MaxPages = 40;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static readonly string[] DateFormats = ["d/MMM/yy", "d/MMM/yyyy", "d/M/yyyy", "d/M/yy", "yyyy-MM-dd",
        "d-MMM-yy", "d-MMM-yyyy", "d MMM yyyy", "d MMMM yyyy"];
    static readonly string[] TimeFormats = ["h:mm tt", "h:mmtt", "H:mm", "h tt"];

    // The staff PDF lives in the private data volume, outside the web root and repository.
    // Only the exact document approved by staff qualifies for the 2 PM correction, including
    // when a staff member uploads it manually without a preinstalled copy.
    const string WinterDigest = "04A25F449BD916317C8319CA1B3D5E9FE101A01FA773A0B16A1F842A25727F88";
    internal static readonly byte[] Winter = ReadWinter(Path.Combine(AppContext.BaseDirectory, "data", "finals", "Winter2026.pdf"));
    static bool IsWinter(byte[] bytes) => bytes.Length == 289277 && Convert.ToHexString(SHA256.HashData(bytes)) == WinterDigest;

    internal static byte[] ReadWinter(string path)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: 289277 }) return [];
            var bytes = File.ReadAllBytes(path);
            return IsWinter(bytes) ? bytes : [];
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    internal static ExtractedFinals Read(byte[] bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) throw new InvalidDataException("Choose a PDF with selectable text.");
        var winter = IsWinter(bytes);
        var exams = new List<ExamRow>();
        var warnings = new List<string>();
        var corrections = 0;
        using var doc = PdfDocument.Open(bytes, new ParsingOptions { ClipPaths = false, MaxStackDepth = 64 });
        if (doc.NumberOfPages is < 1 or > MaxPages)
            throw new InvalidDataException($"Use a PDF with 1 to {MaxPages} pages.");

        Columns? columns = null;
        for (var i = 1; i <= doc.NumberOfPages; i++)
        {
            ct.ThrowIfCancellationRequested();
            var page = doc.GetPage(i);
            if (page.Letters.Count > 60_000 || page.Paths.Count > 30_000)
                throw new InvalidDataException($"Page {i} is too complex. Export a simpler exam table.");
            var lines = Lines(page);
            var header = lines.FindIndex(l => l.Has("Date") && l.Has("Start") && l.Has("End") && l.Has("Code"));
            if (header >= 0)
            {
                columns = Columns.From(lines[header], page.Width);
                lines.RemoveRange(0, header + 1);
            }
            if (columns is null)
                throw new InvalidDataException("Use a text PDF with Course Code, Course Name, Date, Start and End column headers.");
            var rows = Rows(page, lines, columns);
            if (rows.Count == 0)
                throw new InvalidDataException($"No exam rows could be read on page {i}. Check the table layout or export a PDF with selectable text.");
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                if (exams.Count >= MaxRows) throw new InvalidDataException($"Use at most {MaxRows} exams per PDF.");
                string Cell(string key) => string.Join(" ", row.Select(l => columns.Text(l, key, page.Width)).Where(s => s.Length > 0));
                string Single(string key) => string.Join(" ", row.Select(l => columns.Text(l, key, page.Width))
                    .Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
                var codes = SplitCodes(Cell("code"));
                var date = DateOnly.TryParseExact(Single("date"), DateFormats, Invariant, DateTimeStyles.AllowWhiteSpaces, out var d)
                    ? d.ToString("yyyy-MM-dd", Invariant) : "";
                var start = Clock(Single("start"));
                var end = Clock(Single("end"));
                if (winter && start == "12:00" && end == "02:00")
                {
                    end = "14:00";
                    corrections++;
                }
                var day = Single("day");
                if (date != "" && day.Length > 0 && !d.DayOfWeek.ToString().StartsWith(day.TrimEnd('.'), StringComparison.OrdinalIgnoreCase))
                    warnings.Add($"Page {i}, row {exams.Count + 1}: check the day and date.");
                var duration = Single("duration").Split(' ')[0];
                if (double.TryParse(duration, NumberStyles.AllowDecimalPoint, Invariant, out var hours)
                    && TimeOnly.TryParse(start, Invariant, out var from) && TimeOnly.TryParse(end, Invariant, out var to)
                    && Math.Abs((to.ToTimeSpan() - from.ToTimeSpan()).TotalHours - hours) > .01)
                    warnings.Add($"Page {i}, row {exams.Count + 1}: the printed duration and times disagree.");
                exams.Add(new(codes, Cell("title"), date, start, end, Cell("examiner"), Cell("room"), i));
            }
        }
        if (corrections > 0) warnings.Insert(0, $"Corrected {corrections} noon exams to end at 2 PM in the supplied Winter 2026 schedule.");
        return new(exams, warnings);
    }

    static string Clock(string value) => TimeOnly.TryParseExact(value, TimeFormats, Invariant, DateTimeStyles.AllowWhiteSpaces, out var t)
        ? t.ToString("HH:mm", Invariant) : "";

    // A code may wrap at a space or hyphen. Some cells list several complete codes on separate
    // lines without slashes. Preserve the leading zeroes and hyphens that identify a course.
    internal static string[] SplitCodes(string cell)
    {
        var joined = Regex.Replace(cell, @"\s*-\s*", "-");
        return Regex.Split(joined, @"\s*[/,;]\s*|(?<=[0-9])\s+(?=[a-zA-Z]{2,}(?:-[a-zA-Z]+)*\s*[0-9])")
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
    }

    sealed record Line(double Y, List<Word> Words)
    {
        // Excel can clip a wrapped code's baseline below its cell. Place it by the
        // middle of the type instead, including when it nearly touches a grid rule.
        public double Center => Y + Words[0].Letters[0].PointSize * .42;
        public bool Has(string text) => Words.Any(w => w.Text.Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    static List<Line> Lines(Page page)
    {
        var lines = new List<Line>();
        foreach (var word in page.GetWords().OrderByDescending(w => w.Letters[0].StartBaseLine.Y))
        {
            var y = word.Letters[0].StartBaseLine.Y;
            if (lines.Count == 0 || Math.Abs(y - lines[^1].Y) > 1.5) lines.Add(new(y, []));
            lines[^1].Words.Add(word);
        }
        foreach (var line in lines) line.Words.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        return lines;
    }

    // The university export only prints the column headings once, on the first page.
    // Positions are relative to the page width so later pages can be scaled.
    sealed record Columns(Dictionary<string, (double Left, double Right)> Ranges)
    {
        public static Columns From(Line header, double width)
        {
            var starts = new List<(string Key, double X)>();
            for (var i = 0; i < header.Words.Count; i++)
            {
                var word = header.Words[i].Text.ToLowerInvariant();
                var key = word switch
                {
                    "#" or "no." or "no" => "number",
                    "code" => "code",
                    "title" or "name" or "subject" => "title",
                    "examiner" or "instructor" => "examiner",
                    "room" or "venue" or "hall" or "location" => "room",
                    "day" or "date" or "start" or "end" or "duration" => word,
                    _ => null,
                };
                if (key is null) continue;
                var index = i > 0 && header.Words[i - 1].Text.Equals("Course", StringComparison.OrdinalIgnoreCase) ? i - 1 : i;
                starts.Add((key, (header.Words[index].BoundingBox.Left - 2) / width));
            }
            if (!starts.Any(x => x.Key == "title") || starts.DistinctBy(x => x.Key).Count() != starts.Count)
                throw new InvalidDataException("Check the PDF headers. Use one column each for Course Code, Course Name, Date, Start and End.");
            var ranges = new Dictionary<string, (double, double)>();
            for (var i = 0; i < starts.Count; i++)
                ranges[starts[i].Key] = (starts[i].X, i + 1 < starts.Count ? starts[i + 1].X : 1);
            return new(ranges);
        }

        public string Text(Line line, string key, double width)
        {
            if (!Ranges.TryGetValue(key, out var range)) return "";
            return string.Join(" ", line.Words.Where(w => w.BoundingBox.Left / width >= range.Left
                && w.BoundingBox.Left / width < range.Right).Select(w => w.Text)).Trim();
        }
    }

    // Use the printed row numbers as anchors, then the table rules to attach wrapped lines.
    // If a PDF lacks rules, fall back to the midpoint between successive anchors.
    static List<List<Line>> Rows(Page page, List<Line> lines, Columns columns)
    {
        bool Numbered(Line l) => int.TryParse(columns.Text(l, "number", page.Width), out _);
        bool Timed(Line l) => columns.Text(l, "start", page.Width).Contains(':') && columns.Text(l, "end", page.Width).Contains(':');
        // A missing time should become a row to fix, never disappear into a neighbouring exam.
        bool DatedOrTimed(Line l) => Timed(l) ||
            DateOnly.TryParseExact(columns.Text(l, "date", page.Width), DateFormats, Invariant, DateTimeStyles.AllowWhiteSpaces, out _) ||
            Clock(columns.Text(l, "start", page.Width)) != "" || Clock(columns.Text(l, "end", page.Width)) != "";
        var numbered = lines.Any(Numbered);
        var anchors = lines.Where(l => numbered ? Numbered(l) : DatedOrTimed(l)).ToList();
        if (anchors.Count == 0) return [];
        if (anchors.Count > MaxRows) throw new InvalidDataException("Too many exam rows on this page.");
        if (numbered && lines.Any(l => Timed(l) && !Numbered(l) && !anchors.Any(a => Math.Abs(a.Y - l.Y) < 3)))
            throw new InvalidDataException($"Some times on page {page.Number} have no row number. Check the source table.");
        var rules = page.Paths.Select(p => p.GetBoundingRectangle())
            .Where(r => r.HasValue && r.Value.Width > page.Width * .5 && r.Value.Height < 2)
            .Select(r => r!.Value.Top).OrderDescending().ToList();
        var rows = new List<List<Line>>();
        var previous = anchors[0].Center + 22;
        for (var i = 0; i < anchors.Count; i++)
        {
            var y = anchors[i].Center;
            var next = i + 1 < anchors.Count ? anchors[i + 1].Center : y - 44;
            var middle = (y + next) / 2;
            var bottom = rules.Where(r => r > next && r < y).DefaultIfEmpty(middle).MinBy(r => Math.Abs(r - middle));
            rows.Add(lines.Where(l => l.Center <= previous && l.Center > bottom).ToList());
            previous = bottom;
        }
        return rows;
    }
}
