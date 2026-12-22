using System.Security.Cryptography;
using System.Text;
using ContractorApp.Core;

public class ExchangeTests : IDisposable
{
    const string Me = "پیمانکار آزمایشی";
    static readonly DateOnly First = new(2026, 3, 1), Last = new(2026, 3, 31);
    static readonly Lookups Lists = new([new(1, "جوشکار", "سازه", true), new(2, "راننده", "عمومی", true)], [new(1, "لودر", "خاکی")], ["واحد ۱"], ["عدد"]) { Office = true, Contractors = [Me, "دیگری"] };

    readonly string _folder = Directory.CreateTempSubdirectory("exchange").FullName;
    string LocalFile => Path.Combine(_folder, "data.json");
    public void Dispose() => Directory.Delete(_folder, true);

    static DateOnly Day(int n) => First.AddDays(n - 1);
    static DailyReport Report(int day, string no = "T-1") => new()
    {
        ReportDate = Day(day), ReportNo = no,
        Narratives = [new() { Id = 71, Activity = "جوشکاری", Qty = 3, SubContractor = Me }, new() { Id = 72, Activity = "حمل", Qty = 1.5m }],
        ManPower = [new() { Id = 81, JobId = 1, LocalDay = 4 }, new() { Id = 82, JobId = 2, LocalRest = 1 }],
        Machinery = [new() { Id = 91, MachinId = 1, DayQty = 2 }],
    };

    static LocalStore Store(params DailyReport[] reports)
    {
        var store = new LocalStore();
        store.SetLookups(Lists);
        foreach (var r in reports) store.Save(r).Wait();
        return store;
    }

    /// <summary>Stands for the office database: it keeps its own lists.</summary>
    class Office(LocalStore inner, Lookups lists) : IReportStore
    {
        public int Saves;
        public Exception? Down;
        public Task<Lookups> GetLookups() => Task.FromResult(lists);
        public Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to) => inner.GetDays(from, to);
        public Task<DailyReport> Get(DateOnly date) => inner.Get(date);
        public Task<string> GetNumber(DateOnly date) => inner.GetNumber(date);
        public Task<DailyReport> Save(DailyReport report)
        {
            Saves++;
            return Down == null ? inner.Save(report) : throw Down;
        }
        public Task<RowPage> GetRows(string table, string search, int skip, string sort = "") => throw new NotSupportedException();
        public Task<List<Choice>> GetChoices(string table) => inner.GetChoices(table);
        public Task SaveRows(string table, List<RowChange> changes) => throw new NotSupportedException();
    }

    static Office OfficeWith(params DailyReport[] reports) => new(Store(reports), Lists);
    static async Task<ExchangeFile> FileOf(params DailyReport[] reports) => Exchange.Read(await Exchange.Export(Store(reports), Me, First, Last));
    static byte[] Raw(string json, int version = 2) =>
        Encoding.UTF8.GetBytes($"CONTRACTOR-REPORT {version} {Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))}\n{json}");
    static string Json(string reports, string lookups = """{"jobTitles":[],"machines":[],"units":[],"uoms":[]}""") =>
        $$"""{"contractor":"x","from":"2026-03-01","to":"2026-03-31","createdUtc":"2026-04-01T08:00:00Z","lookups":{{lookups}},"reports":{{reports}}}""";

    [Fact]
    public async Task Round_trip_keeps_period_lists_and_reports()
    {
        var sample = new SampleStore(Last);
        var one = (await sample.GetLookups()).Contractors[0];
        var file = Exchange.Read(await Exchange.Export(sample, $" {one} ", First, Last));
        Assert.Equal((one, First, Last, false, 15), (file.Contractor, file.From, file.To, file.Lookups.Office, file.Lookups.JobTitles.Count));
        Assert.Equal((await sample.GetDays(First, Last)).Count, file.Reports.Count);
        Assert.All(await Exchange.Compare(sample, file), d => Assert.Equal(DayState.Same, d.State));
        Assert.True((await sample.GetLookups()).Office);
        Assert.All(file.Reports, r => Assert.All(r.Narratives, n => Assert.Equal(one, n.SubContractor)));
        Assert.Equal(["Tbl_Borrow"], file.Tables.Where(t => t.Value.Count > 0).Select(t => t.Key));
        Assert.Equal([one], file.Lookups.Contractors);
        Assert.Equal([one], file.Choices["Tbl_Contractor"].Select(c => c.Label));
        await Assert.ThrowsAsync<StoreException>(() => Exchange.Export(sample, "کسی", First, Last));

        Assert.Empty(Exchange.Read(await Exchange.Export(sample, one, new(2030, 1, 1), new(2030, 1, 2))).Reports);
    }

    [Fact]
    public async Task Bad_export_requests_are_refused()
    {
        foreach (var (name, from, to) in new[] { (" ", First, Last), (new string('x', 51), First, Last), (Me, Last, First), (Me, First, First.AddDays(366)) })
            await Assert.ThrowsAsync<StoreException>(() => Exchange.Export(Store(), name, from, to));
        await Exchange.Export(Store(), Me, First, First.AddDays(365));
    }

    [Fact]
    public async Task Any_changed_byte_is_refused()
    {
        var data = await Exchange.Export(Store(Report(1)), Me, First, Last);
        foreach (var at in new[] { 0, 25, data.Length / 2, data.Length - 1 })
        {
            var bad = data.ToArray();
            bad[at] ^= 1;
            Assert.Throws<StoreException>(() => Exchange.Read(bad));
        }
        Assert.Throws<StoreException>(() => Exchange.Read(data[..^1]));
    }

    [Fact]
    public void Newer_version_asks_for_an_update() => Assert.Contains("به‌روز", Assert.Throws<StoreException>(() => Exchange.Read(Raw("{}", 3))).Message);

    [Fact]
    public void Files_with_a_correct_hash_but_wrong_content_are_refused()
    {
        Assert.Empty(Exchange.Read(Raw(Json("[]"))).Reports);
        const string day = """{"reportDate":"2026-03-02","reportNo":"T"}""";
        Assert.Single(Exchange.Read(Raw(Json($"[{day}]"))).Reports);
        foreach (var bad in new[]
                 {
                     Json($"[{day},{day}]"), Json("""[{"reportDate":"2026-04-02","reportNo":"T"}]"""), Json("[null]"), Json("null"),
                     Json("""[{"reportDate":"2026-03-02","reportNo":null}]"""), Json("""[{"reportDate":"2026-03-02","narratives":[null]}]"""),
                     Json("[]", """{"jobTitles":[]}"""), Json("[]", "null"), Json("[]").Replace("2026-03-01", "0001-01-01"), Json("[]").Replace("\"x\"", "\"\""), "null",
                     Json("[]").Replace("\"reports\":[]", "\"reports\":[],\"tables\":{\"Tbl_DCC\":[{\"key\":\"1\",\"values\":[\"a\"]}]},\"columns\":{\"Tbl_DCC\":null}"),
                     Json($"[{{\"reportDate\":\"2026-03-02\",\"reportNo\":\"T\",\"manPower\":[{string.Join(',', Enumerable.Repeat("{}", Rules.MaxLines + 1))}]}}]"), "{}", "",
                 })
            Assert.Throws<StoreException>(() => Exchange.Read(Raw(bad)));
        foreach (var other in new[] { "", "\n", "PK\n", "CONTRACTOR-REPORT\n", "CONTRACTOR-REPORT 1\n{}" })
            Assert.Throws<StoreException>(() => Exchange.Read(Encoding.UTF8.GetBytes(other)));
        Assert.Contains("۵۰", Assert.Throws<StoreException>(() => Exchange.Read(new byte[Exchange.MaxBytes + 1])).Message);
    }

    [Fact]
    public async Task Each_day_gets_its_state_and_a_default_that_never_overwrites()
    {
        var same = Report(2);
        same.ManPower.Reverse();
        same.ManPower.Add(new() { JobId = 5 });
        same.Narratives[0].Qty = 3.00m;
        var office = OfficeWith(same, Report(3, "T-other"));
        var days = await Exchange.Compare(office, await FileOf(Report(1), Report(2), Report(3), Report(4, " ")));
        Assert.Equal([(DayState.New, DayAction.Add), (DayState.Same, DayAction.Skip), (DayState.Different, DayAction.Skip), (DayState.Invalid, DayAction.Skip)],
            days.Select(d => (d.State, d.Action)));
        Assert.Equal([DayAction.Skip], days[3].Allowed);
    }

    [Fact]
    public async Task Repeated_import_changes_nothing()
    {
        var (office, file) = (OfficeWith(Report(2, "T-other")), await FileOf(Report(1), Report(2)));
        Assert.Equal((1, 1, 0), Counts(await Exchange.Apply(office, file, await Exchange.Compare(office, file))));
        Assert.All((await office.Get(Day(1))).Narratives, n => Assert.Equal(0, n.Id));
        Assert.Equal((0, 2, 0), Counts(await Exchange.Apply(office, file, await Exchange.Compare(office, file))));

        // The same choice made twice is also harmless.
        foreach (var saved in new[] { 1, 0 })
        {
            var days = await Exchange.Compare(office, file);
            days[1].Action = DayAction.ReplaceOwn;
            Assert.Equal(saved, (await Exchange.Apply(office, file, days)).Saved);
        }
        Assert.Equal(2, office.Saves);
    }

    static (int, int, int) Counts(ExchangeResult r) => (r.Saved, r.Skipped, r.Errors.Count);

    [Fact]
    public async Task Replacing_a_contractors_rows_keeps_everything_else()
    {
        var current = Report(1, "OFFICE-1");
        current.Narratives = [new() { Id = 5, Activity = "قدیمی", SubContractor = Me }, new() { Id = 6, Activity = "کار دیگری", SubContractor = "دیگری" }];
        (current.ManPower[0].LocalDay, current.ManPower[1].SubContractor) = (9, Me);
        var incoming = Report(1);
        incoming.Narratives.Add(new() { Activity = "نباید بیاید", SubContractor = "دیگری" });
        var (office, file) = (OfficeWith(current), await FileOf(incoming));

        var days = await Exchange.Compare(office, file);
        Assert.Equal(3, days[0].Problems.Count);
        days[0].Action = DayAction.ReplaceOwn;
        await Exchange.Apply(office, file, days);

        var after = await office.Get(Day(1));
        Assert.Equal([("کار دیگری", "دیگری", 6), ("جوشکاری", Me, 0), ("حمل", Me, 0)], after.Narratives.Select(n => (n.Activity, n.SubContractor, n.Id)));
        Assert.Equal("OFFICE-1", after.ReportNo);
        Assert.Equal([(9, "", 81), (4, Me, 0), (0, Me, 0)], after.ManPower.Select(m => (m.LocalDay, m.SubContractor, m.Id)));
    }

    [Fact]
    public async Task Concurrent_edit_is_counted_and_the_rest_continues()
    {
        var (office, file) = (OfficeWith(Report(1, "T-other")), await FileOf(Report(1), Report(2)));
        var days = await Exchange.Compare(office, file);
        days[0].Action = DayAction.Replace;
        var edit = await office.Get(Day(1));
        edit.ReportNo = "T-edited";
        await office.Save(edit);

        var result = await Exchange.Apply(office, file, days);
        Assert.Equal((1, 1), (result.Saved, result.Conflicts));
        Assert.Equal(Day(1), Assert.Single(result.Errors).Key);
        Assert.Equal("T-edited", (await office.Get(Day(1))).ReportNo);
    }

    [Fact]
    public async Task Unreachable_store_is_not_tried_for_every_day()
    {
        var (office, file) = (OfficeWith(), await FileOf([.. Enumerable.Range(1, 9).Select(d => Report(d))]));
        office.Down = new StoreException("x", new IOException());
        Assert.Equal((0, 0, 9), Counts(await Exchange.Apply(office, file, await Exchange.Compare(office, file))));
        Assert.Equal(3, office.Saves);
        office.Down = new StoreException("refused");
        Assert.Equal((0, 0, 9), Counts(await Exchange.Apply(office, file, await Exchange.Compare(office, file))));
        Assert.Equal(12, office.Saves);
    }

    [Fact]
    public async Task Code_with_another_or_no_meaning_here_is_invalid()
    {
        var file = await FileOf(Report(1));
        foreach (var lists in new[] { Lists with { JobTitles = [new(1, "نجار", "", true), Lists.JobTitles[1]] }, Lists with { JobTitles = [Lists.JobTitles[0]] }, Lists with { Machines = [] } })
        {
            var day = Assert.Single(await Exchange.Compare(new Office(Store(), lists), file));
            Assert.Equal(DayState.Invalid, day.State);
            Assert.Single(day.Problems);
        }
    }

    [Fact]
    public async Task Local_store_takes_the_lists_and_keeps_all_after_a_restart()
    {
        var store = new LocalStore(LocalFile);
        var file = await FileOf(Report(1), Report(2));
        await Exchange.Apply(store, file, await Exchange.Compare(store, file));

        var again = new LocalStore(LocalFile);
        Assert.Equal(["جوشکار", "راننده"], (await again.GetLookups()).JobTitles.Select(j => j.Name));
        Assert.All(await Exchange.Compare(again, file), d => Assert.Equal((DayState.Same, 1), (d.State, d.Current.Version)));

        // An empty file from the office must not wipe the lists.
        await Exchange.Compare(again, Exchange.Read(await Exchange.Export(new LocalStore(), Me, First, Last)));
        Assert.Equal(2, (await new LocalStore(LocalFile).GetLookups()).JobTitles.Count);
        await Assert.ThrowsAsync<StoreException>(() => again.SaveRows("Tbl_Unit", []));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"lookups\":")]
    [InlineData("{}")]
    [InlineData("""{"lookups":{"jobTitles":[],"machines":[],"units":[],"uoms":[]},"reports":[null]}""")]
    public void Damaged_local_file_is_named_and_left_alone(string content)
    {
        File.WriteAllText(LocalFile, content);
        Assert.Contains(LocalFile, Assert.Throws<StoreException>(() => new LocalStore(LocalFile)).Message);
        Assert.Equal(content, File.ReadAllText(LocalFile));
    }

    [Fact]
    public async Task Login_file_opens_the_offline_store_once_for_its_contractor()
    {
        async Task<ExchangeFile> LoginFile(string name = Me) => Exchange.Read(await Exchange.Export(new Office(Store(Report(1)), Lists), name, First, Last, true));
        const string password = "Karun-River-7";
        Assert.Contains(LocalFile, Assert.Throws<StoreException>(() => LocalStore.Open(LocalFile, false)).Message);

        var store = LocalStore.Open(LocalFile, true);
        var first = await LoginFile();
        Assert.Empty(first.Reports);
        // An ordinary file, and one made by a contractor, give no way in.
        Assert.Throws<StoreException>(() => store.SetLogin(first with { Login = false }, "ali", password));
        await Assert.ThrowsAsync<StoreException>(() => Exchange.Export(new LocalStore(), Me, First, Last, true));
        Assert.Throws<StoreException>(() => store.SetLogin(first, "ali", "short"));
        Assert.False(File.Exists(LocalFile));
        store.SetLogin((await LoginFile()) with { Number = "DR-0107", CreatedUtc = first.CreatedUtc }, "ali", password);
        // The numbers go on from the office's, also on the day the file was made for.
        Assert.Equal(("DR-0107", "DR-0109"), (await store.GetNumber(Last), await store.GetNumber(Last.AddDays(2))));
        await store.Save(Report(1));

        store = LocalStore.Open(LocalFile, false);
        Assert.Equal((Me, 2, Me), (store.Account!.Contractor, (await store.GetLookups()).JobTitles.Count, Assert.Single((await store.GetLookups()).Contractors)));
        store.SignIn(" ALI", password);
        Assert.Throws<StoreException>(() => store.SignIn("ali", password + "x"));
        Assert.Throws<StoreException>(() => store.SignIn("other", password));
        Assert.DoesNotContain(password, File.ReadAllText(LocalFile));

        // A used file and the file of another contractor change nothing; a new one resets the password and keeps the work.
        Assert.Throws<StoreException>(() => store.SetLogin(first, "ali", "Another-River-8"));
        await Task.Delay(20);
        var other = await LoginFile("دیگری");
        Assert.Throws<StoreException>(() => store.SetLogin(other, "ali", "Another-River-8"));
        await Assert.ThrowsAsync<StoreException>(() => Exchange.Compare(store, other));
        store.SetLogin(await LoginFile(), "reza", "Another-River-8");
        store = LocalStore.Open(LocalFile, false);
        store.SignIn("reza", "Another-River-8");
        Assert.Throws<StoreException>(() => store.SignIn("ali", password));
        Assert.Single(await store.GetDays(First, Last));
    }

    [Fact]
    public async Task Work_from_before_the_login_file_is_kept()
    {
        var old = new LocalStore(LocalFile);
        await old.Save(Report(1));
        Assert.True(old.Unnamed);
        old.SetLogin(Exchange.Read(await Exchange.Export(new Office(Store(Report(1)), Lists), Me, First, Last, true)), "ali", "Karun-River-7");
        Assert.Single(await new LocalStore(LocalFile).GetDays(First, Last));
    }

    [Fact]
    public async Task Failed_write_changes_neither_memory_nor_file()
    {
        var store = new LocalStore(LocalFile);
        await store.Save(Report(1));
        var before = File.ReadAllText(LocalFile);
        // A folder in the way of the temporary file makes every write fail.
        Directory.CreateDirectory(LocalFile + ".tmp");
        var edit = await store.Get(Day(1));
        edit.ReportNo = "T-2";
        await Assert.ThrowsAsync<StoreException>(() => store.Save(edit));
        Assert.Throws<StoreException>(() => store.SetLookups(Lists));
        Assert.Equal(("T-1", 1, 0), ((await store.Get(Day(1))).ReportNo, (await store.Get(Day(1))).Version, (await store.GetLookups()).JobTitles.Count));
        Assert.Equal(before, File.ReadAllText(LocalFile));

        Directory.Delete(LocalFile + ".tmp");
        Assert.Equal(2, (await store.Save(edit)).Version);
    }

    [Fact]
    public async Task Second_window_cannot_overwrite_the_first()
    {
        var (one, two) = (new LocalStore(LocalFile), new LocalStore(LocalFile));
        await one.Save(Report(1));
        await Assert.ThrowsAsync<StoreException>(() => two.Save(Report(2)));
        Assert.Single(await new LocalStore(LocalFile).GetDays(First, Last));
    }

    [Fact]
    public async Task Activities_without_a_contractor_get_the_name_from_the_file_and_stay_equal()
    {
        var (sender, office) = (new LocalStore(), new SampleStore(new(2026, 1, 1)));
        const string alpha = "پیمانکار نمونه ۱";
        await sender.Save(new DailyReport { ReportDate = new(2090, 1, 1), ReportNo = "T-1", Narratives = [new() { Activity = "x" }] });
        var file = Exchange.Read(await Exchange.Export(sender, alpha, new(2090, 1, 1), new(2090, 1, 1)));
        await Exchange.Apply(office, file, await Exchange.Compare(office, file));
        Assert.Equal(alpha, (await office.Get(new(2090, 1, 1))).Narratives[0].SubContractor);
        Assert.Equal(DayState.Same, Assert.Single(await Exchange.Compare(office, file)).State);
    }
}
