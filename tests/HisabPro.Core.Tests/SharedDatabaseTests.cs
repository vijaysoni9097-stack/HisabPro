using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Sync;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HisabPro.Core.Tests;
public sealed class SharedDatabaseTests
{
    private sealed class Direct(HostedDatabase host, Guid peer) : IRemoteDatabase
    {
        public Task<DatabaseResult> ExecuteAsync(DatabaseRequest request, CancellationToken token = default) => host.ExecuteAsync(peer, request, token);
    }
    [Fact]
    public async Task ExistingEfQueriesAndTransactionsUseTheHostDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), "hisabpro-sync-test-" + Guid.NewGuid() + ".db");
        var connectionString = $"Data Source={path};Pooling=True;Foreign Keys=True";
        var local = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connectionString).Options;
        HisabProDbContext Create() => new(local);
        try
        {
            await using (var setup = Create()) await setup.Database.MigrateAsync();
            await using var host = new HostedDatabase(Create);
            await using var connection = new RemoteDatabaseConnection(new Direct(host, Guid.NewGuid()), host.SchemaId);
            var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            await using (var remote = new HisabProDbContext(options))
            {
                await using var transaction = await remote.Database.BeginTransactionAsync();
                remote.ProductCategories.Add(new ProductCategory { Name = "Synced category", AttributeDefinitionsJson = "[]" });
                await remote.SaveChangesAsync();
                await transaction.CommitAsync();
                Assert.Equal("Synced category", (await remote.ProductCategories.AsNoTracking().SingleAsync()).Name);
            }
            await using (var localCheck = Create())
            {
                Assert.Single(await localCheck.ProductCategories.ToListAsync());
                Assert.NotEmpty(await localCheck.Database.GetAppliedMigrationsAsync());
            }
            await using (var remote = new HisabProDbContext(options))
            {
                await using var transaction = await remote.Database.BeginTransactionAsync();
                remote.ProductCategories.Add(new ProductCategory { Name = "Rolled back", AttributeDefinitionsJson = "[]" });
                await remote.SaveChangesAsync();
                await transaction.RollbackAsync();
            }
            await using (var localCheck = Create()) Assert.Single(await localCheck.ProductCategories.ToListAsync());
        }
        finally
        {
            using var pooled = new SqliteConnection(connectionString);
            SqliteConnection.ClearPool(pooled);
            File.Delete(path);
        }
    }
    [Fact]
    public async Task RemoteSqlCannotAccessFilesAttachDatabasesOrChangeSchema()
    {
        var path = Path.Combine(Path.GetTempPath(), "hisabpro-sync-test-" + Guid.NewGuid() + ".db");
        var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
        try
        {
            await using (var setup = new HisabProDbContext(options)) await setup.Database.MigrateAsync();
            await using var host = new HostedDatabase(() => new(options));
            var peer = Guid.NewGuid(); var session = Guid.NewGuid();
            await Assert.ThrowsAsync<InvalidOperationException>(() => host.ExecuteAsync(peer,new(session,"open","different-schema")));
            await host.ExecuteAsync(peer,new(session,"open",host.SchemaId));
            foreach (var sql in new[] { "ATTACH DATABASE ':memory:' AS other", "PRAGMA writable_schema=ON", "CREATE TABLE injected(id TEXT)", "SELECT load_extension('bad')", "DROP TABLE Products" })
                await Assert.ThrowsAsync<SqliteException>(() => host.ExecuteAsync(peer,new(session,"sql",sql)));
            await Assert.ThrowsAsync<IOException>(() => host.ExecuteAsync(Guid.NewGuid(),new(session,"sql","SELECT 1")));
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void InvitationAndEncryptionRejectTamperingAndReplay()
    {
        var invitation=PairingInvitation.Create("wss://relay.example.test/relay");
        Assert.Equal(invitation,PairingInvitation.Parse(invitation.Encode()));
        Assert.Throws<FormatException>(()=>PairingInvitation.Create("ws://public.example.test/relay"));
        var sender=Guid.NewGuid(); var receiver=Guid.NewGuid();
        var encryption=new EncryptedFrames(invitation);
        var frame=encryption.Seal(sender,receiver,new { Invoice="secret invoice" });
        Assert.DoesNotContain("secret",frame.Payload);
        Assert.Throws<System.Security.Cryptography.AuthenticationTagMismatchException>(()=>encryption.Open<object>(frame with {Recipient=Guid.NewGuid()}));
        Assert.NotNull(encryption.Open<object>(frame));
        Assert.Throws<System.Security.Cryptography.CryptographicException>(()=>encryption.Open<object>(frame));
    }
}
