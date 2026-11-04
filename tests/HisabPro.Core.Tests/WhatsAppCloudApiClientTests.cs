using System.Net;
using System.Text.Json;
using HisabPro.Infrastructure.Messaging;
using HisabPro.Infrastructure.Persistence;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class WhatsAppCloudApiClientTests
{
    [Fact]
    public async Task SendsApprovedTemplateWithInvoiceAndBalanceParameters()
    {
        using var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://graph.facebook.com/v23.0/123456/messages", request.RequestUri!.ToString());
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("secret-token", request.Headers.Authorization?.Parameter);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"messages":[{"id":"wamid.test"}]}""")
            });
        });
        using var httpClient = new HttpClient(handler);
        using var client = new WhatsAppCloudApiClient(httpClient);

        var result = await client.SendCreditMessageAsync(ValidSettings(), new WhatsAppCreditMessage(
            "+14155550123", "Asha", "HP-2026-000001", 100.50m, 20m, 80.50m));

        Assert.Equal("wamid.test", result.MessageId);
        using var body = JsonDocument.Parse(handler.RequestBody!);
        var template = body.RootElement.GetProperty("template");
        Assert.Equal("credit_balance_notice", template.GetProperty("name").GetString());
        var parameters = template.GetProperty("components")[0].GetProperty("parameters");
        Assert.Equal(5, parameters.GetArrayLength());
        Assert.Equal("Asha", parameters[0].GetProperty("text").GetString());
        Assert.Equal("HP-2026-000001", parameters[1].GetProperty("text").GetString());
        Assert.Equal("100.50", parameters[2].GetProperty("text").GetString());
        Assert.Equal("20.00", parameters[3].GetProperty("text").GetString());
        Assert.Equal("80.50", parameters[4].GetProperty("text").GetString());
        Assert.Equal("14155550123", body.RootElement.GetProperty("to").GetString());
    }

    [Fact]
    public async Task RejectsMissingApiSettingsBeforeSending()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The request should not be sent."));
        using var httpClient = new HttpClient(handler);
        using var client = new WhatsAppCloudApiClient(httpClient);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.SendCreditMessageAsync(new WhatsAppIntegrationSettings(), new WhatsAppCreditMessage(
                "+14155550123", "Asha", "HP-1", 100m, 0m, 100m)));
    }

    [Fact]
    public async Task ReportsCloudApiErrorsWithoutTreatingThemAsSuccessfulSends()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"message":"Template is not approved."}}""")
            }));
        using var httpClient = new HttpClient(handler);
        using var client = new WhatsAppCloudApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.SendCreditMessageAsync(ValidSettings(), new WhatsAppCreditMessage(
                "+14155550123", "Asha", "HP-1", 100m, 0m, 100m)));

        Assert.Contains("Template is not approved", exception.Message, StringComparison.Ordinal);
    }

    private static WhatsAppIntegrationSettings ValidSettings() => new()
    {
        PhoneNumberId = "123456",
        AccessToken = "secret-token",
        TemplateName = "credit_balance_notice",
        LanguageCode = "en",
        GraphApiVersion = "v23.0"
    };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await respond(request, cancellationToken);
        }
    }
}
