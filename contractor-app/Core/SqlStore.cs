using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace ContractorApp.Core;

/// <summary>Reads and writes the SQL Server database. userName is stored with every activity line; office opens the registers.</summary>
public class SqlStore(string connectionString, string userName, bool office) : IReportStore, IAccount
{
    public bool Office => office;

    /// <summary>An empty user signs in with the Windows account.</summary>
    public static string ConnectionString(string server, string database, string user, string password)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = user == "", ConnectTimeout = 10, ApplicationName = "ContractorApp",
            // shortcut: office servers use their self-made certificate, so traffic is encrypted but the server is not proven; set to false once it has a real one.
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = true,
        };
        if (user != "") (builder.UserID, builder.Password) = (user, password);
        return builder.ConnectionString;
    }

    /// <summary>SQL Server itself checks the password. Null when it is wrong or the user belongs to neither role.</summary>
    public static Task<SqlStore?> Login(string connectionString, string user, bool allowAdmin) => Run(async () =>
    {
        await using var db = new SqlConnection(connectionString);
        try { await db.OpenAsync(); }
        // 18456 wrong password or disabled, 4060 no access to this database.
        catch (SqlException e) when (e.Number is 18456 or 18470 or 4060) { return null; }
        var role = (int)(await Command(db, null, """
            SELECT CASE WHEN IS_ROLEMEMBER('app_office') = 1 THEN 2 WHEN IS_ROLEMEMBER('app_contractor') = 1 THEN 1 WHEN IS_ROLEMEMBER('db_owner') = 1 THEN 3 ELSE 0 END
            """).ExecuteScalarAsync())!;
        return role == 0 || role == 3 && !allowAdmin ? null : new SqlStore(connectionString, user == "" ? Environment.UserName : user, role > 1);
    });

    public Task ChangePassword(string oldPassword, string newPassword)
    {
        var user = new SqlConnectionStringBuilder(connectionString);
        if (!user.IntegratedSecurity) user.Password = oldPassword;
        return Passwords.Change(user.ConnectionString, newPassword);
    }

    // ---- daily report ----

    public Task<Lookups> GetLookups() => Run(async () =>
    {
        await using var db = await Open();
        await using var r = await Command(db, null, """
            SELECT JobID, COALESCE(JobTitleFA, JobTitleEN, ''), ISNULL(Department, ''), CAST(IIF(DirectIndirect = 'Direct', 1, 0) AS bit) FROM dbo.Tbl_JobTitle ORDER BY SortDep, SortJob, JobID;
            SELECT ID, COALESCE(MachinFA, MachinEN, ''), ISNULL(Department, '') FROM dbo.Tbl_Machin ORDER BY SortNo, ID;
            SELECT UnitName FROM dbo.Tbl_Unit WHERE UnitName <> '' ORDER BY UnitName;
            SELECT UnitFa FROM dbo.Tbl_UOM WHERE UnitFa <> '' ORDER BY ID;
            """).ExecuteReaderAsync();
        var jobs = await List(r, x => new JobTitle(x.GetInt32(0), x.GetString(1).Trim(), x.GetString(2).Trim(), x.GetBoolean(3)));
        await r.NextResultAsync();
        var machines = await List(r, x => new Machine(x.GetInt32(0), x.GetString(1).Trim(), x.GetString(2).Trim()));
        await r.NextResultAsync();
        var units = await List(r, x => x.GetString(0).Trim());
        await r.NextResultAsync();
        return new Lookups(jobs, machines, units, await List(r, x => x.GetString(0).Trim())) { Office = office };
    });

    public Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to) => Run(async () =>
    {
        await using var db = await Open();
        await using var r = await Command(db, null, """
            SELECT ReportDate, ISNULL(MAX(ReportNo), ''), SUM(Present) FROM (
                SELECT ReportDate, ReportNo COLLATE DATABASE_DEFAULT ReportNo, 0 Present FROM dbo.Tbl_Narrative
                UNION ALL SELECT ReportDate, ReportNo COLLATE DATABASE_DEFAULT, 0 FROM dbo.Tbl_WeatherDaily
                UNION ALL SELECT ReportDate, NULL, ISNULL(LocalDay, 0) + ISNULL(LocalNight, 0) + ISNULL(NonLocalDay, 0) + ISNULL(NonLocalNight, 0) FROM dbo.Tbl_ManPower
                UNION ALL SELECT ReportDate, NULL, 0 FROM dbo.Tbl_Machinary) d
            WHERE ReportDate BETWEEN @from AND @to GROUP BY ReportDate
            """, ("from", from), ("to", to)).ExecuteReaderAsync();
        return await List(r, x => new DaySummary(x.GetFieldValue<DateOnly>(0), x.GetString(1).Trim(), x.GetInt32(2)));
    });

    public Task<DailyReport> Get(DateOnly date) => Run(async () =>
    {
        await using var db = await Open();
        return await Load(db, null, date);
    });

    static async Task<DailyReport> Load(SqlConnection db, SqlTransaction? tran, DateOnly date)
    {
        var report = new DailyReport { ReportDate = date };
        await using (var r = await Command(db, tran, """
            SELECT ID, ReportNo, Caption, Unit, Activity, Description, Tag, Eleman, Axis, Uom, Qty, SubContractor, FinalText FROM dbo.Tbl_Narrative WHERE ReportDate = @date ORDER BY ID;
            SELECT ID, JobID, LocalDay, LocalNight, LocalRest, NonLocalDay, NonLocalNight, NonLocalRest FROM dbo.Tbl_ManPower WHERE ReportDate = @date ORDER BY ID;
            SELECT ID, MachinID, DayQty, NightQty, IdleQty, RepairQty FROM dbo.Tbl_Machinary WHERE ReportDate = @date ORDER BY ID;
            SELECT TOP 1 ReportNo, SiteStatus, WorkShift, TempMin, TempMax FROM dbo.Tbl_WeatherDaily WHERE ReportDate = @date ORDER BY ID DESC;
            """, ("date", date)).ExecuteReaderAsync())
        {
            report.Narratives = await List(r, x =>
            {
                if (Text(x, 1) != "") report.ReportNo = Text(x, 1);
                var n = new Narrative { Id = x.GetInt32(0), Caption = Text(x, 2), Unit = Text(x, 3), Activity = Text(x, 4), Description = Text(x, 5), Tag = Text(x, 6), Eleman = Text(x, 7), Axis = Text(x, 8), Uom = Text(x, 9), Qty = x.IsDBNull(10) ? 0 : x.GetDecimal(10), SubContractor = Text(x, 11) };
                // Some old rows were typed as one sentence only; without this they would look empty and be lost on the next edit.
                if ((n.Activity + n.Description).Trim() == "" && Text(x, 12).Trim() is { Length: > 0 and <= 500 } sentence)
                    n.Description = n.Caption != "" && sentence.StartsWith(n.Caption) ? sentence[n.Caption.Length..].Trim() : sentence;
                return n;
            });
            await r.NextResultAsync();
            report.ManPower = await List(r, x => new ManPower { Id = x.GetInt32(0), JobId = Int(x, 1), LocalDay = Int(x, 2), LocalNight = Int(x, 3), LocalRest = Int(x, 4), NonLocalDay = Int(x, 5), NonLocalNight = Int(x, 6), NonLocalRest = Int(x, 7) });
            await r.NextResultAsync();
            report.Machinery = await List(r, x => new Machinery { Id = x.GetInt32(0), MachinId = Int(x, 1), DayQty = Int(x, 2), NightQty = Int(x, 3), IdleQty = Int(x, 4), RepairQty = Int(x, 5) });
            await r.NextResultAsync();
            while (await r.ReadAsync())
            {
                if (report.ReportNo == "") report.ReportNo = Text(r, 0);
                report.Weather = new() { SiteStatus = Text(r, 1), WorkShift = Text(r, 2), TempMin = Degrees(Text(r, 3)), TempMax = Degrees(Text(r, 4)) };
            }
        }
        if (report.ReportNo != "")
        {
            await using var r = await Command(db, tran, "SELECT TOP 1 Client, Contractor, Hse FROM dbo.App_Comments WHERE ReportNo = @no ORDER BY ID DESC", ("no", report.ReportNo)).ExecuteReaderAsync();
            while (await r.ReadAsync()) report.Comments = new() { Client = Text(r, 0), Contractor = Text(r, 1), Hse = Text(r, 2) };
        }
        if (report.ReportNo != "" || report.Narratives.Count + report.ManPower.Count + report.Machinery.Count > 0)
            // The old tables have no version for a day as a whole, so it is taken from the content.
            report.Version = BitConverter.ToInt32(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(report, Rules.Json))) & int.MaxValue | 1;
        return report;

        static int? Degrees(string text) => int.TryParse(Shamsi.Latin(text), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    public Task<DailyReport> Save(DailyReport report) => Run(async () =>
    {
        await using var db = await Open();
        await using var tran = (SqlTransaction)await db.BeginTransactionAsync();
        Task<int> Exec(string sql, params (string, object?)[] values) => Command(db, tran, sql, values).ExecuteNonQueryAsync();

        // Two saves of one day run one after the other, so the second sees the first and is refused.
        if ((int)(await Command(db, tran, "DECLARE @r int; EXEC @r = sp_getapplock @key, 'Exclusive', 'Transaction', 15000; SELECT @r", ("key", "daily report")).ExecuteScalarAsync())! < 0)
            throw new StoreException("پایگاه داده مشغول است. چند لحظه دیگر دوباره ذخیره کنید.");
        var date = report.ReportDate;
        var old = await Load(db, tran, date);
        if (old.Version != report.Version) throw new ConflictException();

        // The notes hang on the report number, so a number shared by two days would mix their notes.
        if (report.ReportNo != old.ReportNo)
        {
            if (await Command(db, tran, """
                SELECT 1 WHERE EXISTS (SELECT 1 FROM dbo.Tbl_Narrative WHERE ReportNo = @no AND ReportDate <> @date) OR EXISTS (SELECT 1 FROM dbo.Tbl_WeatherDaily WHERE ReportNo = @no AND ReportDate <> @date)
                """, ("no", report.ReportNo), ("date", date)).ExecuteScalarAsync() != null)
                throw new StoreException("این شماره گزارش برای روز دیگری ثبت شده است.");
            await Exec("UPDATE dbo.Tbl_Narrative SET ReportNo = @no WHERE ReportDate = @date", ("no", report.ReportNo), ("date", date));
        }

        await Lines("Tbl_Narrative", old.Narratives, report.Narratives, n => n.Id, n =>
        [
            ("ReportNo", report.ReportNo), ("Caption", n.Caption), ("Unit", n.Unit), ("Activity", n.Activity), ("Description", n.Description), ("Tag", n.Tag), ("Eleman", n.Eleman), ("Axis", n.Axis), ("Uom", n.Uom),
            ("Qty", n.Qty == 0 ? null : decimal.Round(n.Qty, 2)), ("SubContractor", n.SubContractor), ("FinalText", FinalText(n)), ("UserData", userName),
        ]);
        await Lines("Tbl_ManPower", old.ManPower, report.ManPower, m => m.Id, m =>
        [
            ("JobID", m.JobId), ("LocalDay", m.LocalDay), ("LocalNight", m.LocalNight), ("LocalRest", m.LocalRest), ("NonLocalDay", m.NonLocalDay), ("NonLocalNight", m.NonLocalNight), ("NonLocalRest", m.NonLocalRest),
        ]);
        await Lines("Tbl_Machinary", old.Machinery, report.Machinery, m => m.Id, m =>
            [("MachinID", m.MachinId), ("DayQty", m.DayQty), ("NightQty", m.NightQty), ("IdleQty", m.IdleQty), ("RepairQty", m.RepairQty)]);

        var w = report.Weather;
        (string, object?)[] weather = [("no", report.ReportNo), ("date", date), ("status", w.SiteStatus), ("shift", w.WorkShift), ("min", w.TempMin?.ToString(CultureInfo.InvariantCulture)), ("max", w.TempMax?.ToString(CultureInfo.InvariantCulture))];
        if (await Exec("UPDATE dbo.Tbl_WeatherDaily SET ReportNo = @no, SiteStatus = @status, WorkShift = @shift, TempMin = @min, TempMax = @max WHERE ReportDate = @date", weather) == 0)
            await Exec("INSERT dbo.Tbl_WeatherDaily (ReportNo, ReportDate, SiteStatus, WorkShift, TempMin, TempMax) VALUES (@no, @date, @status, @shift, @min, @max)", weather);

        var c = report.Comments;
        (string, object?)[] notes = [("old", old.ReportNo == "" ? report.ReportNo : old.ReportNo), ("no", report.ReportNo), ("client", c.Client), ("contractor", c.Contractor), ("hse", c.Hse)];
        if (await Exec("UPDATE dbo.App_Comments SET ReportNo = @no, Client = @client, Contractor = @contractor, Hse = @hse WHERE ReportNo = @old", notes) == 0 && c.Client + c.Contractor + c.Hse != "")
            await Exec("INSERT dbo.App_Comments (ReportNo, Client, Contractor, Hse) VALUES (@no, @client, @contractor, @hse)", notes);

        var saved = await Load(db, tran, date);
        await tran.CommitAsync();
        return saved;

        // Touches only the lines that changed, since the old program may still show the others.
        async Task Lines<T>(string table, List<T> before, List<T> after, Func<T, int> id, Func<T, (string Name, object? Value)[]> values)
        {
            var stored = before.ToDictionary(id);
            var kept = after.Where(l => id(l) != 0).Select(id).ToHashSet();
            if (kept.Count != after.Count(l => id(l) != 0) || !kept.IsSubsetOf(stored.Keys)) throw new ConflictException();
            foreach (var gone in stored.Keys.Except(kept)) await Exec($"DELETE dbo.{table} WHERE ID = @ID", ("ID", gone));
            foreach (var line in after)
            {
                var row = values(line);
                if (id(line) == 0)
                    await Exec($"INSERT dbo.{table} (ReportDate, {string.Join(", ", row.Select(v => v.Name))}) VALUES (@ReportDate, {string.Join(", ", row.Select(v => "@" + v.Name))})", [("ReportDate", date), .. row]);
                else if (JsonSerializer.Serialize(line) != JsonSerializer.Serialize(stored[id(line)]))
                    await Exec($"UPDATE dbo.{table} SET {string.Join(", ", row.Select(v => $"{v.Name} = @{v.Name}"))} WHERE ID = @ID", [("ID", id(line)), .. row]);
            }
        }
    });

    /// <summary>The sentence the old program's printouts show for an activity.</summary>
    public static string FinalText(Narrative n) =>
        string.Join(" ", new[] { n.Caption, n.Activity, n.Description, n.Eleman, n.Axis, n.Tag, n.Qty == 0 ? "" : FormattableString.Invariant($"( {n.Qty:0.##} {n.Uom} )") }.Select(p => p.Trim()).Where(p => p != ""));

    // ---- registers ----

    public Task<RowPage> GetRows(string table, string search, int skip) => Run(async () =>
    {
        var register = Registers.Find(table);
        // The data uses Persian letters and Latin digits; keyboards differ.
        var term = Shamsi.Latin(search).Replace('ي', 'ی').Replace('ك', 'ک');
        var where = term == "" ? "1 = 1" : string.Join(" OR ", register.Columns.Where(c => c.Kind == Kind.Text || c.Ref != null).Select(c => c.Ref == null
            ? $"t.[{c.Name}] LIKE @like ESCAPE '\\'"
            : Registers.Find(c.Ref) is var to ? $"t.[{c.Name}] IN (SELECT t.[{to.Id}] FROM dbo.{to.Name} t WHERE {to.Label} LIKE @like ESCAPE '\\')" : ""));
        (string, object?)[] values = [("like", "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%"), ("skip", Math.Max(skip, 0)), ("take", Registers.PageSize)];
        var from = $"FROM {register.Source ?? "dbo." + register.Name} t";

        await using var db = await Open();
        await using var r = await Command(db, null, $"""
            SELECT COUNT(*) {from} WHERE {where};
            SELECT t.[{register.Id}], {Version(register)}, {string.Join(", ", register.Columns.Select(c => $"t.[{c.Name}]"))} {from} WHERE {where}
            ORDER BY t.[{register.Id}] DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;
            """, values).ExecuteReaderAsync();
        var total = (await List(r, x => x.GetInt32(0)))[0];
        await r.NextResultAsync();
        return new RowPage(await List(r, x => new Row
        {
            Id = x.GetInt32(0), Version = Convert.ToHexString((byte[])x[1]),
            Values = register.Columns.Select((_, i) => x.GetValue(i + 2) switch
            {
                DBNull => "",
                bool b => b ? "1" : "0",
                DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
                var v => Convert.ToString(v, CultureInfo.InvariantCulture)!.TrimEnd(),
            }).ToArray(),
        }), total);
    });

    static string Version(Register r) => r.ReadOnly ? "CAST(0 AS binary(1))" : r.RowVersion ? "CAST(t.RV AS binary(8))"
        : $"CAST(BINARY_CHECKSUM({string.Join(", ", r.Columns.Select(c => $"t.[{c.Name}]"))}) AS binary(4))";

    public Task<List<Choice>> GetChoices(string table) => Run(async () =>
    {
        var register = Registers.Find(table);
        if (register.Label == null) return [];
        await using var db = await Open();
        await using var r = await Command(db, null, $"SELECT t.[{register.Id}], {register.Label} FROM dbo.{register.Name} t ORDER BY 2, 1").ExecuteReaderAsync();
        return await List(r, x => new Choice(x.GetInt32(0), Text(x, 1).Trim()));
    });

    public Task SaveRows(string table, List<RowChange> changes) => Run(async () =>
    {
        var register = Registers.Find(table);
        var pointing = Registers.All.SelectMany(r => r.Columns.Where(c => c.Ref == table).Select(c => $"EXISTS (SELECT 1 FROM dbo.{r.Name} WHERE [{c.Name}] = @id)")).ToList();
        await using var db = await Open();
        await using var tran = (SqlTransaction)await db.BeginTransactionAsync();
        foreach (var change in changes)
        {
            var values = change.Values == null ? [] : register.Columns.Zip(change.Values, (col, text) =>
                (col.Name, Value: Registers.TryParse(col, text.Trim(), out var value) ? value : throw new StoreException($"مقدار «{text}» برای «{col.Title}» پذیرفته نیست."))).ToArray();
            (string, object?)[] all = [("id", change.Id), ("version", Convert.FromHexString(change.Version)), .. values.Select((v, i) => ($"p{i}", v.Value))];
            if (change.Values == null && pointing.Count > 0 && await Command(db, tran, $"SELECT 1 WHERE {string.Join(" OR ", pointing)}", ("id", change.Id)).ExecuteScalarAsync() != null)
                throw new StoreException("این ردیف در بخش دیگری استفاده شده است و حذف نمی‌شود.");
            var sql = change switch
            {
                { Values: null } => $"DELETE t FROM dbo.{register.Name} t WHERE t.[{register.Id}] = @id AND {Version(register)} = @version",
                { Id: 0 } => $"INSERT dbo.{register.Name} ({string.Join(", ", values.Select(v => $"[{v.Name}]"))}) VALUES ({string.Join(", ", values.Select((_, i) => $"@p{i}"))})",
                _ => $"UPDATE t SET {string.Join(", ", values.Select((v, i) => $"[{v.Name}] = @p{i}"))} FROM dbo.{register.Name} t WHERE t.[{register.Id}] = @id AND {Version(register)} = @version",
            };
            if (await Command(db, tran, sql, all).ExecuteNonQueryAsync() == 0) throw new ConflictException();
        }
        await tran.CommitAsync();
        return true;
    });

    // ---- plumbing ----

    async Task<SqlConnection> Open()
    {
        var db = new SqlConnection(connectionString);
        await db.OpenAsync();
        return db;
    }

    static SqlCommand Command(SqlConnection db, SqlTransaction? tran, string sql, params (string Name, object? Value)[] values)
    {
        var command = new SqlCommand(sql, db, tran);
        // The old program leaves empty fields NULL, so this one does too.
        foreach (var (name, value) in values) command.Parameters.AddWithValue("@" + name, value is null or "" ? DBNull.Value : value);
        return command;
    }

    static async Task<List<T>> List<T>(SqlDataReader r, Func<SqlDataReader, T> read)
    {
        var list = new List<T>();
        while (await r.ReadAsync()) list.Add(read(r));
        return list;
    }

    static string Text(SqlDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);
    static int Int(SqlDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetInt32(i);

    static async Task<T> Run<T>(Func<Task<T>> work)
    {
        // Off the window's thread, since opening a connection blocks at first.
        try { return await Task.Run(work); }
        catch (SqlException e)
        {
            throw new StoreException(e.Number switch
            {
                229 or 230 or 262 => "شما اجازه این کار را در پایگاه داده ندارید.",
                208 => "این پایگاه داده برای برنامه آماده نشده است. آن را با «راه‌اندازی» در صفحه ورود آماده کنید.",
                18456 or 18470 or 4060 => "ورود به پایگاه داده پذیرفته نشد. نام کاربری، رمز عبور و نام پایگاه داده را بررسی کنید.",
                1205 => "کاربر دیگری هم‌زمان در حال ذخیره بود. دوباره ذخیره کنید.",
                _ when e.Class >= 20 || e.Number is -2 or 53 or 258 or 10060 or 10061 or 11001 => "ارتباط با پایگاه داده برقرار نشد. نام سرور و شبکه را بررسی کنید.",
                _ => Shamsi.Digits($"خطای پایگاه داده (کد {e.Number}). "),
            }, e);
        }
        catch (FormatException) { throw new ConflictException(); }
        catch (InvalidOperationException e) { throw new StoreException("ارتباط با پایگاه داده برقرار نشد. دوباره تلاش کنید.", e); }
    }
}
