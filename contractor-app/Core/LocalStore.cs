using System.Text;
using System.Text.Json;

namespace ContractorApp.Core;

/// <summary>Reports kept on this computer: in one file when given a path, otherwise only in memory.</summary>
public class LocalStore : IReportStore
{
    record Saved(Lookups Lookups, List<DailyReport> Reports);

    readonly string? _path;
    DateTime _written;
    readonly Dictionary<DateOnly, string> _reports = [];
    readonly Dictionary<string, List<Row>> _rows = [];

    protected Lookups Lookups { get; set; } = new([], [], [], []);

    public LocalStore() { }

    public LocalStore(string path)
    {
        _path = path;
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(path), Exchange.Strict);
            if (saved == null || !Exchange.Complete(saved.Lookups, saved.Reports) || saved.Reports.DistinctBy(r => r.ReportDate).Count() != saved.Reports.Count)
                throw new JsonException();
            Lookups = saved.Lookups with { Office = false };
            saved.Reports.ForEach(Put);
            _written = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (JsonException e)
        {
            throw new StoreException($"فایل اطلاعات این رایانه خراب است و دست‌نخورده باقی ماند. آن را با نسخه پشتیبان جایگزین کنید یا به جای دیگری ببرید:\n{path}", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StoreException($"فایل اطلاعات این رایانه خوانده نشد:\n{path}", e);
        }
    }

    public void SetLookups(Lookups lookups)
    {
        lock (_reports)
        {
            lookups = lookups with { Office = false };
            Write(lookups, _reports);
            Lookups = lookups;
        }
    }

    // shortcut: every save rewrites the whole file, fine for some years of reports; one file per year when saving gets slow.
    void Write(Lookups lookups, Dictionary<DateOnly, string> reports)
    {
        if (_path == null) return;
        try
        {
            // Another window of the program would otherwise lose its reports to this one's older copy.
            if (File.Exists(_path) && File.GetLastWriteTimeUtc(_path) != _written)
                throw new StoreException("فایل اطلاعات بیرون از این پنجره تغییر کرده است. برنامه را ببندید و دوباره باز کنید.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var temp = _path + ".tmp";
            using (var file = File.Create(temp))
            {
                file.Write(Encoding.UTF8.GetBytes($$"""{"lookups":{{JsonSerializer.Serialize(lookups, Rules.Json)}},"reports":[{{string.Join(",\n", reports.Values)}}]}"""));
                // On disk before the rename, so a power cut cannot leave an empty file in place of the old one.
                file.Flush(true);
            }
            var written = File.GetLastWriteTimeUtc(temp);
            File.Move(temp, _path, true);
            _written = written;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StoreException($"ذخیره روی این رایانه انجام نشد. فضای دیسک و دسترسی به پوشه را بررسی کنید:\n{_path}", e);
        }
    }

    public Task<Lookups> GetLookups() => Task.FromResult(Lookups);

    public Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to)
    {
        lock (_reports)
            return Task.FromResult(_reports.Where(r => r.Key >= from && r.Key <= to)
                .Select(r => JsonSerializer.Deserialize<DailyReport>(r.Value, Rules.Json)!)
                .Select(r => new DaySummary(r.ReportDate, r.ReportNo, r.ManPower.Sum(m => m.Present()))).ToList());
    }

    public Task<DailyReport> Get(DateOnly date)
    {
        lock (_reports)
            return Task.FromResult(_reports.TryGetValue(date, out var json)
                ? JsonSerializer.Deserialize<DailyReport>(json, Rules.Json)!
                : new DailyReport { ReportDate = date });
    }

    public virtual Task<DailyReport> Save(DailyReport report)
    {
        lock (_reports)
        {
            if (Get(report.ReportDate).Result.Version != report.Version) return Task.FromException<DailyReport>(new ConflictException());
            var copy = Rules.Copy(report);
            copy.Version++;
            Write(Lookups, new(_reports) { [copy.ReportDate] = JsonSerializer.Serialize(copy, Rules.Json) });
            Put(copy);
            return Task.FromResult(copy);
        }
    }

    protected void Put(DailyReport r) => _reports[r.ReportDate] = JsonSerializer.Serialize(r, Rules.Json);

    public Task<RowPage> GetRows(string table, string search, int skip)
    {
        lock (_reports)
        {
            var found = _rows.GetValueOrDefault(table, []).Where(r => r.Values.Any(v => v.Contains(search, StringComparison.OrdinalIgnoreCase))).OrderByDescending(r => r.Id).ToList();
            return Task.FromResult(new RowPage(found.Skip(skip).Take(Registers.PageSize).ToList(), found.Count));
        }
    }

    public Task<List<Choice>> GetChoices(string table)
    {
        lock (_reports)
            return Task.FromResult(_rows.GetValueOrDefault(table, []).Select(r => new Choice(r.Id, string.Join(" ", r.Values.Take(2)).Trim())).ToList());
    }

    public Task SaveRows(string table, List<RowChange> changes)
    {
        // The file holds only daily reports, so these rows would be lost on exit.
        if (_path != null) return Task.FromException(new StoreException("این فهرست فقط در دفتر ویرایش می‌شود."));
        lock (_reports)
        {
            if (!_rows.TryGetValue(table, out var rows)) _rows[table] = rows = [];
            if (changes.Any(c => c.Id != 0 && rows.All(r => r.Id != c.Id || r.Version != c.Version))) return Task.FromException(new ConflictException());
            foreach (var c in changes)
            {
                rows.RemoveAll(r => r.Id == c.Id);
                if (c.Values != null) rows.Add(new Row { Id = c.Id == 0 ? rows.Select(r => r.Id).DefaultIfEmpty().Max() + 1 : c.Id, Version = Guid.NewGuid().ToString("N"), Values = c.Values });
            }
            return Task.CompletedTask;
        }
    }
}
