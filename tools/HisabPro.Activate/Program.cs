using System.Text.Json;
using HisabPro.Infrastructure.Licensing;

// Setup passes a temporary input file, keeping the activation code out of
// process command lines and setup logs. No operator credentials are shipped.
if (args is ["--check"])
{
    try { return WindowsActivation.IsActivated ? 0 : 1; }
    catch { return 1; }
}
if (args is not ["--activate-file", _, "--result-file", _]) return 2;
string message;
var exitCode = 1;
try
{
    var code = (await File.ReadAllTextAsync(args[1])).Trim();
    File.Delete(args[1]);
    var offer = ActivationOffer.LoadEmbedded() ?? throw new InvalidOperationException("This installer has no activation configuration. Contact HisabPro support.");
    await WindowsActivation.ActivateAsync(offer, code);
    message = "This computer is activated. You can continue installing HisabPro.";
    exitCode = 0;
}
catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
{
    message = "Connect this computer to the internet and try again. If activation was interrupted, the same code can be retried on this computer.";
}
catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException)
{
    message = exception.Message;
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or System.Security.Cryptography.CryptographicException or System.Security.SecurityException)
{
    message = "HisabPro could not save or verify activation. Check file permissions or contact support.";
}
await File.WriteAllTextAsync(args[3], message);
return exitCode;
