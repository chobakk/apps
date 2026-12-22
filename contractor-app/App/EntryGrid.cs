using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>A grid column. Columns with a Total get small minus and plus buttons. Tag draws the text on a warm (true) or cool (false) label. Set returns false when the typed value is not acceptable. A column without Set is read-only.</summary>
record Column<T>(string Header, int Weight, Func<T, string> Get, Func<T, string, bool>? Set = null, IEnumerable<string>? Choices = null, bool Number = false, Func<T, int>? Total = null, Func<T, bool?>? Tag = null)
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
    /// <summary>Something about a copy or paste the user should read.</summary>
    public event Action<string>? Notice;
    /// <summary>Puts one new row at the end of the rows, a copy of the row at the given place if there is one. With it the table ends in a row with a plus, and a paste may go past the last row.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<int?>? Add
    {
        get;
        set
        {
            field = value;
            Fit();
        }
    }
    System.Collections.ICollection _rows = Array.Empty<object>();
    /// <summary>What the owner of the rows adds to the right-click menu of a cell. A null is a line.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<DataGridViewCell, IEnumerable<Act?>>? More { get; set; }
    Func<DataGridViewCell, IEnumerable<Act?>>? _acts;
    /// <summary>The column the rows are sorted by, marked with a small arrow. Windows' own arrow would take the room of a letter or two in every narrow header.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public (int Column, bool Down)? SortMark { get; set; }
    /// <summary>How this Windows, and so Excel, writes numbers.</summary>
    public static NumberFormatInfo Numbers = NumberFormatInfo.InvariantInfo;

    public static EntryGrid For<T>(List<T> rows, params Column<T>[] columns)
    {
        var grid = new EntryGrid { _rows = rows };
        // Values already in the data stay selectable even when the lookup no longer lists them.
        var choices = columns.Select(c => c.Choices?.Prepend("").Concat(rows.Select(c.Get)).Distinct().ToList()).ToList();
        foreach (var (i, c) in columns.Index())
        {
            DataGridViewColumn column = choices[i] is not { Count: <= Listed } ? new DataGridViewTextBoxColumn { MaxInputLength = 500 } : new DataGridViewComboBoxColumn
            {
                // First, because the other settings are kept in it.
                CellTemplate = new ListCell(),
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
            };
            // Not a data source: rows measured before the grid is on screen would never find their text in one, and stay blank.
            if (column is DataGridViewComboBoxColumn list) list.Items.AddRange([.. choices[i]!]);
            (column.HeaderText, column.FillWeight, column.ReadOnly, column.SortMode) = (c.Header, c.Weight, c.Set == null, DataGridViewColumnSortMode.NotSortable);
            // Dates, numbers and codes cannot wrap, so the longest one has to fit; only very long ones, such as file paths, are cut. A label has round ends, a count has the minus and the plus.
            var longest = rows.SelectMany(r => c.Get(r).Split((char[]?)null)).Distinct().OrderByDescending(word => word.Length).Take(10).Append("").Max(word => TextWidth(word, Bold));
            var width = c is { Total: not null, Set: not null } ? S(84) : Math.Min(longest + S(c.Tag != null ? 28 : 16), S(170));
            // Before the column is in the table: there it would change the proportions, and make the window of the table before all columns are known.
            column.MinimumWidth = width;
            grid.Columns.Add(column);
        }

        var typed = "";
        grid.KeyPress += (_, e) => typed = char.IsControl(e.KeyChar) ? "" : $"{e.KeyChar}";
        grid.CellBeginEdit += (_, e) =>
        {
            if (e.Cancel = grid.IsPlus(e.RowIndex)) return;
            if (choices[e.ColumnIndex] is not { Count: > Listed } list) return;
            (e.Cancel, typed) = (true, "");
            var (cell, header) = (grid[e.ColumnIndex, e.RowIndex], columns[e.ColumnIndex].Header);
            // The letter that started the edit arrives after this event.
            grid.BeginInvoke(() => { if (PickForm.Ask(grid, header, list, $"{cell.Value}", typed) is { } picked) cell.Value = picked; });
        };

        var totals = columns.Any(c => c.Total != null);
        grid.CellValueNeeded += (_, e) => e.Value = e.RowIndex < rows.Count ? columns[e.ColumnIndex].Get(rows[e.RowIndex])
            : columns[e.ColumnIndex].Total is { } total ? Shamsi.Digits($"{rows.Sum(total)}") : totals && e.ColumnIndex == 0 ? "جمع" : "";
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
        grid.MultiSelect = true;
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyData is not (Keys.Control | Keys.C or Keys.Control | Keys.X or Keys.Control | Keys.V or Keys.Delete) || grid.SelectedCells.Count == 0 || grid.ReadOnly && e.KeyData != (Keys.Control | Keys.C)) return;
            e.Handled = true;
            var selected = grid.SelectedCells.Cast<DataGridViewCell>().Where(c => e.KeyData == (Keys.Control | Keys.V) || !grid.IsPlus(c.RowIndex)).OrderBy(c => c.RowIndex).ThenBy(c => c.OwningColumn!.DisplayIndex).ToList();
            if (selected.Count == 0) return;
            try
            {
                if (e.KeyData == (Keys.Control | Keys.V)) Paste(selected, Clipboard.GetText());
                else
                {
                    if (e.KeyData != Keys.Delete) Clipboard.SetDataObject(Copy(selected), true);
                    if (e.KeyData != (Keys.Control | Keys.C)) Put(selected.Select(c => (c.RowIndex, c.ColumnIndex, "")));
                }
            }
            catch (ExternalException) { grid.Notice?.Invoke("برنامه دیگری حافظه کپی ویندوز را گرفته است. دوباره امتحان کنید."); }
        };

        string Copy(List<DataGridViewCell> cells)
        {
            var across = cells.Select(c => c.OwningColumn!).Distinct().OrderBy(c => c.DisplayIndex).ToList();
            return Excel.Copy(cells.GroupBy(c => c.RowIndex).Select(row => across.Select(column =>
            {
                var text = row.FirstOrDefault(c => c.ColumnIndex == column.Index)?.Value as string ?? "";
                // Excel does not count with Persian digits. A text that can be edited stays as it was typed.
                return (columns[column.Index].Number || columns[column.Index].Set == null) && Excel.Number(text) is { } n ? n.ToString(Numbers) : text;
            })));
        }

        void Paste(List<DataGridViewCell> cells, string text)
        {
            if (text == "" || columns.All(c => c.Set == null)) return;
            var block = Excel.Paste(text);
            if (block is [[var one]])
            {
                Reach(cells[0].RowIndex);
                Put(cells.Select(c => (c.RowIndex, c.ColumnIndex, one)));
                return;
            }
            if (block.Count > Rules.MaxLines)
            {
                grid.Notice?.Invoke(Shamsi.Digits($"در یک بار بیشتر از {Rules.MaxLines} ردیف چسبانده نمی‌شود."));
                return;
            }
            var (first, start) = (cells[0].RowIndex, cells.Min(c => c.OwningColumn!.DisplayIndex));
            var across = grid.Columns.Cast<DataGridViewColumn>().Where(c => c.Visible && c.DisplayIndex >= start).OrderBy(c => c.DisplayIndex).Select(c => c.Index).ToList();
            Reach(first + block.Count - 1);
            Put(block.SelectMany((line, i) => across.Zip(line, (column, value) => (first + i, column, value))), block.Sum(line => Math.Max(0, line.Count - across.Count)) + block.Skip(rows.Count - first).Sum(line => line.Count));
        }

        void Reach(int row)
        {
            while (grid.Add != null && rows.Count <= row) grid.Add(null);
            if (!totals) grid.Fit();
        }

        // One step for the user, however many cells. Read-only cells are passed over.
        void Put(IEnumerable<(int Row, int Column, string Text)> cells, int outside = 0)
        {
            var (done, refused) = (0, 0);
            foreach (var (row, column, value) in cells.Where(c => c.Row < rows.Count && columns[c.Column].Set != null))
            {
                var text = !columns[column].Number ? value : Excel.Number(value, Numbers) is { } n ? n.ToString(CultureInfo.InvariantCulture) : Shamsi.Latin(value);
                // Excel files often have Arabic letters where the list has Persian ones.
                if (choices[column] is { } list) text = list.Find(c => Shamsi.Key(c) == Shamsi.Key(value));
                if (text != null && columns[column].Set!(rows[row], text)) done++;
                else refused++;
            }
            grid.Invalidate();
            if (done > 0) grid.Edited?.Invoke();
            if (refused > 0) grid.Notice?.Invoke(Shamsi.Digits($"{refused} خانه پذیرفته نشد و مقدار قبلی آن‌ها باقی ماند: عدد یا تاریخ نادرست، یا نامی که در فهرست نیست."));
            else if (outside > 0) grid.Notice?.Invoke(Shamsi.Digits($"{outside} خانه بیرون از جدول بود و چسبانده نشد."));
        }

        grid.CellFormatting += (_, e) =>
        {
            if (columns[e.ColumnIndex].Number && e.RowIndex < rows.Count && e.Value as string == "۰")
                e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = Edge;
        };
        // Minus is on the right, where a right-to-left reader starts.
        bool HasSteps(int column, int row) => row >= 0 && row < rows.Count && column >= 0 && !grid.ReadOnly && columns[column] is { Total: not null, Set: not null };
        grid.CellPainting += (_, e) =>
        {
            if (grid.IsPlus(e.RowIndex)) grid.PaintPlus(e);
            if (e.RowIndex < 0 || e.RowIndex >= rows.Count || e.ColumnIndex < 0) return;
            if (columns[e.ColumnIndex].Tag?.Invoke(rows[e.RowIndex]) is { } warm)
            {
                e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
                var text = $"{e.FormattedValue}";
                var width = Math.Min(TextWidth(text, Small) + S(18), e.CellBounds.Width - S(6));
                var label = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - width) / 2, e.CellBounds.Y + (e.CellBounds.Height - S(24)) / 2, width, S(24));
                Box(e.Graphics!, label, warm ? WarmPage : CoolPage, warm ? WarmPage : CoolPage, 24);
                Ui.Text(e.Graphics!, text, Small, label, warm ? Warm : Cool);
                e.Handled = true;
            }
            else if (HasSteps(e.ColumnIndex, e.RowIndex))
            {
                e.Paint(e.CellBounds, DataGridViewPaintParts.All);
                foreach (var plus in new[] { false, true })
                {
                    var button = new Rectangle(plus ? e.CellBounds.X + S(5) : e.CellBounds.Right - S(27), e.CellBounds.Y + (e.CellBounds.Height - S(22)) / 2, S(22), S(22));
                    Box(e.Graphics!, button, Page, Line, 10);
                    Ui.Text(e.Graphics!, plus ? "+" : "\u2212", Body, button, Mute);
                }
                e.Handled = true;
            }
        };
        grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || !HasSteps(e.ColumnIndex, e.RowIndex)) return;
            var step = e.X < S(30) ? 1 : e.X > grid.Columns[e.ColumnIndex].Width - S(30) ? -1 : 0;
            if (step == 0 || !grid.EndEdit()) return;
            var (column, row) = (columns[e.ColumnIndex], rows[e.RowIndex]);
            if (!column.Set!(row, $"{Math.Max(0, column.Total!(row) + step)}")) return;
            grid.InvalidateCell(e.ColumnIndex, e.RowIndex);
            if (totals) grid.InvalidateRow(rows.Count);
            grid.Edited?.Invoke();
        };
        grid._acts = cell =>
        {
            var (writes, plus) = (!grid.ReadOnly && columns.Any(c => c.Set != null), grid.IsPlus(cell.RowIndex));
            Action Key(Keys keys) => () => grid.OnKeyDown(new KeyEventArgs(keys));
            var copy = new Act("کپی", plus ? null : Key(Keys.Control | Keys.C), "Ctrl+C");
            return !writes ? [copy] :
            [
                new("برش", plus ? null : Key(Keys.Control | Keys.X), "Ctrl+X"), copy, new("چسباندن", Key(Keys.Control | Keys.V), "Ctrl+V"),
                new("پاک کردن خانه‌ها", plus ? null : Key(Keys.Delete), "Delete"),
                .. grid.Add == null ? Array.Empty<Act?>() : [null, new("ردیف تازه", grid.NewRow, "Ctrl+N"), new("تکرار ردیف", plus ? null : () => grid.AddRow([.. grid.Chosen().Order()]))],
            ];
        };
        grid.CellToolTipTextNeeded += (_, e) => { if (grid.IsPlus(e.RowIndex)) e.ToolTipText = "ردیف تازه"; };
        grid.CellMouseClick += (_, e) => { if (e.Button == MouseButtons.Left && grid.IsPlus(e.RowIndex)) grid.NewRow(); };
        grid.RowCount = rows.Count + (totals ? 1 : 0);
        if (!totals) return grid;

        var sum = grid.Rows[rows.Count];
        sum.ReadOnly = true;
        sum.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Head, SelectionBackColor = Head, Font = Bold };
        return grid;
    }

    /// <summary>The rows with a selected cell, last one first, so that they can be removed in this order.</summary>
    public List<int> Chosen() => SelectedCells.Cast<DataGridViewCell>().Select(c => c.RowIndex).Where(r => r < _rows.Count).Distinct().OrderDescending().ToList();

    /// <summary>After the owner of the rows added or removed some.</summary>
    public void Fit() => RowCount = _rows.Count + (Add != null ? 1 : 0);

    bool IsPlus(int row) => Add != null && row == _rows.Count;

    /// <summary>Adds a row at the end and starts typing in its first cell.</summary>
    public void NewRow()
    {
        if (AddRow()) _typed = BeginEdit(true);
    }

    bool AddRow(params int[] copies)
    {
        if (Add == null || !EndEdit()) return false;
        var row = _rows.Count;
        if (copies.Length == 0) Add(null);
        foreach (var copy in copies) Add(copy);
        Fit();
        Edited?.Invoke();
        CurrentCell = this[Columns.GetFirstColumn(DataGridViewElementStates.Visible, DataGridViewElementStates.ReadOnly)!.Index, row];
        return Focus();
    }

    /// <summary>One field over the whole width, with the plus in its first cell.</summary>
    void PaintPlus(DataGridViewCellPaintingEventArgs e)
    {
        using var back = new SolidBrush(CurrentCellAddress.Y == e.RowIndex ? Pick : Page);
        e.Graphics!.FillRectangle(back, e.CellBounds with { Height = e.CellBounds.Height - 1 });
        if (e.ColumnIndex == Columns.GetFirstColumn(DataGridViewElementStates.Visible)!.Index)
        {
            var button = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - S(22)) / 2, e.CellBounds.Y + (e.CellBounds.Height - S(22)) / 2, S(22), S(22));
            Box(e.Graphics, button, Page, Line, 10);
            Ui.Text(e.Graphics, "+", Body, button, Mute);
        }
        e.Handled = true;
    }

    protected override void OnCurrentCellChanged(EventArgs e)
    {
        base.OnCurrentCellChanged(e);
        // Its cells are painted as one.
        if (Add != null && RowCount > _rows.Count) InvalidateRow(_rows.Count);
    }

    /// <summary>The cell was opened by typing over it, not to change its text.</summary>
    bool _typed;

    /// <summary>A key that starts typing on the plus makes the new row first, and then goes into it.</summary>
    protected override bool ProcessKeyEventArgs(ref Message m)
    {
        const int KeyDown = 0x100;
        if (m.Msg != KeyDown || CurrentCell?.KeyEntersEditMode(new KeyEventArgs((Keys)m.WParam | ModifierKeys)) != true) return base.ProcessKeyEventArgs(ref m);
        if (IsPlus(CurrentCellAddress.Y)) AddRow();
        var done = base.ProcessKeyEventArgs(ref m);
        _typed = IsCurrentCellInEditMode;
        return done;
    }

    protected override void OnCellEndEdit(DataGridViewCellEventArgs e)
    {
        _typed = false;
        base.OnCellEndEdit(e);
    }

    /// <summary>The keys that work as in Excel instead of the grid's own way. True when nothing is left to do.</summary>
    bool EntryKey(Keys keys)
    {
        switch (keys)
        {
            // Enter closes the cell and stays on it; the grid's own Enter leaves the row. An open list takes it first.
            case Keys.Enter when IsCurrentCellInEditMode && EditingControl is not ComboBox { DroppedDown: true }:
                EndEdit();
                return Focus();
            case Keys.Enter or Keys.F2 when IsPlus(CurrentCellAddress.Y):
                NewRow();
                return true;
            // For Tab the plus is one stop: on to the next control, or back to the row above.
            case Keys.Tab or (Keys.Shift | Keys.Tab) when IsPlus(CurrentCellAddress.Y):
                CurrentCell = this[(keys == Keys.Tab ? Columns.GetLastColumn(DataGridViewElementStates.Visible, 0) : Columns.GetFirstColumn(DataGridViewElementStates.Visible))!.Index, _rows.Count];
                return false;
            // After F2, a double click or a click into the text the arrows move the text cursor.
            case Keys.Left or Keys.Right or Keys.Up or Keys.Down when _typed && EditingControl is TextBoxBase { SelectionLength: 0 } box && box.SelectionStart == box.TextLength:
                return EndEdit() && Focus() && ProcessDataGridViewKey(new KeyEventArgs(keys));
            default: return false;
        }
    }

    /// <summary>Unless Excel's typing mode above took it, an arrow beside the text cursor never leaves the cell. The grid's own rule mistakes the ends of numbers and Latin text in a right-to-left cell.</summary>
    protected override bool ProcessKeyPreview(ref Message m) =>
        !(EditingControl is TextBoxBase && (Keys)m.WParam is Keys.Left or Keys.Right) && base.ProcessKeyPreview(ref m);

    protected override void OnEditingControlShowing(DataGridViewEditingControlShowingEventArgs e)
    {
        base.OnEditingControlShowing(e);
        if (e.Control is TextBoxBase) e.Control.ContextMenuStrip = RightClick.Menu;
    }

    protected override void WndProc(ref Message m)
    {
        const int ContextMenu = 0x7B;
        if (m.Msg == ContextMenu && _acts != null) ShowMenu(m.LParam == -1);
        else base.WndProc(ref m);
    }

    /// <summary>The menu of the cell under the mouse, or of the current one for the menu key and Shift+F10.</summary>
    void ShowMenu(bool keyboard)
    {
        var at = PointToClient(MousePosition);
        var hit = HitTest(at.X, at.Y);
        if (!EndEdit() || (keyboard ? CurrentCell : hit.Type == DataGridViewHitTestType.Cell ? this[hit.ColumnIndex, hit.RowIndex] : null) is not { } cell) return;
        // A click inside the selection is meant for all of it.
        if (!cell.Selected) CurrentCell = cell;
        cell.Selected = true;
        if (keyboard && GetCellDisplayRectangle(cell.ColumnIndex, cell.RowIndex, true) is var r) at = new Point(r.Right, r.Bottom);
        RightClick.Show(this, at, _acts!(cell).Concat(More?.Invoke(cell) ?? []));
    }

    protected EntryGrid()
    {
        (Dock, VirtualMode, DoubleBuffered) = (DockStyle.Fill, true, true);
        (AllowUserToAddRows, AllowUserToDeleteRows, AllowUserToResizeRows, RowHeadersVisible, MultiSelect) = (false, false, false, false, false);
        (BorderStyle, CellBorderStyle, ColumnHeadersBorderStyle) = (BorderStyle.None, DataGridViewCellBorderStyle.Single, DataGridViewHeaderBorderStyle.Single);
        (BackgroundColor, GridColor, EnableHeadersVisualStyles) = (Page, Line, false);
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        // Long headers and texts wrap, so that no table has to scroll sideways.
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
        RowTemplate.Height = RowTemplate.MinimumHeight = S(36);
        DefaultCellStyle = Style(Page, Ink, Pick);
        ColumnHeadersDefaultCellStyle = Style(Head, Mute, Head);
        ColumnHeadersDefaultCellStyle.Font = Small;
        // Right-to-left cells leave their bottom corner pixel unpainted, which shows as black dots.
        CellPainting += (_, e) =>
        {
            using var line = new SolidBrush(Line);
            e.Graphics!.FillRectangle(line, e.CellBounds);
        };
        DataError += (_, e) => e.ThrowException = false;
        // The rows get their height last, and the bar they need takes some of the width. Only when it appears: fitting can hide and show it again, and following both would never end.
        VerticalScrollBar.VisibleChanged += (_, _) => { if (IsHandleCreated && VerticalScrollBar.Visible) BeginInvoke(() => Refit(true)); };
    }

    /// <summary>The wanted proportions, and the ones last given to the grid. A difference means that the user has dragged a column.</summary>
    float[] _weights = [], _fitted = [];
    /// <summary>The width the columns were last fitted to.</summary>
    int _width;

    float[] Weights() => [.. Columns.Cast<DataGridViewColumn>().Select(c => c.FillWeight)];

    /// <summary>Tables with the same headers share their column widths.</summary>
    string Key => string.Join("|", Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText));

    protected override void OnColumnAdded(DataGridViewColumnEventArgs e)
    {
        // A header wraps between its words, never inside one.
        e.Column.MinimumWidth = Math.Max(e.Column.MinimumWidth, e.Column.HeaderText.Split(' ').Max(word => TextWidth(word, Small)) + S(16));
        base.OnColumnAdded(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        (_weights, _width) = (Settings.Current.Widths.GetValueOrDefault(Key) ?? Weights(), 0);
        Refit(VerticalScrollBar.Visible);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Refit(VerticalScrollBar.Visible);
    }

    /// <summary>Shares the width by the wanted proportions, after every column has its least width. The grid's own sharing misses the total by some pixels when many columns are at their least.</summary>
    void Refit(bool bar)
    {
        var width = ClientSize.Width - (bar ? VerticalScrollBar.Width : 0);
        if (_weights.Length == 0 || width == _width) return;
        _width = width;
        var shown = Columns.Cast<DataGridViewColumn>().Where(c => c.Visible).ToList();
        ScrollBars = shown.Sum(c => c.MinimumWidth) > width ? ScrollBars.Both : ScrollBars.Vertical;
        var free = shown.ToList();
        float Share() => (width - shown.Except(free).Sum(c => c.MinimumWidth)) / free.Sum(c => _weights[c.Index]);
        while (free.Count > 0 && Share() is var least && free.RemoveAll(c => _weights[c.Index] * least < c.MinimumWidth) > 0) { }
        var share = free.Count > 0 ? Share() : 0;
        foreach (var c in shown) c.FillWeight = free.Contains(c) ? _weights[c.Index] * share : c.MinimumWidth;
        _fitted = Weights();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (IsDisposed || Weights() is var now && now.SequenceEqual(_fitted)) return;
        Settings.Current.Widths[Key] = _weights = _fitted = now;
        Settings.Current.Save();
    }

    bool _painting;

    /// <summary>In a right-to-left cell the number in front of a Latin code, as in 1071-PI-SIC, would be drawn behind it. The mark is only painted, so it never gets into the data or the clipboard.</summary>
    protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
    {
        base.OnCellFormatting(e);
        if (_painting && e is { RowIndex: >= 0, Value: string text } && Columns[e.ColumnIndex] is DataGridViewTextBoxColumn && Regex.IsMatch(text, @"^\P{L}*\d\P{L}*[A-Za-z]")) e.Value = "\u200E" + text;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // While it is disposed, the closing text box makes the grid paint once more, already without its scroll bars.
        if (VerticalScrollBar == null) return;
        _painting = true;
        try { base.OnPaint(e); }
        finally { _painting = false; }
        if (SortMark is var (column, down) && GetCellDisplayRectangle(column, -1, true) is { Width: > 0 } header)
        {
            var (x, y, size) = (header.X + header.Width / 2, header.Y + S(2), S(4));
            using var arrow = new SolidBrush(Strong);
            Point[] shape = down ? [new(x - size, y), new(x + size, y), new(x, y + size)] : [new(x - size, y + size), new(x + size, y + size), new(x, y)];
            e.Graphics.FillPolygon(arrow, shape);
        }
        // The outside box, around the cells and not around the empty space under them.
        var height = Math.Min(ColumnHeadersHeight + Rows.GetRowsHeight(DataGridViewElementStates.Visible) - VerticalScrollingOffset, ClientSize.Height);
        using var pen = new Pen(Edge);
        e.Graphics.DrawRectangle(pen, VerticalScrollBar.Visible ? VerticalScrollBar.Width : 0, 0, ClientSize.Width - 1 - (VerticalScrollBar.Visible ? VerticalScrollBar.Width : 0), height - 1);
    }

    protected override void OnScroll(ScrollEventArgs e)
    {
        base.OnScroll(e);
        // Scrolling moves the painted picture, and the outside box with it.
        Invalidate();
    }

    /// <summary>A block of cells pasted while a cell is being typed in is meant for the table, not for that one cell.</summary>
    public bool PasteBlock()
    {
        if (!IsCurrentCellInEditMode || !Block() || !EndEdit()) return false;
        Focus();
        OnKeyDown(new KeyEventArgs(Keys.Control | Keys.V));
        return true;

        static bool Block()
        {
            try { return Clipboard.GetText().TrimEnd('\r', '\n').AsSpan().ContainsAny('\t', '\n'); }
            catch (ExternalException) { return false; }
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys) => EntryKey(keys) || keys == (Keys.Control | Keys.V) && PasteBlock() || base.ProcessCmdKey(ref msg, keys);

    protected static DataGridViewCellStyle Style(Color back, Color ink, Color selected) => new()
    {
        BackColor = back, ForeColor = ink, SelectionBackColor = selected, SelectionForeColor = ink, Font = Body,
        Padding = new Padding(S(2), S(5), S(2), S(5)), Alignment = DataGridViewContentAlignment.MiddleCenter, WrapMode = DataGridViewTriState.True,
    };
}

/// <summary>A choice that asks for the height of its wrapped text; the standard one always asks for a single line.</summary>
class ListCell : DataGridViewComboBoxCell
{
    protected override Size GetPreferredSize(Graphics graphics, DataGridViewCellStyle style, int row, Size limit)
    {
        var size = base.GetPreferredSize(graphics, style, row, limit);
        if (limit.Width <= 0 || row < 0) return size;
        var text = MeasureTextHeight(graphics, $"{GetValue(row)}", style.Font!, Math.Max(1, limit.Width - style.Padding.Horizontal - S(6)), TextFormatFlags.WordBreak);
        return size with { Height = Math.Max(size.Height, text + style.Padding.Vertical + S(3)) };
    }
}

/// <summary>The list under the date: thirty days, newest first, with report number and headcount.</summary>
class DayList : EntryGrid
{
    public const int Length = 30;
    List<DateOnly> _days = [];
    Dictionary<DateOnly, DaySummary> _reports = [];

    /// <summary>Raised by a click or the Enter key, not by moving through the list with the arrows.</summary>
    public event Action<DateOnly>? Picked;

    public DayList()
    {
        (ReadOnly, SelectionMode) = (true, DataGridViewSelectionMode.FullRowSelect);
        RowTemplate.Height = RowTemplate.MinimumHeight = S(30);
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
