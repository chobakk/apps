using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ContractorApp.Core;

/// <summary>Daily reports of one period, carried between two computers as a file.</summary>
public record ExchangeFile(string Contractor, DateOnly From, DateOnly To, DateTime CreatedUtc, Lookups Lookups, List<DailyReport> Reports);

public enum DayState { New, Same, Different, Invalid }
public enum DayAction { Skip, Add, Replace, ReplaceActivities }

/// <summary>One day of a file next to what the receiving store has. Current has version 0 when the store has no report.</summary>
public class ImportDay(DailyReport incoming, DailyReport current, DayState state, List<string> problems)
{
    public DailyReport Incoming { get; } = incoming;
    public DailyReport Current { get; } = current;
    public DayState State { get; } = state;
    public List<string> Problems { get; } = problems;
    public DayAction Action { get; set; } = state == DayState.New ? DayAction.Add : DayAction.Skip;

    public DayAction[] Allowed => State switch
    {
        DayState.New => [DayAction.Skip, DayAction.Add],
        DayState.Different => [DayAction.Skip, DayAction.Replace, DayAction.ReplaceActivities],
        _ => [DayAction.Skip],
    };
}

/// <summary>Errors holds every day that was not saved, conflicts included.</summary>
public record ExchangeResult(int Saved, int Skipped, int Conflicts, Dictionary<DateOnly, string> Errors);

public static class Exchange
{
    public const int MaxDays = 366, MaxBytes = 50 * 1024 * 1024;
    const string Mark = "CONTRACTOR-REPORT";
    const int Version = 1;

    // Also refuses records with a missing field, which would otherwise be null.
    internal static readonly JsonSerializerOptions Strict = new(Rules.Json) { RespectRequiredConstructorParameters = true };

    /// <summary>What the serializer does not check: null list entries, and repeated codes, which the entry grids cannot show.</summary>
    internal static bool Complete(Lookups l, List<DailyReport> reports) =>
        !l.JobTitles.Contains(null!) && !l.Machines.Contains(null!) && !l.Units.Contains(null!) && !l.Uoms.Contains(null!)
        && l.JobTitles.DistinctBy(j => j.Id).Count() == l.JobTitles.Count && l.Machines.DistinctBy(m => m.Id).Count() == l.Machines.Count
        && reports.All(r => r != null && !r.Narratives.Contains(null!) && !r.ManPower.Contains(null!) && !r.Machinery.Contains(null!));

    public static async Task<byte[]> Export(IReportStore store, string contractor, DateOnly from, DateOnly to)
    {
        contractor = contractor.Trim();
        if (contractor.Length is < 1 or > 50) throw new StoreException("نام پیمانکار را وارد کنید (حداکثر ۵۰ نویسه).");
        if (to < from) throw new StoreException("تاریخ پایان نباید پیش از تاریخ شروع باشد.");
        if (to.DayNumber - from.DayNumber >= MaxDays) throw new StoreException(Shamsi.Digits($"بازه نباید بیشتر از {MaxDays} روز باشد."));

        var lookups = await store.GetLookups() with { Office = false };
        var reports = new List<DailyReport>();
        foreach (var day in (await store.GetDays(from, to)).Select(d => d.ReportDate).Distinct().Order()) reports.Add(await store.Get(day));
        var body = JsonSerializer.SerializeToUtf8Bytes(new ExchangeFile(contractor, from, to, DateTime.UtcNow, lookups, reports), Rules.Json);
        return [.. Encoding.ASCII.GetBytes($"{Mark} {Version} {Hash(body)}\n"), .. body];
    }

    public static ExchangeFile Read(byte[] data)
    {
        if (data.Length > MaxBytes) throw new StoreException("این فایل بزرگ‌تر از ۵۰ مگابایت است و خوانده نمی‌شود.");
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
        if (file == null || !Complete(file.Lookups, file.Reports) || file.Contractor.Trim().Length is < 1 or > 50 || file.CreatedUtc.Year < 2000
            || file.From.Year < 1900 || file.To < file.From || file.To.DayNumber - file.From.DayNumber >= MaxDays)
            throw new StoreException("محتوای فایل آسیب دیده است. از فرستنده بخواهید دوباره آن را بسازد و بفرستد.");
        if (file.Reports.Any(r => r.ReportDate < file.From || r.ReportDate > file.To)) throw new StoreException("فایل گزارشی بیرون از بازه خود دارد و پذیرفته نشد.");
        if (file.Reports.DistinctBy(r => r.ReportDate).Count() != file.Reports.Count) throw new StoreException("فایل برای یک روز بیش از یک گزارش دارد و پذیرفته نشد.");
        return file with { Contractor = file.Contractor.Trim() };
    }

    /// <summary>A contractor's own store follows the lists of the office. The sample store plays the office, so it keeps its own.</summary>
    public static bool TakesLookups(IReportStore store, ExchangeFile file) => store is LocalStore and not SampleStore
        && file.Lookups.JobTitles.Count + file.Lookups.Machines.Count + file.Lookups.Units.Count + file.Lookups.Uoms.Count > 0;

    public static async Task<List<ImportDay>> Compare(IReportStore store, ExchangeFile file)
    {
        if (TakesLookups(store, file)) ((LocalStore)store).SetLookups(file.Lookups);
        var here = await store.GetLookups();
        var existing = (await store.GetDays(file.From, file.To)).Select(d => d.ReportDate).ToHashSet();
        var days = new List<ImportDay>();
        foreach (var incoming in file.Reports.OrderBy(r => r.ReportDate).Select(Rules.Copy))
        {
            var original = Content(incoming);
            // In the office every activity carries its contractor, so a corrected file can replace exactly those rows later.
            if (!TakesLookups(store, file)) Sign(incoming, file.Contractor);
            var current = existing.Contains(incoming.ReportDate) ? await store.Get(incoming.ReportDate) : new DailyReport { ReportDate = incoming.ReportDate };
            var problems = Rules.Validate(incoming);
            var used = Clean(incoming);
            // The same code can mean another job in another database.
            foreach (var id in used.ManPower.Select(m => m.JobId).Distinct())
                Code("شغلی", id, file.Lookups.JobTitles.Find(j => j.Id == id)?.Name, here.JobTitles.Find(j => j.Id == id)?.Name, problems);
            foreach (var id in used.Machinery.Select(m => m.MachinId).Distinct())
                Code("ماشین‌آلات", id, file.Lookups.Machines.Find(m => m.Id == id)?.Name, here.Machines.Find(m => m.Id == id)?.Name, problems);

            var state = problems.Count > 0 ? DayState.Invalid : current.Version == 0 ? DayState.New : Content(current) is var stored && (stored == original || stored == Content(incoming)) ? DayState.Same : DayState.Different;
            if (state == DayState.Different)
            {
                var foreign = incoming.Narratives.Count(n => n.SubContractor.Trim() != "" && !Belongs(n, file.Contractor));
                var unnamed = current.Narratives.Count(n => n.SubContractor.Trim() == "");
                if (foreign > 0) problems.Add(Shamsi.Digits($"«جایگزینی فعالیت‌ها» {foreign} ردیف پیمانکار دیگر را وارد نمی‌کند."));
                if (unnamed > 0) problems.Add(Shamsi.Digits($"«جایگزینی فعالیت‌ها» {unnamed} ردیف فعلی بدون نام پیمانکار را نگه می‌دارد."));
            }
            days.Add(new(incoming, current, state, problems));
        }
        return days;
    }

    public static async Task<ExchangeResult> Apply(IReportStore store, ExchangeFile file, List<ImportDay> days)
    {
        var (saved, skipped, conflicts, unreachable) = (0, 0, 0, 0);
        var errors = new Dictionary<DateOnly, string>();
        foreach (var day in days)
        {
            var report = day.Allowed.Contains(day.Action) ? Result(day, file.Contractor) : null;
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
        if (day.Action != DayAction.ReplaceActivities) return incoming;

        var report = Rules.Copy(day.Current);
        Sign(incoming, contractor);
        report.Narratives = [.. report.Narratives.Where(n => !Belongs(n, contractor)), .. incoming.Narratives.Where(n => Belongs(n, contractor))];
        return report;
    }

    static void Sign(DailyReport report, string contractor)
    {
        foreach (var n in report.Narratives) if (n.SubContractor.Trim() == "") n.SubContractor = contractor;
    }

    static bool Belongs(Narrative n, string contractor) => n.SubContractor.Trim() == contractor;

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
