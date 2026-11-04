using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Messaging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record ProductOption(
    int Id,
    string Name,
    string Sku,
    string UnitCode,
    string? HsnSac,
    decimal SellingPrice,
    decimal GstRatePercent)
{
    public string DisplayName => $"{Name} · {Sku}";
}

public sealed record SalesCustomerOption(
    int Id,
    string Name,
    string? Gstin,
    string? StateCode,
    string? PhoneNumber,
    bool HasWhatsAppConsent)
{
    public string DisplayName => Gstin is null ? Name : $"{Name} · {Gstin}";
}

public sealed record RecentInvoiceRow(
    string InvoiceNumber,
    DateTime IssuedAtUtc,
    string CustomerName,
    decimal GrandTotal,
    decimal AmountPaid)
{
    public decimal BalanceDue => GrandTotal - AmountPaid;
}

public sealed record RecentCreditNoteRow(
    int Id,
    string InvoiceNumber,
    DateTime CreatedAtUtc,
    string CustomerName,
    decimal AmountDue,
    string NotificationStatus,
    string? LastNotificationError,
    bool CanRetryNotification,
    System.Windows.Input.ICommand RetryCommand)
{
    public bool HasNotificationError => !string.IsNullOrEmpty(LastNotificationError);
}

public partial class SalesLineViewModel : ObservableObject
{
    private readonly Action<SalesLineViewModel> onChanged;

    public SalesLineViewModel(Action<SalesLineViewModel> onChanged) => this.onChanged = onChanged;

    [ObservableProperty]
    private int? productId;

    [ObservableProperty]
    private string itemName = string.Empty;

    [ObservableProperty]
    private string unitCode = "each";

    [ObservableProperty]
    private string? hsnSac;

    [ObservableProperty]
    private decimal quantity = 1m;

    [ObservableProperty]
    private decimal unitPrice;

    [ObservableProperty]
    private decimal discountPercent;

    [ObservableProperty]
    private decimal gstRatePercent;

    [ObservableProperty]
    private decimal taxableAmount;

    [ObservableProperty]
    private decimal cgstAmount;

    [ObservableProperty]
    private decimal sgstAmount;

    [ObservableProperty]
    private decimal igstAmount;

    [ObservableProperty]
    private decimal lineTotal;

    public System.Windows.Input.ICommand RemoveCommand { get; set; } = null!;

    partial void OnProductIdChanged(int? value) => onChanged(this);
    partial void OnItemNameChanged(string value) => onChanged(this);
    partial void OnUnitCodeChanged(string value) => onChanged(this);
    partial void OnHsnSacChanged(string? value) => onChanged(this);
    partial void OnQuantityChanged(decimal value) => onChanged(this);
    partial void OnUnitPriceChanged(decimal value) => onChanged(this);
    partial void OnDiscountPercentChanged(decimal value) => onChanged(this);
    partial void OnGstRatePercentChanged(decimal value) => onChanged(this);

    public void UpdateAmounts(GstLineAmounts amounts)
    {
        TaxableAmount = amounts.TaxableAmount;
        CgstAmount = amounts.CgstAmount;
        SgstAmount = amounts.SgstAmount;
        IgstAmount = amounts.IgstAmount;
        LineTotal = amounts.TotalAmount;
    }

    public static SalesLineViewModel FromProduct(ProductOption product, Action<SalesLineViewModel> onChanged)
    {
        return new SalesLineViewModel(onChanged)
        {
            ProductId = product.Id,
            ItemName = product.Name,
            UnitCode = product.UnitCode,
            HsnSac = product.HsnSac,
            UnitPrice = product.SellingPrice,
            GstRatePercent = product.GstRatePercent
        };
    }
}

public partial class SalesViewModel : ObservableObject
{
    private static readonly string[] PaymentModes = ["Cash", "UPI", "Card", "Bank transfer", "Credit"];

    [ObservableProperty]
    private string customerName = "Walk-in customer";

    [ObservableProperty]
    private string customerGstin = string.Empty;

    [ObservableProperty]
    private string sellerStateCode = string.Empty;

    [ObservableProperty]
    private string placeOfSupplyStateCode = string.Empty;

    [ObservableProperty]
    private string invoicePrefix = "HP";

    [ObservableProperty]
    private bool pricesIncludeGst;

    [ObservableProperty]
    private decimal amountPaid;

    [ObservableProperty]
    private string selectedPaymentMode = PaymentModes[0];

    [ObservableProperty]
    private ProductOption? selectedProduct;

    [ObservableProperty]
    private SalesCustomerOption? selectedCustomer;

    [ObservableProperty]
    private decimal taxableTotal;

    [ObservableProperty]
    private decimal discountTotal;

    [ObservableProperty]
    private decimal cgstTotal;

    [ObservableProperty]
    private decimal sgstTotal;

    [ObservableProperty]
    private decimal igstTotal;

    [ObservableProperty]
    private decimal grandTotal;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public ObservableCollection<SalesLineViewModel> Lines { get; } = [];
    public ObservableCollection<ProductOption> Products { get; } = [];
    public ObservableCollection<SalesCustomerOption> Customers { get; } = [];
    public ObservableCollection<string> AvailablePaymentModes { get; } = new(PaymentModes);
    public ObservableCollection<RecentInvoiceRow> RecentInvoices { get; } = [];
    public ObservableCollection<RecentCreditNoteRow> RecentCreditNotes { get; } = [];
    public string CurrencySymbol => "₹";
    public decimal BalanceDue => GstCalculator.RoundCurrency(GrandTotal - AmountPaid);
    public bool HasNoLines => Lines.Count == 0;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public string GstClassificationHint => !IsStateCode(SellerStateCode) || !IsStateCode(PlaceOfSupplyStateCode)
        ? "Enter both two-digit state codes to classify GST; the preview currently shows CGST/SGST."
        : string.Equals(SellerStateCode, PlaceOfSupplyStateCode, StringComparison.Ordinal)
            ? "Intra-state supply: CGST + SGST."
            : "Inter-state supply: IGST.";

    partial void OnSellerStateCodeChanged(string value)
    {
        OnPropertyChanged(nameof(GstClassificationHint));
        Recalculate();
    }

    partial void OnPlaceOfSupplyStateCodeChanged(string value)
    {
        OnPropertyChanged(nameof(GstClassificationHint));
        Recalculate();
    }
    partial void OnPricesIncludeGstChanged(bool value) => Recalculate();
    partial void OnSelectedCustomerChanged(SalesCustomerOption? value)
    {
        if (value is null)
        {
            return;
        }

        CustomerName = value.Name;
        CustomerGstin = value.Gstin ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(value.StateCode))
        {
            PlaceOfSupplyStateCode = value.StateCode;
        }
    }

    partial void OnAmountPaidChanged(decimal value) => OnPropertyChanged(nameof(BalanceDue));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        var settings = await database.BusinessConfigurations
            .AsNoTracking()
            .SingleOrDefaultAsync(configuration => configuration.Id == 1);
        if (settings is not null)
        {
            InvoicePrefix = settings.SalesInvoicePrefix;
            if (!string.IsNullOrWhiteSpace(settings.StateCode))
            {
                SellerStateCode = settings.StateCode;
            }
        }

        var products = await database.Products
            .AsNoTracking()
            .Where(product => product.IsActive)
            .OrderBy(product => product.Name)
            .Select(product => new ProductOption(
                product.Id,
                product.Name,
                product.Sku,
                product.BaseUnitCode,
                product.HsnSac,
                product.SellingPrice,
                product.GstRatePercent))
            .ToListAsync();

        Products.Clear();
        foreach (var product in products)
        {
            Products.Add(product);
        }

        var customers = await database.Customers
            .AsNoTracking()
            .Where(customer => customer.IsActive)
            .OrderBy(customer => customer.Name)
            .Select(customer => new SalesCustomerOption(
                customer.Id,
                customer.Name,
                customer.Gstin,
                customer.StateCode,
                customer.PhoneNumber,
                customer.HasWhatsAppConsent))
            .ToListAsync();
        Customers.Clear();
        foreach (var customer in customers)
        {
            Customers.Add(customer);
        }

        var invoices = await database.SalesInvoices
            .AsNoTracking()
            .OrderByDescending(invoice => invoice.Id)
            .Take(10)
            .Select(invoice => new RecentInvoiceRow(
                invoice.InvoiceNumber,
                invoice.IssuedAtUtc,
                invoice.CustomerName,
                invoice.GrandTotal,
                invoice.AmountPaid))
            .ToListAsync();

        RecentInvoices.Clear();
        foreach (var invoice in invoices)
        {
            RecentInvoices.Add(invoice);
        }

        var creditNotes = await database.CustomerCreditNotes
            .AsNoTracking()
            .OrderByDescending(note => note.Id)
            .Take(20)
            .Select(note => new
            {
                note.Id,
                note.CreatedAtUtc,
                note.CustomerName,
                note.AmountDue,
                note.NotificationStatus,
                note.LastNotificationError,
                CanRetryNotification = note.NotificationStatus != "Accepted",
                InvoiceNumber = note.SalesInvoice!.InvoiceNumber
            })
            .ToListAsync();

        RecentCreditNotes.Clear();
        foreach (var note in creditNotes)
        {
            RecentCreditNotes.Add(new RecentCreditNoteRow(
                note.Id,
                note.InvoiceNumber,
                note.CreatedAtUtc,
                note.CustomerName,
                note.AmountDue,
                note.NotificationStatus,
                note.LastNotificationError,
                note.CanRetryNotification,
                new AsyncRelayCommand(() => RetryCreditNotificationAsync(note.Id))));
        }
    }

    [RelayCommand]
    private void AddManualLine()
    {
        ErrorMessage = string.Empty;
        var line = NewLine();
        Lines.Add(line);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        line.ItemName = "New item";
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
    }

    [RelayCommand]
    private void AddSelectedProduct()
    {
        ErrorMessage = string.Empty;
        if (SelectedProduct is null)
        {
            ErrorMessage = "Select a product from the catalog first.";
            return;
        }

        var line = SalesLineViewModel.FromProduct(SelectedProduct, OnLineChanged);
        Lines.Add(line);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
        SelectedProduct = null;
    }

    [RelayCommand]
    private void RemoveLine(SalesLineViewModel? line)
    {
        if (line is not null)
        {
            Lines.Remove(line);
            OnPropertyChanged(nameof(HasNoLines));
            Recalculate();
        }
    }

    [RelayCommand]
    private async Task SaveInvoiceAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }

        if (!ValidateInvoice(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        await using var transaction = await database.Database.BeginTransactionAsync();
        int? creditNoteId = null;
        var invoiceCommitted = false;

        try
        {
            var stockItemIds = Lines
                .Where(line => line.ProductId.HasValue)
                .Select(line => line.ProductId!.Value)
                .Distinct()
                .ToArray();

            var stockMovements = await database.StockMovements
                .Where(movement => stockItemIds.Contains(movement.ProductId))
                .ToListAsync();

            foreach (var productGroup in Lines
                         .Where(line => line.ProductId.HasValue)
                         .GroupBy(line => line.ProductId!.Value))
            {
                var productMovements = stockMovements
                    .Where(movement => movement.ProductId == productGroup.Key);
                var available = StockBalance.Calculate(productMovements);
                var requested = productGroup.Sum(line => line.Quantity);
                if (requested > available)
                {
                    var product = Products.FirstOrDefault(item => item.Id == productGroup.Key);
                    ErrorMessage = $"Not enough stock for {product?.Name ?? "the selected product"}. Available: {available}. Requested: {requested}.";
                    await transaction.RollbackAsync();
                    return;
                }
            }

            var nextId = (await database.SalesInvoices
                .Select(invoice => (int?)invoice.Id)
                .MaxAsync() ?? 0) + 1;
            var invoiceDate = DateTime.UtcNow;
            var settings = await database.BusinessConfigurations
                .AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == 1);
            var invoicePrefix = settings?.SalesInvoicePrefix ?? InvoicePrefix;
            var invoice = new SalesInvoice
            {
                InvoiceNumber = $"{invoicePrefix}-{invoiceDate:yyyy}-{nextId:000000}",
                IssuedAtUtc = invoiceDate,
                CustomerName = CustomerName.Trim(),
                CustomerGstin = string.IsNullOrWhiteSpace(CustomerGstin) ? null : CustomerGstin.Trim().ToUpperInvariant(),
                SellerStateCode = SellerStateCode.Trim(),
                PlaceOfSupplyStateCode = PlaceOfSupplyStateCode.Trim(),
                PricesIncludeGst = PricesIncludeGst,
                TaxableAmount = TaxableTotal,
                DiscountAmount = DiscountTotal,
                CgstAmount = CgstTotal,
                SgstAmount = SgstTotal,
                IgstAmount = IgstTotal,
                GrandTotal = GrandTotal,
                AmountPaid = AmountPaid,
                PaymentMode = SelectedPaymentMode
            };

            CustomerCreditNote? creditNote = null;
            if (BalanceDue > 0 && SelectedCustomer is not null)
            {
                var creditCustomer = await database.Customers
                    .SingleOrDefaultAsync(customer => customer.Id == SelectedCustomer.Id);
                if (creditCustomer is null)
                {
                    ErrorMessage = "The selected customer no longer exists. Reload the customer list and try again.";
                    await transaction.RollbackAsync();
                    return;
                }

                creditNote = new CustomerCreditNote
                {
                    SalesInvoice = invoice,
                    Customer = creditCustomer,
                    CustomerName = creditCustomer.Name,
                    PhoneNumber = creditCustomer.PhoneNumber ?? string.Empty,
                    AmountDue = BalanceDue,
                    CreatedAtUtc = invoiceDate,
                    NotificationStatus = creditCustomer.HasWhatsAppConsent ? "Pending" : "Not sent",
                    LastNotificationError = creditCustomer.HasWhatsAppConsent
                        ? null
                        : "The customer has not opted in to WhatsApp notifications."
                };
            }

            foreach (var line in Lines)
            {
                invoice.Lines.Add(new SalesInvoiceLine
                {
                    ProductId = line.ProductId,
                    ItemName = line.ItemName.Trim(),
                    UnitCode = line.UnitCode.Trim(),
                    HsnSac = string.IsNullOrWhiteSpace(line.HsnSac) ? null : line.HsnSac.Trim(),
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    DiscountPercent = line.DiscountPercent,
                    GstRatePercent = line.GstRatePercent,
                    TaxableAmount = line.TaxableAmount,
                    CgstAmount = line.CgstAmount,
                    SgstAmount = line.SgstAmount,
                    IgstAmount = line.IgstAmount,
                    LineTotal = line.LineTotal
                });

                if (line.ProductId.HasValue)
                {
                    database.StockMovements.Add(new StockMovement
                    {
                        ProductId = line.ProductId.Value,
                        Type = StockMovementType.Sale,
                        QuantityInBaseUnit = -line.Quantity,
                        BaseUnitCode = line.UnitCode.Trim(),
                        Reference = invoice.InvoiceNumber,
                        Notes = "Posted sales invoice",
                        OccurredAtUtc = invoiceDate
                    });
                }
            }

            database.SalesInvoices.Add(invoice);
            if (creditNote is not null)
            {
                database.CustomerCreditNotes.Add(creditNote);
            }
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            invoiceCommitted = true;
            creditNoteId = creditNote?.Id;

            StatusMessage = $"Invoice {invoice.InvoiceNumber} saved.";
            Lines.Clear();
            OnPropertyChanged(nameof(HasNoLines));
            CustomerName = "Walk-in customer";
            CustomerGstin = string.Empty;
            SelectedCustomer = null;
            AmountPaid = 0;
            Recalculate();
            if (creditNoteId.HasValue)
            {
                await SendCreditNotificationAsync(creditNoteId.Value);
            }
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            if (invoiceCommitted)
            {
                ErrorMessage = $"Invoice was saved, but its WhatsApp credit status could not be updated. {exception.GetBaseException().Message}";
            }
            else
            {
                await transaction.RollbackAsync();
                ErrorMessage = $"Could not save invoice. Check that the selected products and invoice details are still valid. {exception.GetBaseException().Message}";
            }
        }
        catch (InvalidOperationException exception)
        {
            if (invoiceCommitted)
            {
                ErrorMessage = $"Invoice was saved, but a follow-up step failed: {exception.Message}";
            }
            else
            {
                await transaction.RollbackAsync();
                ErrorMessage = $"Could not save invoice: {exception.Message}";
            }
        }
        catch (SqliteException exception)
        {
            if (invoiceCommitted)
            {
                ErrorMessage = $"Invoice was saved, but a follow-up database step failed: {exception.Message}";
            }
            else
            {
                await transaction.RollbackAsync();
                ErrorMessage = $"Could not save the invoice to storage: {exception.Message}";
            }
        }
    }

    [RelayCommand]
    private async Task RetryCreditNotificationAsync(int creditNoteId)
    {
        ErrorMessage = string.Empty;
        try
        {
            await SendCreditNotificationAsync(creditNoteId);
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not update the credit notification record: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not access the credit notification record: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not retry the credit notification: {exception.Message}";
        }
    }

    private async Task SendCreditNotificationAsync(int creditNoteId)
    {
        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        var note = await database.CustomerCreditNotes
            .Include(item => item.Customer)
            .Include(item => item.SalesInvoice)
            .SingleOrDefaultAsync(item => item.Id == creditNoteId);
        if (note is null)
        {
            ErrorMessage = "The credit record could not be found.";
            return;
        }

        if (note.Customer is null || !note.Customer.HasWhatsAppConsent)
        {
            note.NotificationStatus = "Not sent";
            note.LastNotificationError = "Record the customer's WhatsApp opt-in before sending a credit notification.";
            await database.SaveChangesAsync();
            StatusMessage = $"Credit record for invoice {note.SalesInvoice?.InvoiceNumber ?? "(unknown)"} saved; WhatsApp was not sent because customer consent is missing.";
            return;
        }

        WhatsAppSendResult sendResult;
        try
        {
            note.PhoneNumber = note.Customer.PhoneNumber ?? string.Empty;
            var settings = DesktopSettingsStore.Load().WhatsApp;
            using var whatsappClient = new WhatsAppCloudApiClient();
            sendResult = await whatsappClient.SendCreditMessageAsync(
                settings,
                new WhatsAppCreditMessage(
                    note.PhoneNumber,
                    note.CustomerName,
                    note.SalesInvoice!.InvoiceNumber,
                    note.SalesInvoice.GrandTotal,
                    note.SalesInvoice.AmountPaid,
                    note.AmountDue));
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or HttpRequestException or TaskCanceledException or
                IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            note.NotificationStatus = "Failed";
            note.LastNotificationError = exception.Message.Length <= 1000
                ? exception.Message
                : exception.Message[..1000];
            note.LastNotificationAttemptAtUtc = DateTime.UtcNow;
            await database.SaveChangesAsync();
            StatusMessage = $"Credit record for invoice {note.SalesInvoice!.InvoiceNumber} is saved, but WhatsApp could not send the notification. Check settings or the error below and retry.";
            return;
        }

        note.NotificationStatus = "Accepted";
        note.WhatsAppMessageId = sendResult.MessageId;
        note.LastNotificationError = null;
        note.LastNotificationAttemptAtUtc = DateTime.UtcNow;
        await database.SaveChangesAsync();
        StatusMessage = $"WhatsApp accepted the credit notification for invoice {note.SalesInvoice!.InvoiceNumber}. This does not confirm delivery.";
    }

    private SalesLineViewModel NewLine()
    {
        var line = new SalesLineViewModel(OnLineChanged);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        return line;
    }

    private void OnLineChanged(SalesLineViewModel line)
    {
        if (!Lines.Contains(line))
        {
            return;
        }

        Recalculate();
    }

    private void Recalculate()
    {
        var interstate = !string.IsNullOrWhiteSpace(SellerStateCode) &&
                         !string.IsNullOrWhiteSpace(PlaceOfSupplyStateCode) &&
                         !string.Equals(
                             SellerStateCode.Trim(),
                             PlaceOfSupplyStateCode.Trim(),
                             StringComparison.OrdinalIgnoreCase);

        decimal taxable = 0;
        decimal discount = 0;
        decimal cgst = 0;
        decimal sgst = 0;
        decimal igst = 0;
        decimal total = 0;

        foreach (var line in Lines)
        {
            try
            {
                var amounts = GstCalculator.CalculateLine(
                    line.Quantity,
                    line.UnitPrice,
                    line.DiscountPercent,
                    line.GstRatePercent,
                    PricesIncludeGst,
                    interstate);
                line.UpdateAmounts(amounts);
                taxable += amounts.TaxableAmount;
                discount += amounts.DiscountAmount;
                cgst += amounts.CgstAmount;
                sgst += amounts.SgstAmount;
                igst += amounts.IgstAmount;
                total += amounts.TotalAmount;
            }
            catch (ArgumentOutOfRangeException)
            {
                line.UpdateAmounts(new GstLineAmounts(0, 0, 0, 0, 0, 0, 0));
            }
        }

        TaxableTotal = GstCalculator.RoundCurrency(taxable);
        DiscountTotal = GstCalculator.RoundCurrency(discount);
        CgstTotal = GstCalculator.RoundCurrency(cgst);
        SgstTotal = GstCalculator.RoundCurrency(sgst);
        IgstTotal = GstCalculator.RoundCurrency(igst);
        GrandTotal = GstCalculator.RoundCurrency(total);
        OnPropertyChanged(nameof(BalanceDue));
    }

    private bool ValidateInvoice(out string message)
    {
        if (string.IsNullOrWhiteSpace(CustomerName))
        {
            message = "Enter a customer name or use Walk-in customer.";
            return false;
        }

        if (!IsStateCode(SellerStateCode) || !IsStateCode(PlaceOfSupplyStateCode))
        {
            message = "Enter the seller and place-of-supply GST state codes as two digits.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(CustomerGstin) &&
            !Regex.IsMatch(CustomerGstin.Trim(), @"^\d{2}[A-Z]{5}\d{4}[A-Z][A-Z0-9]Z[A-Z0-9]$", RegexOptions.IgnoreCase))
        {
            message = "The customer GSTIN format appears invalid. Check it or leave it blank.";
            return false;
        }

        if (Lines.Count == 0)
        {
            message = "Add at least one invoice item.";
            return false;
        }

        if (Lines.Any(line =>
                string.IsNullOrWhiteSpace(line.ItemName) ||
                string.IsNullOrWhiteSpace(line.UnitCode) ||
                line.Quantity <= 0 ||
                line.UnitPrice < 0 ||
                line.DiscountPercent is < 0 or > 100 ||
                line.GstRatePercent < 0))
        {
            message = "Check that every line has an item name, unit, positive quantity, and valid price, discount, and GST rate.";
            return false;
        }

        if (AmountPaid < 0 || AmountPaid > GrandTotal)
        {
            message = "Amount received must be between zero and the invoice total.";
            return false;
        }

        if (AmountPaid != GstCalculator.RoundCurrency(AmountPaid))
        {
            message = "Amount received can have at most two decimal places.";
            return false;
        }

        if (GrandTotal > AmountPaid && SelectedCustomer is null)
        {
            message = "Select a saved customer before recording an unpaid balance so the credit record can be tracked.";
            return false;
        }

        if (GrandTotal <= 0)
        {
            message = "Invoice total must be greater than zero.";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private static bool IsStateCode(string value) =>
        value.Length == 2 &&
        value.All(character => character is >= '0' and <= '9');
}
