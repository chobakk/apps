namespace ContractorApp.Core;

public enum MenuKind { Button, Label, Text, From, To, Tick, Filter, Number, Clear }
/// <summary>Page goes to a place in the app, Tab brings up another tab of the menu, Day prints a part of the chosen daily report, Print and Excel make the list of the chosen period.</summary>
public enum MenuDoes { Nothing, Page, Tab, People, Day, Print, Excel }

/// <summary>
/// One thing on a tab of the main menu, at its place in the window of the old program in pixels.
/// Part is the part of the app it needs, as in Access. Place is a list, a tab of the daily report by its number, a tab of the menu, or what to print.
/// </summary>
public record MenuEntry(string Text, int X, int Y, int Width, MenuDoes Does = MenuDoes.Nothing, string Part = "", string Place = "", MenuKind Kind = MenuKind.Button);

/// <summary>Department is who sees the tab in the old program.</summary>
public record MenuTab(string Title, string Department, params MenuEntry[] Items);

/// <summary>The main menu, as in the old program: the same tabs, buttons, order and places. Names keep its spelling mistakes on purpose. A button without Does did nothing there and has no page here either.</summary>
public static class OldMenu
{
    public const string Activities = "0", People = "1", Machines = "2", Notes = "3", Materials = "materials", All = "all";
    const string Store = "انبار", Invoices = "صورت‌وضعیت", Piping = "پایپینگ", Documents = "مدارک", Everything = "Administration";

    static MenuEntry Go(string text, int x, int y, int width, string part, string place) => new(text, x, y, width, MenuDoes.Page, part, place);
    static MenuEntry Print(string text, int x, int y, int width, string place, string part = Access.Daily) => new(text, x, y, width, MenuDoes.Day, part, place);
    static MenuEntry Jump(string tab, int y) => new(tab, 20, y, 192, MenuDoes.Tab, Place: tab);
    static MenuEntry Of(MenuKind kind, int x, int y, int width, string text = "") => new(text, x, y, width, Kind: kind);

    public static readonly MenuTab[] Tabs =
    [
        new("Admin", Everything, new MenuEntry("Users Edit", 25, 21, 192, MenuDoes.People), Go("Civil Invoice", 25, 53, 192, Invoices, "Tbl_InvoiceInformation")),
        new("CivilTO", "CivilTO",
            Go("Tag Define", 25, 21, 192, Invoices, "Tbl_CivilTag"), Go("BOQ", 25, 50, 192, Invoices, "Tbl_InvoiceCivilBOQ"), Go("Narrative", 25, 79, 192, Access.Daily, Activities),
            Go("Narrative Report", 25, 109, 192, Access.Printouts, ""), Go("MIV", 25, 138, 192, Store, "Tbl_Borrow")),
        // Fitup, Weld, New TP and Joint Details did nothing in the old program; this one has the lists.
        new("CivilQC", "CivilQC",
            Go("Fitup", 14, 4, 96, Piping, "Tbl_Fitup"), Go("Weld", 113, 4, 96, Piping, "Tbl_Weld"), new("RT", 213, 4, 96), new("UT", 313, 4, 96), new("PT", 413, 4, 96),
            Of(MenuKind.Label, 517, 4, 242, "Test Package No No"), Of(MenuKind.Text, 517, 28, 244, "Test Package No"), Of(MenuKind.Label, 769, 4, 130, "Report Print Preview"), new("Print Preveiw", 765, 28, 124)),
        new("PipingTO", "PipingTO", new MenuEntry("Support Hoint Details", 14, 3, 144)),
        new("PipingQC", "PipingQC",
            Go("New TP", 14, 3, 96, Piping, "Tbl_TestPKG"), new("Add Joint TP", 113, 3, 96), new("Add Supp TP", 213, 3, 96), new("Fin & Result", 313, 3, 96), new("Print TP", 413, 3, 96),
            Go("Joint Details", 513, 3, 96, Piping, "Tbl_Joint"), new("TP Status", 613, 3, 96), new("Reporting", 713, 3, 96)),
        new("Planning", "Planning",
            Go("Report Comment", 20, 21, 192, Access.Daily, Notes), Go("Narrative", 20, 53, 192, Access.Daily, Activities), Go("General Information & HSE", 20, 85, 192, Access.Daily, Notes),
            Jump("Machinery", 117), Jump("Warehouse", 149), Jump("Manpower", 181),
            Of(MenuKind.Label, 280, 9, 242, "Daily Report No."), Of(MenuKind.Number, 280, 33, 244, "Daily Report No."), Of(MenuKind.Label, 532, 9, 130, "Report Print Preview"), Print("Print Preveiw", 528, 33, 124, All),
            Print("General", 280, 69, 120, Notes), Print("Narrative", 404, 69, 120, Activities), Print("Manpower", 280, 97, 120, People), Print("Machinery", 404, 97, 120, Machines),
            Print("Material", 280, 125, 120, Materials, Store), new("PMS", 404, 125, 120)),
        new("DCC", "Dcc", Go("DATA", 20, 21, 192, Documents, "Tbl_DCC"), new("TQ", 20, 56, 192), new("MOM", 20, 89, 192)),
        new("Warehouse", "WareHouse",
            Go("تعریف کالای جدید", 20, 21, 132, Store, "Tbl_Kala"), Go("ورود کالا به انبار", 20, 53, 132, Store, "Tbl_WareHouseInput"), Go("MIV تایید", 20, 82, 132, Store, "Tbl_Borrow"),
            Of(MenuKind.Label, 232, 13, 67, "Date From"), Of(MenuKind.From, 299, 13, 96, "Date From"), Of(MenuKind.Label, 232, 37, 67, "Date To"), Of(MenuKind.To, 299, 37, 96, "Date To"),
            new("Print Preview", 404, 13, 192, MenuDoes.Print, Store, Materials), new("Excel", 604, 13, 60, MenuDoes.Excel, Store, Materials),
            Of(MenuKind.Label, 232, 69, 384, "Select Option to Display in the Report"), Of(MenuKind.Clear, 620, 69, 27), Of(MenuKind.Tick, 232, 101, 70, "Material"), new("", 304, 101, 343, Place: Materials, Kind: MenuKind.Filter)),
        new("Machinery", "Machinery",
            Go("گزارش روزانه ماشین آلات", 18, 21, 158, Access.Daily, Machines),
            Of(MenuKind.Label, 228, 21, 67, "Date From"), Of(MenuKind.From, 295, 21, 96, "Date From"), Of(MenuKind.Label, 228, 45, 67, "Date To"), Of(MenuKind.To, 295, 45, 96, "Date To"),
            new("Print Preview", 416, 21, 220, MenuDoes.Print, Access.Daily, Machines),
            Of(MenuKind.Label, 228, 77, 384, "Select Option to Display in the Report"), Of(MenuKind.Clear, 616, 77, 27), Of(MenuKind.Tick, 228, 109, 80, "Machin"), new("", 312, 109, 331, Place: Machines, Kind: MenuKind.Filter)),
        new("Manpower", "HumanResource", Go("گزارش روزانه نیروی انسانی", 18, 21, 158, Access.Daily, People)),
        // The backup button named a database that the company does not have, so it never made one.
        new("Setting", Everything, Of(MenuKind.Label, 17, 0, 33, "Path:"), Of(MenuKind.Text, 53, 0, 336, "Path"), new("Browse", 393, 0, 96), new("Backup", 493, 0, 96)),
        new("IndexDCC", "", Go("Index", 20, 13, 158, Documents, "Tbl_DCC")),
    ];

    /// <summary>The list behind Print and Excel, and behind the materials of one day.</summary>
    public static ReportKind Report(string place) => place == Materials ? Reports.All[2] : Reports.All[1];

    /// <summary>The tab a button of the menu brings up.</summary>
    public static MenuTab Target(MenuEntry item) => Tabs.Single(t => t.Title == item.Place);

    static bool Sees(string department, MenuTab tab) => new[] { "", department }.Contains(tab.Department, StringComparer.OrdinalIgnoreCase) || department.Equals(Everything, StringComparison.OrdinalIgnoreCase);

    /// <summary>The access manager comes first. Someone it says nothing about gets what the old program gave the department: only what the tabs lead to, and the index only to look at.</summary>
    public static Lookups Limit(Lookups lookups)
    {
        if (lookups.Rights != null || lookups.Department == "" || lookups.Department.Equals(Everything, StringComparison.OrdinalIgnoreCase)) return lookups;
        var tabs = Tabs.Where(t => Sees(lookups.Department, t)).ToList();
        tabs.AddRange(tabs.SelectMany(t => t.Items).Where(i => i.Does == MenuDoes.Tab).Select(Target).ToList());
        var items = tabs.Where(t => t.Department != "").SelectMany(t => t.Items).Where(i => i.Part != "").ToList();
        var rights = items.Select(i => i.Part).Distinct().ToDictionary(p => p, _ => 2);
        foreach (var part in tabs.SelectMany(t => t.Items).Select(i => i.Part).Where(p => p != "")) rights.TryAdd(part, 1);
        return lookups with { Rights = rights, Places = [.. tabs.SelectMany(t => t.Items).Where(i => i.Does == MenuDoes.Page).Select(i => i.Place), .. rights.ContainsKey(Store) ? ["Stock"] : Array.Empty<string>()] };
    }

    public static bool May(Lookups lookups, MenuEntry item) => item.Does switch
    {
        MenuDoes.Nothing => false,
        MenuDoes.People => lookups.Office,
        MenuDoes.Tab => Target(item).Items.Any(i => May(lookups, i)),
        _ when Access.Level(lookups.Rights, item.Part) == 0 => false,
        // Sums over everybody, and lists without rows of a contractor.
        _ when item.Place == Materials => lookups.Office,
        _ => lookups.Office || Registers.All.FirstOrDefault(r => r.Name == item.Place)?.Open != false,
    };

    /// <summary>The tabs of the department. Without one, as for contractors, those that hold something for this person; the server's administrator has them all. Opened are those a button has brought up.</summary>
    public static IEnumerable<MenuTab> For(Lookups lookups, params IEnumerable<MenuTab> opened) => Tabs.Where(t => opened.Contains(t) || (lookups.Department != "" ? Sees(lookups.Department, t) : lookups is { Office: true, Rights: null } || t.Items.Any(i => May(lookups, i))));
}
