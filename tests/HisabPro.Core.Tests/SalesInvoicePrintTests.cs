using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Business;
using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.UI.Printing;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class SalesInvoicePrintTests
{
    [Fact]
    public void PrintDocumentIncludesInvoiceTotalsAndEscapesBusinessAndCustomerText()
    {
        var invoice = new SalesInvoice
        {
            InvoiceNumber = "INV-<1>",
            IssuedAtUtc = new DateTime(2026, 12, 12, 8, 30, 0, DateTimeKind.Utc),
            CustomerName = "<script>alert('customer')</script>",
            CustomerPhoneNumber = "+919876543210",
            CustomerGstin = "27ABCDE1234F1Z5",
            SellerStateCode = "27",
            PlaceOfSupplyStateCode = "27",
            PaymentMode = "Cash",
            TaxableAmount = 100,
            DiscountAmount = 10,
            CgstAmount = 8.1m,
            SgstAmount = 8.1m,
            GrandTotal = 116.2m,
            AmountPaid = 100
        };
        invoice.Lines.Add(new SalesInvoiceLine
        {
            ItemName = "<b>Medicine</b>",
            UnitCode = "pack",
            HsnSac = "3004",
            Quantity = 2,
            UnitPrice = 50,
            DiscountPercent = 10,
            GstRatePercent = 18,
            TaxableAmount = 90,
            CgstAmount = 8.1m,
            SgstAmount = 8.1m,
            LineTotal = 106.2m
        });
        var business = new BusinessConfiguration
        {
            BusinessName = "<b>Store & Co</b>",
            AddressLine1 = "1 Main Street",
            City = "Mumbai",
            State = "Maharashtra",
            PostalCode = "400001",
            Gstin = "27STORE1234F1Z5",
            PhoneNumber = "9876543210"
        };
        var details = new SalesInvoiceDetailsViewModel(
            invoice, [], new RelayCommand(() => { }), businessConfiguration: business);

        var html = SalesInvoicePrintService.RenderHtml(details);

        Assert.Contains("INV-&lt;1&gt;", html);
        Assert.Contains("&lt;b&gt;Store &amp; Co&lt;/b&gt;", html);
        Assert.Contains("&lt;script&gt;alert(&#x27;customer&#x27;)&lt;/script&gt;", html);
        Assert.Contains("&lt;b&gt;Medicine&lt;/b&gt;", html);
        Assert.Contains("27STORE1234F1Z5", html);
        Assert.Contains("₹116.20", html);
        Assert.Contains("₹16.20", html);
        Assert.Contains("window.print()", html);
        Assert.DoesNotContain("<script>alert('customer')</script>", html);
    }
}
