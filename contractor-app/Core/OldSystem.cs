using System.Data;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace ContractorApp.Core;

public record TableCount(string Title, int Added, int Updated, int Deleted, List<int> ConflictIds);

/// <summary>What an import will do, or has done. Notes are messages for the administrator, such as logins that were not made.</summary>
public record ImportResult(bool Creates, DateTime BackupDate, List<TableCount> Tables, List<string> Notes);

public record Person(string Id, string Name, bool Office, bool Active, string Contractor)
{
    /// <summary>Null for the many who may do everything.</summary>
    public Grant? Grant { get; init; }
    public DateTime? LastSignIn { get; init; }
}

/// <summary>
/// Brings the new database, named in the connection string, up to date from a backup of the old one. For SQL Server administrators only.
/// Or, with UseInPlace, lets the app work on the live old database itself, next to the old program.
/// The backup is restored once, beside the target, by Preview; Apply uses that copy and drops it. Dispose drops a copy that was never applied.
/// adminHash is the first password of the administrator, as SQL Server stores it; without one no administrator is made.
/// </summary>
public partial class OldSystem(string connectionString, string? adminHash = null) : IAsyncDisposable
{
    // Rows made in the new app get ids from here on, so they never collide with ids of the old system.
    const int FirstNewId = 10_000_000;
    const string Office = "app_office", Contractor = "app_contractor";

    static readonly Dictionary<string, string> Daily = new()
    {
        ["Tbl_Narrative"] = "شرح فعالیت‌ها", ["Tbl_ManPower"] = "نیروی انسانی", ["Tbl_Machinary"] = "کارکرد ماشین‌آلات", ["Tbl_WeatherDaily"] = "وضعیت هوا",
    };
    static readonly string[] Lookups = ["Tbl_JobTitle", "Tbl_Machin", "Tbl_Unit", "Tbl_UOM"];
    static readonly string[] Editable = [.. Registers.All.Where(r => !r.ReadOnly).SelectMany(r => r.Columns.Select(c => c.Ref).OfType<string>().Prepend(r.Name)).Distinct()];
    // Persian stays readable in the log table.
    static readonly JsonSerializerOptions LogJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly string _target = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
    string? _temp;
    string _file = "";
    ImportResult _preview = null!;

    record Table(string Name, string Id, List<string> Columns);
    record User(string Id, string Name, string? Password, string? Department, bool? Active);

    public Task<ImportResult> Preview(string backupPath) => Run(async c =>
    {
        if (await Drop() is { } left) throw new StoreException(left);
        var creates = !await TargetExists(c);
        if (!creates && await Scalar(c, "SELECT OBJECT_ID(QUOTENAME(@db) + N'.dbo.App_ImportLog', N'U')", ("@db", _target)) == null)
            throw new StoreException($"«{_target}» پایگاه داده زنده سامانه قبلی است و خودش به‌روز است. برای انتقال از پشتیبان نام دیگری بگذارید.");
        var date = await Restore(c, backupPath);
        await c.ChangeDatabaseAsync(_temp!);
        await RefuseCode(c);
        if (await Scalar(c, "SELECT COALESCE(OBJECT_ID(N'dbo.App_ImportLog'), OBJECT_ID(N'dbo.App_Owner'))") != null)
            throw new StoreException("این فایل پشتیبانِ سامانه جدید است، نه سامانه قبلی.");
        await RequireTables(c, "این فایل پشتیبانِ سامانه قبلی نیست.");

        var counts = new List<TableCount>();
        if (creates)
            foreach (var t in await Tables(c, _temp!))
                counts.Add(new(Title(t.Name), (int)(await Scalar(c, $"SELECT COUNT(*) FROM dbo.{Name(t.Name)}"))!, 0, 0, []));
        else
        {
            await c.ChangeDatabaseAsync(_target);
            await RefuseOlder(c, date);
            counts = await Compare(c, await SharedTables(c));
        }
        var leftovers = await Query(c, "SELECT name FROM sys.databases WHERE name LIKE REPLACE(REPLACE(@db, N'[', N'[[]'), N'_', N'[_]') + N'[_]import[_]%' AND name <> @temp", r => r.GetString(0), ("@db", _target), ("@temp", _temp));
        return _preview = new(creates, date, counts, leftovers.Select(name => $"پایگاه داده موقت «{name}» از یک انتقال نیمه‌کاره مانده است و رمزهای قدیمی را دارد. اگر انتقال دیگری در حال اجرا نیست، آن را دستی حذف کنید.").ToList());
    });

    static async Task RequireTables(SqlConnection c, string problem)
    {
        var missing = Daily.Keys.Concat(Lookups).Concat(Editable).Append("Tbl_CommentPlanning").Append("Tbl_Users").Distinct()
            .Except(await Query(c, "SELECT name FROM sys.tables WHERE schema_id = 1", r => r.GetString(0)), StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count > 0) throw new StoreException($"{problem} جدول‌هایی که در آن نیست: {string.Join("، ", missing)}");
    }

    /// <summary>
    /// Prepares the live old database, so that this app and the old program share it. Only adds: this app's own tables, view and roles, and a login for each person in Tbl_Users.
    /// Nothing the old program has is changed. Running it again adds the people who are new in Tbl_Users. Returns messages for the administrator.
    /// </summary>
    public async Task<List<string>> UseInPlace()
    {
        try
        {
            await using var c = await Open();
            if (await Scalar(c, "SELECT DB_ID(@db)", ("@db", _target)) == null) throw new StoreException($"پایگاه داده «{_target}» روی این سرور نیست.");
            await c.ChangeDatabaseAsync(_target);
            if (await Scalar(c, "SELECT OBJECT_ID(N'dbo.App_ImportLog')") != null) throw new StoreException("این پایگاه داده را همین سامانه ساخته و آماده است.");
            await RequireTables(c, "این پایگاه داده سامانه قبلی نیست.");
            await RefuseCode(c);
            // An error leaves the transaction open, and closing the connection undoes it.
            await Exec(c, "BEGIN TRANSACTION");
            await AddOwnObjects(c);
            await Upgrade(c);
            var notes = new List<string>();
            foreach (var u in await Users(c, _target))
                if (string.IsNullOrEmpty(u.Password)) notes.Add($"کاربر «{u.Id}» در سامانه قبلی رمز ندارد، پس نام کاربری برایش ساخته نشد.");
                else await AddLogin(c, u, notes);
            await EnsureAdmin(c);
            await Exec(c, "COMMIT");
            return notes;
        }
        catch (SqlException e) { throw Failed(e); }
    }

    static Task<List<User>> Users(SqlConnection c, string db) => Query(c, $"SELECT UserID, UserName, Pass, Department, Active FROM {Name(db)}.dbo.Tbl_Users", r =>
        new User(r.GetString(0), r.GetString(1), r[2] as string, r[3] as string, r[4] as bool?));

    /// <summary>Everything here runs as a SQL Server administrator, so a backup that brings code which would start by itself is refused before anything is changed in it.</summary>
    static async Task RefuseCode(SqlConnection c)
    {
        var found = await Query(c, """
            SELECT name FROM sys.triggers
            UNION ALL SELECT name FROM sys.security_policies
            UNION ALL SELECT name FROM sys.assemblies WHERE is_user_defined = 1
            UNION ALL SELECT OBJECT_NAME(d.referenced_id) FROM sys.sql_expression_dependencies d JOIN sys.objects f ON f.object_id = d.referenced_id AND f.type IN ('FN', 'IF', 'TF', 'FS', 'FT')
                JOIN sys.objects o ON o.object_id = d.referencing_id AND o.type IN ('U', 'C', 'D')
            """, r => r.GetString(0));
        if (found.Count > 0) throw new StoreException($"این پشتیبان کدی دارد که خودبه‌خود با دسترسی مدیر اجرا می‌شود و برای ایمنی پذیرفته نشد: {string.Join("، ", found.Distinct())}");
    }

    public Task<ImportResult> Apply() => Run(async c =>
    {
        if (_temp == null) throw new InvalidOperationException("Preview first.");
        var result = _preview;
        var users = await Users(c, _temp);

        if (result.Creates)
        {
            await Prepare(c);
            await c.ChangeDatabaseAsync("master");
            // Fails when a database of that name has appeared meanwhile, so an existing one is never overwritten.
            await Exec(c, $"ALTER DATABASE {Name(_temp)} MODIFY NAME = {Name(_target)}");
            _temp = null;
        }
        else await TargetExists(c);

        await c.ChangeDatabaseAsync(_target);
        // An error leaves the transaction open, and closing the connection undoes it.
        await Exec(c, "BEGIN TRANSACTION");
        await Upgrade(c);
        await RefuseOlder(c, result.BackupDate);
        if (!result.Creates)
        {
            var tables = await SharedTables(c);
            foreach (var t in tables) await Scalar(c, $"SELECT TOP (1) 1 FROM dbo.{Name(t.Name)} WITH (TABLOCKX, HOLDLOCK)");
            result = result with { Tables = await Compare(c, tables) };
            foreach (var t in tables) await Merge(c, t);
        }
        result = result with { Notes = await AddUsers(c, users) };
        await EnsureAdmin(c);
        await Exec(c, "INSERT dbo.App_ImportLog (ByUser, FileName, BackupDate, Summary) VALUES (ORIGINAL_LOGIN(), @file, @date, @summary)",
            ("@file", _file), ("@date", result.BackupDate), ("@summary", JsonSerializer.Serialize(result, LogJson)));
        await Exec(c, "COMMIT");

        if (await Drop() is { } left) result.Notes.Add(left);
        return result;
    });

    /// <summary>
    /// Makes a login for the new database, or sets a new password and role for one this tool made; an empty password keeps the old one.
    /// Contractor is the name in Tbl_Contractor whose rows the person gets, null for the office. No grant leaves the rights as they are.
    /// </summary>
    public Task SaveUser(string id, string password, string? contractor, Grant? grant = null) => Manage(async c =>
    {
        var office = contractor == null;
        id = id.Trim();
        if (id.Length is 0 or > 20) throw new StoreException("نام کاربری باید بین ۱ تا ۲۰ نویسه باشد.");
        if (Access.IsAdmin(id)) throw new StoreException("این نام برای مدیر برنامه است. نام دیگری انتخاب کنید.");
        var owner = await Owner(c, id);
        if (password != "" || owner == Account.Missing) Passwords.Check(id, password);
        if (!office && await Scalar(c, "SELECT 1 FROM dbo.Tbl_Contractor WHERE LTRIM(RTRIM(ConName)) COLLATE Latin1_General_BIN2 = @name", ("@name", contractor!.Trim())) == null)
            throw new StoreException("این نام در فهرست پیمانکاران نیست. آن را در «اطلاعات پایه» اضافه کنید یا درست همان‌طور که آنجاست بنویسید.");
        var (role, other) = office ? (Office, Contractor) : (Contractor, Office);
        switch (owner)
        {
            case Account.Foreign: throw new StoreException($"نام کاربری «{id}» از قبل روی سرور هست و متعلق به این سامانه نیست. نام دیگری انتخاب کنید.");
            case Account.Missing: await CreateLogin(c, id, password, role); break;
            default:
                await Exec(c, $"""
                    {(password == "" ? "" : $"ALTER LOGIN {Name(id)} WITH PASSWORD = {Text(password)}; ALTER LOGIN {Name(id)} ENABLE;")}
                    ALTER ROLE {role} ADD MEMBER {Name(id)};
                    IF IS_ROLEMEMBER('{other}', {Text(id)}) = 1 ALTER ROLE {other} DROP MEMBER {Name(id)};
                    """);
                break;
        }
        await Exec(c, "DELETE dbo.App_UserContractor WHERE UserID = @id", ("@id", id));
        if (!office) await Exec(c, "INSERT dbo.App_UserContractor (UserID, Contractor) VALUES (@id, @name)", ("@id", id), ("@name", contractor!.Trim()));
        if (grant != null) await SetAccess(c, id, grant);
        // Also without a grant: a login that was made again has lost its own refusals.
        await Deny(c, id);
        await EndSessions(c, id);
        await Log(c, "کاربر", $"{id}: {(office ? "دفتر" : contractor!.Trim())}{(password == "" ? "" : "، رمز تازه")}{(grant == null ? "" : $"، {grant.Team ?? (grant.Rights == null ? "دسترسی کامل" : Say(grant.Rights))}")}");
        return true;
    });

    /// <summary>Everyone with a role in the new database.</summary>
    public Task<List<Person>> GetUsers() => Manage(c => Query(c, $"""
        SELECT u.name, ISNULL((SELECT TOP (1) p.UserName FROM dbo.Tbl_Users p WHERE p.UserID = u.name COLLATE DATABASE_DEFAULT), N''), CAST(MAX(IIF(r.name = N'{Office}', 1, 0)) AS bit), l.is_disabled,
            ISNULL((SELECT x.Contractor FROM dbo.App_UserContractor x WHERE x.UserID = u.name COLLATE DATABASE_DEFAULT), N''),
            (SELECT x.Team FROM dbo.App_UserAccess x WHERE x.UserID = u.name COLLATE DATABASE_DEFAULT), (SELECT x.Rights FROM dbo.App_UserAccess x WHERE x.UserID = u.name COLLATE DATABASE_DEFAULT),
            (SELECT MAX(x.At) FROM dbo.App_Log x WHERE x.UserID = u.name COLLATE DATABASE_DEFAULT AND x.Event = N'{Access.SignIn}')
        FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id = m.role_principal_id AND r.name IN (N'{Office}', N'{Contractor}')
        JOIN sys.database_principals u ON u.principal_id = m.member_principal_id JOIN sys.server_principals l ON l.sid = u.sid
        GROUP BY u.name, l.is_disabled ORDER BY u.name
        """, r => new Person(r.GetString(0), r.GetString(1), r.GetBoolean(2), !r.GetBoolean(3), r.GetString(4))
        {
            Grant = r.IsDBNull(5) && r.IsDBNull(6) ? null : new(r[5] as string, Access.Parse(r[6])),
            LastSignIn = r[7] is DateTime at ? Local(at) : null,
        }));

    /// <summary>Lets a user in or keeps them out. Only for logins this tool made.</summary>
    public Task SetActive(string id, bool active) => Manage(async c =>
    {
        if (await Owner(c, id) != Account.Ours) throw new StoreException($"نام کاربری «{id}» متعلق به این سامانه نیست.");
        await Exec(c, $"ALTER LOGIN {Name(id)} {(active ? "ENABLE" : "DISABLE")}");
        await EndSessions(c, id);
        await Log(c, "کاربر", $"{id}: {(active ? "باز شد" : "بسته شد")}");
        return true;
    });

    /// <summary>The web service refuses every sign-in of this user from before now.</summary>
    static Task EndSessions(SqlConnection c, string id) => Exec(c, "DELETE dbo.App_AccessChange WHERE UserID = @id; INSERT dbo.App_AccessChange (UserID, At) VALUES (@id, SYSUTCDATETIME())", ("@id", id));

    public async ValueTask DisposeAsync()
    {
        await Drop();
        GC.SuppressFinalize(this);
    }

    /// <summary>Restores under a new name beside the target. REPLACE is never used, so no existing database can be overwritten.</summary>
    async Task<DateTime> Restore(SqlConnection c, string path)
    {
        List<(byte Type, short Position, DateTime Finished)> sets;
        try
        {
            sets = await Query(c, "RESTORE HEADERONLY FROM DISK = @path", r =>
                ((byte)r["BackupType"], (short)r["Position"], r["BackupFinishDate"] as DateTime? ?? default), ("@path", path));
        }
        catch (SqlException e) when (e.Errors.Cast<SqlError>().Any(x => x.Number == 3201))
        {
            var folder = await Scalar(c, "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(260))") as string;
            throw new StoreException("سرویس SQL Server نمی‌تواند این فایل را بخواند. فایل را روی همان رایانه‌ای که SQL Server دارد در این پوشه کپی کنید و دوباره انتخاب کنید: "
                + (folder ?? "پوشه پیش‌فرض پشتیبان SQL Server"), e);
        }
        catch (SqlException e) { throw new StoreException($"این فایل، پشتیبان سالم SQL Server نیست. {e.Message}", e); }
        if (sets is not [{ Type: 1 } set]) throw new StoreException("فایل باید فقط یک پشتیبان کامل (Full) از پایگاه داده داشته باشد. پشتیبان را در یک فایل تازه بگیرید.");

        var files = await Query(c, "RESTORE FILELISTONLY FROM DISK = @path", r => ((string)r["LogicalName"], (string)r["Type"]), ("@path", path));
        var folders = (await Query(c, "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260)), CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(260))",
            r => (Data: r.GetString(0), Log: r.GetString(1)))).Single();
        var unique = Guid.NewGuid().ToString("N")[..12];
        var moves = files.Select((f, i) =>
        {
            var folder = f.Item2 == "L" ? folders.Log : folders.Data;
            var separator = folder.Contains('\\') ? "\\" : "/";
            return $"MOVE {Text(f.Item1)} TO {Text($"{folder.TrimEnd('\\', '/')}{separator}{_target}_{unique}_{i}{(f.Item2 == "L" ? ".ldf" : ".mdf")}")}";
        });
        (_temp, _file) = ($"{_target}_import_{unique}", path);
        await Exec(c, $"RESTORE DATABASE {Name(_temp)} FROM DISK = @path WITH {string.Join(", ", moves)}", ("@path", path));
        return set.Finished;
    }

    /// <summary>
    /// Who owns which row, and who works for whom; also brings a database made by an earlier version up to date.
    /// Contractors' logins get no right on any table: they only prove the password, and the web service, which knows their contractor, reads for them.
    /// </summary>
    static Task Upgrade(SqlConnection c) => Exec(c, $"""
        IF OBJECT_ID(N'dbo.App_Owner') IS NULL
        BEGIN
            CREATE TABLE dbo.App_Owner (TableName varchar(60) NOT NULL, RowId int NOT NULL, Contractor nvarchar(50) NULL, RowKey varchar(32) NULL, PRIMARY KEY (TableName, RowId));
            CREATE UNIQUE INDEX App_Owner_Key ON dbo.App_Owner (TableName, RowKey) WHERE RowKey IS NOT NULL;
            CREATE TABLE dbo.App_UserContractor (UserID nvarchar(128) NOT NULL PRIMARY KEY, Contractor nvarchar(50) NOT NULL);
        END;
        IF OBJECT_ID(N'dbo.App_AccessChange') IS NULL CREATE TABLE dbo.App_AccessChange (UserID nvarchar(128) NOT NULL PRIMARY KEY, At datetime2 NOT NULL);
        IF OBJECT_ID(N'dbo.App_UserAccess') IS NULL
        BEGIN
            CREATE TABLE dbo.App_Team (Name nvarchar(50) NOT NULL PRIMARY KEY, Rights nvarchar(1000) NOT NULL);
            CREATE TABLE dbo.App_UserAccess (UserID nvarchar(128) NOT NULL PRIMARY KEY, Team nvarchar(50) NULL REFERENCES dbo.App_Team (Name), Rights nvarchar(1000) NULL,
                CHECK (Team IS NULL AND Rights IS NOT NULL OR Team IS NOT NULL AND Rights IS NULL));
            CREATE TABLE dbo.App_Log (Id int IDENTITY PRIMARY KEY, At datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), UserID nvarchar(128) NOT NULL, Event nvarchar(50) NOT NULL, Detail nvarchar(1000) NOT NULL);
        END;
        GRANT SELECT ON dbo.App_Team TO {Office};
        GRANT SELECT ON dbo.App_UserAccess TO {Office};
        GRANT INSERT ON dbo.App_Log TO {Office};
        GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.App_Owner TO {Office};
        GRANT SELECT ON dbo.App_UserContractor TO {Office};
        GRANT SELECT ON dbo.App_AccessChange TO {Office};
        GRANT SELECT (UserID, UserName) ON dbo.Tbl_Users TO {Office};
        {string.Join("\n", Daily.Keys.Append("App_Comments").Concat(Lookups).Select(table => $"REVOKE ALL ON dbo.{table} FROM {Contractor};"))}
        """);

    /// <summary>Turns the restored copy into a new database, before it gets the target's name.</summary>
    async Task Prepare(SqlConnection c)
    {
        await c.ChangeDatabaseAsync(_temp!);
        // The owner recorded in the backup may be the old shared login, which must not get in as dbo.
        await Exec(c, $"DECLARE @sql nvarchar(400) = N'ALTER AUTHORIZATION ON DATABASE::{Name(_temp!).Replace("'", "''")} TO ' + QUOTENAME(SUSER_SNAME(0x01)); EXEC (@sql)");
        foreach (var user in await Query(c, "SELECT name FROM sys.database_principals WHERE type IN ('S', 'U', 'G', 'E', 'X', 'C', 'K') AND principal_id > 4", r => r.GetString(0)))
            try
            {
                foreach (var schema in await Query(c, "SELECT name FROM sys.schemas WHERE principal_id = USER_ID(@user)", r => r.GetString(0), ("@user", user)))
                    await Exec(c, $"ALTER AUTHORIZATION ON SCHEMA::{Name(schema)} TO dbo");
                await Exec(c, $"DROP USER {Name(user)}");
            }
            catch (SqlException e) { _preview.Notes.Add($"کاربر قدیمی «{user}» از پایگاه داده جدید حذف نشد و باید دستی حذف شود. {e.Message}"); }

        // Rights that everybody had in the old database would pass by the roles made below.
        foreach (var (right, schema, name, user) in await Query(c, """
            SELECT DISTINCT p.permission_name, IIF(p.class = 3, SCHEMA_NAME(p.major_id), OBJECT_SCHEMA_NAME(p.major_id)), IIF(p.class = 1, OBJECT_NAME(p.major_id), NULL), u.name
            FROM sys.database_permissions p JOIN sys.database_principals u ON u.principal_id = p.grantee_principal_id
            WHERE u.name IN (N'public', N'guest') AND (p.class = 3 OR p.class = 1 AND p.major_id > 0 OR p.class = 0 AND p.permission_name NOT LIKE N'VIEW ANY COLUMN%')
            """, r => (r.GetString(0), r[1] as string, r[2] as string, r.GetString(3))))
            await Exec(c, $"REVOKE {right}{(name != null ? $" ON OBJECT::{Name(schema!)}.{Name(name)}" : schema != null ? $" ON SCHEMA::{Name(schema)}" : "")} FROM {Name(user)} CASCADE");
        await Exec(c, """
            CREATE TABLE dbo.App_ImportRow (TableName sysname NOT NULL, Id int NOT NULL, Hash binary(32) NOT NULL, PRIMARY KEY (TableName, Id));
            CREATE TABLE dbo.App_ImportLog (Id int IDENTITY PRIMARY KEY, At datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), ByUser nvarchar(128) NOT NULL,
                FileName nvarchar(500) NOT NULL, BackupDate datetime2 NOT NULL, Summary nvarchar(max) NOT NULL);
            """);
        foreach (var t in await Tables(c, _temp!))
            await Exec(c, $"""
                INSERT dbo.App_ImportRow (TableName, Id, Hash) SELECT @table, Id, Hash FROM ({Hashes(t, _temp!)}) x;
                DBCC CHECKIDENT ({Text($"dbo.{Name(t.Name)}")}, RESEED, {FirstNewId}) WITH NO_INFOMSGS;
                """, ("@table", t.Name));

        await AddOwnObjects(c);

        // AddUsers puts the people back without their passwords. Column statistics hold copies of them, and the last command wipes freed pages.
        await Exec(c, "TRUNCATE TABLE dbo.Tbl_Users");
        foreach (var name in await Query(c, "SELECT name FROM sys.stats WHERE object_id = OBJECT_ID(N'dbo.Tbl_Users') AND (auto_created = 1 OR user_created = 1)", r => r.GetString(0)))
            await Exec(c, $"DROP STATISTICS dbo.Tbl_Users.{Name(name)}");
        await Exec(c, "EXEC sys.sp_clean_db_free_space @db", ("@db", _temp!));
    }

    /// <summary>The view on the notes, and the roles with their rights. Leaves what is already there.</summary>
    static async Task AddOwnObjects(SqlConnection c)
    {
        var concerns = await Query(c, "SELECT TOP (2) name FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Tbl_CommentPlanning') AND name LIKE N'Concerns%' ORDER BY column_id", r => r.GetString(0));
        if (concerns.Count < 2) throw new StoreException("ستون‌های یادداشت کارفرما و پیمانکار در پایگاه داده قبلی پیدا نشد.");
        await Exec(c, $"""
            CREATE OR ALTER VIEW dbo.App_Comments (ID, ReportNo, Client, Contractor, Hse) AS
            SELECT ID, ReportNo, {Name(concerns[0])}, {Name(concerns[1])}, CommentHSE FROM dbo.Tbl_CommentPlanning
            """);
        foreach (var role in new[] { Office, Contractor }) await Exec(c, $"IF DATABASE_PRINCIPAL_ID('{role}') IS NULL CREATE ROLE {role}");
        foreach (var table in Daily.Keys.Append("App_Comments")) await Exec(c, $"GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.{table} TO {Office}");
        foreach (var table in Lookups) await Exec(c, $"GRANT SELECT ON dbo.{table} TO {Office}");
        foreach (var table in Editable) await Exec(c, $"GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.{table} TO {Office}");
    }

    /// <summary>
    /// Decides per row from three hashes: l at the last import, s in the old system now, n in the new database now.
    /// Leaves the decisions in #x: Added, Updated, Deleted, Conflict, Recorded (both sides already equal), Forgotten (gone from both).
    /// </summary>
    async Task<List<TableCount>> Compare(SqlConnection c, List<Table> tables)
    {
        await Exec(c, "CREATE TABLE #x (TableName sysname COLLATE DATABASE_DEFAULT, Id int, Act char(1), Hash binary(32), PRIMARY KEY (TableName, Id))");
        foreach (var t in tables)
        {
            // A day typed in both systems stays as it is in the new one instead of being doubled.
            var bothSystems = !Daily.ContainsKey(t.Name) ? "" : $"""
                WHEN l.Hash IS NULL AND n.Hash IS NULL AND EXISTS (SELECT 1 FROM {Name(_temp!)}.dbo.{t.Name} o JOIN dbo.{t.Name} d ON d.ReportDate = o.ReportDate
                    WHERE o.{Name(t.Id)} = s.Id AND d.{Name(t.Id)} >= {FirstNewId}) THEN 'C'
                """;
            await Exec(c, $"""
                INSERT #x (TableName, Id, Act, Hash)
                SELECT @table, Id, Act, Hash FROM (
                    SELECT COALESCE(l.Id, s.Id) Id, s.Hash, CASE
                        {bothSystems}
                        WHEN l.Hash IS NULL AND n.Hash IS NULL THEN 'A'
                        WHEN s.Hash = l.Hash THEN NULL
                        WHEN s.Hash = n.Hash THEN 'R'
                        WHEN s.Hash IS NULL AND n.Hash IS NULL THEN 'F'
                        WHEN s.Hash IS NULL AND n.Hash = l.Hash THEN 'D'
                        WHEN n.Hash = l.Hash THEN 'U'
                        ELSE 'C' END Act
                    FROM (SELECT Id, Hash FROM dbo.App_ImportRow WHERE TableName = @table) l
                    FULL JOIN ({Hashes(t, _temp!)}) s ON s.Id = l.Id
                    LEFT JOIN ({Hashes(t, _target)}) n ON n.Id = COALESCE(l.Id, s.Id)) x
                WHERE Act IS NOT NULL
                """, ("@table", t.Name));
        }
        var acts = (await Query(c, "SELECT TableName, Act, Id FROM #x WHERE Act IN ('A', 'U', 'D', 'C') ORDER BY Id", r => (Table: r.GetString(0), Act: r.GetString(1), Id: r.GetInt32(2))))
            .ToLookup(x => (x.Table, x.Act), x => x.Id);
        return tables.Select(t => new TableCount(Title(t.Name), acts[(t.Name, "A")].Count(), acts[(t.Name, "U")].Count(), acts[(t.Name, "D")].Count(), acts[(t.Name, "C")].ToList())).ToList();
    }

    // shortcut: tables go in name order, a foreign key between them would need parents first; the old database has none.
    async Task Merge(SqlConnection c, Table t)
    {
        var (table, id) = ($"dbo.{Name(t.Name)}", Name(t.Id));
        var old = $"{Name(_temp!)}.{table} s ON s.{id} = x.Id";
        var columns = t.Columns.Where(name => name != t.Id).Select(Name).ToList();
        await Exec(c, $"""
            DELETE n FROM {table} n JOIN #x x ON x.Id = n.{id} AND x.TableName = @table AND x.Act = 'D';
            UPDATE n SET {string.Join(", ", columns.Select(name => $"{name} = s.{name}"))}
                FROM {table} n JOIN #x x ON x.Id = n.{id} AND x.TableName = @table AND x.Act = 'U' JOIN {old};
            SET IDENTITY_INSERT {table} ON;
            INSERT {table} ({string.Join(", ", columns.Prepend(id))}) SELECT {string.Join(", ", columns.Prepend(id).Select(name => $"s.{name}"))}
                FROM #x x JOIN {old} WHERE x.TableName = @table AND x.Act = 'A';
            SET IDENTITY_INSERT {table} OFF;
            DELETE r FROM dbo.App_ImportRow r JOIN #x x ON x.TableName = r.TableName AND x.Id = r.Id WHERE r.TableName = @table AND x.Act <> 'C';
            INSERT dbo.App_ImportRow (TableName, Id, Hash) SELECT TableName, Id, Hash FROM #x WHERE TableName = @table AND Act IN ('A', 'U', 'R');
            """, ("@table", t.Name));
    }

    /// <summary>People who are not yet in the new database are added without the password, which goes only to their SQL Server login.</summary>
    async Task<List<string>> AddUsers(SqlConnection c, List<User> users)
    {
        var notes = _preview.Notes.ToList();
        foreach (var u in users)
        {
            if (await Scalar(c, "SELECT 1 FROM dbo.Tbl_Users WHERE UserID = @id", ("@id", u.Id)) != null) continue;
            await Exec(c, "INSERT dbo.Tbl_Users (UserID, UserName, Department, Active) VALUES (@id, @name, @department, @active)",
                ("@id", u.Id), ("@name", u.Name), ("@department", u.Department), ("@active", u.Active));
            if (string.IsNullOrEmpty(u.Password)) continue;
            if (await AddLogin(c, u, notes) && !_preview.Creates && u.Active == true)
                notes.Add($"کاربر تازه «{u.Id}» ({u.Name}) از سامانه قبلی آمد و دسترسی دفتر گرفت. اگر نباید داشته باشد، او را در فهرست کاربران غیرفعال کنید.");
        }
        return notes;
    }

    /// <summary>Gives a person of the old system an office login with the same name and password, disabled when they were inactive. False when none was made; notes says why, unless they had one.</summary>
    async Task<bool> AddLogin(SqlConnection c, User u, List<string> notes)
    {
        switch (await Owner(c, u.Id))
        {
            case Account.Ours: return false;
            case Account.Foreign: notes.Add($"نام کاربری «{u.Id}» از قبل روی سرور هست، پس تغییری نکرد و به این سامانه دسترسی نگرفت."); return false;
        }
        await Exec(c, "SAVE TRANSACTION one_user");
        try
        {
            await CreateLogin(c, u.Id, u.Password!, Office);
            if (u.Active != true) await Exec(c, $"ALTER LOGIN {Name(u.Id)} DISABLE");
            return true;
        }
        catch (SqlException e)
        {
            await Exec(c, "ROLLBACK TRANSACTION one_user");
            notes.Add($"نام کاربری «{u.Id}» ساخته نشد. {e.Message}");
            return false;
        }
    }

    enum Account { Missing, Ours, Foreign }

    /// <summary>A login counts as ours only when it is already in one of the two roles of the target. A database user of that name outside the roles may be the old program's, also when its login is gone.</summary>
    static async Task<Account> Owner(SqlConnection c, string id) => (Account)(int)(await Scalar(c, $"""
        SELECT CASE WHEN SUSER_ID(@id) IS NULL THEN IIF(USER_ID(@id) IS NULL OR EXISTS (SELECT 1 FROM sys.database_role_members WHERE member_principal_id = USER_ID(@id)
            AND role_principal_id IN (USER_ID('{Office}'), USER_ID('{Contractor}'))), 0, 2) WHEN EXISTS (
            SELECT 1 FROM sys.database_role_members m JOIN sys.database_principals u ON u.principal_id = m.member_principal_id
            WHERE u.sid = SUSER_SID(@id) AND u.name = @id AND m.role_principal_id IN (USER_ID('{Office}'), USER_ID('{Contractor}'))) THEN 1 ELSE 2 END
        """, ("@id", id)))!;

    // The old passwords are short, so the Windows password policy would refuse them.
    Task CreateLogin(SqlConnection c, string id, string password, string role) => Exec(c, $"""
        CREATE LOGIN {Name(id)} WITH PASSWORD = {Text(password)}, CHECK_POLICY = OFF, DEFAULT_DATABASE = {Name(_target)};
        DROP USER IF EXISTS {Name(id)};
        CREATE USER {Name(id)} FOR LOGIN {Name(id)};
        ALTER ROLE {role} ADD MEMBER {Name(id)};
        """);

    /// <summary>False when it does not exist. One that this tool did not prepare may be the live old database, so it is refused.</summary>
    async Task<bool> TargetExists(SqlConnection c)
    {
        if (await Scalar(c, "SELECT DB_ID(@db)", ("@db", _target)) == null) return false;
        if (await Scalar(c, "SELECT COALESCE(OBJECT_ID(QUOTENAME(@db) + N'.dbo.App_ImportLog', N'U'), OBJECT_ID(QUOTENAME(@db) + N'.dbo.App_Owner', N'U'))", ("@db", _target)) == null)
            throw new StoreException($"پایگاه داده «{_target}» برای این سامانه آماده نشده است، پس هیچ تغییری در آن داده نشد. برای کار روی همین پایگاه داده از زبانه «پایگاه داده فعلی» شروع کنید؛ برای انتقال از پشتیبان نام دیگری بگذارید.");
        return true;
    }

    /// <summary>The lock keeps a second administrator waiting until this import ends.</summary>
    static async Task RefuseOlder(SqlConnection c, DateTime backup)
    {
        if (await Scalar(c, "SELECT MAX(BackupDate) FROM dbo.App_ImportLog WITH (TABLOCKX, HOLDLOCK)") is DateTime last && backup < last)
            throw new StoreException("این پشتیبان از آخرین پشتیبانِ منتقل‌شده قدیمی‌تر است و پذیرفته نشد.");
    }

    async Task<List<Table>> SharedTables(SqlConnection c)
    {
        var (tables, old) = (await Tables(c, _target), await Tables(c, _temp!));
        var missing = tables.SelectMany(t => old.Find(o => o.Name == t.Name) is { } o ? t.Columns.Except(o.Columns).Select(name => $"{t.Name}.{name}") : [t.Name]).ToList();
        return missing.Count == 0 ? tables : throw new StoreException($"ساختار پشتیبان با پایگاه داده جدید یکی نیست. در پشتیبان نیست: {string.Join("، ", missing)}");
    }

    /// <summary>Tables whose primary key is an int identity, with the columns that hold data.</summary>
    static async Task<List<Table>> Tables(SqlConnection c, string db)
    {
        var rows = await Query(c, $"""
            SELECT t.name, k.name, c.name FROM {Name(db)}.sys.tables t
            JOIN {Name(db)}.sys.indexes i ON i.object_id = t.object_id AND i.is_primary_key = 1
            JOIN {Name(db)}.sys.index_columns ic ON ic.object_id = t.object_id AND ic.index_id = i.index_id
            JOIN {Name(db)}.sys.columns k ON k.object_id = t.object_id AND k.column_id = ic.column_id AND k.is_identity = 1 AND k.system_type_id = TYPE_ID('int')
            JOIN {Name(db)}.sys.columns c ON c.object_id = t.object_id AND c.is_computed = 0 AND c.system_type_id <> TYPE_ID('timestamp')
            WHERE t.schema_id = 1 AND t.name <> N'Tbl_Users' AND t.name NOT LIKE N'App[_]%'
            ORDER BY t.name, c.column_id
            """, r => (Table: r.GetString(0), Id: r.GetString(1), Column: r.GetString(2)));
        return rows.GroupBy(r => (r.Table, r.Id), r => r.Column).Select(g => new Table(g.Key.Table, g.Key.Id, [.. g])).ToList();
    }

    static string Hashes(Table t, string db) => $"""
        SELECT t.{Name(t.Id)} Id, HASHBYTES('SHA2_256', (SELECT {string.Join(", ", t.Columns.Select(name => $"t.{Name(name)}"))}
            FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER)) Hash FROM {Name(db)}.dbo.{Name(t.Name)} t
        """;

    static string Title(string table) => Daily.GetValueOrDefault(table) ?? (table == "Tbl_CommentPlanning" ? "یادداشت‌های گزارش" : Registers.All.FirstOrDefault(r => r.Name == table)?.Title ?? table);

    /// <summary>Drops the restored copy, which holds the old passwords. Returns a message when that failed.</summary>
    async Task<string?> Drop()
    {
        if (_temp == null) return null;
        try
        {
            await using var c = await Open();
            await Exec(c, $"""
                IF EXISTS (SELECT 1 FROM sys.databases WHERE name = {Text(_temp)} AND state = 0) ALTER DATABASE {Name(_temp)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE IF EXISTS {Name(_temp)};
                """);
            _temp = null;
            return null;
        }
        catch (SqlException e) { return $"پایگاه داده موقت «{_temp}» حذف نشد. آن را دستی حذف کنید. {e.Message}"; }
    }

    async Task<ImportResult> Run(Func<SqlConnection, Task<ImportResult>> work)
    {
        try
        {
            await using var c = await Open();
            return await work(c);
        }
        catch (Exception e)
        {
            // Whatever went wrong, the copy holds the old passwords and must go.
            var left = await Drop();
            if (e is SqlException or StoreException) throw new StoreException($"{Failed(e).Message} {left}".Trim(), e);
            throw;
        }
    }

    static StoreException Failed(Exception e) => e as StoreException ?? new(e is SqlException { Number: 18456 or 18470 or 4060 } ? "ورود به پایگاه داده پذیرفته نشد. نام کاربری و رمز عبور را بررسی کنید." : $"خطای SQL Server: {e.Message}", e);

    /// <summary>The access manager is also open to the app's own administrator, who is no sysadmin; SQL Server refuses that login everything beyond its rights.</summary>
    async Task<SqlConnection> Open(bool access = false)
    {
        if (_target == "") throw new StoreException("نام پایگاه داده جدید مشخص نشده است.");
        // Pooling would keep the copy in use after this class is done with it. Restoring can take long.
        var c = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", Pooling = false, CommandTimeout = 3600 }.ConnectionString);
        try
        {
            await c.OpenAsync();
            if (await Scalar(c, "SELECT IS_SRVROLEMEMBER('sysadmin')") is not 1 && !(access && await Scalar(c, "SELECT ORIGINAL_LOGIN()") is Access.AdminLogin))
                throw new StoreException(access ? "مدیریت دسترسی فقط با حساب مدیر باز می‌شود." : "این کار فقط با حساب مدیر SQL Server (sysadmin) ممکن است.");
            return c;
        }
        catch { await c.DisposeAsync(); throw; }
    }

    static string Name(string name) => $"[{name.Replace("]", "]]")}]";
    static string Text(string text) => $"N'{text.Replace("'", "''")}'";

    static SqlCommand Command(SqlConnection c, string sql, (string Name, object? Value)[] values)
    {
        var command = new SqlCommand(sql, c);
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    static async Task Exec(SqlConnection c, string sql, params (string, object?)[] values)
    {
        await using var command = Command(c, sql, values);
        await command.ExecuteNonQueryAsync();
    }

    static async Task<object?> Scalar(SqlConnection c, string sql, params (string, object?)[] values)
    {
        await using var command = Command(c, sql, values);
        return await command.ExecuteScalarAsync() is { } value and not DBNull ? value : null;
    }

    static async Task<List<T>> Query<T>(SqlConnection c, string sql, Func<SqlDataReader, T> read, params (string, object?)[] values)
    {
        await using var command = Command(c, sql, values);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(read(reader));
        return rows;
    }
}
