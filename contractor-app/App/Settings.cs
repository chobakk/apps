using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContractorApp.App;

/// <summary>What the login form remembers on this computer. Never a password.</summary>
class Settings
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContractorApp");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");

    /// <summary>Reports of a computer that works without a connection.</summary>
    public static readonly string LocalData = Path.Combine(Folder, "reports.json");
    public static readonly Settings Current = Load();
    /// <summary>The first password of the administrator, hashed; put in by release.sh and never in the source. Null in a build without it.</summary>
    public static readonly string? AdminHash = typeof(Settings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "AdminHash")?.Value;

    public bool Dark { get; set; }
    public int Mode { get; set; }
    public string Address { get; set; } = "https://";
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public string User { get; set; } = "";
    public string Contractor { get; set; } = "";
    public string Project { get; set; } = "";
    public string Employer { get; set; } = "";
    public string Company { get; set; } = "";
    /// <summary>Column widths the user has dragged, by the headers of the table.</summary>
    public Dictionary<string, float[]> Widths { get; set; } = [];

    /// <summary>The main window as it was closed.</summary>
    public string Page { get; set; } = "";
    public bool Maximized { get; set; }
    /// <summary>Left, top, width and height; empty before the first close.</summary>
    public int[] Window { get; set; } = [];

    /// <summary>The web service address, if it is safe to use. Passwords travel in the login call, so plain HTTP is accepted only for this computer.</summary>
    [JsonIgnore]
    public Uri? Service => Uri.TryCreate(Address, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri is { Scheme: "http", IsLoopback: true }) ? uri : null;

    static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        // Only costs some typing next time.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
