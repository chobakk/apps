using System.Text.Json;

namespace ContractorApp.App;

/// <summary>What the login form remembers on this computer. Never a password.</summary>
class Settings
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContractorApp");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");

    /// <summary>Reports of a computer that works without a connection.</summary>
    public static readonly string LocalData = Path.Combine(Folder, "reports.json");
    public static readonly Settings Current = Load();

    public int Mode { get; set; }
    public string Address { get; set; } = "https://";
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public string User { get; set; } = "";
    public string Contractor { get; set; } = "";
    public string Project { get; set; } = "";
    public string Employer { get; set; } = "";
    public string Company { get; set; } = "";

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
