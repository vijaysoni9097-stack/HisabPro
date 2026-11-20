using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HisabPro.Desktop.ViewModels;
using System.ComponentModel;

namespace HisabPro.Desktop.Controls;

public sealed partial class SalesView : UserControl
{
    private SalesViewModel? viewModel;
    private bool resetAfterSave;
    public SalesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (viewModel is not null) viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel = DataContext as SalesViewModel;
            if (viewModel is not null) viewModel.PropertyChanged += OnViewModelChanged;
        };
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (viewModel is not { } model || model.HasInvoiceDetails) return;
        if (args.PropertyName == nameof(model.LastSavedInvoiceId)) resetAfterSave = model.HasSavedInvoice;
        string? field = null;
        var resetForm = args.PropertyName == nameof(model.IsBusy) && !model.IsBusy && resetAfterSave;
        if (resetForm) { resetAfterSave = false; field = "CustomerPhoneInput"; }
        else if (args.PropertyName == nameof(model.IsAccountPaymentExpanded) && model.IsAccountPaymentExpanded) field = "AccountPaymentInput";
        else if (args.PropertyName == nameof(model.CustomerPhoneNumber) && !model.HasCustomerPhone && !model.IsBusy) field = "CustomerPhoneInput";
        else if (args.PropertyName == nameof(model.ErrorMessage) && model.HasError)
        {
            if (model.ErrorMessage.Contains("state code", StringComparison.OrdinalIgnoreCase))
                field = model.SellerStateCode.Trim().Length == 2 && model.SellerStateCode.Trim().All(character => character is >= '0' and <= '9')
                    ? "SalesSupplyStateInput" : "SalesSellerStateInput";
            else if (model.ErrorMessage.Contains("GSTIN", StringComparison.OrdinalIgnoreCase)) field = "CustomerGstinInput";
            else if (model.ErrorMessage.Contains("balance changed", StringComparison.OrdinalIgnoreCase)) field = "RefreshCustomerBalance";
            else if (model.ErrorMessage.Contains("Choose the correct customer", StringComparison.OrdinalIgnoreCase)) field = "MatchingCustomerInput";
            else if (model.ErrorMessage.Contains("phone", StringComparison.OrdinalIgnoreCase)) field = "CustomerPhoneInput";
            else if (model.ErrorMessage.Contains("customer's name", StringComparison.OrdinalIgnoreCase)) field = "CustomerNameInput";
            else if (model.ErrorMessage.Contains("payment received", StringComparison.OrdinalIgnoreCase) ||
                     model.ErrorMessage.Contains("amount received", StringComparison.OrdinalIgnoreCase) ||
                     model.ErrorMessage.Contains("money received", StringComparison.OrdinalIgnoreCase)) field = "ReceivedTodayInput";
        }
        if (field is null) return;
        if (field is "CustomerGstinInput" or "RefreshCustomerBalance") model.IsCustomerOptionsExpanded = true;
        var target = field;
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsEffectivelyVisible || model.HasInvoiceDetails) return;
            if (resetForm) this.FindControl<ScrollViewer>("SalesInvoiceFormScroll")!.Offset = default;
            var control = this.FindControl<Control>(target);
            if (control is not null)
                foreach (var pane in control.GetVisualAncestors().OfType<AdaptiveTwoPane>()) pane.Reveal(control);
            control?.BringIntoView();
            if (control is NumericUpDown numeric)
                numeric.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();
            else control?.Focus();
        }, DispatcherPriority.Loaded);
    }
}
