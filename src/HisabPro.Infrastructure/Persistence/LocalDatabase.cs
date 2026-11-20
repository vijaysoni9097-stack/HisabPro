using Microsoft.EntityFrameworkCore;
using System.Runtime.InteropServices;

namespace HisabPro.Infrastructure.Persistence;

public static class LocalDatabase
{
    // Platform adapters configure this before any license, settings or database access.
    public static string? ApplicationDataDirectoryOverride { get; set; }
    public static Func<DbContextOptions<HisabProDbContext>>? SharedOptionsFactory { get; set; }
    public static bool IsPairedClient => SharedOptionsFactory is not null;
    public static string GetApplicationDataDirectory()
    {
        if (ApplicationDataDirectoryOverride is { } configured)
        {
            Directory.CreateDirectory(configured);
            return configured;
        }
        var applicationDataPath = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library",
                "Application Support")
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var applicationDirectory = Path.Combine(applicationDataPath, "HisabPro");
        Directory.CreateDirectory(applicationDirectory);
        return applicationDirectory;
    }

    public static string GetDatabasePath()
    {
        if (IsPairedClient) throw new InvalidOperationException("Back up or restore shared business data on the host device. This device does not keep a separate business database.");
        return Path.Combine(GetApplicationDataDirectory(), "hisabpro.db");
    }

    public static DbContextOptions<HisabProDbContext> CreateOptions()
    {
        if (SharedOptionsFactory is not null) return SharedOptionsFactory();
        var databasePath = GetDatabasePath();
        return new DbContextOptionsBuilder<HisabProDbContext>()
            .UseSqlite($"Data Source={databasePath};Foreign Keys=True")
            .Options;
    }
}
