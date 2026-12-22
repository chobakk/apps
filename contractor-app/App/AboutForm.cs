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
        ("Ctrl + C", "کپی خانه‌ها، برای اکسل هم"), ("Ctrl + V", "چسباندن از اکسل"), ("Delete", "پاک کردن خانه‌ها"), ("F5", "بارگذاری دوباره"), ("F1", "همین پنجره"),
    ];

    public AboutForm()
    {
        Text = "راهنما و نسخه";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        void Place(Control c, int x, int y, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); Controls.Add(c); }

        Place(new Label { Text = "سامانه پیمانکاران", Font = Heading }, 28, 18, 344, 28);
        Place(new Label { Text = Shamsi.Digits($"نسخه {typeof(AboutForm).Assembly.GetName().Version!.ToString(3)}"), ForeColor = Mute }, 28, 46, 344, 24);
        var y = 82;
        foreach (var (keys, text) in Shortcuts)
        {
            Place(new Label { Text = text }, 128, y, 244, 26);
            Place(new Label { Text = keys, ForeColor = Mute, RightToLeft = RightToLeft.No }, 28, y, 100, 26);
            y += 26;
        }
        var state = new Label { ForeColor = Mute };
        Place(state, 28, y + 8, 344, 48);
        var (check, close) = (new ActionButton("بررسی به‌روزرسانی", Look.Primary), new ActionButton("بستن") { DialogResult = DialogResult.Cancel });
        Place(check, 206, y + 60, 166, 36);
        Place(close, 28, y + 60, 166, 36);
        ClientSize = new Size(S(400), S(y + 116));
        CancelButton = close;
        check.Click += async (_, _) =>
        {
            (check.Enabled, state.Text) = (false, "در حال بررسی...");
            var result = await Updater.Check();
            if (!IsDisposed) (check.Enabled, state.Text) = (true, result);
        };
    }
}
