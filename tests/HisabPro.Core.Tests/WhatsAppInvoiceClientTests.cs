using System.Net;
using System.Text.Json;
using HisabPro.Infrastructure.Messaging;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class WhatsAppInvoiceClientTests
{
    [Fact]
    public async Task PostsInvoiceAndInstallationProofToTheEngineerSquareService()
    {
        using var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://www.engineersquare.in/api/hisabpro/whatsapp-invoice", request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"messageId":"wamid.test"}""")
            });
        });
        using var http = new HttpClient(handler);
        using var client = new WhatsAppInvoiceClient(http, () => new Dictionary<string, object?>
        {
            ["productId"] = "hisabpro", ["installationId"] = "installation-test"
        });
        var invoice = new WhatsAppInvoice(
            "HP-2026-000001", DateTime.UtcNow, "Asha", "+919876543210", "", "27", "29", true, "Engineer Square Retail", "Square Tiles",
            "Bengaluru", "", "", "", "Paid", "Cash", 100, 0, 9, 9, 0, 118, 118,
            [new WhatsAppInvoiceLine("Tile", "box", null, 1, 118, 0, 18, 100, 9, 9, 0, 118)]);

        var result = await client.SendInvoiceAsync(invoice);

        Assert.Equal("wamid.test", result.MessageId);
        using var body = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("hisabpro", body.RootElement.GetProperty("proof").GetProperty("productId").GetString());
        Assert.Equal("invoice", body.RootElement.GetProperty("type").GetString());
        Assert.True(body.RootElement.GetProperty("customerConsented").GetBoolean());
        Assert.Equal("HP-2026-000001", body.RootElement.GetProperty("invoice").GetProperty("invoiceNumber").GetString());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return await respond(request, cancellationToken);
        }
    }
}
