using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace ContractorApp.Core;

/// <summary>What one person or team may do. A part of the app that is not named is hidden; 1 is only looking, 2 is entering data. No rights at all (null) means everything.</summary>
public static class Access
{
    public const string Daily = "گزارش روزانه", Archive = "بانک گزارش روزانه", Printouts = "گزارش‌ها و چاپ";
    /// <summary>What the administrator types, and the SQL Server login behind it. The names differ so that an "admin" of the old system or of the server is left alone.</summary>
    public const string Admin = "admin", AdminLogin = "app_admin";
    public const string SignIn = "ورود";

    public static readonly string[] Levels = ["پنهان", "فقط دیدن", "ورود داده"];
    public static readonly string[] Parts = [Daily, Archive, .. Registers.All.Select(r => r.Module).Distinct(), Printouts];

    /// <summary>Rights given before the archive existed do not name it; it shows what the daily report shows, so that right counts for both.</summary>
    public static int Level(Dictionary<string, int>? rights, string part) => rights == null ? 2 : rights.TryGetValue(part, out var level) ? level : part == Archive ? Level(rights, Daily) : 0;

    /// <summary>Daily reports are read on two pages.</summary>
    public static bool ReadsDaily(Dictionary<string, int>? rights) => Level(rights, Daily) > 0 || Level(rights, Archive) > 0;

    /// <summary>Exchange files carry the daily report and all open lists, so they need the right to all of these.</summary>
    public static bool Files(Dictionary<string, int>? rights, int level) => Registers.All.Where(r => r.Open).Select(r => r.Module).Append(Daily).All(part => Level(rights, part) >= level);

    /// <summary>A list also has to be readable for the lists that point at it.</summary>
    public static bool MayPick(Dictionary<string, int>? rights, string table) => Registers.All.Any(r => Level(rights, r.Module) > 0 && (r.Name == table || r.Columns.Any(c => c.Ref == table)));

    public static bool IsAdmin(string user) => user.Equals(Admin, StringComparison.OrdinalIgnoreCase) || user.Equals(AdminLogin, StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, int>? Parse(object? json) => json is string text ? JsonSerializer.Deserialize<Dictionary<string, int>>(text) : null;
}

/// <summary>Team wins over Rights. Neither means everything.</summary>
public record Grant(string? Team, Dictionary<string, int>? Rights);
public record Team(string Name, Dictionary<string, int> Rights, int Members);
public record LogLine(DateTime At, string User, string Event, string Detail);

// The access manager: people, teams and the log.
public partial class OldSystem
{
    /// <summary>Tables with the part of the app they belong to.</summary>
    static IEnumerable<(string Table, string Part)> Owned => [.. Daily.Keys.Append("App_Comments").Select(t => (t, Access.Daily)), .. Registers.All.Where(r => !r.ReadOnly).Select(r => (r.Name, r.Module))];

    /// <summary>Also makes the administrator's login when a sysadmin opens the access manager.</summary>
    async Task<T> Manage<T>(Func<SqlConnection, Task<T>> work)
    {
        try
        {
            await using var c = await Open(access: true);
            if (!await TargetExists(c)) throw new StoreException($"پایگاه داده «{_target}» هنوز ساخته نشده است. ابتدا داده‌ها را از سامانه قبلی منتقل کنید.");
            await c.ChangeDatabaseAsync(_target);
            await Exec(c, "BEGIN TRANSACTION");
            await Upgrade(c);
            await EnsureAdmin(c);
            var result = await work(c);
            await Exec(c, "COMMIT");
            return result;
        }
        catch (SqlException e) { throw Failed(e); }
    }

    /// <summary>The login behind "admin": owner of this database, and allowed to make logins. An existing one keeps its password.</summary>
    async Task EnsureAdmin(SqlConnection c)
    {
        if (string.IsNullOrEmpty(adminHash) || await Scalar(c, "SELECT IS_SRVROLEMEMBER('sysadmin')") is not 1) return;
        // It goes into the statement as it is.
        if (adminHash.Length != 142 || !adminHash.StartsWith("0x0200") || !adminHash[2..].All(char.IsAsciiHexDigit)) throw new StoreException("رمز مدیر در این نسخه برنامه درست ساخته نشده است.");
        await Exec(c, $"""
            IF SUSER_ID('{Access.AdminLogin}') IS NULL CREATE LOGIN {Access.AdminLogin} WITH PASSWORD = {adminHash} HASHED, CHECK_POLICY = OFF;
            EXEC master.sys.sp_executesql N'GRANT ALTER ANY LOGIN TO {Access.AdminLogin}';
            IF USER_ID('{Access.AdminLogin}') IS NULL CREATE USER {Access.AdminLogin} FOR LOGIN {Access.AdminLogin};
            ELSE ALTER USER {Access.AdminLogin} WITH LOGIN = {Access.AdminLogin};
            ALTER ROLE db_owner ADD MEMBER {Access.AdminLogin};
            """);
    }

    public Task<List<Team>> GetTeams() => Manage(c => Query(c, "SELECT t.Name, t.Rights, (SELECT COUNT(*) FROM dbo.App_UserAccess u WHERE u.Team = t.Name) FROM dbo.App_Team t ORDER BY t.Name",
        r => new Team(r.GetString(0), Access.Parse(r.GetString(1))!, r.GetInt32(2))));

    /// <summary>Everybody in the team gets the new rights at once.</summary>
    public Task SaveTeam(string name, Dictionary<string, int> rights) => Manage(async c =>
    {
        name = name.Trim();
        if (name.Length is 0 or > 50) throw new StoreException("نام تیم باید بین ۱ تا ۵۰ نویسه باشد.");
        await Exec(c, "UPDATE dbo.App_Team SET Rights = @rights WHERE Name = @name; IF @@ROWCOUNT = 0 INSERT dbo.App_Team (Name, Rights) VALUES (@name, @rights)", ("@name", name), ("@rights", Json(rights)));
        foreach (var id in await Query(c, "SELECT UserID FROM dbo.App_UserAccess WHERE Team = @name", r => r.GetString(0), ("@name", name))) await Deny(c, id);
        await Log(c, "تیم", $"{name}: {Say(rights)}");
        return true;
    });

    public Task DeleteTeam(string name) => Manage(async c =>
    {
        // Without its team a person would get every right back.
        if (await Scalar(c, "SELECT 1 FROM dbo.App_UserAccess WHERE Team = @name", ("@name", name)) != null) throw new StoreException("این تیم عضو دارد. اول تیم اعضا را عوض کنید.");
        await Exec(c, "DELETE dbo.App_Team WHERE Name = @name", ("@name", name));
        await Log(c, "تیم", $"{name}: حذف شد");
        return true;
    });

    /// <summary>The newest lines.</summary>
    public Task<List<LogLine>> GetLog() => Manage(c => Query(c, "SELECT TOP (1000) At, UserID, Event, Detail FROM dbo.App_Log ORDER BY Id DESC",
        r => new LogLine(Local(r.GetDateTime(0)), r.GetString(1), r.GetString(2), r.GetString(3))));

    static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

    static string Json(Dictionary<string, int> rights) => rights.All(r => Access.Parts.Contains(r.Key) && r.Value is >= 0 and <= 2) ? JsonSerializer.Serialize(rights, LogJson) : throw new StoreException("این سطح دسترسی وجود ندارد.");

    static string Say(Dictionary<string, int> rights) => string.Join("، ", rights.Where(r => r.Value > 0).Select(r => $"{r.Key} ({Access.Levels[r.Value]})").DefaultIfEmpty("هیچ بخش"));

    static Task Log(SqlConnection c, string what, string detail) => Exec(c, "INSERT dbo.App_Log (UserID, Event, Detail) VALUES (ORIGINAL_LOGIN(), @what, LEFT(@detail, 1000))", ("@what", what), ("@detail", detail));

    static async Task SetAccess(SqlConnection c, string id, Grant grant)
    {
        await Exec(c, "DELETE dbo.App_UserAccess WHERE UserID = @id", ("@id", id));
        if (grant.Team == null && grant.Rights == null) return;
        if (grant.Team != null && await Scalar(c, "SELECT 1 FROM dbo.App_Team WHERE Name = @team", ("@team", grant.Team)) == null) throw new StoreException("این تیم دیگر وجود ندارد.");
        await Exec(c, "INSERT dbo.App_UserAccess (UserID, Team, Rights) VALUES (@id, @team, @rights)", ("@id", id), ("@team", grant.Team), ("@rights", grant.Team == null ? Json(grant.Rights!) : null));
    }

    /// <summary>
    /// The office connects to SQL Server itself, so the server has to refuse as well, not only the app.
    /// A hidden table stays readable when a visible part shows names from it, or has to check that a row is unused before deleting it.
    /// </summary>
    static async Task Deny(SqlConnection c, string id)
    {
        var rights = Access.Parse(await Scalar(c, "SELECT COALESCE(t.Rights, u.Rights) FROM dbo.App_UserAccess u LEFT JOIN dbo.App_Team t ON t.Name = u.Team WHERE u.UserID = @id", ("@id", id)));
        var edited = Registers.All.Where(r => Access.Level(rights, r.Module) == 2).Select(r => r.Name).ToHashSet();
        bool Read(string table) => Lookups.Contains(table) || table == Registers.Contractors || Access.MayPick(rights, table)
            || Registers.All.Any(r => r.Name == table && r.Columns.Any(col => col.Ref != null && edited.Contains(col.Ref)));
        await Exec(c, string.Join("\n", Owned.Select(o =>
        {
            var level = Access.Level(rights, o.Part);
            var denied = level == 2 ? "" : level == 1 || Read(o.Table) || o.Part == Access.Daily && Access.ReadsDaily(rights) ? "INSERT, UPDATE, DELETE" : "SELECT, INSERT, UPDATE, DELETE";
            return $"REVOKE SELECT, INSERT, UPDATE, DELETE ON dbo.{o.Table} FROM {Name(id)};" + (denied == "" ? "" : $" DENY {denied} ON dbo.{o.Table} TO {Name(id)};");
        })));
    }
}
