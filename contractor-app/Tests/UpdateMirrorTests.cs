using System.Net;
using System.Security.Cryptography;
using System.Text;
using ContractorApp.Api;
using ContractorApp.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;

public sealed class UpdateMirrorTests : IDisposable
{
    const string Source = Updates.Repository + "/releases/latest/download/";
    readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    readonly Dictionary<string, string> _github = [];

    public void Dispose() => Directory.Delete(_folder, true);

    class Fake(Dictionary<string, string> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop) =>
            Task.FromResult(files.TryGetValue(request.RequestUri!.ToString(), out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    UpdateMirror Mirror() => new(new HttpClient(new Fake(_github)), _folder, NullLogger<UpdateMirror>.Instance);

    static string Entry(string version, string name, string body) =>
        $$"""{"PackageId":"A","Version":"{{version}}","Type":"Full","FileName":"{{name.Replace("\\", "\\\\")}}","SHA1":"","SHA256":"{{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))}}","Size":1}""";

    void Publish(string version, string name, string body, string? listedBody = null)
    {
        _github[Source + "releases.win.json"] = $$"""{"Assets":[{{Entry("1.0.0", "gone.nupkg", "old")}},{{Entry(version, name, listedBody ?? body)}}]}""";
        _github[Source + name] = body;
    }

    string[] Files() => [.. Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)!).Order()];

    [Fact]
    public async Task Keeps_only_the_newest_version()
    {
        Publish("1.9.0", "a-1.9.0.nupkg", "nine");
        await Mirror().Refresh(default);
        Publish("1.10.0", "a-1.10.0.nupkg", "ten");
        await Mirror().Refresh(default);

        Assert.Equal(["a-1.10.0.nupkg", "releases.win.json"], Files());
        Assert.Equal("ten", File.ReadAllText(Path.Combine(_folder, "a-1.10.0.nupkg")));
        Assert.DoesNotContain("gone", File.ReadAllText(Path.Combine(_folder, "releases.win.json")));
    }

    [Theory]
    [InlineData("a-2.0.0.nupkg")]
    [InlineData("..\\a.nupkg")]
    public async Task A_damaged_or_misnamed_file_leaves_the_old_copy_in_use(string name)
    {
        Publish("1.0.1", "a-1.0.1.nupkg", "good");
        await Mirror().Refresh(default);
        Publish("2.0.0", name, "damaged", listedBody: "expected");
        await Assert.ThrowsAsync<InvalidDataException>(() => Mirror().Refresh(default));

        Assert.Contains("a-1.0.1.nupkg", File.ReadAllText(Path.Combine(_folder, "releases.win.json")));
        Assert.NotNull(Mirror().Find("a-1.0.1.nupkg"));
    }

    [Fact]
    public async Task Serves_only_update_files_and_without_login()
    {
        File.WriteAllText(Path.Combine(_folder, "releases.win.json"), "{}");
        File.WriteAllText(Path.Combine(_folder, "secret.txt"), "no");
        File.WriteAllText(Path.Combine(_folder, "a.nupkg.part"), "no");
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Updates:Folder", _folder));
        using var http = app.CreateClient();

        Assert.Equal("{}", await http.GetStringAsync("/updates/releases.win.json?arch=x64"));
        foreach (var name in new[] { "secret.txt", "a.nupkg.part", "none.nupkg", "..%5Ca.nupkg", "..%2Fa.nupkg" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/updates/" + name)).StatusCode);
    }
}
