using System.Globalization;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>A grid column. Set returns false when the typed value is not acceptable. A column without Set is read-only.</summary>
record Column<T>(string Header, int Weight, Func<T, string> Get, Func<T, string, bool>? Set = null, IEnumerable<string>? Choices = null, bool Number = false, Func<T, int>? Total = null)
{
    public static Column<T> Text(string header, int weight, Func<T, string> get, Action<T, string> set, IEnumerable<string>? choices = null) =>
        new(header, weight, get, (row, v) => { set(row, v.Trim()); return true; }, choices);

    public static Column<T> Count(string header, Func<T, int> get, Action<T, int> set) =>
        new(header, 11, row => Shamsi.Digits($"{get(row)}"), (row, v) =>
        {
            if (!int.TryParse(v == "" ? "0" : v, NumberStyles.None, null, out var n) || n > 9999) return false;
            set(row, n);
            return true;
        }, Number: true, Total: get);
}

/// <summary>Spreadsheet-like table over a list of rows. With totals, the last row is a read-only sum.</summary>
class EntryGrid : DataGridView
{
    /// <summary>Longer choice lists open in a window with a search box.</summary>
    const int Listed = 100;

    public event Action? Edited;
    public event Action<string>? Rejected;

    public static EntryGrid For<T>(List<T> rows, params Column<T>[] columns)
    {
        var grid = new EntryGrid();
        // Values already in the data stay selectable even when the lookup no longer lists them.
        var choices = columns.Select(c => c.Choices?.Prepend("").Concat(rows.Select(c.Get)).Distinct().ToList()).ToList();
        foreach (var (i, c) in columns.Index())
        {
            DataGridViewColumn column = choices[i] is not { Count: <= Listed } ? new DataGridViewTextBoxColumn { MaxInputLength = 500 } : new DataGridViewComboBoxColumn
            {
                DataSource = choices[i],
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
            };
            (column.HeaderText, column.FillWeight, column.ReadOnly, column.SortMode) = (c.Header, c.Weight, c.Set == null, DataGridViewColumnSortMode.NotSortable);
            if (c.Number) column.HeaderCell.Style.Alignment = column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns.Add(column);
        }

        var typed = "";
        grid.KeyPress += (_, e) => typed = char.IsControl(e.KeyChar) ? "" : $"{e.KeyChar}";
        grid.CellBeginEdit += (_, e) =>
        {
            if (choices[e.ColumnIndex] is not { Count: > Listed } list) return;
            (e.Cancel, typed) = (true, "");
            var (cell, header) = (grid[e.ColumnIndex, e.RowIndex], columns[e.ColumnIndex].Header);
            // The letter that started the edit arrives after this event.
            grid.BeginInvoke(() => { if (PickForm.Ask(grid, header, list, $"{cell.Value}", typed) is { } picked) cell.Value = picked; });
        };

        var totals = columns.Any(c => c.Total != null);
        grid.CellValueNeeded += (_, e) => e.Value = e.RowIndex < rows.Count ? columns[e.ColumnIndex].Get(rows[e.RowIndex])
            : columns[e.ColumnIndex].Total is { } total ? Shamsi.Digits($"{rows.Sum(total)}") : e.ColumnIndex == 0 ? "جمع" : "";
        grid.CellValuePushed += (_, e) =>
        {
            var column = columns[e.ColumnIndex];
            var typed = e.Value?.ToString() ?? "";
            if (!column.Set!(rows[e.RowIndex], column.Number ? Shamsi.Latin(typed) : typed))
            {
                grid.Rejected?.Invoke($"مقدار «{typed}» برای «{column.Header}» پذیرفته نشد و مقدار قبلی باقی ماند.");
                return;
            }
            if (totals) grid.InvalidateRow(rows.Count);
            grid.Edited?.Invoke();
        };
        grid.CellFormatting += (_, e) =>
        {
            if (columns[e.ColumnIndex].Number && e.RowIndex < rows.Count && e.Value as string == "۰")
                e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = Edge;
        };
        grid.RowCount = rows.Count + (totals ? 1 : 0);
        if (!totals) return grid;

        var sum = grid.Rows[rows.Count];
        sum.ReadOnly = true;
        sum.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Head, SelectionBackColor = Head, Font = Bold };
        return grid;
    }

    protected EntryGrid()
    {
        (Dock, VirtualMode, DoubleBuffered) = (DockStyle.Fill, true, true);
        (AllowUserToAddRows, AllowUserToDeleteRows, AllowUserToResizeRows, RowHeadersVisible, MultiSelect) = (false, false, false, false, false);
        (BorderStyle, CellBorderStyle, ColumnHeadersBorderStyle) = (BorderStyle.None, DataGridViewCellBorderStyle.Single, DataGridViewHeaderBorderStyle.Single);
        (BackgroundColor, GridColor, EnableHeadersVisualStyles) = (Page, Line, false);
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = S(32);
        RowTemplate.Height = S(32);
        DefaultCellStyle = Style(Page, Ink, Pick);
        ColumnHeadersDefaultCellStyle = Style(Head, Mute, Head);
        // Right-to-left cells leave their bottom corner pixel unpainted, which shows as black dots.
        CellPainting += (_, e) =>
        {
            using var line = new SolidBrush(Line);
            e.Graphics!.FillRectangle(line, e.CellBounds);
        };
        DataError += (_, e) => e.ThrowException = false;
    }

    protected static DataGridViewCellStyle Style(Color back, Color ink, Color selected) => new()
    {
        BackColor = back, ForeColor = ink, SelectionBackColor = selected, SelectionForeColor = ink, Font = Body,
        Padding = new Padding(S(4), 0, S(4), 0), Alignment = DataGridViewContentAlignment.MiddleLeft,
    };
}

/// <summary>The side list: thirty days, newest first, with report number and headcount.</summary>
class DayList : EntryGrid
{
    public const int Length = 30;
    List<DateOnly> _days = [];
    Dictionary<DateOnly, DaySummary> _reports = [];

    /// <summary>Raised by a click or the Enter key, not by moving through the list with the arrows.</summary>
    public event Action<DateOnly>? Picked;

    public DayList()
    {
        (ReadOnly, SelectionMode, CellBorderStyle, BackgroundColor) = (true, DataGridViewSelectionMode.FullRowSelect, DataGridViewCellBorderStyle.SingleHorizontal, Chrome);
        DefaultCellStyle = Style(Chrome, Ink, Pick);
        ColumnHeadersDefaultCellStyle = Style(Chrome, Mute, Chrome);
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        foreach (var (header, weight) in new[] { ("روز", 20), ("", 27), ("شماره", 34), ("نفرات", 19) })
            Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable });
        CellValueNeeded += (_, e) =>
        {
            var day = _days[e.RowIndex];
            var report = _reports.GetValueOrDefault(day);
            e.Value = e.ColumnIndex switch { 0 => Shamsi.DayMonth(day), 1 => Shamsi.Weekday(day), 2 => report?.ReportNo, _ => report == null ? "" : Shamsi.Digits($"{report.Present}") };
        };
        CellFormatting += (_, e) => { if (!_reports.ContainsKey(_days[e.RowIndex])) e.CellStyle!.ForeColor = Mute; };
        CellClick += (_, e) => { if (e.RowIndex >= 0) Picked?.Invoke(_days[e.RowIndex]); };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || CurrentRow == null) return;
            e.Handled = true;
            Picked?.Invoke(_days[CurrentRow.Index]);
        };
    }

    public void Fill(DateOnly last, List<DaySummary> reports, DateOnly selected)
    {
        _days = Enumerable.Range(0, Length).Select(back => last.AddDays(-back)).ToList();
        _reports = reports.GroupBy(r => r.ReportDate).ToDictionary(g => g.Key, g => g.First());
        RowCount = Length;
        Select(selected);
        Invalidate();
    }

    public void Select(DateOnly day)
    {
        var row = _days.IndexOf(day);
        if (row >= 0) CurrentCell = this[0, row];
        else ClearSelection();
    }
}
