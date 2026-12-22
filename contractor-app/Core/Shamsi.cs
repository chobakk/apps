using System.Globalization;

namespace ContractorApp.Core;

/// <summary>Dates are stored as Gregorian; Shamsi exists only on screen.</summary>
public static class Shamsi
{
    static readonly PersianCalendar Cal = new();
    static readonly string[] Months =
        ["فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور", "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"];
    static readonly string[] Days = ["یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه", "شنبه"];

    public static string Weekday(DateOnly date) => Days[(int)date.DayOfWeek];

    public static string DayMonth(DateOnly date)
    {
        var d = date.ToDateTime(TimeOnly.MinValue);
        return Digits($"{Cal.GetDayOfMonth(d)} {Months[Cal.GetMonth(d) - 1]}");
    }

    public static string Long(DateOnly date) =>
        Digits($"{Weekday(date)} {DayMonth(date)} {Cal.GetYear(date.ToDateTime(TimeOnly.MinValue))}");

    public static string Digits(string text) =>
        string.Concat(text.Select(c => c is >= '0' and <= '9' ? (char)(c - '0' + '۰') : c));

    /// <summary>Accepts Persian and Arabic keyboard digits, so either layout can be typed.</summary>
    public static string Latin(string text) =>
        string.Concat(text.Trim().Select(c => c switch
        {
            >= '۰' and <= '۹' => (char)(c - '۰' + '0'),
            >= '٠' and <= '٩' => (char)(c - '٠' + '0'),
            '٫' => '.',
            _ => c,
        }));
}
