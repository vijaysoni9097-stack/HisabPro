using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Accounting;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record NotePurchaseOption(int Id, string Number, string Supplier, decimal Balance)
{
    public string DisplayName => $"{Number} · {Supplier}";
    public override string ToString() => DisplayName;
}
public sealed record SupplierNoteTypeOption(SupplierNoteKind Kind, string Label)
{
    public override string ToString() => Label;
}
public sealed record ReturnNoteOption(int Id, string Label)
{
    public override string ToString() => Label;
}
public sealed record SupplierNoteRow(SupplierNote Note, string Supplier, string PurchaseNumber, string Status)
{
    public int Id => Note.Id;
    public string Number => Note.NoteNumber;
    public string Type => Note.KindLabel;
    public string DateLabel => Note.DocumentDateUtc.ToLocalTime().ToString("dd MMM yyyy");
    public string Reference => Note.SupplierDocumentNumber ?? "Internal return document";
    public decimal Total => Note.TotalAmount;
    public decimal BalanceChange => Note.PayableChange;
    public string Reason => Note.Reason;
}
public partial class SupplierReturnLineViewModel(PurchaseInvoiceLine original, decimal remaining, Action changed) : ObservableObject
{
    public int Id => original.Id;
    public string Name => original.ItemName;
    public string Availability => $"{remaining:0.####} {original.UnitCode} returnable";
    public decimal Remaining => remaining;
    [ObservableProperty] private decimal quantity;
    public decimal EstimatedAmount => original.Quantity > 0
        ? GstCalculator.RoundCurrency(original.LineTotal * Quantity / original.Quantity) : 0;
    partial void OnQuantityChanged(decimal value)
    {
        OnPropertyChanged(nameof(EstimatedAmount));
        changed();
    }
}

public partial class SupplierNotesViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private readonly SupplierNotesService service;
    private List<PurchaseInvoice> purchases = [];
    private List<SupplierNote> notes = [];
    private HashSet<int> creditedReturnIds = [];
    private Dictionary<int, PurchaseInvoice> purchasesById = [];
    private Dictionary<int, decimal> returnedQuantities = [];
    private Guid operationId = Guid.NewGuid();
    private bool synchronizing;

    public SupplierNotesViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public SupplierNotesViewModel(Func<HisabProDbContext> createDatabase, Func<bool>? canWrite = null)
    {
        this.createDatabase = createDatabase;
        service = new SupplierNotesService(createDatabase, canWrite);
        SelectedNoteType = NoteTypes[0];
    }

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isReturnMode = true;
    [ObservableProperty] private NotePurchaseOption? selectedPurchase;
    [ObservableProperty] private SupplierNoteTypeOption? selectedNoteType;
    [ObservableProperty] private ReturnNoteOption? selectedReturn;
    [ObservableProperty] private SupplierNoteRow? selectedNote;
    [ObservableProperty] private DateTime? noteDate = DateTime.Today;
    [ObservableProperty] private string supplierReference = string.Empty;
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private decimal taxableAmount;
    [ObservableProperty] private decimal cgstAmount;
    [ObservableProperty] private decimal sgstAmount;
    [ObservableProperty] private decimal igstAmount;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;

    public ObservableCollection<NotePurchaseOption> Purchases { get; } = [];
    public ObservableCollection<SupplierReturnLineViewModel> ReturnLines { get; } = [];
    public ObservableCollection<ReturnNoteOption> ReturnOptions { get; } = [];
    public ObservableCollection<SupplierNoteRow> RecentNotes { get; } = [];
    public ObservableCollection<SupplierNoteTypeOption> NoteTypes { get; } =
    [new(SupplierNoteKind.SupplierCredit, "Credit note from supplier"), new(SupplierNoteKind.SupplierDebit, "Debit note from supplier")];
    public bool HasError => ErrorMessage.Length > 0;
    public bool HasStatus => StatusMessage.Length > 0;
    public bool IsAdjustmentMode => !IsReturnMode;
    public bool IsSupplierCredit => SelectedNoteType?.Kind == SupplierNoteKind.SupplierCredit;
    public bool HasLinkedReturn => SelectedReturn?.Id > 0;
    public bool CanEnterAmounts => !HasLinkedReturn;
    public bool HasNoReturnLines => ReturnLines.Count == 0;
    public bool HasNoNotes => RecentNotes.Count == 0;
    public bool HasSelectedNote => SelectedNote is not null;
    public int PendingCreditCount => notes.Count(note => note.Kind == SupplierNoteKind.PurchaseReturnDebit &&
        !creditedReturnIds.Contains(note.Id));
    public string PendingCreditLabel => $"{PendingCreditCount} {(PendingCreditCount == 1 ? "return" : "returns")} awaiting a supplier credit note";
    public decimal ReturnTotal => ReturnLines.Sum(line => line.EstimatedAmount);
    public decimal AdjustmentTotal => TaxableAmount + CgstAmount + SgstAmount + IgstAmount;
    public string SaveButtonText => IsReturnMode ? "Post return & debit note" : "Record supplier note";
    public string BalanceHint => SelectedPurchase is null ? "Choose the original purchase invoice."
        : SelectedPurchase.Balance < 0 ? $"Supplier credit available: {-SelectedPurchase.Balance:N2}"
        : $"Balance on this purchase: {SelectedPurchase.Balance:N2}";

    partial void OnIsReturnModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAdjustmentMode));
        OnPropertyChanged(nameof(SaveButtonText));
    }
    partial void OnSelectedPurchaseChanged(NotePurchaseOption? value)
    {
        OnPropertyChanged(nameof(BalanceHint));
        if (!synchronizing) { RebuildPurchaseDetails(false); operationId = Guid.NewGuid(); }
    }
    partial void OnSelectedNoteTypeChanged(SupplierNoteTypeOption? value)
    {
        if (!IsSupplierCredit) SelectedReturn = ReturnOptions.FirstOrDefault();
        OnPropertyChanged(nameof(IsSupplierCredit));
    }
    partial void OnSelectedReturnChanged(ReturnNoteOption? value)
    {
        if (value?.Id > 0 && notes.FirstOrDefault(note => note.Id == value.Id) is { } note)
        {
            TaxableAmount = note.TaxableAmount; CgstAmount = note.CgstAmount;
            SgstAmount = note.SgstAmount; IgstAmount = note.IgstAmount;
            if (string.IsNullOrWhiteSpace(Reason)) Reason = $"Credit received for {note.NoteNumber}";
        }
        else if (!synchronizing) TaxableAmount = CgstAmount = SgstAmount = IgstAmount = 0;
        OnPropertyChanged(nameof(HasLinkedReturn));
        OnPropertyChanged(nameof(CanEnterAmounts));
    }
    partial void OnTaxableAmountChanged(decimal value) => OnPropertyChanged(nameof(AdjustmentTotal));
    partial void OnCgstAmountChanged(decimal value) => OnPropertyChanged(nameof(AdjustmentTotal));
    partial void OnSgstAmountChanged(decimal value) => OnPropertyChanged(nameof(AdjustmentTotal));
    partial void OnIgstAmountChanged(decimal value) => OnPropertyChanged(nameof(AdjustmentTotal));
    partial void OnSelectedNoteChanged(SupplierNoteRow? value) => OnPropertyChanged(nameof(HasSelectedNote));
    partial void OnSearchTextChanged(string value) => FilterNotes();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true; ErrorMessage = string.Empty;
        try { await LoadDataAsync(); }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        { ErrorMessage = $"Could not load supplier notes: {exception.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task LoadDataAsync()
    {
        await using var database = createDatabase();
        purchases = await database.PurchaseInvoices.AsNoTracking().Include(invoice => invoice.Lines)
            .OrderByDescending(invoice => invoice.PurchasedAtUtc).ThenByDescending(invoice => invoice.Id).ToListAsync();
        notes = await database.SupplierNotes.AsNoTracking().Include(note => note.Lines)
            .OrderByDescending(note => note.DocumentDateUtc).ThenByDescending(note => note.Id).ToListAsync();
        purchasesById = purchases.ToDictionary(purchase => purchase.Id);
        creditedReturnIds = notes.Where(note => note.RelatedReturnNoteId.HasValue)
            .Select(note => note.RelatedReturnNoteId!.Value).ToHashSet();
        returnedQuantities = notes.SelectMany(note => note.Lines).GroupBy(line => line.PurchaseInvoiceLineId)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        var balanceChanges = notes.GroupBy(note => note.PurchaseInvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(note => note.PayableChange));
        var selectedId = SelectedPurchase?.Id;
        synchronizing = true;
        Purchases.Clear();
        foreach (var purchase in purchases)
            Purchases.Add(new(purchase.Id, purchase.PurchaseNumber, purchase.SupplierName,
                purchase.GrandTotal - purchase.AmountPaid + balanceChanges.GetValueOrDefault(purchase.Id)));
        SelectedPurchase = Purchases.FirstOrDefault(purchase => purchase.Id == selectedId);
        synchronizing = false;
        RebuildPurchaseDetails(true);
        FilterNotes();
        OnPropertyChanged(nameof(PendingCreditCount));
        OnPropertyChanged(nameof(PendingCreditLabel));
    }

    private void RebuildPurchaseDetails(bool preserveQuantities)
    {
        var quantities = preserveQuantities ? ReturnLines.ToDictionary(line => line.Id, line => line.Quantity) : [];
        var selectedReturnId = SelectedReturn?.Id;
        ReturnLines.Clear();
        synchronizing = true;
        ReturnOptions.Clear();
        ReturnOptions.Add(new(0, "No linked return · amount adjustment"));
        if (purchases.FirstOrDefault(purchase => purchase.Id == SelectedPurchase?.Id) is { } purchase)
        {
            foreach (var line in purchase.Lines.Where(line => line.ProductId.HasValue))
            {
                var returned = returnedQuantities.GetValueOrDefault(line.Id);
                var remaining = line.Quantity - returned;
                if (remaining > 0)
                    ReturnLines.Add(new(line, remaining, () => OnPropertyChanged(nameof(ReturnTotal)))
                        { Quantity = quantities.GetValueOrDefault(line.Id) });
            }
            foreach (var note in notes.Where(note => note.PurchaseInvoiceId == purchase.Id &&
                         note.Kind == SupplierNoteKind.PurchaseReturnDebit && !creditedReturnIds.Contains(note.Id)))
                ReturnOptions.Add(new(note.Id, $"{note.NoteNumber} · {note.TotalAmount:N2}"));
        }
        SelectedReturn = ReturnOptions.FirstOrDefault(option => preserveQuantities && option.Id == selectedReturnId) ?? ReturnOptions[0];
        synchronizing = false;
        OnPropertyChanged(nameof(HasNoReturnLines));
        OnPropertyChanged(nameof(ReturnTotal));
    }

    private void FilterNotes()
    {
        var selectedId = SelectedNote?.Id;
        var search = SearchText.Trim();
        RecentNotes.Clear();
        foreach (var note in notes)
        {
            var purchase = purchasesById.GetValueOrDefault(note.PurchaseInvoiceId);
            if (purchase is null) continue;
            if (search.Length > 0 && !($"{note.NoteNumber} {note.SupplierDocumentNumber} {purchase.SupplierName} {purchase.PurchaseNumber} {note.Reason}")
                    .Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            var status = note.Kind == SupplierNoteKind.PurchaseReturnDebit
                ? creditedReturnIds.Contains(note.Id) ? "Supplier credit received" : "Awaiting supplier credit"
                : note.RelatedReturnNoteId.HasValue ? "Linked to return · balance already adjusted" : "Balance adjusted";
            RecentNotes.Add(new(note, purchase.SupplierName, purchase.PurchaseNumber, status));
        }
        SelectedNote = RecentNotes.FirstOrDefault(note => note.Id == selectedId);
        OnPropertyChanged(nameof(HasNoNotes));
    }

    [RelayCommand] private void ShowReturns() => IsReturnMode = true;
    [RelayCommand] private void ShowSupplierNotes() => IsReturnMode = false;
    [RelayCommand] private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = StatusMessage = string.Empty;
        if (SelectedPurchase is null || NoteDate is null)
        { ErrorMessage = "Choose an original purchase and a document date."; return; }
        IsBusy = true;
        try
        {
            var date = DateTime.SpecifyKind(NoteDate.Value.Date, DateTimeKind.Local).ToUniversalTime();
            var note = IsReturnMode
                ? await service.PostReturnAsync(new(operationId, SelectedPurchase.Id, date, Reason,
                    ReturnLines.Where(line => line.Quantity != 0).Select(line => new ReturnLineRequest(line.Id, line.Quantity)).ToList()))
                : await service.PostAdjustmentAsync(new(operationId, SelectedPurchase.Id,
                    SelectedNoteType?.Kind ?? SupplierNoteKind.SupplierCredit, date, SupplierReference, Reason,
                    TaxableAmount, CgstAmount, SgstAmount, IgstAmount, HasLinkedReturn ? SelectedReturn!.Id : null));
            // Reset after posting, before refreshing, so a failed refresh cannot repost the document.
            operationId = Guid.NewGuid();
            Reason = SupplierReference = string.Empty;
            foreach (var line in ReturnLines) line.Quantity = 0;
            TaxableAmount = CgstAmount = SgstAmount = IgstAmount = 0;
            SelectedReturn = null;
            await LoadDataAsync();
            SelectedNote = RecentNotes.FirstOrDefault(row => row.Id == note.Id);
            StatusMessage = $"{note.NoteNumber} recorded. " + (IsReturnMode
                ? "Stock returned and supplier balance reduced. Record the supplier credit when received."
                : note.RelatedReturnNoteId.HasValue ? "Supplier credit linked; stock and balance were already adjusted by the return."
                : "Supplier balance updated; stock unchanged.");
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or DbUpdateException)
        { ErrorMessage = $"Could not record note: {exception.GetBaseException().Message}"; }
        finally { IsBusy = false; }
    }
}
