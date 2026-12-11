using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class CustomersViewModelTests
{
    [Fact]
    public async Task SearchFindsCustomersByNameOrPhoneAndSelectionLoadsTheirFullSalesHistory()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<HisabProDbContext>()
            .UseSqlite(connection)
            .Options;
        int customerId;
        await using (var database = new HisabProDbContext(options))
        {
            await database.Database.EnsureCreatedAsync();
            var customer = new Customer
            {
                Name = "Asha Textiles",
                ContactPerson = "Asha Shah",
                PhoneNumber = "+919876543210",
                Gstin = "29ABCDE1234F1Z5",
                AddressLine1 = "14 Market Road",
                City = "Pune",
                State = "Maharashtra",
                StateCode = "29",
                PostalCode = "411001"
            };
            var otherCustomer = new Customer { Name = "Other customer", PhoneNumber = "+919123456789" };
            database.Customers.AddRange(customer, otherCustomer);
            database.SalesInvoices.AddRange(
                new()
                {
                    InvoiceNumber = "SALE-001",
                    Customer = customer,
                    CustomerName = customer.Name,
                    CustomerPhoneNumber = customer.PhoneNumber,
                    CustomerGstin = customer.Gstin,
                    SellerStateCode = "27",
                    PlaceOfSupplyStateCode = "29",
                    PaymentMode = "UPI",
                    TaxableAmount = 100,
                    CgstAmount = 0,
                    SgstAmount = 0,
                    IgstAmount = 18,
                    GrandTotal = 118,
                    AmountPaid = 50,
                    Lines =
                    {
                        new()
                        {
                            ItemName = "Cotton fabric",
                            UnitCode = "MTR",
                            HsnSac = "5208",
                            Quantity = 2,
                            UnitPrice = 59,
                            GstRatePercent = 18,
                            TaxableAmount = 100,
                            IgstAmount = 18,
                            LineTotal = 118
                        }
                    }
                },
                new()
                {
                    InvoiceNumber = "SALE-002",
                    Customer = otherCustomer,
                    CustomerName = otherCustomer.Name,
                    SellerStateCode = "27",
                    PlaceOfSupplyStateCode = "27",
                    PaymentMode = "Cash",
                    GrandTotal = 20,
                    AmountPaid = 20
                },
                new()
                {
                    InvoiceNumber = "SALE-LEGACY",
                    CustomerName = customer.Name,
                    CustomerPhoneNumber = "09876543210",
                    SellerStateCode = "27",
                    PlaceOfSupplyStateCode = "29",
                    PaymentMode = "Cash",
                    GrandTotal = 25,
                    AmountPaid = 25
                },
                new()
                {
                    InvoiceNumber = "SALE-UNLINKED",
                    CustomerName = customer.Name,
                    CustomerPhoneNumber = "09876543211",
                    SellerStateCode = "27",
                    PlaceOfSupplyStateCode = "29",
                    PaymentMode = "Cash",
                    GrandTotal = 10,
                    AmountPaid = 10
                });
            await database.SaveChangesAsync();
            customerId = customer.Id;
        }

        var viewModel = new CustomersViewModel(() => new HisabProDbContext(options));
        await viewModel.LoadAsync();

        Assert.False(viewModel.HasError, viewModel.ErrorMessage);
        Assert.Equal(2, viewModel.Customers.Count);
        Assert.Equal(2, viewModel.FilteredCustomers.Count);

        viewModel.SearchText = "Asha";
        var customerRow = Assert.Single(viewModel.FilteredCustomers);
        Assert.Equal(customerId, customerRow.Id);
        Assert.Equal(2, customerRow.SalesCount);
        Assert.Equal("14 Market Road, Pune, Maharashtra, 411001", customerRow.AddressSummary);

        viewModel.SearchText = "9876543210";
        Assert.Equal(customerId, Assert.Single(viewModel.FilteredCustomers).Id);

        await viewModel.SelectCustomerAsync(customerRow);

        Assert.Equal(2, viewModel.SalesHistory.Count);
        Assert.DoesNotContain(viewModel.SalesHistory, sale => sale.InvoiceNumber == "SALE-UNLINKED");
        Assert.Contains(viewModel.SalesHistory, sale => sale.InvoiceNumber == "SALE-LEGACY");

        var sale = Assert.Single(viewModel.SalesHistory, sale => sale.InvoiceNumber == "SALE-001");
        Assert.Equal("SALE-001", sale.InvoiceNumber);
        Assert.Equal(68, sale.BalanceDue);
        Assert.Equal("Part paid", sale.PaymentStatus);
        Assert.Equal("Asha Textiles", sale.CustomerName);
        Assert.Equal("29ABCDE1234F1Z5", sale.CustomerGstin);
        var line = Assert.Single(sale.Lines);
        Assert.Equal("Cotton fabric", line.ItemName);
        Assert.Equal("5208", line.HsnSac);
        Assert.Equal(18, sale.TotalGst);
    }
}
