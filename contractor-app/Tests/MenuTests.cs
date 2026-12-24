using ContractorApp.Core;

public class MenuTests
{
    static readonly Lookups Office = new([], [], [], []) { Office = true };
    static string[] Tabs(Lookups lookups) => [.. OldMenu.For(OldMenu.Limit(lookups)).Select(t => t.Title)];

    [Theory]
    [InlineData("CivilTO", "CivilTO")]
    [InlineData("Planning", "Planning")]
    [InlineData("Dcc", "DCC")]
    [InlineData("WareHouse", "Warehouse")]
    [InlineData("Machinery", "Machinery")]
    [InlineData("HumanResource", "Manpower")]
    public void A_department_sees_its_own_tab_and_the_index(string department, string tab) => Assert.Equal([tab, "IndexDCC"], Tabs(Office with { Department = department }));

    [Fact]
    public void Administration_sees_all_and_an_unknown_department_only_the_index()
    {
        string[] all = ["Admin", "CivilTO", "CivilQC", "PipingTO", "PipingQC", "Planning", "DCC", "Warehouse", "Machinery", "Manpower", "Setting", "IndexDCC"];
        Assert.Equal(all, Tabs(Office with { Department = "Administration" }));
        Assert.Equal(all, Tabs(Office));
        Assert.Equal(["IndexDCC"], Tabs(Office with { Department = "SoftWareDeveloper" }));
    }

    [Fact]
    public void A_department_reaches_only_what_its_tabs_lead_to()
    {
        var store = OldMenu.Limit(Office with { Department = "WareHouse" });
        Assert.Equal((2, 1, 0), (Access.Level(store.Rights, "انبار"), Access.Level(store.Rights, "مدارک"), Access.Level(store.Rights, Access.Daily)));
        var civil = OldMenu.Limit(Office with { Department = "CivilTO" });
        Assert.True(civil.Has("Tbl_InvoiceCivilBOQ"));
        Assert.False(civil.Has("Tbl_InvoiceInformation"));
        // Rights from the access manager win.
        var given = Office with { Department = "WareHouse", Rights = new() { [Access.Daily] = 2 } };
        Assert.Same(given, OldMenu.Limit(given));
        Assert.Equal(["Warehouse", "IndexDCC"], Tabs(given));
        Assert.All(OldMenu.Tabs.Single(t => t.Title == "Warehouse").Items, i => Assert.False(OldMenu.May(given, i)));
    }

    [Fact]
    public void Planning_brings_up_three_more_tabs_and_may_use_them()
    {
        var planning = OldMenu.Limit(Office with { Department = "Planning" });
        var opened = OldMenu.Tabs.Single(t => t.Title == "Planning").Items.Where(i => i.Does == MenuDoes.Tab).Select(OldMenu.Target).ToList();
        Assert.Equal(["Planning", "Warehouse", "Machinery", "Manpower", "IndexDCC"], OldMenu.For(planning, opened).Select(t => t.Title));
        Assert.All(opened.SelectMany(t => t.Items).Where(i => i.Does != MenuDoes.Nothing), i => Assert.True(OldMenu.May(planning, i)));
        Assert.True(planning.Has("Tbl_Kala"));
    }

    [Fact]
    public void A_contractor_sees_the_tabs_with_their_own_lists()
    {
        var own = Office with { Office = false };
        Assert.DoesNotContain("PipingTO", Tabs(own));
        Assert.DoesNotContain("Setting", Tabs(own));
        Assert.False(OldMenu.May(own, OldMenu.Tabs[0].Items[0]));
    }

    [Fact]
    public void Every_button_leads_to_something_that_exists()
    {
        foreach (var item in OldMenu.Tabs.SelectMany(t => t.Items).Where(i => i.Does == MenuDoes.Page && i.Place != ""))
            if (item.Part == Access.Daily) Assert.InRange(int.Parse(item.Place), 0, 3);
            else Assert.Equal(item.Part, Registers.Find(item.Place).Module);
    }

    [Fact]
    public void The_choice_of_a_report_is_from_the_list_it_prints()
    {
        foreach (var tab in OldMenu.Tabs.Where(t => t.Items.Any(i => i.Kind == MenuKind.Filter)))
            Assert.Single(tab.Items.Where(i => i.Kind == MenuKind.Filter || i.Does is MenuDoes.Print or MenuDoes.Excel).Select(i => i.Place).Distinct());
    }

    [Fact]
    public void A_part_of_the_daily_report_prints_alone()
    {
        DailyReport report = new() { ReportDate = new(2026, 12, 22), Narratives = [new() { Activity = "work" }], Comments = new() { Hse = "helmet" } };
        var html = Print.Report([report], Office, part: OldMenu.Activities);
        Assert.Contains("work", html);
        Assert.DoesNotContain("helmet", html);
        Assert.Contains("helmet", Print.Report([report], Office));
    }
}
