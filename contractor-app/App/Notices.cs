using System.Runtime.InteropServices;
using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

/// <summary>Shows what the developer's manager app asks for: a block, a required update, announcements.</summary>
static class Notices
{
    public static readonly Reporter Reporter = new(new HttpClient(), ReportSettings.Url, ReportSettings.ApiKey, ReportSettings.App, ReportSettings.AppKey, typeof(Notices).Assembly.GetName().Version!.ToString(3), Settings.Folder);

    static bool _updateAsked;

    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(nint window);

    /// <summary>Looks twice a second. Clean: nothing unsaved would be hidden. Home: nobody is at work on this window yet.</summary>
    public static void Watch(Form window, Func<bool> clean, Func<bool> home)
    {
        if (!Reporter.Enabled) return;
        var timer = new System.Windows.Forms.Timer { Interval = 500, Enabled = true };
        window.Disposed += (_, _) => timer.Dispose();
        timer.Tick += (_, _) =>
        {
            // A window behind a dialog is disabled, also behind one of these.
            if (!window.Visible || !IsWindowEnabled(window.Handle) || !clean()) return;
            var state = Reporter.State;
            if (state.Blocked)
            {
                if (!PassBlock(window)) Application.Exit();
            }
            else if (!home()) return;
            else if (state.UpdateRequired && !_updateAsked)
            {
                _updateAsked = true;
                using var form = new RequiredUpdateForm(state.UpdateMessage);
                if (form.ShowDialog(window) != DialogResult.OK) Application.Exit();
            }
            else if (state.Announcements is [var news, ..])
            {
                using (var form = new NoticeForm(news.Title, news.Body)) form.ShowDialog(window);
                Reporter.Seen(news);
            }
        };
    }

    /// <summary>False when the program must close.</summary>
    public static bool PassBlock(IWin32Window? owner)
    {
        if (!Reporter.State.Blocked) return true;
        using var form = new BlockedForm();
        return form.ShowDialog(owner) == DialogResult.OK;
    }
}

/// <summary>Covers the screen until the block is lifted or the program is closed.</summary>
class BlockedForm : Form
{
    public BlockedForm()
    {
        (Text, AccessibleName) = ("سامانه پیمانکاران", "این دستگاه مسدود شده است");
        (BackColor, ForeColor, Font, Icon, RightToLeft) = (Page, Ink, Body, AppIcon, RightToLeft.Yes);
        (FormBorderStyle, WindowState) = (FormBorderStyle.None, FormWindowState.Maximized);
        var text = new Label { Text = $"این دستگاه توسط سازنده مسدود شده است.\n\nکد دستگاه: \u200e{Notices.Reporter.Device[..8]}", Font = Heading, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill };
        var close = new ActionButton("بستن برنامه") { DialogResult = DialogResult.Cancel, Size = new Size(S(160), S(36)) };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(120) };
        bottom.Controls.Add(close);
        bottom.Resize += (_, _) => close.Left = (bottom.Width - close.Width) / 2;
        Controls.Add(text);
        Controls.Add(bottom);
        CancelButton = close;
        var timer = new System.Windows.Forms.Timer { Interval = 500, Enabled = true };
        timer.Tick += (_, _) => { if (!Notices.Reporter.State.Blocked) DialogResult = DialogResult.OK; };
        Disposed += (_, _) => timer.Dispose();
    }
}

/// <summary>A heading, a text to read and a button to close it.</summary>
class NoticeForm : Form
{
    protected readonly ActionButton First;

    public NoticeForm(string title, string text, string button = "بستن")
    {
        Text = "سامانه پیمانکاران";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        Place(new Label { Text = title, Font = Heading, AutoEllipsis = true }, 28, 20, 444, 30);
        var body = new TextBox { Text = text.ReplaceLineEndings(), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, AccessibleName = title, TabStop = false };
        Place(new Field(body), 28, 60, 444, 160);
        First = new ActionButton(button, Look.Primary);
        Place(First, 322, 280, 150, 36);
        ClientSize = new Size(S(500), S(336));
        ActiveControl = First;
        if (GetType() == typeof(NoticeForm)) (First.DialogResult, CancelButton) = (DialogResult.OK, First);
    }

    protected void Place(Control c, int x, int y, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); Controls.Add(c); }
}

/// <summary>Asks for an update the developer requires. When it cannot be had, work goes on.</summary>
class RequiredUpdateForm : NoticeForm
{
    public RequiredUpdateForm(string? message) : base("به‌روزرسانی لازم است", message ?? "برای ادامه کار، نسخه تازه برنامه را نصب کنید. اطلاعات شما سر جایش می‌ماند.", "به‌روزرسانی")
    {
        ControlBox = false;
        var exit = new ActionButton("بستن برنامه") { DialogResult = DialogResult.Cancel };
        var later = new ActionButton("فعلاً ادامه می‌دهم") { DialogResult = DialogResult.OK, Visible = false };
        Place(new UpdateBar(false), 28, 232, 444, 36);
        Place(exit, 28, 280, 120, 36);
        Place(later, 160, 280, 150, 36);
        First.Click += async (_, _) =>
        {
            First.Enabled = false;
            await Updater.Check();
            if (IsDisposed || Updater.Restart()) return;
            First.Enabled = later.Visible = true;
        };
    }
}

class FeedbackForm : Form
{
    public FeedbackForm()
    {
        Text = "ارسال بازخورد";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (Icon, RightToLeft, StartPosition, FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar) = (AppIcon, RightToLeft.Yes, FormStartPosition.CenterParent, FormBorderStyle.FixedDialog, false, false, false);
        void Place(Control c, int x, int y, int width, int height) { c.SetBounds(S(x), S(y), S(width), S(height)); Controls.Add(c); }
        var text = new TextBox { Multiline = true, AcceptsReturn = true, MaxLength = 4000, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, AccessibleName = "متن بازخورد" };
        var contact = new TextBox { MaxLength = 200, BorderStyle = BorderStyle.None, AccessibleName = "راه تماس" };
        var (send, close, said) = (new ActionButton("ارسال", Look.Primary) { Enabled = false }, new ActionButton("بستن") { DialogResult = DialogResult.Cancel }, new Label { ForeColor = Mute });
        Place(new Label { Text = "نظر، مشکل یا پیشنهاد خود را بنویسید", ForeColor = Mute }, 28, 18, 444, 22);
        Place(new Field(text), 28, 42, 444, 160);
        Place(new Label { Text = "راه تماس، اگر پاسخ می‌خواهید (اختیاری)", ForeColor = Mute }, 28, 214, 444, 22);
        Place(new Field(contact), 28, 238, 444, 36);
        Place(said, 28, 284, 444, 24);
        Place(send, 322, 314, 150, 36);
        Place(close, 28, 314, 120, 36);
        ClientSize = new Size(S(500), S(370));
        CancelButton = close;
        text.TextChanged += (_, _) => send.Enabled = text.Text.Trim() != "";
        send.Click += async (_, _) =>
        {
            send.Enabled = text.Enabled = contact.Enabled = false;
            said.Text = "در حال ارسال…";
            var sent = await Notices.Reporter.SendFeedback(text.Text, contact.Text);
            if (!IsDisposed) said.Text = sent ? "ارسال شد. سپاس از شما." : "وقتی به اینترنت وصل شوید ارسال می‌شود.";
        };
    }
}
