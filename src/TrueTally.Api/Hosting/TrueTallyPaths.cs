namespace TrueTally.Api.Hosting;

/// <summary>
/// Resolves data, keys, documents, and backup directories without ever falling back to real service folders (D-030).
/// </summary>
public static class TrueTallyPaths
{
    public static string ResolveDataDirectory(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration["TrueTally:DataDirectory"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return Path.Combine(AppContext.BaseDirectory, "dev-data");
    }

    public static string ResolveKeysDirectory(IConfiguration configuration) =>
        Path.Combine(ResolveDataDirectory(configuration), "keys");

    public static string ResolveDocumentsDirectory(IConfiguration configuration) =>
        Path.Combine(ResolveDataDirectory(configuration), "documents");

    public static string ResolveBackupsDirectory(IConfiguration configuration) =>
        Path.Combine(ResolveDataDirectory(configuration), "backups");
}
