using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ContractorApp.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>What one contractor can reach of the others, asked of the store directly and through the web service.</summary>
public class ContractorTests : OldDatabase
{
    static readonly DateOnly Day = new(2090, 1, 1);
    static string[] Values(string table, params string[] values) => [.. values, .. Enumerable.Repeat("", Registers.Find(table).Columns.Length - values.Length)];
    SqlStore As(string? contractor) => new(To(_new), "tester", contractor);
    static async Task<List<Row>> All(IReportStore store, string table) => (await store.GetRows(table, "", 0)).Rows;

    async Task Prepare()
    {
        await Import();
        await Sql(_new, """
            INSERT Tbl_Contractor (ConName) VALUES ('Alpha'), ('Beta '), ('alpha');
            INSERT Tbl_Kala (ItemName) VALUES ('Rebar');
            INSERT Tbl_Person (Name, Company) VALUES ('A', 'Alpha'), ('B', 'Beta');
            """);
    }

    static DailyReport Report(string text, int people) => new()
    {
        ReportDate = Day, ReportNo = "T-" + text, Narratives = [new() { Activity = text, SubContractor = "Beta" }], ManPower = [new() { JobId = 1, LocalDay = people }], Machinery = [new() { MachinId = 1, DayQty = people }],
    };

    [SqlFact]
    public async Task Each_contractor_reads_and_writes_only_the_own_part_of_a_day()
    {
        await Prepare();
        var (office, alpha, beta) = (As(null), As(" Alpha "), new SqlStore(To(_new), "beta-user", "Beta"));
        var mine = await alpha.Save(Report("a", 3));
        Assert.Equal(("T-a", "Alpha", "Alpha"), (mine.ReportNo, mine.Narratives[0].SubContractor, mine.ManPower[0].SubContractor));

        // Others see that the day has a number, and nothing else.
        var empty = await beta.Get(Day);
        Assert.Equal(("T-a", 0, 0, 0), (empty.ReportNo, empty.Narratives.Count, empty.ManPower.Count, empty.Machinery.Count));
        Assert.Empty(await beta.GetDays(Day, Day));
        Assert.Empty((await As("alpha").Get(Day)).Narratives);

        var second = Report("b", 5);
        second.Version = empty.Version;
        second.Weather.SiteStatus = "x";
        var theirs = await beta.Save(second);
        Assert.Equal(("T-a", "", 5), (theirs.ReportNo, theirs.Weather.SiteStatus, Assert.Single(theirs.ManPower).LocalDay));
        Assert.Equal((3, 5, 8), (Assert.Single(await alpha.GetDays(Day, Day)).Present, Assert.Single(await beta.GetDays(Day, Day)).Present, Assert.Single(await office.GetDays(Day, Day)).Present));
        Assert.Equal(("tester", "beta-user", "beta-user، tester"), (Assert.Single(await alpha.GetDays(Day, Day)).People, Assert.Single(await beta.GetDays(Day, Day)).People, Assert.Single(await office.GetDays(Day, Day)).People));

        // The other one's work is no conflict, and removing one's own rows leaves the others.
        mine.Narratives[0].Tag = "t";
        mine.ManPower.Clear();
        mine = await alpha.Save(mine);
        Assert.Equal((1, 0), (mine.Narratives.Count, mine.ManPower.Count));
        var whole = await office.Get(Day);
        Assert.Equal(["Alpha", "Beta"], whole.Narratives.Select(n => n.SubContractor));
        Assert.Equal("Beta", Assert.Single(whole.ManPower).SubContractor);

        // A row number of somebody else is refused.
        mine.ManPower.Add(new() { Id = whole.ManPower[0].Id, JobId = 1, LocalDay = 99 });
        await Assert.ThrowsAsync<ConflictException>(() => alpha.Save(mine));
        mine.ManPower.Clear();
        mine.Comments.Hse = "x";
        await Assert.ThrowsAsync<StoreException>(() => alpha.Save(mine));

        whole.Comments.Client = "between us";
        whole = await office.Save(whole);
        Assert.Equal("", (await alpha.Get(Day)).Comments.Client);
        Assert.Equal("Beta", whole.ManPower[0].SubContractor);

        Assert.Equal((false, "Alpha"), ((await alpha.GetLookups()).Office, Assert.Single((await alpha.GetLookups()).Contractors)));
        Assert.Throws<StoreException>(() => As(" "));
    }

    [SqlFact]
    public async Task Old_day_without_weather_keeps_its_number()
    {
        await Prepare();
        var alpha = As("Alpha");
        var day = await alpha.Get(new(2026, 1, 1));
        Assert.Equal(("R1", 0), (day.ReportNo, day.Narratives.Count));
        (day.ReportNo, day.Narratives) = ("STOLEN", [new() { Activity = "x" }]);
        await alpha.Save(day);
        Assert.Equal(0, await Sql(_new, "SELECT COUNT(*) FROM Tbl_Narrative WHERE ReportNo <> 'R1'"));
    }

    [SqlFact]
    public async Task Register_rows_of_others_cannot_be_seen_changed_removed_or_pointed_at()
    {
        await Prepare();
        var (office, alpha, beta) = (As(null), As("Alpha"), As("Beta"));
        foreach (var register in Registers.All)
            if (register.Open) Assert.Empty(await All(alpha, register.Name));
            else
            {
                await Assert.ThrowsAsync<StoreException>(() => alpha.GetRows(register.Name, "", 0));
                await Assert.ThrowsAsync<StoreException>(() => alpha.SaveRows(register.Name, []));
            }
        await Assert.ThrowsAsync<StoreException>(() => alpha.GetChoices("Tbl_CivilTag"));
        await Assert.ThrowsAsync<StoreException>(() => alpha.GetChoices("Tbl_Line"));
        Assert.Equal(("Rebar", "Alpha", "A"), (Assert.Single(await alpha.GetChoices("Tbl_Kala")).Label, Assert.Single(await alpha.GetChoices("Tbl_Contractor")).Label, Assert.Single(await alpha.GetChoices("Tbl_Person")).Label));

        // One of each way to own a row; the owner that is sent along is ignored.
        var kala = $"{(await alpha.GetChoices("Tbl_Kala"))[0].Id}";
        await alpha.SaveRows("Tbl_WareHouseInput", [new(0, "", [.. Values("Tbl_WareHouseInput", "2090-01-01", kala, "5")[..^1], "Beta"])]);
        await alpha.SaveRows("Tbl_DCC", [new(0, "", Values("Tbl_DCC", "D-1", "", "", "", "", "", "", "Beta"))]);
        await alpha.SaveRows("Tbl_Weld", [new(0, "", Values("Tbl_Weld", "1", $"{(await beta.GetChoices("Tbl_Contractor"))[0].Id}"))]);
        await alpha.SaveRows("Tbl_InvoiceInformation", [new(0, "", Values("Tbl_InvoiceInformation", "S-1"))]);
        await alpha.SaveRows("Tbl_InvoiceCivilBOQ", [new(0, "", Values("Tbl_InvoiceCivilBOQ", "0001"))]);
        var (invoice, boq) = (Assert.Single(await alpha.GetChoices("Tbl_InvoiceInformation")).Id, Assert.Single(await alpha.GetChoices("Tbl_InvoiceCivilBOQ")).Id);
        await alpha.SaveRows("Tbl_InvoiceCivil", [new(0, "", Values("Tbl_InvoiceCivil", $"{invoice}", $"{boq}", "7"))]);

        foreach (var table in new[] { "Tbl_WareHouseInput", "Tbl_DCC", "Tbl_Weld", "Tbl_InvoiceInformation", "Tbl_InvoiceCivilBOQ", "Tbl_InvoiceCivil" })
        {
            Assert.Empty(await All(beta, table));
            var row = Assert.Single(await All(alpha, table));
            await Assert.ThrowsAnyAsync<StoreException>(() => beta.SaveRows(table, [new(row.Id, row.Version, null)]));
            await Assert.ThrowsAnyAsync<StoreException>(() => beta.SaveRows(table, [new(row.Id, row.Version, row.Values)]));
            await alpha.SaveRows(table, [new(row.Id, row.Version, row.Values)]);
            Assert.Equal($"{row.Id}", row.Key);
        }
        Assert.Empty(await beta.GetChoices("Tbl_InvoiceInformation"));
        await beta.SaveRows("Tbl_InvoiceCivilBOQ", [new(0, "", Values("Tbl_InvoiceCivilBOQ", "0002"))]);
        var other = (await All(beta, "Tbl_InvoiceCivilBOQ"))[0].Id;
        await Assert.ThrowsAsync<StoreException>(() => beta.SaveRows("Tbl_InvoiceCivil", [new(0, "", Values("Tbl_InvoiceCivil", $"{invoice}", $"{other}"))]));

        // The office hands a row over, also one that came without an owner from the old system.
        await office.SaveRows("Tbl_InvoiceInformation", [new(0, "", Values("Tbl_InvoiceInformation", "S-2"))]);
        var given = (await All(office, "Tbl_InvoiceInformation"))[0];
        given.Values[^1] = "Beta";
        await office.SaveRows("Tbl_InvoiceInformation", [new(given.Id, given.Version, given.Values)]);
        Assert.Equal("S-2", Assert.Single(await All(beta, "Tbl_InvoiceInformation")).Values[0]);
    }

    [SqlFact]
    public async Task Name_of_a_contractor_with_a_login_is_kept()
    {
        await Prepare();
        await using (var old = new OldSystem(To(_new))) await old.SaveUser(_user, "password-1", "Beta");
        var rows = await All(As(null), "Tbl_Contractor");
        var (alpha, beta) = (rows.Single(r => r.Values[0] == "Alpha"), rows.Single(r => r.Values[0] == "Beta"));
        await Assert.ThrowsAsync<StoreException>(() => As(null).SaveRows("Tbl_Contractor", [new(beta.Id, beta.Version, ["Gamma", "", ""])]));
        await Assert.ThrowsAsync<StoreException>(() => As(null).SaveRows("Tbl_Contractor", [new(beta.Id, beta.Version, null)]));
        await As(null).SaveRows("Tbl_Contractor", [new(beta.Id, beta.Version, ["Beta", "Civil", ""]), new(alpha.Id, alpha.Version, ["Gamma", "", ""])]);
    }

    [SqlFact]
    public async Task File_from_a_site_is_added_once_and_shows_up_for_its_contractor()
    {
        await Prepare();
        var (office, site) = (As(null), new LocalStore());
        async Task<ExchangeFile> Send(IReportStore from) => Exchange.Read(await Exchange.Export(from, "Alpha", Day, Day));
        async Task<RowsResult> Bring(IReportStore to, ExchangeFile file)
        {
            await Exchange.Apply(to, file, await Exchange.Compare(to, file));
            return await Exchange.ApplyRows(to, file, await Exchange.CompareRows(to, file));
        }
        await Sql(_new, "INSERT Tbl_JobTitle (JobTitleFA) VALUES ('Welder')");
        await Bring(site, await Send(office));
        var job = (await site.GetLookups()).JobTitles[0].Id;
        await site.Save(new() { ReportDate = Day, ReportNo = "T-1", Narratives = [new() { Activity = "x" }], ManPower = [new() { JobId = job, LocalDay = 4 }] });
        await site.SaveRows("Tbl_InvoiceInformation", [new(0, "", Values("Tbl_InvoiceInformation", "S-1"))]);
        await site.SaveRows("Tbl_InvoiceCivilBOQ", [new(0, "", Values("Tbl_InvoiceCivilBOQ", "0001"))]);
        await site.SaveRows("Tbl_InvoiceCivil", [new(0, "", Values("Tbl_InvoiceCivil", "1", "1", "7.50"))]);
        await site.SaveRows("Tbl_Fitup", [new(0, "", Values("Tbl_Fitup"))]);

        var file = await Send(site);
        // The fit-up points at no joint, so it is refused and the rest goes in.
        Assert.Equal(new RowsResult(3, 1, 0), await Bring(office, file));
        Assert.Equal(new RowsResult(0, 4, 0), await Bring(office, file));
        Assert.Equal("7.5", Assert.Single(await All(As("Alpha"), "Tbl_InvoiceCivil")).Values[2]);
        Assert.Equal(4, Assert.Single((await As("Alpha").Get(Day)).ManPower).LocalDay);
        Assert.Empty(await All(As("Beta"), "Tbl_InvoiceInformation"));
        await Assert.ThrowsAsync<StoreException>(() => Exchange.Compare(As("Beta"), file));

        // Two people bring in the same new row at the same moment.
        await site.SaveRows("Tbl_DCC", [new(0, "", Values("Tbl_DCC", "D-1"))]);
        file = await Send(site);
        var both = new[] { await Exchange.CompareRows(office, file), await Exchange.CompareRows(office, file) };
        foreach (var rows in both) await Exchange.ApplyRows(office, file, rows);
        Assert.Single(await All(office, "Tbl_DCC"));
    }

    [SqlFact]
    public async Task Excel_file_is_added_once_and_only_with_the_own_rows()
    {
        await Prepare();
        await Sql(_new, "INSERT Tbl_JobTitle (JobTitleFA) VALUES ('Welder')");
        var (office, alpha, beta) = (As(null), As("Alpha"), As("Beta"));
        var job = (await office.GetLookups()).JobTitles[0].Id;
        DailyReport Make(DateOnly day, string contractor, int people) => new()
        {
            ReportDate = day, ReportNo = $"T-{day.Day:D4}", Narratives = [new() { Activity = "x", Qty = 1.5m, SubContractor = contractor }], ManPower = [new() { JobId = job, LocalDay = people, SubContractor = contractor }],
        };
        async Task<ExchangeFile> File(IReportStore reader, params DailyReport[] days) => Reports.ReadDays(Excel.File(Reports.DayTabs([.. days], await office.GetLookups())), DateTime.UtcNow, await reader.GetLookups());
        async Task<(int Saved, DayState[] States)> Bring(IReportStore to, ExchangeFile file)
        {
            var days = await Exchange.Compare(to, file);
            var result = await Exchange.Apply(to, file, days);
            Assert.Empty(result.Errors);
            return (result.Saved, [.. days.Select(d => d.State)]);
        }
        var next = Day.AddDays(1);
        await beta.Save(Make(Day, "Beta", 5));

        // Beta has already written on the first day; that is neither a conflict nor touched.
        var mine = await File(alpha, Make(Day, "Alpha", 3), Make(next, "", 4));
        Assert.Equal((2, "New,New"), (await Bring(alpha, mine)) is var first ? (first.Saved, string.Join(",", first.States)) : default);
        Assert.Equal((0, "Same,Same"), (await Bring(alpha, mine)) is var again ? (again.Saved, string.Join(",", again.States)) : default);
        Assert.Equal(["Alpha", "Beta"], (await office.Get(Day)).ManPower.Select(m => m.SubContractor).Order());
        Assert.Equal("Alpha", Assert.Single((await office.Get(next)).Narratives).SubContractor);

        // Rows of others are refused, and so is the whole day.
        var foreign = Assert.Single(await Exchange.Compare(alpha, await File(alpha, Make(Day.AddDays(2), "Beta", 3))));
        Assert.Equal(DayState.Invalid, foreign.State);

        // A changed day waits for a choice, in the office too, and says what would go.
        var changed = await File(office, Make(Day, "Alpha", 9));
        Assert.Equal((0, "Different"), (await Bring(office, changed)) is var third ? (third.Saved, string.Join(",", third.States)) : default);
        var chosen = await Exchange.Compare(office, changed);
        Assert.Contains("پاک", string.Join(" ", chosen[0].Problems));
        chosen[0].Action = DayAction.Replace;
        Assert.Equal(1, (await Exchange.Apply(office, changed, chosen)).Saved);
        Assert.Equal(9, Assert.Single((await office.Get(Day)).ManPower).LocalDay);
        Assert.Equal((0, "Same"), (await Bring(office, changed)) is var fourth ? (fourth.Saved, string.Join(",", fourth.States)) : default);
    }

    /// <summary>Five sites without a connection each hand in one Excel file for the same day.</summary>
    [SqlFact]
    public async Task Excel_files_of_several_contractors_make_one_day()
    {
        await Prepare();
        string[] names = ["Alpha", "Beta", "Gamma", "Delta", "Omega"];
        await Sql(_new, """
            INSERT Tbl_Contractor (ConName) VALUES ('Gamma'), ('Delta'), ('Omega');
            INSERT Tbl_JobTitle (JobTitleFA) VALUES ('Welder'); INSERT Tbl_Machin (MachinFA) VALUES ('Crane');
            INSERT Tbl_Narrative (ReportDate, ReportNo, Activity) VALUES ('2089-12-31', 'DR-0100', 'before');
            """);
        var office = As(null);
        var lists = await office.GetLookups();
        async Task<List<ImportDay>> Look(byte[] file) => await Exchange.Compare(office, Reports.ReadDays(file, DateTime.UtcNow, lists));
        async Task<ExchangeResult> Bring(byte[] file, DayAction? choice = null)
        {
            var days = await Look(file);
            if (choice is { } action) days.ForEach(d => d.Action = action);
            return await Exchange.Apply(office, Reports.ReadDays(file, DateTime.UtcNow, lists), days);
        }
        async Task<byte[]> Send(IReportStore site) => Excel.File(Reports.DayTabs([await site.Get(Day)], await site.GetLookups()));

        var blank = new LocalStore();
        Assert.Throws<StoreException>(() => Reports.DayTabs([new() { ReportDate = Day }], blank.GetLookups().Result));

        var (sites, files) = (new Dictionary<string, LocalStore>(), new Dictionary<string, byte[]>());
        foreach (var (i, name) in names.Index())
        {
            // One file from the office brings the lists and the name.
            var (site, first) = (sites[name] = new LocalStore(), Exchange.Read(await Exchange.Export(office, name, Day, Day)));
            await Exchange.Apply(site, first, await Exchange.Compare(site, first));
            var here = await site.GetLookups();
            await site.Save(new()
            {
                ReportDate = Day, ReportNo = $"{i}", Weather = new() { SiteStatus = name }, Comments = new() { Contractor = name },
                Narratives = [new() { Activity = name, Qty = i + 1 }], ManPower = [new() { JobId = here.JobTitles[0].Id, LocalDay = i + 1 }], Machinery = [new() { MachinId = here.Machines[0].Id, DayQty = i + 1 }],
            });
            files[name] = await Send(site);
            Assert.Equal(DayState.Same, Assert.Single(await Exchange.Compare(site, Reports.ReadDays(files[name], DateTime.UtcNow, here))).State);
            Assert.Equal((1, 0), await Bring(files[name]) is var r ? (r.Saved, r.Errors.Count) : default);
        }
        async Task Check(int alpha)
        {
            var day = await office.Get(Day);
            var wanted = names.Select((n, i) => (n, i == 0 ? alpha : i + 1)).Order();
            Assert.Equal(("DR-0101", "Alpha"), (day.ReportNo, day.Weather.SiteStatus));
            Assert.Equal(wanted, day.Narratives.Select(n => (n.SubContractor, (int)n.Qty)).Order());
            Assert.Equal(wanted, day.ManPower.Select(m => (m.SubContractor, m.LocalDay)).Order());
            Assert.Equal(wanted, day.Machinery.Select(m => (m.SubContractor, m.DayQty)).Order());
        }
        await Check(1);
        Assert.Contains("یادداشت", string.Join(" ", (await Look(files["Beta"]))[0].Problems));

        // The same files again add nothing, whatever is chosen.
        foreach (var file in files.Values) Assert.Equal(0, (await Bring(file, DayAction.Replace)).Saved);
        await Check(1);

        // A corrected file waits for a choice and then changes only its own rows.
        var fix = await sites["Alpha"].Get(Day);
        (fix.Narratives[0].Qty, fix.ManPower[0].LocalDay, fix.Machinery[0].DayQty, fix.Weather.SiteStatus) = (9, 9, 9, "other");
        await sites["Alpha"].Save(fix);
        var corrected = await Send(sites["Alpha"]);
        var preview = Assert.Single(await Look(corrected));
        Assert.Equal((DayState.Different, DayAction.Skip), (preview.State, preview.Action));
        Assert.Equal([DayAction.Skip, DayAction.ReplaceOwn], preview.Allowed);
        Assert.Equal(0, (await Bring(corrected)).Saved);
        await Check(1);
        Assert.Equal(1, (await Bring(corrected, DayAction.ReplaceOwn)).Saved);
        await Check(9);

        // Not with somebody else's name, and not under a name the office does not know.
        Assert.Throws<StoreException>(() => Reports.ReadDays(corrected, DateTime.UtcNow, sites["Beta"].GetLookups().Result));
        await Sql(_new, "DELETE Tbl_Contractor WHERE ConName = 'Omega'");
        lists = await office.GetLookups();
        Assert.Equal(DayState.Invalid, Assert.Single(await Look(files["Omega"])).State);
    }

    [SqlFact]
    public async Task Web_service_takes_the_contractor_from_the_login()
    {
        await Prepare();
        var third = _off;
        await using (var old = new OldSystem(To(_new)))
        {
            await Sql("master", $"DROP LOGIN {_off}");
            await old.SaveUser(_user, "password-1", null);
            await old.SaveUser(third, "password-2", "Alpha");
        }
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Database", To(_new, _user, "password-1")));
        async Task<HttpClient> Client(string user, string password)
        {
            var http = app.CreateClient();
            var token = await (await http.PostAsJsonAsync("/api/login", new Login(user, password))).Content.ReadFromJsonAsync<JsonElement>();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("accessToken").GetString());
            return http;
        }
        var (office, alpha) = (await Client(_user, "password-1"), await Client(third, "password-2"));
        await As("Beta").SaveRows("Tbl_DCC", [new(0, "", Values("Tbl_DCC", "BETA-1"))]);
        await As("Beta").Save(Report("b", 5));

        Assert.Equal(1, (await office.GetFromJsonAsync<RowPage>("/api/tables/Tbl_DCC", Rules.Json))!.Total);
        Assert.Equal(0, (await alpha.GetFromJsonAsync<RowPage>("/api/tables/Tbl_DCC", Rules.Json))!.Total);
        Assert.Empty((await alpha.GetFromJsonAsync<DailyReport>("/api/reports/2090-01-01", Rules.Json))!.Narratives);
        Assert.Equal(HttpStatusCode.BadRequest, (await alpha.GetAsync("/api/tables/Tbl_Person")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alpha.GetAsync("/api/tables/Stock")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alpha.PostAsJsonAsync("/api/tables/Tbl_DCC", new[] { new RowChange(0, "", Values("Tbl_DCC", "A-1", "", "", "", "", "", "", "Beta")) })).StatusCode);
        Assert.Equal("Alpha", (await All(As(null), "Tbl_DCC"))[0].Values[7]);
        Assert.Equal(HttpStatusCode.BadRequest, (await alpha.PostAsJsonAsync("/api/tables/Tbl_DCC", new RowChange?[] { null })).StatusCode);

        // Blocking, and every other change of a login, ends what it signed in to before; a later sign-in works.
        await using (var old = new OldSystem(To(_new)))
        {
            await old.SetActive(third, false);
            Assert.Equal(HttpStatusCode.Unauthorized, (await alpha.GetAsync("/api/tables/Tbl_DCC")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await office.GetAsync("/api/tables/Tbl_DCC")).StatusCode);
            await old.SetActive(third, true);
            Assert.Equal(HttpStatusCode.Unauthorized, (await alpha.GetAsync("/api/tables/Tbl_DCC")).StatusCode);
            alpha = await Client(third + " ", "password-2");
            Assert.Equal(HttpStatusCode.OK, (await alpha.GetAsync("/api/tables/Tbl_DCC")).StatusCode);
            await old.SaveUser(third, "password-2", "Beta");
            Assert.Equal(HttpStatusCode.Unauthorized, (await alpha.GetAsync("/api/tables/Tbl_DCC")).StatusCode);
        }
        foreach (var name in new[] { "sa", "SA ", new string('q', 200) })
            Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PostAsJsonAsync("/api/login", new Login(name, "Wrong-pass-1"))).StatusCode);

        await Sql(_new, "DELETE App_UserContractor");
        Assert.Equal(HttpStatusCode.BadRequest, (await app.CreateClient().PostAsJsonAsync("/api/login", new Login(third, "password-2"))).StatusCode);
    }
}
