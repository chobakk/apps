using ContractorApp.Core;

public class PrintTests
{
    static readonly Lookups Lists = new([new(1, "بتن‌ریز", "ابنیه", true), new(2, "نگهبان", "پشتیبانی", false)], [new(1, "لودر", "خاکی")], [], []);
    static readonly DateOnly Day = new(2026, 12, 22);
    const string Attack = "<script>alert(1)</script>";

    [Fact]
    public void Values_are_encoded()
    {
        var report = Print.Report([new()
        {
            ReportDate = Day, ReportNo = Attack, Weather = new() { SiteStatus = Attack }, Narratives = [new() { Activity = Attack }], ManPower = [new() { JobId = 5, LocalDay = 1 }],
            Machinery = [new() { MachinId = 5, DayQty = 1 }], Comments = new() { Hse = Attack },
        }], Lists with { JobTitles = [new(5, Attack, "", true)], Machines = [new(5, Attack, "")] });
        var register = Registers.Find("Tbl_Size");
        var table = Print.Table(register, Attack, [[Attack, "", ""]]);
        Assert.All([report, table], html => Assert.DoesNotContain("<script", html));
        Assert.Equal(8, report.Split("&lt;script&gt;").Length - 1);
        Assert.Equal(2, table.Split("&lt;script&gt;").Length - 1);
    }

    [Fact]
    public void Manpower_and_machinery_are_summed_and_idle_lines_left_out()
    {
        var html = Print.Report([new()
        {
            ReportDate = Day,
            ManPower = [new() { JobId = 1, LocalDay = 1000, LocalNight = 2, NonLocalRest = 4 }, new() { JobId = 2, NonLocalDay = 3 }, new() { JobId = 99, LocalRest = 1 }, new() { JobId = 98 }],
            Machinery = [new() { MachinId = 1, DayQty = 2, RepairQty = 1 }, new() { MachinId = 7, NightQty = 5 }],
        }], Lists);
        Assert.Contains(Sum("جمع مستقیم", "۱,۰۰۰", "۲", "۰", "۰", "۰", "۴", "۱,۰۰۲"), html);
        Assert.Contains(Sum("جمع غیرمستقیم", "۰", "۰", "۱", "۳", "۰", "۰", "۳"), html);
        Assert.Contains(Sum("جمع", "۱,۰۰۰", "۲", "۱", "۳", "۰", "۴", "۱,۰۰۵"), html);
        Assert.Contains(Sum("جمع", "۲", "۵", "۰", "۱"), html);
        Assert.Contains("کد ۹۹", html);
        Assert.DoesNotContain("کد ۹۸", html);
    }

    static string Sum(params string[] cells) => $"<tr class=\"sum\">{string.Concat(cells.Select(c => $"<td>{c}</td>"))}</tr>";

    [Fact]
    public void Empty_report_and_table_still_make_a_page()
    {
        Assert.All([Print.Report([new() { ReportDate = Day }], new([], [], [], [])), Print.Table(Registers.Find("Tbl_Line"), "", [])], html =>
        {
            Assert.EndsWith("</html>", html.TrimEnd());
            Assert.Contains("موردی ثبت نشده است.", html);
            Assert.DoesNotContain("class=\"sum\"", html);
        });
    }
}
