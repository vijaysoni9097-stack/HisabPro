using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;

namespace HisabPro.Infrastructure.CloudBackup;

public sealed class DriveBackupState
{
    public string BackupSetId { get; set; } = Guid.NewGuid().ToString("N");
    public bool Connected { get; set; }
    public DateTime EnabledUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime? LastAttemptUtc { get; set; }
    public string Message { get; set; } = "Connect your Google Drive to enable daily backups.";
    public string? FolderId { get; set; }
    public bool NeedsReminder => DriveBackupPolicy.NeedsReminder(Connected, EnabledUtc, LastSuccessUtc, DateTime.UtcNow);
}
internal sealed record DriveCredential(string RefreshToken, string ClientId, string ClientSecret);

// Drive access is restricted to files created by this application. Tokens and
// installation keys live outside the business database and every exported copy.
public sealed class GoogleDriveBackup
{
    public static GoogleDriveBackup Current { get; } = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string directory;
    private readonly HttpClient http;
    private readonly Func<string, CancellationToken, Task<string>> snapshot;
    private string StatePath => Path.Combine(directory, "state.json");
    private string TokenPath => Path.Combine(directory, "credential.protected");
    private const string Api = "https://www.googleapis.com/drive/v3/files";
    public GoogleDriveBackup(string? directory = null, HttpMessageHandler? handler = null, Func<string, CancellationToken, Task<string>>? createSnapshot = null)
    {
        this.directory = directory ?? Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "google-drive-backup");
        snapshot = createSnapshot ?? ((folder, ct) => BackupAndCsvMigration.CreateBackupAsync(folder, 1, ct));
        http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };
    }
    private FileStream? ProcessLock(bool required)
    {
        Directory.CreateDirectory(directory);
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try { return new FileStream(Path.Combine(directory, "worker.lock"), options); }
        catch (IOException) when (!required) { return null; }
        catch (IOException e) { throw new InvalidOperationException("Another HisabERP window is managing Google Drive backups. Try again shortly.", e); }
    }
    public DriveBackupState Status() => File.Exists(StatePath)
        ? JsonSerializer.Deserialize<DriveBackupState>(File.ReadAllText(StatePath)) ?? throw new InvalidDataException("Backup settings are damaged.") : new();
    private static void PrivateFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try { using (var stream = new FileStream(temporary, options)) { stream.Write(bytes); stream.Flush(true); } File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private void Save(DriveBackupState state) => PrivateFile(StatePath, JsonSerializer.SerializeToUtf8Bytes(state));
    private DriveCredential Credential()
    {
        var text = OperatingSystem.IsWindows()
            ? Encoding.UTF8.GetString(DesktopSyncSecretStore.WindowsProtect(File.ReadAllBytes(TokenPath), false))
            : new MacSyncSecretStore(directory).Read();
        return JsonSerializer.Deserialize<DriveCredential>(text ?? throw new InvalidOperationException("Reconnect Google Drive."))!;
    }
    private void SaveCredential(DriveCredential credential)
    {
        var json = JsonSerializer.Serialize(credential);
        if (OperatingSystem.IsWindows()) PrivateFile(TokenPath, DesktopSyncSecretStore.WindowsProtect(Encoding.UTF8.GetBytes(json), true));
        else new MacSyncSecretStore(directory).Write(json);
    }
    private static string Url(string value) => Uri.EscapeDataString(value);
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private async Task<JsonElement> TokenAsync(Dictionary<string, string> body, CancellationToken ct)
    {
        using var response = await http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(body), ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Google Drive access could not be renewed. Connect to the internet or reconnect your Google account.");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return json;
    }
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) throw new InvalidOperationException("Google Drive connection is available in the Windows and Mac apps.");
        if (LocalDatabase.IsPairedClient) throw new InvalidOperationException("Connect Google Drive on the business host computer.");
        await gate.WaitAsync(ct);
        try
        {
            using var processLock = ProcessLock(true);
            var configPath = new[] { Path.Combine(AppContext.BaseDirectory, "google-drive-client.json"), Path.Combine(directory, "google-drive-client.json") }.FirstOrDefault(File.Exists)
                ?? throw new InvalidOperationException("Google Drive is not configured in this build. Ask Engineer Square to complete the Google Drive setup guide.");
            using var config = JsonDocument.Parse(await File.ReadAllTextAsync(configPath, ct));
            if (!config.RootElement.TryGetProperty("installed", out var client)) throw new InvalidOperationException("Use Google OAuth Desktop app credentials for HisabERP.");
            if (!client.TryGetProperty("client_id", out var idValue) || !client.TryGetProperty("client_secret", out var secretValue) ||
                string.IsNullOrWhiteSpace(idValue.GetString()) || string.IsNullOrWhiteSpace(secretValue.GetString()))
                throw new InvalidOperationException("Google Drive desktop setup is incomplete. Ask Engineer Square to complete the setup guide.");
            var clientId = idValue.GetString()!;
            var secret = secretValue.GetString()!;
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            try
            {
                var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
                var state = Base64Url(RandomNumberGenerator.GetBytes(32));
                var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
                var auth = "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join('&', new Dictionary<string, string> {
                    ["client_id"] = clientId, ["redirect_uri"] = redirect, ["response_type"] = "code", ["scope"] = "https://www.googleapis.com/auth/drive.file",
                    ["access_type"] = "offline", ["prompt"] = "consent select_account", ["state"] = state,
                    ["code_challenge_method"] = "S256", ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                }.Select(p => Url(p.Key) + "=" + Url(p.Value)));
                Process.Start(new ProcessStartInfo(auth) { UseShellExecute = true });
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromMinutes(5));
                string? code = null;
                while (code is null)
                {
                    using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
                    await using var stream = socket.GetStream(); using var reader = new StreamReader(stream, leaveOpen: true);
                    var line = await reader.ReadLineAsync(timeout.Token) ?? "";
                    if (line.Length > 8192) throw new InvalidOperationException("Invalid Google response.");
                    var parts = line.Split(' ');
                    var uri = new Uri(redirect.TrimEnd('/') + (parts.Length > 1 ? parts[1] : "/"));
                    var query = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                        .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
                    var valid = parts.Length > 1 && parts[0] == "GET" && query.GetValueOrDefault("state") == state;
                    var body = valid ? "Google Drive response received. Return to HisabERP." : "Invalid connection response. Return to HisabERP.";
                    var bytes = Encoding.UTF8.GetBytes($"HTTP/1.1 {(valid ? "200 OK" : "400 Bad Request")}\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}");
                    await stream.WriteAsync(bytes, timeout.Token);
                    if (!valid) continue;
                    code = query.GetValueOrDefault("code") ?? throw new InvalidOperationException("Google Drive connection was cancelled.");
                }
                var tokens = await TokenAsync(new() { ["client_id"] = clientId, ["client_secret"] = secret, ["code"] = code,
                    ["code_verifier"] = verifier, ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code" }, ct);
                var refresh = tokens.GetProperty("refresh_token").GetString() ?? throw new InvalidOperationException("Google did not grant offline backups. Reconnect and allow Drive access.");
                // Keep this installation’s set across reconnects. Drive queries only
                // include files owned by the currently connected Google account.
                var backupSet = Status().BackupSetId;
                SaveCredential(new(refresh, clientId, secret));
                Save(new DriveBackupState { BackupSetId = backupSet, Connected = true, Message = "Google Drive connected. Daily backups are enabled." });
            }
            finally { listener.Stop(); }
        }
        finally { gate.Release(); }
    }
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var processLock = ProcessLock(true);
            if (File.Exists(TokenPath)) File.Delete(TokenPath);
            if (!OperatingSystem.IsWindows()) new MacSyncSecretStore(directory).Delete();
            var state = Status(); state.Connected = false; state.Message = "Google Drive disconnected. Existing Drive backups were kept."; Save(state);
        }
        finally { gate.Release(); }
    }
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) { response.Dispose(); throw new InvalidOperationException("Google Drive backup could not complete. Check your connection, Drive storage and account access."); }
        return response;
    }
    private async Task<List<DriveBackupFile>> FilesAsync(string token, DriveBackupState state, CancellationToken ct)
    {
        if (!Guid.TryParseExact(state.BackupSetId, "N", out _)) throw new InvalidDataException("Google Drive settings are damaged. Reconnect your account.");
        var results = new List<DriveBackupFile>(); string? page = null;
        do
        {
            var query = $"trashed=false and 'me' in owners and appProperties has {{ key='backupSet' and value='{state.BackupSetId}' }} and appProperties has {{ key='product' and value='hisabpro' }}";
            using var response = await SendAsync(HttpMethod.Get, Api + "?q=" + Url(query) + "&pageSize=100&fields=nextPageToken,files(id,appProperties,createdTime)" + (page is null ? "" : "&pageToken=" + Url(page)), token, null, ct);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            foreach (var f in json.GetProperty("files").EnumerateArray())
                if (f.TryGetProperty("appProperties", out var props) && props.TryGetProperty("backupDate", out var date))
                    results.Add(new(f.GetProperty("id").GetString()!, date.GetString()!, f.GetProperty("createdTime").GetDateTime().ToUniversalTime()));
            page = json.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (page is not null);
        return results;
    }
    private async Task DeleteAsync(IEnumerable<DriveBackupFile> files, string token, CancellationToken ct)
    {
        foreach (var file in files) { using var response = await SendAsync(HttpMethod.Delete, Api + "/" + Url(file.Id), token, null, ct); }
    }
    public async Task RunAsync(bool force = false, CancellationToken ct = default)
    {
        if (LocalDatabase.IsPairedClient) return;
        if (!await gate.WaitAsync(0, ct)) return;
        string? snapshotDirectory = null;
        try
        {
            if (!Status().Connected) { if (force) throw new InvalidOperationException("Connect your Google Drive first."); return; }
            using var processLock = ProcessLock(force);
            if (processLock is null) return;
            var state = Status(); var now = DateTime.UtcNow;
            if (force && !state.Connected) throw new InvalidOperationException("Connect your Google Drive first.");
            if (!state.Connected || (!force && (!DriveBackupPolicy.IsDue(state.LastSuccessUtc, now, TimeZoneInfo.Local) ||
                state.LastAttemptUtc is { } attempt && now - attempt < TimeSpan.FromMinutes(15)))) return;
            state.LastAttemptUtc = now; Save(state);
            try
            {
                var credential = Credential();
                var tokens = await TokenAsync(new() { ["client_id"] = credential.ClientId, ["client_secret"] = credential.ClientSecret,
                    ["refresh_token"] = credential.RefreshToken, ["grant_type"] = "refresh_token" }, ct);
                var access = tokens.GetProperty("access_token").GetString()!;
                if (tokens.TryGetProperty("refresh_token", out var refreshed)) SaveCredential(credential with { RefreshToken = refreshed.GetString()! });
                snapshotDirectory = Path.Combine(directory, "pending-" + Guid.NewGuid().ToString("N"));
                var path = await snapshot(snapshotDirectory, ct);
                await using (var validation = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    await validation.OpenAsync(ct);
                    await using var check = validation.CreateCommand(); check.CommandText = "PRAGMA integrity_check";
                    if ((string?)await check.ExecuteScalarAsync(ct) != "ok") throw new InvalidDataException("The database snapshot could not be verified.");
                }
                var size = new FileInfo(path).Length;
                await using var read = File.OpenRead(path); var md5 = Convert.ToHexString(await MD5.HashDataAsync(read, ct)).ToLowerInvariant(); read.Position = 0;
                var today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var existing = await FilesAsync(access, state, ct);
                await DeleteAsync(DriveBackupPolicy.BeforeUpload(existing, today), access, ct);
                if (state.FolderId is null)
                {
                    var query = $"trashed=false and 'me' in owners and mimeType='application/vnd.google-apps.folder' and appProperties has {{ key='backupSet' and value='{state.BackupSetId}' }} and appProperties has {{ key='product' and value='hisabpro' }}";
                    using var lookup = await SendAsync(HttpMethod.Get, Api + "?q=" + Url(query) + "&pageSize=1&fields=files(id)", access, null, ct);
                    var found = await lookup.Content.ReadFromJsonAsync<JsonElement>(ct);
                    var folders = found.GetProperty("files");
                    if (folders.GetArrayLength() > 0) state.FolderId = folders[0].GetProperty("id").GetString();
                    else
                    {
                        using var created = await SendAsync(HttpMethod.Post, Api + "?fields=id", access, JsonContent.Create(new { name = "HisabERP Backups", mimeType = "application/vnd.google-apps.folder", appProperties = new { product = "hisabpro", backupSet = state.BackupSetId } }), ct);
                        var folder = await created.Content.ReadFromJsonAsync<JsonElement>(ct); state.FolderId = folder.GetProperty("id").GetString();
                    }
                    Save(state);
                }
                using var metadata = JsonContent.Create(new { name = $"HisabERP-{today}.db", parents = new[] { state.FolderId }, appProperties = new { product = "hisabpro", backupSet = state.BackupSetId, backupDate = today } });
                metadata.Headers.Add("X-Upload-Content-Type", "application/octet-stream");
                metadata.Headers.Add("X-Upload-Content-Length", size.ToString(CultureInfo.InvariantCulture));
                using var start = await SendAsync(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&fields=id,size,md5Checksum", access, metadata, ct);
                var location = start.Headers.Location;
                if (location is null || location.Scheme != "https" || location.Host != "www.googleapis.com" || !location.AbsolutePath.StartsWith("/upload/drive/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Google returned an invalid upload address.");
                using var content = new StreamContent(read); content.Headers.ContentType = new("application/octet-stream"); content.Headers.ContentLength = size;
                using var uploaded = await SendAsync(HttpMethod.Put, location.AbsoluteUri, access, content, ct);
                var result = await uploaded.Content.ReadFromJsonAsync<JsonElement>(ct);
                if (result.GetProperty("size").GetString() != size.ToString(CultureInfo.InvariantCulture) || result.GetProperty("md5Checksum").GetString() != md5)
                    throw new InvalidOperationException("The uploaded backup could not be verified. The previous backup was kept.");
                // Record upload success before cleanup; a cleanup retry must not
                // turn a verified upload into seven days of false offline alerts.
                state.LastSuccessUtc = DateTime.UtcNow; state.Message = "Google Drive backup verified. Keeping the latest two backup days."; Save(state);
                await DeleteAsync(DriveBackupPolicy.AfterUpload(await FilesAsync(access, state, ct)), access, ct);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or JsonException or CryptographicException or OperationCanceledException)
            { state.Message = "Google Drive backup needs attention. Connect to the internet; reconnect Drive if access was removed."; Save(state); if (force) throw new InvalidOperationException(state.Message, e); }
        }
        finally { try { if (snapshotDirectory is not null && Directory.Exists(snapshotDirectory)) Directory.Delete(snapshotDirectory, true); } finally { gate.Release(); } }
    }
}
