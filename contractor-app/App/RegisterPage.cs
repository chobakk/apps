using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>The lists of one module: search, edit, page through and print.</summary>
partial class RegisterPage : Panel, IShortcuts
{
    /// <summary>Values are what is on screen, Stored is what the database gave; a new row has Id 0.</summary>
    record Line(Row Stored, string[] Values);
    record State(List<Line> Lines, List<Row> Removed);

    readonly IReportStore _store;
    readonly Lookups _lookups;
    readonly Panel _table = new() { Dock = DockStyle.Fill };
    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    readonly Label _message = new() { Dock = DockStyle.Top, Height = S(36), Visible = false, BackColor = BadPage, ForeColor = Bad, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(20), 0, S(20), 0), AutoEllipsis = true };
    readonly Label _state = new() { Dock = DockStyle.Fill, ForeColor = Mute, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(12), 0, S(12), 0) };
    readonly Label _count = new() { Dock = DockStyle.Fill, ForeColor = Mute, TextAlign = ContentAlignment.MiddleLeft };
    readonly TextBox _box = new() { BorderStyle = BorderStyle.None, AccessibleName = "جستجو", MaxLength = 100 };
    readonly System.Windows.Forms.Timer _typing = new() { Interval = 500 };
    readonly ActionButton _add = new("افزودن ردیف"), _remove = new("حذف ردیف"), _print = new("چاپ"), _undo = new("لغو تغییرات"), _save = new("ذخیره", Look.Primary);
    readonly ActionButton _newer = new("جدیدتر", Look.Quiet), _older = new("قدیمی‌تر", Look.Quiet), _excel = new("خروجی اکسل", Look.Quiet);

    Register _register;
    Dictionary<Register, TabButton> _tabs = [];
    EntryGrid _grid = null!;
    List<Line> _lines = [];
    readonly List<Row> _removed = [];
    /// <summary>Labels by id for each table the register points at; null until loaded for this register.</summary>
    Dictionary<string, Dictionary<string, string>>? _labels;
    string _search = "", _sort = "";
    History<State> _history = new(new([], []));
    int _skip, _total, _load;
    bool _dirty, _loading, _saving, _refused;

    /// <summary>The first load of the rows, or of the list last gone to.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Changed since it was read, even if only by an empty new row.</summary>
    public bool Touched => _history.CanUndo;

    /// <summary>A list nobody edits, or a user who may only look at it.</summary>
    bool Locked => _register.ReadOnly || Access.Level(_lookups.Rights, _register.Module) < 2;

    public RegisterPage(IReportStore store, string module, Lookups lookups)
    {
        var registers = Registers.All.Where(r => r.Module == module && (lookups.Office || r.Open) && lookups.Has(r.Name)).ToArray();
        _lookups = lookups;
        (_store, _register, Dock, Padding) = (store, registers[0], DockStyle.Fill, new Padding(S(24), S(14), S(24), S(20)));
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(2), S(4), S(2), S(6)) };
        // Docking runs from the last added control to the first, so the filling one goes in first.
        card.Controls.Add(_table);
        card.Controls.Add(Footer());
        card.Controls.Add(TabStrip(registers));
        Controls.Add(card);
        Controls.Add(_message);
        Controls.Add(CommandBar(module));
        Controls.Add(_progress);
        ShowRows();
        Disposed += (_, _) =>
        {
            _load++;
            _typing.Dispose();
        };
    }

    protected override async void OnCreateControl()
    {
        base.OnCreateControl();
        if (_load == 0) await (Loaded = LoadRows());
    }

    /// <summary>Goes to one list of the module.</summary>
    public void Pick(string table)
    {
        if (_tabs.Keys.FirstOrDefault(r => r.Name == table) is { } register) _tabs[register].Checked = true;
    }

    /// <summary>False while saving, or when the user wants to keep the unsaved changes.</summary>
    /// <summary>Nothing typed here would be lost.</summary>
    public bool Clean => !_saving && !_dirty && !_grid.IsCurrentCellDirty;

    public bool MayDiscard()
    {
        if (_saving) return false;
        _grid.EndEdit();
        return !_dirty || Confirm(this, "تغییرات این فهرست ذخیره نشده است. بدون ذخیره ادامه می‌دهید؟");
    }

    // ---- data ----

    /// <summary>Reads the rows on screen again without holding the user up. What they did meanwhile wins.</summary>
    public Task Reread() => _loading || _saving || Touched ? Task.CompletedTask : LoadRows(true);

    async Task LoadRows(bool quiet = false)
    {
        var (load, register) = (++_load, _register);
        bool Stale() => load != _load || quiet && (Touched || _saving || _grid.IsCurrentCellDirty);
        if (!quiet)
        {
            (_dirty, _loading, _progress.Visible, _table.Enabled) = (false, true, true, false);
            ShowMessage("");
            UpdateState();
        }
        try
        {
            var labels = quiet ? null : _labels;
            labels ??= await GetLabels(register);
            var page = await _store.GetRows(register.Name, _search, _skip, _sort);
            if (Stale()) return;
            if (quiet)
            {
                if (!_message.Visible && page.Total == _total && Same(page.Rows, _lines.Select(l => l.Stored)) && Same(labels, _labels)) return;
                ShowMessage("");
            }
            _labels = labels;
            (_lines, _total) = (page.Rows.Select(r => new Line(r, [.. r.Values])).ToList(), page.Total);
        }
        catch (StoreException e)
        {
            if (Stale()) return;
            (_lines, _total) = ([], 0);
            ShowMessage(e.Message);
        }
        if (_lines.Count == 0 && _total > 0 && _skip > 0)
        {
            // The last page went away with its rows.
            _skip = (_total - 1) / Registers.PageSize * Registers.PageSize;
            await LoadRows();
            return;
        }
        (_loading, _progress.Visible, _table.Enabled) = (false, false, true);
        _removed.Clear();
        _history = new(Snap());
        if (quiet) Redraw(_table, false);
        ShowRows();
        if (quiet) Redraw(_table, true);
    }

    async Task<Dictionary<string, Dictionary<string, string>>> GetLabels(Register register)
    {
        var tables = register.Columns.Select(c => c.Ref).OfType<string>().Distinct().ToList();
        var lists = await Task.WhenAll(tables.Select(_store.GetChoices));
        return tables.Zip(lists).ToDictionary(t => t.First, t => t.Second.GroupBy(c => c.Label.Trim())
            .SelectMany(g => g.Select(c => (c.Id, Label: g.Key == "" ? Code($"{c.Id}") : g.Count() > 1 ? $"{g.Key} ({Code($"{c.Id}")})" : g.Key)))
            .ToDictionary(c => $"{c.Id}", c => c.Label));
    }

    static string Code(string id) => Shamsi.Digits($"کد {id}");

    /// <summary>Untouched new rows are left out.</summary>
    List<RowChange> Changes() =>
    [
        .. _removed.Select(r => new RowChange(r.Id, r.Version, null)),
        .. _lines.Where(l => !l.Values.SequenceEqual(l.Stored.Values)).Select(l => new RowChange(l.Stored.Id, l.Stored.Version, l.Values)),
    ];

    async Task Save()
    {
        _grid.EndEdit();
        // The click on save itself makes the grid read the last typed value; if that was refused the user must see it first.
        if (_refused)
        {
            _refused = false;
            return;
        }
        var changes = Changes();
        if (changes.Count == 0)
        {
            Check();
            return;
        }
        if (Registers.Validate(_register, changes) is { Count: > 0 } errors)
        {
            ShowMessage(string.Join(" ", errors));
            return;
        }
        (_saving, Enabled, _progress.Visible) = (true, false, true);
        try
        {
            await _store.SaveRows(_register.Name, changes);
            // Gone from the screen first: if the reload fails, a second save must not add the same rows again.
            _lines.Clear();
            _removed.Clear();
            ShowRows();
            if (changes.Any(c => c.Id == 0)) _skip = 0;
            await LoadRows();
        }
        catch (StoreException e) { ShowMessage(e.Message); }
        finally { (_saving, Enabled, _progress.Visible) = (false, true, false); }
    }

    async Task Search()
    {
        _typing.Stop();
        if (!MayDiscard())
        {
            _box.Text = _search;
            _typing.Stop();
            return;
        }
        (_search, _skip) = (_box.Text.Trim(), 0);
        await LoadRows();
    }

    async Task Turn(int rows)
    {
        if (!MayDiscard()) return;
        _skip = Math.Max(0, _skip + rows);
        await LoadRows();
    }

    async Task Switch(Register register)
    {
        // Rows of the old list must never be saved into the new one, so they go before anything is awaited.
        (_register, _labels, _search, _skip, _total, _lines) = (register, null, "", 0, 0, []);
        _removed.Clear();
        _sort = "";
        _box.Text = "";
        _typing.Stop();
        Redraw(_table, false);
        ShowRows();
        var load = LoadRows();
        await Briefly(load);
        if (register == _register) Redraw(_table, true);
        await load;
    }

    void Touch()
    {
        _history.Add(Snap());
        Check();
    }

    /// <summary>A copy, since the lines on screen are edited in place.</summary>
    State Snap() => new(Copy(_lines), [.. _removed]);
    static List<Line> Copy(List<Line> lines) => lines.ConvertAll(l => l with { Values = [.. l.Values] });

    void Undo(bool back)
    {
        if (_loading || _saving) return;
        _grid.CancelEdit();
        _grid.EndEdit();
        if (!_history.Move(back, out var state)) return;
        // The grid shows this very list.
        _lines.Clear();
        _lines.AddRange(Copy(state.Lines));
        _removed.Clear();
        _removed.AddRange(state.Removed);
        _grid.Fit();
        _grid.Invalidate();
        Check();
    }

    /// <summary>By a column name, with a minus for last first, or empty for newest first.</summary>
    async Task Sort(string sort)
    {
        if (_loading || !MayDiscard()) return;
        (_sort, _skip) = (sort, 0);
        await LoadRows();
    }

    async Task Reload()
    {
        if (_loading || !MayDiscard()) return;
        _labels = null;
        await LoadRows();
    }

    async Task Export()
    {
        _grid.EndEdit();
        if (_dirty)
        {
            ShowMessage("فایل اکسل از داده‌های ذخیره‌شده ساخته می‌شود. اول تغییرات را ذخیره یا لغو کنید.");
            return;
        }
        (_saving, Enabled, _progress.Visible) = (true, false, true);
        try
        {
            var cols = _register.Columns.Index().Where(c => _grid.Columns[c.Index].Visible).ToList();
            var rows = await _store.GetAllRows(_register.Name, _search, _sort);
            ExcelFile.Save(this, ExcelFile.Today(_register.Title), [new(_register.Title, [.. cols.Select(c => (c.Item.Title, c.Item.Weight))], rows.ConvertAll(r => cols.Select(c => Amount(c.Item, r.Values[c.Index]) is { } number ? number : (object)Show(c.Item, r.Values[c.Index])).ToArray()))]);
        }
        catch (StoreException e) { ShowMessage(e.Message); }
        finally { (_saving, Enabled, _progress.Visible) = (false, true, false); }
    }

    public bool Shortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.S: _save.PerformClick(); return true;
            case Keys.Control | Keys.N: _add.PerformClick(); return true;
            case Keys.Control | Keys.P: _print.PerformClick(); return true;
            case Keys.Control | Keys.Z: Undo(true); return true;
            case Keys.Control | Keys.Y: Undo(false); return true;
            case Keys.F5: _ = Reload(); return true;
            case Keys.Control | Keys.F:
                _box.Focus();
                _box.SelectAll();
                return true;
            default: return false;
        }
    }

    void Check()
    {
        _dirty = Changes().Count > 0;
        ShowMessage("");
        UpdateState();
    }

    Line NewLine() => new(new Row { Values = Enumerable.Repeat("", _register.Columns.Length).ToArray() }, Enumerable.Repeat("", _register.Columns.Length).ToArray());

    void RemoveRow()
    {
        var rows = _grid.Chosen();
        if (rows.Count == 0) return;
        _grid.CancelEdit();
        _grid.EndEdit();
        foreach (var row in rows)
        {
            if (_lines[row].Stored is { Id: > 0 } stored) _removed.Add(stored);
            _lines.RemoveAt(row);
        }
        _grid.Fit();
        _grid.Invalidate();
        Touch();
    }

    void PrintRows()
    {
        _grid.EndEdit();
        var about = _count.Text + (_search == "" ? "" : $" - جستجو: {_search}") + (_dirty ? " - شامل تغییرات ذخیره نشده" : "");
        try { PrintFile.Open(Core.Print.Table(_register, about, _lines.Select(l => _register.Columns.Zip(l.Values, Show).ToArray()).ToList(), PrintFile.Font())); }
        catch (StoreException e) { ShowMessage(e.Message); }
    }

    // ---- values ----

    Dictionary<string, string> Labels(string table) => _labels?.GetValueOrDefault(table) ?? [];

    /// <summary>Computed totals may be larger than what can be typed.</summary>
    static decimal? Amount(Col col, string value) => col is { Ref: null, Kind: Kind.Int or Kind.Decimal } && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null;

    string Show(Col col, string value) => value == "" ? "" : col.Ref != null ? Labels(col.Ref).GetValueOrDefault(value) ?? Code(value)
        : Amount(col, value) is { } number ? Shamsi.Digits($"{number:#,0.##}")
        : !Registers.TryParse(col, value, out var parsed) ? value : parsed switch
        {
            DateOnly { Year: > 622 } date => Shamsi.Short(date),
            bool yes => yes ? "بله" : "خیر",
            _ => value,
        };

    /// <summary>From what is typed or picked to the stored form, null when it means nothing.</summary>
    string? Read(Col col, string text) => text == "" ? "" : col switch
    {
        { Ref: { } table } => Labels(table).FirstOrDefault(l => l.Value == text).Key ?? _lines.SelectMany(l => l.Stored.Values).FirstOrDefault(v => Code(v) == text),
        { Kind: Kind.Bool } => text == "بله" ? "1" : "0",
        { Kind: Kind.Date } => Shamsi.TryParse(text, out var date) ? $"{date:yyyy-MM-dd}" : null,
        // A comma only counts between thousands: "12,5" is refused, not read as 125.
        { Kind: Kind.Int or Kind.Decimal } when Grouped().IsMatch(text) => text.Replace(",", ""),
        _ => text,
    };

    [GeneratedRegex(@"^-?\d{1,3}(,\d{3})+(\.\d*)?$")]
    private static partial Regex Grouped();

    // ---- screen ----

    void ShowRows()
    {
        foreach (var old in _table.Controls.Cast<Control>().ToList()) old.Dispose();
        var cols = _register.Columns;
        _grid = EntryGrid.For(_lines, cols.Select((col, i) => new Column<Line>(col.Title, col.Weight, l => Show(col, l.Values[i]), Locked ? null : (l, text) =>
        {
            if (Read(col, text.Trim()) is not { } value || !Registers.TryParse(col, value, out _)) return false;
            if (Show(col, value) != Show(col, l.Values[i])) l.Values[i] = value;
            return true;
        }, col.Ref != null ? Labels(col.Ref).Values : col.Kind == Kind.Bool ? ["بله", "خیر"] : _register.Open && col.Name == _register.Owner ? _lookups.Contractors : null, col.Ref == null && col.Kind is Kind.Int or Kind.Decimal)).ToArray());
        foreach (var (i, col) in cols.Index())
        {
            // A contractor owns every row on the screen.
            if (!_lookups.Office && col.Name == _register.Owner && col is { Ref: null } or { Ref: Registers.Contractors }) _grid.Columns[i].Visible = false;
            if (_sort.TrimStart('-') == col.Name) _grid.SortMark = (i, _sort[0] == '-');
            if (col.Kind == Kind.Text && _grid.Columns[i] is DataGridViewTextBoxColumn column) column.MaxInputLength = col.Size;
        }
        // Up, down, then back to newest first.
        _grid.ColumnHeaderMouseClick += async (_, e) => { if (e.Button == MouseButtons.Left && cols[e.ColumnIndex].Name is var name) await Sort(_sort == name ? "-" + name : _sort == "-" + name ? "" : name); };
        _grid.More = cell => Acts(cols[cell.ColumnIndex], $"{cell.Value}");
        if (!Locked) _grid.Add = from => _lines.Add(from is { } row ? NewLine() with { Values = [.. _lines[row].Values] } : NewLine());
        _grid.Notice += ShowMessage;
        _grid.Edited += Touch;
        _grid.Rejected += text =>
        {
            ShowMessage(text);
            _refused = true;
        };
        // Without this the save button would stay off until the typed cell is left.
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _save.Enabled = _undo.Enabled = true; };
        _grid.EditingControlShowing += (_, e) =>
        {
            if (cols[_grid.CurrentCell!.ColumnIndex] is { Ref: null, Kind: Kind.Int or Kind.Decimal }) e.Control.Text = e.Control.Text.Replace(",", "");
        };
        _table.Controls.Add(_grid);
        _count.Text = _total == 0 ? "ردیفی پیدا نشد" : Shamsi.Digits($"ردیف {_skip + 1:#,0} تا {_skip + _lines.Count:#,0} از {_total:#,0}");
        UpdateState();
    }

    IEnumerable<Act?> Acts(Col col, string value) =>
    [
        .. Locked ? Array.Empty<Act?>() : [new("حذف ردیف", _grid.Chosen().Count > 0 ? RemoveRow : null), new("برگرداندن آخرین تغییر", _history.CanUndo ? () => Undo(true) : null, "Ctrl+Z")],
        null,
        new("مرتب‌سازی از کم به زیاد", () => _ = Sort(col.Name)),
        new("مرتب‌سازی از زیاد به کم", () => _ = Sort("-" + col.Name)),
        // The search looks into texts and names only.
        new("جستجوی همین مقدار", value != "" && (col.Kind == Kind.Text || col.Ref != null) ? () => { _box.Text = value; _ = Search(); } : null),
        null,
        new("خروجی اکسل", _excel.Enabled ? _excel.PerformClick : null),
    ];

    void UpdateState()
    {
        _state.Text = _dirty ? "ذخیره نشده" : "";
        foreach (var button in new[] { _add, _remove, _undo, _save }) button.Visible = !Locked;
        _save.Enabled = _undo.Enabled = _dirty;
        _add.Enabled = _print.Enabled = !_loading;
        _excel.Enabled = !_loading && _total > 0;
        _remove.Enabled = !_loading && _lines.Count > 0;
        _newer.Enabled = !_loading && _skip > 0;
        _older.Enabled = !_loading && _skip + Registers.PageSize < _total;
    }

    void ShowMessage(string text)
    {
        _refused = false;
        _message.Text = text;
        _message.Visible = text != "";
    }

    Control TabStrip(Register[] registers)
    {
        var strip = Ruled(new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(44) + 1, WrapContents = false, Padding = new Padding(S(10), 0, S(12), 0) }, DockStyle.Bottom);
        _tabs = registers.ToDictionary(r => r, r => new TabButton(r.Title) { Checked = r == _register });
        foreach (var (register, tab) in _tabs)
        {
            tab.CheckedChanged += async (_, _) =>
            {
                if (!tab.Checked || register == _register) return;
                if (MayDiscard()) await (Loaded = Switch(register));
                else _tabs[_register].Checked = true;
            };
            strip.Controls.Add(tab);
        }
        return strip;
    }

    Control CommandBar(string module)
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = S(62), Padding = new Padding(0, S(8), 0, S(18)) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        foreach (var button in new[] { _add, _remove, _print, _undo, _save })
        {
            button.Margin = new Padding(0, 0, S(8), 0);
            actions.Controls.Add(button);
        }
        _add.Click += (_, _) => _grid.NewRow();
        _remove.Click += (_, _) => RemoveRow();
        _print.Click += (_, _) => PrintRows();
        _excel.Click += async (_, _) => await Export();
        _undo.Click += async (_, _) => await Turn(0);
        _save.Click += async (_, _) => await Save();
        _box.TextChanged += (_, _) =>
        {
            _typing.Stop();
            _typing.Start();
        };
        _typing.Tick += async (_, _) => await Search();
        _box.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await Search();
        };
        bar.Controls.Add(_state);
        bar.Controls.Add(new Field(_box) { Dock = DockStyle.Right, Width = S(200) });
        bar.Controls.Add(new Label { Text = "جستجو", ForeColor = Mute, Dock = DockStyle.Right, Width = TextWidth("جستجو", Body) + S(12), TextAlign = ContentAlignment.MiddleLeft });
        bar.Controls.Add(new Label { Text = module, Font = Title, Dock = DockStyle.Right, Width = TextWidth(module, Title) + S(28), TextAlign = ContentAlignment.MiddleLeft });
        bar.Controls.Add(actions);
        return bar;
    }

    Control Footer()
    {
        var bar = Ruled(new Panel { Dock = DockStyle.Bottom, Height = S(44), Padding = new Padding(S(12), S(4), S(20), S(4)) }, DockStyle.Top);
        (_newer.Dock, _older.Dock, _excel.Dock) = (DockStyle.Left, DockStyle.Left, DockStyle.Left);
        _newer.Click += async (_, _) => await Turn(-Registers.PageSize);
        _older.Click += async (_, _) => await Turn(Registers.PageSize);
        bar.Controls.Add(_count);
        bar.Controls.Add(_excel);
        bar.Controls.Add(_newer);
        bar.Controls.Add(_older);
        return bar;
    }
}

/// <summary>Picks one of many choices by typing any part of it.</summary>
class PickForm : Form
{
    /// <summary>Null when the user cancels.</summary>
    public static string? Ask(IWin32Window owner, string title, List<string> choices, string current, string typed)
    {
        using var form = new PickForm(title, choices, current, typed);
        return form.ShowDialog(owner) == DialogResult.OK ? (string?)form._list.SelectedItem : null;
    }

    readonly ListBox _list = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, BackColor = Page, ForeColor = Ink };

    PickForm(string title, List<string> choices, string current, string typed)
    {
        Text = title;
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, MinimizeBox, MaximizeBox, ShowInTaskbar, KeyPreview) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, false, false, false, true);
        (ClientSize, Padding) = (new Size(S(480), S(460)), new Padding(S(16)));
        var box = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "جستجو", PlaceholderText = "بخشی از نام یا کد را بنویسید" };
        var (pick, cancel) = (new ActionButton("انتخاب", Look.Primary) { Dock = DockStyle.Left, DialogResult = DialogResult.OK }, new ActionButton("انصراف") { Dock = DockStyle.Left, DialogResult = DialogResult.Cancel });
        var buttons = new Panel { Dock = DockStyle.Bottom, Height = S(44), Padding = new Padding(0, S(12), 0, 0) };
        buttons.Controls.AddRange([cancel, new Panel { Dock = DockStyle.Left, Width = S(8) }, pick]);
        Controls.AddRange([_list, new Panel { Dock = DockStyle.Top, Height = S(8) }, new Field(box) { Dock = DockStyle.Top, Height = S(34) }, buttons]);
        (AcceptButton, CancelButton, ActiveControl) = (pick, cancel, box);

        var keys = choices.Select(Shamsi.Key).ToList();
        void Filter()
        {
            var words = Shamsi.Key(box.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(choices.Where((_, i) => words.All(w => keys[i].Contains(w, StringComparison.OrdinalIgnoreCase))).ToArray());
            _list.EndUpdate();
            if (_list.Items.Count > 0) _list.SelectedIndex = words.Length == 0 ? Math.Max(0, _list.Items.IndexOf(current)) : 0;
            pick.Enabled = _list.Items.Count > 0;
        }
        box.Text = typed;
        Filter();
        box.TextChanged += (_, _) => Filter();
        Shown += (_, _) => box.Select(box.TextLength, 0);
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Up or Keys.Down) || _list.Items.Count == 0) return;
            e.Handled = true;
            _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, _list.Items.Count - 1);
        };
        _list.DoubleClick += (_, _) => { if (_list.SelectedItem != null) DialogResult = DialogResult.OK; };
    }
}

/// <summary>Asks where an Excel file goes, saves it there and opens it.</summary>
static class ExcelFile
{
    public static void Save(IWin32Window owner, string name, Tab[] tabs, bool english = false)
    {
        if (AskPath(owner, name, "Excel", "xlsx") is not { } path) return;
        try
        {
            File.WriteAllBytes(path, Excel.File(tabs, english));
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new StoreException("فایل ذخیره نشد. اگر همین فایل در اکسل باز است آن را ببندید و دوباره تلاش کنید.", e); }
        // Saved, but this computer has no program for it.
        catch (Win32Exception) { }
    }

    public static string Today(string title) => $"{title} {Shamsi.Latin(Shamsi.Short(DateOnly.FromDateTime(DateTime.Today)))}";

    /// <summary>Where to save, or null.</summary>
    public static string? AskPath(IWin32Window owner, string name, string kind, string extension)
    {
        using var save = new SaveFileDialog { Filter = $"{kind} (*.{extension})|*.{extension}", DefaultExt = extension, FileName = string.Join("-", name.Split(Path.GetInvalidFileNameChars())) };
        return save.ShowDialog(owner) == DialogResult.OK ? save.FileName : null;
    }
}

/// <summary>Turns a finished page into a PDF file with Edge, which every Windows 10 and 11 has, or Chrome, working unseen.</summary>
static class PdfFile
{
    public static async Task Save(IWin32Window owner, string name, string html)
    {
        if (ExcelFile.AskPath(owner, name, "PDF", "pdf") is not { } path) return;
        // Its own profile: with the user's one, an open browser would take the work over and this one would end at once.
        var folder = Directory.CreateTempSubdirectory("contractor-pdf-").FullName;
        try
        {
            var (page, made) = (Path.Combine(folder, "page.html"), Path.Combine(folder, "page.pdf"));
            await File.WriteAllTextAsync(page, html.Replace(Core.Print.OnOpen, ""));
            using var browser = Process.Start(new ProcessStartInfo(Browser(), ["--headless", "--disable-gpu", "--no-first-run", "--disable-extensions", "--no-pdf-header-footer", $"--user-data-dir={Path.Combine(folder, "profile")}", $"--print-to-pdf={made}", new Uri(page).AbsoluteUri]))!;
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await browser.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { browser.Kill(true); }
            if (new FileInfo(made) is not { Exists: true, Length: > 0 }) throw new StoreException("فایل PDF ساخته نشد. «چاپ» را بزنید و در پنجره چاپ «Save as PDF» را انتخاب کنید.");
            File.Copy(made, path, true);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new StoreException("فایل ذخیره نشد. اگر همین فایل باز است آن را ببندید و دوباره تلاش کنید.", e); }
        // Saved, but this computer has no program for it.
        catch (Win32Exception) when (File.Exists(path)) { }
        finally
        {
            // The browser's helpers may hold their files a little longer.
            for (var left = 5; left > 0; left--)
                try { Directory.Delete(folder, true); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
    }

    static string Browser() => (from name in new[] { "msedge.exe", "chrome.exe" }
        from root in new[] { Registry.LocalMachine, Registry.CurrentUser }
        select root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{name}")?.GetValue(null) as string into path
        where File.Exists(path?.Trim('"')) select path.Trim('"')).FirstOrDefault()
        ?? throw new StoreException("برای ساختن PDF مرورگر Edge یا Chrome لازم است و روی این رایانه پیدا نشد.");
}

/// <summary>Hands a finished page to the browser, which prints it or saves it as PDF.</summary>
static class PrintFile
{
    const string Name = "contractor-print-";

    public static string Font() => Convert.ToBase64String(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "Vazirmatn-Regular.ttf")));

    public static void Open(string html)
    {
        try
        {
            // Pages of this run stay: the browser may still be reading them.
            foreach (var old in new DirectoryInfo(Path.GetTempPath()).GetFiles(Name + "*.html").Where(f => f.LastWriteTime < Process.GetCurrentProcess().StartTime))
                try { old.Delete(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            var file = Path.Combine(Path.GetTempPath(), $"{Name}{Guid.NewGuid():N}.html");
            File.WriteAllText(file, html);
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new StoreException("صفحه چاپ باز نشد. مرورگر پیش‌فرض ویندوز را بررسی کنید.", e);
        }
    }
}
