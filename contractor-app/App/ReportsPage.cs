using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>The printouts for a period or an invoice: pick one, look at it, print it.</summary>
class ReportsPage : Panel, IShortcuts
{
    /// <summary>Invisible mark that keeps the full stop of "Contract no." at its end in a right-to-left table.</summary>
    const string LeftToRight = "\u200E";
    readonly IReportStore _store;
    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    readonly Label _message = new() { Dock = DockStyle.Top, Height = S(36), Visible = false, BackColor = BadPage, ForeColor = Bad, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(12), 0, S(12), 0), AutoEllipsis = true };
    readonly Panel _table = new() { Dock = DockStyle.Fill };
    readonly FlowLayoutPanel _options = new() { Dock = DockStyle.Top, Height = S(56), WrapContents = false, Padding = new Padding(S(6), S(8), S(12), 0) };
    readonly ActionButton _show = new("نمایش", Look.Primary), _print = new("چاپ") { Enabled = false }, _excel = new("خروجی اکسل") { Enabled = false };
    readonly TextBox _from = Box("از تاریخ", 10), _to = Box("تا تاریخ", 10), _filter = Box("شامل", 50);
    readonly ComboBox _invoice = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, AccessibleName = "صورت‌وضعیت", DisplayMember = "Label" };
    ReportKind _kind;
    Sheet? _sheet;
    int _load;

    static TextBox Box(string name, int max) => new() { BorderStyle = BorderStyle.None, AccessibleName = name, MaxLength = max };

    public ReportsPage(IReportStore store, Lookups lookups)
    {
        var kinds = Reports.All.Where(k => lookups.Office || !k.OfficeOnly).ToArray();
        (_store, _kind, Dock, Padding) = (store, kinds[0], DockStyle.Fill, new Padding(S(24), S(14), S(24), S(20)));
        var today = DateOnly.FromDateTime(DateTime.Today);
        (_from.Text, _to.Text) = (Shamsi.Short(today.AddDays(-29)), Shamsi.Short(today));

        var list = new Card { Dock = DockStyle.Right, Width = S(212), Padding = new Padding(S(8)) };
        var choices = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        foreach (var kind in kinds)
        {
            var choice = new NavButton(kind.Title) { Checked = kind == _kind, Size = new Size(S(192), S(36)), Margin = new Padding(0, 0, 0, S(2)) };
            choice.CheckedChanged += (_, _) => { if (choice.Checked) Pick(kind); };
            choices.Controls.Add(choice);
        }
        list.Controls.Add(choices);

        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(2), S(4), S(2), S(12)) };
        card.Controls.Add(_table);
        card.Controls.Add(Ruled(_options, DockStyle.Bottom));
        var top = new Panel { Dock = DockStyle.Top, Height = S(62), Padding = new Padding(0, S(8), 0, S(18)) };
        top.Controls.Add(new Label { Text = "گزارش‌ها و چاپ", Font = Title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft });
        (_print.Dock, _excel.Dock, _show.Dock) = (DockStyle.Left, DockStyle.Left, DockStyle.Left);
        top.Controls.AddRange([_excel, new Panel { Dock = DockStyle.Left, Width = S(8) }, _print, new Panel { Dock = DockStyle.Left, Width = S(8) }, _show]);
        Controls.AddRange([card, new Panel { Dock = DockStyle.Right, Width = S(14) }, list, _message, top, _progress]);

        foreach (var box in new Control[] { _from, _to, _filter, _invoice }) box.TextChanged += (_, _) => Forget();
        _invoice.SelectedIndexChanged += (_, _) => Forget();
        _show.Click += async (_, _) => await Make();
        _print.Click += (_, _) =>
        {
            try { PrintFile.Open(Core.Print.Sheet(_sheet!, PrintFile.Font())); }
            catch (StoreException e) { ShowMessage(e.Message); }
        };
        _excel.Click += (_, _) =>
        {
            try { ExcelFile.Save(this, _kind.Title, _sheet!.Columns, _sheet.Rows.Concat(_sheet.Sums).Select(r => r.Select(c => Excel.Number(c) is { } n ? n : (object)c).ToArray()).ToList(), _sheet.English); }
            catch (StoreException e) { ShowMessage(e.Message); }
        };
        Disposed += (_, _) => _load++;
        Pick(_kind);
    }

    public bool Shortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.P: _print.PerformClick(); return true;
            case Keys.Control | Keys.F: _filter.Focus(); return true;
            case Keys.F5: _show.PerformClick(); return true;
            default: return false;
        }
    }

    void Pick(ReportKind kind)
    {
        _kind = kind;
        _options.Controls.Clear();
        void Add(string caption, int width, Control input)
        {
            _options.Controls.Add(new Label { Text = caption, ForeColor = Mute, AutoSize = true, MinimumSize = new Size(0, S(36)), Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft });
            _options.Controls.Add(new Field(input) { Size = new Size(S(width), S(36)), Margin = new Padding(0, 0, S(12), 0) });
        }
        if (kind.Invoice)
        {
            Add("صورت‌وضعیت", 240, _invoice);
            var heading = new ActionButton("سربرگ", Look.Quiet) { Margin = Padding.Empty };
            heading.Click += (_, _) =>
            {
                using var form = new HeadingForm();
                if (form.ShowDialog(this) == DialogResult.OK) Forget();
            };
            _options.Controls.Add(heading);
        }
        else
        {
            Add("از", 104, _from);
            Add("تا", 104, _to);
            Add("شامل", 200, _filter);
        }
        Forget();
    }

    /// <summary>What is on screen must always be what the options say.</summary>
    void Forget()
    {
        (_sheet, _print.Enabled, _excel.Enabled) = (null, false, false);
        _load++;
        Fill(new Label { Text = "گزینه‌ها را انتخاب کنید و «نمایش» را بزنید.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Mute });
        ShowMessage("");
        if (_kind.Invoice && _invoice.Items.Count == 0 && IsHandleCreated) _ = LoadInvoices();
    }

    void Fill(Control content)
    {
        foreach (var old in _table.Controls.Cast<Control>().ToList()) old.Dispose();
        _table.Controls.Add(content);
    }

    async Task LoadInvoices()
    {
        try
        {
            var invoices = await _store.GetChoices("Tbl_InvoiceInformation");
            if (IsDisposed || _invoice.Items.Count > 0) return;
            _invoice.Items.AddRange([.. invoices]);
            if (invoices.Count > 0) _invoice.SelectedIndex = invoices.Count - 1;
            else ShowMessage("هنوز صورت‌وضعیتی ثبت نشده است.");
        }
        catch (StoreException e) { if (!IsDisposed) ShowMessage(e.Message); }
    }

    async Task Make()
    {
        ShowMessage("");
        var from = DateOnly.MinValue;
        var to = from;
        if (!_kind.Invoice && (!Shamsi.TryParse(_from.Text, out from) || !Shamsi.TryParse(_to.Text, out to)))
        {
            ShowMessage("تاریخ را به شکل ۱۴۰۵/۱۰/۰۱ وارد کنید.");
            return;
        }
        var (load, saved) = (++_load, Settings.Current);
        var ask = new Ask(from, to, _filter.Text.Trim(), (_invoice.SelectedItem as Choice)?.Id ?? 0, new(saved.Project, saved.Employer, saved.Company));
        (_progress.Visible, _show.Enabled) = (true, false);
        try
        {
            var kind = _kind;
            var sheet = await Task.Run(() => kind.Make(_store, ask));
            if (load != _load) return;
            var all = sheet.Rows.Concat(sheet.Sums).ToList();
            var grid = EntryGrid.For(all, sheet.Columns.Select((c, i) => new Column<string[]>(c.Title, c.Weight, r => sheet.English ? r[i] + LeftToRight : r[i])).ToArray());
            grid.More = _ => [null, new("چاپ", _print.PerformClick, "Ctrl+P"), new("خروجی اکسل", _excel.PerformClick)];
            for (var i = sheet.Rows.Count; i < all.Count; i++) grid.Rows[i].DefaultCellStyle = new DataGridViewCellStyle { BackColor = Head, Font = Bold };
            if (sheet.Rows.Count == 0) Fill(new Label { Text = "برای این انتخاب چیزی ثبت نشده است.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Mute });
            else Fill(grid);
            (_sheet, _print.Enabled, _excel.Enabled) = (sheet, true, sheet.Rows.Count > 0);
        }
        catch (StoreException e) { if (load == _load) ShowMessage(e.Message); }
        finally { if (!IsDisposed) (_progress.Visible, _show.Enabled) = (false, true); }
    }

    void ShowMessage(string text) => (_message.Text, _message.Visible) = (text, text != "");
}

/// <summary>A small window with some text boxes, a message line and two buttons.</summary>
class AskForm : Form
{
    readonly Label _message = new() { ForeColor = Bad };
    readonly ActionButton _ok;
    protected readonly List<TextBox> Boxes = [];

    protected AskForm(string title, string ok, params (string Caption, string Value, bool Secret)[] inputs)
    {
        Text = title;
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        var y = 20;
        void Place(Control c, int x, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); Controls.Add(c); }
        foreach (var (caption, value, secret) in inputs)
        {
            var box = new TextBox { Text = value, BorderStyle = BorderStyle.None, MaxLength = secret ? 128 : 100, AccessibleName = caption, UseSystemPasswordChar = secret, RightToLeft = secret ? RightToLeft.No : RightToLeft.Yes };
            Boxes.Add(box);
            Place(new Label { Text = caption, ForeColor = Mute }, 28, 344, 22);
            y += 22;
            Place(new Field(box), 28, 344, 36);
            y += 46;
        }
        Place(_message, 28, 344, 48);
        y += 52;
        _ok = new ActionButton(ok, Look.Primary);
        var cancel = new ActionButton("انصراف") { DialogResult = DialogResult.Cancel };
        Place(_ok, 206, 166, 36);
        Place(cancel, 28, 166, 36);
        ClientSize = new Size(S(400), S(y + 56));
        (AcceptButton, CancelButton) = (_ok, cancel);
        _ok.Click += async (_, _) =>
        {
            (_ok.Enabled, _message.Text) = (false, "");
            try
            {
                await Accept();
                DialogResult = DialogResult.OK;
            }
            catch (StoreException e) { _message.Text = e.Message; }
            finally { _ok.Enabled = true; }
        };
        FormClosing += (_, e) => e.Cancel = !_ok.Enabled && DialogResult != DialogResult.OK;
    }

    protected virtual Task Accept() => Task.CompletedTask;
}

/// <summary>The names on the invoice papers. The old database has no field for them, so this computer remembers them.</summary>
class HeadingForm() : AskForm("سربرگ گزارش‌های صورت‌وضعیت", "ذخیره", ("نام پروژه", Settings.Current.Project, false), ("کارفرما", Settings.Current.Employer, false), ("پیمانکار", Settings.Current.Company, false))
{
    protected override Task Accept()
    {
        (Settings.Current.Project, Settings.Current.Employer, Settings.Current.Company) = (Boxes[0].Text.Trim(), Boxes[1].Text.Trim(), Boxes[2].Text.Trim());
        Settings.Current.Save();
        return Task.CompletedTask;
    }
}

class PasswordForm : AskForm
{
    readonly IAccount _account;

    PasswordForm(IAccount account) : base("تغییر رمز عبور", "تغییر رمز", ("رمز فعلی", "", true), ("رمز تازه", "", true), ("تکرار رمز تازه", "", true)) => _account = account;

    /// <summary>True when the password was changed.</summary>
    public static bool Ask(IWin32Window owner, IAccount account)
    {
        using var form = new PasswordForm(account);
        if (form.ShowDialog(owner) != DialogResult.OK) return false;
        MessageBox.Show(owner, "رمز عبور عوض شد. با رمز تازه دوباره وارد شوید.", "سامانه پیمانکاران", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        return true;
    }

    protected override Task Accept() => Boxes[1].Text != Boxes[2].Text ? throw new StoreException("دو رمز تازه یکی نیستند.") : _account.ChangePassword(Boxes[0].Text, Boxes[1].Text);
}
