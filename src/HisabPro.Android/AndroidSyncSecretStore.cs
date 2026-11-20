using Android.Content;
using Android.Security.Keystore;
using HisabPro.Infrastructure.Sync;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using System.Text;
namespace HisabPro.Android;
public sealed class AndroidSyncSecretStore(Context context):ISyncSecretStore
{
    private const string Alias="HisabPro.Sync.Pairing";
    private string FilePath=>Path.Combine(context.FilesDir!.AbsolutePath,"sync-credential.enc");
    private IKey GetKey()
    {
        using var store=KeyStore.GetInstance("AndroidKeyStore")!;store.Load(null);
        if(store.ContainsAlias(Alias))return store.GetKey(Alias,null)!;
        using var generator=KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes,"AndroidKeyStore")!;
        using var spec=new KeyGenParameterSpec.Builder(Alias,KeyStorePurpose.Encrypt|KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm).SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone).SetKeySize(256).Build();
        generator.Init(spec);return generator.GenerateKey()!;
    }
    public string? Read()
    {
        if(!File.Exists(FilePath))return null;
        var bytes=File.ReadAllBytes(FilePath);
        using var cipher=Cipher.GetInstance("AES/GCM/NoPadding")!;
        using var spec=new GCMParameterSpec(128,bytes[..12]);
        cipher.Init(CipherMode.DecryptMode,GetKey(),spec);
        return Encoding.UTF8.GetString(cipher.DoFinal(bytes[12..])!);
    }
    public void Write(string secret)
    {
        using var cipher=Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(CipherMode.EncryptMode,GetKey());
        var bytes=cipher.DoFinal(Encoding.UTF8.GetBytes(secret))!;
        File.WriteAllBytes(FilePath,cipher.GetIV()!.Concat(bytes).ToArray());
    }
    public void Delete()=>File.Delete(FilePath);
}
