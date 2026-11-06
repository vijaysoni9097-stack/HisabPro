using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Infrastructure.Accounting;

public sealed record ReturnLineRequest(int PurchaseInvoiceLineId, decimal Quantity);
public sealed record SupplierReturnRequest(Guid OperationId, int PurchaseInvoiceId, DateTime DocumentDateUtc,
    string Reason, IReadOnlyList<ReturnLineRequest> Lines);
public sealed record SupplierAdjustmentRequest(Guid OperationId, int PurchaseInvoiceId, SupplierNoteKind Kind,
    DateTime DocumentDateUtc, string SupplierDocumentNumber, string Reason, decimal TaxableAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount, int? RelatedReturnNoteId = null);

public sealed class SupplierNotesService
{
    private readonly Func<HisabProDbContext> createDatabase;
    private readonly Func<bool> canWrite;

    public SupplierNotesService(Func<HisabProDbContext> createDatabase, Func<bool>? canWrite = null)
    {
        this.createDatabase = createDatabase;
        this.canWrite = canWrite ?? (() => LicenseRuntime.CanWrite);
    }

    public async Task<SupplierNote> PostReturnAsync(SupplierReturnRequest request)
    {
        EnsureCanWrite();
        ValidateHeader(request.OperationId, request.Reason, request.DocumentDateUtc);
        if (request.Lines.Count == 0 || request.Lines.Any(line => line.Quantity <= 0 ||
                decimal.Round(line.Quantity, 4) != line.Quantity) ||
            request.Lines.Select(line => line.PurchaseInvoiceLineId).Distinct().Count() != request.Lines.Count)
            throw new InvalidOperationException("Select at least one item and enter a positive return quantity (up to 4 decimal places) once per purchase line.");

        await using var database = createDatabase();
        await using var transaction = await database.Database.BeginTransactionAsync();
        var existing = await database.SupplierNotes.Include(note => note.Lines)
            .SingleOrDefaultAsync(note => note.OperationId == request.OperationId);
        if (existing is not null)
            return CheckExisting(existing, request.PurchaseInvoiceId, SupplierNoteKind.PurchaseReturnDebit);

        var purchase = await LoadPurchaseAsync(database, request.PurchaseInvoiceId, request.DocumentDateUtc);
        var priorLines = await database.SupplierNoteLines.AsNoTracking()
            .Where(line => line.SupplierNote!.PurchaseInvoiceId == purchase.Id).ToListAsync();
        var note = await CreateNoteAsync(database, request.OperationId, purchase.Id,
            SupplierNoteKind.PurchaseReturnDebit, request.DocumentDateUtc, request.Reason);
        foreach (var requestedLine in request.Lines)
        {
            var original = purchase.Lines.SingleOrDefault(line => line.Id == requestedLine.PurchaseInvoiceLineId);
            if (original?.ProductId is not int productId || original.Quantity <= 0)
                throw new InvalidOperationException("Return items must belong to the selected purchase and have a catalog product.");
            var previous = priorLines.Where(line => line.PurchaseInvoiceLineId == original.Id).ToList();
            var remaining = original.Quantity - previous.Sum(line => line.Quantity);
            if (requestedLine.Quantity > remaining)
                throw new InvalidOperationException($"{original.ItemName}: only {remaining:0.####} {original.UnitCode} remain returnable on this purchase.");
            var product = await database.Products.SingleAsync(item => item.Id == productId);
            if (product.BaseUnitCode != original.UnitCode)
                throw new InvalidOperationException($"{original.ItemName}: the purchase unit differs from the current stock unit.");
            if (original.TaxableAmount + original.CgstAmount + original.SgstAmount + original.IgstAmount != original.LineTotal)
                throw new InvalidOperationException($"{original.ItemName}: the original purchase amounts do not reconcile. Check the imported purchase before returning it.");

            decimal Allocate(decimal amount, Func<SupplierNoteLine, decimal> selector) =>
                requestedLine.Quantity == remaining ? amount - previous.Sum(selector)
                    : Math.Min(amount - previous.Sum(selector), GstCalculator.RoundCurrency(amount * requestedLine.Quantity / original.Quantity));
            var line = new SupplierNoteLine
            {
                PurchaseInvoiceLineId = original.Id, ProductId = productId,
                ItemName = original.ItemName, UnitCode = original.UnitCode, HsnSac = original.HsnSac,
                Quantity = requestedLine.Quantity,
                TaxableAmount = Allocate(original.TaxableAmount, item => item.TaxableAmount),
                CgstAmount = Allocate(original.CgstAmount, item => item.CgstAmount),
                SgstAmount = Allocate(original.SgstAmount, item => item.SgstAmount),
                IgstAmount = Allocate(original.IgstAmount, item => item.IgstAmount)
            };
            line.TotalAmount = line.TaxableAmount + line.CgstAmount + line.SgstAmount + line.IgstAmount;
            note.Lines.Add(line);
        }

        // Check the combined quantity when the same product occurs on several purchase lines.
        foreach (var group in note.Lines.GroupBy(line => line.ProductId))
        {
            var current = StockBalance.Calculate(await database.StockMovements.AsNoTracking()
                .Where(movement => movement.ProductId == group.Key).ToListAsync());
            if (group.Sum(line => line.Quantity) > current)
                throw new InvalidOperationException($"{group.First().ItemName}: return quantity exceeds the current stock of {current:0.####} {group.First().UnitCode}.");
            database.StockMovements.Add(new StockMovement
            {
                ProductId = group.Key, Type = StockMovementType.PurchaseReturn,
                QuantityInBaseUnit = group.Sum(line => line.Quantity), BaseUnitCode = group.First().UnitCode,
                Reference = note.NoteNumber, Notes = $"Return to {purchase.SupplierName}: {request.Reason.Trim()}",
                OccurredAtUtc = request.DocumentDateUtc
            });
        }
        note.TaxableAmount = note.Lines.Sum(line => line.TaxableAmount);
        note.CgstAmount = note.Lines.Sum(line => line.CgstAmount);
        note.SgstAmount = note.Lines.Sum(line => line.SgstAmount);
        note.IgstAmount = note.Lines.Sum(line => line.IgstAmount);
        note.TotalAmount = note.Lines.Sum(line => line.TotalAmount);
        var priorNotes = await database.SupplierNotes.AsNoTracking()
            .Where(item => item.PurchaseInvoiceId == purchase.Id).ToListAsync();
        if (note.TotalAmount > purchase.GrandTotal + priorNotes.Sum(item => item.PayableChange))
            throw new InvalidOperationException("This return exceeds the remaining purchase value after earlier credits. Review the existing notes first.");
        database.SupplierNotes.Add(note);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        return note;
    }

    public async Task<SupplierNote> PostAdjustmentAsync(SupplierAdjustmentRequest request)
    {
        EnsureCanWrite();
        ValidateHeader(request.OperationId, request.Reason, request.DocumentDateUtc);
        if (request.Kind is not (SupplierNoteKind.SupplierCredit or SupplierNoteKind.SupplierDebit))
            throw new InvalidOperationException("Choose a supplier credit note or supplier debit note.");
        if (string.IsNullOrWhiteSpace(request.SupplierDocumentNumber) || request.SupplierDocumentNumber.Trim().Length > 80)
            throw new InvalidOperationException("Enter the supplier's document number (up to 80 characters).");
        await using var database = createDatabase();
        await using var transaction = await database.Database.BeginTransactionAsync();
        var existing = await database.SupplierNotes.SingleOrDefaultAsync(note => note.OperationId == request.OperationId);
        if (existing is not null) return CheckExisting(existing, request.PurchaseInvoiceId, request.Kind);
        var purchase = await LoadPurchaseAsync(database, request.PurchaseInvoiceId, request.DocumentDateUtc);
        var reference = request.SupplierDocumentNumber.Trim().ToUpperInvariant();
        var matchingReferences = await database.SupplierNotes.AsNoTracking().Include(note => note.PurchaseInvoice)
            .Where(note => note.Kind == request.Kind && note.SupplierDocumentNumber != null &&
                           note.SupplierDocumentNumber.ToUpper() == reference).ToListAsync();
        if (matchingReferences.Any(note => SameSupplier(note.PurchaseInvoice!, purchase)))
            throw new InvalidOperationException("This supplier document number has already been recorded.");

        var note = await CreateNoteAsync(database, request.OperationId, purchase.Id, request.Kind,
            request.DocumentDateUtc, request.Reason);
        note.SupplierDocumentNumber = request.SupplierDocumentNumber.Trim();
        if (request.RelatedReturnNoteId is int returnId)
        {
            var returned = await database.SupplierNotes.SingleOrDefaultAsync(item => item.Id == returnId &&
                item.PurchaseInvoiceId == purchase.Id && item.Kind == SupplierNoteKind.PurchaseReturnDebit);
            if (request.Kind != SupplierNoteKind.SupplierCredit || returned is null)
                throw new InvalidOperationException("Only a supplier credit note can acknowledge a return from this purchase.");
            if (await database.SupplierNotes.AnyAsync(item => item.RelatedReturnNoteId == returnId))
                throw new InvalidOperationException("A supplier credit note has already been recorded for this return.");
            if (request.DocumentDateUtc.ToLocalTime().Date < returned.DocumentDateUtc.ToLocalTime().Date)
                throw new InvalidOperationException("The supplier credit date cannot be earlier than the linked return.");
            note.RelatedReturnNoteId = returned.Id;
            note.TaxableAmount = returned.TaxableAmount;
            note.CgstAmount = returned.CgstAmount;
            note.SgstAmount = returned.SgstAmount;
            note.IgstAmount = returned.IgstAmount;
        }
        else
        {
            var amounts = new[] { request.TaxableAmount, request.CgstAmount, request.SgstAmount, request.IgstAmount };
            if (amounts.Any(amount => amount < 0 || amount > 100000000 || decimal.Round(amount, 2) != amount) || amounts.Sum() <= 0)
                throw new InvalidOperationException("Enter a positive note value with non-negative amounts and at most 2 decimal places.");
            var interstate = purchase.SellerStateCode != purchase.SupplierStateCode;
            if ((interstate && (request.CgstAmount != 0 || request.SgstAmount != 0)) ||
                (!interstate && (request.IgstAmount != 0 || request.CgstAmount != request.SgstAmount)))
                throw new InvalidOperationException("The GST split must match the original purchase: IGST for interstate; equal CGST and SGST for intrastate.");
            note.TaxableAmount = request.TaxableAmount;
            note.CgstAmount = request.CgstAmount;
            note.SgstAmount = request.SgstAmount;
            note.IgstAmount = request.IgstAmount;
        }
        note.TotalAmount = note.TaxableAmount + note.CgstAmount + note.SgstAmount + note.IgstAmount;
        var previousNotes = await database.SupplierNotes.AsNoTracking()
            .Where(item => item.PurchaseInvoiceId == purchase.Id).ToListAsync();
        if (note.Kind == SupplierNoteKind.SupplierCredit &&
            (note.CgstAmount > purchase.CgstAmount + previousNotes.Sum(item => item.TaxSign * item.CgstAmount) ||
             note.SgstAmount > purchase.SgstAmount + previousNotes.Sum(item => item.TaxSign * item.SgstAmount) ||
             note.IgstAmount > purchase.IgstAmount + previousNotes.Sum(item => item.TaxSign * item.IgstAmount)))
            throw new InvalidOperationException("The credit tax exceeds the tax remaining on this purchase after earlier supplier notes.");
        if (note.PayableChange < 0 && note.TotalAmount > purchase.GrandTotal + previousNotes.Sum(item => item.PayableChange))
            throw new InvalidOperationException("This credit exceeds the remaining purchase value after existing returns and credits.");
        database.SupplierNotes.Add(note);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        return note;
    }

    private static bool SameSupplier(PurchaseInvoice first, PurchaseInvoice second) =>
        !string.IsNullOrWhiteSpace(first.SupplierGstin) && !string.IsNullOrWhiteSpace(second.SupplierGstin)
            ? string.Equals(first.SupplierGstin, second.SupplierGstin, StringComparison.OrdinalIgnoreCase)
            : string.Equals(first.SupplierName, second.SupplierName, StringComparison.OrdinalIgnoreCase);

    private static SupplierNote CheckExisting(SupplierNote note, int invoiceId, SupplierNoteKind kind)
    {
        if (note.PurchaseInvoiceId != invoiceId || note.Kind != kind)
            throw new InvalidOperationException("This submission has already been used for another document.");
        return note;
    }

    private static async Task<PurchaseInvoice> LoadPurchaseAsync(HisabProDbContext database, int id, DateTime date)
    {
        var purchase = await database.PurchaseInvoices.Include(invoice => invoice.Lines).SingleOrDefaultAsync(invoice => invoice.Id == id)
            ?? throw new InvalidOperationException("Select an existing purchase invoice.");
        if (date.ToLocalTime().Date < purchase.PurchasedAtUtc.ToLocalTime().Date)
            throw new InvalidOperationException("The note date cannot be earlier than the original purchase.");
        return purchase;
    }

    private static async Task<SupplierNote> CreateNoteAsync(HisabProDbContext database, Guid operationId,
        int purchaseId, SupplierNoteKind kind, DateTime date, string reason)
    {
        var sequence = (await database.SupplierNotes.MaxAsync(note => (int?)note.Id) ?? 0) + 1;
        var prefix = kind switch { SupplierNoteKind.PurchaseReturnDebit => "RDN", SupplierNoteKind.SupplierCredit => "SCN", _ => "SDN" };
        return new SupplierNote
        {
            OperationId = operationId, NoteNumber = $"{prefix}-{date:yyyy}-{sequence:000000}",
            Kind = kind, PurchaseInvoiceId = purchaseId, DocumentDateUtc = date, Reason = reason.Trim()
        };
    }

    private void EnsureCanWrite()
    {
        if (!canWrite()) throw new InvalidOperationException(LicenseRuntime.ReadOnlyMessage);
    }

    private static void ValidateHeader(Guid operationId, string reason, DateTime date)
    {
        if (operationId == Guid.Empty) throw new InvalidOperationException("A document submission ID is required.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new InvalidOperationException("Enter a reason (up to 1,000 characters).");
        if (date.Kind != DateTimeKind.Utc || date.ToLocalTime().Date > DateTime.Today)
            throw new InvalidOperationException("Choose a valid note date that is not in the future.");
    }
}
