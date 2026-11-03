using Microsoft.EntityFrameworkCore;
using System.Runtime.InteropServices;

namespace HisabPro.Infrastructure.Persistence;

public static class LocalDatabase
{
    public static string GetApplicationDataDirectory()
    {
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

    public static string GetDatabasePath() =>
        Path.Combine(GetApplicationDataDirectory(), "hisabpro.db");

    public static DbContextOptions<HisabProDbContext> CreateOptions()
    {
        var databasePath = GetDatabasePath();
        return new DbContextOptionsBuilder<HisabProDbContext>()
            .UseSqlite($"Data Source={databasePath};Foreign Keys=True")
            .Options;
    }
}
