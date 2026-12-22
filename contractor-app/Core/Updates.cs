namespace ContractorApp.Core;

public static class Updates
{
    /// <summary>Public repository that holds only installers. The app and the web service both read it.</summary>
    public const string Repository = "https://github.com/chobakk/contractor-app-releases";
    /// <summary>Where the web service offers its copy, for places where GitHub is slow or blocked.</summary>
    public const string MirrorPath = "/updates/";
}
