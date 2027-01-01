using ContractorApp.Core;
using Velopack;
using Velopack.Sources;

namespace ContractorApp.App;

/// <summary>What the updater is doing. Short is for the narrow places and empty when there is nothing worth showing there; Percent is null while the length is unknown.</summary>
record UpdateState(string Text, string Short = "", bool Running = false, int? Percent = null);

static class Updater
{
    static Task _running = Task.CompletedTask;

    /// <summary>Set from a background thread; <see cref="UpdateBar"/> looks at it from the windows.</summary>
    public static volatile UpdateState State = new("");

    /// <summary>Joins a check that is still running, since two at once would block each other. The result is in State.</summary>
    public static Task Check() => _running.IsCompleted ? _running = Task.Run(Download) : _running;

    static UpdateManager Manager() => new(new GithubSource(Updates.Repository, null, false));

    /// <summary>Installs the downloaded version now and ends the program. False when there is none.</summary>
    public static bool Restart()
    {
        try
        {
            var manager = Manager();
            if (!manager.IsInstalled || manager.UpdatePendingRestart is not { } update) return false;
            manager.ApplyUpdatesAndRestart(update);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Downloads a newer version if there is one. Velopack installs it the next time the app starts, so work is never interrupted.</summary>
    static async Task Download()
    {
        var version = "";
        void Show(string text, int? percent = null) => State = new(text, text, true, percent);
        try
        {
            var manager = Manager();
            if (!manager.IsInstalled)
            {
                State = new("این نسخه با فایل نصب روی رایانه نیامده است و خودش به‌روز نمی‌شود."); // the bare .exe
                return;
            }
            Show("در حال بررسی به‌روزرسانی…");
            // A blocked GitHub often hangs instead of failing.
            if (await manager.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(30)) is not { } update)
            {
                State = new("برنامه به‌روز است.");
                return;
            }
            version = Shamsi.Digits($"{update.TargetFullRelease.Version}");
            // A download can hang too, and the bar would stand still for Velopack's own limit of half an hour.
            using var stalled = new CancellationTokenSource();
            void Progress(int percent)
            {
                stalled.CancelAfter(TimeSpan.FromMinutes(3));
                Show($"دریافت نسخه {version}: {Shamsi.Digits($"{percent}")}٪", percent);
            }
            Progress(0);
            await manager.DownloadUpdatesAsync(update, Progress, stalled.Token);
            State = new($"نسخه {version} دریافت شد و با اجرای بعدی برنامه نصب می‌شود.", $"نسخه {version} آماده نصب است");
        }
        // The app works as it is and looks again at the next start; Velopack logs the reason.
        catch (Exception)
        {
            State = new((version == "" ? "ارتباط با گیت‌هاب برقرار نشد." : $"دریافت نسخه {version} ناتمام ماند.") + " اینترنت را بررسی و دوباره تلاش کنید.");
        }
    }
}

/// <summary>What the updater is doing, as a line of text over a bar that runs from right to left. Brief leaves out what nobody asked for: no news and failures.</summary>
class UpdateBar : Control
{
    readonly System.Windows.Forms.Timer _timer = new() { Enabled = true };
    readonly bool _brief;
    UpdateState _state = Updater.State;

    public UpdateBar(bool brief)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        (_brief, AccessibleRole) = (brief, AccessibleRole.ProgressBar);
        _timer.Tick += (_, _) => Follow();
        Follow();
    }

    void Follow()
    {
        var state = Updater.State;
        if (state != _state || state is { Running: true, Percent: null }) Invalidate();
        _state = state;
        // The screen reader's name.
        Text = _brief ? state.Short : state.Text;
        _timer.Interval = state.Running ? 30 : 500;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var (g, dark) = (e.Graphics, BackColor == Ui.Nav);
        g.Clear(BackColor);
        Ui.Text(g, Text, _brief ? Ui.Small : Ui.Body, new Rectangle(0, 0, Width, Height - Ui.S(6)), dark ? Ui.NavMute : Ui.Mute, TextFormatFlags.Right);
        if (!_state.Running) return;
        var bar = new Rectangle(0, Height - Ui.S(6), Width, Ui.S(6));
        var empty = dark ? Ui.NavHigh : Ui.Line;
        Ui.Box(g, bar, empty, empty, 6);
        // By the clock, so a side bar that is built again goes on where the old one was.
        var (right, width) = _state.Percent is { } percent ? (Width, Width * percent / 100) : (Width + Width / 3 - (int)(Environment.TickCount64 % 1600 * (Width + Width / 3) / 1600), Width / 3);
        var fill = Rectangle.Intersect(bar, new Rectangle(right - width, bar.Y, width, bar.Height));
        if (fill.Width > Ui.S(6)) Ui.Box(g, fill, Ui.Accent, Ui.Accent, 6);
    }
}
