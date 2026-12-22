using System.ComponentModel;
using System.Data;
using ContractorApp.Core;
using Microsoft.Data.Sql;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>Chooses where the data comes from: the web service, the office database, this computer, or sample data.</summary>
class LoginForm : Form
{
    static readonly string[] Modes = ["اینترنت", "شبکه دفتر", "بدون اتصال"];

    readonly Settings _settings = Settings.Current;
    readonly Panel _fields = new();
    readonly Label _error = new() { ForeColor = Bad };
    readonly ActionButton _enter = new("ورود", Look.Primary), _sample = new("مشاهده با داده نمونه", Look.Quiet), _setup = new("راه‌اندازی پایگاه داده", Look.Quiet), _test = new("آزمایش اتصال");
    readonly FlowLayoutPanel _modes = new() { WrapContents = false };
    TextBox _password = new();
    int _y;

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
        Place(_modes, 104, 41);
        Place(_fields, 162, 268);
        Place(_error, 432, 48);
        Place(_enter, 482, 38);
        Place(_test, 482, 38);
        _test.Width = TextWidth(_test.Text, Bold) + S(32);
        _sample.SetBounds(S(200), S(528), S(171), S(32));
        _setup.SetBounds(S(29), S(528), S(171), S(32));
        Controls.AddRange(_sample, _setup);
        AcceptButton = _enter;
        ShowWhole(this, () => Task.CompletedTask);

        foreach (var (i, name) in Modes.Index())
        {
            var tab = new TabButton(name) { Checked = i == _settings.Mode };
            tab.CheckedChanged += (_, _) => { if (tab.Checked) Show(i); };
            _modes.Controls.Add(tab);
        }
        Show(Math.Clamp(_settings.Mode, 0, Modes.Length - 1));

        _enter.Click += async (_, _) => await SignIn();
        _test.Click += async (_, _) => await Try(async () =>
        {
            if (!HasServer()) return;
            await SqlStore.CheckOffice(await Resolve());
            Say("اتصال برقرار است. می‌توانید وارد شوید.", Good);
        });
        _sample.Click += async (_, _) => await Try(() => Finish(new SampleStore(DateOnly.FromDateTime(DateTime.Today)), "داده نمونه", "کاربر نمونه"));
        _setup.Click += (_, _) =>
        {
            if (!HasServer()) return;
            using var form = new SetupForm(SqlStore.ConnectionString(_settings.Server, _settings.Database, _settings.User, _password.Text));
            form.ShowDialog(this);
        };
    }

    void Show(int mode)
    {
        (_settings.Mode, _error.Text, _y, _setup.Visible, _test.Visible) = (mode, "", 0, mode == 1, mode == 1);
        _enter.Left = mode == 1 ? _test.Right + S(8) : S(32);
        _enter.Width = S(368) - _enter.Left;
        foreach (var old in _fields.Controls.Cast<Control>().ToList()) old.Dispose();
        if (mode == 2)
        {
            _fields.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, ForeColor = Mute,
                Text = "گزارش‌ها روی همین رایانه نگه‌داری می‌شوند.\n\nبار اول فایلی را که دفتر فرستاده است با «ورود فایل» باز کنید تا فهرست مشاغل و ماشین‌آلات بیاید. سپس گزارش‌ها را با «خروجی فایل» برای دفتر بفرستید.",
            });
            return;
        }
        if (mode == 0) Input("نشانی سرویس", _settings.Address, v => _settings.Address = v, 200);
        else Pick("نام سرور", "جستجو", _settings.Server, v => _settings.Server = v, FindServers);
        Input(mode == 1 ? "نام کاربری (خالی: حساب ویندوز)" : "نام کاربری", _settings.User, v => _settings.User = v, 20);
        _password = Input("رمز عبور", "", _ => { }, 128);
        _password.UseSystemPasswordChar = true;
        if (mode == 1) Pick("نام پایگاه داده", "فهرست", _settings.Database, v => _settings.Database = v, FindDatabases);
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
            switch (_settings.Mode)
            {
                case 0:
                    var api = new ApiClient(_settings.Service ?? throw new StoreException("نشانی سرویس باید با https شروع شود."));
                    await api.Login(_settings.User, _password.Text);
                    await Finish(api, "متصل به سرور", _settings.User);
                    break;
                case 1:
                    if (!HasServer()) return;
                    var connection = await Resolve();
                    await SqlStore.CheckOffice(connection);
                    var user = _settings.User == "" ? Environment.UserName : _settings.User;
                    await SqlStore.SignedIn(connection, user, "شبکه دفتر");
                    await Finish(new SqlStore(connection, user, null), "شبکه دفتر", user);
                    break;
                default:
                    await Finish(new LocalStore(Settings.LocalData), "بدون اتصال", "این رایانه");
                    break;
            }
        });
        if (_error.Text != "" && _settings.Mode != 2) { _password.Focus(); _password.SelectAll(); }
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

    void SetBusy(bool busy) => _modes.Enabled = _fields.Enabled = _enter.Enabled = _test.Enabled = _sample.Enabled = _setup.Enabled = !busy;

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
