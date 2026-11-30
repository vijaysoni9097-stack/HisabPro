using System.Security.Cryptography;
using HisabPro.Infrastructure.Licensing;
using Xunit;
namespace HisabPro.Core.Tests;
public class UniversalLicenseTests
{
    [Theory]
    [InlineData("hisabpro",true)]
    [InlineData("karivo",false)]
    [InlineData("pharma-erp",false)]
    [InlineData(null,true)]
    public void ProductAndComputerAreVerified(string? product,bool expected)
    {
        using var rsa=RSA.Create(2048);
        var installation=Guid.NewGuid().ToString("N");var device=new string('a',64);
        var payload=new LicensePayload("license",Guid.NewGuid().ToString("N"),"QA Customer",installation,DateTime.UtcNow,DateTime.UtcNow.AddYears(1),DeviceId:device,ProductId:product);
        var json=LicenseService.Serialize(LicenseService.Sign(payload,rsa.ExportPkcs8PrivateKeyPem()));
        Assert.Equal(expected,LicenseService.ValidateForDevice(json,installation,device,verificationKeyPem:rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        Assert.False(LicenseService.ValidateForDevice(json,installation,new string('b',64),verificationKeyPem:rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }
    [Fact]
    public void RevocationCannotBeImportedAsAnOrdinaryLicence()
    {
        using var rsa=RSA.Create(2048);var installation=Guid.NewGuid().ToString("N");
        var payload=new LicensePayload("revocation",Guid.NewGuid().ToString("N"),"QA",installation,DateTime.UtcNow,DateTime.UtcNow.AddYears(1),DeviceId:new string('a',64),ProductId:"hisabpro");
        var json=LicenseService.Serialize(LicenseService.Sign(payload,rsa.ExportPkcs8PrivateKeyPem()));
        Assert.False(LicenseService.Validate(json,installation,verificationKeyPem:rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        Assert.True(LicenseService.Validate(json,installation,verificationKeyPem:rsa.ExportSubjectPublicKeyInfoPem(),allowRevocation:true).IsSignatureValid);
    }
}
