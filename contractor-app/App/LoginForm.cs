using System.ComponentModel;
using System.Data;
using ContractorApp.Core;
using Microsoft.Data.Sql;
using Velopack.Locators;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>Chooses where the data comes from: the office database, this computer, or sample data.</summary>
class LoginForm : Form
{
    const int Office = 1, Offline = 2;

    readonly Settings _settings = Settings.Current;
    readonly Panel _fields = new();
    readonly Label _error = new() { ForeColor = Bad };
    readonly ActionButton _enter = new("ورود", Look.Primary), _sample = new("مشاهده با داده نمونه", Look.Quiet), _setup = new("راه‌اندازی پایگاه داده", Look.Quiet), _test = new("آزمایش اتصال"),
        _reset = new("رمز را فراموش کرده‌ام", Look.Quiet), _unlock = new("رفع قفل با رمز مدیر", Look.Quiet);
    readonly FlowLayoutPanel _modes = new() { WrapContents = false };
    TextBox _name = new(), _password = new();
    int _y;
    /// <summary>The data file for working without a connection, and whether a login file may make it.</summary>
    string _file;
    bool _new;
    /// <summary>What is in that file; null when it cannot be read.</summary>
    LocalStore? _data;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public MainForm? Main { get; private set; }

    public LoginForm()
    {
        Text = $"ورود به سامانه پیمانکاران - نسخه {typeof(LoginForm).Assembly.GetName().Version!.ToString(3)}";
        (BackColor, ForeColor, Font, FormCaptionBackColor, FormCaptionTextColor) = (Page, Ink, Body, Nav, NavInk);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterScreen, FormBorderStyle.FixedDialog, false);
        ClientSize = new Size(S(400), S(570));

        void Place(Control c, int y, int height) { c.SetBounds(S(32), S(y), S(336), S(height)); Controls.Add(c); }
        Controls.Add(new Drawing((g, r) =>
        {
            DrawShed(g, new Rectangle(S(16), S(8), S(116), r.Height - S(8)), Color.FromArgb(90, Strong));
            DrawLogo(g, new Rectangle(r.Right - S(80), S(20), S(48), S(48)));
            Ui.Text(g, "سامانه پیمانکاران", Title, new Rectangle(S(32), S(20), r.Width - S(124), S(48)), NavInk, TextFormatFlags.Right);
        }) { Dock = DockStyle.Top, Height = S(88), BackColor = Dark ? Nav : Ui.Pick, AccessibleName = "سامانه پیمانکاران" });
        var update = new UpdateBar(true) { BackColor = Dark ? Nav : Ui.Pick, Bounds = new Rectangle(S(32), S(62), S(276), S(22)) };
        Controls.Add(update);
        update.BringToFront();
        Place(_modes, 104, 41);
        Place(_fields, 162, 268);
        Place(_error, 432, 48);
        Place(_enter, 482, 38);
        Place(_test, 482, 38);
        _test.Width = TextWidth(_test.Text, Bold) + S(46);
        foreach (var right in new[] { _sample, _unlock }) right.SetBounds(S(194), S(528), S(177), S(32));
        foreach (var left in new[] { _setup, _reset }) left.SetBounds(S(29), S(528), S(165), S(32));
        Controls.AddRange(_sample, _setup, _reset, _unlock);
        AcceptButton = _enter;
        ShowWhole(this, () => Task.CompletedTask);

        (_file, _new) = _settings.DataFile == "" ? (Settings.LocalData, true) : (_settings.DataFile, false);
        Tabs();

        _enter.Click += async (_, _) => await SignIn();
        _test.Click += async (_, _) => await Try(async () =>
        {
            if (!HasServer()) return;
            await SqlStore.CheckOffice(await Resolve());
            Say("اتصال برقرار است. می‌توانید وارد شوید.", Good);
        });
        _reset.Click += async (_, _) => await Try(LoadLogin);
        _unlock.Click += (_, _) =>
        {
            using var form = new UnlockForm();
            if (form.ShowDialog(this) != DialogResult.OK) return;
            _settings.Locked = false;
            _settings.Save();
            Tabs();
        };
        _sample.Click += async (_, _) => await Try(() => Finish(new SampleStore(DateOnly.FromDateTime(DateTime.Today)), "داده نمونه", "کاربر نمونه"));
        _setup.Click += (_, _) =>
        {
            if (!HasServer()) return;
            using var form = new SetupForm(SqlStore.ConnectionString(_settings.Server, _settings.Database, _settings.User, _password.Text));
            form.ShowDialog(this);
        };
    }

    /// <summary>A contractor's computer has only the offline way in.</summary>
    void Tabs()
    {
        foreach (var old in _modes.Controls.Cast<Control>().ToList()) old.Dispose();
        _settings.Mode = _settings.Locked || _settings.Mode == Offline ? Offline : Office;
        foreach (var (mode, name) in new[] { (Office, "شبکه دفتر"), (Offline, "بدون اتصال") })
        {
            if (mode == Office && _settings.Locked) continue;
            var tab = new TabButton(name) { Checked = mode == _settings.Mode };
            tab.CheckedChanged += (_, _) => { if (tab.Checked) Show(mode); };
            _modes.Controls.Add(tab);
        }
        (_sample.Visible, _unlock.Visible) = (!_settings.Locked, _settings.Locked);
        Show(_settings.Mode);
    }

    void Show(int mode)
    {
        (_settings.Mode, _error.Text, _y, _setup.Visible, _test.Visible) = (mode, "", 0, mode == Office, mode == Office);
        _enter.Left = mode == Office ? _test.Right + S(8) : S(32);
        _enter.Width = S(368) - _enter.Left;
        foreach (var old in _fields.Controls.Cast<Control>().ToList()) old.Dispose();
        (_name, _password, _data, _reset.Visible, _enter.Text) = (new(), new(), null, false, "ورود");
        if (mode == Offline)
        {
            var path = Input("فایل اطلاعات روی این رایانه", _file, _ => { }, 0);
            // Two lines, so that the end of a long path shows too.
            (path.ReadOnly, path.Multiline, path.Parent!.Height) = (true, true, S(60));
            _y += 24;
            var (existing, fresh) = (new ActionButton("انتخاب فایل موجود"), new ActionButton("فایل تازه در جای دیگر"));
            existing.SetBounds(S(172), S(_y), S(164), S(36));
            fresh.SetBounds(0, S(_y), S(164), S(36));
            existing.Click += (_, _) => Choose(new OpenFileDialog());
            fresh.Click += (_, _) => Choose(new SaveFileDialog { OverwritePrompt = false, FileName = Path.GetFileName(Settings.LocalData) });
            _fields.Controls.AddRange(existing, fresh);
            _y += 46;
            try { _data = LocalStore.Open(_file, _new); }
            catch (StoreException e) { Say(e.Message, Bad); return; }
            if (_data.Account is { } account)
            {
                _name = Input("نام کاربری", account.User, _ => { }, 50);
                _password = Input("رمز عبور", "", _ => { }, 128);
                _password.UseSystemPasswordChar = true;
                _reset.Visible = true;
                return;
            }
            _enter.Text = "باز کردن فایل ورود";
            _fields.Controls.Add(new Label
            {
                Bounds = new(0, S(_y), S(336), S(130)), ForeColor = Mute,
                Text = "برای شروع، فایل ورودی را که دفتر به شما داده است باز کنید و نام کاربری و رمز خود را انتخاب کنید.\n\nاز آن پس این رایانه فقط «بدون اتصال» و برای همان پیمانکار کار می‌کند." + (File.Exists(_file) ? " اطلاعات قبلی این رایانه می‌ماند." : ""),
            });
            return;
        }
        Pick("نام سرور", "جستجو", _settings.Server, v => _settings.Server = v, FindServers);
        Input("نام کاربری (خالی: حساب ویندوز)", _settings.User, v => _settings.User = v, 20);
        _password = Input("رمز عبور", "", _ => { }, 128);
        _password.UseSystemPasswordChar = true;
        Pick("نام پایگاه داده", "فهرست", _settings.Database, v => _settings.Database = v, FindDatabases);
    }

    void Choose(FileDialog dialog)
    {
        using (dialog)
        {
            (dialog.Filter, dialog.DefaultExt) = ("فایل اطلاعات (*.json)|*.json", "json");
            if (Directory.Exists(Path.GetDirectoryName(_file))) dialog.InitialDirectory = Path.GetDirectoryName(_file);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            // An update replaces this folder and uninstalling deletes it.
            if (VelopackLocator.Current.RootAppDir is { } program && Path.GetFullPath(dialog.FileName).StartsWith(Path.TrimEndingDirectorySeparator(program) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                Say("پوشه برنامه با هر به‌روزرسانی عوض می‌شود و فایل در آن از بین می‌رود. جای دیگری را انتخاب کنید.", Bad);
                return;
            }
            (_file, _new) = (dialog.FileName, !File.Exists(dialog.FileName));
        }
        Show(Offline);
    }

    TextBox Input(string caption, string value, Action<string> set, int max)
    {
        var box = new TextBox { Text = value, BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = max, AccessibleName = caption };
        Row(caption, box, set, 0);
        return box;
    }

    /// <summary>A box to type in, with a button that fills its list.</summary>
    void Pick(string caption, string button, string value, Action<string> set, Func<Task<List<string>>> find)
    {
        var box = new ComboBox { Text = value, FlatStyle = FlatStyle.Flat, RightToLeft = RightToLeft.No, MaxLength = 128, AccessibleName = caption };
        var fill = new ActionButton(button) { AccessibleName = $"{button} {caption}" };
        fill.SetBounds(0, S(_y + 22), S(100), S(36));
        Row(caption, box, set, 108);
        _fields.Controls.Add(fill);
        fill.Click += async (_, _) =>
        {
            List<string> found = [];
            await Try(async () => found = await find());
            if (found.Count == 0) return;
            box.Items.Clear();
            box.Items.AddRange([.. found]);
            box.Focus();
            box.DroppedDown = true;
        };
    }

    void Row(string caption, Control box, Action<string> set, int left)
    {
        box.TextChanged += (_, _) => set(box.Text.Trim());
        _fields.Controls.Add(new Label { Text = caption, ForeColor = Mute, Bounds = new(0, S(_y), S(336), S(22)) });
        _fields.Controls.Add(new Field(box) { Bounds = new(S(left), S(_y + 22), S(336 - left), S(36)) });
        _y += 67;
    }

    async Task<List<string>> FindServers()
    {
        Say("در حال جستجوی شبکه…", Mute);
        var found = await Task.Run(() => SqlDataSourceEnumerator.Instance.GetDataSources().Rows.Cast<DataRow>()
            .Select(r => r["InstanceName"] is string { Length: > 0 } instance ? $@"{r["ServerName"]}\{instance}" : $"{r["ServerName"]}").Distinct().Order().ToList());
        // Only servers that run the SQL Server Browser service answer, and firewalls and routers stop the question.
        Say(found.Count == 0 ? "سروری پیدا نشد. بعضی سرورها در جستجو دیده نمی‌شوند؛ نام یا نشانی سرور را تایپ کنید." : "", Mute);
        return found;
    }

    async Task<List<string>> FindDatabases()
    {
        if (_settings.Server == "") throw new StoreException("اول نام سرور را وارد کنید.");
        var found = await SqlStore.Databases(await Resolve());
        if (found.Count == 0) throw new StoreException("ورود به سرور انجام شد، ولی این کاربر به هیچ پایگاه داده‌ای دسترسی ندارد.");
        return found;
    }

    Task<string> Resolve() => SqlStore.Resolve(_settings.Server, _settings.Database, _settings.User, _password.Text);

    void Say(string text, Color color) => (_error.ForeColor, _error.Text) = (color, text);

    bool HasServer()
    {
        Say(_settings.Server == "" || _settings.Database == "" ? "نام سرور و پایگاه داده را وارد کنید." : "", Bad);
        return _error.Text == "";
    }

    async Task SignIn()
    {
        await Try(async () =>
        {
            if (_settings.Mode == Offline)
            {
                // The file may be back since, such as on a drive that was plugged in.
                if (_data == null) Show(Offline);
                else if (_data.Account == null) await LoadLogin();
                else
                {
                    var (store, name, password) = (LocalStore.Open(_file, false), _name.Text, _password.Text);
                    await Task.Run(() => store.SignIn(name, password));
                    await Proceed(store);
                }
                return;
            }
            if (!HasServer()) return;
            var connection = await Resolve();
            await SqlStore.CheckOffice(connection);
            var user = _settings.User == "" ? Environment.UserName : _settings.User;
            await SqlStore.SignedIn(connection, user, "شبکه دفتر");
            await Finish(new SqlStore(connection, user, null), "شبکه دفتر", user);
        });
        if (_error.Text != "") { _password.Focus(); _password.SelectAll(); }
    }

    /// <summary>The first time, and again after a forgotten password: the office's file allows a new user name and password. What is stored stays.</summary>
    async Task LoadLogin()
    {
        using var open = new OpenFileDialog { Filter = ExchangeFiles.Filter };
        if (open.ShowDialog(this) != DialogResult.OK) return;
        var store = LocalStore.Open(_file, _new);
        ExchangeFile file;
        try { file = Exchange.Open(open.FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new StoreException("فایل باز نشد. دسترسی به آن را بررسی کنید.", e); }
        store.CheckLogin(file);
        if (store.Unnamed && !Confirm(this, $"روی این رایانه از قبل گزارش هست. آیا همه مال «{file.Contractor}» است؟")) return;
        using var form = new AccountForm(store, file);
        if (form.ShowDialog(this) != DialogResult.OK) return;
        _settings.Locked = true;
        await Proceed(store);
    }

    Task Proceed(LocalStore store)
    {
        (_settings.DataFile, _new) = (_file, false);
        return Finish(store, store.Account!.Contractor, store.Account.User);
    }

    /// <summary>Runs one job with the form locked, and shows what went wrong.</summary>
    async Task Try(Func<Task> job)
    {
        _error.Text = "";
        SetBusy(true);
        try { await job(); }
        catch (StoreException e) { Say(e.Message, Bad); }
        finally { SetBusy(false); }
    }

    void SetBusy(bool busy) => _modes.Enabled = _fields.Enabled = _enter.Enabled = _test.Enabled = _sample.Enabled = _setup.Enabled = _reset.Enabled = _unlock.Enabled = !busy;

    /// <summary>Stays open until the main window is in sight, so the desktop never shows between the two.</summary>
    async Task Finish(IReportStore store, string source, string user)
    {
        _settings.Save();
        Main = new MainForm(store, source, user);
        Main.Show();
        await Main.InSight;
        DialogResult = DialogResult.OK;
    }
}

/// <summary>The contractor chooses the one user name and password of this computer.</summary>
class AccountForm(LocalStore store, ExchangeFile file) : AskForm($"ورود {file.Contractor}", "ذخیره و ورود", ("نام کاربری دلخواه", store.Account?.User ?? "", false), ("رمز عبور دلخواه", "", true), ("تکرار رمز", "", true))
{
    protected override Task Accept()
    {
        var (user, password) = (Boxes[0].Text, Boxes[1].Text);
        return password != Boxes[2].Text ? throw new StoreException("دو رمز یکی نیستند.") : Task.Run(() => store.SetLogin(file, user, password));
    }
}

/// <summary>For an office computer that was locked by mistake.</summary>
class UnlockForm() : AskForm("رفع قفل بدون اتصال", "رفع قفل", ("رمز مدیر برنامه", "", true))
{
    protected override async Task Accept()
    {
        var password = Boxes[0].Text;
        if (Settings.AdminHash is not { } hash) throw new StoreException("این نسخه برنامه رمز مدیر ندارد.");
        if (!await Task.Run(() => Passwords.IsAdmin(password, hash))) throw new StoreException("رمز مدیر درست نیست.");
    }
}
