using ContractorApp.Core;
using Velopack;
using Velopack.Sources;

namespace ContractorApp.App;

static class Updater
{
    static Task<string>? _running;

    /// <summary>Joins a check that is still running, since two at once would block each other. Gives a line for the user.</summary>
    public static Task<string> Check() => _running is { IsCompleted: false } ? _running : _running = Task.Run(Download);

    /// <summary>Downloads a newer version if there is one. Velopack installs it the next time the app starts, so work is never interrupted.</summary>
    static async Task<string> Download()
    {
        List<IUpdateSource> sources = [new GithubSource(Updates.Repository, null, false)];
        if (Settings.Current.Service is { } service) sources.Add(new SimpleWebSource(new Uri(service, Updates.MirrorPath)));
        foreach (var source in sources)
        {
            try
            {
                var manager = new UpdateManager(source);
                if (!manager.IsInstalled) return "این نسخه با فایل نصب روی رایانه نیامده است و خودش به‌روز نمی‌شود."; // the bare .exe
                // A blocked GitHub often hangs instead of failing.
                if (await manager.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(30)) is not { } update) return "برنامه به‌روز است.";
                await manager.DownloadUpdatesAsync(update);
                return Core.Shamsi.Digits($"نسخه {update.TargetFullRelease.Version} دریافت شد و با اجرای بعدی برنامه نصب می‌شود.");
            }
            // Try the next source. Without any, the app works as it is and looks again at the next start; Velopack logs the reason.
            catch (Exception) { }
        }
        return "بررسی انجام نشد. اتصال اینترنت را بررسی کنید و دوباره تلاش کنید.";
    }
}
