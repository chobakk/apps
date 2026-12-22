using System.Globalization;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

class MainForm : Form
{
    const string Daily = "گزارش روزانه";
    static readonly string[] Weathers = ["آفتابی", "ابری", "بارانی", "برفی", "باد شدید"];
    static readonly string[] Shifts = ["روز", "شب", "روز و شب"];

    readonly IReportStore _store;
    readonly string _source;
    readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    Lookups _lookups = new([], [], [], []);
    DailyReport _report;
    List<DaySummary> _days = [];
    DateOnly _lastDay;
    bool _dirty, _busy, _refused;
    int _tab;

    Panel _main = null!, _entry = null!;
    Label _state = null!, _message = null!, _range = null!;
    FlowLayoutPanel _totals = null!;
    ProgressBar _progress = null!;
    ActionButton _save = null!, _undo = null!, _newer = null!;
    TabButton[] _tabs = [];
    Field _number = null!;
    DayList _list = null!;
    EntryGrid? _grid;
    string _module = Daily;
    RegisterPage? _page;
    Control _top = null!;

    public MainForm(IReportStore store, string source)
    {
        (_store, _source, _lastDay, _report) = (store, source, _today, new DailyReport { ReportDate = _today });
        Text = "سامانه پیمانکاران";
        (RightToLeft, Font, StartPosition) = (RightToLeft.Yes, Body, FormStartPosition.CenterScreen);
        var screen = Screen.PrimaryScreen!.WorkingArea.Size;
        Size = new Size(Math.Min(S(1360), screen.Width), Math.Min(S(820), screen.Height));
        MinimumSize = new Size(Math.Min(S(1060), screen.Width), Math.Min(S(600), screen.Height));
        Render();
        Shown += async (_, _) => await Open(_today);
        FormClosing += (_, e) => e.Cancel = _busy || !MayLeave();
    }

    // ---- data ----

    async Task Open(DateOnly date)
    {
        if (_busy) return;
        if (!MayDiscard())
        {
            _list.Select(_report.ReportDate);
            return;
        }
        await Busy(async () =>
        {
            if (_lookups.JobTitles.Count == 0)
            {
                _lookups = await _store.GetLookups();
                ShowTop();
            }
            if (_days.Count == 0) await LoadDays();
            var report = await _store.Get(date);
            FillLines(report);
            (_report, _dirty) = (report, false);
            ShowReport();
        });
        // After a failed load the list must point at the report that is still on screen.
        _list.Select(_report.ReportDate);
    }

    void FillLines(DailyReport report)
    {
        // In the office the contractors' lines come after the office's own ones, which are the lines to fill in.
        var people = report.ManPower.ToLookup(m => _lookups.Office && m.SubContractor != "");
        var machines = report.Machinery.ToLookup(m => _lookups.Office && m.SubContractor != "");
        report.ManPower = Rules.Fill([.. people[false]], _lookups.JobTitles.Select(j => j.Id), m => m.JobId, id => new ManPower { JobId = id }).Concat(people[true].OrderBy(m => m.SubContractor)).ToList();
        report.Machinery = Rules.Fill([.. machines[false]], _lookups.Machines.Select(m => m.Id), m => m.MachinId, id => new Machinery { MachinId = id }).Concat(machines[true].OrderBy(m => m.SubContractor)).ToList();
    }

    async Task LoadDays() => _days = await _store.GetDays(_lastDay.AddDays(1 - DayList.Length), _lastDay);

    async Task MoveDays(DateOnly last)
    {
        if (_busy) return;
        await Busy(async () =>
        {
            var days = await _store.GetDays(last.AddDays(1 - DayList.Length), last);
            (_days, _lastDay) = (days, last);
            FillDays();
        });
    }

    async Task Save()
    {
        if (_busy) return;
        _grid?.EndEdit();
        // The click on save itself makes the grid read the last typed value; if that was refused the user must see it first.
        if (_refused)
        {
            _refused = false;
            return;
        }
        var report = new DailyReport
        {
            ReportDate = _report.ReportDate, ReportNo = _report.ReportNo.Trim(), Version = _report.Version, Weather = _report.Weather,
            Narratives = _report.Narratives, Comments = _report.Comments,
            ManPower = _report.ManPower.FindAll(m => m.Id > 0 || m.Present() + m.Resting() > 0),
            Machinery = _report.Machinery.FindAll(m => m.Id > 0 || m.DayQty + m.NightQty + m.IdleQty + m.RepairQty > 0),
        };
        _number.Invalid = report.ReportNo == "";
        if (Rules.Validate(report) is { Count: > 0 } errors)
        {
            ShowMessage(string.Join(" ", errors.Take(3)) + (errors.Count > 3 ? Shamsi.Digits($" و {errors.Count - 3} مورد دیگر.") : ""));
            return;
        }
        await Busy(async () =>
        {
            var saved = await _store.Save(report);
            FillLines(saved);
            (_report, _dirty) = (saved, false);
            ShowReport();
            // Kept local: a failed refresh of the list must not look like a failed save.
            _days.RemoveAll(d => d.ReportDate == report.ReportDate);
            _days.Add(new DaySummary(report.ReportDate, report.ReportNo, report.ManPower.Sum(m => m.Present())));
            FillDays();
        });
    }

    async Task Busy(Func<Task> work)
    {
        _busy = true;
        _main.Enabled = false;
        _progress.Visible = true;
        ShowMessage("");
        try { await work(); }
        catch (StoreException e) { ShowMessage(e.Message); }
        finally
        {
            _busy = _progress.Visible = false;
            _main.Enabled = true;
        }
    }

    bool MayDiscard()
    {
        _grid?.EndEdit();
        return !_dirty || Confirm(this, "تغییرات این روز ذخیره نشده است. بدون ذخیره ادامه می‌دهید؟");
    }

    bool MayLeave() => _page?.MayDiscard() ?? MayDiscard();

    async void Switch(string module)
    {
        if (module == _module) return;
        if (_busy || !MayLeave())
        {
            ShowTop();
            return;
        }
        (_module, _dirty) = (module, false);
        Render();
        if (module == Daily) await Open(_report.ReportDate);
    }

    async Task Import()
    {
        if (_busy || !MayDiscard()) return;
        _dirty = false;
        if (!ExchangeFiles.Import(this, _store)) return;
        (_lookups, _days) = (new([], [], [], []), []);
        await Open(_report.ReportDate);
    }

    void PrintReport()
    {
        _grid?.EndEdit();
        try { PrintFile.Open(Core.Print.Report(_report, _lookups, PrintFile.Font())); }
        catch (StoreException e) { ShowMessage(e.Message); }
    }

    void Export()
    {
        using var form = new ExportForm(_store, Settings.Current.Contractor, _lookups);
        form.ShowDialog(this);
        Settings.Current.Contractor = form.Contractor;
        Settings.Current.Save();
    }

    void Touch()
    {
        _dirty = true;
        ShowMessage("");
        UpdateFigures();
    }

    void ShowMessage(string text)
    {
        _refused = false;
        _message.Text = text;
        _message.Visible = text != "";
    }

    void UpdateFigures()
    {
        _state.Text = _dirty ? "تغییرات ذخیره نشده" : _report.Version > 0 ? "ذخیره‌شده" : "گزارشی ثبت نشده";
        _save.Enabled = _undo.Enabled = _dirty;

        var direct = _lookups.JobTitles.Where(j => j.Direct).Select(j => j.Id).ToHashSet();
        var present = _report.ManPower.Sum(m => m.Present());
        var directPresent = _report.ManPower.Where(m => direct.Contains(m.JobId)).Sum(m => m.Present());
        var active = _report.Machinery.Sum(m => m.DayQty + m.NightQty);
        foreach (var (tab, count) in _tabs.Zip([_report.Narratives.Count, present, active])) tab.SetCount(Shamsi.Digits($"{count}"));

        int[] figures = [present, directPresent, present - directPresent, _report.ManPower.Sum(m => m.Resting()), active, _report.Machinery.Sum(m => m.IdleQty), _report.Machinery.Sum(m => m.RepairQty)];
        foreach (var (label, figure) in _totals.Controls.Cast<Label>().Zip(figures)) label.Text = Shamsi.Digits($"{label.Tag} {figure}");
    }

    // ---- screen ----

    /// <summary>Builds the whole window from the current state; also used to switch theme.</summary>
    void Render()
    {
        SuspendLayout();
        foreach (var old in Controls.Cast<Control>().ToList()) old.Dispose();
        (BackColor, ForeColor, FormCaptionBackColor) = (Chrome, Ink, Page);
        _page = null;
        if (_module != Daily)
        {
            Controls.Add(_page = new RegisterPage(_store, _module, _lookups));
            Controls.Add(_top = TopBar());
            ResumeLayout(true);
            return;
        }
        // Docking runs from the last added control to the first, so the filling one goes in first.
        Controls.Add(_main = new Panel { Dock = DockStyle.Fill, BackColor = Page });
        Controls.Add(SideBar());
        Controls.Add(StatusBar());
        Controls.Add(_top = TopBar());
        ShowReport();
        ResumeLayout(true);
    }

    void ShowTop()
    {
        _top.Dispose();
        Controls.Add(_top = TopBar());
    }

    void ShowReport()
    {
        _main.SuspendLayout();
        foreach (var old in _main.Controls.Cast<Control>().ToList()) old.Dispose();
        _main.Controls.Add(_entry = new Panel { Dock = DockStyle.Fill });
        _main.Controls.Add(TabStrip());
        _main.Controls.Add(Form());
        _main.Controls.Add(_message = new Label { Dock = DockStyle.Top, Height = S(36), Visible = false, BackColor = BadPage, ForeColor = Bad, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(20), 0, S(20), 0), AutoEllipsis = true });
        _main.Controls.Add(CommandBar());
        _main.Controls.Add(_progress = new ProgressBar { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false });
        ShowTab();
        UpdateFigures();
        FillDays();
        _main.ResumeLayout(true);
    }

    Control TopBar()
    {
        var bar = Ruled(new Panel { Dock = DockStyle.Top, Height = S(41) + 1, BackColor = Page, Padding = new Padding(S(8), 0, S(16), 0) }, DockStyle.Bottom);
        var modules = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        foreach (var name in Registers.All.Where(r => _lookups.Office || r.Open).Select(r => r.Module).Distinct().Prepend(Daily))
        {
            var module = new TabButton(name) { Checked = name == _module };
            module.CheckedChanged += (_, _) => { if (module.Checked) BeginInvoke(() => Switch(name)); };
            modules.Controls.Add(module);
        }

        var themes = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        foreach (var (name, dark) in new[] { ("روشن", false), ("تیره", true) })
        {
            var choice = new TabButton(name) { Checked = Ui.Dark == dark };
            choice.CheckedChanged += (_, _) => { if (choice.Checked) BeginInvoke(() => SwitchTheme(dark)); };
            themes.Controls.Add(choice);
        }
        bar.Controls.Add(modules);
        bar.Controls.Add(new Label { Text = "سامانه پیمانکاران", Font = Bold, Dock = DockStyle.Right, Width = TextWidth("سامانه پیمانکاران", Bold) + S(28), TextAlign = ContentAlignment.MiddleLeft });
        bar.Controls.Add(new Label { Text = _source, ForeColor = Mute, Dock = DockStyle.Left, Width = TextWidth(_source, Body) + S(20), TextAlign = ContentAlignment.MiddleCenter });
        bar.Controls.Add(themes);
        return bar;
    }

    void SwitchTheme(bool dark)
    {
        // A register is loaded again, so its unsaved rows would be lost.
        if (_page?.MayDiscard() == false)
        {
            ShowTop();
            return;
        }
        _grid?.EndEdit();
        SetTheme(dark);
        Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);
        Render();
        _main.Enabled = !_busy;
    }

    Control SideBar()
    {
        var side = Ruled(new Panel { Dock = DockStyle.Right, Width = S(352), BackColor = Chrome }, DockStyle.Left);
        var top = new Panel { Dock = DockStyle.Top, Height = S(46), Padding = new Padding(S(6), S(7), S(12), S(7)) };
        top.Controls.Add(_range = new Label { Dock = DockStyle.Fill, Font = Bold, TextAlign = ContentAlignment.MiddleLeft });

        var (older, today) = (new ActionButton("قبل", Look.Quiet) { AccessibleName = "۳۰ روز قبل" }, new ActionButton("امروز", Look.Quiet));
        _newer = new ActionButton("بعد", Look.Quiet) { AccessibleName = "۳۰ روز بعد" };
        older.Click += async (_, _) => await MoveDays(_lastDay.AddDays(-DayList.Length));
        _newer.Click += async (_, _) => await MoveDays(_lastDay.AddDays(DayList.Length));
        today.Click += async (_, _) =>
        {
            if (_lastDay != _today) await MoveDays(_today);
            await Open(_today);
        };
        foreach (var button in new[] { older, today, _newer })
        {
            button.Dock = DockStyle.Left;
            top.Controls.Add(button);
        }

        _list = new DayList();
        _list.Picked += async day => { if (day != _report.ReportDate) await Open(day); };
        side.Controls.Add(_list);
        side.Controls.Add(top);
        return side;
    }

    void FillDays()
    {
        _range.Text = $"{Shamsi.DayMonth(_lastDay.AddDays(1 - DayList.Length))} تا {Shamsi.DayMonth(_lastDay)}";
        _newer.Enabled = _lastDay < _today;
        _list.Fill(_lastDay, _days, _report.ReportDate);
    }

    Control StatusBar()
    {
        var bar = Ruled(new Panel { Dock = DockStyle.Bottom, Height = S(30), BackColor = Chrome, Padding = new Padding(S(12), 0, S(8), 0) }, DockStyle.Top);
        _totals = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        foreach (var name in new[] { "نفرات حاضر:", "مستقیم:", "غیرمستقیم:", "استراحت:", "ماشین‌آلات فعال:", "آماده به کار:", "در تعمیر:" })
            _totals.Controls.Add(new Label { Tag = name, AutoSize = true, ForeColor = Mute, Margin = new Padding(S(10), S(4), S(8), 0) });
        bar.Controls.Add(_totals);
        return bar;
    }

    Control CommandBar()
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = S(54), Padding = new Padding(S(20), S(11), S(20), S(11)) };
        var title = Shamsi.Long(_report.ReportDate);
        _save = new ActionButton("ذخیره گزارش", Look.Primary) { Dock = DockStyle.Left };
        _undo = new ActionButton("لغو تغییرات") { Dock = DockStyle.Left };
        _save.Click += async (_, _) => await Save();
        _undo.Click += async (_, _) => await Open(_report.ReportDate);

        bar.Controls.Add(_state = new Label { Dock = DockStyle.Fill, ForeColor = Mute, TextAlign = ContentAlignment.MiddleLeft });
        bar.Controls.Add(new Label { Text = title, Font = Ui.Heading, Dock = DockStyle.Right, Width = TextWidth(title, Ui.Heading) + S(20), TextAlign = ContentAlignment.MiddleLeft });
        bar.Controls.Add(_undo);
        bar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = S(8) });
        bar.Controls.Add(_save);
        foreach (var (text, click) in new (string, Action)[] { ("چاپ", PrintReport), ("خروجی فایل", Export), ("ورود فایل", async () => await Import()) })
        {
            var button = new ActionButton(text, Look.Quiet) { Dock = DockStyle.Left };
            button.Click += (_, _) => click();
            // The filling label stays first, so the buttons take their room before it.
            bar.Controls.Add(button);
            bar.Controls.SetChildIndex(button, 1);
        }
        return bar;
    }

    Control Form()
    {
        var weather = _report.Weather;
        var form = Ruled(new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(72), WrapContents = false, Padding = new Padding(S(10), 0, S(12), 0) }, DockStyle.Bottom);

        Field Add(string caption, int width, Control input)
        {
            var field = new Field(input) { Bounds = new(0, S(22), S(width), S(34)) };
            var cell = new Panel { Size = new Size(S(width), S(58)), Margin = new Padding(S(8), 0, S(8), 0) };
            input.AccessibleName = caption;
            cell.Controls.Add(field);
            cell.Controls.Add(new Label { Text = caption, ForeColor = Mute, Bounds = new(0, 0, S(width), S(22)) });
            form.Controls.Add(cell);
            return field;
        }
        void List(string caption, string[] choices, string value, Action<string> set)
        {
            var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
            list.Items.AddRange(choices.Prepend("").Append(value).Distinct().ToArray());
            list.SelectedItem = value;
            list.SelectedIndexChanged += (_, _) => { set((string)list.SelectedItem!); Touch(); };
            Add(caption, 150, list);
        }
        void Degrees(string caption, int? value, Action<int?> set)
        {
            var box = new TextBox { Text = Shamsi.Digits($"{value}"), MaxLength = 3, BorderStyle = BorderStyle.None };
            var field = Add(caption, 96, box);
            box.TextChanged += (_, _) =>
            {
                var ok = int.TryParse(Shamsi.Latin(box.Text), NumberStyles.AllowLeadingSign, null, out var degrees);
                field.Invalid = !ok && box.Text.Trim() != "";
                set(ok ? degrees : null);
                Touch();
            };
            // Leaves on screen only what will really be saved.
            box.Leave += (_, _) => { if (field.Invalid) box.Text = ""; };
        }

        // Number and weather belong to the whole day; the first report sets them, later only the office does.
        if (!_lookups.Office && _store is not LocalStore && _report.Version > 0 && _report.ReportNo != "") form.Enabled = false;
        var number = new TextBox { Text = _report.ReportNo, MaxLength = 20, BorderStyle = BorderStyle.None };
        _number = Add("شماره گزارش", 150, number);
        number.TextChanged += (_, _) => { _report.ReportNo = number.Text; _number.Invalid = false; Touch(); };
        List("وضعیت هوا", Weathers, weather.SiteStatus, v => weather.SiteStatus = v);
        List("شیفت کاری", Shifts, weather.WorkShift, v => weather.WorkShift = v);
        Degrees("کمینه دما", weather.TempMin, v => weather.TempMin = v);
        Degrees("بیشینه دما", weather.TempMax, v => weather.TempMax = v);
        return form;
    }

    Control TabStrip()
    {
        var strip = Ruled(new Panel { Dock = DockStyle.Top, Height = S(41) + 1, Padding = new Padding(S(12), 0, S(10), 0) }, DockStyle.Bottom);
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, Padding = new Padding(0, S(5), 0, 0), Visible = _tab == 0 };
        foreach (var (text, click) in new (string, Action)[] { ("افزودن ردیف", AddActivity), ("حذف ردیف", RemoveActivity) })
        {
            var button = new ActionButton(text) { Height = S(30), Margin = new Padding(S(3), 0, S(3), 0) };
            button.Click += (_, _) => click();
            actions.Controls.Add(button);
        }
        // Contractors who are connected write no notes; the offline file still carries theirs to the office.
        string[] names = ["فعالیت‌ها", "نیروی انسانی", "ماشین‌آلات", .. _lookups.Office || _store is LocalStore ? ["یادداشت‌ها"] : Array.Empty<string>()];
        _tabs = names.Select((name, i) =>
        {
            var tab = new TabButton(name) { Checked = i == _tab };
            tab.CheckedChanged += (_, _) =>
            {
                if (!tab.Checked) return;
                _grid?.EndEdit();
                (_tab, actions.Visible) = (i, i == 0);
                ShowTab();
            };
            return tab;
        }).ToArray();
        tabs.Controls.AddRange(_tabs);
        strip.Controls.Add(tabs);
        strip.Controls.Add(actions);
        return strip;
    }

    void ShowTab()
    {
        foreach (var old in _entry.Controls.Cast<Control>().ToList()) old.Dispose();
        _grid = _tab switch
        {
            0 when _report.Narratives.Count > 0 => Activities(),
            1 => People(),
            2 => Machines(),
            _ => null,
        };
        if (_grid != null)
        {
            _grid.Edited += Touch;
            _grid.Rejected += text =>
            {
                ShowMessage(text);
                _refused = true;
            };
            // Without this the save button would stay off until the typed cell is left.
            _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid?.IsCurrentCellDirty == true) _save.Enabled = _undo.Enabled = true; };
        }
        _entry.Controls.Add(_grid ?? (_tab == 3 ? Notes() : new Label
        {
            Text = "برای این روز فعالیتی ثبت نشده است. با «افزودن ردیف» شروع کنید.",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Mute,
        }));
    }

    EntryGrid Activities() => EntryGrid.For(_report.Narratives, [
        Column<Narrative>.Text("وضعیت", 11, n => n.Caption, (n, v) => n.Caption = v, ["شروع", "ادامه", "اتمام", "شروع و اتمام"]),
        Column<Narrative>.Text("واحد", 11, n => n.Unit, (n, v) => n.Unit = v, _lookups.Units),
        Column<Narrative>.Text("فعالیت", 15, n => n.Activity, (n, v) => n.Activity = v),
        Column<Narrative>.Text("شرح", 22, n => n.Description, (n, v) => n.Description = v),
        Column<Narrative>.Text("تگ", 11, n => n.Tag, (n, v) => n.Tag = v),
        Column<Narrative>.Text("المان", 13, n => n.Eleman, (n, v) => n.Eleman = v),
        Column<Narrative>.Text("محور", 9, n => n.Axis, (n, v) => n.Axis = v),
        new("مقدار", 9, n => Shamsi.Digits(n.Qty.ToString("0.####")), (n, v) =>
        {
            if (!decimal.TryParse(v == "" ? "0" : v, NumberStyles.AllowDecimalPoint, null, out var qty) || decimal.Round(qty, 2) != qty) return false;
            n.Qty = qty;
            return true;
        }, Number: true),
        Column<Narrative>.Text("یکا", 12, n => n.Uom, (n, v) => n.Uom = v, _lookups.Uoms),
        .. _lookups.Office ? [Column<Narrative>.Text("پیمانکار جزء", 18, n => n.SubContractor, (n, v) => n.SubContractor = v, _lookups.Contractors)] : Array.Empty<Column<Narrative>>()]);

    EntryGrid People()
    {
        var jobs = _lookups.JobTitles.ToDictionary(j => j.Id);
        return EntryGrid.For(_report.ManPower, [
            new("عنوان شغلی", 17, m => jobs.TryGetValue(m.JobId, out var j) ? j.Name : Shamsi.Digits($"کد {m.JobId}")),
            new("بخش", 10, m => jobs.TryGetValue(m.JobId, out var j) ? j.Department : ""),
            new("نوع", 10, m => jobs.TryGetValue(m.JobId, out var j) ? j.Direct ? "مستقیم" : "غیرمستقیم" : ""),
            Column<ManPower>.Count("بومی روز", m => m.LocalDay, (m, v) => m.LocalDay = v),
            Column<ManPower>.Count("بومی شب", m => m.LocalNight, (m, v) => m.LocalNight = v),
            Column<ManPower>.Count("بومی استراحت", m => m.LocalRest, (m, v) => m.LocalRest = v),
            Column<ManPower>.Count("غیربومی روز", m => m.NonLocalDay, (m, v) => m.NonLocalDay = v),
            Column<ManPower>.Count("غیربومی شب", m => m.NonLocalNight, (m, v) => m.NonLocalNight = v),
            Column<ManPower>.Count("غیربومی استراحت", m => m.NonLocalRest, (m, v) => m.NonLocalRest = v),
            .. _lookups.Office ? [new("پیمانکار", 14, m => m.SubContractor)] : Array.Empty<Column<ManPower>>()]);
    }

    EntryGrid Machines()
    {
        var machines = _lookups.Machines.ToDictionary(m => m.Id);
        return EntryGrid.For(_report.Machinery, [
            new("ماشین‌آلات", 22, m => machines.TryGetValue(m.MachinId, out var x) ? x.Name : Shamsi.Digits($"کد {m.MachinId}")),
            new("گروه", 14, m => machines.TryGetValue(m.MachinId, out var x) ? x.Department : ""),
            Column<Machinery>.Count("فعال روز", m => m.DayQty, (m, v) => m.DayQty = v),
            Column<Machinery>.Count("فعال شب", m => m.NightQty, (m, v) => m.NightQty = v),
            Column<Machinery>.Count("آماده به کار", m => m.IdleQty, (m, v) => m.IdleQty = v),
            Column<Machinery>.Count("در تعمیر", m => m.RepairQty, (m, v) => m.RepairQty = v),
            .. _lookups.Office ? [new("پیمانکار", 14, m => m.SubContractor)] : Array.Empty<Column<Machinery>>()]);
    }

    void AddActivity()
    {
        _grid?.EndEdit();
        _report.Narratives.Add(new Narrative());
        Touch();
        ShowTab();
        _grid!.CurrentCell = _grid[1, _report.Narratives.Count - 1];
        _grid.Focus();
    }

    void RemoveActivity()
    {
        if (_grid?.CurrentCell is not { RowIndex: var row }) return;
        _grid.CancelEdit();
        _report.Narratives.RemoveAt(row);
        Touch();
        ShowTab();
    }

    Control Notes()
    {
        var comments = _report.Comments;
        var notes = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Padding = new Padding(S(12), S(12), S(12), S(16)) };
        notes.RowStyles.Add(new RowStyle(SizeType.Absolute, S(26)));
        notes.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var (title, text, set, i) in new (string, string, Action<string>, int)[]
                 {
                     ("مسائل کارفرما", comments.Client, v => comments.Client = v, 0),
                     ("مسائل پیمانکار", comments.Contractor, v => comments.Contractor = v, 1),
                     ("ایمنی (HSE)", comments.Hse, v => comments.Hse = v, 2),
                 })
        {
            var box = new TextBox { Text = text, AccessibleName = title, MaxLength = 500, Multiline = true, BorderStyle = BorderStyle.None };
            box.TextChanged += (_, _) => { set(box.Text); Touch(); };
            notes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            notes.Controls.Add(new Label { Text = title, ForeColor = Mute, Dock = DockStyle.Fill, Margin = new Padding(S(8), 0, S(8), 0) }, i, 0);
            notes.Controls.Add(new Field(box) { Dock = DockStyle.Fill, Margin = new Padding(S(8), 0, S(8), 0) }, i, 1);
        }
        return notes;
    }
}
