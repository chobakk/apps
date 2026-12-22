using System.Reflection;
using System.Text.Json;

namespace ContractorApp.App;

/// <summary>What the login form remembers on this computer. Never a password.</summary>
class Settings
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContractorApp");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");

    /// <summary>Where the data of a computer without a connection goes, unless the user picks another place.</summary>
    public static readonly string LocalData = Path.Combine(Folder, "reports.json");
    public static readonly Settings Current = Load();
    /// <summary>The first password of the administrator, hashed; put in by release.sh and never in the source. Null in a build without it.</summary>
    public static readonly string? AdminHash = typeof(Settings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "AdminHash")?.Value;

    public bool Dark { get; set; }
    /// <summary>1 is the office network, 2 is without a connection. 0 was the internet, up to version 1.1.</summary>
    public int Mode { get; set; } = 1;
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public string User { get; set; } = "";
    /// <summary>The data file last used without a connection; empty before the first time.</summary>
    public string DataFile { get; set; } = "";
    /// <summary>A contractor's computer: only the offline way in. Set by a login file of the office, taken back with the administrator's password.</summary>
    public bool Locked { get; set; }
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
