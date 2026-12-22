using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace ContractorApp.Core;

/// <summary>
/// Reads and writes the SQL Server database. userName is stored with every activity line.
/// With a contractor every query is limited to that contractor's rows, whatever the caller asks for; null is the office.
/// </summary>
public class SqlStore(string connectionString, string userName, string? contractor) : IReportStore, IAccount
{
    /// <summary>An empty name would otherwise match nothing or everything, depending on the query.</summary>
    readonly string? _contractor = contractor?.Trim() is "" ? throw new StoreException("نام کاربری شما به هیچ پیمانکاری وصل نیست. از دفتر بخواهید آن را تنظیم کند.") : contractor?.Trim();

    /// <summary>An empty user signs in with the Windows account.</summary>
    public static string ConnectionString(string server, string database, string user, string password)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = user == "", ConnectTimeout = 10, ApplicationName = "ContractorApp",
            // shortcut: office servers use their self-made certificate, so traffic is encrypted but the server is not proven; set to false once it has a real one.
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = true,
        };
        if (user != "") (builder.UserID, builder.Password) = (user, user == Access.AdminLogin ? Passwords.Stretch(password) : password);
        return builder.ConnectionString;
    }

    /// <summary>The connection for what a person typed. "admin" is the administrator of the app, or else a login of that name.</summary>
    public static Task<string> Resolve(string server, string database, string user, string password) => Run(async () =>
    {
        if (user.Equals(Access.Admin, StringComparison.OrdinalIgnoreCase))
        {
            var admin = ConnectionString(server, database, Access.AdminLogin, password);
            await using var db = new SqlConnection(new SqlConnectionStringBuilder(admin) { InitialCatalog = "master" }.ConnectionString);
            try
            {
                await db.OpenAsync();
                return admin;
            }
            catch (SqlException e) when (e.Number == 18456) { }
        }
        return ConnectionString(server, database, user, password);
    });

    /// <summary>Writes a sign-in to the log of the access manager.</summary>
    public static Task SignedIn(string connectionString, string user, string how) => Run(async () =>
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync();
        return await Command(db, null, "IF OBJECT_ID(N'dbo.App_Log') IS NOT NULL INSERT dbo.App_Log (UserID, Event, Detail) VALUES (@user, @event, @how)", ("user", user), ("event", Access.SignIn), ("how", how)).ExecuteNonQueryAsync();
    });

    /// <summary>What the access manager allows this user. Read every time, so a change counts at once. A database from before it has no limits.</summary>
    async Task<Dictionary<string, int>?> Rights()
    {
        await using var db = await Open();
        return Access.Parse(await Command(db, null, """
            IF OBJECT_ID(N'dbo.App_UserAccess') IS NOT NULL SELECT COALESCE(t.Rights, u.Rights) FROM dbo.App_UserAccess u LEFT JOIN dbo.App_Team t ON t.Name = u.Team WHERE u.UserID = @user
            """, ("user", userName)).ExecuteScalarAsync());
    }

    async Task Need(string part, int level)
    {
        var rights = await Rights();
        if (part == Access.Daily && level == 1 ? !Access.ReadsDaily(rights) : Access.Level(rights, part) < level) throw new StoreException(level == 2 ? $"شما اجازه ورود داده در «{part}» را ندارید." : $"شما به «{part}» دسترسی ندارید.");
    }

    /// <summary>For the web service. SQL Server itself checks the password. True for the office, false for a contractor, null when it is wrong or the user belongs to neither role.</summary>
    public static Task<bool?> Login(string connectionString) => Run<bool?>(async () =>
    {
        await using var db = new SqlConnection(connectionString);
        try { await db.OpenAsync(); }
        // 18456 wrong password or disabled, 4060 no access to this database, 18486 to 18488 locked, expired or due for a change. All look the same from outside.
        catch (SqlException e) when (e.Number is 18456 or 18470 or 18486 or 18487 or 18488 or 4060) { return null; }
        var role = (int)(await Command(db, null, """
            SELECT CASE WHEN IS_ROLEMEMBER('app_office') = 1 THEN 2 WHEN IS_ROLEMEMBER('app_contractor') = 1 THEN 1 ELSE 0 END
            """).ExecuteScalarAsync())!;
        return role == 0 ? null : role > 1;
    });

    /// <summary>For the login window: returns when someone of the office, or an administrator, can work with this database, and otherwise says what is in the way.</summary>
    public static Task CheckOffice(string connectionString) => Run(async () =>
    {
        await using var db = new SqlConnection(connectionString);
        try { await db.OpenAsync(); }
        catch (SqlException e) when (e.Number == 4060) { throw new StoreException("سرور جواب داد، ولی این پایگاه داده روی آن نیست یا این کاربر به آن دسترسی ندارد.", e); }
        // The object names are visible only to users with a right on them, so the roles come first.
        var problem = await Command(db, null, """
            SELECT CASE WHEN IS_ROLEMEMBER('app_office') = 1 OR IS_ROLEMEMBER('db_owner') = 1 AND OBJECT_ID('dbo.App_Owner') IS NOT NULL THEN 0
                WHEN IS_ROLEMEMBER('app_contractor') = 1 THEN 1 WHEN OBJECT_ID('dbo.Tbl_Narrative') IS NOT NULL THEN 2 ELSE 3 END
            """).ExecuteScalarAsync();
        return problem switch
        {
            0 => true,
            1 => throw new StoreException("کاربران پیمانکار، در دفتر هم، از زبانه «اینترنت» وارد می‌شوند."),
            2 => throw new StoreException("این پایگاه داده هنوز آماده این برنامه نیست. مدیر سرور باید یک بار «راه‌اندازی پایگاه داده» را بزند."),
            _ => throw new StoreException("سرور وصل است، ولی این پایگاه داده برای این برنامه نیست یا این کاربر اجازه ورود به برنامه را ندارد."),
        };
    });

    /// <summary>The databases on the server that this login may open.</summary>
    public static Task<List<string>> Databases(string connectionString) => Run(async () =>
    {
        await using var db = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString);
        await db.OpenAsync();
        await using var r = await Command(db, null, "SELECT name FROM sys.databases WHERE database_id > 4 AND HAS_DBACCESS(name) = 1 ORDER BY name").ExecuteReaderAsync();
        return await List(r, x => x.GetString(0));
    });

    /// <summary>The contractor a login works for, "" when none was set. Needs an office connection: contractors' own logins can read no table.</summary>
    public static Task<string> ContractorOf(string connectionString, string user) => Run(async () =>
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync();
        return await Command(db, null, "SELECT Contractor FROM dbo.App_UserContractor WHERE UserID = @user", ("user", user)).ExecuteScalarAsync() as string ?? "";
    });

    /// <summary>True when an administrator blocked or changed this login since the given moment (UTC). Needs an office connection.</summary>
    public static Task<bool> AccessChanged(string connectionString, string user, DateTime since) => Run(async () =>
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync();
        // The type AddWithValue picks for a date is too coarse, and starts in 1753.
        return await Command(db, null, "SELECT 1 FROM dbo.App_AccessChange WHERE UserID = @user AND At >= CAST(@since AS datetime2)", ("user", user), ("since", since.ToString("O", CultureInfo.InvariantCulture))).ExecuteScalarAsync() != null;
    });

    /// <summary>SQL that is true when the column holds the name in @contractor. Exact, so that two similar names never share rows.</summary>
    static string Same(string column) => $"LTRIM(RTRIM({column})) COLLATE Latin1_General_BIN2 = @contractor";

    /// <summary>SQL that is true for the rows of @contractor.</summary>
    static string Mine(Register r, string t = "t") => r.Columns.FirstOrDefault(c => c.Name == r.Owner) switch
    {
        null => "1 = 0",
        { Side: true } => $"EXISTS (SELECT 1 FROM dbo.App_Owner x WHERE x.TableName = '{r.Name}' AND x.RowId = {t}.[{r.Id}] AND {Same("x.Contractor")})",
        { Ref: Registers.Contractors } c => $"{t}.[{c.Name}] IN (SELECT ConID FROM dbo.Tbl_Contractor WHERE {Same("ConName")})",
        { Ref: { } parent } c => $"EXISTS (SELECT 1 FROM dbo.{parent} p WHERE p.[{Registers.Find(parent).Id}] = {t}.[{c.Name}] AND {Mine(Registers.Find(parent), "p")})",
        var c => Same($"{t}.[{c.Name}]"),
    };

    static string OwnerJoin(string table, string id) => $"LEFT JOIN dbo.App_Owner o ON o.TableName = '{table}' AND o.RowId = t.[{id}]";

    static async Task SetOwner(SqlConnection db, SqlTransaction tran, string table, int id, string owner, string key = "") => await Command(db, tran, """
        UPDATE dbo.App_Owner SET Contractor = @owner WHERE TableName = @table AND RowId = @id;
        IF @@ROWCOUNT = 0 AND (@owner IS NOT NULL OR @key IS NOT NULL) INSERT dbo.App_Owner (TableName, RowId, Contractor, RowKey) VALUES (@table, @id, @owner, @key);
        """, ("table", table), ("id", id), ("owner", owner.Trim()), ("key", key)).ExecuteNonQueryAsync();

    public Task ChangePassword(string oldPassword, string newPassword)
    {
        var user = new SqlConnectionStringBuilder(connectionString);
        if (!user.IntegratedSecurity) user.Password = user.UserID == Access.AdminLogin ? Passwords.Stretch(oldPassword) : oldPassword;
        return Passwords.Change(user.ConnectionString, newPassword);
    }

    // ---- daily report ----

    public Task<Lookups> GetLookups() => Run(async () =>
    {
        var rights = await Rights();
        await using var db = await Open();
        await using var r = await Command(db, null, """
            SELECT JobID, COALESCE(JobTitleFA, JobTitleEN, ''), ISNULL(Department, ''), CAST(IIF(DirectIndirect = 'Direct', 1, 0) AS bit) FROM dbo.Tbl_JobTitle ORDER BY SortDep, SortJob, JobID;
            SELECT ID, COALESCE(MachinFA, MachinEN, ''), ISNULL(Department, '') FROM dbo.Tbl_Machin ORDER BY SortNo, ID;
            SELECT UnitName FROM dbo.Tbl_Unit WHERE UnitName <> '' ORDER BY UnitName;
            SELECT UnitFa FROM dbo.Tbl_UOM WHERE UnitFa <> '' ORDER BY ID;
            SELECT DISTINCT LTRIM(RTRIM(ConName)) FROM dbo.Tbl_Contractor WHERE ConName <> '' ORDER BY 1;
            """).ExecuteReaderAsync();
        var jobs = await List(r, x => new JobTitle(x.GetInt32(0), x.GetString(1).Trim(), x.GetString(2).Trim(), x.GetBoolean(3)));
        await r.NextResultAsync();
        var machines = await List(r, x => new Machine(x.GetInt32(0), x.GetString(1).Trim(), x.GetString(2).Trim()));
        await r.NextResultAsync();
        var units = await List(r, x => x.GetString(0).Trim());
        await r.NextResultAsync();
        var uoms = await List(r, x => x.GetString(0).Trim());
        await r.NextResultAsync();
        return new Lookups(jobs, machines, units, uoms) { Rights = rights, Office = _contractor == null, Contractors = _contractor == null ? await List(r, x => x.GetString(0)) : [_contractor] };
    });

    public Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to) => Run(async () =>
    {
        await Need(Access.Daily, 1);
        var people = $"FROM dbo.Tbl_Narrative n WHERE ReportDate BETWEEN @from AND @to AND UserData <> '' AND (@contractor IS NULL OR {Same("SubContractor")})";
        await using var db = await Open();
        await using var r = await Command(db, null, $"""
            SELECT ReportDate, ISNULL(MAX(ReportNo), ''), SUM(Present * Mine) FROM (
                SELECT ReportDate, ReportNo COLLATE DATABASE_DEFAULT ReportNo, 0 Present, IIF(@contractor IS NULL OR {Same("SubContractor")}, 1, 0) Mine FROM dbo.Tbl_Narrative
                UNION ALL SELECT ReportDate, ReportNo COLLATE DATABASE_DEFAULT, 0, IIF(@contractor IS NULL, 1, 0) FROM dbo.Tbl_WeatherDaily
                UNION ALL SELECT ReportDate, NULL, ISNULL(LocalDay, 0) + ISNULL(LocalNight, 0) + ISNULL(NonLocalDay, 0) + ISNULL(NonLocalNight, 0), IIF(@contractor IS NULL OR {Same("o.Contractor")}, 1, 0)
                    FROM dbo.Tbl_ManPower t {OwnerJoin("Tbl_ManPower", "ID")}
                UNION ALL SELECT ReportDate, NULL, 0, IIF(@contractor IS NULL OR {Same("o.Contractor")}, 1, 0) FROM dbo.Tbl_Machinary t {OwnerJoin("Tbl_Machinary", "ID")}) d
            WHERE ReportDate BETWEEN @from AND @to GROUP BY ReportDate HAVING SUM(Mine) > 0;
            -- The old program stores the name of a person, this one the login. A database prepared before this version does not let the office read the names yet.
            IF HAS_PERMS_BY_NAME('dbo.Tbl_Users', 'OBJECT', 'SELECT', 'UserName', 'COLUMN') = 1
                SELECT DISTINCT ReportDate, COALESCE((SELECT TOP 1 u.UserName FROM dbo.Tbl_Users u WHERE u.UserID COLLATE DATABASE_DEFAULT = n.UserData COLLATE DATABASE_DEFAULT), n.UserData COLLATE DATABASE_DEFAULT) {people}
            ELSE SELECT DISTINCT ReportDate, UserData {people};
            """, ("from", from), ("to", to), ("contractor", _contractor)).ExecuteReaderAsync();
        var days = await List(r, x => new DaySummary(x.GetFieldValue<DateOnly>(0), x.GetString(1).Trim(), x.GetInt32(2)));
        await r.NextResultAsync();
        var names = (await List(r, x => (Day: x.GetFieldValue<DateOnly>(0), Name: x.GetString(1).Trim()))).ToLookup(x => x.Day, x => x.Name);
        return days.ConvertAll(d => d with { People = string.Join("، ", names[d.ReportDate].Distinct().Order()) });
    });

    public Task<string> GetNumber(DateOnly date) => Run(async () =>
    {
        await Need(Access.Daily, 1);
        await using var db = await Open();
        // Far more than the few days that count, in case some have several numbers.
        await using var r = await Command(db, null, """
            SELECT TOP 100 ReportDate, ReportNo, COUNT(*) FROM (
                SELECT ReportDate, ReportNo COLLATE DATABASE_DEFAULT ReportNo FROM dbo.Tbl_Narrative
                UNION ALL SELECT ReportDate, ReportNo COLLATE DATABASE_DEFAULT FROM dbo.Tbl_WeatherDaily) n
            WHERE ReportDate IS NOT NULL AND ReportNo LIKE '%[0-9]' GROUP BY ReportDate, ReportNo ORDER BY ABS(DATEDIFF(day, ReportDate, @date)), COUNT(*) DESC
            """, ("date", date)).ExecuteReaderAsync();
        return Rules.NumberFor(date, await List(r, x => (x.GetFieldValue<DateOnly>(0), x.GetString(1).Trim(), x.GetInt32(2))));
    });

    public Task<DailyReport> Get(DateOnly date) => Run(async () =>
    {
        await Need(Access.Daily, 1);
        await using var db = await Open();
        return await Load(db, null, date);
    });

    async Task<DailyReport> Load(SqlConnection db, SqlTransaction? tran, DateOnly date)
    {
        var report = new DailyReport { ReportDate = date };
        await using (var r = await Command(db, tran, $"""
            SELECT TOP 1 ReportNo FROM dbo.Tbl_Narrative WHERE ReportDate = @date AND ReportNo <> '' ORDER BY ID DESC;
            SELECT ID, Caption, Unit, Activity, Description, Tag, Eleman, Axis, Uom, Qty, SubContractor, FinalText FROM dbo.Tbl_Narrative
                WHERE ReportDate = @date AND (@contractor IS NULL OR {Same("SubContractor")}) ORDER BY ID;
            SELECT ID, JobID, LocalDay, LocalNight, LocalRest, NonLocalDay, NonLocalNight, NonLocalRest, o.Contractor FROM dbo.Tbl_ManPower t {OwnerJoin("Tbl_ManPower", "ID")}
                WHERE ReportDate = @date AND (@contractor IS NULL OR {Same("o.Contractor")}) ORDER BY ID;
            SELECT ID, MachinID, DayQty, NightQty, IdleQty, RepairQty, o.Contractor FROM dbo.Tbl_Machinary t {OwnerJoin("Tbl_Machinary", "ID")}
                WHERE ReportDate = @date AND (@contractor IS NULL OR {Same("o.Contractor")}) ORDER BY ID;
            SELECT TOP 1 ReportNo, SiteStatus, WorkShift, TempMin, TempMax FROM dbo.Tbl_WeatherDaily WHERE ReportDate = @date ORDER BY ID DESC;
            """, ("date", date), ("contractor", _contractor)).ExecuteReaderAsync())
        {
            // The number belongs to the whole day, so a contractor sees it even when only others have written.
            report.ReportNo = (await List(r, x => Text(x, 0))).FirstOrDefault("");
            await r.NextResultAsync();
            report.Narratives = await List(r, x =>
            {
                var n = new Narrative { Id = x.GetInt32(0), Caption = Text(x, 1), Unit = Text(x, 2), Activity = Text(x, 3), Description = Text(x, 4), Tag = Text(x, 5), Eleman = Text(x, 6), Axis = Text(x, 7), Uom = Text(x, 8), Qty = x.IsDBNull(9) ? 0 : x.GetDecimal(9), SubContractor = Text(x, 10) };
                // Some old rows were typed as one sentence only; without this they would look empty and be lost on the next edit.
                if ((n.Activity + n.Description).Trim() == "" && Text(x, 11).Trim() is { Length: > 0 and <= 500 } sentence)
                    n.Description = n.Caption != "" && sentence.StartsWith(n.Caption) ? sentence[n.Caption.Length..].Trim() : sentence;
                return n;
            });
            await r.NextResultAsync();
            report.ManPower = await List(r, x => new ManPower { Id = x.GetInt32(0), JobId = Int(x, 1), LocalDay = Int(x, 2), LocalNight = Int(x, 3), LocalRest = Int(x, 4), NonLocalDay = Int(x, 5), NonLocalNight = Int(x, 6), NonLocalRest = Int(x, 7), SubContractor = Text(x, 8) });
            await r.NextResultAsync();
            report.Machinery = await List(r, x => new Machinery { Id = x.GetInt32(0), MachinId = Int(x, 1), DayQty = Int(x, 2), NightQty = Int(x, 3), IdleQty = Int(x, 4), RepairQty = Int(x, 5), SubContractor = Text(x, 6) });
            await r.NextResultAsync();
            while (await r.ReadAsync())
            {
                if (report.ReportNo == "") report.ReportNo = Text(r, 0);
                report.Weather = new() { SiteStatus = Text(r, 1), WorkShift = Text(r, 2), TempMin = Degrees(Text(r, 3)), TempMax = Degrees(Text(r, 4)) };
            }
        }
        // The notes are about the whole site, so contractors do not get them.
        if (report.ReportNo != "" && _contractor == null)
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
        await Need(Access.Daily, 2);
        await using var db = await Open();
        await using var tran = (SqlTransaction)await db.BeginTransactionAsync();
        Task<int> Exec(string sql, params (string, object?)[] values) => Command(db, tran, sql, values).ExecuteNonQueryAsync();

        // Two saves of one day run one after the other, so the second sees the first and is refused.
        if ((int)(await Command(db, tran, "DECLARE @r int; EXEC @r = sp_getapplock @key, 'Exclusive', 'Transaction', 15000; SELECT @r", ("key", "daily report")).ExecuteScalarAsync())! < 0)
            throw new StoreException("پایگاه داده مشغول است. چند لحظه دیگر دوباره ذخیره کنید.");
        var date = report.ReportDate;
        // The old program knows nothing of that lock. This keeps it from changing the day's lines between the comparison below and the writing.
        await Exec($"DECLARE @n int; {string.Concat(new[] { "Tbl_Narrative", "Tbl_ManPower", "Tbl_Machinary", "Tbl_WeatherDaily" }.Select(t => $"SELECT @n = COUNT(*) FROM dbo.{t} WITH (UPDLOCK) WHERE ReportDate = @date; "))}", ("date", date));
        var old = await Load(db, tran, date);
        if (old.Version != report.Version) throw new ConflictException();
        if (_contractor != null)
        {
            if (report.Comments is not { Client: "", Contractor: "", Hse: "" }) throw new StoreException("یادداشت‌های گزارش را فقط دفتر می‌نویسد.");
            report = Rules.Copy(report);
            report.Narratives.ForEach(n => n.SubContractor = _contractor);
            report.ManPower.ForEach(m => m.SubContractor = _contractor);
            report.Machinery.ForEach(m => m.SubContractor = _contractor);
            // Shared by everyone on the day: the first report sets them, later only the office does.
            if (old.ReportNo != "") (report.ReportNo, report.Weather) = (old.ReportNo, old.Weather);
        }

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
        ], m => m.SubContractor);
        await Lines("Tbl_Machinary", old.Machinery, report.Machinery, m => m.Id, m =>
            [("MachinID", m.MachinId), ("DayQty", m.DayQty), ("NightQty", m.NightQty), ("IdleQty", m.IdleQty), ("RepairQty", m.RepairQty)], m => m.SubContractor);

        var w = report.Weather;
        (string, object?)[] weather = [("no", report.ReportNo), ("date", date), ("status", w.SiteStatus), ("shift", w.WorkShift), ("min", w.TempMin?.ToString(CultureInfo.InvariantCulture)), ("max", w.TempMax?.ToString(CultureInfo.InvariantCulture))];
        if (await Exec("UPDATE dbo.Tbl_WeatherDaily SET ReportNo = @no, SiteStatus = @status, WorkShift = @shift, TempMin = @min, TempMax = @max WHERE ReportDate = @date", weather) == 0)
            await Exec("INSERT dbo.Tbl_WeatherDaily (ReportNo, ReportDate, SiteStatus, WorkShift, TempMin, TempMax) VALUES (@no, @date, @status, @shift, @min, @max)", weather);

        var c = report.Comments;
        (string, object?)[] notes = [("old", old.ReportNo == "" ? report.ReportNo : old.ReportNo), ("no", report.ReportNo), ("client", c.Client), ("contractor", c.Contractor), ("hse", c.Hse)];
        if (_contractor == null && await Exec("UPDATE dbo.App_Comments SET ReportNo = @no, Client = @client, Contractor = @contractor, Hse = @hse WHERE ReportNo = @old", notes) == 0 && c.Client + c.Contractor + c.Hse != "")
            await Exec("INSERT dbo.App_Comments (ReportNo, Client, Contractor, Hse) VALUES (@no, @client, @contractor, @hse)", notes);

        var saved = await Load(db, tran, date);
        await tran.CommitAsync();
        return saved;

        // Touches only the lines that changed, since the old program may still show the others. side gives the owner for tables that have no column for it.
        async Task Lines<T>(string table, List<T> before, List<T> after, Func<T, int> id, Func<T, (string Name, object? Value)[]> values, Func<T, string>? side = null)
        {
            var stored = before.ToDictionary(id);
            var kept = after.Where(l => id(l) != 0).Select(id).ToHashSet();
            if (kept.Count != after.Count(l => id(l) != 0) || !kept.IsSubsetOf(stored.Keys)) throw new ConflictException();
            foreach (var gone in stored.Keys.Except(kept)) await Exec($"DELETE dbo.{table} WHERE ID = @ID; DELETE dbo.App_Owner WHERE TableName = '{table}' AND RowId = @ID", ("ID", gone));
            foreach (var line in after)
            {
                var (row, rowId) = (values(line), id(line));
                if (rowId == 0)
                    rowId = (int)(await Command(db, tran, $"INSERT dbo.{table} (ReportDate, {string.Join(", ", row.Select(v => v.Name))}) VALUES (@ReportDate, {string.Join(", ", row.Select(v => "@" + v.Name))}); SELECT CAST(SCOPE_IDENTITY() AS int)",
                        [("ReportDate", date), .. row]).ExecuteScalarAsync())!;
                else if (JsonSerializer.Serialize(line) == JsonSerializer.Serialize(stored[rowId])) continue;
                else await Exec($"UPDATE dbo.{table} SET {string.Join(", ", row.Select(v => $"{v.Name} = @{v.Name}"))} WHERE ID = @ID", [("ID", rowId), .. row]);
                if (side != null) await SetOwner(db, tran, table, rowId, side(line));
            }
        }
    });

    /// <summary>The sentence the old program's printouts show for an activity.</summary>
    public static string FinalText(Narrative n) =>
        string.Join(" ", new[] { n.Caption, n.Activity, n.Description, n.Eleman, n.Axis, n.Tag, n.Qty == 0 ? "" : FormattableString.Invariant($"( {n.Qty:0.##} {n.Uom} )") }.Select(p => p.Trim()).Where(p => p != ""));

    // ---- registers ----

    /// <summary>Contractors get only the registers that can hold rows of theirs.</summary>
    Register Allowed(string table) => Registers.Find(table) is var r && (_contractor == null || r.Open) ? r : throw new StoreException("شما به این بخش دسترسی ندارید.");

    public Task<RowPage> GetRows(string table, string search, int skip, string sort = "") => Run(async () =>
    {
        var register = Allowed(table);
        await Need(register.Module, 1);
        static string Column(Col c) => c.Side ? "o.[Contractor]" : $"t.[{c.Name}]";
        // The data uses Persian letters and Latin digits; keyboards differ.
        var term = Shamsi.Latin(search).Replace('ي', 'ی').Replace('ك', 'ک');
        var where = term == "" ? "1 = 1" : string.Join(" OR ", register.Columns.Where(c => c.Kind == Kind.Text || c.Ref != null).Select(c => c.Ref == null
            ? $"{Column(c)} LIKE @like ESCAPE '\\'"
            : Registers.Find(c.Ref) is var to ? $"t.[{c.Name}] IN (SELECT t.[{to.Id}] FROM dbo.{to.Name} t WHERE {to.Label} LIKE @like ESCAPE '\\')" : ""));
        (string, object?)[] values = [("like", "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%"), ("skip", Math.Max(skip, 0)), ("take", Registers.PageSize), ("contractor", _contractor)];
        if (_contractor != null) where = $"({where}) AND {Mine(register)}";
        var from = $"FROM {register.Source ?? "dbo." + register.Name} t {(register.Owner == null ? "" : OwnerJoin(register.Name, register.Id))}";
        var id = $"t.[{register.Id}]";

        var by = register.SortColumn(sort);
        // A column that points at a table is sorted by what the screen shows, not by the id.
        var named = by?.Ref == null ? "" : Registers.Find(by.Ref) is var list ? $"LEFT JOIN (SELECT t.[{list.Id}] SortId, {list.Label} SortText FROM dbo.{list.Name} t) named ON named.SortId = t.[{by.Name}]" : "";
        var order = by == null ? "" : $"{(by.Ref == null ? Column(by) : "named.SortText")} {(sort[0] == '-' ? "DESC" : "ASC")}, ";

        await using var db = await Open();
        await using var r = await Command(db, null, $"""
            SELECT COUNT(*) {from} WHERE {where};
            SELECT {id}, {Version(register)}, {(register.Owner == null ? $"CAST({id} AS varchar(32))" : $"ISNULL(o.RowKey, CAST({id} AS varchar(32)))")}, {string.Join(", ", register.Columns.Select(Column))} {from} {named} WHERE {where}
            ORDER BY {order}{id} DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;
            """, values).ExecuteReaderAsync();
        var total = (await List(r, x => x.GetInt32(0)))[0];
        await r.NextResultAsync();
        return new RowPage(await List(r, x => new Row
        {
            Id = x.GetInt32(0), Version = Convert.ToHexString((byte[])x[1]), Key = x.GetString(2),
            Values = register.Columns.Select((_, i) => x.GetValue(i + 3) switch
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
        if (_contractor != null && register.Owner == null && !Registers.Shared.Contains(table)) register = Allowed(table);
        if (!Access.MayPick(await Rights(), table)) throw new StoreException("شما به این بخش دسترسی ندارید.");
        if (register.Label == null) return [];
        var where = _contractor == null || register.Owner == null && table != Registers.Contractors ? "1 = 1" : table == Registers.Contractors ? Same("t.ConName") : Mine(register);
        await using var db = await Open();
        await using var r = await Command(db, null, $"SELECT t.[{register.Id}], {register.Label} FROM dbo.{register.Name} t WHERE {where} ORDER BY 2, 1", ("contractor", _contractor)).ExecuteReaderAsync();
        return await List(r, x => new Choice(x.GetInt32(0), Text(x, 1).Trim()));
    });

    public Task SaveRows(string table, List<RowChange> changes) => Run(async () =>
    {
        var register = Allowed(table);
        await Need(register.Module, 2);
        var pointing = Registers.All.SelectMany(r => r.Columns.Where(c => c.Ref == table).Select(c => $"EXISTS (SELECT 1 FROM dbo.{r.Name} WHERE [{c.Name}] = @id)")).ToList();
        await using var db = await Open();
        await using var tran = (SqlTransaction)await db.BeginTransactionAsync();
        var limited = _contractor == null ? "" : $" AND {Mine(register)}";
        int? ownId = null;
        if (_contractor != null && register.Columns[register.OwnerIndex].Ref == Registers.Contractors)
            ownId = await Command(db, tran, $"SELECT MIN(ConID) FROM dbo.Tbl_Contractor WHERE {Same("ConName")}", ("contractor", _contractor)).ExecuteScalarAsync() as int?
                ?? throw new StoreException("نام شما در فهرست پیمانکاران نیست. با دفتر تماس بگیرید.");
        foreach (var change in changes)
        {
            if (change.Key != "" && !Guid.TryParseExact(change.Key, "N", out _)) throw new StoreException("شناسه ردیف درست نیست.");
            var parsed = change.Values == null ? [] : register.Columns.Zip(change.Values, (col, text) =>
                (Col: col, Value: Registers.TryParse(col, text.Trim(), out var value) ? value : throw new StoreException($"مقدار «{text}» برای «{col.Title}» پذیرفته نیست."))).ToArray();
            if (_contractor != null && change.Values != null)
            {
                ref var owner = ref parsed[register.OwnerIndex];
                if (owner.Col.Ref == null || ownId != null) owner.Value = ownId ?? (object)_contractor;
            }
            if (_contractor != null)
                foreach (var (col, value) in parsed.Where(p => p.Value != null && p.Col.Ref != null && Registers.Find(p.Col.Ref).Owner != null))
                    // What the office already put in the row may stay, also when it points at a row of somebody else.
                    if (await Command(db, tran, $"""
                        SELECT 1 WHERE EXISTS (SELECT 1 FROM dbo.{col.Ref} t WHERE t.[{Registers.Find(col.Ref!).Id}] = @value AND {Mine(Registers.Find(col.Ref!))})
                            OR EXISTS (SELECT 1 FROM dbo.{register.Name} t WHERE t.[{register.Id}] = @id AND t.[{col.Name}] = @value{limited})
                        """, ("value", value), ("id", change.Id), ("contractor", _contractor)).ExecuteScalarAsync() == null)
                        throw new StoreException($"«{col.Title}» از ردیف‌های شما نیست.");
            var values = parsed.Where(p => !p.Col.Side).Select(p => (p.Col.Name, p.Value)).ToArray();
            (string, object?)[] all = [("id", change.Id), ("version", Convert.FromHexString(change.Version)), ("contractor", _contractor), .. values.Select((v, i) => ($"p{i}", v.Value))];
            if (change.Values == null && pointing.Count > 0 && await Command(db, tran, $"SELECT 1 WHERE {string.Join(" OR ", pointing)}", ("id", change.Id)).ExecuteScalarAsync() != null)
                throw new StoreException("این ردیف در بخش دیگری استفاده شده است و حذف نمی‌شود.");
            // The name is what ties rows and logins to a contractor.
            if (table == Registers.Contractors && change.Id != 0 && await Command(db, tran, """
                SELECT 1 FROM dbo.Tbl_Contractor t JOIN dbo.App_UserContractor u ON u.Contractor = LTRIM(RTRIM(t.ConName)) COLLATE DATABASE_DEFAULT WHERE t.ConID = @id AND (@name IS NULL OR @name <> t.ConName)
                """, ("id", change.Id), ("name", change.Values?[0].Trim())).ExecuteScalarAsync() != null)
                throw new StoreException("این پیمانکار نام کاربری دارد و نام آن عوض یا حذف نمی‌شود. اول کاربر را به پیمانکار دیگری وصل کنید.");
            var sql = change switch
            {
                { Values: null } => $"DELETE t FROM dbo.{register.Name} t WHERE t.[{register.Id}] = @id AND {Version(register)} = @version{limited}; IF @@ROWCOUNT = 1 BEGIN DELETE dbo.App_Owner WHERE TableName = '{register.Name}' AND RowId = @id; SELECT @id END",
                { Id: 0 } => $"INSERT dbo.{register.Name} ({string.Join(", ", values.Select(v => $"[{v.Name}]"))}) VALUES ({string.Join(", ", values.Select((_, i) => $"@p{i}"))}); SELECT CAST(SCOPE_IDENTITY() AS int)",
                _ => $"UPDATE t SET {string.Join(", ", values.Select((v, i) => $"[{v.Name}] = @p{i}"))} FROM dbo.{register.Name} t WHERE t.[{register.Id}] = @id AND {Version(register)} = @version{limited}; IF @@ROWCOUNT = 1 SELECT @id",
            };
            if (await Command(db, tran, sql, all).ExecuteScalarAsync() is not int id) throw new ConflictException();
            if (change.Values != null && register.Owner != null)
                await SetOwner(db, tran, register.Name, id, parsed.FirstOrDefault(p => p.Col.Side).Value as string ?? "", change.Id == 0 ? change.Key : "");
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
        // Two people brought in the same row at the same time.
        catch (SqlException e) when (e.Number is 2601 or 2627) { throw new ConflictException(); }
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
