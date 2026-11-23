using System.Runtime.InteropServices;
using System.Text;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Infrastructure.Sync;

public interface ISyncSecretStore
{
    string? Read();
    void Write(string secret);
    // Mobile secure stores do not display macOS-style authorization dialogs.
    void WriteWithoutUserInteraction(string secret) => Write(secret);
    void Delete();
}

public sealed class SyncCredentialAccessException() : InvalidOperationException(
    "Sync needs Keychain access. Open Sync devices and choose Reconnect to authorize it.");

// Platform hosts replace this with Android Keystore or iOS Keychain.
public sealed class DesktopSyncSecretStore : ISyncSecretStore
{
    private const string Service = "com.engineersquare.hisabpro.sync";
    private string WindowsPath => Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "sync-credential.protected");
    public string? Read()
    {
        if (OperatingSystem.IsMacOS()) return Keychain.Read();
        if (OperatingSystem.IsWindows()) return File.Exists(WindowsPath) ? Encoding.UTF8.GetString(WindowsProtect(File.ReadAllBytes(WindowsPath), false)) : null;
        return null;
    }
    public void Write(string secret)
    {
        if (OperatingSystem.IsMacOS()) { Keychain.Write(secret); return; }
        if (OperatingSystem.IsWindows()) { File.WriteAllBytes(WindowsPath, WindowsProtect(Encoding.UTF8.GetBytes(secret), true)); return; }
        throw new PlatformNotSupportedException("Secure pairing storage is available on macOS, Windows, Android and iPhone.");
    }
    public void WriteWithoutUserInteraction(string secret)
    {
        if (OperatingSystem.IsMacOS()) { Keychain.Write(secret, allowUserInteraction: false); return; }
        Write(secret);
    }
    public void Delete()
    {
        if (OperatingSystem.IsMacOS()) Keychain.Delete();
        if (OperatingSystem.IsWindows()) File.Delete(WindowsPath);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr pointer);
    private static byte[] WindowsProtect(byte[] bytes, bool protect)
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
    private static class Keychain
    {
        private const string Security="/System/Library/Frameworks/Security.framework/Security";
        private const string CoreFoundation="/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private static readonly IntPtr library=NativeLibrary.Load(Security);
        private static IntPtr Constant(string name)=>Marshal.ReadIntPtr(NativeLibrary.GetExport(library,name));
        [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator,string text,uint encoding);
        [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryCreate(IntPtr allocator,IntPtr[] keys,IntPtr[] values,nint count,IntPtr keyCallbacks,IntPtr valueCallbacks);
        [DllImport(CoreFoundation)] private static extern IntPtr CFDataCreate(IntPtr allocator,byte[] bytes,nint length);
        [DllImport(CoreFoundation)] private static extern nint CFDataGetLength(IntPtr data);
        [DllImport(CoreFoundation)] private static extern IntPtr CFDataGetBytePtr(IntPtr data);
        [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
        [DllImport(Security)] private static extern int SecItemCopyMatching(IntPtr query,out IntPtr result);
        [DllImport(Security)] private static extern int SecItemAdd(IntPtr query,IntPtr result);
        [DllImport(Security)] private static extern int SecItemDelete(IntPtr query);
        [DllImport(Security)] private static extern int SecItemUpdate(IntPtr query,IntPtr attributes);
        private static T WithQuery<T>(Func<IntPtr,T> action, bool read=false, bool allowUserInteraction=true)
        {
            var service=CFStringCreateWithCString(IntPtr.Zero,Service,0x08000100);
            var account=CFStringCreateWithCString(IntPtr.Zero,Environment.UserName,0x08000100);
            IntPtr query=IntPtr.Zero;
            try
            {
                var keys=new List<IntPtr>{Constant("kSecClass"),Constant("kSecAttrService"),Constant("kSecAttrAccount")};
                var values=new List<IntPtr>{Constant("kSecClassGenericPassword"),service,account};
                if(read) { keys.Add(Constant("kSecReturnData")); values.Add(Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation),"kCFBooleanTrue"))); }
                if (!allowUserInteraction)
                {
                    keys.Add(Constant("kSecUseAuthenticationUI"));
                    values.Add(Constant("kSecUseAuthenticationUIFail"));
                }
                query=CFDictionaryCreate(IntPtr.Zero,keys.ToArray(),values.ToArray(),keys.Count,IntPtr.Zero,IntPtr.Zero);
                return action(query);
            }
            finally { if(query!=IntPtr.Zero) CFRelease(query);CFRelease(service);CFRelease(account); }
        }
        public static string? Read()=>WithQuery(query=>
        {
            var status=SecItemCopyMatching(query,out var result);
            if(status==-25300)return null;
            if(status!=0)throw new InvalidOperationException("Unlock macOS Keychain to reconnect this device.");
            try {var bytes=new byte[(int)CFDataGetLength(result)];Marshal.Copy(CFDataGetBytePtr(result),bytes,0,bytes.Length);return Encoding.UTF8.GetString(bytes);}
            finally {CFRelease(result);}
        },true);
        public static void Write(string secret, bool allowUserInteraction=true)=>WithQuery(query=>
        {
            var bytes=Encoding.UTF8.GetBytes(secret);var data=CFDataCreate(IntPtr.Zero,bytes,bytes.Length);
            var attributes=CFDictionaryCreate(IntPtr.Zero,[Constant("kSecValueData")],[data],1,IntPtr.Zero,IntPtr.Zero);
            try
            {
                var status=SecItemUpdate(query,attributes);
                if(status==-25300)
                {
                    // Add requires the identity and data in one dictionary.
                    return WithAdd(data, allowUserInteraction);
                }
                if(status!=0 && !allowUserInteraction) throw new SyncCredentialAccessException();
                if(status!=0)throw new InvalidOperationException("Could not save the pairing key to macOS Keychain.");
                return 0;
            }
            finally {CFRelease(attributes);CFRelease(data);}
        }, allowUserInteraction: allowUserInteraction);
        private static int WithAdd(IntPtr data, bool allowUserInteraction)
        {
            var service=CFStringCreateWithCString(IntPtr.Zero,Service,0x08000100);
            var account=CFStringCreateWithCString(IntPtr.Zero,Environment.UserName,0x08000100);
            var keys = new List<IntPtr> { Constant("kSecClass"), Constant("kSecAttrService"), Constant("kSecAttrAccount"), Constant("kSecValueData") };
            var values = new List<IntPtr> { Constant("kSecClassGenericPassword"), service, account, data };
            if (!allowUserInteraction)
            {
                keys.Add(Constant("kSecUseAuthenticationUI"));
                values.Add(Constant("kSecUseAuthenticationUIFail"));
            }
            var query=CFDictionaryCreate(IntPtr.Zero,keys.ToArray(),values.ToArray(),keys.Count,IntPtr.Zero,IntPtr.Zero);
            try
            {
                var status=SecItemAdd(query,IntPtr.Zero);
                if(status!=0 && !allowUserInteraction) throw new SyncCredentialAccessException();
                if(status!=0)throw new InvalidOperationException("Could not save pairing credentials.");
                return 0;
            }
            finally {CFRelease(query);CFRelease(service);CFRelease(account);}
        }
        public static void Delete()=>WithQuery(query=>{var status=SecItemDelete(query);if(status!=0&&status!=-25300)throw new InvalidOperationException("Could not remove pairing credentials.");return 0;});
    }
}
