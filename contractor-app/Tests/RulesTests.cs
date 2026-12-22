using ContractorApp.Core;

public class RulesTests
{
    static DailyReport Valid() => new() { ReportDate = new(2026, 1, 1), ReportNo = "DR-1", Narratives = [new() { Activity = "بتن‌ریزی", Qty = 3 }], ManPower = [new() { JobId = 1, LocalDay = 2 }] };

    [Fact]
    public void Valid_report_passes() => Assert.Empty(Rules.Validate(Valid()));

    public static TheoryData<Action<DailyReport>> Broken => new(
        r => r.ReportNo = " ",
        r => r.ReportDate = new(1405, 1, 1),
        r => r.Narratives.Add(null!),
        r => r.ManPower = [.. Enumerable.Repeat(r.ManPower[0], Rules.MaxLines + 1)],
        r => r.ManPower[0].SubContractor = new string('x', 51),
        r => r.ReportNo = new string('x', 21),
        r => (r.Weather.TempMin, r.Weather.TempMax) = (20, 5),
        r => r.Weather.TempMax = 61,
        r => r.Narratives[0].Activity = "",
        r => r.Narratives[0].Qty = -1,
        r => r.Narratives[0].Qty = 1.234m,
        r => r.Narratives[0].Tag = new string('x', 51),
        r => r.ManPower[0].LocalDay = -1,
        r => r.Comments.Hse = new string('x', 501));

    [Theory, MemberData(nameof(Broken), DisableDiscoveryEnumeration = true)]
    public void Each_broken_rule_is_reported_once(Action<DailyReport> damage)
    {
        var report = Valid();
        damage(report);
        Assert.Single(Rules.Validate(report));
    }

    [Theory]
    [InlineData(11, "A-B-0101")]
    [InlineData(5, "A-B-0095")]
    [InlineData(-95, "")]
    [InlineData(4, "A-B-0094")]
    public void Number_follows_the_date(int day, string number)
    {
        DateOnly Day(int d) => new DateOnly(2026, 1, 1).AddDays(d);
        // Day 6 also has an old number on one line and day 8 a wrong one on all; days 4 and 5 are missing.
        Assert.Equal(number, Rules.NumberFor(Day(day), [(Day(1), "A-B-0091", 3), (Day(2), "A-B-0092", 3), (Day(3), "A-B-0093", 1), (Day(6), "A-B-0050", 1), (Day(6), "A-B-0096", 9), (Day(7), "A-B-۰۰۹۷", 1), (Day(8), "A-B-0011", 5), (Day(9), "A-B-0099", 1), (Day(10), "A-B-0100", 1)]));
    }

    [Fact]
    public void First_number_is_typed_and_a_text_without_digits_is_passed_over()
    {
        Assert.Equal("", Rules.NumberFor(new(2026, 1, 2), [(new(2026, 1, 1), "none", 1)]));
        Assert.Equal("100", Rules.NumberFor(new(2026, 1, 2), [(new(2026, 1, 1), "99", 1)]));
    }

    [Fact]
    public void Fill_adds_missing_codes_and_keeps_unknown_and_repeated_ones()
    {
        List<ManPower> lines = [new() { JobId = 99, LocalDay = 1 }, new() { JobId = 2, LocalDay = 3 }, new() { JobId = 2, LocalDay = 4 }];
        var filled = Rules.Fill(lines, [1, 2], m => m.JobId, id => new ManPower { JobId = id });
        Assert.Equal([(1, 0), (2, 3), (2, 4), (99, 1)], filled.Select(m => (m.JobId, m.LocalDay)));
    }

    [Fact]
    public void A_copied_activity_is_a_new_row()
    {
        var first = new Narrative { Id = 7, Activity = "x", Qty = 2 };
        var copy = first.Copy();
        Assert.Equal((0, "x", 2m, 7), (copy.Id, copy.Activity, copy.Qty, first.Id));
    }
}
