using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace HisabPro.Infrastructure.Licensing;

public static class WindowsDeviceIdentity
{
    public static string GetDeviceId()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Computer activation is available on Windows.");
        using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = registry.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        if (key?.GetValue("MachineGuid") is not string value || !Guid.TryParse(value, out var machine))
            throw new InvalidOperationException("Windows could not identify this computer. Contact HisabERP support.");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"HisabPro/windows-device/v1/{machine:N}")));
    }
}
