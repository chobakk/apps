using ContractorApp.Core;
using Microsoft.Data.SqlClient;

/// <summary>Needs a throwaway SQL Server: CONTRACTOR_TEST_SQL holds an administrator's connection string.</summary>
class SqlFactAttribute : FactAttribute
{
    public static readonly string? Server = Environment.GetEnvironmentVariable("CONTRACTOR_TEST_SQL");
    public SqlFactAttribute() => Skip = Server == null ? "CONTRACTOR_TEST_SQL is not set." : null;
}

/// <summary>Each test gets its own small old database with made-up content, and everything it made is removed.</summary>
public abstract class OldDatabase : IAsyncLifetime
{
    protected const int NewId = 10_000_000;
    protected readonly string _old = "imp_old_" + Guid.NewGuid().ToString("N")[..8], _new = "imp_new_" + Guid.NewGuid().ToString("N")[..8];
    protected readonly string _user = "u" + Guid.NewGuid().ToString("N")[..8], _off = "x" + Guid.NewGuid().ToString("N")[..8], _taken = "t" + Guid.NewGuid().ToString("N")[..8];
    readonly List<string> _files = [];

    protected static string To(string db, string? user = null, string password = "")
    {
        var b = new SqlConnectionStringBuilder(SqlFactAttribute.Server) { InitialCatalog = db, Pooling = false };
        if (user != null) (b.IntegratedSecurity, b.UserID, b.Password) = (false, user, password);
        return b.ConnectionString;
    }

    protected static async Task<object?> Sql(string db, string sql, string? user = null, string password = "")
    {
        await using var c = new SqlConnection(To(db, user, password));
        await c.OpenAsync();
        await using var command = new SqlCommand(sql, c);
        return await command.ExecuteScalarAsync();
    }

    protected async Task<string> Backup(string? db = null)
    {
        var folder = (string)(await Sql("master", "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(260))"))!;
        _files.Add($"{folder.TrimEnd('/', '\\')}/{_old}_{_files.Count}.bak");
        await Sql("master", $"BACKUP DATABASE {db ?? _old} TO DISK = '{_files[^1]}'");
        return _files[^1];
    }

    protected async Task<ImportResult> Import(string? file = null)
    {
        await using var old = new OldSystem(To(_new));
        var preview = await old.Preview(file ?? await Backup());
        var result = await old.Apply();
        Assert.Equal(Counts(preview), Counts(result));
        Assert.Equal(0, await Sql("master", $"SELECT COUNT(*) FROM sys.databases WHERE name LIKE '{_new}[_]import%'"));
        return result;
    }

    protected static List<(string, int, int, int, int)> Counts(ImportResult r) =>
        r.Tables.Select(t => (t.Title, t.Added, t.Updated, t.Deleted, t.ConflictIds.Count)).Where(t => t != (t.Title, 0, 0, 0, 0)).ToList();

    public async Task InitializeAsync()
    {
        if (SqlFactAttribute.Server == null) return;
        await Sql("master", $"CREATE DATABASE {_old} COLLATE Persian_100_CI_AI");
        foreach (var r in Registers.All.Where(r => !r.ReadOnly))
            await Sql(_old, $"CREATE TABLE {r.Name} ({r.Id} int IDENTITY PRIMARY KEY, {string.Join(", ", r.Columns.Where(c => !c.Side).Select(c => $"{c.Name} {c.Kind switch
            {
                Kind.Int => "int", Kind.Decimal => "decimal(9,2)", Kind.Date => "date", Kind.Bool => "bit", _ => $"nvarchar({c.Size})",
            }}"))}{(r.RowVersion ? ", RV rowversion" : "")})");
        await Sql(_old, $"""
            CREATE TABLE Tbl_Narrative (ID int IDENTITY PRIMARY KEY, ReportNo nvarchar(20), ReportDate date, Caption nvarchar(50), Unit nvarchar(50), Activity nvarchar(50), Description nvarchar(500), Tag nvarchar(50), Eleman nvarchar(50),
                Axis nvarchar(50), Uom nvarchar(50), Qty decimal(9,2), FinalText nvarchar(2000), UserData nvarchar(50), SubContractor nvarchar(50), RV rowversion);
            CREATE TABLE Tbl_ManPower (ID int IDENTITY PRIMARY KEY, ReportDate date, JobID int, LocalDay int, LocalNight int, LocalRest int, NonLocalDay int, NonLocalNight int, NonLocalRest int);
            CREATE TABLE Tbl_Machinary (ID int IDENTITY PRIMARY KEY, ReportDate date, MachinID int, DayQty int, NightQty int, IdleQty int, RepairQty int, RV rowversion);
            CREATE TABLE Tbl_WeatherDaily (ID int IDENTITY PRIMARY KEY, ReportNo nvarchar(20), ReportDate date, SiteStatus nvarchar(20), WorkShift nvarchar(20), TempMin nvarchar(5), TempMax nvarchar(5), RV rowversion);
            CREATE TABLE Tbl_CommentPlanning (ID int IDENTITY PRIMARY KEY, ReportNo nvarchar(20), ConcernsFirst nvarchar(500), ConcernsSecond nvarchar(500), CommentHSE nvarchar(500));
            CREATE TABLE Tbl_Users (UserID nvarchar(10) NOT NULL, UserName nvarchar(50) NOT NULL, Pass nvarchar(50), Department nvarchar(50), Active bit, RV rowversion, PRIMARY KEY (UserID, UserName));
            INSERT Tbl_Narrative (ReportNo, ReportDate, Activity, Qty) VALUES ('R1', '2026-01-01', N'الف', 1), ('R1', '2026-01-01', N'ب', 2), ('R1', '2026-01-01', N'پ', 3), ('R1', '2026-01-01', NULL, NULL);
            INSERT Tbl_CommentPlanning (ReportNo, ConcernsFirst, ConcernsSecond, CommentHSE) VALUES ('R1', 'one', 'two', 'three');
            INSERT Tbl_Unit (UnitName) VALUES ('U1');
            INSERT Tbl_Users (UserID, UserName, Pass, Active) VALUES ('{_user}', N'نمونه ۱', 'a''b]1', 1), ('{_off}', N'نمونه ۲', 'secret2', NULL), ('{_taken}', N'نمونه ۳', 'secret3', 1);
            CREATE LOGIN {_taken} WITH PASSWORD = 'Another-login-1';
            CREATE USER {_taken};
            ALTER ROLE db_owner ADD MEMBER {_taken};
            """);
        await Sql(_old, "CREATE SCHEMA extra AUTHORIZATION " + _taken);
    }

    public async Task DisposeAsync()
    {
        if (SqlFactAttribute.Server == null) return;
        foreach (var db in new[] { _new, _old }) await Sql("master", $"IF DB_ID('{db}') IS NOT NULL BEGIN ALTER DATABASE {db} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {db} END");
        foreach (var login in new[] { _user, _off, _taken }) await Sql("master", $"IF SUSER_ID('{login}') IS NOT NULL DROP LOGIN {login}");
        foreach (var file in _files) await Sql("master", $"EXEC sys.xp_delete_files '{file}'");
    }

}

public class OldSystemTests : OldDatabase
{
    [SqlFact]
    public async Task First_import_makes_a_prepared_database()
    {
        var result = await Import();
        Assert.True(result.Creates);
        Assert.Equal([("شرح فعالیت‌ها", 4, 0, 0, 0), ("واحدها", 1, 0, 0, 0), ("یادداشت‌های گزارش", 1, 0, 0, 0)], Counts(result).Order());
        Assert.Contains(_taken, Assert.Single(result.Notes));

        Assert.Equal(6, await Sql(_new, "SELECT COUNT(*) FROM App_ImportRow"));
        Assert.Equal(1, await Sql(_new, "SELECT COUNT(*) FROM App_ImportLog"));
        await Sql(_new, "INSERT Tbl_Narrative (Activity) VALUES ('x'); INSERT Tbl_ManPower (JobID) VALUES (1)");
        Assert.Equal(2, await Sql(_new, $"SELECT (SELECT COUNT(*) FROM Tbl_Narrative WHERE ID >= {NewId}) + (SELECT COUNT(*) FROM Tbl_ManPower WHERE ID >= {NewId})"));
        Assert.Equal("one,two,three", await Sql(_new, "SELECT Client + ',' + Contractor + ',' + Hse FROM App_Comments"));

        // No password is left, and the old shared user did not come along.
        Assert.Equal(3, await Sql(_new, "SELECT COUNT(*) FROM Tbl_Users WHERE Pass IS NULL"));
        Assert.Equal(3, await Sql(_new, "SELECT COUNT(*) FROM Tbl_Users"));
        Assert.IsType<DBNull>(await Sql(_new, $"SELECT USER_ID('{_taken}')"));
        await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", _taken, "Another-login-1"));
        await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", _off, "secret2"));
    }

    [SqlFact]
    public async Task Logins_have_only_the_rights_of_their_role()
    {
        await Import();
        const string password = "a'b]1";
        await Sql(_new, "INSERT Tbl_Contractor (ConName) VALUES ('c'); INSERT App_Comments (ReportNo, Client) VALUES ('R2', 'x')", _user, password);
        foreach (var forbidden in new[] { "SELECT * FROM Tbl_Users", "SELECT * FROM App_ImportLog", "SELECT * FROM App_ImportRow", "CREATE TABLE x (i int)" })
            await Assert.ThrowsAsync<SqlException>(() => Sql(_new, forbidden, _user, password));

        await using var old = new OldSystem(To(_new));
        await Assert.ThrowsAsync<StoreException>(() => old.SaveUser(_user, "new'password", "C"));
        await old.SaveUser(_user, "new'password", " c ");
        Assert.Equal("c", await SqlStore.ContractorOf(To(_new), _user));
        await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", _user, password));
        // A contractor's login proves who it is and can read nothing itself.
        Assert.False(await SqlStore.Login(To(_new, _user, "new'password")));
        var tables = (string)(await Sql(_new, "SELECT STRING_AGG(name, ',') FROM sys.objects WHERE type IN ('U', 'V') AND schema_id = 1"))!;
        foreach (var table in tables.Split(',')) await Assert.ThrowsAsync<SqlException>(() => Sql(_new, $"SELECT * FROM {table}", _user, "new'password"));
        await old.SaveUser(_user, "new'password", null);
        Assert.True(await SqlStore.Login(To(_new, _user, "new'password")));
        Assert.Equal("", await SqlStore.ContractorOf(To(_new), _user));

        await Assert.ThrowsAsync<StoreException>(() => old.SaveUser(_taken, "password-1", null));
        await Sql("master", "SELECT 1", _taken, "Another-login-1");
        foreach (var (id, pass) in new[] { ("", "password-1"), (new string('x', 21), "password-1"), ("someone", "short") })
            await Assert.ThrowsAsync<StoreException>(() => old.SaveUser(id, pass, null));

        await Sql("master", $"DROP LOGIN {_off}");
        await old.SaveUser(_off, "password-1", null);
        await Sql(_new, "SELECT * FROM Tbl_Contractor", _off, "password-1");
    }

    [SqlFact]
    public async Task Database_of_an_earlier_version_is_brought_up_to_date()
    {
        await Import();
        await Sql(_new, "DROP TABLE App_Owner; DROP TABLE App_UserContractor; DROP TABLE App_AccessChange; GRANT SELECT, INSERT, UPDATE, DELETE ON Tbl_Narrative TO app_contractor; INSERT Tbl_Contractor (ConName) VALUES ('c')");
        await using var old = new OldSystem(To(_new));
        for (var i = 0; i < 2; i++) await old.SaveUser(_user, "password-1", "c");
        await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT * FROM Tbl_Narrative", _user, "password-1"));
        Assert.Equal(1, await Sql(_new, "SELECT COUNT(*) FROM App_UserContractor"));
        await Import();
    }

    [SqlFact]
    public async Task Live_old_database_is_shared_without_changing_what_it_has()
    {
        // Everything but this app's own objects, with the rows, their versions and who may do what.
        async Task<object?> State() => await Sql(_old, """
            SELECT CONCAT((SELECT o.name, o.type, o.modify_date, c.name col, c.system_type_id, c.max_length FROM sys.objects o LEFT JOIN sys.columns c ON c.object_id = o.object_id
                WHERE o.is_ms_shipped = 0 AND o.name NOT LIKE 'App[_]%' AND ISNULL(OBJECT_NAME(o.parent_object_id), '') NOT LIKE 'App[_]%' ORDER BY o.object_id, c.column_id FOR JSON PATH),
                (SELECT * FROM Tbl_Narrative ORDER BY ID FOR JSON PATH), (SELECT * FROM Tbl_Users ORDER BY UserID FOR JSON PATH), (SELECT * FROM Tbl_CommentPlanning ORDER BY ID FOR JSON PATH),
                IS_ROLEMEMBER('db_owner', (SELECT name FROM sys.database_principals WHERE name LIKE 't%' AND type = 'S')))
            """);
        Assert.Contains("آماده", (await Assert.ThrowsAsync<StoreException>(() => SqlStore.CheckOffice(To(_old)))).Message);
        await using var old = new OldSystem(To(_old));
        await Assert.ThrowsAsync<StoreException>(() => old.SaveUser(_user, "password-1", null));
        var before = await State();
        Assert.Contains(_taken, Assert.Single(await old.UseInPlace()));
        Assert.Equal(before, await State());

        // The same name and password as in the old program, however short; not for someone inactive.
        await SqlStore.CheckOffice(To(_old, _user, "a'b]1"));
        await Assert.ThrowsAsync<StoreException>(() => SqlStore.CheckOffice(To(_old, _off, "secret2")));
        await Assert.ThrowsAsync<StoreException>(() => SqlStore.CheckOffice(To("master", _user, "a'b]1")));
        Assert.Contains(_old, await SqlStore.Databases(To(_old, _user, "a'b]1")));
        await Assert.ThrowsAsync<SqlException>(() => Sql(_old, "SELECT * FROM Tbl_Users", _user, "a'b]1"));

        // What one program writes, the other one has.
        var store = new SqlStore(To(_old, _user, "a'b]1"), _user, null);
        var day = await store.Get(new(2026, 1, 1));
        Assert.Equal((4, "one"), (day.Narratives.Count, day.Comments.Client));
        await Sql(_old, "UPDATE Tbl_Narrative SET Qty = 9 WHERE ID = 1", _taken, "Another-login-1");
        await Assert.ThrowsAsync<ConflictException>(() => store.Save(day));
        day = await store.Get(day.ReportDate);
        day.Narratives[0].Qty = 10;
        await store.Save(day);
        Assert.Equal(10m, await Sql(_old, "SELECT Qty FROM Tbl_Narrative WHERE ID = 1", _taken, "Another-login-1"));
        Assert.Equal("R3", await store.GetNumber(new(2026, 1, 3)));
        // The old program stores the name, this one the login; both show as the name.
        await Sql(_old, "UPDATE Tbl_Narrative SET UserData = N'همکار' WHERE ID = 2");
        Assert.Equal("نمونه ۱، همکار", Assert.Single(await store.GetDays(day.ReportDate, day.ReportDate)).People);

        // Again, with somebody new and a changed password in the old program: only the new person is added.
        await Sql(_old, $"INSERT Tbl_Contractor (ConName) VALUES ('c'); UPDATE Tbl_Users SET Pass = 'other-1' WHERE UserID = '{_user}'; DELETE Tbl_Users WHERE UserID = '{_off}'; DROP USER {_off}; DROP LOGIN {_off}; INSERT Tbl_Users (UserID, UserName, Pass, Active) VALUES ('{_off}', 'n', 'x', 1)");
        await old.UseInPlace();
        await SqlStore.CheckOffice(To(_old, _user, "a'b]1"));
        await SqlStore.CheckOffice(To(_old, _off, "x"));
        await old.SaveUser(_off, "password-1", "c");
        Assert.Contains("اینترنت", (await Assert.ThrowsAsync<StoreException>(() => SqlStore.CheckOffice(To(_old, _off, "password-1")))).Message);
        await Assert.ThrowsAsync<SqlException>(() => Sql(_old, "SELECT * FROM Tbl_Narrative", _off, "password-1"));

        // An older backup must never be merged into the live data.
        await Assert.ThrowsAsync<StoreException>(async () => await old.Preview(await Backup()));
        await using var other = new OldSystem(To(_new));
        await Assert.ThrowsAsync<StoreException>(async () => await other.Preview(await Backup()));
    }

    [SqlFact]
    public async Task Unprepared_target_is_refused_and_untouched()
    {
        var file = await Backup();
        await Sql("master", $"CREATE DATABASE {_new}");
        await Sql(_new, "CREATE TABLE Mine (i int); INSERT Mine VALUES (7)");
        await using var old = new OldSystem(To(_new));
        await Assert.ThrowsAsync<StoreException>(() => old.Preview(file));
        await Assert.ThrowsAsync<StoreException>(() => old.SaveUser(_user, "password-1", null));
        Assert.Equal(1, await Sql(_new, "SELECT COUNT(*) FROM sys.tables"));
        Assert.Equal(7, await Sql(_new, "SELECT i FROM Mine"));
    }

    [SqlFact]
    public async Task Backup_with_code_that_starts_by_itself_is_refused()
    {
        foreach (var (make, drop) in new[]
                 {
                     ("CREATE TRIGGER evil ON DATABASE FOR DDL_DATABASE_LEVEL_EVENTS AS EXEC sp_addsrvrolemember 'x', 'sysadmin'", "DROP TRIGGER evil ON DATABASE"),
                     ("CREATE TRIGGER evil ON Tbl_Unit AFTER INSERT AS SELECT 1", "DROP TRIGGER evil"),
                     ("CREATE FUNCTION evil() RETURNS int AS BEGIN RETURN 1 END", ""),
                 })
        {
            await Sql(_old, make);
            if (drop == "") await Sql(_old, "ALTER TABLE Tbl_Unit ADD CONSTRAINT evil_default DEFAULT dbo.evil() FOR UnitDesc");
            Assert.Contains("evil", (await Assert.ThrowsAsync<StoreException>(() => Import())).Message);
            if (drop != "") await Sql(_old, drop);
        }
        Assert.IsType<DBNull>(await Sql("master", $"SELECT DB_ID('{_new}')"));
        Assert.Equal(0, await Sql("master", $"SELECT COUNT(*) FROM sys.databases WHERE name LIKE '{_new}[_]import%'"));
    }

    [SqlFact]
    public async Task Rights_of_everybody_do_not_come_along_and_users_can_be_listed_and_blocked()
    {
        await Sql(_old, "GRANT SELECT ON Tbl_Users TO public; GRANT SELECT ON SCHEMA::dbo TO public; GRANT ALTER TO public; GRANT CONNECT TO guest");
        await Import();
        await using var old = new OldSystem(To(_new));
        await Sql(_new, "INSERT Tbl_Contractor (ConName) VALUES ('c')");
        await old.SaveUser(_user + "c", "Karun-River-7", "c");
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT * FROM Tbl_Users", _user + "c", "Karun-River-7"));
            await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", _taken, "Another-login-1"));
            Assert.Equal([(_user, "نمونه ۱", true, true, ""), (_user + "c", "", false, true, "c"), (_off, "نمونه ۲", true, false, "")], (await old.GetUsers()).Select(p => (p.Id, p.Name, p.Office, p.Active, p.Contractor)));

            await Passwords.Change(To(_new, _user + "c", "Karun-River-7"), "Dez-River-88");
            await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", _user + "c", "Karun-River-7"));
            await Assert.ThrowsAsync<StoreException>(() => Passwords.Change(To(_new, _user + "c", "wrong-old-1"), "Dez-River-99"));
            await old.SetActive(_user + "c", false);
            await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", _user + "c", "Dez-River-88"));
            await old.SetActive(_user + "c", true);
            await Sql(_new, "SELECT 1", _user + "c", "Dez-River-88");
            await Assert.ThrowsAsync<StoreException>(() => old.SetActive(_taken, false));
        }
        finally { await Sql("master", $"DROP LOGIN {_user}c"); }
    }

    [SqlFact]
    public async Task Target_that_appears_after_the_preview_is_untouched()
    {
        await using var old = new OldSystem(To(_new));
        await old.Preview(await Backup());
        await Sql("master", $"CREATE DATABASE {_new}");
        await Assert.ThrowsAsync<StoreException>(old.Apply);
        Assert.Equal(0, await Sql(_new, "SELECT COUNT(*) FROM sys.tables"));
        Assert.Equal(0, await Sql("master", $"SELECT COUNT(*) FROM sys.databases WHERE name LIKE '{_new}[_]import%'"));
    }

    [SqlFact]
    public async Task Later_import_merges_and_repeating_it_changes_nothing()
    {
        await Sql(_old, "INSERT Tbl_Unit (UnitName) VALUES ('U2'), ('U3'), ('U4'), ('U5'), ('U6'), ('U7'), ('U8')");
        await Import();
        // Old: 1 changed, 2 changed on both sides, 3 changed the same way, 4 deleted, 5 deleted but edited in new, 6 deleted on both, 7 only edited in new, 8 changed but deleted in new.
        await Sql(_old, $"""
            UPDATE Tbl_Unit SET UnitName = 'old' WHERE ID IN (1, 2, 8); UPDATE Tbl_Unit SET UnitName = 'same' WHERE ID = 3; DELETE Tbl_Unit WHERE ID IN (4, 5, 6);
            INSERT Tbl_Unit (UnitName) VALUES ('U9');
            INSERT Tbl_Users (UserID, UserName, Pass, Active) VALUES ('{_taken}2', N'نمونه ۴', 'secret4', 1);
            """);
        await Sql(_new, "UPDATE Tbl_Unit SET UnitName = 'new' WHERE ID IN (2, 5, 7); UPDATE Tbl_Unit SET UnitName = 'same' WHERE ID = 3; DELETE Tbl_Unit WHERE ID IN (6, 8); INSERT Tbl_Unit (UnitName) VALUES ('mine')");
        try
        {
            var result = await Import();
            Assert.False(result.Creates);
            Assert.Equal([("واحدها", 1, 1, 1, 3)], Counts(result));
            const string content = "SELECT STRING_AGG(CONCAT(ID, UnitName), ' ') WITHIN GROUP (ORDER BY ID) FROM Tbl_Unit";
            Assert.Equal($"1old 2new 3same 5new 7new 9U9 {NewId + 1}mine", await Sql(_new, content));
            await Sql(_new, "SELECT * FROM Tbl_Unit", _taken + "2", "secret4");
            Assert.Equal(0, await Sql(_new, "SELECT COUNT(*) FROM Tbl_Users WHERE Pass IS NOT NULL"));

            Assert.Equal([("واحدها", 0, 0, 0, 3)], Counts(await Import()));
            Assert.Equal($"1old 2new 3same 5new 7new 9U9 {NewId + 1}mine", await Sql(_new, content));
        }
        finally { await Sql("master", $"IF SUSER_ID('{_taken}2') IS NOT NULL DROP LOGIN {_taken}2"); }
    }

    [SqlFact]
    public async Task Day_typed_in_both_systems_is_not_doubled()
    {
        await Import();
        await Sql(_new, "INSERT Tbl_ManPower (ReportDate, JobID, LocalDay) VALUES ('2026-02-01', 1, 5)");
        await Sql(_old, "INSERT Tbl_ManPower (ReportDate, JobID, LocalDay) VALUES ('2026-02-01', 1, 5), ('2026-02-02', 1, 6)");
        Assert.Equal([("نیروی انسانی", 1, 0, 0, 1)], Counts(await Import()));
        Assert.Equal(1, await Sql(_new, "SELECT COUNT(*) FROM Tbl_ManPower WHERE ReportDate = '2026-02-01'"));
    }

    [SqlFact]
    public async Task Wrong_backups_are_refused()
    {
        var older = await Backup();
        await Task.Delay(1100); // Backup dates are whole seconds.
        await Import();
        Assert.Contains("قدیمی‌تر", (await Assert.ThrowsAsync<StoreException>(() => Import(older))).Message);
        Assert.Contains("پشتیبانِ سامانه جدید", (await Assert.ThrowsAsync<StoreException>(async () => await Import(await Backup(_new)))).Message);
        Assert.Contains("کپی کنید", (await Assert.ThrowsAsync<StoreException>(() => Import("/nowhere/x.bak"))).Message);

        await Sql(_old, "ALTER TABLE Tbl_Unit DROP COLUMN UnitDesc");
        Assert.Contains("Tbl_Unit.UnitDesc", (await Assert.ThrowsAsync<StoreException>(() => Import())).Message);
        Assert.Equal(1, await Sql(_new, "SELECT COUNT(*) FROM App_ImportLog"));
        Assert.Equal(0, await Sql("master", $"SELECT COUNT(*) FROM sys.databases WHERE name LIKE '{_new}[_]import%'"));
    }
}
