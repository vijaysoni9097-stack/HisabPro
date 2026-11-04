using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Infrastructure.Messaging;

public sealed record WhatsAppCreditMessage(
    string RecipientPhoneNumber,
    string CustomerName,
    string InvoiceNumber,
    decimal InvoiceTotal,
    decimal AmountPaid,
    decimal AmountDue);

public sealed record WhatsAppSendResult(string MessageId);

public sealed class WhatsAppCloudApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient httpClient;
    private readonly bool ownsHttpClient;

    public WhatsAppCloudApiClient(HttpClient? httpClient = null)
    {
        this.httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        ownsHttpClient = httpClient is null;
    }

    public async Task<WhatsAppSendResult> SendCreditMessageAsync(
        WhatsAppIntegrationSettings settings,
        WhatsAppCreditMessage message,
        CancellationToken cancellationToken = default)
    {
        ValidateSettings(settings);
        var recipient = WhatsAppMessageLink.NormalizePhoneNumber(message.RecipientPhoneNumber);
        var endpoint = new Uri(
            $"https://graph.facebook.com/{settings.GraphApiVersion}/{Uri.EscapeDataString(settings.PhoneNumberId)}/messages");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.AccessToken);
        request.Content = new StringContent(
            JsonSerializer.Serialize(new
            {
                messaging_product = "whatsapp",
                recipient_type = "individual",
                to = recipient,
                type = "template",
                template = new
                {
                    name = settings.TemplateName,
                    language = new { code = settings.LanguageCode },
                    components = new[]
                    {
                        new
                        {
                            type = "body",
                            parameters = new[]
                            {
                                TextParameter(message.CustomerName),
                                TextParameter(message.InvoiceNumber),
                                TextParameter(FormatAmount(message.InvoiceTotal)),
                                TextParameter(FormatAmount(message.AmountPaid)),
                                TextParameter(FormatAmount(message.AmountDue))
                            }
                        }
                    }
                }
            }, JsonOptions),
            Encoding.UTF8,
            "application/json");

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(responseBody);
        if (!response.IsSuccessStatusCode)
        {
            var detail = document.RootElement.GetPropertyOrDefault("error")
                .GetPropertyOrDefault("message")
                .GetStringOrNull();
            throw new HttpRequestException(string.IsNullOrWhiteSpace(detail)
                ? $"WhatsApp returned HTTP {(int)response.StatusCode}."
                : $"WhatsApp could not send the notification: {detail}");
        }

        var messages = document.RootElement.GetPropertyOrDefault("messages");
        var messageId = messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0
            ? messages[0].GetPropertyOrDefault("id").GetStringOrNull()
            : null;
        if (string.IsNullOrWhiteSpace(messageId))
        {
            throw new InvalidDataException("WhatsApp accepted the request but did not return a message ID.");
        }

        return new WhatsAppSendResult(messageId);
    }

    public static void ValidateSettings(WhatsAppIntegrationSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.PhoneNumberId) ||
            string.IsNullOrWhiteSpace(settings.AccessToken) ||
            string.IsNullOrWhiteSpace(settings.TemplateName) ||
            string.IsNullOrWhiteSpace(settings.LanguageCode))
        {
            throw new InvalidOperationException(
                "Configure the WhatsApp phone number ID, access token, approved template name, and language in System settings.");
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(settings.GraphApiVersion, @"^v\d+\.\d+$"))
        {
            throw new InvalidOperationException("WhatsApp Graph API version must use the format vNN.N.");
        }
    }

    public void Dispose()
    {
        if (ownsHttpClient)
        {
            httpClient.Dispose();
        }
    }

    private static object TextParameter(string text) => new { type = "text", text };

    private static string FormatAmount(decimal amount) =>
        amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}

internal static class WhatsAppJsonExtensions
{
    public static JsonElement GetPropertyOrDefault(this JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var property)
            ? property
            : default;

    public static string? GetStringOrNull(this JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : null;
}
