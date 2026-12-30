using System.Text.Json;

namespace ContractorApp.Core;

// Names follow the columns of the existing database so the SQL store can map one to one.
public class DailyReport
{
    public DateOnly ReportDate { get; set; }
    public string ReportNo { get; set; } = "";
    /// <summary>0 = never saved, otherwise any number that changes with the content. A save with an old version is refused, so nobody overwrites another user's edit.</summary>
    public int Version { get; set; }
    public Weather Weather { get; set; } = new();
    public List<Narrative> Narratives { get; set; } = [];
    public List<ManPower> ManPower { get; set; } = [];
    public List<Machinery> Machinery { get; set; } = [];
    public Comments Comments { get; set; } = new();
}

public class Weather
{
    public string SiteStatus { get; set; } = "";
    public string WorkShift { get; set; } = "";
    public int? TempMin { get; set; }
    public int? TempMax { get; set; }
}

public class Narrative
{
    /// <summary>Row number in the database, 0 for a new row. The same goes for the other lists.</summary>
    public int Id { get; set; }
    public string Caption { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Activity { get; set; } = "";
    public string Description { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Eleman { get; set; } = "";
    public string Axis { get; set; } = "";
    public string Uom { get; set; } = "";
    public decimal Qty { get; set; }
    public string SubContractor { get; set; } = "";

    /// <summary>The same work as a new row.</summary>
    public Narrative Copy()
    {
        var copy = (Narrative)MemberwiseClone();
        copy.Id = 0;
        return copy;
    }
}

public class ManPower
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int LocalDay { get; set; }
    public int LocalNight { get; set; }
    public int LocalRest { get; set; }
    public int NonLocalDay { get; set; }
    public int NonLocalNight { get; set; }
    public int NonLocalRest { get; set; }
    /// <summary>Whose people these are, empty for the office's own.</summary>
    public string SubContractor { get; set; } = "";

    public int Present() => LocalDay + LocalNight + NonLocalDay + NonLocalNight;
    public int Resting() => LocalRest + NonLocalRest;
}

public class Machinery
{
    public int Id { get; set; }
    public int MachinId { get; set; }
    public int DayQty { get; set; }
    public int NightQty { get; set; }
    public int IdleQty { get; set; }
    public int RepairQty { get; set; }
    public string SubContractor { get; set; } = "";
}

public class Comments
{
    public string Client { get; set; } = "";
    public string Contractor { get; set; } = "";
    public string Hse { get; set; } = "";
}

public record JobTitle(int Id, string Name, string Department, bool Direct);
public record Machine(int Id, string Name, string Department);
public record Lookups(List<JobTitle> JobTitles, List<Machine> Machines, List<string> Units, List<string> Uoms)
{
    /// <summary>Office users see everything; contractors only their own rows, and only the registers that hold such rows.</summary>
    public bool Office { get; init; }
    /// <summary>The parts of the app this user has, see Access. Null means all.</summary>
    public Dictionary<string, int>? Rights { get; init; }
    /// <summary>The user's department in the old program, which decides the tabs of the menu. Empty when it is not known.</summary>
    public string Department { get; init; } = "";
    /// <summary>The lists and the tabs of the daily report the department has, see OldMenu. Null means all.</summary>
    public string[]? Places { get; init; }

    public bool Has(string place) => Places?.Contains(place) != false;
    /// <summary>Every contractor for the office, only the own name for a contractor.</summary>
    public List<string> Contractors { get; init; } = [];
}

public record DaySummary(DateOnly ReportDate, string ReportNo, int Present)
{
    /// <summary>Who typed the activities, as far as the reader may see them. Not in DailyReport: there it would make a line look changed.</summary>
    public string People { get; init; } = "";
}

public class StoreException(string message, Exception? inner = null) : Exception(message, inner);
public class ConflictException() : StoreException("کاربر دیگری همین داده را تغییر داده است. آن را دوباره باز کنید و تغییرات خود را وارد کنید.");

public interface IReportStore
{
    Task<Lookups> GetLookups();
    /// <summary>Only days that have a report, both ends included.</summary>
    Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to);
    /// <summary>Returns an empty report with version 0 when the day has none.</summary>
    Task<DailyReport> Get(DateOnly date);
    /// <summary>The number the day should get, going by the numbers of the days around it. Empty when there are none yet.</summary>
    Task<string> GetNumber(DateOnly date);
    /// <summary>Returns the report as stored, with its new version and row numbers.</summary>
    Task<DailyReport> Save(DailyReport report);

    /// <summary>Sort is a column name, with a minus in front for the other direction. Empty means newest first.</summary>
    Task<RowPage> GetRows(string table, string search, int skip, string sort = "");
    /// <summary>The rows of a table as id and label, for columns that point at it.</summary>
    Task<List<Choice>> GetChoices(string table);
    /// <summary>All changes are stored, or none.</summary>
    Task SaveRows(string table, List<RowChange> changes);
}

public static class Stores
{
    /// <summary>All rows of a register, read page by page.</summary>
    public static async Task<List<Row>> GetAllRows(this IReportStore store, string table, string search = "", string sort = "")
    {
        var rows = new Dictionary<int, Row>();
        for (var skip = 0; ; skip += Registers.PageSize)
        {
            var page = await store.GetRows(table, search, skip, sort);
            // By id: a row added meanwhile shifts the pages, and nothing may count twice.
            foreach (var row in page.Rows) rows.TryAdd(row.Id, row);
            if (page.Rows.Count == 0 || skip + Registers.PageSize >= page.Total) return [.. rows.Values];
        }
    }
}

public static class Rules
{
    /// <summary>How many of the nearest days decide about a number, so that one wrong number does not count, and a new row of numbers is followed after a few days.</summary>
    const int Voters = 5;

    /// <summary>
    /// Every calendar day has its own number, one higher each day: the same text with a number at its end. Counts from the date, so a past day gets the number it missed.
    /// A day with several numbers has one vote, for the one on most lines.
    /// </summary>
    public static string NumberFor(DateOnly date, IEnumerable<(DateOnly Day, string Number, int Lines)> used)
    {
        var best = used.Where(u => u.Day != date).GroupBy(u => u.Day).OrderBy(g => Math.Abs(g.Key.DayNumber - date.DayNumber))
            .Select(g => (Day: g.Key, Number: Shamsi.Latin(g.MaxBy(u => u.Lines).Number)))
            .Select(u => (u.Day, Text: u.Number.TrimEnd([.. "0123456789"]), u.Number)).Select(u => (u.Day, u.Text, Digits: u.Number[u.Text.Length..]))
            .Where(u => u.Digits.Length is > 0 and < 10).Take(Voters)
            .GroupBy(u => (u.Text, Start: int.Parse(u.Digits) - u.Day.DayNumber)).MaxBy(g => g.Count());
        if (best == null || best.Key.Start + date.DayNumber is not (> 0 and var number)) return "";
        return best.Key.Text + number.ToString("D" + best.Min(u => u.Digits.Length));
    }

    public const int MaxLines = 2000;

    /// <summary>One line per lookup entry for the entry grid. Lines whose code is no longer in the lookups are kept, since the database has no foreign keys.</summary>
    public static List<T> Fill<T>(List<T> lines, IEnumerable<int> ids, Func<T, int> idOf, Func<int, T> create)
    {
        var known = ids.ToList();
        return known.SelectMany(id => lines.Where(l => idOf(l) == id).DefaultIfEmpty(create(id)))
            .Concat(lines.Where(l => !known.Contains(idOf(l)))).ToList();
    }

    public static DailyReport Copy(DailyReport r) => JsonSerializer.Deserialize<DailyReport>(JsonSerializer.Serialize(r, Json), Json)!;

    // A JSON null for a required field is rejected instead of surfacing later as a crash.
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    /// <summary>Limits match the column sizes in the database. Runs in the app and again in the API.</summary>
    public static List<string> Validate(DailyReport r)
    {
        var errors = new List<string>();
        void Check(bool ok, string error) { if (!ok) errors.Add(error); }
        void Length(string value, int max, string name) => Check(value.Length <= max, Shamsi.Digits($"{name} نباید بیشتر از {max} نویسه باشد."));

        if (r.Narratives.Contains(null!) || r.ManPower.Contains(null!) || r.Machinery.Contains(null!)) return ["گزارش ردیف خالی دارد."];
        Check(r.ReportDate.Year is >= 2000 and <= 2100, "تاریخ گزارش درست نیست.");
        Check(r.Narratives.Count <= MaxLines && r.ManPower.Count <= MaxLines && r.Machinery.Count <= MaxLines, Shamsi.Digits($"گزارش یک روز نباید بیشتر از {MaxLines} ردیف در هر بخش داشته باشد."));
        Check(r.ReportNo.Trim() != "", "شماره گزارش را وارد کنید.");
        Length(r.ReportNo, 20, "شماره گزارش");
        Length(r.Weather.SiteStatus, 20, "وضعیت هوا");
        Length(r.Weather.WorkShift, 20, "شیفت");
        Check(r.Weather.TempMin is null or (>= -60 and <= 60) && r.Weather.TempMax is null or (>= -60 and <= 60), "دما باید بین ۶۰- و ۶۰ باشد.");
        Check(!(r.Weather.TempMin > r.Weather.TempMax), "کمینه دما نباید از بیشینه بیشتر باشد.");
        Length(r.Comments.Client, 500, "یادداشت کارفرما");
        Length(r.Comments.Contractor, 500, "یادداشت پیمانکار");
        Length(r.Comments.Hse, 500, "یادداشت ایمنی");

        foreach (var (i, n) in r.Narratives.Index())
        {
            var row = Shamsi.Digits($"فعالیت ردیف {i + 1}: ");
            Check((n.Activity + n.Description).Trim() != "", row + "عنوان فعالیت خالی است.");
            Check(n.Qty is >= 0 and < 10_000_000 && decimal.Round(n.Qty, 2) == n.Qty, row + "مقدار نامعتبر است.");
            Length(n.Description, 500, row + "شرح");
            foreach (var (value, name) in new[] { (n.Caption, "وضعیت"), (n.Unit, "واحد"), (n.Activity, "عنوان"), (n.Tag, "تگ"), (n.Eleman, "المان"),
                         (n.Axis, "محور"), (n.Uom, "یکا"), (n.SubContractor, "پیمانکار جزء") })
                Length(value, 50, row + name);
        }

        Check(r.ManPower.All(m => m.SubContractor.Length <= 50) && r.Machinery.All(m => m.SubContractor.Length <= 50), "نام پیمانکار نباید بیشتر از ۵۰ نویسه باشد.");
        Check(r.ManPower.All(m => new[] { m.LocalDay, m.LocalNight, m.LocalRest, m.NonLocalDay, m.NonLocalNight, m.NonLocalRest }.All(Count)),
            "تعداد نفرات باید بین ۰ و ۹۹۹۹ باشد.");
        Check(r.Machinery.All(m => new[] { m.DayQty, m.NightQty, m.IdleQty, m.RepairQty }.All(Count)),
            "تعداد ماشین‌آلات باید بین ۰ و ۹۹۹۹ باشد.");
        return errors;

        static bool Count(int n) => n is >= 0 and <= 9999;
    }
}
