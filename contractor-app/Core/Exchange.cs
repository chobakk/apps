using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContractorApp.Core;

/// <summary>The work of one contractor, carried between two computers as a file: the daily reports of a period, and all rows of the open registers.</summary>
public record ExchangeFile(string Contractor, DateOnly From, DateOnly To, DateTime CreatedUtc, Lookups Lookups, List<DailyReport> Reports)
{
    /// <summary>Rows by register. Files of version 1 have none.</summary>
    public Dictionary<string, List<ExchangeRow>> Tables { get; init; } = [];
    /// <summary>What the ids in the rows mean where the file was made.</summary>
    public Dictionary<string, List<Choice>> Choices { get; init; } = [];
    /// <summary>The names of the values in the rows, by register.</summary>
    public Dictionary<string, string[]> Columns { get; init; } = [];
    /// <summary>Came from Excel. The names of jobs and machines are already looked up in the lists here.</summary>
    [JsonIgnore]
    public bool Excel { get; init; }
    /// <summary>An Excel file of the office: each row names its contractor itself, and a day that differs is replaced as a whole or not at all.</summary>
    [JsonIgnore]
    public bool WholeDays => Excel && Contractor == "";
    /// <summary>What could not be read from Excel. A day with an entry here is never written.</summary>
    [JsonIgnore]
    public Dictionary<DateOnly, List<string>> Unread { get; init; } = [];
    /// <summary>Made by the office to let this contractor choose a user name and password. Holds the lists and no work.</summary>
    public bool Login { get; init; }
    /// <summary>In a login file, the report number of the day To, from which the contractor's computer counts on.</summary>
    public string Number { get; init; } = "";
}

/// <summary>A row without its owner, whom the file names. A value that points at another carried row is the key of that row.</summary>
public record ExchangeRow(string Key, string[] Values);

public enum DayState { New, Same, Different, Invalid }
/// <summary>ReplaceOwn puts the rows of the file's contractor in place of the ones that contractor has here, and leaves everything else of the day.</summary>
public enum DayAction { Skip, Add, Replace, ReplaceOwn }

/// <summary>One day of a file next to what the receiving store has. Current has version 0 when the store has no report.</summary>
public class ImportDay(DailyReport incoming, DailyReport current, DayState state, List<string> problems, DayAction? only = null)
{
    public DailyReport Incoming { get; } = incoming;
    public DailyReport Current { get; } = current;
    public DayState State { get; } = state;
    public List<string> Problems { get; } = problems;
    public DayAction Action { get; set; } = state == DayState.New ? DayAction.Add : DayAction.Skip;

    public DayAction[] Allowed => State switch
    {
        DayState.New => [DayAction.Skip, DayAction.Add],
        DayState.Different => only is { } one ? [DayAction.Skip, one] : [DayAction.Skip, DayAction.ReplaceOwn, DayAction.Replace],
        _ => [DayAction.Skip],
    };
}

/// <summary>One register row of a file next to the row with the same key here, if there is one.</summary>
public class ImportRow(Register register, ExchangeRow incoming, Row? current, DayState state, List<string> problems, string title, bool twin)
{
    public Register Register { get; } = register;
    public ExchangeRow Incoming { get; } = incoming;
    public Row? Current { get; } = current;
    public DayState State { get; } = state;
    public List<string> Problems { get; } = problems;
    public string Title { get; } = title;
    public DayAction Action { get; set; } = state == DayState.New && !twin ? DayAction.Add : DayAction.Skip;

    public DayAction[] Allowed => State switch
    {
        DayState.New => [DayAction.Skip, DayAction.Add],
        DayState.Different => [DayAction.Skip, DayAction.Replace],
        _ => [DayAction.Skip],
    };
}

/// <summary>Rows that failed say why in their Problems.</summary>
public record RowsResult(int Saved, int Skipped, int Failed);

/// <summary>Errors holds every day that was not saved, conflicts included.</summary>
public record ExchangeResult(int Saved, int Skipped, int Conflicts, Dictionary<DateOnly, string> Errors);

public static class Exchange
{
    public const int MaxDays = 366, MaxBytes = 50 * 1024 * 1024;
    const string Mark = "CONTRACTOR-REPORT";
    const int Version = 2;

    // Also refuses records with a missing field, which would otherwise be null.
    internal static readonly JsonSerializerOptions Strict = new(Rules.Json) { RespectRequiredConstructorParameters = true };

    internal static readonly Dictionary<string, string[]> ColumnNames = Registers.All.Where(r => r.Open).ToDictionary(r => r.Name, r => r.Columns.Select(c => c.Name).ToArray());

    const int MaxList = 5000, MaxRows = 200_000;

    /// <summary>What the serializer does not check: null list entries, and repeated codes, which the entry grids cannot show.</summary>
    internal static bool Complete(Lookups l, List<DailyReport> reports) =>
        !l.JobTitles.Contains(null!) && !l.Machines.Contains(null!) && !l.Units.Contains(null!) && !l.Uoms.Contains(null!) && !l.Contractors.Contains(null!)
        && l.JobTitles.DistinctBy(j => j.Id).Count() == l.JobTitles.Count && l.Machines.DistinctBy(m => m.Id).Count() == l.Machines.Count
        && l.JobTitles.Count <= MaxList && l.Machines.Count <= MaxList && l.Units.Count <= MaxList && l.Uoms.Count <= MaxList && l.Contractors.Count <= MaxList
        && reports.All(r => r != null && !r.Narratives.Contains(null!) && !r.ManPower.Contains(null!) && !r.Machinery.Contains(null!)
            && r.Narratives.Count <= Rules.MaxLines && r.ManPower.Count <= Rules.MaxLines && r.Machinery.Count <= Rules.MaxLines);

    /// <summary>The same for register rows. Keys are ids or 32 hex digits, each once in its register.</summary>
    internal static bool Complete(Dictionary<string, List<ExchangeRow>> tables, Dictionary<string, List<Choice>> choices) =>
        tables.All(t => Registers.All.FirstOrDefault(r => r.Name == t.Key) is { Open: true } register && t.Value != null
            && t.Value.All(r => r is { Key: not null, Values: not null } && r.Values.Length == register.Columns.Length && !r.Values.Contains(null!) && (IsId(r.Key) || Guid.TryParseExact(r.Key, "N", out _)))
            && t.Value.DistinctBy(r => r.Key).Count() == t.Value.Count)
        && tables.Values.Sum(t => t.Count) <= MaxRows
        && choices.All(c => Registers.Shared.Contains(c.Key) && c.Value is { Count: <= MaxRows } && c.Value.All(x => x is { Label: not null }) && c.Value.DistinctBy(x => x.Id).Count() == c.Value.Count);

    static bool IsId(string key) => key.Length <= 10 && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    /// <summary>A contractor's own computer, where everything is that contractor's and carries no name.</summary>
    static bool Own(IReportStore store) => store is LocalStore and not SampleStore;

    /// <summary>From the office the file gets only what belongs to the named contractor.</summary>
    public static async Task<byte[]> Export(IReportStore store, string contractor, DateOnly from, DateOnly to, bool login = false)
    {
        contractor = contractor.Trim();
        if (contractor.Length is < 1 or > 50) throw new StoreException("نام پیمانکار را وارد کنید (حداکثر ۵۰ نویسه).");
        if (to < from) throw new StoreException("تاریخ پایان نباید پیش از تاریخ شروع باشد.");
        if (to.DayNumber - from.DayNumber >= MaxDays) throw new StoreException(Shamsi.Digits($"بازه نباید بیشتر از {MaxDays} روز باشد."));

        var lookups = await store.GetLookups();
        if (!Own(store) && !lookups.Contractors.Contains(contractor)) throw new StoreException($"«{contractor}» در فهرست پیمانکاران نیست.");
        if (login && !lookups.Office) throw new StoreException("فایل ورود را فقط دفتر می‌سازد.");
        var reports = new List<DailyReport>();
        foreach (var day in (login ? [] : await store.GetDays(from, to)).Select(d => d.ReportDate).Distinct().Order())
        {
            var report = await store.Get(day);
            if (lookups.Office)
            {
                report.Narratives.RemoveAll(n => !Belongs(n.SubContractor, contractor));
                report.ManPower.RemoveAll(m => !Belongs(m.SubContractor, contractor));
                report.Machinery.RemoveAll(m => !Belongs(m.SubContractor, contractor));
                report.Comments = new();
                if (report.Narratives.Count + report.ManPower.Count + report.Machinery.Count == 0) continue;
            }
            reports.Add(report);
        }

        var here = new Tables(store);
        var tables = new Dictionary<string, List<ExchangeRow>>();
        foreach (var register in Registers.All.Where(r => r.Open && !login))
        {
            var rows = new List<ExchangeRow>();
            foreach (var row in (await here.Get(register.Name)).ById.Values)
                if (!lookups.Office || await here.Belongs(register, row, contractor)) rows.Add(new(row.Key, await here.Travel(register, row.Values)));
            tables[register.Name] = rows;
        }
        var choices = new Dictionary<string, List<Choice>>();
        foreach (var table in Registers.Shared)
            choices[table] = (await store.GetChoices(table)).FindAll(c => table != Registers.Contractors || Belongs(c.Label, contractor));

        var body = JsonSerializer.SerializeToUtf8Bytes(new ExchangeFile(contractor, from, to, DateTime.UtcNow, lookups with { Office = false, Rights = null, Department = "", Contractors = [contractor] }, reports) { Tables = tables, Choices = choices, Columns = ColumnNames, Login = login, Number = login ? await store.GetNumber(to) : "" }, Rules.Json);
        return [.. Encoding.ASCII.GetBytes($"{Mark} {Version} {Hash(body)}\n"), .. body];
    }

    /// <summary>Checks the size first, so a huge file is never read into memory.</summary>
    public static ExchangeFile Open(string path) => new FileInfo(path).Length > MaxBytes ? throw TooBig() : Read(File.ReadAllBytes(path));

    public static StoreException TooBig() => new("این فایل بزرگ‌تر از ۵۰ مگابایت است و خوانده نمی‌شود.");

    public static ExchangeFile Read(byte[] data)
    {
        if (data.Length > MaxBytes) throw TooBig();
        var end = data.AsSpan(0, Math.Min(data.Length, 200)).IndexOf((byte)'\n');
        var header = Encoding.ASCII.GetString(data, 0, Math.Max(end, 0)).Split(' ');
        if (header.Length < 2 || header[0] != Mark || !int.TryParse(header[1], out var version) || version < 1)
            throw new StoreException("این فایل خروجی سامانه پیمانکاران نیست.");
        if (version > Version) throw new StoreException("این فایل با نسخه جدیدتری از برنامه ساخته شده است. برنامه را به‌روز کنید.");

        // The hash finds damage in transit, not forgery: anyone can compute it, so the content is checked like any other input.
        var body = data.AsSpan(end + 1);
        ExchangeFile? file = null;
        if (header.Length == 3 && header[2] == Hash(body))
            try { file = JsonSerializer.Deserialize<ExchangeFile>(body, Strict); }
            catch (JsonException) { }
        foreach (var (table, rows) in file?.Tables ?? [])
            if (Registers.All.FirstOrDefault(r => r.Name == table) is { } register && file!.Columns.TryGetValue(table, out var names) && rows?.Contains(null!) == false)
                file.Tables[table] = rows.ConvertAll(r => r with { Values = Registers.Align(register, names, r.Values) });
        if (file == null || !Complete(file.Lookups, file.Reports) || !Complete(file.Tables, file.Choices) || file.Contractor.Trim().Length is < 1 or > 50 || file.CreatedUtc.Year < 2000
            || file.From.Year < 1900 || file.To < file.From || file.To.DayNumber - file.From.DayNumber >= MaxDays)
            throw new StoreException("محتوای فایل آسیب دیده است. از فرستنده بخواهید دوباره آن را بسازد و بفرستد.");
        if (file.Reports.Any(r => r.ReportDate < file.From || r.ReportDate > file.To)) throw new StoreException("فایل گزارشی بیرون از بازه خود دارد و پذیرفته نشد.");
        if (file.Reports.DistinctBy(r => r.ReportDate).Count() != file.Reports.Count) throw new StoreException("فایل برای یک روز بیش از یک گزارش دارد و پذیرفته نشد.");
        return file with { Contractor = file.Contractor.Trim() };
    }

    /// <summary>A contractor's own store follows the lists of the office. The sample store plays the office, so it keeps its own.</summary>
    public static bool TakesLookups(IReportStore store, ExchangeFile file) => Own(store)
        && file.Lookups.JobTitles.Count + file.Lookups.Machines.Count + file.Lookups.Units.Count + file.Lookups.Uoms.Count > 0;

    public static async Task<List<ImportDay>> Compare(IReportStore store, ExchangeFile file)
    {
        if (store is LocalStore { Account: { } account } && account.Contractor != file.Contractor) throw new StoreException($"این فایل مال «{file.Contractor}» است، ولی این رایانه مال «{account.Contractor}» است.");
        if (TakesLookups(store, file)) ((LocalStore)store).SetLookups(file.Lookups, file.Choices);
        var here = await store.GetLookups();
        if (!Own(store) && !here.Office && !here.Contractors.Contains(file.Contractor)) throw new StoreException($"این فایل مال «{file.Contractor}» است و با نام کاربری شما وارد نمی‌شود.");
        var existing = (await store.GetDays(file.From, file.To)).Select(d => d.ReportDate).ToHashSet();
        var days = new List<ImportDay>();
        foreach (var incoming in file.Reports.OrderBy(r => r.ReportDate).Select(Rules.Copy))
        {
            var original = Content(incoming);
            // In the office every row carries its contractor, so a corrected file can replace exactly those rows later.
            if (Own(store)) Sign(incoming, file.Contractor, "");
            else Sign(incoming, "", file.Contractor);
            var current = existing.Contains(incoming.ReportDate) || !here.Office ? await store.Get(incoming.ReportDate) : new DailyReport { ReportDate = incoming.ReportDate };
            // Files from the office have no notes, and that is no reason to lose the ones written here.
            if (incoming.Comments is { Client: "", Contractor: "", Hse: "" }) incoming.Comments = current.Comments;
            var notes = !Own(store) && !here.Office && incoming.Comments is not { Client: "", Contractor: "", Hse: "" };
            if (notes) incoming.Comments = new();
            if (!Own(store) && !here.Office && current.ReportNo != "") (incoming.ReportNo, incoming.Weather) = (current.ReportNo, current.Weather);
            // Several contractors hand in a file for one day, and the head of the day is the office's.
            var part = file.Excel && !file.WholeDays && !Own(store);
            var dropped = part && current.Version != 0 && incoming.Comments is not { Client: "", Contractor: "", Hse: "" } && Head(new() { Comments = incoming.Comments }) != Head(new() { Comments = current.Comments });
            if (part && current.Version != 0) (incoming.Weather, incoming.Comments) = (current.Weather, current.Comments);
            if (file.Excel && (part || incoming.ReportNo == "") && (current.ReportNo != "" ? current.ReportNo : await store.GetNumber(incoming.ReportDate)) is { Length: > 0 } number) incoming.ReportNo = number;
            List<string> problems = [.. file.Unread.GetValueOrDefault(incoming.ReportDate, []), .. Rules.Validate(incoming)];
            if (part && here.Office && !here.Contractors.Contains(file.Contractor)) problems.Add($"«{file.Contractor}» در فهرست پیمانکاران نیست.");
            var names = incoming.Narratives.Select(n => n.SubContractor).Concat(incoming.ManPower.Select(m => m.SubContractor)).Concat(incoming.Machinery.Select(m => m.SubContractor)).Select(n => n.Trim()).Where(n => n != "").Distinct().ToList();
            if (file.Excel && !file.WholeDays && names.Any(n => n != file.Contractor)) problems.Add($"این فایل مال «{file.Contractor}» است، ولی این روز ردیف پیمانکار دیگری دارد.");
            var used = Clean(incoming);
            // The same code can mean another job in another database. An Excel file has names, already looked up in the lists here.
            foreach (var id in file.Excel ? [] : used.ManPower.Select(m => m.JobId).Distinct())
                Code("شغلی", id, file.Lookups.JobTitles.Find(j => j.Id == id)?.Name, here.JobTitles.Find(j => j.Id == id)?.Name, problems);
            foreach (var id in file.Excel ? [] : used.Machinery.Select(m => m.MachinId).Distinct())
                Code("ماشین‌آلات", id, file.Lookups.Machines.Find(m => m.Id == id)?.Name, here.Machines.Find(m => m.Id == id)?.Name, problems);

            var (mine, all) = (Rows(current, file.Contractor), Rows(current, null));
            var unnamed = current.Narratives.Count(n => n.SubContractor.Trim() == "") + current.ManPower.Count(m => m.SubContractor.Trim() == "") + current.Machinery.Count(m => m.SubContractor.Trim() == "");
            var sameHead = Head(current) == Head(incoming);
            DayState State()
            {
                if (problems.Count > 0) return DayState.Invalid;
                if (current.Version == 0) return DayState.New;
                if (Content(current) is var stored && (stored == original || stored == Content(incoming))) return DayState.Same;
                if (Own(store) || file.WholeDays) return DayState.Different;
                if (mine == Rows(incoming, null) && (sameHead || mine != all)) return DayState.Same;
                // Several contractors write on one day: the first rows of one of them are an addition, not a change. Rows without a name could be the same work, so those need a person to look.
                return unnamed == 0 && mine == Rows(new(), null) ? DayState.New : DayState.Different;
            }
            var state = State();
            if (current.Version != 0 && state != DayState.Invalid && !Own(store) && !file.WholeDays)
            {
                var foreign = incoming.Narratives.Count(n => !Belongs(n.SubContractor, file.Contractor));
                if (foreign > 0) problems.Add(Shamsi.Digits($"{foreign} ردیف پیمانکار دیگر فقط با «جایگزینی کل روز» وارد می‌شود."));
                if (state == DayState.Different && unnamed > 0) problems.Add(Shamsi.Digits($"«جایگزینی ردیف‌های پیمانکار» {unnamed} ردیف فعلی بدون نام پیمانکار را نگه می‌دارد."));
                if (!sameHead) problems.Add("شماره گزارش، هوا یا یادداشت‌ها فرق دارد و فقط با «جایگزینی کل روز» عوض می‌شود.");
            }
            if (file.Excel && state is DayState.New or DayState.Different)
            {
                if (state == DayState.Different)
                    problems.Add(part ? Shamsi.Digits($"از «{file.Contractor}» اینجا {Lines(current, file.Contractor)} ردیف هست و در فایل {Lines(incoming)} ردیف. جایگزینی فقط همین ردیف‌ها را عوض می‌کند.")
                        : Shamsi.Digits($"این روز اینجا {Lines(current)} ردیف دارد و در فایل {Lines(incoming)} ردیف. جایگزینی، ردیف‌های اینجا را پاک می‌کند."));
                if (incoming.Narratives.Count(n => n.Qty == 0) is > 0 and var empty) problems.Add(Shamsi.Digits($"{empty} فعالیت مقدار ندارد."));
                if (here.Office && string.Join("، ", names.Except(here.Contractors)) is { Length: > 0 } unknown) problems.Add($"در فهرست پیمانکاران نیست: {unknown}");
            }
            if (dropped) problems.Add("یادداشت‌های این فایل وارد نمی‌شود، چون این روز اینجا ثبت شده است. اگر لازم است، آن‌ها را دستی بنویسید.");
            if (notes) problems.Add("یادداشت‌ها وارد نمی‌شود، چون آن‌ها را فقط دفتر می‌نویسد.");
            days.Add(new(incoming, current, state, problems, !file.Excel ? null : part ? DayAction.ReplaceOwn : DayAction.Replace));
        }
        return days;
    }

    public static async Task<ExchangeResult> Apply(IReportStore store, ExchangeFile file, List<ImportDay> days)
    {
        var (saved, skipped, conflicts, unreachable) = (0, 0, 0, 0);
        var errors = new Dictionary<DateOnly, string>();
        foreach (var day in days)
        {
            var report = day.Allowed.Contains(day.Action) ? Result(day, Own(store) ? "" : file.Contractor) : null;
            if (report == null || Content(report) == Content(day.Current)) { skipped++; continue; }
            try
            {
                if (Rules.Validate(report) is { Count: > 0 } invalid) throw new StoreException(string.Join(" ", invalid));
                await store.Save(report);
                (saved, unreachable) = (saved + 1, 0);
            }
            catch (StoreException e)
            {
                errors[day.Incoming.ReportDate] = e.Message;
                if (e is ConflictException) conflicts++;
                // An inner exception means the store itself failed; waiting for a timeout on each of 366 days would take hours.
                unreachable = e.InnerException == null ? 0 : unreachable + 1;
                if (unreachable < 3) continue;
                foreach (var rest in days.SkipWhile(d => d != day).Skip(1))
                    if (rest.Action == DayAction.Skip) skipped++;
                    else errors[rest.Incoming.ReportDate] = e.Message;
                break;
            }
        }
        return new(saved, skipped, conflicts, errors);
    }

    static DailyReport? Result(ImportDay day, string contractor)
    {
        if (day.Action == DayAction.Skip) return null;
        var incoming = Clean(day.Incoming);
        incoming.Version = day.Current.Version;
        if (day.Action == DayAction.Replace || day.Current.Version == 0) return incoming;

        var report = Rules.Copy(day.Current);
        report.Narratives = [.. report.Narratives.Where(n => !Belongs(n.SubContractor, contractor)), .. incoming.Narratives.Where(n => Belongs(n.SubContractor, contractor))];
        report.ManPower = [.. report.ManPower.Where(m => !Belongs(m.SubContractor, contractor)), .. incoming.ManPower.Where(m => Belongs(m.SubContractor, contractor))];
        report.Machinery = [.. report.Machinery.Where(m => !Belongs(m.SubContractor, contractor)), .. incoming.Machinery.Where(m => Belongs(m.SubContractor, contractor))];
        return report;
    }

    static void Sign(DailyReport report, string from, string to)
    {
        foreach (var n in report.Narratives) if (Belongs(n.SubContractor, from)) n.SubContractor = to;
        foreach (var m in report.ManPower) if (Belongs(m.SubContractor, from)) m.SubContractor = to;
        foreach (var m in report.Machinery) if (Belongs(m.SubContractor, from)) m.SubContractor = to;
    }

    static bool Belongs(string name, string contractor) => name.Trim() == contractor;

    static int Lines(DailyReport r, string? contractor = null)
    {
        var c = Clean(r);
        return c.Narratives.Count(n => contractor == null || Belongs(n.SubContractor, contractor)) + c.ManPower.Count(m => contractor == null || Belongs(m.SubContractor, contractor)) + c.Machinery.Count(m => contractor == null || Belongs(m.SubContractor, contractor));
    }

    static string Head(DailyReport r) => Content(new() { ReportNo = r.ReportNo, Weather = r.Weather, Comments = r.Comments });

    /// <summary>The lines of one contractor on a day, or of everybody, in a form that can be compared.</summary>
    static string Rows(DailyReport r, string? contractor) => Content(new()
    {
        Narratives = r.Narratives.FindAll(n => contractor == null || Belongs(n.SubContractor, contractor)),
        ManPower = r.ManPower.FindAll(m => contractor == null || Belongs(m.SubContractor, contractor)),
        Machinery = r.Machinery.FindAll(m => contractor == null || Belongs(m.SubContractor, contractor)),
    });

    // ---- registers ----

    /// <summary>The rows of a store, read once, with what is needed to give them their travelling form.</summary>
    class Tables(IReportStore store)
    {
        readonly Dictionary<string, (Dictionary<string, Row> ById, Dictionary<string, Row> ByKey)> _tables = [];
        readonly Dictionary<string, Dictionary<string, string>> _labels = [];

        public async Task<(Dictionary<string, Row> ById, Dictionary<string, Row> ByKey)> Get(string table)
        {
            if (_tables.TryGetValue(table, out var known)) return known;
            var rows = new Dictionary<string, Row>();
            for (var skip = 0; ; skip += Registers.PageSize)
            {
                var page = await store.GetRows(table, "", skip);
                foreach (var row in page.Rows) rows[$"{row.Id}"] = row;
                if (skip + Registers.PageSize >= page.Total || page.Rows.Count == 0) break;
            }
            return _tables[table] = (rows, rows.Values.ToDictionary(r => r.Key));
        }

        public async Task<Dictionary<string, string>> Labels(string table) => _labels.TryGetValue(table, out var known) ? known
            : _labels[table] = (await store.GetChoices(table)).ToDictionary(c => $"{c.Id}", c => c.Label.Trim());

        public async Task<bool> Belongs(Register register, Row row, string contractor)
        {
            var (col, value) = (register.Columns[register.OwnerIndex], row.Values[register.OwnerIndex]);
            return col.Ref switch
            {
                null => Exchange.Belongs(value, contractor),
                Registers.Contractors => (await Labels(col.Ref)).GetValueOrDefault(value) == contractor,
                _ => (await Get(col.Ref)).ById.TryGetValue(value, out var parent) && await Belongs(Registers.Find(col.Ref), parent, contractor),
            };
        }

        public async Task<string[]> Travel(Register register, string[] values)
        {
            var result = Normal(register, values);
            foreach (var (i, col) in register.Columns.Index())
                if (Carried(col) && result[i] != "" && (await Get(col.Ref!)).ById.TryGetValue(result[i], out var to)) result[i] = to.Key;
            return result;
        }
    }

    /// <summary>True when the column points at rows that travel in the same file.</summary>
    static bool Carried(Col col) => col.Ref != null && Registers.Find(col.Ref).Open;

    /// <summary>Without the owner's name, and with one way to write each number.</summary>
    static string[] Normal(Register register, string[] values) => [.. register.Columns.Zip(values, (col, value) =>
        col.Name == register.Owner && !Carried(col) ? "" : col.Kind == Kind.Decimal && Registers.TryParse(col, value.Trim(), out var number) && number is decimal d ? d.ToString("0.##", CultureInfo.InvariantCulture) : value.Trim())];

    /// <summary>Compares the register rows of a file with the ones here. Call after Compare, which brings the office's lists to a contractor's computer. Rows that are only here are left alone.</summary>
    public static async Task<List<ImportRow>> CompareRows(IReportStore store, ExchangeFile file)
    {
        var (here, own, result) = (new Tables(store), Own(store), new List<ImportRow>());
        var there = file.Choices.ToDictionary(t => t.Key, t => t.Value.ToDictionary(c => $"{c.Id}", c => c.Label.Trim()));
        var keys = file.Tables.ToDictionary(t => t.Key, t => t.Value.Select(r => r.Key).ToHashSet());
        foreach (var register in Registers.All.Where(r => file.Tables.GetValueOrDefault(r.Name) is { Count: > 0 }))
        {
            var (byId, byKey) = await here.Get(register.Name);
            // Rows of this contractor that did not come from a file, by content: the same row may have been typed in here.
            var typed = new HashSet<string>();
            foreach (var row in byId.Values)
                if (!keys[register.Name].Contains(row.Key) && (own || await here.Belongs(register, row, file.Contractor))) typed.Add(string.Join('\n', await here.Travel(register, row.Values)));

            foreach (var incoming in file.Tables[register.Name].Select(r => r with { Values = Normal(register, r.Values) }))
            {
                var values = incoming.Values;
                var problems = Registers.Validate(register, [new(0, "", [.. register.Columns.Zip(values, (c, v) => Carried(c) && v != "" ? "0" : v)])]);
                foreach (var (col, value) in register.Columns.Zip(values).Where(x => x.First.Ref != null && x.Second != ""))
                    if (Carried(col))
                    {
                        if (!keys.GetValueOrDefault(col.Ref!, []).Contains(value) && !(await here.Get(col.Ref!)).ByKey.ContainsKey(value)) problems.Add($"ردیفی که «{col.Title}» به آن اشاره می‌کند در فایل و اینجا نیست.");
                    }
                    else if (Registers.Shared.Contains(col.Ref) && int.TryParse(value, out var id))
                        Code($"«{col.Title}»", id, there.GetValueOrDefault(col.Ref!)?.GetValueOrDefault(value), (await here.Labels(col.Ref!)).GetValueOrDefault(value), problems);
                if (!own && register.Columns[register.OwnerIndex].Ref == Registers.Contractors && !(await here.Labels(Registers.Contractors)).ContainsValue(file.Contractor))
                    problems.Add($"«{file.Contractor}» در فهرست پیمانکاران نیست.");

                var current = byKey.GetValueOrDefault(incoming.Key);
                if (!own && current == null && IsId(incoming.Key)) problems.Add("این ردیف دیگر در دفتر نیست.");
                if (!own && current != null && !await here.Belongs(register, current, file.Contractor)) problems.Add("این ردیف در دفتر مال این پیمانکار نیست.");

                var state = problems.Count > 0 ? DayState.Invalid : current == null ? DayState.New : DayState.Same;
                var twin = state == DayState.New && typed.Contains(string.Join('\n', values));
                if (twin) problems.Add("ردیفی با همین محتوا از قبل هست.");
                if (state == DayState.Same)
                    foreach (var (col, now, then) in register.Columns.Zip(await here.Travel(register, current!.Values), values).Where(x => x.Second != x.Third))
                    {
                        state = DayState.Different;
                        problems.Add(col.Ref != null ? $"«{col.Title}» فرق دارد." : $"{col.Title}: اینجا «{Show(col, now)}»، در فایل «{Show(col, then)}».");
                    }
                result.Add(new(register, incoming, current, state, problems, Title(register, values), twin));
            }
        }
        return result;

        string Title(Register register, string[] values) => string.Join("، ", register.Columns.Zip(values, (col, value) =>
            col.Ref != null ? there.GetValueOrDefault(col.Ref)?.GetValueOrDefault(value) ?? "" : Show(col, value)).Where(v => v != "").Take(3));
        static string Show(Col col, string value) => Registers.TryParse(col, value, out var parsed) && parsed is DateOnly { Year: > 622 } date ? Shamsi.Short(date) : value;
    }

    public static async Task<RowsResult> ApplyRows(IReportStore store, ExchangeFile file, List<ImportRow> rows)
    {
        var (saved, failed) = (0, 0);
        void Fail(ImportRow row, string why)
        {
            failed++;
            row.Problems.Insert(0, "نوشته نشد: " + why);
        }

        StoreException? down = null;
        var wanted = rows.FindAll(r => r.Action != DayAction.Skip && r.Allowed.Contains(r.Action));
        // Rows that others point at come first, since the others need their new ids.
        foreach (var table in wanted.GroupBy(r => r.Register).OrderBy(g => g.Key.Columns.Any(Carried)))
        {
            var changes = new List<(ImportRow Row, RowChange Change)>();
            try
            {
                if (down != null) throw down;
                var here = new Tables(store);
                var owner = table.Key.Columns[table.Key.OwnerIndex];
                var name = Own(store) || Carried(owner) ? "" : owner.Ref == null ? file.Contractor : (await here.Labels(owner.Ref)).FirstOrDefault(l => l.Value == file.Contractor).Key ?? "";
                foreach (var row in table)
                {
                    string[] values = [.. row.Incoming.Values];
                    if (!Carried(owner)) values[table.Key.OwnerIndex] = name;
                    var missing = false;
                    foreach (var (i, col) in table.Key.Columns.Index().Where(c => Carried(c.Item) && values[c.Index] != ""))
                        if ((await here.Get(col.Ref!)).ByKey.TryGetValue(values[i], out var to)) values[i] = $"{to.Id}";
                        else missing = true;
                    if (missing) Fail(row, "ردیفی که به آن اشاره می‌کند وارد نشده است.");
                    else changes.Add((row, new(row.Current?.Id ?? 0, row.Current?.Version ?? "", values, row.Current == null ? row.Incoming.Key : "")));
                }
            }
            catch (StoreException e)
            {
                down = e;
                foreach (var row in table.Except(changes.Select(c => c.Row)).Where(r => r.Problems.FirstOrDefault()?.StartsWith("نوشته نشد") != true)) Fail(row, e.Message);
            }

            foreach (var part in changes.Chunk(100))
                if (down == null && await Save(part) is { } refused)
                    // One bad row refuses the whole part, so its rows go one by one.
                    foreach (var one in part)
                    {
                        if (part.Length > 1 && down == null) refused = await Save([one]);
                        if (refused != null) Fail(one.Row, refused.Message);
                    }
                else if (down != null) foreach (var one in part) Fail(one.Row, down.Message);

            async Task<StoreException?> Save((ImportRow Row, RowChange Change)[] part)
            {
                try
                {
                    await store.SaveRows(table.Key.Name, [.. part.Select(p => p.Change)]);
                    saved += part.Length;
                    return null;
                }
                catch (StoreException e)
                {
                    // An inner exception means the store itself failed, and every further try would wait for a timeout.
                    if (e.InnerException != null) down = e;
                    return e;
                }
            }
        }
        return new(saved, rows.Count - saved - failed, failed);
    }

    static void Code(string kind, int id, string? there, string? here, List<string> problems)
    {
        if (there == null) problems.Add(Shamsi.Digits($"نام کد {kind} {id} در فایل نیست."));
        else if (here == null) problems.Add(Shamsi.Digits($"کد {kind} {id}") + $" («{there}») در فهرست‌های اینجا وجود ندارد.");
        else if (here != there) problems.Add(Shamsi.Digits($"کد {kind} {id}") + $" در فایل «{there}» و اینجا «{here}» است.");
    }

    /// <summary>A copy without empty lines and without row numbers, which belong to the database it came from.</summary>
    static DailyReport Clean(DailyReport report)
    {
        var r = Rules.Copy(report);
        r.ManPower.RemoveAll(m => m is { LocalDay: 0, LocalNight: 0, LocalRest: 0, NonLocalDay: 0, NonLocalNight: 0, NonLocalRest: 0 });
        r.Machinery.RemoveAll(m => m is { DayQty: 0, NightQty: 0, IdleQty: 0, RepairQty: 0 });
        r.Narratives.ForEach(n => n.Id = 0);
        r.ManPower.ForEach(m => m.Id = 0);
        r.Machinery.ForEach(m => m.Id = 0);
        return r;
    }

    static string Content(DailyReport report)
    {
        var r = Clean(report);
        r.Version = 0;
        // Databases return 85.00 for 85; the division drops the trailing zeros.
        r.Narratives.ForEach(n => n.Qty /= 1.0000000000000000000000000000m);
        r.ManPower = [.. r.ManPower.OrderBy(m => JsonSerializer.Serialize(m), StringComparer.Ordinal)];
        r.Machinery = [.. r.Machinery.OrderBy(m => JsonSerializer.Serialize(m), StringComparer.Ordinal)];
        return JsonSerializer.Serialize(r, Rules.Json);
    }

    static string Hash(ReadOnlySpan<byte> body) => Convert.ToHexStringLower(SHA256.HashData(body));
}
