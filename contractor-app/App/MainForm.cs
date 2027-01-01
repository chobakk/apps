using System.Globalization;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

class MainForm : Form
{
    const string Home = "menu", Daily = Access.Daily, Archive = Access.Archive, Printouts = Access.Printouts;
    static readonly string[] Weathers = ["آفتابی", "ابری", "بارانی", "برفی", "باد شدید"];
    static readonly string[] Shifts = ["روز", "شب", "روز و شب", "توقف کار"];

    readonly IReportStore _store;
    readonly string _source, _user;
    readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    Lookups _lookups = new([], [], [], []);
    DailyReport _report;
    List<DaySummary> _days = [];
    DateOnly _lastDay;
    string _search = "";
    bool _still, _dirty, _busy, _refused, _opened, _theming;
    int _tab, _preload;
    History<DailyReport> _history = new(new());

    Panel _main = null!, _entry = null!;
    Label _message = null!, _range = null!;
    Drawing _state = null!, _figures = null!, _checks = null!;
    ProgressBar _progress = null!;
    TextBox? _find;
    ActionButton _save = null!, _undo = null!, _newer = null!, _date = null!;
    TabButton[] _tabs = [];
    Field _number = null!;
    DayList _list = null!;
    Form _calendar = null!;
    EntryGrid? _grid;
    string _module = Home, _place = "";
    /// <summary>The tab of the menu in use; null on a page the menu does not lead to.</summary>
    MenuTab? _menu;
    /// <summary>Tabs that a button of the menu has brought up, as Planning does.</summary>
    readonly HashSet<MenuTab> _extra = [];
    Dictionary<MenuTab, TabButton> _menus = [];
    /// <summary>The pages made so far, by module. One is in sight, the others wait hidden.</summary>
    readonly Dictionary<string, Control> _pages = [];
    RegisterPage? _page => _pages.GetValueOrDefault(_module) as RegisterPage;
    Control _bar = null!, _host = null!;

    public bool SignedOut { get; private set; }
    public Task InSight { get; }

    public MainForm(IReportStore store, string source, string user)
    {
        (_store, _source, _user, _lastDay, _report) = (store, source, user, _today, new DailyReport { ReportDate = _today });
        Text = "سامانه پیمانکاران";
        (Icon, RightToLeft, Font, StartPosition) = (AppIcon, RightToLeft.Yes, Body, FormStartPosition.CenterScreen);
        var screen = Screen.PrimaryScreen!.WorkingArea.Size;
        Size = new Size(Math.Min(S(1400), screen.Width), Math.Min(S(880), screen.Height));
        MinimumSize = new Size(Math.Min(S(1340), screen.Width), Math.Min(S(680), screen.Height));
        // Only where a screen still is: a second one may have been unplugged.
        if (Settings.Current.Window is [var x, var y, var width, var height] && new Rectangle(x, y, width, height) is var last && Screen.AllScreens.Any(s => s.WorkingArea.Contains(x + width / 2, y + S(15))))
            (StartPosition, Bounds) = (FormStartPosition.Manual, last);
        if (Settings.Current.Maximized) WindowState = FormWindowState.Maximized;
        Render();
        InSight = ShowWhole(this, Start);
        Notices.Watch(this, () => InSight.IsCompleted && !_busy && !_dirty && _grid?.IsCurrentCellDirty != true && _page?.Clean != false, () => _module == Home);
        FormClosing += (_, e) => e.Cancel = !SignedOut && (_busy || !MayLeave());
        FormClosed += (_, _) =>
        {
            var normal = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            (Settings.Current.Window, Settings.Current.Maximized) = ([normal.X, normal.Y, normal.Width, normal.Height], WindowState == FormWindowState.Maximized);
            Settings.Current.Save();
        };
    }

    /// <summary>Opens the menu, as the old program does. Without the lists the daily report comes up, which tries again and shows what is wrong.</summary>
    async Task Start()
    {
        var none = _lookups;
        await Busy(LoadLookups);
        if (ReferenceEquals(_lookups, none)) _module = Daily;
        // The old program opened on its last tab.
        else _menu = OldMenu.For(_lookups).LastOrDefault();
        ShowBar();
        ShowPage();
        if (_module == Daily) await Open(_today);
        else _ = Preload();
    }

    IEnumerable<string> Modules => Registers.All.Where(r => _lookups.Office || r.Open).Select(r => r.Module).Distinct().Prepend(Archive).Prepend(Daily).Append(Printouts).Where(m => Access.Level(_lookups.Rights, m) > 0);

    async Task<Lookups> ReadLookups() => OldMenu.Limit(await _store.GetLookups());

    /// <summary>False for a user who may only look at the daily report.</summary>
    bool Writes => Access.Level(_lookups.Rights, Daily) == 2;

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        // In a text box undo belongs to its own text.
        if (keys is (Keys.Control | Keys.Z or Keys.Control | Keys.Y) && ActiveControl is TextBoxBase) return base.ProcessCmdKey(ref msg, keys);
        if (keys == Keys.F1) About();
        else if (_busy || !((_pages.GetValueOrDefault(_module) as IShortcuts)?.Shortcut(keys) ?? (_module == Daily && Shortcut(keys)))) return base.ProcessCmdKey(ref msg, keys);
        return true;
    }

    /// <summary>The keys of the daily report; the other pages have their own.</summary>
    bool Shortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.S: _save.PerformClick(); return true;
            case Keys.Control | Keys.N: if (_tab == 0) _grid?.NewRow(); return true;
            case Keys.Control | Keys.P: PrintReport(); return true;
            case Keys.Control | Keys.Z: Undo(true); return true;
            case Keys.Control | Keys.Y: Undo(false); return true;
            case Keys.Control | Keys.F: _find?.Focus(); return true;
            case Keys.F5: _ = Open(_report.ReportDate); return true;
            default: return false;
        }
    }

    void Undo(bool back)
    {
        _grid?.CancelEdit();
        _grid?.EndEdit();
        if (!_history.Move(back, out var report)) return;
        var cell = _grid?.CurrentCellAddress ?? new(-1, -1);
        (_report, _dirty) = (Rules.Copy(report), _history.CanUndo);
        ShowReport();
        if (_grid == null || cell.X < 0) return;
        _grid.CurrentCell = _grid[cell.X, Math.Min(cell.Y, _grid.RowCount - 1)];
        _grid.Focus();
    }

    void About()
    {
        using var form = new AboutForm();
        form.ShowDialog(this);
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
            if (_lookups.JobTitles.Count == 0) await LoadLookups();
            if (_days.Count == 0) await LoadDays();
            Opened(await Read(date));
        });
        // After a failed load the list must point at the report that is still on screen.
        _list.Select(_report.ReportDate);
        _ = Preload();
    }

    /// <summary>The report of a day. One without a number gets a proposed one.</summary>
    async Task<DailyReport> Read(DateOnly date)
    {
        var report = await _store.Get(date);
        FillLines(report);
        // Only a help: without it the number is typed.
        if (report.ReportNo == "" && Writes)
            try { report.ReportNo = await _store.GetNumber(date); }
            catch (StoreException) { }
        return report;
    }

    void Opened(DailyReport report)
    {
        (_report, _dirty, _opened, _history) = (report, false, true, new(Rules.Copy(report)));
        ShowReport();
    }

    /// <summary>Reads the day on screen again without holding the user up. What they did meanwhile wins.</summary>
    async Task RefreshDay()
    {
        var shown = _report;
        bool Stale() => IsDisposed || _report != shown || _dirty || _busy || _grid?.IsCurrentCellDirty == true;
        try
        {
            if (_days.Count == 0)
            {
                await LoadDays();
                if (!IsDisposed) FillDays();
            }
            var report = await Read(shown.ReportDate);
            if (Stale() || _opened && Same(report, shown)) return;
            Opened(report);
        }
        catch (StoreException e) { if (!Stale()) ShowMessage(e.Message); }
    }

    /// <summary>True when the lists have changed since they were read; the pages made with the old ones are gone then.</summary>
    async Task<bool> NewLookups()
    {
        var old = _lookups;
        await Busy(async () =>
        {
            var lookups = await ReadLookups();
            if (!Same(lookups, old)) UseLookups(lookups);
        });
        return _lookups != old;
    }

    async Task LoadLookups() => UseLookups(await ReadLookups());

    void UseLookups(Lookups lookups)
    {
        _lookups = lookups;
        // The lists were made with the old names and rights.
        foreach (var module in _pages.Keys.Where(m => m != Daily).ToList()) Drop(module);
        ShowBar();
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
            Comments = _report.Comments,
            // A plus pressed by mistake leaves an empty row.
            Narratives = _report.Narratives.FindAll(n => n.Id > 0 || n.Qty != 0 || n.Caption + n.Unit + n.Activity + n.Description + n.Tag + n.Eleman + n.Axis + n.Uom + n.SubContractor != ""),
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
            Opened(saved);
            // Kept local: a failed refresh of the list must not look like a failed save.
            _days.RemoveAll(d => d.ReportDate == report.ReportDate);
            _days.Add(new DaySummary(report.ReportDate, report.ReportNo, report.ManPower.Sum(m => m.Present())));
            FillDays();
        });
    }

    /// <summary>The old picture stays until the work is done, so that the page does not turn grey and back for a moment. Slow work shows the progress bar.</summary>
    async Task Busy(Func<Task> work)
    {
        var hold = !_still && InSight is { IsCompleted: true };
        if (hold)
        {
            Redraw(_host, false);
            _still = true;
        }
        var run = Run(work);
        if (hold)
        {
            await Briefly(run);
            _still = false;
            Redraw(_host, true);
        }
        await run;
    }

    async Task Run(Func<Task> work)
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

    /// <summary>Place says where on the page to go; it runs only when the page really opens.</summary>
    async void Switch(string module, Action? place = null)
    {
        if (module == _module)
        {
            if (place == null) return;
            Redraw(_host, false);
            place();
            ShowPage();
            Redraw(_host, true);
            return;
        }
        if (_busy || !MayLeave())
        {
            MarkMenus();
            return;
        }
        // The archive may have brought in days.
        if (module == Daily) _days = [];
        Redraw(_host, false);
        _still = true;
        // Names added there are needed on every page.
        var renamed = _module == Registers.Base && await NewLookups();
        // Unsaved changes were given up, and a printout is made anew each time.
        if (_module == Daily && _dirty) (_report, _dirty, _opened, _history) = (new() { ReportDate = _report.ReportDate }, false, false, new(new()));
        else if (_page is { Touched: true } || _module == Printouts) Drop(_module);
        _module = module;
        if (renamed) ShowBar();
        // Loaded before: shown at once and read again behind it.
        var ready = module == Daily ? _opened : _page?.Loaded.IsCompleted == true;
        // Its days may have changed on the daily report since.
        if (module == Archive && _pages.GetValueOrDefault(module) is ReportsPage archive) archive.Reread();
        var load = Task.CompletedTask;
        try
        {
            place?.Invoke();
            // The day is on screen already, only another tab of it is asked for.
            if (module == Daily && place != null && ready) ShowReport();
            ShowPage();
            // Also when the page was loaded before but goes to another of its lists now.
            if (!ready || module != Daily) load = module == Daily ? Open(_report.ReportDate) : LoadOf(PageOf(module));
            await Briefly(load);
        }
        finally
        {
            // After another click the newer switch does this.
            if (module == _module)
            {
                _still = false;
                Redraw(_host, true);
            }
        }
        if (ready) load = module == Daily ? RefreshDay() : _page?.Reread() ?? load;
        _ = Preload();
        await load;
    }

    /// <summary>Makes and loads the pages not opened yet, behind the one in sight, so that the menu shows them at once.</summary>
    async Task Preload()
    {
        var run = ++_preload;
        await InSight;
        foreach (var module in Modules.ToList())
        {
            if (run != _preload || IsDisposed) return;
            if (_pages.ContainsKey(module) && (module != Daily || _opened)) continue;
            // Clicks and keys come before the next page, else the window stands still until all pages are made.
            await Task.Delay(50);
            if (run != _preload || IsDisposed || _pages.ContainsKey(module) && (module != Daily || _opened)) continue;
            var page = PageOf(module);
            await (module == Daily ? RefreshDay() : LoadOf(page));
            if (!page.IsDisposed) page.Visible = module == _module;
        }
    }

    static Task LoadOf(Control page) => page switch { RegisterPage p => p.Loaded, ReportsPage p => p.Loaded, _ => Task.CompletedTask };

    void Drop(string module)
    {
        if (_pages.Remove(module, out var page)) page.Dispose();
    }

    /// <summary>Shows the archive with what was typed on the daily report.</summary>
    void Find(string text)
    {
        _search = text;
        Drop(Archive);
        Switch(Archive);
        _search = "";
    }

    /// <summary>Opens a day from the archive.</summary>
    void ShowDay(DateOnly day)
    {
        if (_busy) return;
        (_report, _opened) = (new() { ReportDate = day }, false);
        Switch(Daily);
    }

    /// <summary>The page and the menu bar cover the window. While the old page stands still, the window's own colour would wipe it out.</summary>
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (!_still) base.OnPaintBackground(e);
    }

    async Task Import(string filter)
    {
        if (_busy || !MayDiscard()) return;
        if (!ExchangeFiles.Import(this, _store, _lookups, filter)) return;
        _dirty = false;
        (_lookups, _days) = (new([], [], [], []), []);
        await Open(_report.ReportDate);
    }

    void PrintReport()
    {
        _grid?.EndEdit();
        try { PrintFile.Open(Core.Print.Report([_report], _lookups, PrintFile.Font())); }
        catch (StoreException e) { ShowMessage(e.Message); }
    }

    async Task SavePdf()
    {
        if (_busy) return;
        _grid?.EndEdit();
        await Busy(() => PdfFile.Save(this, ReportsPage.DayName(_report), Core.Print.Report([_report], _lookups, PrintFile.Font())));
        UpdateFigures();
    }

    void SaveExcel()
    {
        _grid?.EndEdit();
        try { ExcelFile.Save(this, $"{ReportsPage.DayName(_report)} {Reports.Own(_lookups)}".Trim(), Reports.DayTabs([_report], _lookups)); }
        catch (StoreException e) { ShowMessage(e.Message); }
    }

    void Export()
    {
        using var form = new ExportForm(_store, Settings.Current.Contractor, _lookups);
        form.ShowDialog(this);
        Settings.Current.Contractor = form.Contractor;
        Settings.Current.Save();
    }

    /// <summary>Field is the text box being typed in, so that undo takes the text back at once and not by letters.</summary>
    void Touch(object? field)
    {
        _dirty = true;
        _history.Add(Rules.Copy(_report), field);
        ShowMessage("");
        UpdateFigures();
    }

    void ShowMessage(string text)
    {
        _refused = false;
        _message.Text = text;
        _message.Visible = text != "";
    }

    /// <summary>What a report needs before it counts as sent. Notes stay optional.</summary>
    (string Text, bool Done, bool Needed)[] Checks() =>
    [
        ("وضعیت جوی انتخاب شد", _report.Weather.SiteStatus != "", true),
        ("حداقل یک فعالیت با مقدار", _report.Narratives.Any(n => n.Qty > 0), true),
        ("نیروی انسانی ثبت شد", _report.ManPower.Any(m => m.Present() > 0), true),
        ("یادداشت (اختیاری)", _report.Comments is not { Client: "", Contractor: "", Hse: "" }, false),
    ];

    void UpdateFigures()
    {
        _save.Enabled = _undo.Enabled = _dirty;
        foreach (var (tab, count) in _tabs.Zip([_report.Narratives.Count, _report.ManPower.Sum(m => m.Present()), _report.Machinery.Sum(m => m.DayQty + m.NightQty)])) tab.SetCount(Shamsi.Digits($"({count})"));
        foreach (var drawing in new[] { _state, _figures, _checks }) drawing.Invalidate();
    }

    // ---- screen ----

    /// <summary>Builds the whole window from the current state; also used to switch theme.</summary>
    void Render()
    {
        SuspendLayout();
        foreach (var old in Controls.Cast<Control>().ToList()) old.Dispose();
        _pages.Clear();
        (BackColor, ForeColor, FormCaptionBackColor) = (Chrome, Ink, Nav);
        FormCaptionTextColor = NavInk;
        // Docking runs from the last added control to the first, so the filling one goes in first.
        Controls.Add(_host = new Panel { Dock = DockStyle.Fill });
        Controls.Add(_bar = TopBar());
        // It also holds the progress bar and the message of the first load.
        PageOf(Daily);
        ShowPage();
        ResumeLayout(true);
    }

    /// <summary>Puts the chosen module under the menu bar.</summary>
    void ShowPage()
    {
        var page = PageOf(_module);
        if (page is MenuPage home && _menu != null) home.Show(_menu);
        if (page is RegisterPage list && _place != "") list.Pick(_place);
        _place = "";
        page.Visible = true;
        foreach (var other in _pages.Values.Where(p => p != page))
        {
            // Else the focus would move on by itself, and a menu button that gets it opens its page.
            if (other.ContainsFocus) ActiveControl = null;
            other.Visible = false;
        }
    }

    Control PageOf(string module)
    {
        if (_pages.TryGetValue(module, out var page)) return page;
        _pages[module] = page = module switch
        {
            Daily => _main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(24), S(14), S(24), S(20)) },
            Home when _menu != null => new MenuPage(_store, _lookups, Go),
            // Until the lists are read, or for good when there are no rights.
            Home => _lookups.JobTitles.Count == 0 && _lookups.Rights == null ? new Panel { Dock = DockStyle.Fill } : Nothing("هنوز هیچ بخشی از برنامه برای شما باز نشده است. از مدیر برنامه بخواهید.", Locked),
            Printouts => new ReportsPage(_store, _lookups),
            Archive => new ReportsPage(_store, _lookups, day => BeginInvoke(() => ShowDay(day)), _search),
            _ => new RegisterPage(_store, module, _lookups),
        };
        // The last one added lies under the others.
        _host.Controls.Add(page);
        if (module == Daily)
        {
            _calendar?.Dispose();
            Calendar();
            ShowReport();
        }
        return page;
    }

    void ShowBar()
    {
        _bar.Dispose();
        Controls.Add(_bar = TopBar());
    }

    void ShowReport()
    {
        // Windows would show a hidden page when its drawing is turned on again.
        var visible = _main.Visible;
        if (visible) Redraw(_main, false);
        _main.SuspendLayout();
        foreach (var old in _main.Controls.Cast<Control>().ToList()) old.Dispose();
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(2), S(4), S(2), S(12)) };
        card.Controls.Add(_entry = new Panel { Dock = DockStyle.Fill });
        card.Controls.Add(TabStrip());
        var conditions = new Panel { Dock = DockStyle.Top, Height = S(142), Padding = new Padding(0, 0, 0, S(14)) };
        conditions.Controls.Add(WeatherCard());
        conditions.Controls.Add(new Panel { Dock = DockStyle.Left, Width = S(14) });
        conditions.Controls.Add(CheckCard());
        _main.Controls.Add(card);
        _main.Controls.Add(conditions);
        _main.Controls.Add(_figures = new Drawing(DrawFigures) { Dock = DockStyle.Top, Height = S(104) });
        _main.Controls.Add(_message = new Label { Dock = DockStyle.Top, Height = S(36), Visible = false, BackColor = BadPage, ForeColor = Bad, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(12), 0, S(12), 0), AutoEllipsis = true });
        _main.Controls.Add(Header());
        _main.Controls.Add(_progress = new ProgressBar { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false });
        ShowTab();
        UpdateFigures();
        FillDays();
        _main.ResumeLayout(true);
        if (visible) Redraw(_main, true);
    }

    /// <summary>The tabs of the old program from the left, and what it did not have on the right.</summary>
    Control TopBar()
    {
        var bar = Ruled(new Panel { Dock = DockStyle.Top, Height = S(57) + 1, BackColor = Nav, Padding = new Padding(S(12), S(8), S(16), S(8)), RightToLeft = RightToLeft.No }, DockStyle.Bottom);
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Left, WrapContents = false, AutoSize = true };
        _menus = OldMenu.Tabs.ToDictionary(menu => menu, menu => new TabButton(menu.Title));
        MarkMenus();
        foreach (var (menu, tab) in _menus)
        {
            tab.CheckedChanged += (_, _) => { if (tab.Checked && menu != _menu) BeginInvoke(() => OpenMenu(menu)); };
            // From a page back to the menu it was opened from.
            tab.MouseClick += (_, _) => { if (menu == _menu && _module != Home) BeginInvoke(() => OpenMenu(menu)); };
            tabs.Controls.Add(tab);
        }
        ActionButton Drop(string text, char sign, Func<IEnumerable<Act?>> acts)
        {
            var button = new ActionButton(text, Look.Quiet, sign) { Dock = DockStyle.Right, RightToLeft = RightToLeft.Yes };
            button.Click += (_, _) => { if (!_busy) RightClick.Show(button, new Point(button.Width, button.Height), acts()); };
            return button;
        }
        var (left, update) = (new Panel { Dock = DockStyle.Fill }, new UpdateBar(true) { RightToLeft = RightToLeft.Yes });
        left.Controls.AddRange(update, tabs);
        // On a small screen the last tab needs the room more than the update line.
        left.Layout += (_, _) =>
        {
            var start = Math.Max(tabs.Right, left.Width - S(110));
            update.SetBounds(start, 0, Math.Max(0, left.Width - start), left.Height);
        };
        bar.Controls.Add(left);
        if (Modules.Any()) bar.Controls.Add(Drop("سایر بخش‌ها", Ui.Empty, () => Modules.Select(m => new Act(m, () => Switch(m, () => { _menu = null; MarkMenus(); })))));
        bar.Controls.Add(Drop(_user, Ui.People, () =>
        [
            new(_source, null), null,
            new(Ui.Dark ? "پوسته روشن" : "پوسته تیره", () => SwitchTheme(!Ui.Dark)),
            .. _store is SqlStore account ? new Act?[] { new("مدیریت دسترسی", OpenAccess), new("تغییر رمز عبور", () => { if (!_busy && MayLeave() && PasswordForm.Ask(this, account)) SignOut(); }) } : [],
            new("درباره برنامه", About, "F1"), null,
            new("خروج و تغییر کاربر", () => { if (!_busy && MayLeave()) SignOut(); }),
        ]));
        bar.Controls.Add(new Drawing((g, r) => DrawLogo(g, new Rectangle(r.Right - S(61), S(1), S(61), S(36)))) { Dock = DockStyle.Right, Width = S(67), AccessibleName = "سامانه پیمانکاران" });
        return bar;
    }

    /// <summary>Changes the tabs in place: a new bar would blink.</summary>
    void MarkMenus()
    {
        var shown = OldMenu.For(_lookups, _extra).ToList();
        foreach (var (menu, tab) in _menus) (tab.Visible, tab.Checked) = (shown.Contains(menu), menu == _menu);
    }

    async void OpenAccess()
    {
        if (!_busy) await AccessForm.Open(this);
    }

    void OpenMenu(MenuTab menu) => Switch(Home, () => _menu = menu);

    /// <summary>What a button of the menu opens.</summary>
    void Go(MenuEntry item)
    {
        if (item.Does == MenuDoes.People) OpenAccess();
        else if (item.Does == MenuDoes.Tab)
        {
            var menu = OldMenu.Target(item);
            _extra.Add(menu);
            Switch(Home, () => { _menu = menu; MarkMenus(); });
        }
        else if (item.Part == Daily) Switch(Daily, () => _tab = int.Parse(item.Place));
        else Switch(item.Part, () => _place = item.Place);
    }

    /// <summary>Back to the login screen. The caller has already asked about unsaved changes.</summary>
    void SignOut()
    {
        SignedOut = true;
        Close();
    }

    void SwitchTheme(bool dark)
    {
        // A register is loaded again, so its unsaved rows would be lost.
        if (_theming || _page?.MayDiscard() == false) return;
        _grid?.EndEdit();
        // Windows handles waiting clicks while it changes the colours; a second change inside the first would run into it.
        _theming = true;
        SetTheme(dark);
        _theming = false;
        Settings.Current.Dark = dark;
        Settings.Current.Save();
        Render();
        _main.Enabled = !_busy;
        _ = Preload();
    }

    // ---- the day ----

    /// <summary>The last thirty days, opened from the date in the header.</summary>
    void Calendar()
    {
        _calendar = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, KeyPreview = true, AccessibleName = "انتخاب روز",
            Size = new Size(S(360), S(420)), BackColor = Edge, ForeColor = Ink, Font = Body, RightToLeft = RightToLeft.Yes, Padding = new Padding(1),
        };
        _calendar.Deactivate += (_, _) => _calendar.Hide();
        _calendar.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) _calendar.Hide(); };
        var top = new Panel { Dock = DockStyle.Top, Height = S(48), BackColor = Page, Padding = new Padding(S(6), S(6), S(12), S(6)) };
        top.Controls.Add(_range = new Label { Dock = DockStyle.Fill, Font = Bold, TextAlign = ContentAlignment.MiddleLeft });
        var older = new ActionButton("قبل", Look.Quiet) { AccessibleName = "۳۰ روز قبل", Dock = DockStyle.Left };
        _newer = new ActionButton("بعد", Look.Quiet) { AccessibleName = "۳۰ روز بعد", Dock = DockStyle.Left };
        older.Click += async (_, _) => await MoveDays(_lastDay.AddDays(-DayList.Length));
        _newer.Click += async (_, _) => await MoveDays(_lastDay.AddDays(DayList.Length));
        top.Controls.AddRange([older, _newer]);
        _list = new DayList();
        _list.Picked += async day =>
        {
            _calendar.Hide();
            if (day != _report.ReportDate) await Open(day);
        };
        _calendar.Controls.AddRange([_list, top]);
    }

    void FillDays()
    {
        _range.Text = $"{Shamsi.DayMonth(_lastDay.AddDays(1 - DayList.Length))} تا {Shamsi.DayMonth(_lastDay)}";
        _newer.Enabled = _lastDay < _today;
        _list.Fill(_lastDay, _days, _report.ReportDate);
    }

    Control Header()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = S(92) };
        var top = new Panel { Dock = DockStyle.Top, Height = S(48), Padding = new Padding(0, S(4), 0, S(4)) };
        var below = new Panel { Dock = DockStyle.Top, Height = S(36) };
        var title = _report.ReportNo == "" ? Daily : $"{Daily} شماره {_report.ReportNo}";

        _save = new ActionButton("ذخیره گزارش", Look.Primary) { Dock = DockStyle.Left, Visible = Writes };
        _save.Click += async (_, _) => await Save();
        _state = new Drawing((g, r) =>
        {
            var complete = Checks().All(c => c.Done || !c.Needed);
            var (text, fill, ink) = _dirty ? ("ذخیره نشده", WarmPage, Warm) : _report.Version == 0 ? ("پیش‌نویس", Head, Mute) : complete ? ("ثبت‌شده و کامل", GoodPage, Good) : ("ثبت‌شده، ناقص", WarmPage, Warm);
            Box(g, new Rectangle(S(8), S(5), r.Width - S(16), S(30)), fill, fill, 30);
            Ui.Text(g, text, Bold, new Rectangle(S(8), S(5), r.Width - S(16), S(30)), ink);
        }) { Dock = DockStyle.Left, Width = S(150) };

        // The middle button shows the date and opens the list of days.
        _date = new ActionButton(Shamsi.Long(_report.ReportDate), sign: Ui.Calendar) { Dock = DockStyle.Left, Width = S(200), AccessibleName = "انتخاب روز" };
        _date.Click += (_, _) =>
        {
            if (_busy) return;
            _calendar.Location = _date.PointToScreen(new Point(0, _date.Height + S(4)));
            _calendar.Show(this);
            _list.Focus();
        };
        var (before, after) = (new ActionButton("\u203A") { Dock = DockStyle.Left, AccessibleName = "روز قبل" }, new ActionButton("\u2039") { Dock = DockStyle.Left, AccessibleName = "روز بعد" });
        before.Click += async (_, _) => await Open(_report.ReportDate.AddDays(-1));
        after.Click += async (_, _) => await Open(_report.ReportDate.AddDays(1));

        top.Controls.Add(new Label { Text = title, Font = Title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false });
        foreach (var control in new Control[] { before, Gap(), _date, Gap(), after, _state, _save }) top.Controls.Add(control);

        _undo = new ActionButton("لغو تغییرات", Look.Quiet) { Dock = DockStyle.Left, Visible = Writes };
        _undo.Click += async (_, _) => await Open(_report.ReportDate);
        (string, Action)[] links =
        [
            ("رفتن به امروز", async () => await Open(_today)), ("چاپ", PrintReport), ("PDF", async () => await SavePdf()), ("خروجی اکسل", SaveExcel),
            .. Writes ? new (string, Action)[] { ("ورود از اکسل", async () => await Import(ExchangeFiles.ExcelFilter)) } : [],
            // Whoever enters the contractors' reports at the office also makes their login files, and the window offers only that.
            .. Access.Files(_lookups.Rights, 1) || _lookups.Office && Writes ? new (string, Action)[] { ("خروجی فایل", Export) } : [],
            .. Access.Files(_lookups.Rights, 2) ? new (string, Action)[] { ("ورود فایل", async () => await Import(ExchangeFiles.Filter)) } : [],
        ];
        foreach (var (text, click) in links)
        {
            var button = new ActionButton(text, Look.Quiet) { Dock = DockStyle.Left };
            button.Click += (_, _) => click();
            below.Controls.Add(button);
        }
        below.Controls.Add(_undo);
        _find = null;
        if (Access.Level(_lookups.Rights, Archive) > 0)
        {
            _find = new TextBox { BorderStyle = BorderStyle.None, MaxLength = 50, AccessibleName = "جستجو در همه گزارش‌ها", PlaceholderText = "جستجو در همه گزارش‌ها" };
            _find.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                BeginInvoke(() => Find(_find.Text.Trim()));
            };
            below.Controls.Add(new Field(_find) { Dock = DockStyle.Left, Width = S(180) });
        }
        header.Controls.AddRange([below, top]);
        return header;

        static Panel Gap() => new() { Dock = DockStyle.Left, Width = S(6) };
    }

    void DrawFigures(Graphics g, Rectangle r)
    {
        var direct = _lookups.JobTitles.Where(j => j.Direct).Select(j => j.Id).ToHashSet();
        var present = _report.ManPower.Sum(m => m.Present());
        var directPresent = _report.ManPower.Where(m => direct.Contains(m.JobId)).Sum(m => m.Present());
        var (active, idle, broken) = (_report.Machinery.Sum(m => m.DayQty + m.NightQty), _report.Machinery.Sum(m => m.IdleQty), _report.Machinery.Sum(m => m.RepairQty));
        var checks = Checks();
        var done = checks.Count(c => c.Done && c.Needed);
        var needed = checks.Count(c => c.Needed);

        var (gap, height) = (S(14), r.Height - S(14));
        var width = (r.Width - 3 * gap) / 4;
        void Draw(int i, string name, string figure, string note, char sign)
        {
            var box = new Rectangle(r.Width - width - i * (width + gap), 0, width, height);
            Raised(g, box, Page, Line, 20);
            var tile = new Rectangle(box.X + S(14), box.Y + S(12), S(42), S(42));
            Box(g, tile, Pick, Pick, 20);
            DrawSign(g, sign, tile, Warm, true);
            var text = Rectangle.Inflate(box, -S(16), 0);
            Ui.Text(g, name, Body, text with { Y = S(8), Height = S(22) }, Mute, TextFormatFlags.Right);
            Ui.Text(g, Shamsi.Digits(figure), Figure, text with { Y = S(28), Height = S(36) }, Ink, TextFormatFlags.Right);
            if (note != "") Ui.Text(g, Shamsi.Digits(note), Small, text with { Y = S(64), Height = S(20) }, Mute, TextFormatFlags.Right);
        }
        Draw(0, "نفرات حاضر", $"{present}", $"مستقیم {directPresent}، غیرمستقیم {present - directPresent}، استراحت {_report.ManPower.Sum(m => m.Resting())}", Ui.People);
        Draw(1, "ماشین‌آلات فعال", $"{active}", $"آماده به کار {idle}، در تعمیر {broken}", Truck);
        Draw(2, "فعالیت‌های روز", $"{_report.Narratives.Count}", $"با مقدار ثبت‌شده {_report.Narratives.Count(n => n.Qty > 0)}", Hammer);
        Draw(3, "تکمیل گزارش", $"{done} از {needed}", "", Done);
        var part = (width - S(32)) / needed;
        for (var i = 0; i < needed; i++)
        {
            var color = i < done ? Accent : Line;
            Box(g, new Rectangle(S(16) + (needed - 1 - i) * part, S(70), part - S(4), S(8)), color, color, 8);
        }
    }

    Control CheckCard()
    {
        var card = new Card { Dock = DockStyle.Left, Width = S(244), Padding = new Padding(S(16), S(10), S(16), S(10)) };
        card.Controls.Add(_checks = new Drawing((g, r) =>
        {
            Ui.Text(g, "آماده ارسال؟", Heading, r with { Height = S(24) }, Ink, TextFormatFlags.Right);
            foreach (var (i, (text, ok, _)) in Checks().Index())
            {
                var (top, circle) = (S(27 + i * 20), new Rectangle(r.Right - S(17), S(29 + i * 20), S(16), S(16)));
                Box(g, circle, ok ? Good : Page, ok ? Good : Edge, 16);
                if (ok)
                {
                    using var pen = new Pen(Page, S(2));
                    g.DrawLines(pen, [new(circle.X + S(4), circle.Y + S(8)), new(circle.X + S(7), circle.Y + S(10)), new Point(circle.X + S(11), circle.Y + S(5))]);
                }
                Ui.Text(g, text, Small, new Rectangle(r.X, top, r.Width - S(24), S(20)), ok ? Ink : Mute, TextFormatFlags.Right);
            }
        }) { Dock = DockStyle.Fill, AccessibleName = "آماده ارسال؟" });
        return card;
    }

    Control WeatherCard()
    {
        var weather = _report.Weather;
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(16), S(12), S(16), S(8)) };
        var signs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(46), WrapContents = false };
        // A text from the old data that is none of the five signs stays selectable.
        foreach (var (i, name) in Weathers.Append(weather.SiteStatus).Where(w => w != "").Distinct().Index())
        {
            var sign = new WeatherButton(name, i) { Checked = name == weather.SiteStatus };
            sign.CheckedChanged += (_, _) => { if (sign.Checked) { weather.SiteStatus = name; Touch(null); } };
            signs.Controls.Add(sign);
        }
        var fields = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };

        Field Add(string caption, int width, Control input)
        {
            var field = new Field(input) { Size = new Size(S(width), S(36)), Margin = new Padding(0, S(4), S(8), 0) };
            input.AccessibleName = caption;
            fields.Controls.Add(new Label { Text = caption, ForeColor = Mute, AutoSize = true, MinimumSize = new Size(0, S(36)), Margin = new Padding(0, S(4), 0, 0), TextAlign = ContentAlignment.MiddleLeft });
            fields.Controls.Add(field);
            return field;
        }
        void Degrees(string caption, int? value, Action<int?> set)
        {
            var box = new TextBox { Text = Shamsi.Digits($"{value}"), MaxLength = 3, BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center };
            var field = Add(caption, 52, box);
            box.TextChanged += (_, _) =>
            {
                var ok = int.TryParse(Shamsi.Latin(box.Text), NumberStyles.AllowLeadingSign, null, out var degrees);
                field.Invalid = !ok && box.Text.Trim() != "";
                set(ok ? degrees : null);
                Touch(box);
            };
            // Leaves on screen only what will really be saved.
            box.Leave += (_, _) => { if (field.Invalid) box.Text = ""; };
            foreach (var step in new[] { -1, 1 })
            {
                var button = new ActionButton(step < 0 ? "\u2212" : "+") { AccessibleName = (step < 0 ? "کاهش " : "افزایش ") + caption, Margin = new Padding(0, S(4), S(step < 0 ? 4 : 12), 0) };
                button.Click += (_, _) => box.Text = Shamsi.Digits($"{(int.TryParse(Shamsi.Latin(box.Text), NumberStyles.AllowLeadingSign, null, out var now) ? now + step : 0)}");
                fields.Controls.Add(button);
                if (step < 0) fields.Controls.SetChildIndex(button, fields.Controls.GetChildIndex(field));
            }
            field.Margin = new Padding(0, S(4), S(4), 0);
        }

        var number = new TextBox { Text = _report.ReportNo, MaxLength = 20, BorderStyle = BorderStyle.None };
        _number = Add("شماره", 108, number);
        number.TextChanged += (_, _) => { _report.ReportNo = number.Text; _number.Invalid = false; Touch(number); };
        var shift = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
        shift.Items.AddRange(Shifts.Prepend("").Append(weather.WorkShift).Distinct().ToArray());
        shift.SelectedItem = weather.WorkShift;
        shift.SelectedIndexChanged += (_, _) => { weather.WorkShift = (string)shift.SelectedItem!; Touch(null); };
        Add("شیفت", 104, shift);
        Degrees("کمینه", weather.TempMin, v => weather.TempMin = v);
        Degrees("بیشینه دما", weather.TempMax, v => weather.TempMax = v);
        card.Controls.AddRange([fields, signs]);
        card.Enabled = Writes;
        return card;
    }

    Control TabStrip()
    {
        while (!_lookups.Has($"{_tab}") && _tab < 3) _tab++;
        var strip = Ruled(new Panel { Dock = DockStyle.Top, Height = S(44) + 1, Padding = new Padding(S(12), 0, S(10), 0) }, DockStyle.Bottom);
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, Padding = new Padding(0, S(4), 0, 0), Visible = _tab == 0 && Writes };
        foreach (var (text, click) in new (string, Action)[] { ("افزودن ردیف", () => _grid?.NewRow()), ("حذف ردیف", RemoveActivity) })
        {
            var button = new ActionButton(text) { Height = S(32), Margin = new Padding(S(3), 0, S(3), 0) };
            button.Click += (_, _) => click();
            actions.Controls.Add(button);
        }
        // Contractors who are connected write no notes; the offline file still carries theirs to the office.
        string[] names = ["فعالیت‌ها", "نیروی انسانی", "ماشین‌آلات", "یادداشت‌ها"];
        _tabs = names.Select((name, i) =>
        {
            var tab = new TabButton(name) { Checked = i == _tab };
            tab.CheckedChanged += (_, _) =>
            {
                if (!tab.Checked) return;
                _grid?.EndEdit();
                Redraw(_entry, false);
                (_tab, actions.Visible) = (i, i == 0 && Writes);
                ShowTab();
                Redraw(_entry, true);
            };
            return tab;
        }).ToArray();
        foreach (var (i, tab) in _tabs.Index()) tab.Visible = _lookups.Has($"{i}");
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
            0 when Writes || _report.Narratives.Count > 0 => Activities(),
            1 => People(),
            2 => Machines(),
            _ => null,
        };
        if (_grid != null)
        {
            _grid.ReadOnly = !Writes;
            _grid.Edited += () => Touch(null);
            _grid.Notice += ShowMessage;
            if (Writes) _grid.More = _ =>
            [
                .. _tab == 0 ? [new("حذف ردیف", _grid?.Chosen().Count > 0 ? RemoveActivity : null)] : Array.Empty<Act?>(),
                new("برگرداندن آخرین تغییر", _history.CanUndo ? () => Undo(true) : null, "Ctrl+Z"),
            ];
            if (_tab == 0 && Writes) _grid.Add = from => _report.Narratives.Add(from is { } row ? _report.Narratives[row].Copy() : new Narrative());
            _grid.Rejected += text =>
            {
                ShowMessage(text);
                _refused = true;
            };
            // Without this the save button would stay off until the typed cell is left.
            _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid?.IsCurrentCellDirty == true) _save.Enabled = _undo.Enabled = true; };
        }
        _entry.Controls.Add(_grid ?? (_tab == 3 ? Notes() : Nothing("برای این روز فعالیتی ثبت نشده است." + (Writes ? " با «افزودن ردیف» شروع کنید." : ""), Empty)));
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
            new("نوع", 10, m => jobs.TryGetValue(m.JobId, out var j) ? j.Direct ? "مستقیم" : "غیرمستقیم" : "", Tag: m => jobs.TryGetValue(m.JobId, out var j) ? j.Direct : null),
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

    void RemoveActivity()
    {
        if (_grid?.Chosen() is not { Count: > 0 } rows) return;
        _grid.CancelEdit();
        foreach (var row in rows) _report.Narratives.RemoveAt(row);
        Touch(null);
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
            var box = new TextBox { Text = text, AccessibleName = title, MaxLength = 500, Multiline = true, BorderStyle = BorderStyle.None, ReadOnly = !Writes };
            box.TextChanged += (_, _) => { set(box.Text); Touch(box); };
            notes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            notes.Controls.Add(new Label { Text = title, ForeColor = Mute, Dock = DockStyle.Fill, Margin = new Padding(S(8), 0, S(8), 0) }, i, 0);
            notes.Controls.Add(new Field(box) { Dock = DockStyle.Fill, Margin = new Padding(S(8), 0, S(8), 0) }, i, 1);
        }
        return notes;
    }
}
