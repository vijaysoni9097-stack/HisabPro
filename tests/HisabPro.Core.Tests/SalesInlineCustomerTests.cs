using HisabPro.Core.Business;
using HisabPro.Core.Inventory;
using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class SalesInlineCustomerTests
{
    [Theory]
    [InlineData("9876543210", "+919876543210")]
    [InlineData("+91 98765-43210", "+919876543210")]
    [InlineData("919876543210", "+919876543210")]
    [InlineData("0091 (98765) 43210", "+919876543210")]
    [InlineData("09876543210", "+919876543210")]
    [InlineData("+1 (415) 555-0123", "+14155550123")]
    public void NormalizesPhoneFormatsToAnExactInternationalIdentity(string input, string expected)
        => Assert.Equal(expected, CustomerPhone.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("98765")]
    [InlineData("+91ABC9876543210")]
    [InlineData("91+9876543210")]
    [InlineData("++919876543210")]
    [InlineData("+0000000000")]
    [InlineData("14155550123")]
    [InlineData("+1234567890123456")]
    public void RejectsIncompleteOrAmbiguousPhones(string input)
        => Assert.False(CustomerPhone.TryNormalize(input, out _));

    [Fact]
    public async Task PhoneLookupFillsExistingNameAndOptionalDetailsAndPreservesFormattingOnlyEdits()
    {
        using var fixture = new SalesFixture();
        await fixture.AddCustomerAsync(new Customer
        {
            Name = "Asha Textiles", PhoneNumber = "98765 43210", Gstin = "29ABCDE1234F1Z5",
            StateCode = "29", HasWhatsAppConsent = true
        });
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "+91 98765-43210";
        Assert.Equal("Asha Textiles", vm.CustomerName);
        Assert.Equal("29ABCDE1234F1Z5", vm.CustomerGstin);
        Assert.Equal("29", vm.PlaceOfSupplyStateCode);
        Assert.True(vm.CustomerWhatsAppConsent);
        vm.CustomerName = "Asha New Name";
        vm.CustomerPhoneNumber = "9876543210";
        Assert.Equal("Asha New Name", vm.CustomerName);
        await vm.CheckCustomerPhoneCommand.ExecuteAsync(null);
        Assert.Equal("Asha New Name", vm.CustomerName);
        Assert.Equal("Update customer", vm.CustomerSaveButtonText);
    }

    [Fact]
    public async Task ChangingThePhoneClearsMatchedIdentityAndConsentAndDoesNotUseLastTenDigits()
    {
        using var fixture = new SalesFixture();
        await fixture.AddCustomerAsync(new Customer
        {
            Name = "Existing", PhoneNumber = "+919876543210", Gstin = "29ABCDE1234F1Z5",
            StateCode = "29", HasWhatsAppConsent = true
        });
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerPhoneNumber = "+449876543210";
        Assert.Null(vm.SelectedCustomer);
        Assert.Empty(vm.CustomerName);
        Assert.Empty(vm.CustomerGstin);
        Assert.False(vm.CustomerWhatsAppConsent);
        Assert.Equal("27", vm.PlaceOfSupplyStateCode);
        vm.CustomerName = "New customer";
        vm.CustomerPhoneNumber = "8765432109";
        Assert.Equal("New customer", vm.CustomerName);
        vm.ClearCustomerCommand.Execute(null);
        Assert.Empty(vm.CustomerPhoneNumber);
        Assert.Empty(vm.CustomerName);
    }

    [Fact]
    public async Task PaidInvoiceCreatesAndLinksCustomerWithoutGstAndRetainsASnapshot()
    {
        using var fixture = new SalesFixture();
        var vm = fixture.ViewModel;
        await fixture.PrepareInvoiceAsync();
        vm.CustomerName = "New customer";
        vm.CustomerPhoneNumber = "9876543210";
        vm.AmountPaid = vm.GrandTotal;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using (var database = fixture.CreateDatabase())
        {
            var customer = await database.Customers.SingleAsync();
            var invoice = await database.SalesInvoices.SingleAsync();
            Assert.Equal(customer.Id, invoice.CustomerId);
            Assert.Equal("+919876543210", invoice.CustomerPhoneNumber);
            Assert.Null(invoice.CustomerGstin);
            Assert.Empty(await database.CustomerCreditNotes.ToListAsync());
            customer.Name = "Later name";
            customer.PhoneNumber = "+918765432109";
            await database.SaveChangesAsync();
        }
        using var saved = fixture.CreateDatabase();
        var snapshot = await saved.SalesInvoices.SingleAsync();
        Assert.Equal("New customer", snapshot.CustomerName);
        Assert.Equal("+919876543210", snapshot.CustomerPhoneNumber);
        Assert.Empty(vm.CustomerPhoneNumber);
        Assert.Empty(vm.Lines);
    }

    [Fact]
    public async Task UnpaidInvoiceCreatesNewCustomerAndCreditRecordTogether()
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Credit customer";
        vm.AmountPaid = 25;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        var note = await database.CustomerCreditNotes.Include(item => item.SalesInvoice).SingleAsync();
        Assert.Equal(75m, note.AmountDue);
        Assert.Equal(note.CustomerId, note.SalesInvoice!.CustomerId);
        Assert.Equal("+919876543210", note.PhoneNumber);
        Assert.Equal("Not sent", note.NotificationStatus);
        Assert.Equal(note.Id, Assert.Single(fixture.Notifications));
        Assert.Single(await database.Customers.ToListAsync());
    }

    [Fact]
    public async Task SavingCustomerInlinePreservesInvoiceDraftAndSubsequentInvoiceReusesRecord()
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Inline customer";
        vm.CustomerGstin = "29abcde1234f1z5";
        await vm.SaveCustomerCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Single(vm.Lines);
        Assert.Equal("29", vm.PlaceOfSupplyStateCode);
        Assert.NotNull(vm.SelectedCustomer);
        vm.AmountPaid = vm.GrandTotal;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        Assert.Single(await database.Customers.ToListAsync());
        var invoice = await database.SalesInvoices.SingleAsync();
        Assert.Equal("29ABCDE1234F1Z5", invoice.CustomerGstin);
        Assert.Equal("29", invoice.PlaceOfSupplyStateCode);
    }

    [Fact]
    public async Task ExistingCustomerUpdatePreservesOtherDetailsIncludingArchivedStatus()
    {
        using var fixture = new SalesFixture();
        var id = await fixture.AddCustomerAsync(new Customer
        {
            Name = "Archived customer", PhoneNumber = "9876543210", IsActive = false,
            AddressLine1 = "Old address", Notes = "Keep these notes", CreditLimit = 2500,
            AlternatePhoneNumber = "8765432109", HasWhatsAppConsent = true
        });
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "+919876543210";
        vm.CustomerName = "Updated name";
        vm.CustomerWhatsAppConsent = false;
        await vm.SaveCustomerCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        var saved = await database.Customers.SingleAsync();
        Assert.Equal(id, saved.Id);
        Assert.Equal("Updated name", saved.Name);
        Assert.Equal("Old address", saved.AddressLine1);
        Assert.Equal("Keep these notes", saved.Notes);
        Assert.Equal(2500, saved.CreditLimit);
        Assert.Equal("8765432109", saved.AlternatePhoneNumber);
        Assert.False(saved.IsActive);
        Assert.False(saved.HasWhatsAppConsent);
    }

    [Fact]
    public async Task DuplicateLegacyPhonesRequireExplicitSelectionAndDoNotCreateAnotherRecord()
    {
        using var fixture = new SalesFixture();
        await fixture.AddCustomerAsync(new Customer { Name = "First", PhoneNumber = "9876543210" });
        await fixture.AddCustomerAsync(new Customer { Name = "Second", PhoneNumber = "+919876543210" });
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Unresolved";
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("Choose the correct customer", vm.ErrorMessage);
        Assert.True(vm.HasMultipleCustomerMatches);
        Assert.Null(vm.SelectedCustomer);
        vm.SelectedCustomer = vm.MatchingCustomers.Single(item => item.Name == "Second");
        Assert.Equal("Second", vm.CustomerName);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        Assert.Equal(2, await database.Customers.CountAsync());
        Assert.Equal("Second", (await database.SalesInvoices.SingleAsync()).CustomerName);
    }

    [Fact]
    public async Task CachedConsentDoesNotReenableAConsentRevokedSinceLookup()
    {
        using var fixture = new SalesFixture();
        var id = await fixture.AddCustomerAsync(new Customer
        {
            Name = "Existing", PhoneNumber = "9876543210", HasWhatsAppConsent = true
        });
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        Assert.True(vm.CustomerWhatsAppConsent);
        using (var database = fixture.CreateDatabase())
        {
            (await database.Customers.FindAsync(id))!.HasWhatsAppConsent = false;
            await database.SaveChangesAsync();
        }
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.False((await saved.Customers.SingleAsync()).HasWhatsAppConsent);
        Assert.Equal("Not sent", (await saved.CustomerCreditNotes.SingleAsync()).NotificationStatus);
    }

    [Fact]
    public async Task InvoiceStorageFailureRollsBackNewCustomerAndLeavesDraftForRetry()
    {
        using var fixture = new SalesFixture();
        using (var database = fixture.CreateDatabase())
            await database.Database.ExecuteSqlRawAsync("CREATE TRIGGER RejectInvoice BEFORE INSERT ON SalesInvoices BEGIN SELECT RAISE(ABORT, 'Test storage failure'); END;");
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Unsaved customer";
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.False(vm.IsBusy);
        Assert.Single(vm.Lines);
        Assert.Equal("Unsaved customer", vm.CustomerName);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.Customers.ToListAsync());
        Assert.Empty(await saved.SalesInvoices.ToListAsync());
        Assert.Empty(await saved.CustomerCreditNotes.ToListAsync());
    }

    [Fact]
    public async Task InsufficientStockDoesNotSaveANewCustomerOrInvoice()
    {
        using var fixture = new SalesFixture();
        using (var database = fixture.CreateDatabase())
        {
            database.Products.Add(new Product { Name = "No stock", Sku = "EMPTY", BaseUnitCode = "each", SellingPrice = 100,
                Category = new ProductCategory { Name = "General" } });
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedProduct = Assert.Single(vm.Products);
        vm.AddSelectedProductCommand.Execute(null);
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "New customer";
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("Not enough stock", vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.Customers.ToListAsync());
        Assert.Empty(await saved.SalesInvoices.ToListAsync());
        Assert.Empty(await saved.StockMovements.ToListAsync());
    }

    [Theory]
    [InlineData("98765", "", "phone")]
    [InlineData("9876543210", "invalid", "GSTIN")]
    public async Task InvalidCustomerDetailsPreventInvoiceAndCustomerWrites(string phone, string gstin, string error)
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerName = "New customer";
        vm.CustomerPhoneNumber = phone;
        vm.CustomerGstin = gstin;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains(error, vm.ErrorMessage);
        await vm.SaveCustomerCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        using var database = fixture.CreateDatabase();
        Assert.Empty(await database.Customers.ToListAsync());
        Assert.Empty(await database.SalesInvoices.ToListAsync());
    }

    [Fact]
    public async Task GstAlreadyOwnedByAnotherPhoneProducesAClearError()
    {
        using var fixture = new SalesFixture();
        await fixture.AddCustomerAsync(new Customer { Name = "GST owner", PhoneNumber = "8765432109", Gstin = "27ABCDE1234F1Z5" });
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Another customer";
        vm.CustomerGstin = "27ABCDE1234F1Z5";
        await vm.SaveCustomerCommand.ExecuteAsync(null);
        Assert.Contains("GSTIN belongs to another customer", vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        Assert.Single(await database.Customers.ToListAsync());
    }

    [Fact]
    public async Task PaidWalkInNeedsNoCustomerButUnpaidSaleNeedsContactDetails()
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        Assert.Equal("27", vm.PlaceOfSupplyStateCode);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("phone and name", vm.ErrorMessage);
        vm.AmountPaid = vm.GrandTotal;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        var invoice = await database.SalesInvoices.SingleAsync();
        Assert.Equal("Walk-in customer", invoice.CustomerName);
        Assert.Null(invoice.CustomerId);
        Assert.Empty(await database.Customers.ToListAsync());
    }

    [Fact]
    public async Task ReadOnlyModePreventsInlineCustomerAndInvoiceSaves()
    {
        using var fixture = new SalesFixture();
        var vm = new SalesViewModel(fixture.CreateDatabase, () => false, _ => Task.CompletedTask);
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Blocked";
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[0].UnitPrice = 100;
        await vm.SaveCustomerCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        using var database = fixture.CreateDatabase();
        Assert.Empty(await database.Customers.ToListAsync());
        Assert.Empty(await database.SalesInvoices.ToListAsync());
    }

    [Fact]
    public async Task MigrationPreservesHistoryAndBackfillsOnlyReliablyLinkedCreditInvoices()
    {
        using var fixture = new SalesFixture(migrateLatest: false);
        using (var old = fixture.CreateDatabase())
        {
            await old.GetService<IMigrator>().MigrateAsync("20261106025610_SupplierReturnsAndExpenses");
            old.Customers.Add(new Customer { Name = "Current name", PhoneNumber = "8765432109" });
            await old.SaveChangesAsync();
            await old.Database.ExecuteSqlRawAsync("""
                INSERT INTO SalesInvoices (Id, InvoiceNumber, IssuedAtUtc, CustomerName, SellerStateCode, PlaceOfSupplyStateCode, PricesIncludeGst, TaxableAmount, DiscountAmount, CgstAmount, SgstAmount, IgstAmount, GrandTotal, AmountPaid, PaymentMode)
                VALUES (1, 'OLD-1', '2026-01-01', 'Historical name', '27', '27', 0, '100', '0', '0', '0', '0', '100', '0', 'Credit'),
                       (2, 'OLD-2', '2026-01-01', 'Current name', '27', '27', 0, '100', '0', '0', '0', '0', '100', '100', 'Cash');
                INSERT INTO CustomerCreditNotes (SalesInvoiceId, CustomerId, CustomerName, PhoneNumber, AmountDue, CreatedAtUtc, NotificationStatus)
                VALUES (1, 1, 'Historical name', '9876543210', '100', '2026-01-01', 'Not sent');
                """);
        }
        using var database = fixture.CreateDatabase();
        await database.Database.MigrateAsync();
        var invoices = await database.SalesInvoices.OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(2, invoices.Count);
        Assert.Equal(1, invoices[0].CustomerId);
        Assert.Equal("9876543210", invoices[0].CustomerPhoneNumber);
        Assert.Equal("Historical name", invoices[0].CustomerName);
        Assert.Null(invoices[1].CustomerId);
        Assert.Null(invoices[1].CustomerPhoneNumber);
        Assert.Single(await database.CustomerCreditNotes.ToListAsync());
        Assert.False(database.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ZeroGstInvoiceSavesWithoutAnyStateCodesForExistingCustomers(bool fullyPaid)
    {
        using var fixture = new SalesFixture();
        using (var database = fixture.CreateDatabase())
        {
            (await database.BusinessConfigurations.SingleAsync()).StateCode = null;
            await database.SaveChangesAsync();
        }
        await fixture.AddCustomerAsync(new Customer { Name = "Existing customer", PhoneNumber = "9876543210" });
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        Assert.Empty(vm.SellerStateCode);
        Assert.Empty(vm.PlaceOfSupplyStateCode);
        Assert.Empty(vm.CustomerGstin);
        Assert.False(vm.RequiresGstStateCodes);
        vm.AmountPaid = fullyPaid ? vm.GrandTotal : 25;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        var invoice = await saved.SalesInvoices.Include(item => item.Lines).SingleAsync();
        Assert.Empty(invoice.SellerStateCode);
        Assert.Empty(invoice.PlaceOfSupplyStateCode);
        Assert.Null(invoice.CustomerGstin);
        Assert.Equal(100, invoice.GrandTotal);
        Assert.Equal(0, invoice.CgstAmount + invoice.SgstAmount + invoice.IgstAmount);
        Assert.Single(await saved.Customers.ToListAsync());
        if (fullyPaid) Assert.Empty(await saved.CustomerCreditNotes.ToListAsync());
        else Assert.Equal(75, (await saved.CustomerCreditNotes.SingleAsync()).AmountDue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TurningOffGstUsesZeroTaxForTheInvoiceAndKeepsCatalogRates(bool pricesIncludeGst)
    {
        using var fixture = new SalesFixture();
        using (var database = fixture.CreateDatabase())
        {
            (await database.BusinessConfigurations.SingleAsync()).StateCode = null;
            var product = new Product { Name = "Taxed catalog item", Sku = "TAXED", BaseUnitCode = "each",
                Category = new ProductCategory { Name = "General" }, SellingPrice = 100, GstRatePercent = 18 };
            database.Products.Add(product);
            database.StockMovements.Add(new StockMovement { Product = product, Type = StockMovementType.Opening,
                QuantityInBaseUnit = 5, BaseUnitCode = "each", Reference = "OPEN" });
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedProduct = Assert.Single(vm.Products);
        vm.AddSelectedProductCommand.Execute(null);
        var line = Assert.Single(vm.Lines);
        line.Quantity = 2;
        line.DiscountPercent = 10;
        vm.PricesIncludeGst = pricesIncludeGst;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "New customer";
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("state codes", vm.ErrorMessage);
        Assert.True(vm.IsGstDetailsExpanded);
        vm.ApplyGst = false;
        Assert.Empty(vm.ErrorMessage);
        Assert.False(line.IsGstEnabled);
        Assert.Equal(180, vm.GrandTotal);
        Assert.Equal(20, vm.DiscountTotal);
        Assert.Equal(0, vm.TotalGst);
        vm.ApplyGst = true;
        Assert.True(line.IsGstEnabled);
        Assert.Equal(18, line.GstRatePercent);
        Assert.True(vm.TotalGst > 0);
        vm.ApplyGst = false;
        vm.AmountPaid = 100;
        await vm.LoadAsync();
        Assert.False(vm.ApplyGst); // Refresh/navigation must preserve the draft tax choice.
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        var invoice = await saved.SalesInvoices.Include(item => item.Lines).SingleAsync();
        Assert.False(invoice.PricesIncludeGst);
        Assert.Equal(180, invoice.GrandTotal);
        Assert.Equal(180, invoice.TaxableAmount);
        Assert.Equal(0, invoice.CgstAmount + invoice.SgstAmount + invoice.IgstAmount);
        Assert.Equal(0, Assert.Single(invoice.Lines).GstRatePercent);
        Assert.Equal(18, (await saved.Products.SingleAsync()).GstRatePercent);
        Assert.Equal(3, StockBalance.Calculate(await saved.StockMovements.ToListAsync()));
        Assert.Equal(80, (await saved.CustomerCreditNotes.SingleAsync()).AmountDue);
    }

    [Theory]
    [InlineData("27", 9, 9, 0)]
    [InlineData("29", 0, 0, 18)]
    public async Task TaxedInvoiceRequiresStateCodesButNeverRequiresCustomerGstin(string supplyState, int cgst, int sgst, int igst)
    {
        using var fixture = new SalesFixture();
        using (var database = fixture.CreateDatabase())
        {
            (await database.BusinessConfigurations.SingleAsync()).StateCode = null;
            await database.SaveChangesAsync();
        }
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.Lines[0].GstRatePercent = 18;
        vm.AmountPaid = vm.GrandTotal;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("GST settings", vm.ErrorMessage);
        Assert.True(vm.IsGstDetailsExpanded);
        using (var database = fixture.CreateDatabase()) Assert.Empty(await database.SalesInvoices.ToListAsync());
        vm.SellerStateCode = "27";
        vm.PlaceOfSupplyStateCode = supplyState;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        var invoice = await saved.SalesInvoices.SingleAsync();
        Assert.Null(invoice.CustomerGstin);
        Assert.Equal(118, invoice.GrandTotal);
        Assert.Equal(cgst, invoice.CgstAmount);
        Assert.Equal(sgst, invoice.SgstAmount);
        Assert.Equal(igst, invoice.IgstAmount);
        Assert.Equal("27", invoice.SellerStateCode);
        Assert.Equal(supplyState, invoice.PlaceOfSupplyStateCode);
    }

    [Theory]
    [InlineData("NA")]
    [InlineData("Not registered")]
    [InlineData("27ABCDE1234F1Z5")]
    public async Task NonGstSaleIgnoresSavedGstinAndReturnsCashChangeWithoutOverstatingCollections(string savedGstin)
    {
        using var fixture = new SalesFixture();
        var customerId = await fixture.AddCustomerAsync(new Customer
        {
            Name = "Existing customer", PhoneNumber = "9876543210", Gstin = savedGstin,
            StateCode = "29", AddressLine1 = "Keep address", Notes = "Keep notes"
        });
        using (var database = fixture.CreateDatabase())
        {
            (await database.BusinessConfigurations.SingleAsync()).StateCode = null;
            var category = new ProductCategory { Name = "General" };
            foreach (var (sku, price) in new[] { ("ITEM-16A", 12m), ("ITEM-20A", 15m) })
            {
                var product = new Product { Name = sku, Sku = sku, BaseUnitCode = "each", Category = category,
                    SellingPrice = price, GstRatePercent = 18 };
                database.StockMovements.Add(new StockMovement { Product = product, Type = StockMovementType.Opening,
                    QuantityInBaseUnit = 20, BaseUnitCode = "each", Reference = "OPEN-" + sku });
            }
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "9876543210";
        Assert.Equal(savedGstin, vm.CustomerGstin);
        foreach (var product in vm.Products.ToList())
        {
            vm.SelectedProduct = product;
            vm.AddSelectedProductCommand.Execute(null);
            vm.Lines.Last().Quantity = product.Sku == "ITEM-16A" ? 8 : 12;
        }
        vm.ApplyGst = false;
        vm.AmountPaid = 300;
        Assert.Equal(276, vm.GrandTotal);
        Assert.Equal(0, vm.BalanceDue);
        Assert.Equal(24, vm.ChangeDue);
        Assert.True(vm.HasChangeDue);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Contains("Change to return: ₹24.00", vm.StatusMessage);
        using var saved = fixture.CreateDatabase();
        var invoice = await saved.SalesInvoices.Include(item => item.Lines).SingleAsync();
        Assert.Equal(276, invoice.GrandTotal);
        Assert.Equal(276, invoice.AmountPaid);
        Assert.Null(invoice.CustomerGstin);
        Assert.All(invoice.Lines, line => Assert.Equal(0, line.GstRatePercent));
        Assert.Empty(await saved.CustomerCreditNotes.ToListAsync());
        var customer = await saved.Customers.SingleAsync();
        Assert.Equal(customerId, customer.Id);
        Assert.Equal(savedGstin, customer.Gstin);
        Assert.Equal("29", customer.StateCode);
        Assert.Equal("Keep address", customer.AddressLine1);
        Assert.Equal("Keep notes", customer.Notes);
        var products = await saved.Products.OrderBy(item => item.Sku).ToListAsync();
        var movements = await saved.StockMovements.ToListAsync();
        Assert.Equal(12, StockBalance.Calculate(movements.Where(item => item.ProductId == products[0].Id)));
        Assert.Equal(8, StockBalance.Calculate(movements.Where(item => item.ProductId == products[1].Id)));
        Assert.All(products, product => Assert.Equal(18, product.GstRatePercent));
        var reports = new AccountsReportsViewModel(fixture.CreateDatabase);
        await reports.LoadAsync();
        Assert.False(reports.HasError, reports.ErrorMessage);
        Assert.Equal(276, reports.SalesCollected);
        Assert.Equal(0, reports.CustomerReceivables);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NonGstNewCustomerIgnoresGstinDraftForInlineSaveAndInvoice(bool saveCustomerFirst)
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "New customer";
        vm.CustomerGstin = "not a GSTIN";
        vm.ApplyGst = false;
        vm.AmountPaid = 25;
        if (saveCustomerFirst)
        {
            await vm.SaveCustomerCommand.ExecuteAsync(null);
            Assert.False(vm.HasError, vm.ErrorMessage);
        }
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Null((await saved.Customers.SingleAsync()).Gstin);
        Assert.Null((await saved.SalesInvoices.SingleAsync()).CustomerGstin);
        Assert.Equal(75, (await saved.CustomerCreditNotes.SingleAsync()).AmountDue);
    }

    [Fact]
    public async Task NonGstWalkInIgnoresUnusedGstinAndDoesNotRequireACustomerName()
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerGstin = "old draft";
        vm.ApplyGst = false;
        vm.AmountPaid = 100;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Null((await saved.SalesInvoices.SingleAsync()).CustomerGstin);
        Assert.Empty(await saved.Customers.ToListAsync());
    }

    [Fact]
    public async Task GstEnabledStillValidatesCustomerGstinAndShowsItsField()
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.CustomerPhoneNumber = "9876543210";
        vm.CustomerName = "Customer";
        vm.CustomerGstin = "invalid";
        vm.ApplyGst = false;
        vm.ApplyGst = true;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("GSTIN", vm.ErrorMessage);
        Assert.True(vm.IsCustomerGstExpanded);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.Customers.ToListAsync());
        Assert.Empty(await saved.SalesInvoices.ToListAsync());
    }

    [Theory]
    [InlineData("UPI")]
    [InlineData("Card")]
    [InlineData("Bank transfer")]
    [InlineData("Credit")]
    public async Task ExcessNonCashPaymentIsNotSilentlyTreatedAsReturnedCash(string mode)
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.SelectedPaymentMode = mode;
        vm.AmountPaid = 150;
        Assert.Equal(0, vm.ChangeDue);
        Assert.False(vm.HasChangeDue);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("exceeds the invoice total", vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.SalesInvoices.ToListAsync());
    }

    [Fact]
    public async Task ChangeAndBalanceUpdateWhenItemsOrPaymentModeChange()
    {
        using var fixture = new SalesFixture();
        await fixture.PrepareInvoiceAsync();
        var vm = fixture.ViewModel;
        vm.AmountPaid = 300;
        Assert.Equal(200, vm.ChangeDue);
        vm.Lines[0].Quantity = 2;
        Assert.Equal(100, vm.ChangeDue);
        vm.SelectedPaymentMode = "Card";
        Assert.Equal(0, vm.ChangeDue);
        Assert.False(vm.HasChangeDue);
        vm.SelectedPaymentMode = "Cash";
        Assert.Equal(100, vm.ChangeDue);
        vm.AmountPaid = 50;
        Assert.Equal(150, vm.BalanceDue);
        Assert.Equal(0, vm.ChangeDue);
    }

    private sealed class SalesFixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public SalesViewModel ViewModel { get; }
        public List<int> Notifications { get; } = [];

        public SalesFixture(bool migrateLatest = true)
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            if (migrateLatest)
            {
                using var database = CreateDatabase();
                database.Database.Migrate();
                database.BusinessConfigurations.Add(new BusinessConfiguration { Id = 1, BusinessName = "Test business", StateCode = "27" });
                database.SaveChanges();
            }
            ViewModel = new SalesViewModel(CreateDatabase, () => true, id => { Notifications.Add(id); return Task.CompletedTask; });
        }

        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<int> AddCustomerAsync(Customer customer)
        {
            using var database = CreateDatabase();
            database.Customers.Add(customer);
            await database.SaveChangesAsync();
            return customer.Id;
        }
        public async Task PrepareInvoiceAsync()
        {
            await ViewModel.LoadAsync();
            Assert.False(ViewModel.HasError, ViewModel.ErrorMessage);
            ViewModel.AddManualLineCommand.Execute(null);
            ViewModel.Lines[0].ItemName = "Item";
            ViewModel.Lines[0].UnitPrice = 100;
        }
        public void Dispose() => connection.Dispose();
    }
}
