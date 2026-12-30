using ContractorApp.Core;
using Microsoft.Data.SqlClient;

/// <summary>Runs only when CONTRACTOR_TEST_DB holds the connection string of a prepared throwaway database.</summary>
public class PreparedFactAttribute : FactAttribute
{
    public static readonly string? Database = Environment.GetEnvironmentVariable("CONTRACTOR_TEST_DB");
    public PreparedFactAttribute() => Skip = Database == null ? "CONTRACTOR_TEST_DB is not set." : null;
}

public class SqlStoreTests
{
    static readonly DateOnly Day = new(2090, 1, 1);
    readonly SqlStore _store = new(PreparedFactAttribute.Database ?? "", "tester", null);

    static object? Sql(string sql)
    {
        using var db = new SqlConnection(PreparedFactAttribute.Database);
        db.Open();
        return new SqlCommand(sql, db).ExecuteScalar();
    }

    static void Clean() => Sql("""
        DELETE dbo.Tbl_Narrative WHERE ReportDate >= '2090-01-01'; DELETE dbo.Tbl_ManPower WHERE ReportDate >= '2090-01-01'; DELETE dbo.Tbl_Machinary WHERE ReportDate >= '2090-01-01';
        DELETE dbo.Tbl_WeatherDaily WHERE ReportDate >= '2090-01-01'; DELETE dbo.App_Comments WHERE ReportNo LIKE 'T-%'
        """);

    [PreparedFact]
    public async Task Report_round_trip_edit_conflict_and_removal()
    {
        Clean();
        var report = await _store.Get(Day);
        Assert.Equal(0, report.Version);
        (report.ReportNo, report.Weather.SiteStatus, report.Weather.TempMin, report.Comments.Hse) = ("T-1", "ابری", -3, "کلاه ایمنی");
        report.Narratives = [new() { Caption = "ادامه", Activity = "بتن‌ریزی", Description = "پی", Tag = "F-1", Uom = "مترمکعب", Qty = 12.5m }, new() { Activity = "قالب‌بندی" }];
        report.ManPower = [new() { JobId = 1, LocalDay = 4, NonLocalNight = 1 }];
        report.Machinery = [new() { MachinId = 2, DayQty = 1 }];
        var saved = await _store.Save(report);
        Assert.Equal(("T-1", "ابری", -3, "کلاه ایمنی", 12.5m, 5), (saved.ReportNo, saved.Weather.SiteStatus, saved.Weather.TempMin, saved.Comments.Hse, saved.Narratives[0].Qty, saved.ManPower[0].Present()));
        Assert.Equal("ادامه بتن‌ریزی پی F-1 ( 12.5 مترمکعب )", Sql($"SELECT FinalText FROM dbo.Tbl_Narrative WHERE ID = {saved.Narratives[0].Id}"));
        Assert.Equal("tester", Sql($"SELECT UserData FROM dbo.Tbl_Narrative WHERE ID = {saved.Narratives[0].Id}"));
        await Assert.ThrowsAsync<ConflictException>(() => _store.Save(report));
        Assert.Equal(new DaySummary(Day, "T-1", 5) { People = "tester" }, Assert.Single(await _store.GetDays(Day, Day)));

        // A change made by the old program between opening and saving is noticed as well.
        Sql($"UPDATE dbo.Tbl_ManPower SET LocalDay = 9 WHERE ID = {saved.ManPower[0].Id}");
        await Assert.ThrowsAsync<ConflictException>(() => _store.Save(saved));

        var fresh = await _store.Get(Day);
        var untouched = Sql($"SELECT RV FROM dbo.Tbl_Narrative WHERE ID = {fresh.Narratives[1].Id}");
        fresh.Narratives.RemoveAt(0);
        (fresh.Comments.Hse, fresh.ManPower[0].LocalDay) = ("", 2);
        var last = await _store.Save(fresh);
        Assert.Equal(("قالب‌بندی", 2, ""), (Assert.Single(last.Narratives).Activity, last.ManPower[0].LocalDay, last.Comments.Hse));
        Assert.Equal(untouched, Sql($"SELECT RV FROM dbo.Tbl_Narrative WHERE ID = {last.Narratives[0].Id}"));

        last.ReportNo = "T-2";
        last = await _store.Save(last);
        var other = await _store.Get(Day.AddDays(1));
        (other.ReportNo, other.Narratives) = ("T-2", [new() { Activity = "x" }]);
        await Assert.ThrowsAsync<StoreException>(() => _store.Save(other));
        Clean();
    }

    [PreparedFact]
    public async Task Old_rows_that_are_only_a_sentence_are_shown_and_survive_a_save()
    {
        Clean();
        Sql("INSERT dbo.Tbl_Narrative (ReportNo, ReportDate, Caption, FinalText) VALUES (N'T-1', '2090-01-01', N'ادامه', N'ادامه  حمل خاک ( 120 مترمکعب )')");
        var report = await _store.Get(Day);
        Assert.Equal("حمل خاک ( 120 مترمکعب )", report.Narratives[0].Description);
        report.ManPower.Add(new() { JobId = 1, LocalDay = 1 });
        await _store.Save(report);
        Assert.Equal("ادامه  حمل خاک ( 120 مترمکعب )", Sql("SELECT FinalText FROM dbo.Tbl_Narrative WHERE ReportDate = '2090-01-01'"));
        Clean();
    }

    [PreparedFact]
    public async Task Two_people_saving_a_new_day_at_once_do_not_both_win()
    {
        Clean();
        var saves = Enumerable.Range(0, 6).Select(i => _store.Save(new DailyReport { ReportDate = Day, ReportNo = "T-5", Narratives = [new() { Activity = $"{i}" }] })).ToArray();
        await Task.WhenAll(saves.Select(async s => { try { await s; } catch (StoreException) { } }));
        Assert.Equal(1, saves.Count(s => s.IsCompletedSuccessfully));
        Assert.Single((await _store.Get(Day)).Narratives);
        Clean();
    }

    [PreparedFact]
    public async Task Every_register_can_be_read_searched_and_matches_the_column_sizes()
    {
        foreach (var register in Registers.All)
        {
            var page = await _store.GetRows(register.Name, "", 0);
            Assert.All(page.Rows, r => Assert.Equal(register.Columns.Length, r.Values.Length));
            await _store.GetRows(register.Name, "50%_[x", 0);
            await _store.GetChoices(register.Name);
            foreach (var c in register.Columns)
            {
                var up = await _store.GetAllRows(register.Name, "", c.Name);
                Assert.Equal(page.Total, up.Count);
                if (c is { Ref: null, Kind: Kind.Date }) Assert.Equal(up.Select(r => r.Values[Array.IndexOf(register.Columns, c)]).OrderBy(v => v, StringComparer.Ordinal), up.Select(r => r.Values[Array.IndexOf(register.Columns, c)]));
                await _store.GetRows(register.Name, "", 0, "-" + c.Name);
            }
            foreach (var c in register.Columns.Where(c => c.Kind == Kind.Text && !c.Side && !register.ReadOnly))
                Assert.True((int)Sql($"SELECT CAST(COL_LENGTH('dbo.{register.Name}', '{c.Name}') AS int)")! == c.Size * 2, $"{register.Name}.{c.Name}");
        }
    }

    [PreparedFact]
    public async Task Register_rows_add_edit_conflict_delete_and_in_use()
    {
        const string table = "Tbl_Kala";
        string[] Values(string name) => [name, .. Enumerable.Repeat("", Registers.Find(table).Columns.Length - 1)];
        await _store.SaveRows(table, [new(0, "", Values("zz test 1"))]);
        var row = Assert.Single((await _store.GetRows(table, "zz test", 0)).Rows);
        await _store.SaveRows(table, [new(row.Id, row.Version, Values("zz test 2"))]);
        await Assert.ThrowsAsync<ConflictException>(() => _store.SaveRows(table, [new(row.Id, row.Version, Values("zz test 3"))]));

        const string receipts = "Tbl_WareHouseInput";
        await _store.SaveRows(receipts, [new(0, "", ["2090-01-01", $"{row.Id}", "12.5", "", "", "", "", "", "", "zz test", ""])]);
        Assert.Equal("12.5", Assert.Single((await _store.GetRows("Stock", "zz test 2", 0)).Rows).Values[6]);
        row = Assert.Single((await _store.GetRows(table, "zz test", 0)).Rows);
        await Assert.ThrowsAsync<StoreException>(() => _store.SaveRows(table, [new(row.Id, row.Version, null)]));

        var receipt = Assert.Single((await _store.GetRows(receipts, "zz test 2", 0)).Rows);
        Assert.Equal("2090-01-01", receipt.Values[0]);
        await _store.SaveRows(receipts, [new(receipt.Id, receipt.Version, null)]);
        await _store.SaveRows(table, [new(row.Id, row.Version, null)]);
        Assert.Empty((await _store.GetRows(table, "zz test", 0)).Rows);
    }
}
