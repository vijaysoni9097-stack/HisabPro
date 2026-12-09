using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace HisabPro.Desktop.ViewModels;

public sealed record PaymentMethodOption(string Code, string Label);

public partial class SalesViewModel
{
    [ObservableProperty] private bool isCustomerOptionsExpanded;
    [ObservableProperty] private bool isAccountPaymentExpanded;
    [ObservableProperty] private int? lastSavedInvoiceId;
    public bool HasSavedInvoice => LastSavedInvoiceId.HasValue;
    partial void OnLastSavedInvoiceIdChanged(int? value) => OnPropertyChanged(nameof(HasSavedInvoice));

    [RelayCommand]
    private async Task ViewSavedBillAsync()
    {
        if (LastSavedInvoiceId is int id) await OpenInvoiceAsync(id);
    }

    public bool HasBalanceOptions => HasPreviousDues || HasCustomerCredit;
    public string CustomerBalanceSummary => HasPreviousDues && HasCustomerCredit
        ? $"Owes {MoneyText.Format(PreviousDues)} · Credit {MoneyText.Format(-AvailableCustomerCredit)}"
        : HasPreviousDues ? $"Old balance: {MoneyText.Format(PreviousDues)}"
        : HasCustomerCredit ? $"Customer credit: {MoneyText.Format(-AvailableCustomerCredit)}" : "No old balance to pay";
    public string CustomerNameWatermark => HasCustomerPhone || (ApplyGst && !string.IsNullOrWhiteSpace(CustomerGstin))
        ? "Enter the customer's name" : "Optional for a paid walk-in bill";
    partial void OnIsCustomerGstExpandedChanged(bool value)
    {
        if (value) IsCustomerOptionsExpanded = true;
    }
    [RelayCommand]
    private void ShowCustomerPayment()
    {
        IsCustomerOptionsExpanded = true;
        IsAccountPaymentExpanded = false;
        IsAccountPaymentExpanded = true;
    }
    public bool CanSaveBill => !HasNoLines && GrandTotal > 0;
    public IReadOnlyList<PaymentMethodOption> PaymentMethodOptions { get; } =
        [new("Cash", "Cash"), new("UPI", "UPI"), new("Card", "Card"), new("Bank transfer", "Bank transfer"), new("Credit", "Pay later")];
    public PaymentMethodOption? SelectedPaymentMethod
    {
        get => PaymentMethodOptions.FirstOrDefault(method => method.Code == SelectedPaymentMode);
        set { if (value is not null) SelectedPaymentMode = value.Code; }
    }
    public bool IsPayLater => SelectedPaymentMode == "Credit";
    public bool HasPaymentEntryProblem => (!IsCashPayment && !KeepExtraAsCredit && AmountPaid > TotalToCollect) || (IsPayLater && AmountPaid > 0);
    public bool HasExtraPayment => HasValidCustomerPhone && AmountPaid > TotalToCollect;
    public string PaymentSummaryTitle => HasNoLines ? "Payment" : "Collect today";
    public string CollectionAmountText => MoneyText.Format(HasNoLines ? 0 : TotalToCollect);
    public string PaymentSummaryText
    {
        get
        {
            if (HasNoLines) return "Add items to see the amount to collect.";
            if (!HasPreviousDues && !HasCustomerCredit) return "Bill amount after discount and GST.";
            var text = $"{MoneyText.Format(GrandTotal)} this bill";
            if (IncludePreviousDues && PreviousDues > 0) text += $" + {MoneyText.Format(PreviousDues)} old balance";
            if (CustomerCreditApplied > 0) text += $" − {MoneyText.Format(CustomerCreditApplied)} customer credit";
            return text;
        }
    }

    public string PaymentOutcomeTitle => HasNoLines ? "Ready for a new bill"
        : GrandTotal <= 0 ? "Enter the item price"
        : HasPaymentEntryProblem ? "Check the payment"
        : HasChangeDue ? "Change to give back"
        : BalanceDue > 0 ? "Customer still owes"
        : CreditAfterPayment > 0 ? "Customer credit left"
        : "Fully paid";
    public string PaymentOutcomeAmount => MoneyText.Format(HasNoLines ? 0 : HasPaymentEntryProblem ? IsPayLater ? AmountPaid : Math.Max(0, AmountPaid - TotalToCollect) : HasChangeDue ? ChangeDue
        : BalanceDue > 0 ? BalanceDue : CreditAfterPayment > 0 ? -CreditAfterPayment : Math.Max(0, GrandTotal));
    public string PaymentOutcomeColor => !HasNoLines && (HasPaymentEntryProblem || (!HasChangeDue && BalanceDue > 0)) ? "#B45309" : "#0F766E";
    public string PaymentOutcomeExplanation => HasNoLines ? "Add an item to continue."
        : GrandTotal <= 0 ? "The bill needs a price before it can be saved."
        : IsPayLater && AmountPaid > 0 ? "Money was received. Choose Cash, UPI, Card or Bank transfer."
        : HasPaymentEntryProblem ? "Received too much? Keep the extra as customer credit, or reduce the amount."
        : HasChangeDue ? "Return this cash to the customer."
        : BalanceDue > 0 && !IncludePreviousDues && AmountPaid >= TotalToCollect
            ? "Today's bill is paid. The old balance has not been collected."
        : BalanceDue > 0 && !HasValidCustomerPhone ? "Enter the customer's name and phone to leave this unpaid."
        : BalanceDue > 0 ? "This amount can be paid on the customer's next visit."
        : CreditAfterPayment > 0 ? "The bill is paid. This credit can be used on the next purchase."
        : "No unpaid balance will be left for this customer.";
    public string SecondaryBalanceText
    {
        get
        {
            if (HasNoLines) return string.Empty;
            var parts = new List<string>();
            if (HasChangeDue && BalanceDue > 0) parts.Add($"Old balance still due: {MoneyText.Format(BalanceDue)}");
            if ((HasChangeDue || BalanceDue > 0) && CreditAfterPayment > 0)
                parts.Add($"Credit kept for later: {MoneyText.Format(-CreditAfterPayment)}");
            return string.Join(" · ", parts);
        }
    }
    public bool HasSecondaryBalance => SecondaryBalanceText.Length > 0;
    public string ExtraPaymentExplanation => !HasExtraPayment ? string.Empty
        : KeepExtraAsCredit ? $"{MoneyText.Format(AdvanceAdded)} will be saved for the customer's next purchase."
        : IsCashPayment ? $"Give {MoneyText.Format(ChangeDue)} back as change, or keep it as customer credit."
        : "This is more than the amount due. Keep the extra as customer credit, or reduce the payment.";

    public decimal AccountCreditUsed => UseCustomerCredit ? Math.Min(AvailableCustomerCredit, PreviousDues) : 0;
    public bool CanRecordCustomerPayment => AccountAmountReceived >= 0 && (AccountAmountReceived > 0 || AccountCreditUsed > 0);
    public string AccountPaymentButtonText => AccountAmountReceived == 0 && AccountCreditUsed > 0 ? "Use customer credit" : "Save payment";
    public string AccountPaymentPreview
    {
        get
        {
            if (AccountAmountReceived < 0) return "Enter the amount received from the customer.";
            var paid = Math.Min(PreviousDues, AccountCreditUsed + AccountAmountReceived);
            var extra = Math.Max(0, AccountAmountReceived - (PreviousDues - AccountCreditUsed));
            var left = Math.Max(0, PreviousDues - paid);
            if (paid == 0 && extra == 0) return "Enter money received, or use customer credit to pay an old balance.";
            var text = paid > 0 ? $"{MoneyText.Format(paid)} will pay the old balance." : string.Empty;
            if (AccountCreditUsed > 0) text += $" This includes {MoneyText.Format(AccountCreditUsed)} of customer credit.";
            if (left > 0) text += $" {MoneyText.Format(left)} will still be due.";
            if (extra > 0) text += $" {MoneyText.Format(extra)} will be saved for the next purchase.";
            return text.Trim();
        }
    }
    partial void OnAccountAmountReceivedChanged(decimal value) => NotifyAccountPaymentPresentation();
    private void NotifyAccountPaymentPresentation()
    {
        OnPropertyChanged(nameof(AccountCreditUsed));
        OnPropertyChanged(nameof(CanRecordCustomerPayment));
        OnPropertyChanged(nameof(AccountPaymentButtonText));
        OnPropertyChanged(nameof(AccountPaymentPreview));
    }
    private void NotifyPaymentPresentation()
    {
        foreach (var name in new[] { nameof(HasBalanceOptions), nameof(CustomerBalanceSummary), nameof(HasExtraPayment), nameof(PaymentSummaryTitle), nameof(CanSaveBill),
            nameof(SelectedPaymentMethod), nameof(IsPayLater), nameof(HasPaymentEntryProblem),
            nameof(CollectionAmountText), nameof(PaymentSummaryText), nameof(PaymentOutcomeTitle), nameof(PaymentOutcomeAmount),
            nameof(PaymentOutcomeColor), nameof(PaymentOutcomeExplanation), nameof(SecondaryBalanceText),
            nameof(HasSecondaryBalance), nameof(ExtraPaymentExplanation) }) OnPropertyChanged(name);
        NotifyAccountPaymentPresentation();
    }
    public bool HasVisibleInvoices => RecentInvoices.Count > 0;
    public string EmptyHistoryMessage => string.IsNullOrWhiteSpace(HistorySearchText)
        ? "No bills yet. Save your first bill to see it here."
        : "No bills match this search. Try a customer name, phone number or bill number.";
}
