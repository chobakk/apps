using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ContractorApp.Core;

/// <summary>One sheet of an Excel file.</summary>
public record Tab(string Title, (string Title, int Weight)[] Columns, List<object[]> Rows);

/// <summary>Lists as an Excel file, and the text Excel puts on the clipboard.</summary>
public static partial class Excel
{
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Package = "http://schemas.openxmlformats.org/package/2006";

    /// <summary>Sheets with a fixed, filterable heading. A decimal cell becomes a number, anything else text, so a value that starts with = never runs as a formula. A column without numbers is text for Excel too, or a typed 1-2 becomes a date and 0017 becomes 17.</summary>
    public static byte[] File(Tab[] tabs, bool english = false)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            void Part(string name, string xml)
            {
                using var part = new StreamWriter(zip.CreateEntry(name).Open());
                part.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + xml);
            }
            string Each(Func<int, string> xml) => string.Concat(Enumerable.Range(1, tabs.Length).Select(xml));
            // Excel refuses these characters in a sheet name, and names over 31 letters.
            string Name(int no) => Text(string.Concat(tabs[no - 1].Title.Where(c => !@"[]:*?/\'".Contains(c)).Take(31)));
            string Area(int no) => $"$A$1:${Letters(tabs[no - 1].Columns.Length)}${tabs[no - 1].Rows.Count + 1}";
            const string type = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            Part("[Content_Types].xml", $"""<Types xmlns="{Package}/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{type}sheet.main+xml"/>{Each(no => $"""<Override PartName="/xl/worksheets/sheet{no}.xml" ContentType="{type}worksheet+xml"/>""")}<Override PartName="/xl/styles.xml" ContentType="{type}styles+xml"/></Types>""");
            Part("_rels/.rels", $"""<Relationships xmlns="{Package}/relationships"><Relationship Id="rId1" Type="{Office}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Part("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{Package}/relationships">{Each(no => $"""<Relationship Id="rId{no}" Type="{Office}/worksheet" Target="worksheets/sheet{no}.xml"/>""")}<Relationship Id="styles" Type="{Office}/styles" Target="styles.xml"/></Relationships>""");
            Part("xl/styles.xml", $"""<styleSheet xmlns="{Main}"><fonts count="2"><font><sz val="11"/><name val="Tahoma"/></font><font><b/><sz val="11"/><name val="Tahoma"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="2"><border/><border><left style="thin"/><right style="thin"/><top style="thin"/><bottom style="thin"/></border></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="5"><xf/><xf borderId="1" applyBorder="1"/><xf fontId="1" borderId="1" applyFont="1" applyBorder="1" applyAlignment="1"><alignment wrapText="1"/></xf><xf numFmtId="49" borderId="1" applyNumberFormat="1" applyBorder="1"/><xf numFmtId="49" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");
            Part("xl/workbook.xml", $"""<workbook xmlns="{Main}" xmlns:r="{Office}"><sheets>{Each(no => $"""<sheet name="{Name(no)}" sheetId="{no}" r:id="rId{no}"/>""")}</sheets><definedNames>{Each(no => $"""<definedName name="_xlnm._FilterDatabase" localSheetId="{no - 1}" hidden="1">'{Name(no)}'!{Area(no)}</definedName>""")}</definedNames></workbook>""");

            foreach (var (index, (_, columns, rows)) in tabs.Index())
            {
                var sheet = new StringBuilder($"""<worksheet xmlns="{Main}"><sheetViews><sheetView{(english ? "" : " rightToLeft=\"1\"")} workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
                var text = columns.Select((_, i) => !rows.Any(r => r[i] is decimal)).ToArray();
                // The filter button covers part of the heading.
                foreach (var (i, c) in columns.Index()) sheet.Append($"""<col min="{i + 1}" max="{i + 1}" width="{Math.Max(c.Weight * 1.4, c.Title.Split(' ').Max(word => word.Length) + 7).ToString(CultureInfo.InvariantCulture)}" customWidth="1"{(text[i] ? " style=\"4\"" : "")}/>""");
                sheet.Append("</cols><sheetData>");
                void Row(IEnumerable<object> cells, int style)
                {
                    sheet.Append("<row>");
                    foreach (var (i, cell) in cells.Index())
                        sheet.Append(cell is decimal n ? $"""<c s="{style}"><v>{n.ToString(CultureInfo.InvariantCulture)}</v></c>""" : $"""<c s="{(style == 1 && text[i] ? 3 : style)}" t="inlineStr"><is><t xml:space="preserve">{Text($"{cell}")}</t></is></c>""");
                    sheet.Append("</row>");
                }
                Row(columns.Select(c => c.Title), 2);
                foreach (var row in rows) Row(row, 1);
                Part($"xl/worksheets/sheet{index + 1}.xml", sheet.Append($"""</sheetData><autoFilter ref="{Area(index + 1).Replace("$", "")}"/></worksheet>""").ToString());
            }
        }
        return file.ToArray();
    }

    /// <summary>The sheets of an Excel file as text, by name: numbers as Excel stores them, empty rows left out. Every row has its number in the sheet.</summary>
    public static Dictionary<string, List<(int No, string[] Cells)>> Read(byte[] file)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file));
            // A small file can unpack to one that fills the memory.
            if (zip.Entries.Sum(e => e.Length) > 500_000_000) throw new StoreException("این فایل اکسل بیش از اندازه بزرگ است.");
            XElement? Part(string name)
            {
                if (zip.GetEntry(name) is not { } entry) return null;
                using var stream = entry.Open();
                // By default this reader refuses entities and outside references.
                using var reader = XmlReader.Create(stream);
                return XElement.Load(reader, LoadOptions.PreserveWhitespace);
            }
            // By local name: Excel has two sets of namespaces for the same thing. Reading aids (rPh) are not part of the text.
            static IEnumerable<XElement> Down(XElement? e, string name) => e?.Descendants().Where(x => x.Name.LocalName == name) ?? [];
            static string Said(XElement e) => string.Concat(Down(e, "t").Where(t => t.Parent!.Name.LocalName != "rPh").Select(t => t.Value));
            static string Get(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value ?? "";

            var shared = Down(Part("xl/sharedStrings.xml"), "si").Select(Said).ToList();
            var targets = Down(Part("xl/_rels/workbook.xml.rels"), "Relationship").ToDictionary(r => Get(r, "Id"), r => Get(r, "Target"));
            var sheets = new Dictionary<string, List<(int, string[])>>();
            foreach (var sheet in Down(Part("xl/workbook.xml") ?? throw new InvalidDataException(), "sheet"))
            {
                var target = targets[sheet.Attributes().First(a => a.Name.LocalName == "id").Value];
                var (rows, no) = (new List<(int, string[])>(), 0);
                foreach (var row in Down(Part(target.StartsWith('/') ? target[1..] : "xl/" + target), "row"))
                {
                    no = int.TryParse(Get(row, "r"), out var given) ? given : no + 1;
                    var cells = new List<string>();
                    foreach (var cell in row.Elements().Where(c => c.Name.LocalName == "c"))
                    {
                        // Empty cells are not in the file, so the letters say which column this is.
                        var column = Get(cell, "r").TakeWhile(char.IsAsciiLetterUpper).Aggregate(0, (sum, c) => sum * 26 + c - 'A' + 1);
                        if (column > 16384) throw new InvalidDataException();
                        while (cells.Count < column - 1) cells.Add("");
                        var value = Down(cell, "v").FirstOrDefault()?.Value ?? "";
                        cells.Add(Get(cell, "t") switch
                        {
                            "s" => shared[int.Parse(value, CultureInfo.InvariantCulture)],
                            "inlineStr" => Said(cell),
                            "str" or "b" or "e" => value,
                            // Excel keeps 12.6 as 12.600000000000001 after some sums.
                            _ => decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? decimal.Round(n, 9).ToString("0.#########", CultureInfo.InvariantCulture) : value,
                        });
                    }
                    if (cells.Any(c => c.Trim() != "")) rows.Add((no, [.. cells]));
                }
                sheets[Get(sheet, "name")] = rows;
            }
            return sheets;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or KeyNotFoundException or FormatException or ArgumentException or OverflowException or InvalidOperationException)
        {
            throw new StoreException("این فایل خوانده نشد. باید فایل اکسل با پسوند xlsx و بدون رمز باشد.", e);
        }
    }

    /// <summary>Rows as the screen shows them, with the numbers as numbers.</summary>
    public static List<object[]> Cells(IEnumerable<string[]> rows) => rows.Select(r => r.Select(c => Number(c) is { } n ? n : (object)c).ToArray()).ToList();

    static string Text(string value) => System.Security.SecurityElement.Escape(string.Concat(value.Where(XmlConvert.IsXmlChar)));

    static string Letters(int column) => column > 26 ? Letters((column - 1) / 26) + Letters((column - 1) % 26 + 1) : $"{(char)('A' + column - 1)}";

    /// <summary>The number a text shows, or null. "0017" is a code and "12,5" is a mistake, not 125. The format says how Windows, and so Excel, writes numbers; a Persian Windows writes 12/5.</summary>
    public static decimal? Number(string text, NumberFormatInfo? format = null)
    {
        if (format != null) text = string.Concat(text.Select(c => $"{c}" == format.NumberDecimalSeparator ? '.' : $"{c}" == format.NumberGroupSeparator ? ',' : c));
        text = Shamsi.Latin(text);
        return Plain().IsMatch(text) ? decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"^-?(0|[1-9]\d{0,2}(,\d{3}){1,4}|[1-9]\d{0,14})(\.\d{1,6})?$")]
    private static partial Regex Plain();

    /// <summary>Cells as the text Excel understands on the clipboard.</summary>
    public static string Copy(IEnumerable<IEnumerable<string>> rows) => string.Join("\r\n", rows.Select(r => string.Join('\t', r.Select(c => c.AsSpan().ContainsAny("\t\r\n\"") ? $"\"{c.Replace("\"", "\"\"")}\"" : c))));

    /// <summary>Clipboard text as cells. Excel puts a cell with a line break in quotes.</summary>
    public static List<List<string>> Paste(string text)
    {
        var (rows, cell, quoted) = (new List<List<string>> { new() }, new StringBuilder(), false);
        void End() { rows[^1].Add(cell.ToString()); cell.Clear(); }
        text = text.ReplaceLineEndings("\n");
        if (text.EndsWith('\n')) text = text[..^1];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted && c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append(c); i++; }
            else if (c == '"' && (quoted || cell.Length == 0 && Closes(text, i))) quoted = !quoted;
            else if (!quoted && c == '\t') End();
            else if (!quoted && c == '\n') { End(); rows.Add([]); }
            else cell.Append(c);
        }
        End();
        return rows;

        // A size such as "2 in the middle of ordinary text opens no quotes.
        static bool Closes(string text, int start)
        {
            for (var i = start + 1; i < text.Length; i++)
                if (text[i] == '"' && (++i == text.Length || text[i] is '\t' or '\n')) return true;
            return false;
        }
    }
}

/// <summary>Earlier states of a page, for undo and redo. States handed in or out must not be changed afterwards.</summary>
public class History<T>(T start)
{
    readonly Stack<T> _back = new(), _forward = new();
    T _now = start;
    object? _last;

    public bool CanUndo => _back.Count > 0;

    /// <summary>Typing on in the same field stays one step.</summary>
    public void Add(T state, object? field = null)
    {
        if (field == null || field != _last) _back.Push(_now);
        (_now, _last) = (state, field);
        _forward.Clear();
    }

    /// <summary>False when there is nothing left in that direction.</summary>
    public bool Move(bool back, out T state)
    {
        var (from, to) = back ? (_back, _forward) : (_forward, _back);
        var found = from.TryPop(out var next);
        if (found)
        {
            to.Push(_now);
            (_now, _last) = (next!, null);
        }
        state = _now;
        return found;
    }
}
