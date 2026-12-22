using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ContractorApp.Core;

/// <summary>Lists as an Excel file, and the text Excel puts on the clipboard.</summary>
public static partial class Excel
{
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Package = "http://schemas.openxmlformats.org/package/2006";

    /// <summary>One sheet with a fixed, filterable heading. A decimal cell becomes a number, anything else text, so a value that starts with = never runs as a formula.</summary>
    public static byte[] File(string title, (string Title, int Weight)[] columns, List<object[]> rows, bool english = false)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            void Part(string name, string xml)
            {
                using var part = new StreamWriter(zip.CreateEntry(name).Open());
                part.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + xml);
            }
            const string type = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            Part("[Content_Types].xml", $"""<Types xmlns="{Package}/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{type}sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="{type}worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="{type}styles+xml"/></Types>""");
            Part("_rels/.rels", $"""<Relationships xmlns="{Package}/relationships"><Relationship Id="rId1" Type="{Office}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Part("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{Package}/relationships"><Relationship Id="rId1" Type="{Office}/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="{Office}/styles" Target="styles.xml"/></Relationships>""");
            Part("xl/styles.xml", $"""<styleSheet xmlns="{Main}"><fonts count="2"><font><sz val="11"/><name val="Tahoma"/></font><font><b/><sz val="11"/><name val="Tahoma"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="2"><border/><border><left style="thin"/><right style="thin"/><top style="thin"/><bottom style="thin"/></border></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="3"><xf/><xf borderId="1" applyBorder="1"/><xf fontId="1" borderId="1" applyFont="1" applyBorder="1" applyAlignment="1"><alignment wrapText="1"/></xf></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");
            // Excel refuses these characters in a sheet name, and names over 31 letters.
            var name = Text(string.Concat(title.Where(c => !@"[]:*?/\'".Contains(c)).Take(31)));
            var area = $"$A$1:${Letters(columns.Length)}${rows.Count + 1}";
            Part("xl/workbook.xml", $"""<workbook xmlns="{Main}" xmlns:r="{Office}"><sheets><sheet name="{name}" sheetId="1" r:id="rId1"/></sheets><definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">'{name}'!{area}</definedName></definedNames></workbook>""");

            var sheet = new StringBuilder($"""<worksheet xmlns="{Main}"><sheetViews><sheetView{(english ? "" : " rightToLeft=\"1\"")} workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
            foreach (var (i, c) in columns.Index()) sheet.Append($"""<col min="{i + 1}" max="{i + 1}" width="{Math.Max(c.Weight * 1.4, 10).ToString(CultureInfo.InvariantCulture)}" customWidth="1"/>""");
            sheet.Append("</cols><sheetData>");
            void Row(IEnumerable<object> cells, int style)
            {
                sheet.Append("<row>");
                foreach (var cell in cells)
                    sheet.Append(cell is decimal n ? $"""<c s="{style}"><v>{n.ToString(CultureInfo.InvariantCulture)}</v></c>""" : $"""<c s="{style}" t="inlineStr"><is><t xml:space="preserve">{Text($"{cell}")}</t></is></c>""");
                sheet.Append("</row>");
            }
            Row(columns.Select(c => c.Title), 2);
            foreach (var row in rows) Row(row, 1);
            Part("xl/worksheets/sheet1.xml", sheet.Append($"""</sheetData><autoFilter ref="{area.Replace("$", "")}"/></worksheet>""").ToString());
        }
        return file.ToArray();
    }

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
