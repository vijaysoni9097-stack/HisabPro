using Foundation;
using HisabPro.Infrastructure.Sync;
using Security;
namespace HisabPro.iOS;
public sealed class IosSyncSecretStore:ISyncSecretStore
{
    private static SecRecord Query()=>new(SecKind.GenericPassword){Service="com.engineersquare.hisabpro.sync",Account="paired-business",Synchronizable=false};
    public string? Read()
    {
        using var query=Query();using var record=SecKeyChain.QueryAsRecord(query,out var result);
        if(result==SecStatusCode.ItemNotFound)return null;
        if(result!=SecStatusCode.Success)throw new InvalidOperationException("Unlock this iPhone to reconnect to your business.");
        return record?.ValueData?.ToString();
    }
    public void Write(string secret)
    {
        using var query=Query();
        using var data=new SecRecord(SecKind.GenericPassword){ValueData=NSData.FromString(secret),Accessible=SecAccessible.AfterFirstUnlockThisDeviceOnly};
        var result=SecKeyChain.Update(query,data);
        if(result==SecStatusCode.ItemNotFound){query.ValueData=NSData.FromString(secret);query.Accessible=SecAccessible.AfterFirstUnlockThisDeviceOnly;result=SecKeyChain.Add(query);}
        if(result!=SecStatusCode.Success)throw new InvalidOperationException("Could not securely save the pairing key.");
    }
    public void Delete(){using var query=Query();var result=SecKeyChain.Remove(query);if(result!=SecStatusCode.Success&&result!=SecStatusCode.ItemNotFound)throw new InvalidOperationException("Could not remove the pairing key.");}
}
