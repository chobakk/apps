using System.ComponentModel;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>Chooses where the data comes from: the web service, the office database, this computer, or sample data.</summary>
class LoginForm : Form
{
    static readonly string[] Modes = ["اینترنت", "شبکه دفتر", "بدون اتصال"];

    readonly Settings _settings = Settings.Current;
    readonly Panel _fields = new();
    readonly Label _error = new() { ForeColor = Bad };
    readonly ActionButton _enter = new("ورود", Look.Primary), _sample = new("مشاهده با داده نمونه", Look.Quiet), _setup = new("راه‌اندازی پایگاه داده", Look.Quiet);
    readonly FlowLayoutPanel _modes = new() { WrapContents = false };
    TextBox _password = new();
    int _y;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReportStore? Store { get; private set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Source { get; private set; } = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string User { get; private set; } = "";

    public LoginForm()
    {
        Text = "ورود به سامانه پیمانکاران";
        (BackColor, ForeColor, Font, FormCaptionBackColor, FormCaptionTextColor) = (Page, Ink, Body, Nav, NavInk);
        (RightToLeft, StartPosition, FormBorderStyle, MaximizeBox) = (RightToLeft.Yes, FormStartPosition.CenterScreen, FormBorderStyle.FixedDialog, false);
        ClientSize = new Size(S(400), S(570));

        void Place(Control c, int y, int height) { c.SetBounds(S(32), S(y), S(336), S(height)); Controls.Add(c); }
        Controls.Add(new Drawing((g, r) =>
        {
            DrawLogo(g, new Rectangle(r.Right - S(80), S(20), S(48), S(48)));
            Ui.Text(g, "سامانه پیمانکاران", Title, new Rectangle(S(32), S(20), r.Width - S(124), S(48)), NavInk, TextFormatFlags.Right);
        }) { Dock = DockStyle.Top, Height = S(88), BackColor = Nav, AccessibleName = "سامانه پیمانکاران" });
        Place(_modes, 104, 41);
        Place(_fields, 162, 268);
        Place(_error, 432, 48);
        Place(_enter, 482, 38);
        _sample.SetBounds(S(400) - S(32) - _sample.Width, S(530), _sample.Width, S(30));
        _setup.SetBounds(S(32), S(530), _setup.Width, S(30));
        Controls.AddRange(_sample, _setup);
        AcceptButton = _enter;

        foreach (var (i, name) in Modes.Index())
        {
            var tab = new TabButton(name) { Checked = i == _settings.Mode };
            tab.CheckedChanged += (_, _) => { if (tab.Checked) Show(i); };
            _modes.Controls.Add(tab);
        }
        Show(Math.Clamp(_settings.Mode, 0, Modes.Length - 1));

        _enter.Click += async (_, _) => await SignIn();
        _sample.Click += (_, _) => Finish(new SampleStore(DateOnly.FromDateTime(DateTime.Today)), "داده نمونه", "کاربر نمونه");
        _setup.Click += (_, _) =>
        {
            if (!HasServer()) return;
            using var form = new SetupForm(SqlStore.ConnectionString(_settings.Server, _settings.Database, _settings.User, _password.Text));
            form.ShowDialog(this);
        };
    }

    void Show(int mode)
    {
        (_settings.Mode, _error.Text, _y, _setup.Visible) = (mode, "", 0, mode == 1);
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
        else
        {
            Input("نام سرور", _settings.Server, v => _settings.Server = v, 128);
            Input("نام پایگاه داده", _settings.Database, v => _settings.Database = v, 128);
        }
        Input(mode == 1 ? "نام کاربری (خالی: حساب ویندوز)" : "نام کاربری", _settings.User, v => _settings.User = v, 20);
        _password = Input("رمز عبور", "", _ => { }, 128);
        _password.UseSystemPasswordChar = true;
    }

    TextBox Input(string caption, string value, Action<string> set, int max)
    {
        var box = new TextBox { Text = value, BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = max, AccessibleName = caption };
        box.TextChanged += (_, _) => set(box.Text.Trim());
        _fields.Controls.Add(new Label { Text = caption, ForeColor = Mute, Bounds = new(0, S(_y), S(336), S(22)) });
        _fields.Controls.Add(new Field(box) { Bounds = new(0, S(_y + 22), S(336), S(36)) });
        _y += 67;
        return box;
    }

    bool HasServer()
    {
        _error.Text = _settings.Server == "" || _settings.Database == "" ? "نام سرور و پایگاه داده را وارد کنید." : "";
        return _error.Text == "";
    }

    async Task SignIn()
    {
        _error.Text = "";
        SetBusy(true);
        try
        {
            switch (_settings.Mode)
            {
                case 0:
                    // Passwords travel in the login call, so plain HTTP is accepted only for this computer.
                    if (!Uri.TryCreate(_settings.Address, UriKind.Absolute, out var address) || !(address.Scheme == "https" || address is { Scheme: "http", IsLoopback: true }))
                        throw new StoreException("نشانی سرویس باید با https شروع شود.");
                    var api = new ApiClient(address);
                    await api.Login(_settings.User, _password.Text);
                    Finish(api, "متصل به سرور", _settings.User);
                    break;
                case 1:
                    if (!HasServer()) return;
                    var connection = SqlStore.ConnectionString(_settings.Server, _settings.Database, _settings.User, _password.Text);
                    if (!(await SqlStore.Login(connection, allowAdmin: true) ?? throw new StoreException("ورود پذیرفته نشد. نام کاربری، رمز عبور و نام پایگاه داده را بررسی کنید.")))
                        throw new StoreException("کاربران پیمانکار، در دفتر هم، از زبانه «اینترنت» وارد می‌شوند.");
                    var user = _settings.User == "" ? Environment.UserName : _settings.User;
                    Finish(new SqlStore(connection, user, null), "شبکه دفتر", user);
                    break;
                default:
                    Finish(new LocalStore(Settings.LocalData), "بدون اتصال", "این رایانه");
                    break;
            }
        }
        catch (StoreException e)
        {
            _error.Text = e.Message;
        }
        finally { SetBusy(false); }
        if (_error.Text != "" && _settings.Mode != 2) { _password.Focus(); _password.SelectAll(); }
    }

    void SetBusy(bool busy) => _modes.Enabled = _fields.Enabled = _enter.Enabled = _sample.Enabled = _setup.Enabled = !busy;

    void Finish(IReportStore store, string source, string user)
    {
        (Store, Source, User, DialogResult) = (store, source, user, DialogResult.OK);
        _settings.Save();
    }
}
