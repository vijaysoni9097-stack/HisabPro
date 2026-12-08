namespace HisabPro.Infrastructure.CloudBackup;

public sealed record DriveBackupFile(string Id, string Date, DateTime CreatedUtc);

public static class DriveBackupPolicy
{
    public static bool IsDue(DateTime? lastSuccessUtc, DateTime utcNow, TimeZoneInfo zone) =>
        lastSuccessUtc is null || TimeZoneInfo.ConvertTimeFromUtc(lastSuccessUtc.Value, zone).Date <
        TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone).Date;

    public static bool NeedsReminder(bool connected, DateTime enabledUtc, DateTime? lastSuccessUtc, DateTime utcNow) =>
        connected && utcNow - (lastSuccessUtc ?? enabledUtc) >= TimeSpan.FromDays(7);

    // Delete the day-before-yesterday copy before uploading, but preserve the
    // newest existing recovery point if the new upload fails or days were missed.
    public static IReadOnlyList<DriveBackupFile> BeforeUpload(IEnumerable<DriveBackupFile> files, string today)
    {
        var valid = files.Where(f => DateOnly.TryParseExact(f.Date, "yyyy-MM-dd", out _) && string.CompareOrdinal(f.Date, today) < 0)
            .OrderByDescending(f => f.Date, StringComparer.Ordinal).ThenByDescending(f => f.CreatedUtc).ToArray();
        return valid.Skip(1).ToArray();
    }

    public static IReadOnlyList<DriveBackupFile> AfterUpload(IEnumerable<DriveBackupFile> files)
    {
        var ordered = files.Where(f => DateOnly.TryParseExact(f.Date, "yyyy-MM-dd", out _))
            .OrderByDescending(f => f.Date, StringComparer.Ordinal).ThenByDescending(f => f.CreatedUtc).ToArray();
        var days = ordered.Select(f => f.Date).Distinct().Take(2).ToHashSet();
        var retained = new HashSet<string>();
        return ordered.Where(f => !days.Contains(f.Date) || !retained.Add(f.Date)).ToArray();
    }
}
