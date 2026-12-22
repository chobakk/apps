using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ContractorApp.Core;

/// <summary>The one person who signs in on a contractor's computer. LoginFile is when the office made the file that allowed it.</summary>
public record Account(string Contractor, string User, byte[] Salt, byte[] Hash, DateTime LoginFile)
{
    /// <summary>The office's report number of one day, to count from until there are reports here.</summary>
    public string Number { get; init; } = "";
    public DateOnly NumberDay { get; init; }
}

/// <summary>Reports and register rows kept on this computer: in one file when given a path, otherwise only in memory.</summary>
public class LocalStore : IReportStore
{
    record Saved(Lookups Lookups, List<DailyReport> Reports)
    {
        public Dictionary<string, List<Row>> Rows { get; init; } = [];
        public Dictionary<string, List<Choice>> Choices { get; init; } = [];
        public Dictionary<string, string[]> Columns { get; init; } = [];
        public Account? Account { get; init; }
    }

    readonly string? _path;
    DateTime _written;
    readonly Dictionary<DateOnly, string> _reports = [];
    Dictionary<string, List<Row>> _rows = [];
    /// <summary>The office's lists that rows point at, as brought by its last file.</summary>
    Dictionary<string, List<Choice>> _choices = [];

    /// <summary>Null until a login file of the office was used.</summary>
    public Account? Account { get; private set; }
    protected Lookups Lookups { get; set; } = new([], [], [], []);

    public LocalStore() { }

    public LocalStore(string path)
    {
        _path = path;
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(path), Exchange.Strict);
            foreach (var (table, rows) in saved?.Rows ?? [])
                if (Registers.All.FirstOrDefault(r => r.Name == table) is { } register && saved!.Columns.TryGetValue(table, out var names)) rows?.ForEach(r => r.Values = Registers.Align(register, names, r.Values));
            if (saved == null || !Exchange.Complete(saved.Lookups, saved.Reports) || saved.Reports.DistinctBy(r => r.ReportDate).Count() != saved.Reports.Count
                || !Exchange.Complete(saved.Rows.ToDictionary(t => t.Key, t => t.Value.ConvertAll(r => new ExchangeRow(r.Key, r.Values))), saved.Choices) || saved.Rows.Values.Any(t => t.DistinctBy(r => r.Id).Count() != t.Count))
                throw new JsonException();
            Lookups = saved.Lookups with { Office = false };
            saved.Reports.ForEach(Put);
            (_rows, _choices, Account) = (saved.Rows, saved.Choices, saved.Account);
            _written = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (JsonException e)
        {
            throw new StoreException($"فایل اطلاعات خراب است و دست‌نخورده باقی ماند. نسخه پشتیبان یا فایل دیگری انتخاب کنید:\n{path}", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StoreException($"فایل اطلاعات این رایانه خوانده نشد:\n{path}", e);
        }
    }

    /// <summary>For the login window. A file that should be there and is not is reported, and never replaced by an empty one.</summary>
    public static LocalStore Open(string path, bool create)
    {
        if (!create && !File.Exists(path)) throw new StoreException($"فایل اطلاعات پیدا نشد یا در دسترس نیست. آن را به جای خود برگردانید یا فایل دیگری انتخاب کنید:\n{path}");
        return new LocalStore(path);
    }

    /// <summary>
    /// Whether this file of the office lets someone choose a user name and password here. One that was used, or is older than the used one, does not, so a found file is no way in.
    /// Nothing proves that the office made it, and the data file itself is not encrypted: this keeps honest people apart, not an attacker.
    /// </summary>
    public void CheckLogin(ExchangeFile file)
    {
        if (!file.Login) throw new StoreException("این فایل، فایل ورود نیست. از دفتر «فایل ورود» بخواهید.");
        if ((Account?.Contractor ?? (Lookups.Contractors is [var only] ? only : file.Contractor)) is var mine && mine != file.Contractor)
            throw new StoreException($"این فایل مال «{file.Contractor}» است، ولی اطلاعات این رایانه مال «{mine}» است.");
        if (file.CreatedUtc <= Account?.LoginFile) throw new StoreException("این فایل قبلاً استفاده شده یا قدیمی است. از دفتر فایل ورود تازه بخواهید.");
    }

    /// <summary>True when there is work here that no office file has named a contractor for yet.</summary>
    public bool Unnamed => Account == null && Lookups.Contractors.Count != 1 && _reports.Count + _rows.Count > 0;

    /// <summary>Takes the lists and the name from the office's login file, and the user name and password from the contractor. Reports and rows stay.</summary>
    public void SetLogin(ExchangeFile file, string user, string password)
    {
        CheckLogin(file);
        user = user.Trim();
        if (user.Length is 0 or > 50) throw new StoreException("نام کاربری باید بین ۱ تا ۵۰ نویسه باشد.");
        Passwords.Check(user, password);
        var salt = RandomNumberGenerator.GetBytes(16);
        var account = new Account(file.Contractor, user, salt, Passwords.Slow(password, salt), file.CreatedUtc) { Number = file.Number ?? "", NumberDay = file.To };
        SetLookups(file.Lookups with { Contractors = [file.Contractor] }, file.Choices, account);
    }

    public void SignIn(string user, string password)
    {
        if (Account == null || !user.Trim().Equals(Account.User, StringComparison.OrdinalIgnoreCase) || !CryptographicOperations.FixedTimeEquals(Passwords.Slow(password, Account.Salt), Account.Hash))
            throw new StoreException("نام کاربری یا رمز عبور درست نیست.");
    }

    public void SetLookups(Lookups lookups, Dictionary<string, List<Choice>>? choices = null, Account? account = null)
    {
        lock (_reports)
        {
            lookups = lookups with { Office = false, Rights = null };
            choices = choices is { Count: > 0 } ? choices : _choices;
            account ??= Account;
            Write(lookups, _reports, _rows, choices, account);
            (Lookups, _choices, Account) = (lookups, choices, account);
        }
    }

    // shortcut: every save rewrites the whole file, fine for some years of reports; one file per year when saving gets slow.
    void Write(Lookups lookups, Dictionary<DateOnly, string> reports, Dictionary<string, List<Row>> rows, Dictionary<string, List<Choice>> choices, Account? account)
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
                file.Write(Encoding.UTF8.GetBytes($$"""{"lookups":{{JsonSerializer.Serialize(lookups, Rules.Json)}},"reports":[{{string.Join(",\n", reports.Values)}}],"rows":{{JsonSerializer.Serialize(rows, Rules.Json)}},"choices":{{JsonSerializer.Serialize(choices, Rules.Json)}},"columns":{{JsonSerializer.Serialize(Exchange.ColumnNames, Rules.Json)}},"account":{{JsonSerializer.Serialize(account, Rules.Json)}}}"""));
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

    public async Task<string> GetNumber(DateOnly date)
    {
        var used = (await GetDays(DateOnly.MinValue, DateOnly.MaxValue)).Select(d => (d.ReportDate, d.ReportNo, 1)).ToList();
        if (used.Count > 0 || Account is not { Number: not "" } first) return Rules.NumberFor(date, used);
        return date == first.NumberDay ? first.Number : Rules.NumberFor(date, [(first.NumberDay, first.Number, 1)]);
    }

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
            Write(Lookups, new(_reports) { [copy.ReportDate] = JsonSerializer.Serialize(copy, Rules.Json) }, _rows, _choices, Account);
            Put(copy);
            return Task.FromResult(copy);
        }
    }

    protected void Put(DailyReport r) => _reports[r.ReportDate] = JsonSerializer.Serialize(r, Rules.Json);

    public Task<RowPage> GetRows(string table, string search, int skip, string sort = "")
    {
        lock (_reports)
        {
            var found = _rows.GetValueOrDefault(table, []).Where(r => r.Values.Any(v => v.Contains(search, StringComparison.OrdinalIgnoreCase))).OrderByDescending(r => r.Id).ToList();
            if (Registers.Find(table) is var register && register.SortColumn(sort) is { } by) found = Sorted(found, by, Array.IndexOf(register.Columns, by), sort[0] == '-');
            return Task.FromResult(new RowPage(found.Skip(skip).Take(Registers.PageSize).ToList(), found.Count));
        }
    }

    List<Row> Sorted(List<Row> rows, Col by, int at, bool down)
    {
        var labels = by.Ref == null ? [] : GetChoices(by.Ref).Result.ToDictionary(c => $"{c.Id}", c => c.Label);
        // Numbers by value; dates are stored as yyyy-MM-dd, which sorts as text.
        var sorted = rows.OrderBy(r => by is { Ref: null, Kind: Kind.Int or Kind.Decimal } && decimal.TryParse(r.Values[at], NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : decimal.MinValue)
            .ThenBy(r => labels.GetValueOrDefault(r.Values[at], r.Values[at]), StringComparer.OrdinalIgnoreCase).ToList();
        if (down) sorted.Reverse();
        return sorted;
    }

    public Task<List<Choice>> GetChoices(string table)
    {
        lock (_reports)
            return Task.FromResult(_choices.GetValueOrDefault(table) ?? _rows.GetValueOrDefault(table, []).Select(r => new Choice(r.Id,
                string.Join(" ", r.Values.Where((v, i) => v != "" && Registers.Find(table).Columns[i].Kind == Kind.Text).Take(table == Registers.Contractors ? 1 : 2)))).ToList());
    }

    public Task SaveRows(string table, List<RowChange> changes)
    {
        if (_path != null && !Registers.Find(table).Open) return Task.FromException(new StoreException("این فهرست فقط در دفتر ویرایش می‌شود."));
        lock (_reports)
        {
            var rows = _rows.GetValueOrDefault(table, []).ToList();
            if (changes.Any(c => c.Id != 0 ? rows.All(r => r.Id != c.Id || r.Version != c.Version) : c.Key != "" && rows.Any(r => r.Key == c.Key))) return Task.FromException(new ConflictException());
            foreach (var c in changes)
            {
                if (c.Values == null && _rows.Any(t => Registers.Find(t.Key).Columns.Index().Any(col => col.Item.Ref == table && t.Value.Any(r => r.Values[col.Index] == $"{c.Id}"))))
                    return Task.FromException(new StoreException("این ردیف در بخش دیگری استفاده شده است و حذف نمی‌شود."));
                var key = c.Id == 0 ? c.Key : rows.Find(r => r.Id == c.Id)!.Key;
                rows.RemoveAll(r => r.Id == c.Id);
                if (c.Values != null) rows.Add(new Row { Id = c.Id == 0 ? rows.Select(r => r.Id).DefaultIfEmpty().Max() + 1 : c.Id, Version = Guid.NewGuid().ToString("N"), Values = c.Values, Key = key == "" ? Guid.NewGuid().ToString("N") : key });
            }
            var all = new Dictionary<string, List<Row>>(_rows) { [table] = rows };
            Write(Lookups, _reports, all, _choices, Account);
            _rows = all;
            return Task.CompletedTask;
        }
    }
}
