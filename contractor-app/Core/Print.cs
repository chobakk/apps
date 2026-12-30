using System.Net;

namespace ContractorApp.Core;

/// <summary>Complete HTML pages that open the print dialog of the browser. Font is Vazirmatn as base64; without it Tahoma is used.</summary>
public static class Print
{
    /// <summary>Each day starts on a page of its own. Part is one of the parts of the menu, or all.</summary>
    public static string Report(List<DailyReport> reports, Lookups lookups, string? font = null, string part = OldMenu.All) =>
        Page(reports.Count == 1 ? Title(reports[0]) : "گزارش روزانه", "portrait", font, string.Concat(reports.Select(r => $"<div class=\"day\">{Day(r, lookups, part)}</div>")));

    static string Title(DailyReport report) => report.ReportNo == "" ? "گزارش روزانه" : $"گزارش روزانه شماره {report.ReportNo}";

    static string Day(DailyReport report, Lookups lookups, string part)
    {
        var weather = report.Weather;
        var jobs = lookups.JobTitles.ToDictionary(j => j.Id);
        var machines = lookups.Machines.ToDictionary(m => m.Id);
        var people = report.ManPower.FindAll(m => m.Present() + m.Resting() > 0);
        var tools = report.Machinery.FindAll(m => m.DayQty + m.NightQty + m.IdleQty + m.RepairQty > 0);
        var direct = people.FindAll(m => jobs.TryGetValue(m.JobId, out var job) && job.Direct);

        var activities = $"""
            <h2>فعالیت‌ها</h2>
            {Grid([("ردیف", 5), ("وضعیت", 8), ("واحد", 9), ("فعالیت", 13), ("شرح", 24), ("تگ", 7), ("المان", 9), ("محور", 6), ("مقدار", 7), ("یکا", 9), ("پیمانکار جزء", 13)],
                report.Narratives.Select((n, i) => new[] { Number(i + 1), n.Caption, n.Unit, n.Activity, n.Description, n.Tag, n.Eleman, n.Axis, Number(n.Qty), n.Uom, n.SubContractor }))}
            """;
        var staff = $"""
            <h2>نیروی انسانی</h2>
            {Grid([("عنوان شغلی", 26), ("بومی روز", 9), ("بومی شب", 9), ("بومی استراحت", 14), ("غیربومی روز", 14), ("غیربومی شب", 14), ("غیربومی استراحت", 14), ("حاضر", 9)],
                people.Select(m => People(jobs.TryGetValue(m.JobId, out var job) ? job.Name : Shamsi.Digits($"کد {m.JobId}"), [m])),
                people.Count == 0 ? [] : [People("جمع مستقیم", direct), People("جمع غیرمستقیم", people.FindAll(m => !direct.Contains(m))), People("جمع", people)])}
            """;
        var machinery = $"""
            <h2>ماشین‌آلات</h2>
            {Grid([("شرح", 40), ("فعال روز", 14), ("فعال شب", 14), ("آماده به کار", 16), ("در تعمیر", 16)],
                tools.Select(m => Machines(machines.TryGetValue(m.MachinId, out var machine) ? machine.Name : Shamsi.Digits($"کد {m.MachinId}"), [m])),
                tools.Count == 0 ? [] : [Machines("جمع", tools)])}
            """;
        var notes = $"""
            <h2>یادداشت‌ها</h2>
            <table class="notes">{Note("مسائل کارفرما", report.Comments.Client)}{Note("مسائل پیمانکار", report.Comments.Contractor)}{Note("ایمنی (HSE)", report.Comments.Hse)}</table>
            """;
        var content = part switch
        {
            OldMenu.Activities => activities,
            OldMenu.People => staff,
            OldMenu.Machines => machinery,
            OldMenu.Notes => notes,
            _ => $"""
                {activities}
                <div class="pair">
                <section style="flex:62">
                {staff}
                </section>
                <section style="flex:38">
                {machinery}
                </section>
                </div>
                {notes}
                """,
        };

        return $"""
            <h1>{Text(Title(report))}</h1>
            <table class="facts"><tr>{Fact("تاریخ", Shamsi.Long(report.ReportDate))}{Fact("شماره گزارش", report.ReportNo)}{Fact("شیفت کاری", weather.WorkShift)}{Fact("وضعیت هوا", weather.SiteStatus)}{Fact("کمینه دما", Shamsi.Digits($"{weather.TempMin}"))}{Fact("بیشینه دما", Shamsi.Digits($"{weather.TempMax}"))}</tr></table>
            {content}
            <table class="signs"><tr><td>تهیه‌کننده</td><td>تاییدکننده</td><td>کارفرما</td></tr></table>
            """;

        static string Fact(string name, string value) => $"<td><small>{name}</small>{Text(value)}</td>";
        static string Note(string name, string text) => $"<tr><th>{name}</th><td>{Text(text)}</td></tr>";
        static string[] People(string name, List<ManPower> m) => [name, Number(m.Sum(x => x.LocalDay)), Number(m.Sum(x => x.LocalNight)), Number(m.Sum(x => x.LocalRest)),
            Number(m.Sum(x => x.NonLocalDay)), Number(m.Sum(x => x.NonLocalNight)), Number(m.Sum(x => x.NonLocalRest)), Number(m.Sum(x => x.Present()))];
        static string[] Machines(string name, List<Machinery> m) => [name, Number(m.Sum(x => x.DayQty)), Number(m.Sum(x => x.NightQty)), Number(m.Sum(x => x.IdleQty)), Number(m.Sum(x => x.RepairQty))];
    }

    /// <summary>The rows hold what the screen shows, one text for each column of the register.</summary>
    public static string Table(Register register, string subtitle, List<string[]> displayRows, string? font = null) =>
        Page(register.Title, "landscape", font, $"""
            <h1>{Text(register.Title)}</h1>
            <p>{Text(subtitle)}</p>
            {Grid([("ردیف", 5), .. register.Columns.Select(c => (c.Title, Math.Max(c.Weight, 6)))], displayRows.Select((r, i) => (string[])[Number(i + 1), .. r]))}
            """);

    public static string Sheet(Sheet sheet, string? font = null) =>
        Page(sheet.Title, sheet.Columns.Length > 3 ? "landscape" : "portrait", font, $"""
            <h1>{Text(sheet.Title)}</h1>
            <p>{Text(sheet.Subtitle)}</p>
            {string.Concat(sheet.Facts.Chunk(3).Select(row => $"<table class=\"facts\"><tr>{string.Concat(row.Select(f => $"<td><small>{Text(f.Name)}</small>{Text(f.Value)}</td>"))}</tr></table>"))}
            {Grid(sheet.Columns, sheet.Rows, sheet.Sums)}
            {(sheet.Signs.Length == 0 ? "" : $"<table class=\"signs\"><tr>{string.Concat(sheet.Signs.Select(s => $"<td>{Text(s)}</td>"))}</tr></table>")}
            """, sheet.English);

    static string Text(string value) => WebUtility.HtmlEncode(value);
    static string Number(decimal value) => Shamsi.Digits(value.ToString("#,0.####"));

    static string Grid((string Title, int Weight)[] columns, IEnumerable<string[]> rows, IEnumerable<string[]>? sums = null)
    {
        var all = columns.Sum(c => c.Weight);
        var body = string.Concat(rows.Select(r => Line(r, "")));
        // Sums are ordinary rows, since a table footer would repeat on every page.
        return $"<table{(columns.Length > 12 ? " class=\"wide\"" : "")}><thead><tr>{string.Concat(columns.Select(c => FormattableString.Invariant($"<th style=\"width:{100.0 * c.Weight / all:0.##}%\">") + $"{Text(c.Title)}</th>"))}</tr></thead><tbody>"
            + (body == "" ? $"<tr><td colspan=\"{columns.Length}\">موردی ثبت نشده است.</td></tr>" : body) + string.Concat((sums ?? []).Select(r => Line(r, " class=\"sum\""))) + "</tbody></table>";

        static string Line(string[] cells, string kind) => $"<tr{kind}>{string.Concat(cells.Select(c => $"<td>{Text(c)}</td>"))}</tr>\n";
    }

    /// <summary>For a page that is not meant to be printed at once.</summary>
    public const string OnOpen = " onload=\"document.fonts.ready.then(() => window.print())\"";

    static string Page(string title, string orientation, string? font, string body, bool english = false) => $$"""
        <!DOCTYPE html>
        <html {{(english ? "lang=\"en\" dir=\"ltr\"" : "lang=\"fa\" dir=\"rtl\"")}}>
        <head>
        <meta charset="utf-8">
        <title>{{Text(title)}}</title>
        <style>
        {{(font == null ? "" : $"@font-face {{ font-family: Vazirmatn; src: url(data:font/ttf;base64,{font}); }}")}}
        @page { size: A4 {{orientation}}; margin: 12mm 10mm 14mm; @bottom-center { content: {{(english ? "counter(page) \" / \" counter(pages)" : "counter(page, persian) \" از \" counter(pages, persian)")}}; font: 8pt Tahoma, sans-serif; } }
        * { box-sizing: border-box; }
        body { margin: 0; font: 8pt/1.35 Vazirmatn, Tahoma, sans-serif; color: #000; background: #fff; }
        h1 { margin: 0 0 3mm; font-size: 14pt; text-align: center; }
        h2 { margin: 4mm 0 1mm; font-size: 10pt; break-after: avoid; }
        p { margin: 0 0 2mm; }
        table { width: 100%; border-collapse: collapse; table-layout: fixed; }
        thead { display: table-header-group; }
        tr { break-inside: avoid; }
        /* Latin codes inside a Persian page keep their own reading direction. */
        th, td { border: .5pt solid #000; padding: .6mm 1mm; text-align: start; vertical-align: top; overflow-wrap: anywhere; unicode-bidi: plaintext; }
        thead th, .sum td { border-width: 1pt .5pt; font-weight: bold; }
        .day + .day { break-before: page; }
        .wide { font-size: 7pt; }
        .facts small { display: block; font-size: 7.5pt; }
        .pair { display: flex; gap: 4mm; align-items: flex-start; }
        .pair section { min-width: 0; }
        .notes th { width: 28mm; }
        .notes td { white-space: pre-wrap; }
        .signs { margin-top: 5mm; break-inside: avoid; }
        .signs td { height: 24mm; text-align: center; }
        </style>
        </head>
        <body{{OnOpen}}>
        {{body}}
        </body>
        </html>
        """;
}
