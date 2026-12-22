using ContractorApp.Core;

public class ShamsiTests
{
    [Theory]
    [InlineData("2026-12-22", "سه‌شنبه ۱ دی ۱۴۰۵")]
    [InlineData("2026-03-21", "شنبه ۱ فروردین ۱۴۰۵")]
    [InlineData("2025-03-20", "پنجشنبه ۳۰ اسفند ۱۴۰۳")] // leap year
    public void Long_dates(string gregorian, string expected) =>
        Assert.Equal(expected, Shamsi.Long(DateOnly.ParseExact(gregorian, "yyyy-MM-dd")));

    [Fact]
    public void Digits_from_either_keyboard() => Assert.Equal("12.5", Shamsi.Latin(" ۱٢٫5 "));
}
