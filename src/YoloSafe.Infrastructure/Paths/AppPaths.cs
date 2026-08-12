namespace YoloSafe.Infrastructure.Paths;

/// <summary>Resolves runtime storage from the deployed application directory, never the process working directory.</summary>
public sealed class AppPaths
{
    public AppPaths(string configuredDatabasePath)
    {
        if (string.IsNullOrWhiteSpace(configuredDatabasePath))
        {
            throw new ArgumentException("A database path is required.", nameof(configuredDatabasePath));
        }

        DatabasePath = Path.IsPathRooted(configuredDatabasePath)
            ? Path.GetFullPath(configuredDatabasePath)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredDatabasePath));
        DataDirectory = Path.GetDirectoryName(DatabasePath)
            ?? throw new InvalidOperationException("The database path must have a parent directory.");
    }

    public string DatabasePath { get; }

    public string DataDirectory { get; }
}
