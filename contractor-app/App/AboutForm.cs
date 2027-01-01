using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>A page that answers keyboard shortcuts, wherever the focus is.</summary>
interface IShortcuts
{
    /// <summary>False when the key means nothing here.</summary>
    bool Shortcut(Keys keys);
}

/// <summary>The version, a check for a newer one, the keyboard shortcuts, and what the developer gets to know.</summary>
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
        Place(new Drawing((g, r) => DrawLogo(g, r)) { AccessibleName = "نشان برنامه" }, 652, 20, 80, 48);
        Place(new Label { Text = "سامانه پیمانکاران", Font = Heading }, 340, 18, 300, 28);
        Place(new Label { Text = Shamsi.Digits($"نسخه {typeof(AboutForm).Assembly.GetName().Version!.ToString(3)}"), ForeColor = Mute }, 340, 46, 300, 24);
        Place(check, 562, 84, 170, 36);
        Place(new UpdateBar(false), 28, 84, 522, 36);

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
        if (Notices.Reporter.Enabled)
        {
            if (Notices.Reporter.State.UpdateMessage is { } message) Place(new Label { Text = message, AutoEllipsis = true }, 28, 120, 704, 22);
            Place(new Label { Text = "این برنامه نام دستگاه، یک کد دستگاه، نسخه برنامه و زمان آخرین استفاده را برای سازنده می‌فرستد. اگر برنامه از کار بیفتد، یک گزارش فنی خطا هم ارسال می‌شود. اطلاعات خود شما ارسال نمی‌شود.", ForeColor = Mute }, 312, 470, 420, 72);
            var feedback = new ActionButton("ارسال بازخورد");
            Place(feedback, 156, 478, 140, 36);
            feedback.Click += (_, _) =>
            {
                using var form = new FeedbackForm();
                form.ShowDialog(this);
            };
            ClientSize = new Size(S(760), S(556));
        }
        ActiveControl = check;
        CancelButton = close;
        async void Check()
        {
            check.Enabled = false;
            await Updater.Check();
            if (!IsDisposed) check.Enabled = true;
        }
        check.Click += (_, _) => Check();
        // The one from the start of the program may still be at work.
        if (Updater.State.Running) Check();
    }
}
