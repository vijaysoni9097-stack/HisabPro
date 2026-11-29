using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HisabPro.Activation;
using HisabPro.Infrastructure.Licensing;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ActivationAdminTests : IDisposable
{
    private const string Email = "admin@example.test";
    private const string Password = "A-test-only-password-42";
    private const string Gateway = "test-gateway-only-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"hisabpro-admin-{Guid.NewGuid():N}");
    private readonly RSA signer = RSA.Create(2048);
    private DateTime now = DateTime.UtcNow;
    private string Database => Path.Combine(directory, "activation.db");
    private ActivationLedger NewLedger() => new(Database, new byte[32], signer.ExportPkcs8PrivateKeyPem(), () => now);
    private ActivationAdminStore NewAdmins() => new(Database, () => now);

    [Fact]
    public void AdminPasswordsAndSessionTokensAreNotStoredAsPlaintext()
    {
        _ = NewLedger();
        var admins = NewAdmins();
        admins.SetPassword(Email, Password);
        var result = admins.Login(" ADMIN@EXAMPLE.TEST ", Password);
        Assert.NotNull(result.Session);
        Assert.Equal(Email, result.Session.UserName);
        Assert.Equal(Email, admins.GetSession(result.Session.Token)!.UserName);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT PasswordHash FROM ActivationAdmins;";
        Assert.Equal(32, ((byte[])command.ExecuteScalar()!).Length);
        command.CommandText = "SELECT TokenHash FROM ActivationAdminSessions;";
        Assert.NotEqual(result.Session.Token, (string)command.ExecuteScalar()!);
    }

    [Fact]
    public void SessionsExpireAndLogoutAndPasswordResetInvalidateThemAcrossRestarts()
    {
        _ = NewLedger();
        var admins = NewAdmins();
        admins.SetPassword(Email, Password);
        var first = admins.Login(Email, Password).Session!;
        Assert.NotNull(NewAdmins().GetSession(first.Token));
        NewAdmins().Logout(first.Token);
        Assert.Null(admins.GetSession(first.Token));
        var second = admins.Login(Email, Password).Session!;
        admins.SetPassword(Email, "A-different-test-password-99");
        Assert.Null(NewAdmins().GetSession(second.Token));
        Assert.Null(admins.Login(Email, Password).Session);
        var third = admins.Login(Email, "A-different-test-password-99").Session!;
        now = now.AddHours(9);
        Assert.Null(NewAdmins().GetSession(third.Token));
    }

    [Fact]
    public void LoginGuessingIsBlockedDurablyWithoutRevealingWhetherAccountExists()
    {
        _ = NewLedger();
        var admins = NewAdmins();
        admins.SetPassword(Email, Password);
        for (var count = 1; count <= 5; count++)
        {
            var result = NewAdmins().Login(count % 2 == 0 ? Email : "unknown@example.test", "wrong password");
            Assert.Null(result.Session);
            Assert.Equal(count == 5, result.Blocked);
        }
        Assert.True(NewAdmins().Login(Email, Password).Blocked);
        now = now.AddMinutes(16);
        Assert.NotNull(NewAdmins().Login(Email, Password).Session);
    }

    [Fact]
    public void NoDefaultAdminAccountOrWeakPasswordIsAccepted()
    {
        _ = NewLedger();
        var admins = NewAdmins();
        Assert.Null(admins.Login("admin@example.test", "admin").Session);
        Assert.Throws<ArgumentException>(() => admins.SetPassword(Email, "short"));
        Assert.Throws<ArgumentException>(() => admins.SetPassword("invalid", Password));
        Assert.Null(admins.GetSession(new string('a', 64)));
    }

    [Fact]
    public async Task WebsiteAdminCanLoginGenerateTrackRevokeAndLogoutWithoutExposingSecretsInHistory()
    {
        var ledger = NewLedger();
        var admins = NewAdmins();
        admins.SetPassword(Email, Password);
        await using var app = ActivationServer.Create(ledger, admins: admins, gatewayToken: Gateway);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var http = new HttpClient { BaseAddress = new Uri(address) };
        using var noGateway = await http.PostAsJsonAsync("/admin/login", new AdminLoginRequest(Email, Password));
        Assert.Equal(HttpStatusCode.Forbidden, noGateway.StatusCode);
        http.DefaultRequestHeaders.Add("X-Activation-Gateway", Gateway);
        using var unauthenticated = await http.GetAsync("/admin/activations");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        using var cannotIssue = await http.PostAsJsonAsync("/admin/activations", new AdminIssueRequest("Customer", "2028-11-28"));
        Assert.Equal(HttpStatusCode.Unauthorized, cannotIssue.StatusCode);
        Assert.Empty(ledger.ListRecent());
        using var login = await http.PostAsJsonAsync("/admin/login", new AdminLoginRequest(Email, Password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.Content.ReadFromJsonAsync<AdminSession>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        using var identity = await http.GetAsync("/admin/session");
        Assert.Equal(HttpStatusCode.OK, identity.StatusCode);
        Assert.DoesNotContain(session.Token, await identity.Content.ReadAsStringAsync());
        using var issuedResponse = await http.PostAsJsonAsync("/admin/activations", new AdminIssueRequest("Website Customer", "2028-11-28"));
        Assert.Equal(HttpStatusCode.OK, issuedResponse.StatusCode);
        var issued = (await issuedResponse.Content.ReadFromJsonAsync<IssuedActivation>())!;
        Assert.Equal("https://www.engineersquare.in", issued.Offer.ServerUrl);
        Assert.Equal("/api/hisabpro/activate", issued.Offer.ActivationPath);
        Assert.True(ActivationRequest.IsFiveDigitCode(issued.Code));
        using var history = await http.GetAsync("/admin/activations");
        var historyText = await history.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"code\":", historyText);
        Assert.DoesNotContain("codeHash", historyText);
        Assert.DoesNotContain("deviceId", historyText);
        Assert.DoesNotContain("licenseJson", historyText);
        Assert.Contains("unused", historyText);
        using var revoked = await http.PostAsync($"/admin/activations/{issued.Offer.ActivationId}/revoke", null);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Equal("revoked", ledger.ListRecent().Single().Status);
        using var logout = await http.PostAsync("/admin/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var ended = await http.GetAsync("/admin/activations");
        Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
        await app.StopAsync();
    }

    public void Dispose()
    {
        signer.Dispose();
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
