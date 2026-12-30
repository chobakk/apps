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

    /// <summary>1405/10/01, the form people type.</summary>
    public static string Short(DateOnly date)
    {
        var d = date.ToDateTime(TimeOnly.MinValue);
        return Digits($"{Cal.GetYear(d)}/{Cal.GetMonth(d):00}/{Cal.GetDayOfMonth(d):00}");
    }

    public static bool TryParse(string text, out DateOnly date)
    {
        date = default;
        var parts = Latin(text).Split('/', '-');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d)
            || y is < 1300 or > 1500 || m is < 1 or > 12 || d < 1 || d > Cal.GetDaysInMonth(y, m)) return false;
        date = DateOnly.FromDateTime(Cal.ToDateTime(y, m, d, 0, 0, 0, 0));
        return true;
    }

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

    /// <summary>For comparing and searching: old data mixes Arabic and Persian letters and digits.</summary>
    public static string Key(string text) => Latin(text).Replace('ي', 'ی').Replace('ك', 'ک');
}
