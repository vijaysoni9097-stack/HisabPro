using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HisabPro.Infrastructure.CloudBackup;
using HisabPro.Infrastructure.Sync;
using Microsoft.Data.Sqlite;
using Xunit;
namespace HisabPro.Core.Tests;

public class DriveBackupTests
{
    [Fact]
    public void RetentionKeepsNewestRecoveryPointBeforeUploadAndTwoDistinctDaysAfterwards()
    {
        var files = new[] { F("new", "2026-12-08"), F("yesterday", "2026-12-07"), F("older", "2026-12-06") };
        Assert.Equal(["older"], DriveBackupPolicy.BeforeUpload(files[1..], "2026-12-08").Select(f => f.Id));
        Assert.Empty(DriveBackupPolicy.BeforeUpload([files[2]], "2026-12-08"));
        Assert.Equal(["older"], DriveBackupPolicy.AfterUpload(files).Select(f => f.Id));
        // After an outage, retain the latest available backup rather than deleting both.
        Assert.Equal(["older"], DriveBackupPolicy.BeforeUpload(files[1..], "2026-12-20").Select(f => f.Id));
    }
    [Fact]
    public void SameDayRetriesDoNotRemoveTheExistingTodayFileBeforeSuccess()
    {
        var newer = F("newer", "2026-12-08") with { CreatedUtc = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc) };
        var files = new[] { newer, F("earlier-today", "2026-12-08"), F("yesterday", "2026-12-07") };
        Assert.Empty(DriveBackupPolicy.BeforeUpload(files, "2026-12-08"));
        Assert.Equal(["earlier-today"], DriveBackupPolicy.AfterUpload(files).Select(f => f.Id));
    }
    [Fact]
    public void DailyScheduleUsesCalendarDateAndSevenDaysMeansSevenFullDaysSinceSuccess()
    {
        var start = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(DriveBackupPolicy.NeedsReminder(true, start, null, start.AddDays(7).AddSeconds(-1)));
        Assert.True(DriveBackupPolicy.NeedsReminder(true, start, null, start.AddDays(7)));
        Assert.False(DriveBackupPolicy.NeedsReminder(false, start, null, start.AddDays(10)));
        Assert.False(DriveBackupPolicy.NeedsReminder(true, start, start.AddDays(6), start.AddDays(8)));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Backup test", TimeSpan.FromHours(5.5), "Backup test", "Backup test");
        Assert.True(DriveBackupPolicy.IsDue(start.AddHours(6), start.AddHours(7), zone));
        Assert.False(DriveBackupPolicy.IsDue(start, start.AddHours(1), zone));
    }
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task UploadFailurePreservesNewestBackupAndSuccessIsChecksumVerified(bool failUpload, bool knownFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "hisabpro-drive-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var state = new DriveBackupState { Connected = true, FolderId = knownFolder ? "folder" : null, EnabledUtc = DateTime.UtcNow.AddDays(-8) };
            await File.WriteAllTextAsync(Path.Combine(root, "state.json"), JsonSerializer.Serialize(state));
            var credential = JsonSerializer.Serialize(new DriveCredential("synthetic-refresh-token", "test-client", "test-secret"));
            if (OperatingSystem.IsWindows()) await File.WriteAllBytesAsync(Path.Combine(root, "credential.protected"), DesktopSyncSecretStore.WindowsProtect(Encoding.UTF8.GetBytes(credential), true));
            else new MacSyncSecretStore(root).Write(credential);
            var handler = new DriveHandler(failUpload);
            var service = new GoogleDriveBackup(root, handler, async (folder, ct) => {
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, "snapshot.db");
                await using var db = new SqliteConnection($"Data Source={path};Pooling=False");
                await db.OpenAsync(ct); await using var command = db.CreateCommand(); command.CommandText = "CREATE TABLE business(id INTEGER); INSERT INTO business VALUES(1);"; await command.ExecuteNonQueryAsync(ct);
                return path;
            });
            if (failUpload) await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(true));
            else await service.RunAsync(true);
            Assert.Equal(["older"], handler.Deleted);
            Assert.DoesNotContain("yesterday", handler.Deleted);
            Assert.True(handler.Order.IndexOf("delete:older") < handler.Order.IndexOf("upload"));
            if (failUpload) { Assert.Null(service.Status().LastSuccessUtc); Assert.True(service.Status().NeedsReminder); }
            else { Assert.NotNull(service.Status().LastSuccessUtc); Assert.False(service.Status().NeedsReminder); }
            await service.DisconnectAsync();
            Assert.False(service.Status().Connected);
            Assert.Equal(["older"], handler.Deleted); // disconnect never deletes Drive files
            Assert.DoesNotContain("synthetic-refresh-token", await File.ReadAllTextAsync(Path.Combine(root, "state.json")));
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public async Task CompetingWindowsCannotRotateBackupsOrDisconnectTheAccount()
    {
        var root = Path.Combine(Path.GetTempPath(), "hisabpro-drive-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "state.json"), JsonSerializer.Serialize(new DriveBackupState { Connected = true }));
            var service = new GoogleDriveBackup(root, new DriveHandler(false));
            using (var otherWindow = new FileStream(Path.Combine(root, "worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                await service.RunAsync();
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(true));
                Assert.Contains("Another HisabPro window", error.Message);
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.DisconnectAsync());
                Assert.True(service.Status().Connected);
                Assert.Null(service.Status().LastAttemptUtc);
            }
            await service.DisconnectAsync();
            Assert.False(service.Status().Connected);
        }
        finally { Directory.Delete(root, true); }
    }
    private static DriveBackupFile F(string id, string date) => new(id, date, DateTime.Parse(date, null, System.Globalization.DateTimeStyles.AdjustToUniversal));
    private sealed class DriveHandler(bool failUpload) : HttpMessageHandler
    {
        public List<string> Deleted { get; } = [];
        public List<string> Order { get; } = [];
        private bool uploaded;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            if (url.Host == "oauth2.googleapis.com") return Json(new { access_token = "test-access" });
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            if (request.Method == HttpMethod.Delete) { var id = url.Segments.Last(); Deleted.Add(id); Order.Add("delete:" + id); return new(HttpStatusCode.NoContent); }
            if (request.Method == HttpMethod.Get)
            {
                Assert.Contains("'me' in owners", Uri.UnescapeDataString(url.Query));
                if (Uri.UnescapeDataString(url.Query).Contains("mimeType=")) return Json(new { files = new[] { new { id = "folder" } } });
                var files = new List<object> { File("yesterday", -1) };
                if (!Deleted.Contains("older")) files.Add(File("older", -2));
                if (uploaded) files.Add(File("today", 0));
                return Json(new { files });
            }
            if (request.Method == HttpMethod.Post)
            {
                Assert.Contains("uploadType=resumable", url.Query);
                var response = Json(new { }); response.Headers.Location = new Uri("https://www.googleapis.com/upload/drive/v3/files?upload_id=test"); return response;
            }
            Order.Add("upload");
            if (failUpload) return new(HttpStatusCode.ServiceUnavailable);
            var bytes = await request.Content!.ReadAsByteArrayAsync(ct); uploaded = true;
            return Json(new { id = "today", size = bytes.Length.ToString(), md5Checksum = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant() });
        }
        private static object File(string id, int days) => new { id, createdTime = DateTime.UtcNow.AddDays(days).ToString("O"), appProperties = new { backupDate = DateTime.Now.AddDays(days).ToString("yyyy-MM-dd") } };
        private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
