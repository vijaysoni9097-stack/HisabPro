using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Business;
using HisabPro.Core.Sales;
using HisabPro.UI.Printing;

namespace HisabPro.Desktop.ViewModels;

public sealed record InvoiceItemDetails(string ItemName, string UnitCode, string? HsnSac, decimal Quantity,
    decimal UnitPrice, decimal DiscountPercent, decimal GstRatePercent, decimal TaxableAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount, decimal LineTotal)
{
    public string HsnLabel => string.IsNullOrWhiteSpace(HsnSac) ? "HSN / SAC not recorded" : $"HSN / SAC {HsnSac}";
    public string QuantityAndRate => $"{Quantity:0.####} {UnitCode} × {MoneyText.Rate(UnitPrice)}";
    public bool HasCharges => DiscountPercent > 0 || GstRatePercent > 0;
    public bool HasMoreDetails => HasCharges || !string.IsNullOrWhiteSpace(HsnSac);
    public string ChargesSummary => string.Join(" · ", new[]
    {
        DiscountPercent > 0 ? $"{DiscountPercent:0.###}% discount" : null,
        GstRatePercent > 0 ? $"GST {GstRatePercent:0.###}%" : null
    }.Where(text => text is not null));
}

public sealed record InvoicePaymentDetails(string Reference, DateTime? AppliedAtUtc, string PaymentMode,
    decimal Amount, string Description)
{
    public bool IsCustomerCredit { get; init; }
    public decimal DisplayAmount => IsCustomerCredit ? -Amount : Amount;
    public string? RelatedInvoiceNumber { get; init; }
    public ICommand? OpenInvoiceCommand { get; init; }
    public bool HasRelatedInvoice => OpenInvoiceCommand is not null;
    public string RelatedInvoiceLabel => $"Open bill {RelatedInvoiceNumber}";
    public string Explanation { get; init; } = Description;
    public string PaymentTitle => IsCustomerCredit ? "Customer credit used" : PaymentMode == "Credit" ? "Payment recorded with bill" : $"{PaymentMode} payment";
    public string DateLabel => AppliedAtUtc is DateTime date
        ? date.ToLocalTime().ToString("dd MMM yyyy HH:mm") : "Recorded with original invoice";
}

public sealed record InvoiceAdjustmentDetails(string InvoiceNumber, DateTime AppliedAtUtc, string Reference,
    decimal Amount, string Description, ICommand OpenInvoiceCommand)
{
    public decimal DisplayAmount => -Amount;
    public string DateLabel => AppliedAtUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm");
    public string InvoiceLabel => $"Open bill {InvoiceNumber}";
    public string Explanation { get; init; } = Description;
}

public sealed partial class SalesInvoiceDetailsViewModel : ObservableObject
{
    [ObservableProperty] private string printStatusMessage = string.Empty;
    public int Id { get; }
    public string InvoiceNumber { get; }
    public string CustomerName { get; }
    public string PhoneNumber { get; }
    public string CustomerGstin { get; }
    public string SellerStateCode { get; }
    public string PlaceOfSupplyStateCode { get; }
    public string InvoiceDate { get; }
    public string ClearanceLabel { get; }
    public string PriceBasis { get; }
    public string PaymentMode { get; }
    public string PaymentMethodLabel => PaymentMode == "Credit" ? "Pay later" : PaymentMode;
    public decimal TaxableAmount { get; }
    public decimal DiscountAmount { get; }
    public decimal CgstAmount { get; }
    public decimal SgstAmount { get; }
    public decimal IgstAmount { get; }
    public decimal TotalGst => CgstAmount + SgstAmount + IgstAmount;
    public decimal GrandTotal { get; }
    public decimal AmountPaid { get; }
    public decimal CreditApplied { get; }
    public decimal CreditDeduction => -CreditApplied;
    public decimal AmountAfterCredit => Math.Max(0, GrandTotal - CreditApplied);
    public decimal OtherPaymentsApplied => Math.Max(0, AmountPaid - CreditApplied);
    public decimal PaymentDeduction => -OtherPaymentsApplied;
    public bool HasCreditApplied => CreditApplied > 0;
    public decimal CreditCreated { get; }
    public decimal CreditCreatedBalance => -CreditCreated;
    public decimal CreditUsedElsewhere { get; }
    public decimal CreditRemaining { get; }
    public decimal CreditBalance => -CreditRemaining;
    public bool HasCreditCreated => CreditCreated > 0;
    public decimal CurrentCustomerCredit { get; }
    public decimal CurrentCustomerCreditBalance => -CurrentCustomerCredit;
    public bool HasCurrentCustomerCredit => CurrentCustomerCredit > 0;
    public bool ShowCurrentCustomerCredit => HasCurrentCustomerCredit && CurrentCustomerCredit != CreditRemaining;
    public string PaymentSummary => BalanceDue > 0
        ? $"{MoneyText.Format(AmountPaid)} paid so far. {MoneyText.Format(BalanceDue)} still to pay."
        : CreditApplied > 0 && OtherPaymentsApplied == 0 ? "This bill was paid using customer credit."
        : CreditApplied > 0 ? $"Paid with {MoneyText.Format(CreditApplied)} customer credit and {MoneyText.Format(OtherPaymentsApplied)} payment."
        : "This bill is fully paid.";
    public string PaymentDateSummary => ClearanceLabel.StartsWith("Cleared ", StringComparison.Ordinal)
        ? "Paid on " + ClearanceLabel[8..] : BalanceDue > 0 ? "Payment pending" : "Payment date not recorded";
    public string CreditExplanation => $"{MoneyText.Format(CreditCreated)} extra money was kept for the customer's next purchase.";
    public decimal BalanceDue => Math.Max(0, GrandTotal - AmountPaid);
    public string PaymentStatus => BalanceDue == 0 ? "Paid" : AmountPaid > 0 ? "Partially paid" : "Unpaid";
    public string BusinessName { get; }
    public string TradeName { get; }
    public string BusinessAddress { get; }
    public string BusinessGstin { get; }
    public string BusinessPhone { get; }
    public string BusinessEmail { get; }
    public string BusinessDisplayName => string.IsNullOrWhiteSpace(TradeName) ? BusinessName : TradeName;
    public bool HasPrintStatusMessage => !string.IsNullOrWhiteSpace(PrintStatusMessage);
    public IReadOnlyList<InvoiceItemDetails> Items { get; }
    public IReadOnlyList<InvoicePaymentDetails> Payments { get; }
    public IReadOnlyList<InvoiceAdjustmentDetails> OtherInvoiceAdjustments { get; }
    public bool HasOtherInvoiceAdjustments => OtherInvoiceAdjustments.Count > 0;
    public bool HasItems => Items.Count > 0;
    public bool HasPayments => Payments.Count > 0;
    public ICommand CloseCommand { get; }

    public SalesInvoiceDetailsViewModel(SalesInvoice invoice, IReadOnlyList<CustomerPaymentAllocation> allocations, ICommand closeCommand,
        IReadOnlyList<CustomerPayment>? sourcePayments = null, Func<int, ICommand>? openInvoice = null, decimal currentCustomerCredit = 0,
        BusinessConfiguration? businessConfiguration = null)
    {
        Id = invoice.Id;
        InvoiceNumber = invoice.InvoiceNumber;
        CustomerName = invoice.CustomerName;
        PhoneNumber = Recorded(invoice.CustomerPhoneNumber);
        CustomerGstin = Recorded(invoice.CustomerGstin);
        SellerStateCode = Recorded(invoice.SellerStateCode);
        PlaceOfSupplyStateCode = Recorded(invoice.PlaceOfSupplyStateCode);
        InvoiceDate = invoice.IssuedAtUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm");
        ClearanceLabel = invoice.SettledAtUtc is DateTime cleared
            ? $"Cleared {cleared.ToLocalTime():dd MMM yyyy HH:mm}"
            : invoice.AmountPaid < invoice.GrandTotal ? "Not yet cleared" : "Clearance date not recorded";
        PriceBasis = invoice.PricesIncludeGst ? "Item prices include GST" : "Item prices exclude GST";
        PaymentMode = invoice.PaymentMode;
        BusinessName = businessConfiguration?.BusinessName ?? string.Empty;
        TradeName = businessConfiguration?.TradeName ?? string.Empty;
        BusinessAddress = string.Join(", ", new[]
        {
            businessConfiguration?.AddressLine1, businessConfiguration?.AddressLine2,
            businessConfiguration?.City, businessConfiguration?.State, businessConfiguration?.PostalCode
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        BusinessGstin = businessConfiguration?.Gstin ?? string.Empty;
        BusinessPhone = businessConfiguration?.PhoneNumber ?? string.Empty;
        BusinessEmail = businessConfiguration?.EmailAddress ?? string.Empty;
        TaxableAmount = invoice.TaxableAmount;
        DiscountAmount = invoice.DiscountAmount;
        CgstAmount = invoice.CgstAmount;
        SgstAmount = invoice.SgstAmount;
        IgstAmount = invoice.IgstAmount;
        GrandTotal = invoice.GrandTotal;
        AmountPaid = invoice.AmountPaid;
        CloseCommand = closeCommand;
        CurrentCustomerCredit = currentCustomerCredit;
        Items = invoice.Lines.OrderBy(line => line.Id).Select(line => new InvoiceItemDetails(line.ItemName, line.UnitCode,
            line.HsnSac, line.Quantity, line.UnitPrice, line.DiscountPercent, line.GstRatePercent, line.TaxableAmount,
            line.CgstAmount, line.SgstAmount, line.IgstAmount, line.LineTotal)).ToList().AsReadOnly();

        var payments = new List<InvoicePaymentDetails>();
        var invoiceAllocations = allocations.Where(allocation => allocation.SalesInvoiceId == invoice.Id).ToList();
        CreditApplied = invoiceAllocations.Where(allocation => allocation.FundingPaymentId != allocation.SettlementPaymentId).Sum(allocation => allocation.Amount);
        var originalPayment = Math.Max(0, invoice.AmountPaid - invoiceAllocations.Sum(allocation => allocation.Amount));
        if (originalPayment > 0)
            payments.Add(new("Original invoice payment", null, invoice.PaymentMode, originalPayment,
                "Payment recorded with the original invoice."));
        foreach (var allocation in invoiceAllocations.OrderBy(allocation => allocation.AppliedAtUtc).ThenBy(allocation => allocation.Id))
        {
            var fromAdvance = allocation.FundingPaymentId != allocation.SettlementPaymentId;
            var relatedInvoice = fromAdvance ? allocation.FundingPayment!.SourceSalesInvoice : allocation.SettlementPayment!.SourceSalesInvoice;
            if (relatedInvoice?.Id == invoice.Id) relatedInvoice = null;
            var description = fromAdvance
                ? $"Advance from {allocation.FundingPayment!.PaymentNumber} · received {allocation.FundingPayment.ReceivedAtUtc.ToLocalTime():dd MMM yyyy HH:mm}"
                : relatedInvoice is not null ? $"Payment collected with invoice {relatedInvoice.InvoiceNumber}" : "Payment applied to this invoice";
            if (fromAdvance && relatedInvoice is not null) description = $"Credit from invoice {relatedInvoice.InvoiceNumber}. {description}";
            payments.Add(new(allocation.SettlementPayment!.PaymentNumber, allocation.AppliedAtUtc,
                fromAdvance ? "Customer advance" : allocation.SettlementPayment.PaymentMode, allocation.Amount, description)
            {
                IsCustomerCredit = fromAdvance, RelatedInvoiceNumber = relatedInvoice?.InvoiceNumber,
                OpenInvoiceCommand = relatedInvoice is not null ? openInvoice?.Invoke(relatedInvoice.Id) : null,
                Explanation = fromAdvance ? relatedInvoice is not null
                    ? $"Customer credit from bill {relatedInvoice.InvoiceNumber} was used here."
                    : "Money paid earlier by this customer was used here."
                    : relatedInvoice is not null ? $"Paid when bill {relatedInvoice.InvoiceNumber} was made." : "Money paid towards this bill."
            });
        }
        Payments = payments.AsReadOnly();

        sourcePayments ??= [];
        CreditCreated = sourcePayments.Sum(payment => payment.AmountReceived - allocations.Where(allocation =>
            allocation.FundingPaymentId == payment.Id && allocation.SettlementPaymentId == payment.Id).Sum(allocation => allocation.Amount));
        CreditRemaining = sourcePayments.Sum(payment => Math.Max(0, payment.AmountReceived - allocations.Where(allocation =>
            allocation.FundingPaymentId == payment.Id).Sum(allocation => allocation.Amount)));
        CreditUsedElsewhere = allocations.Where(allocation => allocation.FundingPayment?.SourceSalesInvoiceId == invoice.Id &&
            allocation.FundingPaymentId != allocation.SettlementPaymentId && allocation.SalesInvoiceId != invoice.Id).Sum(allocation => allocation.Amount);
        var otherAdjustments = new List<InvoiceAdjustmentDetails>();
        foreach (var allocation in allocations.OrderBy(item => item.AppliedAtUtc).ThenBy(item => item.Id))
        {
            if (allocation.SalesInvoiceId == invoice.Id || openInvoice is null) continue;
            var creditUsed = allocation.FundingPayment?.SourceSalesInvoiceId == invoice.Id && allocation.FundingPaymentId != allocation.SettlementPaymentId;
            var previousDues = allocation.SettlementPayment?.SourceSalesInvoiceId == invoice.Id;
            if (!creditUsed && !previousDues) continue;
            var description = creditUsed ? "Credit from this invoice applied to the linked invoice"
                : "Previous dues cleared while billing this invoice";
            var reference = allocation.SettlementPayment!.PaymentNumber;
            if (allocation.FundingPaymentId != allocation.SettlementPaymentId)
                reference += $" · credit receipt {allocation.FundingPayment!.PaymentNumber}";
            otherAdjustments.Add(new(allocation.SalesInvoice!.InvoiceNumber, allocation.AppliedAtUtc, reference,
                allocation.Amount, description, openInvoice(allocation.SalesInvoiceId))
            {
                Explanation = creditUsed
                    ? $"{MoneyText.Format(allocation.Amount)} of this bill's customer credit paid bill {allocation.SalesInvoice.InvoiceNumber}."
                    : $"Money received with this bill paid {MoneyText.Format(allocation.Amount)} of the old balance on bill {allocation.SalesInvoice.InvoiceNumber}."
            });
        }
        OtherInvoiceAdjustments = otherAdjustments.AsReadOnly();
    }

    partial void OnPrintStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasPrintStatusMessage));

    [RelayCommand]
    private void PrintInvoice()
    {
        PrintStatusMessage = string.Empty;
        try
        {
            SalesInvoicePrintService.OpenPrintDialog(this);
            PrintStatusMessage = "Invoice opened for printing. Choose a printer or Save as PDF.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           InvalidOperationException or Win32Exception or PlatformNotSupportedException)
        {
            PrintStatusMessage = $"Could not open the invoice print dialog: {exception.Message}";
        }
    }

    private static string Recorded(string? value) => string.IsNullOrWhiteSpace(value) ? "Not recorded" : value;
}
