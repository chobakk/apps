using ContractorApp.Core;

public class ReportsTests
{
    static readonly DateOnly Day = new(2026, 3, 10);
    static readonly Letterhead Heading = new("Project", "Employer", "Contractor");

    static void Add(LocalStore store, string table, params (string Column, string Value)[] row)
    {
        var values = Registers.Find(table).Columns.Select(c => row.FirstOrDefault(v => v.Column == c.Name).Value ?? "").ToArray();
        store.SaveRows(table, [new(0, "", values)]).Wait();
    }

    /// <summary>Three invoices of one contract, numbered so that text order would be wrong, and one of another contract.</summary>
    static LocalStore Invoices()
    {
        var store = new LocalStore();
        foreach (var (no, contract) in new[] { ("9", "A"), ("10", "A"), ("11", "A"), ("1", "B") })
            Add(store, "Tbl_InvoiceInformation", ("InvoiceNo", no), ("ContractNo", contract), ("ContractPrice", "1,000"));
        Add(store, "Tbl_InvoiceDesc", ("ItemCode", "1-10-1"), ("ItemDesc", "late"), ("Discipline", "Civil"), ("ChapterCode", "1-10"), ("ChapterName", "c10"), ("ContractQty", "10"), ("ContractPrice", "7"));
        Add(store, "Tbl_InvoiceDesc", ("ItemCode", "1-2-1"), ("ItemDesc", "early"), ("Discipline", "Civil"), ("ChapterCode", "1-2"), ("ChapterName", "c2"), ("ContractQty", "4"), ("ContractPrice", "100"));
        Add(store, "Tbl_InvoiceDesc", ("ItemCode", "2-1-1"), ("Discipline", "Piping"), ("ChapterCode", "2-1"), ("ContractQty", "1"), ("ContractPrice", "50"));
        foreach (var (item, qty) in new[] { ("1", "20"), ("2", "4"), ("", "3") }) Add(store, "Tbl_InvoiceCivilBOQ", ("InvoiceCode", item), ("Qty", qty), ("Remark", item == "" ? "extra job" : ""));
        foreach (var (invoice, boq, qty) in new[] { ("1", "1", "2"), ("2", "1", "3"), ("2", "2", "1.5"), ("2", "3", "1"), ("3", "1", "9"), ("4", "1", "8") })
            Add(store, "Tbl_InvoiceCivil", ("InvoiceID", invoice), ("BoqID", boq), ("InvoiceQty", qty));
        return store;
    }

    static Task<Sheet> Make(IReportStore store, string title, string filter = "", int invoice = 2) =>
        Reports.All.Single(r => r.Title.StartsWith(title)).Make(store, new(Day, Day.AddDays(30), filter, invoice, Heading));

    [Fact]
    public async Task Invoice_counts_only_earlier_invoices_of_its_contract()
    {
        var store = Invoices();
        // Before: 2 x 7. This: 3 x 7 + 1.5 x 100.
        Assert.Equal([["مبلغ این صورت‌وضعیت", "۱۷۱", "۱۷.۱٪"], ["مبلغ صورت‌وضعیت قبلی", "۱۴", "۱.۴٪"], ["مبلغ تجمعی صورت‌وضعیت", "۱۸۵", "۱۸.۵٪"], ["مبلغ قرارداد و الحاقیه", "۱,۰۰۰", "۱۰۰٪"]], (await Make(store, "۰۱")).Rows);
        Assert.Equal(["1-2-1", "1-10-1", ""], (await Make(store, "۰۶")).Rows.Select(r => r[0]));
        Assert.Equal(["", "Sum total", "520", "14", "171", "185", ""], (await Make(store, "۰۴")).Sums[0]);
        Assert.Equal([["1", "Civil", "470", "14", "171", "185", ""], ["2", "Piping", "50", "0", "0", "0", ""], ["3", "Extra Work", "0", "0", "0", "0", ""]], (await Make(store, "۰۴")).Rows);
        Assert.Equal(["c2", "c10"], (await Make(store, "۰۵")).Rows.Select(r => r[1]).Take(2));
        Assert.Equal(["1", "", "extra job"], Assert.Single((await Make(store, "۱۱")).Rows)[..3]);
        Assert.Equal(["20", "2", "3", "5", "25"], (await Make(store, "۱۰")).Rows[1][7..12]);
    }

    [Fact]
    public async Task Every_report_can_be_made_and_printed_for_the_sample()
    {
        var store = new SampleStore(Day.AddDays(10));
        foreach (var kind in Reports.All.Append(Reports.Archive))
        {
            var sheet = await kind.Make(store, new(Day, Day.AddDays(10), "", 1, Heading));
            Assert.All(sheet.Rows.Concat(sheet.Sums), r => Assert.Equal(sheet.Columns.Length, r.Length));
            Assert.EndsWith("</html>", Print.Sheet(sheet).TrimEnd());
        }
    }

    [Fact]
    public async Task Activities_are_summed_over_days_and_filtered()
    {
        var store = new LocalStore();
        foreach (var day in new[] { 0, 1, 40 })
            await store.Save(new() { ReportDate = Day.AddDays(day), Narratives = [new() { Activity = "بتن‌ریزی", Tag = "F-1", Uom = "m3", Qty = 2.5m }, new() { Activity = "حمل", Uom = "m3", Qty = 1 }] });
        Assert.Equal([["", "F-1", "بتن‌ریزی", "", "", "۲", "۵", "m3"]], (await Make(store, "فعالیت", "F-۱")).Rows);
        Assert.Equal("۷", (await Make(store, "فعالیت")).Sums[0][6]);
    }

    [Theory]
    [InlineData("", 2)]
    [InlineData("1404/12/19", 1)]
    [InlineData("DR-2", 1)]
    [InlineData("F-۱ بتن", 1)]
    [InlineData("Alpha F-1", 0)]
    [InlineData("alpha ابری", 1)]
    [InlineData("جوشکار", 1)]
    [InlineData("حفاظ", 1)]
    public async Task Daily_reports_are_found_by_what_is_in_them(string search, int count)
    {
        var store = new LocalStore();
        store.SetLookups(new([new(1, "جوشکار", "", true)], [], [], []) { Contractors = ["Alpha"] });
        await store.Save(new() { ReportDate = Day, ReportNo = "DR-1", Narratives = [new() { Activity = "بتن‌ریزی", Tag = "F-1", Qty = 2.5m }] });
        await store.Save(new() { ReportDate = Day.AddDays(1), ReportNo = "DR-2", Weather = new() { SiteStatus = "ابری" }, Narratives = [new() { Activity = "حمل", SubContractor = "Alpha" }, new() { Activity = "نصب", Tag = "F-1" }], ManPower = [new() { JobId = 1, LocalDay = 3 }], Comments = new() { Hse = "حفاظ" } });
        var sheet = await Reports.Archive.Make(store, new(Day, Day.AddDays(30), search, 0, Heading));
        Assert.Equal((count, count), (sheet.Rows.Count, sheet.Days!.Count));
        if (count < 2) return;
        Assert.Equal(Day.AddDays(1), sheet.Days[0].ReportDate);
        // As the office has it.
        var lists = await store.GetLookups() with { Office = true };
        var tabs = Reports.DayTabs(sheet.Days, lists);
        Assert.Equal([2, 3, 1, 0, 1], tabs.Select(t => t.Rows.Count));
        Assert.All(tabs, t => Assert.All(t.Rows, r => Assert.Equal(t.Columns.Length, r.Length)));

        // Read back it is the same; a changed line is a different day, replaced as a whole.
        async Task<List<ImportDay>> Compare(IReportStore to, Tab[] from) => await Exchange.Compare(to, Reports.ReadDays(Excel.File(from), DateTime.UtcNow, lists));
        Assert.All(await Compare(store, tabs), d => Assert.Equal(DayState.Same, d.State));
        tabs[1].Rows[0][9] = 7m;
        var different = Assert.Single(await Compare(store, tabs), d => d.State == DayState.Different);
        Assert.Equal([DayAction.Skip, DayAction.Replace], different.Allowed);
        var other = new LocalStore();
        var file = Reports.ReadDays(Excel.File(tabs), DateTime.UtcNow, lists);
        Assert.Equal(2, (await Exchange.Apply(other, file, await Exchange.Compare(other, file))).Saved);
        Assert.Equal((7m, 3, "حفاظ"), ((await other.Get(sheet.Days[0].ReportDate)).Narratives[0].Qty, (await other.Get(Day.AddDays(1))).ManPower[0].LocalDay, (await other.Get(Day.AddDays(1))).Comments.Hse));
        tabs[2].Rows[0][2] = "ناشناس";
        var bad = Assert.Single(await Compare(new LocalStore(), tabs), d => d.State == DayState.Invalid);
        Assert.Equal((Day.AddDays(1), DayAction.Skip), (bad.Incoming.ReportDate, Assert.Single(bad.Allowed)));
        Assert.Contains("ناشناس", bad.Problems[0]);
        foreach (var (tab, column, value, says) in new (int, int, object, string)[] { (0, 4, "گرم", "گرم"), (1, 9, "12,5", "12,5"), (1, 5, "#REF!", "#REF!"), (2, 3, "", "تعداد"), (2, 3, 2.5m, "2.5") })
        {
            var cells = Reports.DayTabs(sheet.Days, lists);
            // Empty in all counts, or wrong in one.
            for (var c = column; c < (value is "" ? 9 : column + 1); c++) cells[tab].Rows[0][c] = value;
            var wrong = Assert.Single(await Compare(new LocalStore(), cells), d => d.State == DayState.Invalid);
            Assert.Contains(says, Shamsi.Latin(wrong.Problems[0]));
        }
        var stray = Reports.DayTabs(sheet.Days, lists);
        stray[1].Rows[0][1] = "1400/01/01";
        Assert.Throws<StoreException>(() => Reports.ReadDays(Excel.File(stray), DateTime.UtcNow, lists));
        Assert.Throws<StoreException>(() => Reports.ReadDays(Excel.File(tabs[..2]), DateTime.UtcNow, lists));
        Assert.Throws<StoreException>(() => Reports.ReadDays([1, 2, 3], DateTime.UtcNow, lists));
        Assert.Equal(2, Print.Report(sheet.Days, await store.GetLookups()).Split("<h1>").Length - 1);
    }

    [Theory]
    [InlineData(0, "zero Rials")]
    [InlineData(1_000_013, "one million thirteen Rials")]
    [InlineData(9_877_413_357_860, "nine trillion eight hundred seventy-seven billion four hundred thirteen million three hundred fifty-seven thousand eight hundred sixty Rials")]
    public void Amounts_in_words(long amount, string words) => Assert.Equal(words, Reports.Words(amount));

    [Theory]
    [InlineData("12345678", false)]
    [InlineData("aaaaaaaa1", false)]
    [InlineData("site-ali-2026", false)]
    [InlineData("short-1", false)]
    [InlineData("Karun-River-7", true)]
    public void Weak_passwords_are_refused(string password, bool ok)
    {
        if (ok) Passwords.Check("ali", password);
        else Assert.Throws<StoreException>(() => Passwords.Check("ali", password));
    }
}
