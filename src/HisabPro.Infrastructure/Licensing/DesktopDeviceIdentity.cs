using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
namespace HisabPro.Infrastructure.Licensing;
public static class DesktopDeviceIdentity
{
    private static string? cached;
    public static string GetDeviceId()
    {
        if (cached is not null) return cached;
        if (OperatingSystem.IsWindows()) return cached = WindowsDeviceIdentity.GetDeviceId();
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Register on Windows or macOS.");
        using var process = Process.Start(new ProcessStartInfo("/usr/sbin/ioreg")
        {
            ArgumentList = { "-rd1", "-c", "IOPlatformExpertDevice" },
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        }) ?? throw new InvalidOperationException("The computer identity could not be read.");
        var output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(5000)) { process.Kill(); throw new InvalidOperationException("The computer identity timed out."); }
        var match = Regex.Match(output, "\"IOPlatformUUID\"\\s*=\\s*\"([A-Fa-f0-9-]+)\"");
        if (!match.Success || !Guid.TryParse(match.Groups[1].Value, out var machine))
            throw new InvalidOperationException("macOS could not identify this computer. Contact support.");
        return cached = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"HisabPro/macos-device/v1/{machine:N}")));
    }
}
