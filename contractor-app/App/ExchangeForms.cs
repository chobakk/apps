using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

static class ExchangeFiles
{
    public const string Filter = "فایل گزارش (*.gozaresh)|*.gozaresh", ExcelFilter = "Excel (*.xlsx)|*.xlsx";

    /// <summary>Asks for a file and shows it. True when something was written to the store.</summary>
    public static bool Import(IWin32Window owner, IReportStore store, Lookups lookups, string filter)
    {
        using var open = new OpenFileDialog { Filter = filter };
        if (open.ShowDialog(owner) != DialogResult.OK) return false;
        try
        {
            var file = new FileInfo(open.FileName);
            if (file.Length > Exchange.MaxBytes) throw Exchange.TooBig();
            using var form = new ImportForm(store, file.Extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ? Reports.ReadDays(File.ReadAllBytes(file.FullName), file.LastWriteTimeUtc, lookups) : Exchange.Open(file.FullName));
            form.ShowDialog(owner);
            return form.Written;
        }
        catch (Exception e) when (e is StoreException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, e is StoreException ? e.Message : "فایل باز نشد. دسترسی به آن را بررسی کنید.", "سامانه پیمانکاران", MessageBoxButtons.OK, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            return false;
        }
    }
}

class ExportForm : Form
{
    /// <summary>The name in the last file made, otherwise the one the form was opened with.</summary>
    public string Contractor { get; private set; }

    public ExportForm(IReportStore store, string contractor, Lookups lookups)
    {
        // A contractor has one name; the office picks from its list.
        if (!lookups.Office && lookups.Contractors is [var only]) contractor = only;
        Contractor = contractor;
        Text = "خروجی گزارش‌ها";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        ClientSize = new Size(S(400), S(lookups.Office ? 420 : 312));

        void Place(Control c, int x, int y, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); Controls.Add(c); }
        var today = DateOnly.FromDateTime(DateTime.Today);
        var name = new ComboBox { DropDownStyle = lookups.Office ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, MaxLength = 50, AccessibleName = "نام پیمانکار" };
        name.Items.AddRange([.. lookups.Contractors]);
        if (lookups.Office) name.SelectedItem = contractor;
        else name.Text = contractor;
        var from = new TextBox { Text = Shamsi.Short(today.AddDays(-29)), BorderStyle = BorderStyle.None, MaxLength = 10, AccessibleName = "از تاریخ" };
        var to = new TextBox { Text = Shamsi.Short(today), BorderStyle = BorderStyle.None, MaxLength = 10, AccessibleName = "تا تاریخ" };
        var (fromField, toField) = (new Field(from), new Field(to));
        var message = new Label();
        var make = new ActionButton("ساخت فایل", Look.Primary);
        var login = new ActionButton("ساخت فایل ورود پیمانکار");
        var close = new ActionButton("بستن");
        var progress = new ProgressBar { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };

        Controls.Add(progress);
        var reports = Access.Files(lookups.Rights, 1);
        if (reports) Place(new Label { Text = "گزارش‌های این بازه و همه ردیف‌های این پیمانکار", ForeColor = Mute }, 32, 20, 336, 24);
        Place(new Label { Text = "نام پیمانکار", ForeColor = Mute }, 32, 56, 336, 22);
        Place(new Field(name), 32, 78, 336, 34);
        if (reports)
        {
            Place(new Label { Text = "از تاریخ", ForeColor = Mute }, 208, 122, 160, 22);
            Place(fromField, 208, 144, 160, 34);
            Place(new Label { Text = "تا تاریخ", ForeColor = Mute }, 32, 122, 160, 22);
            Place(toField, 32, 144, 160, 34);
        }
        Place(message, 32, 188, 336, 50);
        if (reports) Place(make, 208, 254, 160, 34);
        Place(close, 32, 254, 160, 34);
        if (lookups.Office)
        {
            Place(new Label { Text = "پیمانکار با فایل ورود، رمز خود را می‌سازد یا رمز فراموش‌شده را عوض می‌کند.", ForeColor = Mute }, 32, 306, 336, 50);
            Place(login, 32, 364, 336, 34);
        }
        (AcceptButton, CancelButton) = (reports ? make : login, close);
        FormClosing += (_, e) => e.Cancel = progress.Visible;

        void Show(string text, bool error) => (message.Text, message.ForeColor) = (text, error ? Bad : Ink);

        make.Click += async (_, _) => await Make(false);
        login.Click += async (_, _) => await Make(true);

        async Task Make(bool forLogin)
        {
            fromField.Invalid = !Shamsi.TryParse(from.Text, out var first);
            toField.Invalid = !Shamsi.TryParse(to.Text, out var last);
            if (fromField.Invalid || toField.Invalid)
            {
                Show("تاریخ را به شکل ۱۴۰۵/۱۰/۰۱ وارد کنید.", true);
                return;
            }
            Show("", false);
            var used = name.Text.Trim();
            (make.Enabled, login.Enabled, close.Enabled, progress.Visible) = (false, false, false, true);
            try
            {
                var (data, days, rows) = await Task.Run(async () =>
                {
                    var made = await Exchange.Export(store, used, first, last, forLogin);
                    // Read back, so a file the office cannot open is never handed out.
                    var file = Exchange.Read(made);
                    return (made, file.Reports.Count, file.Tables.Values.Sum(t => t.Count));
                });
                using var save = new SaveFileDialog { Filter = ExchangeFiles.Filter, DefaultExt = "gozaresh", FileName = forLogin ? $"فایل ورود {Safe(used)}.gozaresh" : FileName(used, first, last) };
                if (save.ShowDialog(this) != DialogResult.OK) return;
                await File.WriteAllBytesAsync(save.FileName, data);
                Contractor = used;
                Show(forLogin ? $"فایل ورود «{used}» ذخیره شد. فقط به همین پیمانکار بدهید." : days + rows == 0 ? "فایل ذخیره شد. گزارش یا ردیفی نبود و فایل فقط فهرست‌ها را دارد." : Shamsi.Digits($"فایل با {days} گزارش و {rows} ردیف ذخیره شد."), false);
            }
            catch (StoreException e) { Show(e.Message, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Show("فایل ذخیره نشد. فضای دیسک و دسترسی به پوشه را بررسی کنید.", true); }
            finally { (make.Enabled, login.Enabled, close.Enabled, progress.Visible) = (true, true, true, false); }
        }
    }

    static string Safe(string name) => string.Join('-', name.Split(Path.GetInvalidFileNameChars()));

    static string FileName(string contractor, DateOnly from, DateOnly to)
    {
        static string Date(DateOnly date) => Shamsi.Latin(Shamsi.Short(date)).Replace('/', '-');
        return $"{Safe(contractor)} {Date(from)} تا {Date(to)}.gozaresh";
    }
}

class ImportForm : Form
{
    static readonly string[] States = ["جدید", "بدون تغییر", "متفاوت", "نامعتبر"];
    static readonly string[] Actions = ["رد شدن", "افزودن", "جایگزینی کل روز", "جایگزینی ردیف‌های پیمانکار"];

    static readonly string[] RowActions = ["رد شدن", "افزودن", "جایگزینی"];

    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    readonly Label _message = new() { Dock = DockStyle.Top, Height = S(36), Visible = false, BackColor = BadPage, ForeColor = Bad, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(20), 0, S(20), 0), AutoEllipsis = true };
    readonly Label _summary = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly ActionButton _apply = new("اعمال", Look.Primary) { Dock = DockStyle.Left, Enabled = false };
    readonly ActionButton _close = new("بستن") { Dock = DockStyle.Left };

    /// <summary>True when the store changed, also when only its lists did.</summary>
    public bool Written { get; private set; }

    public ImportForm(IReportStore store, ExchangeFile file)
    {
        Text = "ورود گزارش‌ها از فایل";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, false, false);
        var screen = Screen.PrimaryScreen!.WorkingArea.Size;
        Size = new Size(Math.Min(S(1060), screen.Width), Math.Min(S(620), screen.Height));
        MinimumSize = new Size(Math.Min(S(820), screen.Width), Math.Min(S(400), screen.Height));

        var table = new Panel { Dock = DockStyle.Fill };
        var top = Ruled(new Panel { Dock = DockStyle.Top, Height = S(76), Padding = new Padding(S(20), S(10), S(20), S(8)) }, DockStyle.Bottom);
        var created = file.CreatedUtc.ToLocalTime();
        top.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, ForeColor = Mute, TextAlign = ContentAlignment.MiddleLeft,
            Text = Shamsi.Digits($"بازه {Shamsi.Short(file.From)} تا {Shamsi.Short(file.To)}، ساخته‌شده در {Shamsi.Short(DateOnly.FromDateTime(created))} ساعت {created:HH:mm}"),
        });
        top.Controls.Add(new Label { Text = file.WholeDays ? "گزارش‌های روزانه از اکسل" : file.Excel ? $"گزارش روزانه {file.Contractor}، از اکسل" : file.Contractor, Font = Heading, Dock = DockStyle.Top, Height = S(32), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true });
        var bottom = Ruled(new Panel { Dock = DockStyle.Bottom, Height = S(54), Padding = new Padding(S(20), S(10), S(20), S(11)) }, DockStyle.Top);
        bottom.Controls.Add(_summary);
        bottom.Controls.Add(_close);
        bottom.Controls.Add(new Panel { Dock = DockStyle.Left, Width = S(8) });
        bottom.Controls.Add(_apply);
        // Docking runs from the last added control to the first, so the filling one goes in first.
        Controls.AddRange([table, _message, _progress, top, bottom]);
        CancelButton = _close;
        FormClosing += (_, e) => e.Cancel = _progress.Visible;

        List<ImportDay> days = [];
        List<ImportRow> rows = [];
        List<EntryGrid> grids = [];
        // Changed rows wait for a decision; this takes it for all of them at once.
        var all = new ActionButton("جایگزینی همه موارد متفاوت", Look.Quiet) { Dock = DockStyle.Right, Visible = false };
        bottom.Controls.Add(all);
        bottom.Controls.SetChildIndex(all, 1);
        void Count()
        {
            var (writing, adding) = (days.Count(d => d.Action != DayAction.Skip), rows.Count(r => r.Action != DayAction.Skip));
            _apply.Enabled = writing + adding > 0;
            _summary.Text = Shamsi.Digits($"{writing} روز از {days.Count} روز و {adding} ردیف از {rows.Count} ردیف نوشته می‌شود.");
        }

        Shown += async (_, _) => await Busy("در حال مقایسه با داده‌های موجود...", async () =>
        {
            days = await Task.Run(() => Exchange.Compare(store, file));
            rows = await Task.Run(() => Exchange.CompareRows(store, file));
            Written = Exchange.TakesLookups(store, file);
            if (days.Count + rows.Count == 0)
            {
                table.Controls.Add(new Label { Text = "این فایل گزارش یا ردیفی ندارد.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Mute });
                _summary.Text = Written ? "فهرست‌های این رایانه به‌روز شد." : "چیزی برای نوشتن نیست.";
                return;
            }
            if (days.Count > 0) grids.Add(Days(days));
            if (rows.Count > 0) grids.Add(Rows(rows));
            foreach (var grid in grids)
            {
                grid.Edited += () => { ShowMessage(""); Count(); };
                grid.Rejected += _ => ShowMessage("این اقدام اینجا ممکن نیست. مورد جدید فقط افزوده می‌شود و مورد نامعتبر یا بدون تغییر فقط رد می‌شود.");
            }
            // Days above, rows below, each with half of the window.
            var parts = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = grids.Count };
            foreach (var (i, grid) in grids.Index())
            {
                parts.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                parts.Controls.Add(grid, 0, i);
            }
            table.Controls.Add(parts);
            all.Visible = days.Any(d => d.State == DayState.Different) || rows.Any(r => r.State == DayState.Different);
            Count();
        });

        all.Click += (_, _) =>
        {
            foreach (var day in days.Where(d => d.State == DayState.Different)) day.Action = day.Allowed[1];
            foreach (var row in rows.Where(r => r.State == DayState.Different)) row.Action = DayAction.Replace;
            grids.ForEach(g => g.Invalidate());
            Count();
        };

        _apply.Click += async (_, _) =>
        {
            grids.ForEach(g => g.EndEdit());
            if (!_apply.Enabled) return;
            _apply.Enabled = all.Enabled = false;
            grids.ForEach(g => g.ReadOnly = true);
            await Busy("در حال نوشتن...", async () =>
            {
                var result = await Task.Run(() => Exchange.Apply(store, file, days));
                var written = await Task.Run(() => Exchange.ApplyRows(store, file, rows));
                Written |= result.Saved + written.Saved > 0;
                foreach (var day in days)
                    if (result.Errors.TryGetValue(day.Incoming.ReportDate, out var error)) day.Problems.Insert(0, "نوشته نشد: " + error);
                grids.ForEach(g => g.Invalidate());
                _summary.Text = Shamsi.Digits($"روزها: {result.Saved} نوشته، {result.Skipped} رد شده، {result.Errors.Count} نوشته‌نشده. ردیف‌ها: {written.Saved} نوشته، {written.Skipped} رد شده، {written.Failed} نوشته‌نشده.");
                if (result.Errors.Count + written.Failed > 0)
                    ShowMessage("دلیل هر مورد نوشته‌نشده در ستون «مشکل» آمده است." + (result.Conflicts > 0 ? Shamsi.Digits($" {result.Conflicts} روز را هم‌زمان کاربر دیگری تغییر داده است.") : "") + " برای تلاش دوباره همین فایل را باز کنید.");
            });
        };
    }

    async Task Busy(string doing, Func<Task> work)
    {
        (_progress.Visible, _close.Enabled, _summary.Text) = (true, false, doing);
        ShowMessage("");
        try { await work(); }
        catch (StoreException e)
        {
            _summary.Text = "";
            ShowMessage(e.Message);
        }
        finally { (_progress.Visible, _close.Enabled) = (false, true); }
    }

    void ShowMessage(string text) => (_message.Text, _message.Visible) = (text, text != "");

    static EntryGrid Days(List<ImportDay> days) => EntryGrid.For(days,
        new("تاریخ", 11, d => Shamsi.Short(d.Incoming.ReportDate)),
        new("شماره گزارش", 17, d => d.Incoming.ReportNo),
        new("حاضر در فایل", 13, d => Present(d.Incoming), Number: true),
        new("حاضر فعلی", 14, d => d.Current.Version == 0 ? "" : Present(d.Current), Number: true),
        new("وضعیت", 13, d => States[(int)d.State]),
        new("مشکل", 36, d => string.Join(" ", d.Problems)),
        new("اقدام", 17, d => Actions[(int)d.Action], (d, v) =>
        {
            var action = (DayAction)Array.IndexOf(Actions, v);
            if (!d.Allowed.Contains(action)) return false;
            d.Action = action;
            return true;
        }, Actions));


    static EntryGrid Rows(List<ImportRow> rows) => EntryGrid.For(rows,
        new("فهرست", 14, r => r.Register.Title),
        new("ردیف", 34, r => r.Title),
        new("وضعیت", 11, r => States[(int)r.State]),
        new("مشکل", 44, r => string.Join(" ", r.Problems)),
        new("اقدام", 17, r => RowActions[(int)r.Action], (r, v) =>
        {
            var action = (DayAction)Array.IndexOf(RowActions, v);
            if (!r.Allowed.Contains(action)) return false;
            r.Action = action;
            return true;
        }, RowActions));

    static string Present(DailyReport r) => Shamsi.Digits($"{r.ManPower.Sum(m => m.Present())}");
}
