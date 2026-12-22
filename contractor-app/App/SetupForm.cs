using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>For the administrator: brings data over from a backup of the old system, and makes logins.</summary>
class SetupForm : Form
{
    readonly OldSystem _old;
    readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = S(3), Style = ProgressBarStyle.Marquee, Visible = false };
    readonly Panel _body = new() { Dock = DockStyle.Fill };
    readonly ActionButton _run = new("اجرای انتقال", Look.Primary) { Enabled = false };
    bool _busy, _clean;

    public SetupForm(string connectionString)
    {
        _old = new OldSystem(connectionString);
        Text = "راه‌اندازی و انتقال داده";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox) = (RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false);
        ClientSize = new Size(S(720), S(636));
        Controls.Add(_body);
        Controls.Add(_progress);
        Import();
        NewUser();
        ActiveControl = _body;
    }

    // Positions are given from the right edge, the way the form is read.
    T Place<T>(T control, int right, int y, int width, int height) where T : Control
    {
        control.SetBounds(S(720 - right - width), S(y), S(width), S(height));
        _body.Controls.Add(control);
        return control;
    }

    void Import()
    {
        var path = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 260, AccessibleName = "فایل پشتیبان" };
        var browse = new ActionButton("انتخاب فایل");
        var preview = new ActionButton("پیش‌نمایش");
        var table = Place(new Panel { BackColor = Line, Padding = new Padding(1) }, 24, 126, 672, 270);
        var message = Place(new Label { ForeColor = Mute, AutoEllipsis = true }, 24, 404, 536, 66);

        Place(new Label { Text = "انتقال از سامانه قبلی", Font = Ui.Heading }, 24, 16, 672, 32);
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
                // The label is small and these need action, so they get their own window.
                if (result.Notes.Count > 0)
                    MessageBox.Show(this, string.Join("\n\n", result.Notes), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                return "انتقال انجام شد." + Conflicts(result);
            });
        };
    }

    void NewUser()
    {
        var id = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 20, AccessibleName = "نام کاربری" };
        var password = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 50, UseSystemPasswordChar = true, AccessibleName = "رمز عبور" };
        var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, AccessibleName = "نوع" };
        kind.Items.AddRange(["دفتر", "پیمانکار"]);
        kind.SelectedIndex = 1;
        var contractor = new TextBox { BorderStyle = BorderStyle.None, MaxLength = 50, AccessibleName = "نام پیمانکار" };
        kind.SelectedIndexChanged += (_, _) => contractor.Enabled = kind.SelectedIndex == 1;
        var save = new ActionButton("ذخیره کاربر", Look.Primary);

        Place(Ruled(new Panel(), DockStyle.Top), 0, 476, 720, 1);
        Place(new Label { Text = "کاربر جدید", Font = Ui.Heading }, 24, 488, 672, 32);
        foreach (var (caption, input, right, width) in new (string, Control, int, int)[] { ("نام کاربری", id, 24, 120), ("رمز عبور", password, 156, 144), ("نوع", kind, 312, 108), ("نام پیمانکار", contractor, 432, 124) })
        {
            Place(new Label { Text = caption, ForeColor = Mute }, right, 524, width, 22);
            Place(new Field(input), right, 548, width, 34);
        }
        Place(save, 568, 548, 128, 34);
        var message = Place(new Label { ForeColor = Mute, AutoEllipsis = true }, 24, 590, 672, 42);

        save.Click += async (_, _) => await Work(message, async () =>
        {
            await _old.SaveUser(id.Text, password.Text, kind.SelectedIndex == 0 ? null : contractor.Text);
            var saved = id.Text.Trim();
            id.Text = password.Text = "";
            return $"کاربر «{saved}» ذخیره شد.";
        });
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
        Close();
    }
}
