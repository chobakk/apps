using System.Globalization;

namespace ContractorApp.Core;

/// <summary>A finished report: what the preview shows and the printer gets.</summary>
public record Sheet(string Title, string Subtitle, (string Title, int Weight)[] Columns, List<string[]> Rows)
{
    public List<string[]> Sums { get; init; } = [];
    public List<(string Name, string Value)> Facts { get; init; } = [];
    /// <summary>Boxes for name, signature and date at the end of the printout.</summary>
    public string[] Signs { get; init; } = [];
    /// <summary>Printed left to right, as the invoice papers for the client are.</summary>
    public bool English { get; init; }
}

public record Letterhead(string Project, string Employer, string Contractor);

/// <summary>What the user asks for. A report uses either the period and the filter, or the invoice and the heading.</summary>
public record Ask(DateOnly From, DateOnly To, string Filter, int InvoiceId, Letterhead Heading);

/// <summary>OfficeOnly reports add up the rows of everybody; a contractor would get wrong totals.</summary>
public record ReportKind(string Title, bool Invoice, bool OfficeOnly, Func<IReportStore, Ask, Task<Sheet>> Make);

/// <summary>The printouts of the old program for a period or an invoice. All are worked out here from what the store returns, so they are the same for every kind of store.</summary>
public static class Reports
{
    public const int MaxDays = 366;

    public static readonly ReportKind[] All =
    [
        new("فعالیت‌های دوره", false, false, Activities),
        new("ماشین‌آلات دوره", false, false, Machines),
        new("ورود کالای دوره", false, true, Materials),
        Invoice("۰۱ برگ خلاصه مالی", Cover),
        Invoice("۰۲ Invoice", d => Paper(d, "INVOICE NO. " + d.No, ["Site Manager", "Site Contract Manager", "Site Executive Manager", "Construction Director"], ContractFacts(d))),
        Invoice("۰۳ Financial cover sheet", FinancialCover),
        Invoice("۰۴ Cost summary", d => Money(d, "COST SUMMARY SHEET", "Discipline", l => l.Discipline, l => l.Discipline)),
        Invoice("۰۵ Financial summary", d => Money(d, "FINANCIAL SUMMARY SHEET", "Item description", l => l.Chapter, l => l.ChapterName)),
        Invoice("۰۶ Financial sheet", FinancialSheet),
        new("۰۷ Materials on site", true, true, OnSite),
        Invoice("۰۸ WPA", d => Paper(d, $"WORK PERFORMED APPROVAL (WPA NO. {d.No})", ["Site Manager", "Quality Control Manager", "Site Executive Manager", "Technical Office Manager"],
            [.. ContractFacts(d), ("Disciplines", string.Join(", ", d.Lines.Where(l => l.This != 0).Select(l => l.Discipline).Distinct()))])),
        Invoice("۰۹ WPA summary", WpaSummary),
        Invoice("۱۰ WPA quantity", d => Quantities(d, "WPA QUANTITY SHEET", d.Lines.Where(l => l.Code != ""))),
        Invoice("۱۱ WPA extra work", d => Quantities(d, "WPA QUANTITY SHEET (EXTRA WORK)", d.Lines.Where(l => l.Code == ""))),
    ];

    static ReportKind Invoice(string title, Func<InvoiceData, Sheet> make) => new(title, true, true, async (store, ask) => make(await Load(store, ask)));

    // ---- for a period ----

    static async Task<List<DailyReport>> Days(IReportStore store, Ask ask)
    {
        if (ask.To < ask.From) throw new StoreException("تاریخ پایان نباید پیش از تاریخ شروع باشد.");
        if (ask.To.DayNumber - ask.From.DayNumber >= MaxDays) throw new StoreException(Shamsi.Digits($"بازه نباید بیشتر از {MaxDays} روز باشد."));
        var reports = new List<DailyReport>();
        // A few at a time: one by one is slow over the internet, all at once would crowd the server.
        foreach (var some in (await store.GetDays(ask.From, ask.To)).Select(d => d.ReportDate).Distinct().Order().Chunk(8)) reports.AddRange(await Task.WhenAll(some.Select(store.Get)));
        return reports;
    }

    static string Period(Ask ask) => $"از {Shamsi.Short(ask.From)} تا {Shamsi.Short(ask.To)}" + (ask.Filter == "" ? "" : $"، شامل «{ask.Filter}»");

    static bool Matches(Ask ask, params string[] texts)
    {
        var all = Shamsi.Key(string.Join(" ", texts));
        return Shamsi.Key(ask.Filter).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => all.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    static async Task<Sheet> Activities(IReportStore store, Ask ask)
    {
        var groups = (await Days(store, ask)).SelectMany(r => r.Narratives.Select(n => (Day: r.ReportDate, Line: n)))
            .Where(x => Matches(ask, x.Line.Unit, x.Line.Tag, x.Line.Activity, x.Line.Eleman, x.Line.Axis, x.Line.SubContractor))
            .GroupBy(x => (x.Line.Unit, x.Line.Tag, Activity: x.Line.Activity == "" ? x.Line.Description : x.Line.Activity, x.Line.Eleman, x.Line.Uom, x.Line.SubContractor))
            .OrderBy(g => g.Key.Unit).ThenBy(g => g.Key.Activity).ThenBy(g => g.Key.Tag).ToList();
        var uoms = groups.Select(g => g.Key.Uom).Distinct().ToList();
        return new("گزارش فعالیت‌های کارگاه", Period(ask), [("واحد", 9), ("تگ", 13), ("فعالیت", 22), ("المان", 13), ("پیمانکار", 16), ("روزها", 7), ("مقدار", 10), ("یکا", 9)],
            groups.Select(g => new[] { g.Key.Unit, g.Key.Tag, g.Key.Activity, g.Key.Eleman, g.Key.SubContractor, Fa(g.Select(x => x.Day).Distinct().Count()), Fa(g.Sum(x => x.Line.Qty)), g.Key.Uom }).ToList())
        {
            // Metres and tons do not add up.
            Sums = uoms.Count == 1 ? [["جمع", "", "", "", "", "", Fa(groups.Sum(g => g.Sum(x => x.Line.Qty))), uoms[0]]] : [],
        };
    }

    static async Task<Sheet> Machines(IReportStore store, Ask ask)
    {
        var names = (await store.GetLookups()).Machines.ToDictionary(m => m.Id);
        var rows = (await Days(store, ask)).SelectMany(r => r.Machinery).GroupBy(m => m.MachinId)
            .Select(g => (Machine: names.GetValueOrDefault(g.Key) ?? new Machine(g.Key, Shamsi.Digits($"کد {g.Key}"), ""), Counts: new[] { g.Sum(m => m.DayQty), g.Sum(m => m.NightQty), g.Sum(m => m.IdleQty), g.Sum(m => m.RepairQty) }))
            .Where(x => x.Counts.Sum() > 0 && Matches(ask, x.Machine.Name, x.Machine.Department)).OrderBy(x => x.Machine.Department).ThenBy(x => x.Machine.Name).ToList();
        return new("گزارش کارکرد ماشین‌آلات", Period(ask) + "، تعداد دستگاه در روز", [("گروه", 18), ("ماشین‌آلات", 30), ("فعال روز", 13), ("فعال شب", 13), ("آماده به کار", 13), ("در تعمیر", 13)],
            rows.Select(x => (string[])[x.Machine.Department, x.Machine.Name, .. x.Counts.Select(c => Fa(c))]).ToList())
        {
            Sums = rows.Count == 0 ? [] : [["جمع", "", .. Enumerable.Range(0, 4).Select(i => Fa(rows.Sum(x => x.Counts[i])))]],
        };
    }

    static async Task<Sheet> Materials(IReportStore store, Ask ask)
    {
        if (ask.To < ask.From) throw new StoreException("تاریخ پایان نباید پیش از تاریخ شروع باشد.");
        var (items, received) = (await Table.Load(store, "Tbl_Kala"), await Table.Load(store, "Tbl_WareHouseInput"));
        var (from, to) = ($"{ask.From:yyyy-MM-dd}", $"{ask.To:yyyy-MM-dd}");
        // The dates are yyyy-MM-dd, so text order is date order.
        var sums = received.Rows.Where(r => string.CompareOrdinal(received[r, "ReportDate"], to) <= 0).GroupBy(r => received[r, "KalaID"]).ToDictionary(g => g.Key,
            g => (Before: g.Where(r => string.CompareOrdinal(received[r, "ReportDate"], from) < 0).Sum(r => Num(received[r, "Qty"])), All: g.Sum(r => Num(received[r, "Qty"]))));
        var rows = items.Rows.Select(r => (Row: r, Sum: sums.GetValueOrDefault($"{r.Id}")))
            .Where(x => (x.Sum.All != x.Sum.Before || items[x.Row, "ProjectControl"] == "1") && Matches(ask, items[x.Row, "Category"], items[x.Row, "ItemName"], items[x.Row, "ItemFarsi"], items[x.Row, "Size"]))
            .OrderBy(x => items[x.Row, "Category"]).ThenBy(x => items[x.Row, "ItemName"]);
        return new("گزارش ورود کالا به انبار", Period(ask), [("گروه", 14), ("نام فارسی", 20), ("نام انگلیسی", 20), ("سایز", 9), ("یکا", 8), ("پیش از دوره", 10), ("در دوره", 10), ("تا پایان دوره", 11)],
            rows.Select(x => (string[])[.. new[] { "Category", "ItemFarsi", "ItemName", "Size", "Uom" }.Select(c => items[x.Row, c]), Fa(x.Sum.Before), Fa(x.Sum.All - x.Sum.Before), Fa(x.Sum.All)]).ToList());
    }

    // ---- for an invoice ----

    /// <summary>One line of the bill of quantities. Before is the sum of the earlier invoices of the same contract, This the chosen invoice.</summary>
    record InvoiceLine(string Discipline, string Chapter, string ChapterName, string Code, string Item, string Uom, decimal Price, string Unit, string Tag, string Element, decimal Mto, decimal Before, decimal This, string Remark)
    {
        public decimal Now => Before + This;
        /// <summary>Whole Rials for each line, so the sheets add up to the same total.</summary>
        public decimal Value(decimal qty) => decimal.Round(qty * Price, MidpointRounding.AwayFromZero);
    }

    record InvoiceItem(string Discipline, string Chapter, string ChapterName, string Code, string Name, string Uom, decimal Qty, decimal Price);
    record InvoiceData(Letterhead Heading, Func<string, string> Of, List<InvoiceItem> Items, List<InvoiceLine> Lines)
    {
        public string No => Of("InvoiceNo");
        public decimal Before => Lines.Sum(l => l.Value(l.Now) - l.Value(l.This));
        public decimal This => Lines.Sum(l => l.Value(l.This));
        public decimal Now => Lines.Sum(l => l.Value(l.Now));
    }

    static async Task<InvoiceData> Load(IReportStore store, Ask ask)
    {
        var tables = await Task.WhenAll(new[] { "Tbl_InvoiceInformation", "Tbl_InvoiceDesc", "Tbl_InvoiceCivilBOQ", "Tbl_InvoiceCivil" }.Select(t => Table.Load(store, t)));
        var (invoices, prices, boq, done) = (tables[0], tables[1], tables[2], tables[3]);
        var invoice = invoices.Rows.Find(r => r.Id == ask.InvoiceId) ?? throw new StoreException("یک صورت‌وضعیت انتخاب کنید.");
        // Numbers like 9 and 10 sort as numbers, others after them as text.
        var earlier = invoices.Rows.Where(r => invoices[r, "ContractNo"] == invoices[invoice, "ContractNo"])
            .OrderBy(r => int.TryParse(Shamsi.Latin(invoices[r, "InvoiceNo"]), out var n) ? n : int.MaxValue).ThenBy(r => invoices[r, "InvoiceNo"], StringComparer.Ordinal).ThenBy(r => r.Id)
            .TakeWhile(r => r != invoice).Select(r => $"{r.Id}").ToHashSet();

        var items = prices.Rows.ToDictionary(r => $"{r.Id}", r => new InvoiceItem(prices[r, "Discipline"], prices[r, "ChapterCode"], prices[r, "ChapterName"], prices[r, "ItemCode"],
            prices[r, "ItemDesc"] == "" ? prices[r, "ItemDescSummry"] : prices[r, "ItemDesc"], prices[r, "UOM"], Num(prices[r, "ContractQty"]), Num(prices[r, "ContractPrice"])));
        var unlisted = new InvoiceItem("Extra Work", "", "Extra Work", "", "", "", 0, 0);
        var rows = done.Rows.Where(r => done[r, "InvoiceID"] == $"{invoice.Id}" || earlier.Contains(done[r, "InvoiceID"])).ToLookup(r => done[r, "BoqID"]);
        var lines = boq.Rows.Where(b => rows.Contains($"{b.Id}")).Select(b =>
        {
            var item = items.GetValueOrDefault(boq[b, "InvoiceCode"]) ?? unlisted;
            var (now, before) = (rows[$"{b.Id}"].Where(r => done[r, "InvoiceID"] == $"{invoice.Id}").ToList(), rows[$"{b.Id}"].Where(r => done[r, "InvoiceID"] != $"{invoice.Id}"));
            return new InvoiceLine(item.Discipline, item.Chapter, item.ChapterName, item.Code, item.Name == "" ? boq[b, "Remark"] : item.Name, item.Uom, item.Price, boq[b, "Unit"], boq[b, "TagNo"], boq[b, "Eleman"],
                Num(boq[b, "Qty"]), before.Sum(r => Num(done[r, "InvoiceQty"])), now.Sum(r => Num(done[r, "InvoiceQty"])), string.Join(" ", now.Select(r => done[r, "Remark"]).Where(t => t != "")));
        });
        return new(ask.Heading, column => invoices[invoice, column], [.. items.Values.OrderBy(i => Order(i.Code), StringComparer.Ordinal)], [.. lines.OrderBy(l => Order(l.Code), StringComparer.Ordinal).ThenBy(l => l.Unit).ThenBy(l => l.Tag)]);
    }

    /// <summary>1-10-2 comes after 1-2-1. Lines without a code go last.</summary>
    static string Order(string code) => code == "" ? "~" : string.Join("-", code.Split('-').Select(p => p.Trim().PadLeft(6, '0')));

    static readonly string[] MoneySigns = ["Site Manager", "Site Contract Manager", "Site Executive Manager", "Construction Director"], QuantitySigns = ["Site Manager", "QC/QA Manager", "Site Executive Manager", "Technical Office Manager"];

    static List<(string, string)> ContractFacts(InvoiceData d) =>
        [("Employer", d.Heading.Employer), ("Contractor", d.Heading.Contractor), ("Contract no.", d.Of("ContractNo")), ("Contract date", d.Of("StartDate")), ("Contract period", d.Of("ContractDuration")), ("Document ID", d.Of("RefrenceNo")), ("Invoice no.", d.No), ("Cut-off date", d.Of("ToDate"))];

    static Sheet Paper(InvoiceData d, string title, string[] signs, List<(string, string)> facts) => new(title, d.Heading.Project, [("", 30), ("", 70)], facts.Select(f => new[] { f.Item1, f.Item2 }).ToList()) { Signs = signs, English = true };

    static Sheet Cover(InvoiceData d)
    {
        var contract = Num(d.Of("ContractPrice")) + Num(d.Of("ContractAddedPrice"));
        string[] Line(string name, decimal value) => [name, Fa(value), contract == 0 ? "" : Fa(value / contract * 100) + "٪"];
        string Date(string column) => DateOnly.TryParse(d.Of(column), CultureInfo.InvariantCulture, out var date) ? Shamsi.Short(date) : d.Of(column);
        return new("برگ خلاصه مالی صورت‌وضعیت", d.Heading.Project, [("شرح", 40), ("مبلغ ناخالص (ریال)", 40), ("درصد", 20)],
            [Line("مبلغ این صورت‌وضعیت", d.This), Line("مبلغ صورت‌وضعیت قبلی", d.Before), Line("مبلغ تجمعی صورت‌وضعیت", d.Now), Line("مبلغ قرارداد و الحاقیه", contract)])
        {
            Facts =
            [
                ("موضوع", d.Of("InvoiceTitle")), ("نام پیمانکار", d.Heading.Contractor), ("شماره قرارداد", d.Of("ContractNo")), ("صورت‌وضعیت موقت شماره", d.No), ("تاریخ", Date("InvoiceDate")), ("شماره ارجاع", d.Of("RefrenceNo")),
                ("مبلغ اولیه قرارداد (ریال)", Fa(Num(d.Of("ContractPrice")))), ("مبلغ آخرین الحاقیه (ریال)", Fa(Num(d.Of("ContractAddedPrice")))), ("آخرین تاریخ تمدید شده", Date("ContractAddedDate")), ("تاریخ شروع به کار", d.Of("StartDate")),
                ("مدت قرارداد", d.Of("ContractDuration")), ("دوره صورت‌وضعیت", $"{Date("FromDate")} تا {Date("ToDate")}"),
            ],
            Signs = ["نماینده پیمانکار", "مدیریت کارگاه"],
        };
    }

    static Sheet FinancialCover(InvoiceData d) => new("FINANCIAL COVER SHEET", $"{d.Heading.Project} - INVOICE NO. {d.No}", [("Row", 6), ("Item description", 44), ("Previous invoice (IRR)", 25), ("Current invoice (IRR)", 25)],
        [
            ["1", "Invoice total cumulative value (number)", En(d.Before), En(d.Now)], ["2", "Invoice total cumulative value (letter)", Words(d.Before), Words(d.Now)],
            ["3", "Payable gross value this period (number)", "", En(d.This)], ["4", "Payable gross value this period (letter)", "", Words(d.This)],
        ]) { Signs = MoneySigns, English = true };

    static Sheet Money(InvoiceData d, string title, string by, Func<InvoiceLine, string> key, Func<InvoiceLine, string> name)
    {
        // Items not yet invoiced count for the contract value too.
        var all = d.Items.Select(i => (Line: new InvoiceLine(i.Discipline, i.Chapter, i.ChapterName, i.Code, i.Name, i.Uom, i.Price, "", "", "", 0, 0, 0, ""), Contract: i.Qty)).Concat(d.Lines.Select(l => (Line: l, Contract: 0m)));
        var rows = all.GroupBy(x => key(x.Line)).Select(g => (Name: name(g.First().Line), Contract: g.Sum(x => x.Line.Value(x.Contract)), Now: g.Sum(x => x.Line.Value(x.Line.Now)), This: g.Sum(x => x.Line.Value(x.Line.This)))).ToList();
        string[] Row(string no, string text, decimal contract, decimal now, decimal period) => [no, text, En(contract), En(now - period), En(period), En(now), ""];
        return new(title, $"{d.Heading.Project} - INVOICE NO. {d.No}", [("Row", 5), (by, 33), ("Contract value (IRR)", 15), ("Up to previous (IRR)", 14), ("This period (IRR)", 13), ("Up to now (IRR)", 14), ("Remark", 8)],
            rows.Select((r, i) => Row($"{i + 1}", r.Name, r.Contract, r.Now, r.This)).ToList())
        { Sums = [Row("", "Sum total", rows.Sum(r => r.Contract), rows.Sum(r => r.Now), rows.Sum(r => r.This))], Signs = MoneySigns, English = true };
    }

    static List<(InvoiceLine Item, decimal Contract, decimal Before, decimal This, decimal Value)> ByItem(InvoiceData d) => d.Lines.GroupBy(l => (l.Code, l.Item, l.Uom))
        .Select(g => (g.First(), d.Items.Find(i => i.Code == g.Key.Code)?.Qty ?? 0, g.Sum(l => l.Before), g.Sum(l => l.This), g.Sum(l => l.Value(l.Now)))).ToList();

    static Sheet FinancialSheet(InvoiceData d) => new("FINANCIAL SHEET", $"{d.Heading.Project} - INVOICE NO. {d.No}",
        [("Item code", 8), ("Item description", 36), ("Unit", 7), ("Contract qty", 10), ("Unit price (IRR)", 12), ("Done qty", 10), ("Total price (IRR)", 15), ("Remark", 8)],
        ByItem(d).Select(x => new[] { x.Item.Code, x.Item.Item, x.Item.Uom, En(x.Contract), En(x.Item.Price), En(x.Before + x.This), En(x.Value), "" }).ToList())
    { Sums = [["", "Sum total", "", "", "", "", En(d.Now), ""]], Signs = MoneySigns, English = true };

    static async Task<Sheet> OnSite(IReportStore store, Ask ask)
    {
        var data = await Load(store, ask);
        var stock = await Table.Load(store, "Stock");
        // The old program had no table for the coefficient, so it stays empty to be filled in by hand.
        return new("MATERIALS ON SITE", $"{ask.Heading.Project} - INVOICE NO. {data.No}", [("Row", 6), ("Material on site", 40), ("Size", 10), ("Unit", 9), ("Quantity", 11), ("Coefficient", 11), ("Final quantity", 12), ("Remark", 10)],
            stock.Rows.Where(r => Num(stock[r, "Stock"]) > 0).OrderBy(r => stock[r, "Item"]).Select((r, i) => new[] { $"{i + 1}", stock[r, "Item"], stock[r, "Size"], stock[r, "Uom"], En(Num(stock[r, "Stock"])), "", "", "" }).ToList())
        { Facts = [("Contractor", ask.Heading.Contractor), ("Contract no.", data.Of("ContractNo")), ("Date", data.Of("InvoiceDate"))], Signs = ["Site Manager", "Technical Office Manager", "Site Executive Manager", "Site Contract Manager"], English = true };
    }

    static Sheet WpaSummary(InvoiceData d) => new("WPA SUMMARY", $"{d.Heading.Project} - INVOICE NO. {d.No}", [("Item code", 8), ("Item description", 44), ("Unit", 8), ("Up to previous", 11), ("This period", 11), ("Up to now", 11), ("Remark", 9)],
        ByItem(d).Select(x => new[] { x.Item.Code, x.Item.Item, x.Item.Uom, En(x.Before), En(x.This), En(x.Before + x.This), "" }).ToList()) { Signs = QuantitySigns, English = true };

    static Sheet Quantities(InvoiceData d, string title, IEnumerable<InvoiceLine> lines) => new(title, $"{d.Heading.Project} - INVOICE NO. {d.No}",
        [("Row", 4), ("Item", 7), ("Item description", 26), ("Area", 7), ("Tag", 10), ("Element", 10), ("Unit", 6), ("MTO", 9), ("Up to previous", 9), ("This period", 9), ("Done", 9), ("Done %", 6), ("Approved", 8), ("Remark", 10)],
        lines.Select((l, i) => new[] { $"{i + 1}", l.Code, l.Item, l.Unit, l.Tag, l.Element, l.Uom, En(l.Mto), En(l.Before), En(l.This), En(l.Now), l.Mto == 0 ? "" : En(l.Now / l.Mto * 100), "", l.Remark }).ToList()) { Signs = QuantitySigns, English = true };

    // ---- small helpers ----

    /// <summary>All rows of a register, read page by page.</summary>
    record Table(Register Register, List<Row> Rows)
    {
        public string this[Row row, string column] => row.Values[Array.FindIndex(Register.Columns, c => c.Name == column)].Trim();

        public static async Task<Table> Load(IReportStore store, string name)
        {
            var rows = new Dictionary<int, Row>();
            for (var skip = 0; ; skip += Registers.PageSize)
            {
                var page = await store.GetRows(name, "", skip);
                // By id: a row added meanwhile shifts the pages, and nothing may count twice.
                foreach (var row in page.Rows) rows.TryAdd(row.Id, row);
                if (page.Rows.Count == 0 || skip + Registers.PageSize >= page.Total) return new(Registers.Find(name), [.. rows.Values]);
            }
        }
    }

    static decimal Num(string text) => decimal.TryParse(Shamsi.Latin(text), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : 0;
    static string En(decimal n) => n.ToString("#,0.##", CultureInfo.InvariantCulture);
    static string Fa(decimal n) => Shamsi.Digits(En(n));

    public static string Words(decimal amount)
    {
        string[] ones = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
        string[] tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"], scales = ["", " thousand", " million", " billion", " trillion", " quadrillion"];
        var (rest, parts) = ((long)Math.Abs(decimal.Round(amount)), new List<string>());
        if (rest == 0) return "zero Rials";
        for (var i = 0; rest > 0; rest /= 1000, i++)
            if ((int)(rest % 1000) is > 0 and var n)
                parts.Insert(0, string.Join(" ", new[] { n >= 100 ? ones[n / 100] + " hundred" : "", n % 100 < 20 ? ones[n % 100] : tens[n % 100 / 10] + (n % 10 > 0 ? "-" + ones[n % 10] : "") }.Where(w => w != "")) + scales[i]);
        return (amount < 0 ? "minus " : "") + string.Join(" ", parts) + " Rials";
    }
}
