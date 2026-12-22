using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>A page that answers keyboard shortcuts, wherever the focus is.</summary>
interface IShortcuts
{
    /// <summary>False when the key means nothing here.</summary>
    bool Shortcut(Keys keys);
}

/// <summary>The version, a check for a newer one, and the keyboard shortcuts.</summary>
class AboutForm : Form
{
    static readonly (string Keys, string Text)[] Shortcuts =
    [
        ("Ctrl + S", "ذخیره"), ("Ctrl + Z", "برگرداندن آخرین تغییر"), ("Ctrl + Y", "انجام دوباره"), ("Ctrl + F", "جستجو در فهرست"), ("Ctrl + N", "افزودن ردیف"), ("Ctrl + P", "چاپ"),
        ("Ctrl + C", "کپی، برای اکسل هم"), ("Ctrl + V", "چسباندن از اکسل"), ("Delete", "پاک کردن خانه‌ها"), ("F5", "بارگذاری دوباره"), ("F1", "همین پنجره"),
    ];

    public AboutForm()
    {
        Text = "درباره برنامه";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        void Place(Control c, int x, int y, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); Controls.Add(c); }

        var (check, close) = (new ActionButton("بررسی به‌روزرسانی", Look.Primary), new ActionButton("بستن") { DialogResult = DialogResult.Cancel });
        var state = new Label { ForeColor = Mute, Text = "نسخه‌های تازه از گیت‌هاب می‌آیند." };
        Place(new Drawing((g, r) => DrawLogo(g, r)) { AccessibleName = "نشان برنامه" }, 684, 20, 48, 48);
        Place(new Label { Text = "سامانه پیمانکاران", Font = Heading }, 372, 18, 300, 28);
        Place(new Label { Text = Shamsi.Digits($"نسخه {typeof(AboutForm).Assembly.GetName().Version!.ToString(3)}"), ForeColor = Mute }, 372, 46, 300, 24);
        Place(check, 562, 84, 170, 36);
        Place(state, 28, 90, 522, 44);

        Place(new Label { Text = "تغییرات هر نسخه", Font = Bold }, 312, 142, 420, 26);
        using var reader = new StreamReader(typeof(AboutForm).Assembly.GetManifestResourceStream(typeof(AboutForm), "changelog.txt")!);
        var changes = new TextBox { Text = Shamsi.Digits(reader.ReadToEnd().ReplaceLineEndings()), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, AccessibleName = "تغییرات هر نسخه", TabStop = false };
        Place(new Field(changes), 312, 170, 420, 292);

        Place(new Label { Text = "کلیدهای میانبر", Font = Bold }, 28, 142, 256, 26);
        foreach (var (i, (keys, text)) in Shortcuts.Index())
        {
            Place(new Label { Text = text }, 104, 172 + i * 26, 180, 26);
            Place(new Label { Text = keys, ForeColor = Mute, RightToLeft = RightToLeft.No }, 28, 172 + i * 26, 76, 26);
        }
        Place(close, 28, 478, 120, 36);
        ClientSize = new Size(S(760), S(534));
        ActiveControl = check;
        CancelButton = close;
        check.Click += async (_, _) =>
        {
            (check.Enabled, state.Text) = (false, "در حال بررسی...");
            var result = await Updater.Check();
            if (!IsDisposed) (check.Enabled, state.Text) = (true, result);
        };
    }
}
