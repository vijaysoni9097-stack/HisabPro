using System.Runtime.InteropServices;
using System.Text;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Infrastructure.Sync;

public interface ISyncSecretStore
{
    string? Read();
    void Write(string secret);
    // Platform stores can reject a background update without affecting saved pairing.
    void WriteWithoutUserInteraction(string secret) => Write(secret);
    void Delete();
}

public sealed class SyncCredentialAccessException() : InvalidOperationException(
    "Saved sync settings are unavailable. Open Sync devices and choose Reconnect.");

// Platform hosts replace this with Android Keystore or iOS Keychain.
public sealed class DesktopSyncSecretStore : ISyncSecretStore
{
    private MacSyncSecretStore MacStore => new(LocalDatabase.GetApplicationDataDirectory());
    private string WindowsPath => Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "sync-credential.protected");
    public string? Read()
    {
        if (OperatingSystem.IsMacOS()) return MacStore.Read();
        if (OperatingSystem.IsWindows()) return File.Exists(WindowsPath) ? Encoding.UTF8.GetString(WindowsProtect(File.ReadAllBytes(WindowsPath), false)) : null;
        return null;
    }
    public void Write(string secret)
    {
        if (OperatingSystem.IsMacOS()) { MacStore.Write(secret); return; }
        if (OperatingSystem.IsWindows()) { File.WriteAllBytes(WindowsPath, WindowsProtect(Encoding.UTF8.GetBytes(secret), true)); return; }
        throw new PlatformNotSupportedException("Secure pairing storage is available on macOS, Windows, Android and iPhone.");
    }
    public void WriteWithoutUserInteraction(string secret) => Write(secret);
    public void Delete()
    {
        if (OperatingSystem.IsMacOS()) MacStore.Delete();
        if (OperatingSystem.IsWindows()) File.Delete(WindowsPath);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr pointer);
    internal static byte[] WindowsProtect(byte[] bytes, bool protect)
    {
        var input = new Blob { Size=bytes.Length, Data=Marshal.AllocHGlobal(bytes.Length) };
        try
        {
            Marshal.Copy(bytes,0,input.Data,bytes.Length);
            Blob output;
            var success = protect ? CryptProtectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output)
                : CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);
            if (!success) throw new InvalidOperationException("Could not access secure pairing storage.");
            try { var result=new byte[output.Size];Marshal.Copy(output.Data,result,0,result.Length);return result; }
            finally { LocalFree(output.Data); }
        }
        finally { Marshal.FreeHGlobal(input.Data); }
    }
}
