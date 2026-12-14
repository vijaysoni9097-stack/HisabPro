using System.Text.Json;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Sync;
using Microsoft.EntityFrameworkCore;
using HisabPro.Infrastructure.Licensing;

namespace HisabPro.Infrastructure.Sync;

public sealed record SyncProfile(bool IsHost, string Invitation, PairedLicenseProof? LicenseProof = null,
    string? LocalCertificatePfx = null);
public sealed class DeviceSyncService
{
    public static DeviceSyncService Current { get; } = new();
    public ISyncSecretStore Secrets { get; set; } = new DesktopSyncSecretStore();
    public Func<Task<string?>>? ScanQrCodeAsync { get; set; }
    public string Status { get; private set; } = "This device keeps its own business data.";
    public bool IsConfigured => profile is not null;
    public bool IsHost => profile?.IsHost == true;
    public bool OwnerSignedIn { get; set; }
    public event Action? StateChanged;
    private SyncProfile? profile;
    private PairingInvitation? invitation;
    private RelayConnection? relay;
    private HostedDatabase? host;
    private LocalPairingServer? localServer;
    private Task? reconnectLoop;
    private bool pendingRestart;
    private bool backgroundCredentialAccessBlocked;
    private readonly SemaphoreSlim gate=new(1,1);
    private readonly Func<PairedLicenseProof?, Guid, LicenseValidation> verifySharedLicense;
    private readonly Func<System.Net.IPAddress> findDesktopAddress;
    public DeviceSyncService(Func<PairedLicenseProof?, Guid, LicenseValidation>? verifySharedLicense = null,
        Func<System.Net.IPAddress>? findDesktopAddress = null)
    {
        this.verifySharedLicense = verifySharedLicense ?? ((proof, host) => PairedLicense.Validate(proof, host));
        this.findDesktopAddress = findDesktopAddress ?? LocalNetworkAddress.FindDesktopAddress;
    }
    public bool IsPairingReady => IsHost && !pendingRestart && relay is { IsConnected: true } &&
        relay.RemotePeer == relay.DeviceId;
    public string? PairingKey => IsPairingReady ? profile?.Invitation : null;
    public string? ActiveRelayAddress => IsPairingReady ? invitation?.RelayUrl : null;
    public bool IsLocalWifi => invitation?.IsLocalWifi == true;
    public bool UsesHostLicense => LocalDatabase.IsPairedClient;
    public LicenseValidation GetLicenseValidation()
    {
        if (!LocalDatabase.IsPairedClient) return LicenseService.GetCurrentValidation();
        // Never let a cached host license activate this device's independent local business.
        return profile?.IsHost == false && invitation is not null
            ? verifySharedLicense(profile.LicenseProof, invitation.HostId)
            : PairedLicense.Validate(null, Guid.Empty);
    }
    public async Task RestoreAsync()
    {
        // A damaged saved profile must not silently open a different local business.
        var saved = Secrets.Read();
        try
        {
            if(saved is null)return;
            profile=JsonSerializer.Deserialize<SyncProfile>(saved)??throw new FormatException();
            invitation=PairingInvitation.Parse(profile.Invitation);
            ConfigureDatabase();
            reconnectLoop ??= ReconnectLoopAsync();
            await ReconnectCoreAsync(allowUserInteraction: false).ConfigureAwait(false);
        }
        catch (SyncCredentialAccessException exception) { SetStatus(exception.Message); }
        catch (RelayConfigurationException exception) { SetStatus(exception.Message); }
        catch (Exception exception) when(exception is IOException or InvalidOperationException or FormatException or System.Net.WebSockets.WebSocketException or System.Security.Cryptography.CryptographicException or OperationCanceledException)
        {SetStatus(IsLocalWifi ? "Keep both devices on the same Wi-Fi and HisabERP open on the desktop. Use Reconnect in Sync devices." : profile?.IsHost==false ? "Connect to the internet and open the host app to sync. Use Reconnect in Sync devices." : "Sync could not connect. Open Sync devices to reconnect.");}
    }
    // Test a key before changing the selected business. Existing local records are never merged or deleted.
    public async Task JoinAsync(string key, bool activateImmediately = false)
    {
        if (activateImmediately && OwnerSignedIn)
            throw new InvalidOperationException("Sign out before switching the business on this device.");
        var candidate=PairingInvitation.Parse(key);
        PairedLicenseProof proof;
        await using(var probe=new RelayConnection(candidate))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await probe.ConnectAsync(timeout.Token).ConfigureAwait(false);await probe.WaitForHostAsync().ConfigureAwait(false);
            proof = await PairedLicense.FetchAsync(probe, candidate.HostId, verifySharedLicense, timeout.Token).ConfigureAwait(false);
            if (verifySharedLicense(proof, candidate.HostId).IsExpired)
                throw new InvalidOperationException("Renew the license on your desktop before pairing a new device.");
            var database=new RelayDatabase(probe);var session=Guid.NewGuid();
            await database.ExecuteAsync(new(session,"open",LocalSchemaId())).ConfigureAwait(false);
            await database.ExecuteAsync(new(session,"close")).ConfigureAwait(false);
        }
        var joined = new SyncProfile(false, key.Trim(), proof);
        Secrets.Write(JsonSerializer.Serialize(joined));
        if (activateImmediately)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (relay is not null) await relay.DisposeAsync().ConfigureAwait(false);
                if (host is not null) await host.DisposeAsync().ConfigureAwait(false);
                relay = null; host = null; profile = joined; invitation = candidate; pendingRestart = false;
                backgroundCredentialAccessBlocked = false;
                ConfigureDatabase();
                reconnectLoop ??= ReconnectLoopAsync();
            }
            finally { gate.Release(); }
            await ReconnectAsync().ConfigureAwait(false);
            SetStatus("Connected using your desktop license. Set up or use this device's sign-in to continue.");
        }
        else
        {
            pendingRestart = true;
            SetStatus("Paired using the desktop license. Close and reopen HisabERP to use its business. Your previous local records are kept separately.");
        }
    }
    public async Task CreateHostAsync(string relayUrl)
    {
        if(LocalDatabase.IsPairedClient)throw new InvalidOperationException("This device is paired to a host. Disconnect and restart before hosting its own business.");
        var candidate=PairingInvitation.Create(relayUrl.Trim());
        var saved=new SyncProfile(true,candidate.Encode());
        await ActivateHostAsync(candidate, saved, null).ConfigureAwait(false);
    }
    public async Task CreateLocalHostAsync(System.Net.IPAddress? address = null)
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            throw new InvalidOperationException("Start Local Wi-Fi pairing on the desktop, then scan its QR with this phone.");
        if (LocalDatabase.IsPairedClient)
            throw new InvalidOperationException("This device already uses another business host. Disconnect and reopen HisabERP before hosting its local business.");
        var server = new LocalPairingServer(address ?? findDesktopAddress());
        try
        {
            var pairing = PairingInvitation.CreateLocal(server.Endpoint, server.CertificateSha256);
            server.Start(pairing);
            await ActivateHostAsync(pairing, new SyncProfile(true, pairing.Encode(), LocalCertificatePfx: server.CertificatePfx), server).ConfigureAwait(false);
        }
        catch { if (!ReferenceEquals(localServer, server)) await server.DisposeAsync().ConfigureAwait(false); throw; }
    }
    private async Task ActivateHostAsync(PairingInvitation candidate, SyncProfile saved, LocalPairingServer? trialLocalServer)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        RelayConnection? trial = null;
        HostedDatabase? trialDatabase = null;
        try
        {
            (trial, trialDatabase) = CreateConnection(candidate, isHost: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await trial.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await trial.WaitForHostAsync(timeout.Token).ConfigureAwait(false);
            if (!trial.IsConnected || trial.RemotePeer != trial.DeviceId)
                throw new IOException("This address did not register this device as a HisabERP relay host. Check the relay setup.");

            // A failed setup must not save or advertise an unusable invitation, or
            // replace an already working business connection.
            Secrets.Write(JsonSerializer.Serialize(saved));
            var previousRelay = relay;
            var previousDatabase = host;
            var previousLocalServer = localServer;
            profile = saved; invitation = candidate; relay = trial; host = trialDatabase; pendingRestart = false;
            backgroundCredentialAccessBlocked = false;
            localServer = trialLocalServer;
            trial = null; trialDatabase = null;
            if (previousRelay is not null) await previousRelay.DisposeAsync().ConfigureAwait(false);
            if (previousDatabase is not null) await previousDatabase.DisposeAsync().ConfigureAwait(false);
            if (previousLocalServer is not null) await previousLocalServer.DisposeAsync().ConfigureAwait(false);
            reconnectLoop ??= ReconnectLoopAsync();
            SetStatus(candidate.IsLocalWifi
                ? "Local Wi-Fi pairing is ready. Show the QR and connect your phone to the same Wi-Fi. Keep this desktop signed in and open. No internet hosting is needed."
                : "Relay connection verified. You can now show the pairing QR or key. Keep this app signed in and online.");
        }
        finally
        {
            try
            {
                if (trial is not null) await trial.DisposeAsync().ConfigureAwait(false);
                if (trialDatabase is not null) await trialDatabase.DisposeAsync().ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }
    }

    private void EnsureLocalServer(bool allowUserInteraction)
    {
        if (!IsHost || invitation?.IsLocalWifi != true || localServer is not null) return;
        if (profile?.LocalCertificatePfx is null)
            throw new InvalidOperationException("Start Local Wi-Fi pairing again to generate a new secure QR.");
        var server = new LocalPairingServer(findDesktopAddress(), new Uri(invitation.RelayUrl).Port, profile.LocalCertificatePfx);
        try
        {
            if (server.CertificateSha256 != invitation.CertificateSha256)
                throw new InvalidOperationException("Local pairing's certificate does not match. Generate a new QR on the desktop.");
            var updated = invitation with { RelayUrl = server.Endpoint };
            server.Start(updated);
            if (updated != invitation)
            {
                var updatedProfile = profile with { Invitation = updated.Encode() };
                SaveProfile(updatedProfile, allowUserInteraction);
                profile = updatedProfile;
            }
            invitation = updated;
            localServer = server;
        }
        catch { server.DisposeAsync().AsTask().GetAwaiter().GetResult(); throw; }
    }

    private (RelayConnection Connection, HostedDatabase? Database) CreateConnection(PairingInvitation pairing, bool isHost)
    {
        var connection = new RelayConnection(pairing) { IsHost = isHost };
        connection.Disconnected += () =>
        {
            if (ReferenceEquals(relay, connection))
                SetStatus(pairing.IsLocalWifi
                    ? "Local connection lost. Keep both devices on the same Wi-Fi and HisabERP open on the desktop. Check history before retrying a save."
                    : "Relay disconnected. Pairing is unavailable until the connection is restored. Check history before retrying a save.");
        };
        connection.HostChanged += id =>
        {
            if (!ReferenceEquals(relay, connection)) return;
            if (isHost && id != connection.DeviceId)
                SetStatus("This relay has not registered the desktop host. Pairing is unavailable.");
            else if (!isHost) SetStatus(id == Guid.Empty
                ? connection.ConnectionHelp
                : "Connected to your business host. Sales, purchases and stock are shared.");
        };
        HostedDatabase? database = null;
        if (isHost)
        {
            database = new HostedDatabase(() => new(LocalDatabase.CreateOptions()), () => OwnerSignedIn && LicenseRuntime.CanWrite);
            var server = database;
            connection.HandleRequest = (peer, message) =>
            {
                if (!OwnerSignedIn) throw new InvalidOperationException("Sign in on the host before syncing.");
                return message.Operation == PairedLicense.Operation
                    ? Task.FromResult(JsonSerializer.Serialize(LicenseService.GetPairingProof(pairing.HostId)))
                    : server.HandleAsync(peer, message);
            };
            connection.PeerLeft += peer => _ = server.ClosePeerAsync(peer);
        }
        return (connection, database);
    }
    private static string LocalSchemaId()
    {
        using var metadata = new HisabProDbContext(new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite("Data Source=:memory:").Options);
        return SyncSchema.Fingerprint(metadata.Database.GetMigrations());
    }
    private void ConfigureDatabase()
    {
        if(profile?.IsHost!=false)return;
        LocalDatabase.SharedOptionsFactory=()=>
        {
            if(relay is not {IsConnected:true} || relay.RemotePeer==Guid.Empty)
                throw new InvalidOperationException(IsLocalWifi
                    ? "Connect both devices to the same Wi-Fi and keep HisabERP open on the desktop, then choose Reconnect in Sync devices."
                    : "Connect both devices to the internet and keep the host app open, then choose Reconnect in Sync devices.");
            return new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(new RemoteDatabaseConnection(new RelayDatabase(relay),LocalSchemaId()),contextOwnsConnection:true).Options;
        };
    }
    public Task ReconnectAsync() => ReconnectCoreAsync(allowUserInteraction: true);

    private async Task ReconnectCoreAsync(bool allowUserInteraction)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        var connectionAttempted = false;
        try
        {
            if (allowUserInteraction) backgroundCredentialAccessBlocked = false;
            if (pendingRestart) throw new InvalidOperationException("Close and reopen HisabERP to finish connecting the selected business.");
            if(invitation is null)throw new InvalidOperationException("Set up or join a business first.");
            connectionAttempted = true;
            var previousRelay = relay; var previousDatabase = host;
            relay = null; host = null;
            SetStatus(IsLocalWifi ? "Connecting to the desktop over Local Wi-Fi…" : "Connecting to the configured relay. Pairing is not ready yet.");
            if(previousRelay is not null)await previousRelay.DisposeAsync().ConfigureAwait(false);
            if(previousDatabase is not null)await previousDatabase.DisposeAsync().ConfigureAwait(false);
            EnsureLocalServer(allowUserInteraction);
            var (connection, database) = CreateConnection(invitation, IsHost);
            relay=connection; host=database;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await connection.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await connection.WaitForHostAsync(timeout.Token).ConfigureAwait(false);
            if (IsHost && connection.RemotePeer != connection.DeviceId)
                throw new IOException("This device was not registered as the relay host. Check the relay setup.");
            if(!IsHost)
            {
                await RefreshPairedLicenseAsync(connection, allowUserInteraction).ConfigureAwait(false);
            }
            SetStatus(IsLocalWifi
                ? "Connected over Local Wi-Fi. Keep HisabERP open on the desktop and both devices on the same network."
                : IsHost ? "Hosting this business. Keep this app open and online for paired devices." : "Connected to your business host. Purchases, sales and stock use the shared database.");
        }
        catch (Exception exception) when (connectionAttempted && (exception is IOException or InvalidOperationException or OperationCanceledException or System.Net.WebSockets.WebSocketException))
        {
            if (exception is SyncCredentialAccessException) backgroundCredentialAccessBlocked = true;
            var failedRelay = relay; var failedDatabase = host;
            relay = null; host = null;
            if (failedRelay is not null) await failedRelay.DisposeAsync().ConfigureAwait(false);
            if (failedDatabase is not null) await failedDatabase.DisposeAsync().ConfigureAwait(false);
            if (localServer is not null) { await localServer.DisposeAsync().ConfigureAwait(false); localServer = null; }
            SetStatus(IsLocalWifi ? "Local Wi-Fi connection is unavailable. Keep the desktop open and both devices on the same Wi-Fi, then reconnect." : "Relay connection is unavailable. Pairing QR and keys are hidden until a real connection is verified.");
            throw;
        }
        finally {gate.Release();}
    }
    public async Task DisconnectAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if(relay is not null)await relay.DisposeAsync().ConfigureAwait(false);
            if(host is not null)await host.DisposeAsync().ConfigureAwait(false);
            if(localServer is not null)await localServer.DisposeAsync().ConfigureAwait(false);
            localServer=null;
            relay=null;host=null;Secrets.Delete();profile=null;invitation=null;pendingRestart=false;
            backgroundCredentialAccessBlocked = false;
            // Keep the current database selection until restart so loaded drafts cannot switch businesses.
            SetStatus("Disconnected. Close and reopen HisabERP to return to this device's own business. To revoke a shared key, stop hosting and generate a new key.");
        }
        finally {gate.Release();}
    }
    private void SetStatus(string text){Status=text;StateChanged?.Invoke();}
    private void SaveProfile(SyncProfile value, bool allowUserInteraction)
    {
        var secret = JsonSerializer.Serialize(value);
        if (allowUserInteraction) Secrets.Write(secret);
        else Secrets.WriteWithoutUserInteraction(secret);
    }

    private async Task RefreshPairedLicenseAsync(RelayConnection connection, bool allowUserInteraction)
    {
        if (profile?.IsHost != false || invitation is null) return;
        PairedLicenseProof proof;
        try
        {
            proof = await PairedLicense.FetchAsync(connection, invitation.HostId, verifySharedLicense).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            var hadProof = profile.LicenseProof is not null;
            profile = profile with { LicenseProof = null };
            StateChanged?.Invoke();
            // Clear the in-memory proof even when secure storage is unavailable.
            // Repeated rejected license checks must not repeatedly write secure storage.
            if (hadProof) SaveProfile(profile, allowUserInteraction);
            throw;
        }
        if (profile.LicenseProof != proof)
        {
            var updated = profile with { LicenseProof = proof };
            SaveProfile(updated, allowUserInteraction);
            profile = updated;
        }
        StateChanged?.Invoke();
    }
    private async Task ReconnectLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        var ticks = 0;
        while (await timer.WaitForNextTickAsync().ConfigureAwait(false))
        {
            ticks++;
            if (profile is null || pendingRestart || backgroundCredentialAccessBlocked) continue;
            try
            {
                if (relay?.IsConnected != true) await ReconnectCoreAsync(allowUserInteraction: false).ConfigureAwait(false);
                else if (!IsHost && relay.RemotePeer != Guid.Empty && ticks % 6 == 0)
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try { if (relay is { IsConnected: true }) await RefreshPairedLicenseAsync(relay, allowUserInteraction: false).ConfigureAwait(false); }
                    finally { gate.Release(); }
                }
            }
            catch (SyncCredentialAccessException exception)
            {
                backgroundCredentialAccessBlocked = true;
                SetStatus(exception.Message);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or System.Net.WebSockets.WebSocketException or OperationCanceledException or FormatException or System.Security.Cryptography.CryptographicException)
            { SetStatus(IsLocalWifi ? "Waiting for the desktop on your local Wi-Fi. HisabERP will reconnect automatically." : "Sync is waiting for internet and the host app. It will reconnect automatically."); }
        }
    }
}
