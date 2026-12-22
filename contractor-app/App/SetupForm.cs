using ContractorApp.Core;
using Microsoft.Data.SqlClient;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>For the administrator: prepares the old system's database for use by both programs, or brings data over from a backup of it, and makes logins.</summary>
class SetupForm : Form
{
    readonly OldSystem _old;
    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    readonly Panel _body = new() { Dock = DockStyle.Fill };
    readonly Panel[] _pages = [new() { Dock = DockStyle.Fill }, new() { Dock = DockStyle.Fill, Visible = false }, new() { Dock = DockStyle.Fill, Visible = false }];
    Panel _page;
    readonly ActionButton _run = new("اجرای انتقال", Look.Primary) { Enabled = false };
    bool _busy, _clean;

    public SetupForm(string connectionString)
    {
        _old = new OldSystem(connectionString);
        Text = "راه‌اندازی و انتقال داده";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false);
        ClientSize = new Size(S(720), S(540));
        Controls.Add(_body);
        Controls.Add(_progress);
        _body.Controls.AddRange(_pages);
        var tabs = Ruled(new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(44) + 1, WrapContents = false, Padding = new Padding(S(12), 0, S(12), 0) }, DockStyle.Bottom);
        _body.Controls.Add(tabs);
        _page = _pages[0];
        InPlace(new SqlConnectionStringBuilder(connectionString));
        _page = _pages[1];
        Import();
        _page = _pages[2];
        var open = Users();
        foreach (var (i, name) in new[] { "پایگاه داده فعلی", "انتقال از پشتیبان", "کاربران" }.Index())
        {
            var tab = new TabButton(name) { Checked = i == 0 };
            tab.CheckedChanged += (_, _) =>
            {
                _pages[i].Visible = tab.Checked;
                if (i == 2 && tab.Checked) open();
            };
            tabs.Controls.Add(tab);
        }
        ActiveControl = _body;
    }

    // Positions are given from the right edge, the way the form is read.
    T Place<T>(T control, int right, int y, int width, int height) where T : Control
    {
        control.SetBounds(S(720 - right - width), S(y), S(width), S(height));
        _page.Controls.Add(control);
        return control;
    }

    void InPlace(SqlConnectionStringBuilder to)
    {
        var name = $"\u2068{to.InitialCatalog}\u2069";
        Place(new Label { Text = "کار روی پایگاه داده سامانه قبلی", Font = Heading }, 24, 16, 672, 32);
        Place(new Label
        {
            ForeColor = Mute,
            Text = $"پایگاه داده «{name}» روی سرور «\u2068{to.DataSource}\u2069» یک بار آماده می‌شود تا این برنامه و برنامه Access هم‌زمان با همان داده‌ها کار کنند.\n\n"
                + "جدول‌ها و داده‌های فعلی تغییر نمی‌کنند. فقط چند جدول کمکی اضافه می‌شود و هر کاربر سامانه قبلی با همان نام کاربری و رمز فعلی‌اش وارد این برنامه می‌شود. تغییر رمز در یک برنامه، رمز برنامه دیگر را عوض نمی‌کند.\n\n"
                + "پیش از شروع، از پایگاه داده پشتیبان بگیرید.",
        }, 24, 56, 672, 190);
        var prepare = Place(new ActionButton("آماده‌سازی", Look.Primary), 568, 260, 128, 36);
        var message = Place(new Label { ForeColor = Mute, AutoEllipsis = true }, 24, 260, 536, 90);
        prepare.Click += async (_, _) =>
        {
            if (!Confirm(this, $"پایگاه داده «{name}» آماده شود؟ آیا از آن پشتیبان گرفته‌اید؟")) return;
            await Work(message, async () =>
            {
                ShowNotes(await _old.UseInPlace());
                return "پایگاه داده آماده است. این پنجره را ببندید و وارد شوید.";
            });
        };
    }

    // The labels are small and these need action, so they get their own window.
    void ShowNotes(List<string> notes)
    {
        if (notes.Count > 0)
            MessageBox.Show(this, string.Join("\n\n", notes), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
    }

    void Import()
    {
        var path = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 260, AccessibleName = "فایل پشتیبان" };
        var browse = new ActionButton("انتخاب فایل");
        var preview = new ActionButton("پیش‌نمایش");
        var table = Place(new Panel { BackColor = Line, Padding = new Padding(1) }, 24, 126, 672, 270);
        var message = Place(new Label { ForeColor = Mute, AutoEllipsis = true }, 24, 404, 536, 66);

        Place(new Label { Text = "انتقال از سامانه قبلی", Font = Heading }, 24, 16, 672, 32);
        Place(new Label { Text = "مسیر فایل پشتیبان، روی رایانه‌ای که SQL Server دارد", ForeColor = Mute }, 24, 52, 672, 22);
        Place(new Field(path), 24, 76, 432, 34);
        Place(browse, 464, 76, 112, 34);
        Place(preview, 584, 76, 112, 34);
        Place(_run, 568, 408, 128, 34);

        void Show(List<TableCount> rows)
        {
            foreach (Control old in table.Controls) old.Dispose();
            table.Controls.Add(EntryGrid.For(rows,
                new("جدول", 40, t => t.Title),
                Number("افزوده", t => t.Added), Number("به‌روز شده", t => t.Updated), Number("حذف شده", t => t.Deleted), Number("تعارض", t => t.ConflictIds.Count)));
        }
        static Column<TableCount> Number(string header, Func<TableCount, int> get) => new(header, 15, t => Shamsi.Digits($"{get(t)}"), Number: true, Total: get);
        static string Conflicts(ImportResult r) => r.Tables.Any(t => t.ConflictIds.Count > 0) ? " در موارد تعارض، داده سامانه جدید می‌ماند." : "";

        Show([]);
        path.TextChanged += (_, _) => _run.Enabled = false;
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "SQL Server (*.bak)|*.bak|*.*|*.*" };
            if (dialog.ShowDialog(this) == DialogResult.OK) path.Text = dialog.FileName;
        };
        preview.Click += async (_, _) =>
        {
            _run.Enabled = false;
            Show([]);
            if (path.Text.Trim() == "") { Say(message, "فایل پشتیبان را انتخاب کنید.", true); return; }
            _run.Enabled = await Work(message, async () =>
            {
                var result = await _old.Preview(path.Text.Trim());
                Show(result.Tables);
                return Shamsi.Digits($"پشتیبان {Shamsi.Long(DateOnly.FromDateTime(result.BackupDate))}، ساعت {result.BackupDate:HH:mm}. ")
                    + (result.Creates ? "پایگاه داده جدید ساخته می‌شود." : "پایگاه داده جدید به‌روز می‌شود." + Conflicts(result));
            });
        };
        _run.Click += async (_, _) =>
        {
            _run.Enabled = false;
            await Work(message, async () =>
            {
                var result = await _old.Apply();
                Show(result.Tables);
                ShowNotes(result.Notes);
                return "انتقال انجام شد." + Conflicts(result);
            });
        };
    }

    /// <summary>Returns what reads the list, for when the tab opens.</summary>
    Func<Task> Users()
    {
        List<Person> people = [];
        EntryGrid? grid = null;
        var table = Place(new Panel { BackColor = Line, Padding = new Padding(1) }, 24, 56, 672, 224);
        var block = Place(new ActionButton("بستن یا باز کردن حساب"), 520, 290, 176, 36);
        var id = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 20, AccessibleName = "نام کاربری" };
        var password = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 128, UseSystemPasswordChar = true, AccessibleName = "رمز عبور" };
        var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, AccessibleName = "نوع" };
        kind.Items.AddRange(["دفتر", "پیمانکار"]);
        kind.SelectedIndex = 1;
        var contractor = new TextBox { BorderStyle = BorderStyle.None, MaxLength = 50, AccessibleName = "نام پیمانکار" };
        kind.SelectedIndexChanged += (_, _) => contractor.Enabled = kind.SelectedIndex == 1;
        var save = new ActionButton("ذخیره کاربر", Look.Primary);

        Place(new Label { Text = "کاربران سامانه", Font = Heading }, 24, 14, 672, 32);
        Place(Ruled(new Panel(), DockStyle.Top), 0, 340, 720, 1);
        Place(new Label { Text = "کاربر جدید یا رمز تازه", Font = Heading }, 24, 350, 672, 30);
        foreach (var (caption, input, right, width) in new (string, Control, int, int)[] { ("نام کاربری", id, 24, 112), ("رمز عبور", password, 148, 128), ("نوع", kind, 288, 132), ("نام پیمانکار", contractor, 432, 124) })
        {
            Place(new Label { Text = caption, ForeColor = Mute }, right, 382, width, 22);
            Place(new Field(input), right, 406, width, 36);
        }
        Place(save, 568, 406, 128, 36);
        var message = Place(new Label { ForeColor = Mute, AutoEllipsis = true }, 24, 448, 672, 42);

        async Task List()
        {
            people = await _old.GetUsers();
            grid?.Dispose();
            table.Controls.Add(grid = EntryGrid.For(people,
                new("نام کاربری", 25, p => p.Id), new("نام", 30, p => p.Name),
                new("نوع", 30, p => p.Office ? "دفتر" : $"پیمانکار {p.Contractor}"), new("وضعیت", 15, p => p.Active ? "باز" : "بسته", Tag: p => !p.Active)));
        }

        block.Click += async (_, _) =>
        {
            if (grid?.CurrentRow is not { } row) return;
            var person = people[row.Index];
            await Work(message, async () =>
            {
                await _old.SetActive(person.Id, !person.Active);
                await List();
                return $"حساب «{person.Id}» {(person.Active ? "بسته" : "باز")} شد.";
            });
        };
        save.Click += async (_, _) => await Work(message, async () =>
        {
            await _old.SaveUser(id.Text, password.Text, kind.SelectedIndex == 0 ? null : contractor.Text);
            var saved = id.Text.Trim();
            id.Text = password.Text = "";
            await List();
            return $"کاربر «{saved}» ذخیره شد.";
        });
        return () => Work(message, async () => { await List(); return ""; });
    }

    static void Say(Label label, string text, bool bad) => (label.ForeColor, label.Text) = (bad ? Bad : Mute, text);

    /// <summary>Runs one job with the form locked. Returns whether it succeeded.</summary>
    async Task<bool> Work(Label message, Func<Task<string>> job)
    {
        (_busy, _body.Enabled, _progress.Visible) = (true, false, true);
        Say(message, "لطفاً صبر کنید…", false);
        try
        {
            Say(message, await job(), false);
            return true;
        }
        catch (StoreException e)
        {
            Say(message, e.Message, true);
            return false;
        }
        finally { (_busy, _body.Enabled, _progress.Visible) = (false, true, false); }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_clean) return;
        e.Cancel = true;
        if (_busy) return;
        // A previewed copy of the old database must not stay on the server.
        (_busy, _body.Enabled, _progress.Visible) = (true, false, true);
        await _old.DisposeAsync();
        _clean = true;
        // When the clean-up ends at once this still runs inside the first close, where a second one is ignored.
        BeginInvoke(Close);
    }
}
