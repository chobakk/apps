using ContractorApp.Core;

/// <summary>Several contractors on one day, and register rows that travel in a file.</summary>
public class ExchangeRowTests : IDisposable
{
    const string One = "پیمانکار نمونه ۱", Two = "پیمانکار نمونه ۲";
    static readonly DateOnly Day = new(2090, 1, 1);
    readonly string _folder = Directory.CreateTempSubdirectory("rows").FullName;
    readonly SampleStore _office = new(new(2026, 1, 1));
    public void Dispose() => Directory.Delete(_folder, true);

    static string[] Values(string table, params string[] values) => [.. values, .. Enumerable.Repeat("", Registers.Find(table).Columns.Length - values.Length)];
    static async Task Add(IReportStore store, string table, params string[] values) => await store.SaveRows(table, [new(0, "", Values(table, values))]);
    static async Task<List<Row>> All(IReportStore store, string table) => (await store.GetRows(table, "", 0)).Rows;
    static async Task<ExchangeFile> Send(IReportStore from, string name) => Exchange.Read(await Exchange.Export(from, name, Day, Day));

    static async Task<(List<ImportRow> Rows, RowsResult Result)> Bring(IReportStore to, ExchangeFile file, Action<List<ImportRow>>? choose = null)
    {
        await Exchange.Compare(to, file);
        var rows = await Exchange.CompareRows(to, file);
        choose?.Invoke(rows);
        return (rows, await Exchange.ApplyRows(to, file, rows));
    }

    /// <summary>A contractor's computer that has the office's lists.</summary>
    async Task<LocalStore> Site(string name = One)
    {
        var site = new LocalStore(Path.Combine(_folder, Guid.NewGuid().ToString("N")));
        await Bring(site, await Send(_office, name));
        return site;
    }

    [Fact]
    public async Task Second_contractor_of_a_day_is_added_next_to_the_first()
    {
        foreach (var (name, count) in new[] { (One, 4), (Two, 6) })
        {
            var site = new LocalStore();
            site.SetLookups(await _office.GetLookups());
            await site.Save(new() { ReportDate = Day, ReportNo = "T-" + count, Narratives = [new() { Activity = name }], ManPower = [new() { JobId = 1, LocalDay = count }], Comments = new() { Hse = "x" } });
            var file = await Send(site, name);
            var day = Assert.Single(await Exchange.Compare(_office, file));
            Assert.Equal((DayState.New, name == One ? 0 : 1), (day.State, day.Problems.Count));
            Assert.Equal(1, (await Exchange.Apply(_office, file, [day])).Saved);
            Assert.Equal(DayState.Same, Assert.Single(await Exchange.Compare(_office, file)).State);
        }
        var report = await _office.Get(Day);
        Assert.Equal(("T-4", "4 6"), (report.ReportNo, string.Join(' ', report.ManPower.Select(m => m.LocalDay))));
        Assert.Equal([One, Two], report.Narratives.Select(n => n.SubContractor));

        var back = Assert.Single((await Send(_office, Two)).Reports);
        Assert.Equal((Two, 6, ""), (Assert.Single(back.Narratives).SubContractor, Assert.Single(back.ManPower).LocalDay, back.Comments.Hse));
    }

    [Fact]
    public async Task Rows_travel_with_the_rows_they_point_at_and_a_second_import_adds_nothing()
    {
        var site = await Site();
        await Add(site, "Tbl_InvoiceInformation", "S-0", "other");
        await Add(site, "Tbl_InvoiceInformation", "S-1", "mine");
        await Add(site, "Tbl_InvoiceCivilBOQ", "0900", "", "", "100");
        await Add(site, "Tbl_InvoiceCivil", "2", "1", "12.50");
        await Add(site, "Tbl_DCC", "DOC-9");

        var file = await Send(site, One);
        var (rows, result) = await Bring(_office, file);
        Assert.Equal((5, 0), (result.Saved, result.Failed));
        var line = Assert.Single(await All(_office, "Tbl_InvoiceCivil"));
        var invoice = (await All(_office, "Tbl_InvoiceInformation")).Single(r => $"{r.Id}" == line.Values[0]);
        Assert.Equal(("S-1", One), (invoice.Values[0], invoice.Values[^1]));
        Assert.Equal(One, (await All(_office, "Tbl_DCC"))[0].Values[7]);

        var again = await Bring(_office, file);
        Assert.Equal((0, 6), (again.Result.Saved, again.Result.Skipped));
        Assert.All(again.Rows, r => Assert.Equal(DayState.Same, r.State));

        // The office's file back to the site finds the same rows, not new ones.
        Assert.All((await Bring(site, await Send(_office, One))).Rows, r => Assert.Equal(DayState.Same, r.State));
    }

    [Fact]
    public async Task Changed_row_waits_for_a_decision_and_names_the_difference()
    {
        var site = await Site();
        await Add(site, "Tbl_DCC", "DOC-9", "first");
        await Bring(_office, await Send(site, One));
        var office = (await All(_office, "Tbl_DCC"))[0];
        await _office.SaveRows("Tbl_DCC", [new(office.Id, office.Version, [office.Values[0], "from the office", .. office.Values[2..]])]);

        var file = await Send(site, One);
        var (rows, result) = await Bring(_office, file);
        var row = rows.Single(r => r.Register.Name == "Tbl_DCC");
        Assert.Equal((DayState.Different, 0), (row.State, result.Saved));
        Assert.Contains("from the office", Assert.Single(row.Problems));
        Assert.Equal("from the office", (await All(_office, "Tbl_DCC"))[0].Values[1]);

        await Bring(_office, file, all => all.Single(r => r.Register.Name == "Tbl_DCC").Action = DayAction.Replace);
        Assert.Equal(("first", One), ((await All(_office, "Tbl_DCC"))[0].Values[1], (await All(_office, "Tbl_DCC"))[0].Values[7]));
    }

    [Fact]
    public async Task Edit_between_compare_and_apply_fails_only_that_row()
    {
        var site = await Site();
        await Add(site, "Tbl_DCC", "DOC-1");
        await Bring(_office, await Send(site, One));
        var mine = (await All(site, "Tbl_DCC"))[0];
        await site.SaveRows("Tbl_DCC", [new(mine.Id, mine.Version, Values("Tbl_DCC", "DOC-1", "new title"))]);
        await Add(site, "Tbl_DCC", "DOC-2");

        var file = await Send(site, One);
        await Exchange.Compare(_office, file);
        var rows = await Exchange.CompareRows(_office, file);
        rows.Single(r => r.State == DayState.Different).Action = DayAction.Replace;
        var office = (await All(_office, "Tbl_DCC"))[0];
        await _office.SaveRows("Tbl_DCC", [new(office.Id, office.Version, office.Values)]);
        var result = await Exchange.ApplyRows(_office, file, rows);
        Assert.Equal((1, 1), (result.Saved, result.Failed));
        Assert.StartsWith("نوشته نشد", rows.Single(r => r.State == DayState.Different).Problems[0]);
        Assert.Equal("DOC-2", (await All(_office, "Tbl_DCC"))[0].Values[0]);
    }

    [Fact]
    public async Task Row_typed_in_by_hand_on_both_sides_is_not_doubled()
    {
        var site = await Site();
        await Add(site, "Tbl_DCC", "DOC-9");
        await Add(_office, "Tbl_DCC", "DOC-9", "", "", "", "", "", "", One);
        var (rows, result) = await Bring(_office, await Send(site, One));
        var row = rows.Single(r => r.Register.Name == "Tbl_DCC");
        Assert.Equal((DayState.New, DayAction.Skip, 0), (row.State, row.Action, result.Saved));
        Assert.Equal([DayAction.Skip, DayAction.Add], row.Allowed);
    }

    [Fact]
    public async Task Line_whose_invoice_is_left_out_is_not_written()
    {
        var site = await Site();
        await Add(site, "Tbl_InvoiceInformation", "S-1");
        await Add(site, "Tbl_InvoiceCivilBOQ", "0900");
        await Add(site, "Tbl_InvoiceCivil", "1", "1", "5");
        var (_, result) = await Bring(_office, await Send(site, One), rows => rows.Single(r => r.Register.Name == "Tbl_InvoiceInformation").Action = DayAction.Skip);
        Assert.Equal((1, 1), (result.Saved, result.Failed));
        Assert.Empty(await All(_office, "Tbl_InvoiceCivil"));
    }

    [Fact]
    public async Task Rows_of_another_contractor_and_unknown_codes_are_invalid()
    {
        var file = await Send(_office, One);
        var borrow = Assert.Single(file.Tables["Tbl_Borrow"]);
        // The same file under another name must not take over the row.
        var stolen = await Exchange.CompareRows(_office, file with { Contractor = Two });
        Assert.Equal(DayState.Invalid, Assert.Single(stolen).State);
        var renamed = file with { Choices = new(file.Choices) { ["Tbl_Kala"] = [new(1, "چیز دیگر")] } };
        Assert.Equal(DayState.Invalid, Assert.Single(await Exchange.CompareRows(_office, renamed)).State);
        var gone = file with { Tables = new() { ["Tbl_Borrow"] = [borrow with { Key = "777" }] } };
        Assert.Equal(DayState.Invalid, Assert.Single(await Exchange.CompareRows(_office, gone)).State);
    }

    [Fact]
    public async Task Site_keeps_rows_after_a_restart_and_only_of_open_registers()
    {
        var path = Path.Combine(_folder, "data.json");
        var site = new LocalStore(path);
        await Bring(site, await Send(_office, One));
        await Add(site, "Tbl_InvoiceInformation", "S-1");
        await Add(site, "Tbl_InvoiceCivil", "1");
        await Assert.ThrowsAsync<StoreException>(() => Add(site, "Tbl_Kala", "x"));

        var again = new LocalStore(path);
        Assert.Equal(4, (await again.GetChoices("Tbl_Kala")).Count);
        var invoice = Assert.Single(await All(again, "Tbl_InvoiceInformation"));
        Assert.Equal(32, invoice.Key.Length);
        await Assert.ThrowsAsync<StoreException>(() => again.SaveRows("Tbl_InvoiceInformation", [new(invoice.Id, invoice.Version, null)]));

        // A later version with other columns still reads the file by column name.
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"InvoiceNo\"", "\"Gone\""));
        Assert.Equal("", Assert.Single(await All(new LocalStore(path), "Tbl_InvoiceInformation")).Values[0]);
    }

    [Fact]
    public async Task Files_with_wrong_rows_are_refused()
    {
        var file = await Send(_office, One);
        var row = file.Tables["Tbl_Borrow"][0];
        static bool Good(Dictionary<string, List<ExchangeRow>> tables) => Exchange.Complete(tables, []);
        Assert.True(Good(file.Tables));
        Assert.False(Good(new() { ["Tbl_Users"] = [] }));
        Assert.False(Good(new() { ["Tbl_Kala"] = [] }));
        foreach (var bad in new List<ExchangeRow>[] { [row, row], [null!], [row with { Key = "../x" }], [row with { Key = "" }], [row with { Values = [""] }], [row with { Values = [.. row.Values[1..], null!] }] })
            Assert.False(Good(new() { ["Tbl_Borrow"] = bad }));
    }
}
