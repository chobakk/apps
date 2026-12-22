namespace ContractorApp.Core;

/// <summary>Made-up data for a look around, kept in memory and lost on exit.</summary>
public class SampleStore : LocalStore
{
    static readonly Lookups Lists = new(
        [
            new(1, "سرپرست کارگاه", "مدیریت", false), new(2, "مهندس اجرا", "فنی", false), new(3, "نقشه‌بردار", "فنی", false),
            new(4, "مسئول ایمنی", "ایمنی", false), new(5, "انباردار", "پشتیبانی", false), new(6, "نگهبان", "پشتیبانی", false),
            new(7, "استادکار قالب‌بند", "ابنیه", true), new(8, "کارگر قالب‌بند", "ابنیه", true), new(9, "آرماتوربند", "ابنیه", true),
            new(10, "بتن‌ریز", "ابنیه", true), new(11, "جوشکار", "سازه", true), new(12, "مونتاژکار", "سازه", true),
            new(13, "اپراتور جرثقیل", "ماشین‌آلات", true), new(14, "راننده", "ماشین‌آلات", true), new(15, "کارگر ساده", "ابنیه", true),
        ],
        [
            new(1, "جرثقیل ۲۵ تن", "باربرداری"), new(2, "پمپ بتن", "بتن"), new(3, "تراک میکسر", "بتن"), new(4, "لودر", "خاکی"),
            new(5, "بیل مکانیکی", "خاکی"), new(6, "کمپرسی", "خاکی"), new(7, "موتور جوش دیزلی", "سازه"), new(8, "ویبراتور بتن", "بتن"),
            new(9, "ژنراتور", "عمومی"),
        ],
        ["واحد ۱۰۰", "واحد ۲۰۰", "واحد ۳۰۰", "ساختمان اداری"],
        ["متر مکعب", "متر مربع", "کیلوگرم", "تن", "عدد", "متر طول"]) { Office = true, Contractors = ["پیمانکار نمونه ۱", "پیمانکار نمونه ۲", "پیمانکار نمونه ۳"] };

    public SampleStore(DateOnly today)
    {
        Lookups = Lists;
        for (var back = 0; back < 60; back++)
            if (today.AddDays(-back) is { DayOfWeek: not DayOfWeek.Friday } date)
                Put(Sample(date, back));
        Rows("Tbl_Kala", ["Rebar", "میلگرد ۱۶", "RB-16", "16", "کیلوگرم", "آرماتور"], ["Cement", "سیمان تیپ ۲", "CM-02", "", "تن", "مصالح"], ["Anchor bolt", "انکر بولت M24", "AB-24", "M24", "عدد", "پیچ و مهره"], ["Steel plate", "ورق ۱۰ میل", "PL-10", "10", "کیلوگرم", "فلزات"]);
        Rows("Tbl_WareHouseInput", [Day(9), "1", "24500", "BL-1021", "تامین‌کننده نمونه"], [Day(6), "2", "120", "BL-1034", "تامین‌کننده نمونه"], [Day(4), "3", "480", "BL-1040"], [Day(1), "1", "18200", "BL-1052"]);
        Rows("Tbl_Borrow", [Day(3), "MIV-88", "1", "9000", "8500", "پیمانکار نمونه ۱"], [Day(2), "MIV-89", "3", "48", "48", "پیمانکار نمونه ۲"]);
        Rows("Stock", ["میلگرد ۱۶", "16", "کیلوگرم", "42700", "8500", "0", "34200"], ["سیمان تیپ ۲", "", "تن", "120", "0", "0", "120"], ["انکر بولت M24", "M24", "عدد", "480", "48", "0", "432"], ["ورق ۱۰ میل", "10", "کیلوگرم", "0", "0", "0", "0"]);
        Rows("Tbl_InvoiceInformation", ["01", "کارهای سیویل واحد ۱۰۰", Day(60), Day(95), Day(65), "CN-101", "125000000000"], ["02", "کارهای سیویل واحد ۱۰۰", Day(30), Day(64), Day(35), "CN-101", "125000000000"]);
        Rows("Tbl_InvoiceDesc", ["1-1-1", "تخریب بتن مسلح", "تخریب بتن مسلح و غیرمسلح در هر عمق", "فصل اول: تخریب", "1-1"], ["1-2-1", "خاکبرداری ماشینی", "خاکبرداری ماشینی در هر نوع زمین", "فصل دوم: عملیات خاکی", "1-2"]);
        Rows("Tbl_InvoiceCivilBOQ", ["0017", Day(12), "00", "100", "F-101", "فونداسیون", "2", "128.5"], ["0018", Day(5), "00", "200", "P-210", "پدستال", "2", "46.2"]);
        Rows("Tbl_Contractor", ["پیمانکار نمونه ۱", "سیویل"], ["پیمانکار نمونه ۲", "پایپینگ"], ["پیمانکار نمونه ۳", "سازه"]);
        Rows("Tbl_Line", ["CWR-100-001-A1-10-NP", "100", "UG", "A1", "B0"], ["CWS-100-002-A1-8-NP", "100", "UG", "A1", "B0"]);
        Rows("Tbl_Sheet", ["1", "1", "1"], ["2", "1", "1"]);
        Rows("Tbl_DCC", ["CIV-100-DWG-001", "پلان فونداسیون محور A تا D", "02", "IFC", "نقشه", "100", "سیویل"], ["PIP-100-ISO-014", "ایزومتریک خط آب خنک‌کن", "01", "IFC", "نقشه", "100", "پایپینگ"]);

        string Day(int back) => $"{today.AddDays(-back):yyyy-MM-dd}";
    }

    void Rows(string table, params string[][] rows) => SaveRows(table, rows
        .Select(r => new RowChange(0, "", [.. r, .. Enumerable.Repeat("", Registers.Find(table).Columns.Length - r.Length)])).ToList());

    static DailyReport Sample(DateOnly date, int back) => new()
    {
        ReportDate = date,
        ReportNo = $"DR-{412 - back}",
        Version = 1,
        Weather = new() { SiteStatus = back % 3 == 1 ? "ابری" : "آفتابی", WorkShift = "روز", TempMin = 4 + back % 3, TempMax = 15 + back % 4 },
        Narratives =
        [
            new() { Caption = "ادامه", Unit = "واحد ۱۰۰", Activity = "قالب‌بندی", Description = "قالب‌بندی فونداسیون محور A تا C", Tag = "F-101", Eleman = "فونداسیون", Axis = "A-C", Uom = "متر مربع", Qty = 85 - back % 9 * 4, SubContractor = "پیمانکار نمونه ۱" },
            new() { Caption = "ادامه", Unit = "واحد ۱۰۰", Activity = "آرماتوربندی", Description = "بستن آرماتور شبکه پایین", Tag = "F-102", Eleman = "فونداسیون", Axis = "C", Uom = "تن", Qty = 4.5m, SubContractor = "پیمانکار نمونه ۱" },
            new() { Caption = "ادامه", Unit = "واحد ۲۰۰", Activity = "بتن‌ریزی", Description = "بتن‌ریزی پدستال‌ها همراه با ویبره", Tag = "P-210", Eleman = "پدستال", Axis = "1-4", Uom = "متر مکعب", Qty = 32 + back % 5, SubContractor = "پیمانکار نمونه ۲" },
            new() { Caption = "ادامه", Unit = "واحد ۲۰۰", Activity = "نصب انکر بولت", Description = "نصب و تراز شابلون ردیف شرقی", Tag = "AB-24", Eleman = "پدستال", Axis = "5", Uom = "عدد", Qty = 24, SubContractor = "پیمانکار نمونه ۲" },
            new() { Caption = "ادامه", Unit = "واحد ۳۰۰", Activity = "نصب ستون فلزی", Description = "نصب ستون دهانه اول و دوم", Tag = "C-301", Eleman = "ستون", Axis = "1-2", Uom = "عدد", Qty = 2, SubContractor = "پیمانکار نمونه ۳" },
        ],
        ManPower =
        [
            new() { JobId = 1, LocalDay = 1 }, new() { JobId = 2, LocalDay = 2, NonLocalDay = 1 }, new() { JobId = 3, LocalDay = 1 },
            new() { JobId = 4, LocalDay = 1 }, new() { JobId = 6, LocalDay = 1, LocalNight = 2, LocalRest = 1 },
            new() { JobId = 7, LocalDay = 3 }, new() { JobId = 8, LocalDay = 8 - back % 3, LocalRest = 1 }, new() { JobId = 9, LocalDay = 5, NonLocalDay = 4, NonLocalRest = 2 },
            new() { JobId = 10, LocalDay = 6 }, new() { JobId = 11, NonLocalDay = 3, NonLocalNight = 1 }, new() { JobId = 13, LocalDay = 1 },
            new() { JobId = 15, LocalDay = 7 + back % 2 },
        ],
        Machinery =
        [
            new() { MachinId = 1, DayQty = 1 }, new() { MachinId = 2, DayQty = 1, IdleQty = 1 }, new() { MachinId = 3, DayQty = 3, IdleQty = 1 },
            new() { MachinId = 4, DayQty = 1 }, new() { MachinId = 5, RepairQty = 1 }, new() { MachinId = 7, DayQty = 2, NightQty = 1 },
            new() { MachinId = 9, DayQty = 1, NightQty = 1 },
        ],
        Comments = new() { Contractor = "تحویل نقشه‌های محور D برای ادامه قالب‌بندی لازم است.", Hse = "استفاده از هارنس در نصب ستون‌ها کنترل شد." },
    };
}
