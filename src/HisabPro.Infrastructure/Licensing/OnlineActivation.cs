using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HisabPro.Infrastructure.Licensing;

public sealed record ActivationOffer(string ActivationId, string ServerUrl, string ActivationPath = "/v1/activate")
{
    public Uri Validate()
    {
        if (!Guid.TryParseExact(ActivationId, "N", out _))
            throw new InvalidOperationException("The installer activation reference is invalid. Contact HisabPro support.");
        if (!Uri.TryCreate(ServerUrl, UriKind.Absolute, out var server) ||
            server.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(server.UserInfo) ||
            !string.IsNullOrEmpty(server.Query) || !string.IsNullOrEmpty(server.Fragment) ||
            server.AbsolutePath != "/")
            throw new InvalidOperationException("Activation requires a valid HTTPS server address without a path.");
        if (ActivationPath is not ("/v1/activate" or "/api/hisabpro/activate"))
            throw new InvalidOperationException("The installer activation endpoint is invalid.");
        return server;
    }

    public static ActivationOffer? LoadEmbedded()
    {
        using var stream = typeof(ActivationOffer).Assembly.GetManifestResourceStream("HisabPro.activation.json");
        if (stream is null) return null;
        var offer = JsonSerializer.Deserialize<ActivationOffer>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("The installer activation configuration is missing.");
        offer.Validate();
        return offer;
    }
}

public sealed record ActivationRequest(string ActivationId, string Code, string InstallationId, string DeviceId)
{
    public static bool IsFiveDigitCode(string? code) => code is { Length: 5 } && code[0] is >= '1' and <= '9' &&
        code.All(c => c is >= '0' and <= '9');

    public bool IsValid => Guid.TryParseExact(ActivationId, "N", out _) && IsFiveDigitCode(Code) &&
        Guid.TryParseExact(InstallationId, "N", out _) && DeviceId is { Length: 64 } &&
        DeviceId.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

public sealed record ActivationResponse(string? LicenseJson, string Message);

public sealed class ActivationClient(HttpClient http, string? verificationKeyPem = null)
{
    public async Task<string> RedeemAsync(ActivationOffer offer, string code, string installationId,
        string deviceId, CancellationToken cancellationToken = default)
    {
        var server = offer.Validate();
        var request = new ActivationRequest(offer.ActivationId, code, installationId, deviceId);
        if (!request.IsValid) throw new InvalidOperationException("Enter the five-digit activation code supplied with this installer.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, new Uri(server, offer.ActivationPath))
        {
            Content = JsonContent.Create(request)
        };
        using var response = await http.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var message = response.StatusCode switch
            {
                HttpStatusCode.Conflict => "This activation code has already been used on another computer. Contact HisabPro support for a new code.",
                HttpStatusCode.TooManyRequests => "Too many activation attempts. Please wait 15 minutes and try again, or contact HisabPro support.",
                HttpStatusCode.Gone => "This activation code has expired or is disabled. Contact HisabPro support for a new code.",
                HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound => "The activation code is incorrect or does not match this installer.",
                _ => "The activation service is unavailable. Please try again later."
            };
            throw new InvalidOperationException(message);
        }
        if (response.Content.Headers.ContentLength > 32768)
            throw new InvalidOperationException("The activation service returned an invalid license.");
        await using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var limited = new MemoryStream();
        var buffer = new byte[4096];
        int length;
        while ((length = await body.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (limited.Length + length > 32768) throw new InvalidOperationException("The activation service returned an invalid license.");
            limited.Write(buffer, 0, length);
        }
        var result = JsonSerializer.Deserialize<ActivationResponse>(limited.ToArray(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var json = result?.LicenseJson ?? throw new InvalidOperationException("The activation service returned no license.");
        var validation = LicenseService.ValidateForDevice(json, installationId, deviceId, verificationKeyPem: verificationKeyPem);
        if (!validation.IsSignatureValid || validation.IsExpired || validation.Payload?.Kind != "license" ||
            validation.Payload.DeviceId != deviceId || validation.Payload.LicenseId != offer.ActivationId)
            throw new InvalidOperationException("The activation service returned a license that cannot activate this computer.");
        return json;
    }
}

public static class WindowsActivation
{
    public static bool IsActivated => LicenseService.GetCurrentValidation() is { IsSignatureValid: true, Payload.Kind: "license" };

    public static async Task ActivateAsync(ActivationOffer offer, string code, CancellationToken cancellationToken = default)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler);
        var license = await new ActivationClient(http).RedeemAsync(offer, code, LicenseService.InstallationId,
            WindowsDeviceIdentity.GetDeviceId(), cancellationToken).ConfigureAwait(false);
        var validation = LicenseService.ImportLicenseJson(license);
        if (!validation.IsSignatureValid || validation.IsExpired) throw new InvalidOperationException(validation.Message);
    }
}
