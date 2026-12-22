using System.Globalization;

namespace ContractorApp.Core;

public enum Kind { Text, Int, Decimal, Date, Bool }

/// <summary>A column of a register. Ref names the table whose id is stored in an Int column. Side means that the value is kept in App_Owner, since the old table has no such column.</summary>
public record Col(string Name, string Title, int Weight = 10, Kind Kind = Kind.Text, int Size = 50, string? Ref = null, bool Required = false, bool Side = false);

/// <summary>
/// A table that is shown and edited as a plain list. Label is the SQL text other tables show for a row.
/// Source replaces the table name for a computed, read-only list.
/// Owner names the column that says which contractor a row belongs to: a name, an id in Tbl_Contractor, or the id of a row that has an owner itself.
/// </summary>
public record Register(string Module, string Title, string Name, string Id, Col[] Columns, string? Label = null, string? Source = null, bool RowVersion = true, string? Owner = null)
{
    public bool ReadOnly => Source != null;
    /// <summary>Contractors see and edit their own rows of these.</summary>
    public bool Open => Owner != null && Module != Registers.Base;
    /// <summary>The column a sort names, null for none. Only the columns listed here ever reach the query.</summary>
    public Col? SortColumn(string sort) => sort == "" ? null : Array.Find(Columns, c => c.Name == sort.TrimStart('-')) ?? throw new StoreException("این ستون وجود ندارد.");
    public int OwnerIndex => Array.FindIndex(Columns, c => c.Name == Owner);
}

/// <summary>Values travel as text: "" is empty, dates are yyyy-MM-dd, yes/no is 1/0, numbers use a point.</summary>
public class Row
{
    public int Id { get; set; }
    /// <summary>Changes with every edit, so an outdated copy is refused.</summary>
    public string Version { get; set; } = "";
    public string[] Values { get; set; } = [];
    /// <summary>Stays the same when the row travels between computers: the id for a row made in the office database, otherwise 32 hex digits.</summary>
    public string Key { get; set; } = "";
}

/// <summary>Id 0 adds a row, no values deletes it. Key is only for a row that was made on another computer.</summary>
public record RowChange(int Id, string Version, string[]? Values, string Key = "");
public record RowPage(List<Row> Rows, int Total);
public record Choice(int Id, string Label);

/// <summary>The only tables and columns the program ever reads or writes as registers.</summary>
public static class Registers
{
    public const int PageSize = 200;
    public const string Base = "اطلاعات پایه", Contractors = "Tbl_Contractor";

    static Col T(string name, string title, int weight = 10, int size = 50, bool required = false) => new(name, title, weight, Kind.Text, size, null, required);
    static Col N(string name, string title, int weight = 9) => new(name, title, weight, Kind.Int);
    static Col Q(string name, string title, int weight = 9) => new(name, title, weight, Kind.Decimal);
    static Col D(string name, string title, int weight = 10) => new(name, title, weight, Kind.Date);
    static Col B(string name, string title, int weight = 8) => new(name, title, weight, Kind.Bool);
    static Col R(string name, string title, string table, int weight = 14, bool required = false) => new(name, title, weight, Kind.Int, 0, table, required);

    static Col O() => new("Contractor", "پیمانکار", 12, Side: true);

    public static readonly Register[] All =
    [
        new("انبار", "موجودی", "Stock", "MatID",
            [T("Item", "کالا", 24), T("Size", "سایز"), T("Uom", "یکا", 8), Q("Received", "وارد شده"), Q("Lent", "تحویل شده"), Q("Returned", "برگشت شده"), Q("Stock", "موجودی")],
            Source: """
                (SELECT k.MatID, COALESCE(k.ItemFarsi, k.ItemName) Item, k.Size, k.Uom, ISNULL(i.Qty, 0) Received, ISNULL(b.Lent, 0) Lent, ISNULL(b.Returned, 0) Returned,
                    ISNULL(i.Qty, 0) - ISNULL(b.Lent, 0) + ISNULL(b.Returned, 0) Stock
                FROM dbo.Tbl_Kala k
                LEFT JOIN (SELECT KalaID, SUM(Qty) Qty FROM dbo.Tbl_WareHouseInput GROUP BY KalaID) i ON i.KalaID = k.MatID
                LEFT JOIN (SELECT MatID, SUM(BorrowQty) Lent, SUM(ReturnQty) Returned FROM dbo.Tbl_Borrow GROUP BY MatID) b ON b.MatID = k.MatID)
                """),
        new("انبار", "ورود کالا", "Tbl_WareHouseInput", "ID",
            [D("ReportDate", "تاریخ"), R("KalaID", "کالا", "Tbl_Kala", 22, true), Q("Qty", "مقدار"), T("BillOfNumber", "شماره بارنامه"), T("Vendor", "فروشنده"), T("Model", "مدل"),
             T("Discipline", "رشته"), T("UsePlace", "محل مصرف", 9, 10), T("Location", "محل انبار"), T("Remarks", "توضیحات", 16, 500), O()], Owner: "Contractor"),
        new("انبار", "تحویل و امانت", "Tbl_Borrow", "ID",
            [D("RepDate", "تاریخ"), T("RepNo", "شماره حواله"), R("MatID", "کالا", "Tbl_Kala", 20, true), Q("ReqQty", "درخواستی"), Q("BorrowQty", "تحویلی"), T("SubCon", "پیمانکار جزء"),
             R("ManBorrowID", "تحویل‌گیرنده", "Tbl_Person"), T("ManReqName", "درخواست‌کننده"), T("UseLocation", "محل مصرف"), D("ReturnDate", "تاریخ برگشت"), Q("ReturnQty", "برگشتی"),
             B("BorrowStatus", "تسویه"), T("Remarks", "توضیحات", 14, 200)], Owner: "SubCon"),
        new("انبار", "کالاها", "Tbl_Kala", "MatID",
            [T("ItemName", "نام انگلیسی", 14, required: true), T("ItemFarsi", "نام فارسی", 16), T("ItemCode", "کد"), T("Size", "سایز", 8), T("Uom", "یکا", 7), T("Category", "گروه"), T("Vendor", "فروشنده"),
             T("Model", "مدل"), T("TagNo", "تگ"), T("AmvalNo", "شماره اموال"), T("Location", "محل انبار"), B("ProjectControl", "کنترل پروژه"), T("TechDesc", "شرح فنی", 14, 200), T("Remarks", "توضیحات", 14, 500)],
            "CONCAT(COALESCE(t.ItemFarsi, t.ItemName), N' ' + t.Size, N' ' + t.ItemCode)"),

        new("صورت‌وضعیت", "صورت‌وضعیت‌ها", "Tbl_InvoiceInformation", "InvID",
            [T("InvoiceNo", "شماره", 7, required: true), T("InvoiceTitle", "عنوان", 26, 500), D("InvoiceDate", "تاریخ"), D("FromDate", "از تاریخ"), D("ToDate", "تا تاریخ"), T("ContractNo", "شماره قرارداد", 13),
             T("ContractPrice", "مبلغ قرارداد", 13), T("ContractAddedPrice", "مبلغ الحاقیه"), T("RefrenceNo", "شماره عطف"), T("ContractDuration", "مدت", 6), T("StartDate", "شروع به کار", 10, 11), T("ContractAddedDate", "تمدید تا"), T("Remark", "توضیحات"), O()],
            "CONCAT(t.InvoiceNo, N' ' + t.ContractNo)", Owner: "Contractor"),
        new("صورت‌وضعیت", "ردیف‌های صورت‌وضعیت", "Tbl_InvoiceCivil", "ID",
            [R("InvoiceID", "صورت‌وضعیت", "Tbl_InvoiceInformation", 14, true), R("BoqID", "ردیف متره", "Tbl_InvoiceCivilBOQ", 30, true), Q("InvoiceQty", "مقدار"), T("Remark", "توضیحات", 20, 500)], Owner: "InvoiceID"),
        new("صورت‌وضعیت", "متره", "Tbl_InvoiceCivilBOQ", "BoqID",
            [T("BoqNo", "شماره متره", 8), D("BoqDate", "تاریخ"), T("BoqRev", "بازنگری", 7, 10), T("Unit", "واحد", 7), T("TagNo", "تگ"), T("Eleman", "المان"), R("InvoiceCode", "ردیف فهرست بها", "Tbl_InvoiceDesc", 28),
             Q("Qty", "مقدار"), T("Remark", "توضیحات", 14, 500), O()],
            "CONCAT(t.BoqNo COLLATE DATABASE_DEFAULT, N' ' + t.Unit COLLATE DATABASE_DEFAULT, N' ' + t.TagNo COLLATE DATABASE_DEFAULT, N' ' + t.Eleman COLLATE DATABASE_DEFAULT)", Owner: "Contractor"),
        new("صورت‌وضعیت", "فهرست بها", "Tbl_InvoiceDesc", "InvoiceDescID",
            [T("ItemCode", "کد", 7), T("ItemDescSummry", "خلاصه شرح", 18, 500), T("ItemDesc", "شرح", 32, 500), T("ChapterName", "فصل", 16, 1000), T("ChapterCode", "کد فصل", 7), T("Discipline", "رشته"),
             T("DisciplineCode", "کد رشته", 7), T("UOM", "یکا", 7), Q("ContractQty", "مقدار قرارداد"), T("ContractPrice", "بهای واحد"), T("Remark", "توضیحات", 10, 500)],
            "CONCAT(t.ItemCode, N' ' + LEFT(t.ItemDescSummry, 60))"),
        new("صورت‌وضعیت", "تگ‌های سیویل", "Tbl_CivilTag", "TagID",
            [T("Unit", "واحد", 8), T("TagNo", "تگ", 14), T("Eleman", "المان", 14), T("Remark", "توضیحات", 20)]),

        new("پایپینگ", "خطوط", "Tbl_Line", "LineID",
            [T("IsoNo", "شماره ایزومتریک", 24), T("Unit", "واحد", 7, 10), T("Scope", "محدوده", 7), T("PipingClass", "کلاس", 8), T("IsoRev", "بازنگری", 8), T("Fluid", "سیال", 7), T("DsPress", "فشار طراحی", 8),
             T("DsTemp", "دمای طراحی", 8), T("OpPress", "فشار کاری", 8), T("OpTemp", "دمای کاری", 8), T("PidNo", "P&ID"), T("PaintSystem", "رنگ", 7), T("InsulationClass", "عایق", 7), T("NDT", "NDT", 6), T("PWHT", "PWHT", 6),
             T("ShtsNo", "تعداد برگ", 7), T("LineRef", "مرجع", 7)],
            "t.IsoNo"),
        new("پایپینگ", "برگ‌ها", "Tbl_Sheet", "ShtID",
            [R("LineID", "خط", "Tbl_Line", 30, true), T("Sht", "برگ"), T("Shts", "از")],
            "(SELECT CONCAT(l.IsoNo, N' / ', t.Sht) FROM dbo.Tbl_Line l WHERE l.LineID = t.LineID)"),
        new("پایپینگ", "جوینت‌ها", "Tbl_Joint", "JointID",
            [R("ShtID", "خط و برگ", "Tbl_Sheet", 24, true), T("JointNo", "شماره", 7), T("JointType", "نوع", 9), T("JointStatus", "وضعیت", 8), R("SizeID", "سایز", "Tbl_Size", 7), T("Sch", "Sch", 6), T("Thk", "ضخامت", 7),
             R("JointClass", "کلاس", "Tbl_PipingClass", 8), T("SF", "S/F", 5), T("HeatNoLeft", "ذوب چپ", 8), T("HeatNoRight", "ذوب راست", 8), R("TestPkgNo", "بسته تست", "Tbl_TestPKG", 11), T("TieIN", "Tie-in", 6),
             T("System", "سیستم", 8), T("SubSystem", "زیرسیستم", 8)],
            "(SELECT CONCAT(l.IsoNo, N' / ', s.Sht, N' / ', t.JointNo) FROM dbo.Tbl_Sheet s JOIN dbo.Tbl_Line l ON l.LineID = s.LineID WHERE s.ShtID = t.ShtID)"),
        new("پایپینگ", "فیت‌آپ", "Tbl_Fitup", "FitupID",
            [R("JointID", "جوینت", "Tbl_Joint", 26, true), R("SubContractorID", "پیمانکار", "Tbl_Contractor", 10), T("ReportNoF", "شماره گزارش", 18), D("ReportDateF", "تاریخ"), T("ResultF", "نتیجه", 7), T("RemarkF", "توضیحات", 14)], Owner: "SubContractorID"),
        new("پایپینگ", "جوش", "Tbl_Weld", "WeldID",
            [R("JointID", "جوینت", "Tbl_Joint", 26, true), R("SubContractorID", "پیمانکار", "Tbl_Contractor", 10), T("WpsNo", "WPS", 8), R("GTAW1", "GTAW 1", "Tbl_Welder", 8), R("GTAW2", "GTAW 2", "Tbl_Welder", 8),
             R("SMAW1", "SMAW 1", "Tbl_Welder", 8), R("SMAW2", "SMAW 2", "Tbl_Welder", 8), T("ReportNoW", "شماره گزارش", 18), D("ReportDateW", "تاریخ"), T("ResultW", "نتیجه", 7), T("Production", "تولید", 7), T("RemarkW", "توضیحات", 12)], Owner: "SubContractorID"),
        new("پایپینگ", "بسته‌های تست", "Tbl_TestPKG", "TpkgID",
            [T("TpkgNo", "شماره", 16), T("TpkgUnit", "واحد", 7), T("Medium", "سیال تست"), T("TestType", "نوع تست"), T("TestPressure", "فشار تست"), T("TestFluid", "سیال خط")],
            "t.TpkgNo", RowVersion: false),
        new("پایپینگ", "جوشکاران", "Tbl_Welder", "WelderID",
            [T("WelderName", "نام", 20), T("WelderStamp", "کد جوشکار"), T("WelderStatus", "وضعیت"), O()], "CONCAT(t.WelderStamp, N' ' + t.WelderName)", Owner: "Contractor"),
        new("پایپینگ", "کلاس‌ها", "Tbl_PipingClass", "ClassID",
            [T("PipingClass", "کلاس"), T("Material", "متریال", 14), T("NdtClass", "کلاس NDT"), T("RT", "RT", 6), T("PT", "PT", 6), T("MT", "MT", 6), T("UT", "UT", 6), T("PWHT", "PWHT", 6)], "t.PipingClass"),
        new("پایپینگ", "سایزها", "Tbl_Size", "SizeID", [Q("Size", "اینچ"), T("SizeTxt", "نمایش"), T("SizeNB", "NB")], "t.SizeTxt"),

        new("مدارک", "نقشه‌ها و مدارک", "Tbl_DCC", "DccID",
            [T("DwgNo", "شماره مدرک", 18, 200), T("Title", "عنوان", 26, 500), T("Rev", "بازنگری", 7), T("Status", "وضعیت", 8), T("Category", "دسته"), T("Unit", "واحد", 7), T("Disipline", "رشته"), T("SubCon", "پیمانکار جزء"),
             T("Sub", "بخش", 8), T("Activity", "فعالیت"), T("TagNo", "تگ"), T("RecNo", "شماره دریافت"), T("Pile", "شمع", 7), T("LinkAddress", "نشانی فایل", 14, 500), T("Remark", "توضیحات", 12, 500)], Owner: "SubCon"),

        new(Base, "پیمانکاران", "Tbl_Contractor", "ConID",
            [T("ConName", "نام", 20), T("ConDisipline", "رشته", 14), T("ConInvoiceNo", "شماره صورت‌وضعیت", 14)], "t.ConName"),
        new(Base, "عناوین شغلی", "Tbl_JobTitle", "JobID",
            [T("JobTitleFA", "عنوان فارسی", 18, 100), T("JobTitleEN", "عنوان انگلیسی", 18, 100), T("Department", "بخش", 16), T("DirectIndirect", "Direct / Indirect", 10, 10), T("SortDep", "ترتیب بخش", 7, 3), T("SortJob", "ترتیب", 7, 3), T("Remark", "توضیحات", 14, 100)]),
        new(Base, "ماشین‌آلات", "Tbl_Machin", "ID",
            [T("MachinFA", "نام فارسی", 18), T("MachinEN", "نام انگلیسی", 18), T("Department", "گروه", 12), T("LeftRightReport", "ستون چاپ (L/R)", 9, 1), T("SortNo", "ترتیب", 7, 3), T("Remark", "توضیحات", 14, 100)]),
        new(Base, "افراد", "Tbl_Person", "PersonID",
            [T("Name", "نام"), T("Family", "نام خانوادگی", 14), T("CodeMelli", "کد ملی", 10, 10), T("PersonalCode", "کد پرسنلی"), T("Job", "شغل", 12), T("Department", "بخش"), T("Company", "شرکت"), T("LocalStatus", "بومی / غیربومی"),
             T("RoleType", "نقش"), D("EmployDate", "تاریخ استخدام")],
            "CONCAT(t.Name, N' ' + t.Family, N' ' + t.PersonalCode)", Owner: "Company"),
        new(Base, "نیروی موقت", "Tbl_TempManpower", "ID",
            [T("JobTitle", "عنوان شغلی", 20), N("LocalDay", "بومی روز"), N("LocalNight", "بومی شب"), N("LocalRest", "بومی استراحت"), N("NonLocalDay", "غیربومی روز"), N("NonLocalNight", "غیربومی شب"), N("NonLocalRest", "غیربومی استراحت")],
            RowVersion: false),
        new(Base, "واحدها", "Tbl_Unit", "ID", [T("UnitName", "نام"), T("UnitDesc", "شرح", 24, 200), T("Remark", "توضیحات", 24, 200)]),
        new(Base, "یکاها", "Tbl_UOM", "ID", [T("UnitFa", "فارسی"), T("UnitEn", "انگلیسی"), T("UnitDesc", "شرح", 24)]),
    ];

    /// <summary>Lists the open registers point at that belong to nobody, such as the goods and the price list. Contractors may pick from them.</summary>
    public static readonly string[] Shared = [.. All.Where(r => r.Open).SelectMany(r => r.Columns).Select(c => c.Ref).OfType<string>().Distinct().Where(t => Find(t).Owner == null)];

    public static Register Find(string name) => All.FirstOrDefault(r => r.Name == name) ?? throw new StoreException("این فهرست وجود ندارد.");

    /// <summary>Puts saved values under the columns of this version, so that a file made before a column was added stays readable.</summary>
    public static string[] Align(Register register, string[]? names, string[] values) => names == null || values == null || names.Length != values.Length ? values!
        : [.. register.Columns.Select(c => Array.IndexOf(names, c.Name) is >= 0 and var i ? values[i] : "")];

    /// <summary>Turns the text form into a database value, null for empty.</summary>
    public static bool TryParse(Col col, string text, out object? value)
    {
        value = null;
        if (text == "") return true;
        switch (col.Kind)
        {
            case Kind.Int when int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i): value = i; return true;
            case Kind.Decimal when decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d) && Math.Abs(d) < 10_000_000 && decimal.Round(d, 2) == d: value = d; return true;
            case Kind.Date when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date): value = date; return true;
            case Kind.Bool when text is "0" or "1": value = text == "1"; return true;
            case Kind.Text when text.Length <= col.Size: value = text; return true;
            default: return false;
        }
    }

    public static List<string> Validate(Register register, List<RowChange> changes)
    {
        var errors = new List<string>();
        if (register.ReadOnly) errors.Add("این فهرست محاسبه می‌شود و قابل ویرایش نیست.");
        if (changes.Contains(null!)) return ["ردیف خالی پذیرفته نیست."];
        if (changes.Count > Rules.MaxLines) return [Shamsi.Digits($"در یک ذخیره بیشتر از {Rules.MaxLines} ردیف پذیرفته نیست.")];
        foreach (var values in changes.Where(c => c.Values != null).Select(c => c.Values!))
        {
            if (values.Length != register.Columns.Length || values.Contains(null)) { errors.Add("تعداد ستون‌ها درست نیست."); continue; }
            foreach (var (col, value) in register.Columns.Zip(values))
                if (!TryParse(col, value, out _)) errors.Add($"مقدار «{value}» برای «{col.Title}» پذیرفته نیست.");
                else if (col.Required && value.Trim() == "") errors.Add($"«{col.Title}» را وارد کنید.");
        }
        return errors.Distinct().ToList();
    }
}
