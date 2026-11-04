using HisabPro.Infrastructure.Messaging;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class WhatsAppMessageLinkTests
{
    [Fact]
    public void CreatesPrefilledCreditMessageLinkForInternationalNumber()
    {
        var uri = WhatsAppMessageLink.CreateCreditMessageUri(new WhatsAppCreditMessage(
            "+91 98765-43210",
            "Asha & Sons",
            "HP-2026-000001",
            1180.50m,
            200m,
            980.50m));

        Assert.Equal("https", uri.Scheme);
        Assert.Equal("wa.me", uri.Host);
        Assert.Equal("/919876543210", uri.AbsolutePath);
        var query = Uri.UnescapeDataString(uri.Query);
        Assert.Contains("Hello Asha & Sons", query, StringComparison.Ordinal);
        Assert.Contains("HP-2026-000001", query, StringComparison.Ordinal);
        Assert.Contains("Invoice total: INR 1180.50", query, StringComparison.Ordinal);
        Assert.Contains("Paid: INR 200.00", query, StringComparison.Ordinal);
        Assert.Contains("Balance due: INR 980.50", query, StringComparison.Ordinal);
    }

    [Fact]
    public void RequiresCountryCallingCode()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            WhatsAppMessageLink.CreateCreditMessageUri(new WhatsAppCreditMessage(
                "9876543210", "Asha", "HP-1", 100m, 0m, 100m)));

        Assert.Contains("starting with +", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsInternationalPhoneNumbersOutsideSupportedLength()
    {
        Assert.Throws<InvalidOperationException>(() =>
            WhatsAppMessageLink.CreateCreditMessageUri(new WhatsAppCreditMessage(
                "+12345", "Asha", "HP-1", 100m, 0m, 100m)));
    }
}
