using System.Net.Http.Json;
using System.Text.Json;
using HisabPro.Infrastructure.Licensing;

namespace HisabPro.Infrastructure.Messaging;

public sealed record WhatsAppInvoiceLine(
    string ItemName,
    string UnitCode,
    string? HsnSac,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal GstRatePercent,
    decimal TaxableAmount,
    decimal CgstAmount,
    decimal SgstAmount,
    decimal IgstAmount,
    decimal LineTotal);

public sealed record WhatsAppInvoice(
    string InvoiceNumber,
    DateTime IssuedAtUtc,
    string CustomerName,
    string RecipientPhoneNumber,
    string CustomerGstin,
    string SellerStateCode,
    string PlaceOfSupplyStateCode,
    bool PricesIncludeGst,
    string BusinessName,
    string TradeName,
    string BusinessAddress,
    string BusinessGstin,
    string BusinessPhone,
    string BusinessEmail,
    string PaymentStatus,
    string PaymentMode,
    decimal TaxableAmount,
    decimal DiscountAmount,
    decimal CgstAmount,
    decimal SgstAmount,
    decimal IgstAmount,
    decimal GrandTotal,
    decimal AmountPaid,
    IReadOnlyList<WhatsAppInvoiceLine> Items);

public sealed class WhatsAppInvoiceClient : IDisposable
{
    private readonly HttpClient httpClient;
    private readonly bool ownsHttpClient;
    private readonly Func<Dictionary<string, object?>> getProof;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string Endpoint = "https://www.engineersquare.in/api/hisabpro/whatsapp-invoice";

    public WhatsAppInvoiceClient(HttpClient? httpClient = null, Func<Dictionary<string, object?>>? getProof = null)
    {
        this.httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        ownsHttpClient = httpClient is null;
        this.getProof = getProof ?? UniversalLicensing.GetWhatsAppServiceProof;
    }

    public Task<WhatsAppSendResult> SendInvoiceAsync(
        WhatsAppInvoice invoice,
        CancellationToken cancellationToken = default) =>
        SendAsync("invoice", invoice, null, cancellationToken);

    public Task<WhatsAppSendResult> SendCreditMessageAsync(
        WhatsAppCreditMessage message,
        CancellationToken cancellationToken = default) =>
        SendAsync("credit", null, message, cancellationToken);

    private async Task<WhatsAppSendResult> SendAsync(
        string type,
        WhatsAppInvoice? invoice,
        WhatsAppCreditMessage? message,
        CancellationToken cancellationToken = default)
    {
        var proof = getProof();
        using var response = await httpClient.PostAsJsonAsync(
            Endpoint,
            new { proof, type, invoice, message, customerConsented = true },
            JsonOptions,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(body);
        if (!response.IsSuccessStatusCode)
        {
            var apiError = document.RootElement.TryGetProperty("error", out var error)
                ? error.GetString()
                : null;
            throw new HttpRequestException(string.IsNullOrWhiteSpace(apiError)
                ? $"EngineerSquare WhatsApp service returned HTTP {(int)response.StatusCode}."
                : apiError,
                null,
                response.StatusCode);
        }

        var messageId = document.RootElement.TryGetProperty("messageId", out var id)
            ? id.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(messageId))
            throw new InvalidDataException("EngineerSquare accepted the invoice request without returning a WhatsApp message ID.");
        return new WhatsAppSendResult(messageId);
    }

    public void Dispose()
    {
        if (ownsHttpClient) httpClient.Dispose();
    }
}
