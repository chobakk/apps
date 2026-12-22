using ContractorApp.Core;
using Velopack;
using Velopack.Sources;

namespace ContractorApp.App;

static class Updater
{
    /// <summary>Downloads a newer version if there is one. Velopack installs it the next time the app starts, so work is never interrupted.</summary>
    public static async Task Download()
    {
        List<IUpdateSource> sources = [new GithubSource(Updates.Repository, null, false)];
        if (Settings.Current.Service is { } service) sources.Add(new SimpleWebSource(new Uri(service, Updates.MirrorPath)));
        foreach (var source in sources)
        {
            try
            {
                var manager = new UpdateManager(source);
                if (!manager.IsInstalled) return; // the bare .exe, not put there by the installer
                // A blocked GitHub often hangs instead of failing.
                if (await manager.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(30)) is { } update) await manager.DownloadUpdatesAsync(update);
                return;
            }
            // Try the next source. Without any, the app works as it is and looks again at the next start; Velopack logs the reason.
            catch (Exception) { }
        }
    }
}
