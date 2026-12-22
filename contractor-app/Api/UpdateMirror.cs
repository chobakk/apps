using System.Text.Json;
using System.Security.Cryptography;
using ContractorApp.Core;

namespace ContractorApp.Api;

/// <summary>Keeps a copy of the newest app version, for contractors who cannot reach GitHub.</summary>
public class UpdateMirror(HttpClient http, string folder, ILogger<UpdateMirror> log) : BackgroundService
{
    record Asset(string PackageId, string Version, string Type, string FileName, string SHA1, string SHA256, long Size);
    record Feed(List<Asset> Assets);

    const string FeedName = "releases.win.json";

    /// <summary>The full path of an offered file, or null. The name comes from the network, so it must not lead out of the folder.</summary>
    public string? Find(string name)
    {
        if (!IsPlain(name) || !(name == FeedName || name.EndsWith(".nupkg"))) return null;
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : null;
    }

    static bool IsPlain(string name) => name.IndexOfAny(['/', '\\', ':']) < 0;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await Refresh(stop); }
            // The copy already here stays in use.
            catch (Exception e) when (!stop.IsCancellationRequested) { log.LogWarning(e, "Could not copy the newest app version from GitHub"); }
        }
        while (await timer.WaitForNextTickAsync(stop));
    }

    public async Task Refresh(CancellationToken stop)
    {
        const string source = Updates.Repository + "/releases/latest/download/";
        var all = (await http.GetFromJsonAsync<Feed>(source + FeedName, stop))!.Assets;
        // The feed can also list older versions; only the newest one is copied.
        var newest = all.MaxBy(a => Version.Parse(a.Version))!.Version;
        var assets = all.Where(a => a.Version == newest).ToList();

        Directory.CreateDirectory(folder);
        foreach (var asset in assets)
        {
            if (!IsPlain(asset.FileName)) throw new InvalidDataException($"Bad file name {asset.FileName}");
            var path = Path.Combine(folder, asset.FileName);
            if (File.Exists(path)) continue;
            var part = path + ".part";
            await using (var file = File.Create(part))
            {
                await using var body = await http.GetStreamAsync(source + asset.FileName, stop);
                await body.CopyToAsync(file, stop);
                file.Position = 0;
                if (!Convert.ToHexString(await SHA256.HashDataAsync(file, stop)).Equals(asset.SHA256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{asset.FileName} arrived damaged");
            }
            File.Move(part, path);
        }

        // Written last, so the feed never names a file that is not here yet.
        var feed = Path.Combine(folder, FeedName);
        await File.WriteAllTextAsync(feed + ".part", JsonSerializer.Serialize(new Feed(assets)), stop);
        File.Move(feed + ".part", feed, overwrite: true);

        foreach (var old in Directory.GetFiles(folder, "*.nupkg").Where(f => assets.All(a => a.FileName != Path.GetFileName(f))))
        {
            try { File.Delete(old); }
            catch (IOException) { } // someone is downloading it; the next round removes it
        }
    }
}
