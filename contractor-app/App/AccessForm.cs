using System.Security.Cryptography;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>The access manager: people, teams with the parts of the app they get, and the log. Opens with the administrator's password only.</summary>
class AccessForm : Form
{
    readonly OldSystem _system;
    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    readonly Panel _body = new() { Dock = DockStyle.Fill }, _table = new() { BackColor = Line, Padding = new Padding(1) };
    readonly FlowLayoutPanel _buttons = new() { WrapContents = false };
    readonly TextBox _search = new() { BorderStyle = BorderStyle.None, MaxLength = 50, AccessibleName = "جستجو", PlaceholderText = "جستجو" };
    readonly Label _message = new() { ForeColor = Mute, AutoEllipsis = true };
    List<Person> _people = [];
    List<Team> _teams = [];
    List<LogLine> _log = [];
    int _tab;
    EntryGrid? _grid;
    /// <summary>What the rows of the grid are, in its order.</summary>
    List<Person> _shownPeople = [];

    AccessForm(OldSystem system)
    {
        _system = system;
        Text = "مدیریت دسترسی";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        ClientSize = new Size(S(960), S(620));
        var tabs = Ruled(new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(44) + 1, WrapContents = false, Padding = new Padding(S(12), 0, S(12), 0) }, DockStyle.Bottom);
        foreach (var (i, name) in new[] { "افراد", "تیم‌ها", "گزارش فعالیت" }.Index())
        {
            var tab = new TabButton(name) { Checked = i == 0 };
            tab.CheckedChanged += async (_, _) =>
            {
                if (!tab.Checked) return;
                (_tab, _search.Text) = (i, "");
                await Work(Reload);
            };
            tabs.Controls.Add(tab);
        }
        void Place(Control c, int x, int y, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); _body.Controls.Add(c); }
        Place(new Field(_search), 696, 60, 240, 36);
        Place(_buttons, 24, 60, 660, 40);
        Place(_table, 24, 108, 912, 448);
        Place(_message, 24, 566, 912, 44);
        _body.Controls.Add(tabs);
        Controls.Add(_body);
        Controls.Add(_progress);
        _search.TextChanged += (_, _) => Fill();
        Shown += async (_, _) => await Work(Reload);
        FormClosing += (_, e) => e.Cancel = !_body.Enabled;
    }

    /// <summary>Asks for the administrator's password, then opens the manager for the database the app works with.</summary>
    public static async Task Open(IWin32Window owner)
    {
        using var ask = new AdminForm();
        if (ask.ShowDialog(owner) != DialogResult.OK) return;
        await using var system = ask.System!;
        using var form = new AccessForm(system);
        form.ShowDialog(owner);
    }

    async Task<string> Reload()
    {
        if (_tab == 2) _log = await _system.GetLog();
        else (_teams, _people) = (await _system.GetTeams(), _tab == 0 ? await _system.GetUsers() : _people);
        Fill();
        return "";
    }

    void Fill()
    {
        bool Found(params string[] texts) => Shamsi.Key(string.Join(" ", texts)).Contains(Shamsi.Key(_search.Text.Trim()), StringComparison.OrdinalIgnoreCase);
        static string When(DateTime at) => Shamsi.Digits($"{Shamsi.Short(DateOnly.FromDateTime(at))} {at:HH:mm}");
        _grid?.Dispose();
        foreach (var old in _buttons.Controls.Cast<Control>().ToList()) old.Dispose();
        void Button(string text, Func<Task> click, Look look = Look.Plain)
        {
            var button = new ActionButton(text, look) { Margin = new Padding(0, 0, S(8), 0) };
            button.Click += async (_, _) => await click();
            _buttons.Controls.Add(button);
        }
        switch (_tab)
        {
            case 0:
                _shownPeople = _people.FindAll(p => Found(p.Id, p.Name, p.Contractor, p.Grant?.Team ?? ""));
                _grid = EntryGrid.For(_shownPeople,
                    new("نام کاربری", 14, p => p.Id), new("نام", 18, p => p.Name), new("نوع", 18, p => p.Office ? "دفتر" : $"پیمانکار {p.Contractor}"),
                    new("دسترسی", 24, p => p.Grant switch { null => "کامل", { Team: { } team } => $"تیم {team}", { Rights: var rights } => Summary(rights!) }),
                    new("وضعیت", 9, p => p.Active ? "باز" : "بسته", Tag: p => !p.Active), new("آخرین ورود", 17, p => p.LastSignIn is { } at ? When(at) : "-"));
                Button("افزودن فرد", () => Edit((Person?)null), Look.Primary);
                Button("ویرایش", () => Selected(_shownPeople) is { } person ? Edit(person) : Task.CompletedTask);
                Button("بستن یا باز کردن حساب", async () =>
                {
                    if (Selected(_shownPeople) is not { } person) return;
                    await Work(async () =>
                    {
                        await _system.SetActive(person.Id, !person.Active);
                        await Reload();
                        return $"حساب «{person.Id}» {(person.Active ? "بسته" : "باز")} شد.";
                    });
                });
                break;
            case 1:
                var teams = _teams.FindAll(t => Found(t.Name));
                _grid = EntryGrid.For(teams, new("تیم", 24, t => t.Name), new("دسترسی", 62, t => Summary(t.Rights)), new("اعضا", 10, t => Shamsi.Digits($"{t.Members}"), Number: true));
                Button("تیم تازه", () => Edit(new Team("", [], 0)), Look.Primary);
                Button("ویرایش", () => Selected(teams) is { } team ? Edit(team) : Task.CompletedTask);
                Button("حذف", async () =>
                {
                    if (Selected(teams) is not { } team || !Confirm(this, $"تیم «{team.Name}» حذف شود؟")) return;
                    await Work(async () =>
                    {
                        await _system.DeleteTeam(team.Name);
                        await Reload();
                        return $"تیم «{team.Name}» حذف شد.";
                    });
                });
                break;
            default:
                _grid = EntryGrid.For(_log.FindAll(l => Found(l.User, l.Event, l.Detail)),
                    new("زمان", 16, l => When(l.At)), new("کاربر", 14, l => l.User == Access.AdminLogin ? Access.Admin : l.User), new("رویداد", 10, l => l.Event), new("شرح", 60, l => Shamsi.Digits(l.Detail)));
                Button("بارگذاری دوباره", () => Work(Reload));
                break;
        }
        _table.Controls.Add(_grid);
    }

    T? Selected<T>(List<T> rows) where T : class => _grid?.CurrentRow is { } row && row.Index < rows.Count ? rows[row.Index] : null;

    static string Summary(Dictionary<string, int> rights) =>
        rights.All(r => r.Value == 0) ? "هیچ بخش" : string.Join("، ", Access.Parts.Where(p => Access.Level(rights, p) > 0).Select(p => Access.Level(rights, p) == 1 ? $"{p} (فقط دیدن)" : p));

    async Task Edit(Person? person)
    {
        using var form = new PersonForm(_system, person, _teams, _people);
        if (form.ShowDialog(this) == DialogResult.OK) await Work(async () => { await Reload(); return "ذخیره شد."; });
    }

    async Task Edit(Team team)
    {
        using var form = new TeamForm(_system, team, _teams);
        if (form.ShowDialog(this) == DialogResult.OK) await Work(async () => { await Reload(); return "ذخیره شد. اعضای تیم از همین حالا این دسترسی را دارند."; });
    }

    /// <summary>Runs one job with the form locked and shows its message.</summary>
    async Task Work(Func<Task<string>> job)
    {
        (_body.Enabled, _progress.Visible, _message.Text) = (false, true, "");
        try { (_message.ForeColor, _message.Text) = (Mute, await job()); }
        catch (StoreException e) { (_message.ForeColor, _message.Text) = (Bad, e.Message); }
        finally { (_body.Enabled, _progress.Visible) = (true, false); }
    }
}

/// <summary>The administrator's sign-in. An empty name is the Windows account, for an administrator of the SQL Server itself.</summary>
class AdminForm() : AskForm("ورود مدیر", "ورود", ("نام کاربری", Access.Admin, false), ("رمز عبور", "", true))
{
    public OldSystem? System { get; private set; }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // The name is there already, and a password typed into it would be readable.
        Boxes[1].Focus();
    }

    protected override async Task Accept()
    {
        var saved = Settings.Current;
        var system = new OldSystem(await SqlStore.Resolve(saved.Server, saved.Database, Boxes[0].Text.Trim(), Boxes[1].Text), Settings.AdminHash);
        // Refuses everybody else, and brings an older database up to date.
        await system.GetTeams();
        System = system;
    }
}

/// <summary>A window with fields, the table of rights and a save button.</summary>
abstract class RightsForm : Form
{
    readonly Panel _table = new() { BackColor = Line, Padding = new Padding(1) };
    readonly Label _message = new() { ForeColor = Bad };
    readonly ActionButton _save = new("ذخیره", Look.Primary);
    EntryGrid? _grid;
    protected Dictionary<string, int> Rights;

    protected RightsForm(string title, Dictionary<string, int> rights, int top)
    {
        (Text, Rights) = (title, new(rights));
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        var cancel = new ActionButton("انصراف") { DialogResult = DialogResult.Cancel };
        Place(_table, 24, top, 472, 318);
        Place(_message, 24, top + 324, 472, 46);
        Place(_save, 344, top + 374, 152, 36);
        Place(cancel, 24, top + 374, 152, 36);
        ClientSize = new Size(S(520), S(top + 430));
        CancelButton = cancel;
        _save.Click += async (_, _) =>
        {
            _grid?.EndEdit();
            (_save.Enabled, _message.Text) = (false, "");
            try
            {
                await Save();
                DialogResult = DialogResult.OK;
            }
            catch (StoreException e) { _message.Text = e.Message; }
            finally { _save.Enabled = true; }
        };
        FormClosing += (_, e) => e.Cancel = !_save.Enabled && DialogResult != DialogResult.OK;
    }

    protected void Place(Control c, int x, int y, int width, int height)
    {
        c.SetBounds(S(x), S(y), S(width), S(height));
        Controls.Add(c);
    }

    protected Field Row(string caption, Control input, int x, int y, int width)
    {
        input.AccessibleName = caption;
        Place(new Label { Text = caption, ForeColor = Mute }, x, y, width, 22);
        var field = new Field(input);
        Place(field, x, y + 24, width, 36);
        return field;
    }

    protected void ShowRights(Dictionary<string, int> rights, bool locked)
    {
        _grid?.Dispose();
        _table.Controls.Add(_grid = EntryGrid.For([.. Access.Parts],
            new Column<string>("بخش برنامه", 60, p => p),
            new Column<string>("دسترسی", 40, p => Access.Levels[Access.Level(rights, p)], (p, v) =>
            {
                if (Array.IndexOf(Access.Levels, v) is not (>= 0 and var level)) return false;
                rights[p] = level;
                return true;
            }, Access.Levels)));
        // The longest level on one line.
        _grid.Columns[1].MinimumWidth = S(150);
        _grid.ReadOnly = locked;
    }

    protected abstract Task Save();
}

class TeamForm : RightsForm
{
    readonly OldSystem _system;
    readonly TextBox _name;
    readonly List<Team> _taken;

    public TeamForm(OldSystem system, Team team, List<Team> teams) : base(team.Name == "" ? "تیم تازه" : $"تیم {team.Name}", team.Rights, 104)
    {
        // The name is what ties the people to the team, so it stays.
        (_system, _name) = (system, new TextBox { Text = team.Name, BorderStyle = BorderStyle.None, MaxLength = 50, ReadOnly = team.Name != "" });
        _taken = team.Name == "" ? teams : [];
        Row("نام تیم", _name, 24, 20, 472);
        ShowRights(Rights, false);
    }

    protected override Task Save() => _taken.Exists(t => t.Name.Equals(_name.Text.Trim(), StringComparison.OrdinalIgnoreCase))
        ? throw new StoreException("تیمی با این نام هست. آن را ویرایش کنید.") : _system.SaveTeam(_name.Text, Rights);
}

class PersonForm : RightsForm
{
    const string Everything = "دسترسی کامل", ByHand = "انتخاب دستی";

    readonly OldSystem _system;
    readonly List<Person> _taken;
    readonly TextBox _id = new() { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 20 }, _password = new() { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 128 },
        _contractor = new() { BorderStyle = BorderStyle.None, MaxLength = 50 };
    readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat }, _team = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };

    public PersonForm(OldSystem system, Person? person, List<Team> teams, List<Person> people) : base(person == null ? "فرد تازه" : $"ویرایش {person.Id}", person?.Grant?.Rights ?? [], 248)
    {
        (_system, _taken) = (system, person == null ? people : []);
        (_id.Text, _id.ReadOnly, _contractor.Text) = (person?.Id ?? "", person != null, person?.Contractor ?? "");
        _kind.Items.AddRange(["دفتر", "پیمانکار"]);
        _kind.SelectedIndexChanged += (_, _) => _contractor.Enabled = _kind.SelectedIndex == 1;
        _kind.SelectedIndex = person?.Office == false ? 1 : 0;
        _contractor.Enabled = _kind.SelectedIndex == 1;
        _team.Items.AddRange([Everything, ByHand, .. teams.Select(t => t.Name)]);

        var make = new ActionButton("ساخت رمز");
        make.Click += (_, _) => _password.Text = RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 12);
        Row("نام کاربری", _id, 344, 20, 152);
        Row(person == null ? "رمز عبور" : "رمز تازه (خالی: بدون تغییر)", _password, 112, 20, 220);
        Place(make, 24, 44, 82, 36);
        Row("نوع", _kind, 344, 92, 152);
        Row("نام پیمانکار، مثل فهرست پیمانکاران", _contractor, 24, 92, 308);
        Row("تیم یا دسترسی", _team, 24, 164, 472);
        _team.SelectedIndexChanged += (_, _) => ShowRights(_team.SelectedIndex switch
        {
            0 => Access.Parts.ToDictionary(p => p, _ => 2),
            1 => Rights,
            var i => teams[i - 2].Rights,
        }, _team.SelectedIndex != 1);
        _team.SelectedIndex = person?.Grant switch { null => 0, { Team: { } name } => 2 + teams.FindIndex(t => t.Name == name), _ => 1 };
    }

    protected override Task Save() => _taken.Exists(p => p.Id.Equals(_id.Text.Trim(), StringComparison.OrdinalIgnoreCase))
        ? throw new StoreException("این نام کاربری هست. همان فرد را ویرایش کنید.") : _system.SaveUser(_id.Text, _password.Text, _kind.SelectedIndex == 0 ? null : _contractor.Text,
        new(_team.SelectedIndex > 1 ? (string)_team.SelectedItem! : null, _team.SelectedIndex == 1 ? Rights : null));
}
