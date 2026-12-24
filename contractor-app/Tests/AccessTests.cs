using System.Security.Cryptography;
using System.Text;
using ContractorApp.Core;
using Microsoft.Data.SqlClient;

/// <summary>The access manager. The administrator's login belongs to the whole server, so all tests with it are in this one class, which runs them one by one.</summary>
public class AccessTests : OldDatabase
{
    const string Password = "Karun-River-7", AdminPassword = "Throwaway-Admin-1", Store = "انبار", Basics = "اطلاعات پایه";
    static Dictionary<string, int> Only(params (string Part, int Level)[] rights) => rights.ToDictionary(r => r.Part, r => r.Level);
    /// <summary>As the office signs in: the person's own login, straight to SQL Server.</summary>
    SqlStore As(string user) => new(To(_new, user, Password), user, null);

    static Task DropAdmin()
    {
        // A pooled connection still counts as signed in.
        SqlConnection.ClearAllPools();
        return Sql("master", $"IF SUSER_ID('{Access.AdminLogin}') IS NOT NULL DROP LOGIN {Access.AdminLogin}");
    }

    static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(4);
        return "0x0200" + Convert.ToHexString([.. salt, .. SHA512.HashData([.. Encoding.Unicode.GetBytes(Passwords.Stretch(password)), .. salt])]);
    }

    [SqlFact]
    public async Task Team_decides_what_its_members_see_and_enter()
    {
        await Import();
        await using var system = new OldSystem(To(_new));
        await system.SaveTeam("T", Only((Store, 1), (Basics, 2)));
        await system.SaveUser(_user, Password, null, new("T", null));
        Assert.Equal("T", (await system.GetUsers()).Single(p => p.Id == _user).Grant?.Team);
        Assert.Equal(1, Assert.Single(await system.GetTeams()).Members);

        var goods = Registers.All.First(r => r.Module == Store && !r.ReadOnly).Name;
        RowChange empty = new(0, "", [.. Registers.Find(goods).Columns.Select(_ => "")]);
        var store = As(_user);
        Assert.Equal(1, (await store.GetLookups()).Rights![Store]);
        await Sql(_new, $"UPDATE Tbl_Users SET Department = 'WareHouse ' WHERE UserID = '{_user}'");
        Assert.Equal("WareHouse", (await store.GetLookups()).Department);
        await store.GetRows(goods, "", 0);
        await store.SaveRows("Tbl_Unit", [new(0, "", ["U2", .. Registers.Find("Tbl_Unit").Columns.Skip(1).Select(_ => "")])]);
        await Assert.ThrowsAsync<StoreException>(() => store.SaveRows(goods, [empty]));
        await Assert.ThrowsAsync<StoreException>(() => store.Get(new(2026, 1, 1)));
        await Assert.ThrowsAsync<StoreException>(() => store.GetDays(new(2026, 1, 1), new(2026, 1, 2)));

        // The same without the app, and nobody can give rights to themselves.
        await Sql(_new, $"SELECT * FROM {goods}", _user, Password);
        foreach (var forbidden in new[]
                 {
                     $"DELETE {goods}", "SELECT * FROM Tbl_Narrative", "DELETE Tbl_Narrative", "SELECT * FROM App_Comments",
                     "DELETE App_UserAccess", "UPDATE App_Team SET Rights = '{}'", "INSERT App_UserAccess (UserID, Team) VALUES ('x', 'T')", "SELECT * FROM App_Log", "DELETE App_Log",
                     // SQL Server only warns that this did nothing, so the second line is what counts.
                     $"REVOKE DELETE ON dbo.{goods} FROM {_user}; DELETE {goods}", $"ALTER ROLE db_owner ADD MEMBER {_user}",
                 })
            Assert.True(await Record.ExceptionAsync(() => Sql(_new, forbidden, _user, Password)) is SqlException, forbidden);
        await Assert.ThrowsAsync<StoreException>(async () => await new OldSystem(To(_new, _user, Password)).GetTeams());

        // A changed team counts at once, also for people who are signed in.
        await system.SaveTeam("T", Only((Access.Daily, 2)));
        Assert.Equal(4, (await store.Get(new(2026, 1, 1))).Narratives.Count);
        await Sql(_new, "UPDATE Tbl_Narrative SET Tag = 'x'", _user, Password);
        await Assert.ThrowsAsync<StoreException>(() => store.GetRows(goods, "", 0));
        await Assert.ThrowsAsync<StoreException>(() => system.DeleteTeam("T"));

        // The archive alone lets one read the daily reports, not write them.
        await system.SaveTeam("T", Only((Access.Daily, 0), (Access.Archive, 2)));
        var day = await store.Get(new(2026, 1, 1));
        await Assert.ThrowsAsync<StoreException>(() => store.Save(day));
        await Sql(_new, "SELECT * FROM Tbl_Narrative", _user, Password);
        await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "UPDATE Tbl_Narrative SET Tag = 'y'", _user, Password));

        // An empty password keeps the old one, and no grant is every right again.
        await system.SaveUser(_user, "", null, new(null, null));
        await store.SaveRows(goods, []);
        await Sql(_new, $"DELETE {goods}", _user, Password);
        Assert.Null((await store.GetLookups()).Rights);
        await system.DeleteTeam("T");
    }

    [SqlFact]
    public async Task Rights_by_hand_also_hold_for_a_contractor()
    {
        await Import();
        await Sql(_new, "INSERT Tbl_Contractor (ConName) VALUES ('Alpha')");
        await using var system = new OldSystem(To(_new));
        await system.SaveUser(_off, Password, "Alpha", new(null, Only((Access.Daily, 1))));
        // The connection of an administrator, with the name of the person.
        SqlStore store = new(To(_new), _off, "Alpha");
        var report = await store.Get(new(2026, 1, 1));
        await Assert.ThrowsAsync<StoreException>(() => store.Save(report));
        await Assert.ThrowsAsync<StoreException>(() => store.GetRows("Tbl_DCC", "", 0));

        // Another password alone leaves the rights as they are.
        await system.SaveUser(_off, Password + "x", "Alpha");
        Assert.Equal(1, (await system.GetUsers()).Single(p => p.Id == _off).Grant!.Rights![Access.Daily]);
        await Assert.ThrowsAsync<StoreException>(() => system.SaveUser(_off, "", "Alpha", new("missing", null)));
        await Assert.ThrowsAsync<StoreException>(() => system.SaveUser(_off, "", "Alpha", new(null, Only(("x", 2)))));
        foreach (var reserved in new[] { "admin", "APP_ADMIN" }) await Assert.ThrowsAsync<StoreException>(() => system.SaveUser(reserved, Password, null));
    }

    [SqlFact]
    public async Task Administrator_built_into_the_app_gets_in_with_the_password_only()
    {
        await DropAdmin();
        var server = new SqlConnectionStringBuilder(SqlFactAttribute.Server).DataSource;
        async Task<OldSystem> Enter(string password) => new(await SqlStore.Resolve(server, _new, "Admin", password), Hash("Another-Release-2"));
        try
        {
            await using (var old = new OldSystem(To(_new), Hash(AdminPassword)))
            {
                await old.Preview(await Backup());
                await old.Apply();
            }
            await using var system = await Enter(AdminPassword);
            await system.SaveUser(_user, Password, null, new(null, Only((Store, 1))));
            await system.SetActive(_user, false);
            await system.SetActive(_user, true);
            await SqlStore.SignedIn(To(_new, _user, Password), _user, "x");
            Assert.Equal((Access.SignIn, _user), (await system.GetLog()).Select(l => (l.Event, l.User)).First());
            Assert.NotNull((await system.GetUsers()).Single(p => p.Id == _user).LastSignIn);
            var admin = await SqlStore.Resolve(server, _new, "admin", AdminPassword);
            await SqlStore.CheckOffice(admin);

            await Assert.ThrowsAsync<StoreException>(async () => await (await Enter(AdminPassword + "x")).GetTeams());
            // Only the app's slow step turns what is typed into the password of the login.
            await Assert.ThrowsAsync<SqlException>(() => Sql(_new, "SELECT 1", Access.AdminLogin, AdminPassword));
            await Assert.ThrowsAsync<SqlException>(() => Sql("master", $"ALTER SERVER ROLE sysadmin ADD MEMBER {Access.AdminLogin}", Access.AdminLogin, Passwords.Stretch(AdminPassword)));

            // The administrator can change it, and a later release does not set it back.
            await new SqlStore(admin, "admin", null).ChangePassword(AdminPassword, "Throwaway-Boss-3");
            await using (var sa = new OldSystem(To(_new), Hash(AdminPassword))) await sa.GetTeams();
            await Assert.ThrowsAsync<StoreException>(async () => await (await Enter(AdminPassword)).GetTeams());
            await (await Enter("Throwaway-Boss-3")).GetTeams();
        }
        finally { await DropAdmin(); }
    }

    [SqlFact]
    public async Task Preparing_the_live_database_makes_the_administrator()
    {
        await DropAdmin();
        try
        {
            await using (var live = new OldSystem(To(_old), Hash(AdminPassword)))
            {
                await live.UseInPlace();
                await live.UseInPlace();
            }
            await using var system = new OldSystem(await SqlStore.Resolve(new SqlConnectionStringBuilder(SqlFactAttribute.Server).DataSource, _old, "admin", AdminPassword));
            Assert.Contains(await system.GetUsers(), p => p.Id == _user);
        }
        finally { await DropAdmin(); }
    }

    [Fact]
    public void Administrator_password_is_checked_without_a_server()
    {
        var hash = Hash(AdminPassword);
        Assert.True(Passwords.IsAdmin(AdminPassword, hash));
        Assert.False(Passwords.IsAdmin(AdminPassword + "x", hash));
    }

    [Fact]
    public void Rights_name_every_part_of_the_app()
    {
        Assert.Equal(2, Access.Level(null, Store));
        Assert.Equal(0, Access.Level([], Store));
        Assert.True(Access.Files(null, 2));
        Assert.False(Access.Files(Only((Access.Daily, 2)), 1));
        Assert.Equal(Registers.All.Select(r => r.Module).Distinct().Count() + 3, Access.Parts.Length);
        // Rights from before the archive follow the daily report.
        Assert.Equal(1, Access.Level(Only((Access.Daily, 1)), Access.Archive));
        Assert.Equal(0, Access.Level(Only((Access.Daily, 1), (Access.Archive, 0)), Access.Archive));
    }
}
