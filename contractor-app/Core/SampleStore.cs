using System.Text.Json;

namespace ContractorApp.Core;

// shortcut: made-up data kept in memory and lost on exit, replace with the SQL Server store when the API runs next to the database.
public class SampleStore : IReportStore
{
    readonly Dictionary<DateOnly, string> _reports = [];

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
        ["متر مکعب", "متر مربع", "کیلوگرم", "تن", "عدد", "متر طول"]);

    public SampleStore(DateOnly today)
    {
        for (var back = 0; back < 60; back++)
            if (today.AddDays(-back) is { DayOfWeek: not DayOfWeek.Friday } date)
                Put(Sample(date, back));
    }

    public Task<Lookups> GetLookups() => Task.FromResult(Lists);

    public Task<List<DaySummary>> GetDays(DateOnly from, DateOnly to)
    {
        lock (_reports)
            return Task.FromResult(_reports.Where(r => r.Key >= from && r.Key <= to)
                .Select(r => JsonSerializer.Deserialize<DailyReport>(r.Value, Rules.Json)!)
                .Select(r => new DaySummary(r.ReportDate, r.ReportNo, r.ManPower.Sum(m => m.Present()))).ToList());
    }

    public Task<DailyReport> Get(DateOnly date)
    {
        lock (_reports)
            return Task.FromResult(_reports.TryGetValue(date, out var json)
                ? JsonSerializer.Deserialize<DailyReport>(json, Rules.Json)!
                : new DailyReport { ReportDate = date });
    }

    public Task<int> Save(DailyReport report)
    {
        lock (_reports)
        {
            if (Get(report.ReportDate).Result.Version != report.Version) return Task.FromException<int>(new ConflictException());
            var copy = JsonSerializer.Deserialize<DailyReport>(JsonSerializer.Serialize(report, Rules.Json), Rules.Json)!;
            copy.Version++;
            Put(copy);
            return Task.FromResult(copy.Version);
        }
    }

    void Put(DailyReport r) => _reports[r.ReportDate] = JsonSerializer.Serialize(r, Rules.Json);

    static DailyReport Sample(DateOnly date, int back) => new()
    {
        ReportDate = date,
        ReportNo = $"DR-{412 - back}",
        Version = 1,
        Weather = new() { SiteStatus = back % 3 == 1 ? "ابری" : "آفتابی", WorkShift = "روز", TempMin = 4 + back % 3, TempMax = 15 + back % 4 },
        Narratives =
        [
            new() { Unit = "واحد ۱۰۰", Activity = "قالب‌بندی", Description = "قالب‌بندی فونداسیون محور A تا C", Tag = "F-101", Eleman = "فونداسیون", Axis = "A-C", Uom = "متر مربع", Qty = 85 - back % 9 * 4, SubContractor = "پیمانکار نمونه ۱" },
            new() { Unit = "واحد ۱۰۰", Activity = "آرماتوربندی", Description = "بستن آرماتور شبکه پایین", Tag = "F-102", Eleman = "فونداسیون", Axis = "C", Uom = "تن", Qty = 4.5m, SubContractor = "پیمانکار نمونه ۱" },
            new() { Unit = "واحد ۲۰۰", Activity = "بتن‌ریزی", Description = "بتن‌ریزی پدستال‌ها همراه با ویبره", Tag = "P-210", Eleman = "پدستال", Axis = "1-4", Uom = "متر مکعب", Qty = 32 + back % 5, SubContractor = "پیمانکار نمونه ۲" },
            new() { Unit = "واحد ۲۰۰", Activity = "نصب انکر بولت", Description = "نصب و تراز شابلون ردیف شرقی", Tag = "AB-24", Eleman = "پدستال", Axis = "5", Uom = "عدد", Qty = 24, SubContractor = "پیمانکار نمونه ۲" },
            new() { Unit = "واحد ۳۰۰", Activity = "نصب ستون فلزی", Description = "نصب ستون دهانه اول و دوم", Tag = "C-301", Eleman = "ستون", Axis = "1-2", Uom = "عدد", Qty = 2, SubContractor = "پیمانکار نمونه ۳" },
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
