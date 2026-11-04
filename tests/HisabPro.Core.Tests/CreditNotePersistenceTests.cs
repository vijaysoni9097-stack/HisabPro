using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class CreditNotePersistenceTests
{
    [Fact]
    public async Task MigrationAddsOptInAndPersistsCreditNoteLinkedToInvoiceAndCustomer()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<HisabProDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var database = new HisabProDbContext(options);
        await database.Database.MigrateAsync();
        var customer = new Customer
        {
            Name = "Asha Textiles",
            PhoneNumber = "+14155550123",
            HasWhatsAppConsent = true
        };
        var invoice = new SalesInvoice
        {
            InvoiceNumber = "HP-2026-000001",
            CustomerName = customer.Name,
            SellerStateCode = "27",
            PlaceOfSupplyStateCode = "27",
            PaymentMode = "Credit",
            GrandTotal = 100m,
            AmountPaid = 20m
        };
        database.Customers.Add(customer);
        database.SalesInvoices.Add(invoice);
        database.CustomerCreditNotes.Add(new CustomerCreditNote
        {
            SalesInvoice = invoice,
            Customer = customer,
            CustomerName = customer.Name,
            PhoneNumber = customer.PhoneNumber,
            AmountDue = 80m,
            NotificationStatus = "Pending"
        });
        await database.SaveChangesAsync();

        var savedNote = await database.CustomerCreditNotes
            .Include(note => note.Customer)
            .Include(note => note.SalesInvoice)
            .SingleAsync();

        Assert.Equal(80m, savedNote.AmountDue);
        Assert.True(savedNote.Customer!.HasWhatsAppConsent);
        Assert.Equal("HP-2026-000001", savedNote.SalesInvoice!.InvoiceNumber);
        Assert.Equal("Pending", savedNote.NotificationStatus);
    }
}
