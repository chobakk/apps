using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ContractorApp.Core;

public class ExcelTests
{
    [Fact]
    public void Clipboard_cells_survive_a_round_trip()
    {
        string[][] cells =
        [
            ["a", "", "two\nlines"],
            ["size 2\"", "\"quoted\"", "tab\there"],
        ];
        Assert.Equal(cells, Excel.Paste(Excel.Copy(cells) + "\r\n").Select(r => r.ToArray()));
        // Written by other programs without quoting.
        Assert.Equal(["\"2 inch|b", "c"], Excel.Paste("\"2 inch\tb\nc").Select(r => string.Join('|', r)));
    }

    [Theory]
    [InlineData("۱,۲۳۴.۵", "1234.5")]
    [InlineData("0", "0")]
    [InlineData("-12", "-12")]
    [InlineData("0017", null)]
    [InlineData("12,5", null)]
    [InlineData("1-2-1", null)]
    [InlineData("", null)]
    public void Only_real_numbers_become_numbers(string text, string? value) => Assert.Equal(value, Excel.Number(text)?.ToString(CultureInfo.InvariantCulture));

    [Fact]
    public void Numbers_are_read_the_way_windows_writes_them()
    {
        var persian = new NumberFormatInfo { NumberDecimalSeparator = "/", NumberGroupSeparator = "٬" };
        Assert.Equal(1234.5m, Excel.Number("1٬234/5", persian));
        Assert.Equal(12.5m, Excel.Number("12,5", new NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." }));
    }

    [Fact]
    public void File_is_right_to_left_with_numbers_as_numbers_and_no_formulas()
    {
        using var zip = new ZipArchive(new MemoryStream(Excel.File([new("a/b [c]: a title that is far longer than Excel takes", [("کالا", 20), ("مقدار", 9)], [["=1+1 <&>\u0001", 12.5m]]), new("second", [("x", 9)], [])])));
        foreach (var part in zip.Entries) using (var xml = part.Open()) XDocument.Load(xml);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var root = XDocument.Load(sheet).Root!;
        var ns = root.Name.Namespace;
        Assert.Equal("1", root.Descendants(ns + "sheetView").Single().Attribute("rightToLeft")!.Value);
        Assert.Equal(["کالا", "مقدار", "=1+1 <&>"], root.Descendants(ns + "t").Select(t => t.Value));
        Assert.Equal("12.5", root.Descendants(ns + "v").Single().Value);
        // Text format for the text column, also below the last row; none for the numbers.
        Assert.Equal(["4", null], root.Descendants(ns + "col").Select(c => c.Attribute("style")?.Value));
        Assert.Equal(["2", "2", "3", "1"], root.Descendants(ns + "c").Select(c => c.Attribute("s")!.Value));
        Assert.Empty(root.Descendants(ns + "f"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public void History_goes_back_and_forward_and_keeps_typing_as_one_step()
    {
        var (history, box) = (new History<string>("0"), new object());
        history.Add("1");
        history.Add("1a", box);
        history.Add("1ab", box);
        string Move(bool back) => history.Move(back, out var state) ? state : "end";
        Assert.Equal(["1", "0", "end", "1", "1ab", "end", "1"], new[] { true, true, true, false, false, false, true }.Select(Move));
        history.Add("2");
        Assert.Equal("end", Move(false));
        Assert.Equal("1", Move(true));
    }

    [Fact]
    public async Task Lists_sort_by_value_and_by_the_name_on_screen()
    {
        var store = new SampleStore(new(2026, 12, 22));
        async Task<string[]> Sorted(string table, string sort, int column) => (await store.GetAllRows(table, "", sort)).Select(r => r.Values[column]).ToArray();
        Assert.Equal(["120", "480", "18200", "24500"], await Sorted("Tbl_WareHouseInput", "Qty", 2));
        Assert.Equal(["24500", "18200", "480", "120"], await Sorted("Tbl_WareHouseInput", "-Qty", 2));
        // Goods 3, 2 and 1 by their names: Anchor bolt, Cement, Rebar.
        Assert.Equal(["3", "2", "1", "1"], await Sorted("Tbl_WareHouseInput", "KalaID", 1));
        await Assert.ThrowsAsync<StoreException>(() => store.GetAllRows("Tbl_Kala", "", "ItemName; DROP TABLE x"));
    }
}
