using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>The main menu: the buttons of one tab, at their places in the old program. Prints its reports itself and leaves the rest to go.</summary>
class MenuPage : Panel
{
    readonly IReportStore _store;
    readonly Lookups _lookups;
    readonly Action<MenuEntry> _go;
    readonly Panel _pane = new() { Dock = DockStyle.Fill, AutoScroll = true, RightToLeft = RightToLeft.No };
    readonly Label _message = new() { Dock = DockStyle.Top, Height = S(36), Visible = false, BackColor = BadPage, ForeColor = Bad, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(12), 0, S(12), 0), AutoEllipsis = true };
    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    TextBox _from = null!, _to = null!;
    ComboBox _filter = null!, _number = null!;
    CheckBox _tick = null!;
    MenuTab? _tab;

    public MenuPage(IReportStore store, Lookups lookups, Action<MenuEntry> go)
    {
        (_store, _lookups, _go, Dock, Padding) = (store, lookups, go, DockStyle.Fill, new Padding(S(24), S(14), S(24), S(20)));
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(4), S(4), S(4), S(12)) };
        card.Controls.Add(_pane);
        Controls.AddRange([card, _message, _progress]);
    }

    public void Show(MenuTab tab)
    {
        if (tab == _tab) return;
        _tab = tab;
        ShowMessage("");
        _pane.SuspendLayout();
        foreach (var old in _pane.Controls.Cast<Control>().ToList()) old.Dispose();
        // Places the old window has for its smaller letters.
        foreach (var item in tab.Items)
        {
            var control = Make(item);
            control.SetBounds(S(item.X * 7 / 5), S(18 + item.Y * 17 / 10), S(item.Width * 7 / 5), S(36));
            _pane.Controls.Add(control);
        }
        _pane.ResumeLayout(true);
    }

    Control Make(MenuEntry item)
    {
        TextBox Date(DateOnly day) => new() { Text = Shamsi.Short(day), BorderStyle = BorderStyle.None, MaxLength = 10, AccessibleName = item.Text, RightToLeft = RightToLeft.Yes };
        var today = DateOnly.FromDateTime(DateTime.Today);
        switch (item.Kind)
        {
            case MenuKind.Label: return new Label { Text = item.Text, ForeColor = Mute, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            case MenuKind.Text: return new Field(new TextBox { BorderStyle = BorderStyle.None, AccessibleName = item.Text, ReadOnly = true }) { Enabled = false };
            case MenuKind.From: return new Field(_from = Date(today.AddDays(-29)));
            case MenuKind.To: return new Field(_to = Date(today));
            case MenuKind.Tick:
                _tick = new CheckBox { Text = item.Text, ForeColor = Ink };
                _tick.CheckedChanged += (_, _) =>
                {
                    _filter.Enabled = _tick.Checked;
                    if (_tick.Checked) _filter.Focus();
                };
                return _tick;
            case MenuKind.Filter:
                _filter = new ComboBox { FlatStyle = FlatStyle.Flat, MaxLength = 100, Enabled = false, AccessibleName = item.Place == OldMenu.Machines ? "Machin" : "Material", RightToLeft = RightToLeft.Yes };
                _ = Fill(_filter, async () => item.Place == OldMenu.Machines ? [.. _lookups.Machines.Select(m => m.Name).Distinct()]
                    // The first two columns are the names.
                    : [.. (await _store.GetAllRows("Tbl_Kala")).Select(r => r.Values[1] != "" ? r.Values[1] : r.Values[0]).Where(n => n != "").Distinct().Order()]);
                return new Field(_filter);
            case MenuKind.Number:
                _number = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, DisplayMember = nameof(DaySummary.ReportNo), AccessibleName = item.Text };
                _ = Fill(_number, async () => [.. (await _store.GetDays(DateOnly.MinValue, DateOnly.MaxValue)).Where(d => d.ReportNo != "").OrderByDescending(d => d.ReportDate)]);
                return new Field(_number);
            case MenuKind.Clear:
                var clear = new ActionButton("\u21BB", sign: Again) { AccessibleName = "پاک کردن گزینه‌ها" };
                clear.Click += (_, _) => (_filter.Text, _tick.Checked, _from.Text, _to.Text) = ("", false, Shamsi.Short(today.AddDays(-29)), Shamsi.Short(today));
                return clear;
            default:
                var button = new ActionButton(item.Text, item.Does is MenuDoes.Print or MenuDoes.Day && item.Place == OldMenu.All ? Look.Primary : Look.Plain)
                {
                    Enabled = OldMenu.May(_lookups, item) && (item.Does != MenuDoes.People || _store is SqlStore), RightToLeft = RightToLeft.Yes,
                };
                button.Click += async (_, _) =>
                {
                    if (item.Does is MenuDoes.Page or MenuDoes.People) _go(item);
                    else await Report(item);
                };
                return button;
        }
    }

    async Task Fill(ComboBox box, Func<Task<object[]>> read)
    {
        try
        {
            var items = await read();
            if (!box.IsDisposed) box.Items.AddRange(items);
        }
        // Someone without the right to the list has the button off too.
        catch (StoreException) { }
    }

    async Task Report(MenuEntry item)
    {
        ShowMessage("");
        (_pane.Enabled, _progress.Visible) = (false, true);
        try
        {
            if (item.Does == MenuDoes.Day)
            {
                if (_number.SelectedItem is not DaySummary { ReportDate: var day }) throw new StoreException("شماره گزارش روزانه را انتخاب کنید.");
                PrintFile.Open(item.Place == OldMenu.Materials ? Core.Print.Sheet(await OldMenu.Report(item.Place).Make(_store, new(day, day, "", 0, new("", "", ""))), PrintFile.Font())
                    : Core.Print.Report([await _store.Get(day)], _lookups, PrintFile.Font(), item.Place));
                return;
            }
            if (!Shamsi.TryParse(_from.Text, out var from) || !Shamsi.TryParse(_to.Text, out var to)) throw new StoreException("تاریخ را به شکل ۱۴۰۵/۱۰/۰۱ وارد کنید.");
            var kind = OldMenu.Report(item.Place);
            var ask = new Ask(from, to, _tick.Checked ? _filter.Text.Trim() : "", 0, new("", "", ""));
            var sheet = await Task.Run(() => kind.Make(_store, ask));
            if (IsDisposed) return;
            if (item.Does == MenuDoes.Print) PrintFile.Open(Core.Print.Sheet(sheet, PrintFile.Font()));
            else ExcelFile.Save(this, ExcelFile.Today(kind.Title), [new(kind.Title, sheet.Columns, Excel.Cells(sheet.Rows.Concat(sheet.Sums)))]);
        }
        catch (StoreException e) { if (!IsDisposed) ShowMessage(e.Message); }
        finally { if (!IsDisposed) (_pane.Enabled, _progress.Visible) = (true, false); }
    }

    void ShowMessage(string text) => (_message.Text, _message.Visible) = (text, text != "");
}
