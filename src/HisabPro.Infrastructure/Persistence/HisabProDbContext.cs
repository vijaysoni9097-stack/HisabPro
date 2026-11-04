using HisabPro.Core.Inventory;
using HisabPro.Core.Business;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Infrastructure.Persistence;

public sealed class HisabProDbContext(DbContextOptions<HisabProDbContext> options) : DbContext(options)
{
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<BusinessConfiguration> BusinessConfigurations => Set<BusinessConfiguration>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<SalesInvoiceLine> SalesInvoiceLines => Set<SalesInvoiceLine>();
    public DbSet<CustomerCreditNote> CustomerCreditNotes => Set<CustomerCreditNote>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceLine> PurchaseInvoiceLines => Set<PurchaseInvoiceLine>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProductCategory>(entity =>
        {
            entity.HasKey(category => category.Id);
            entity.Property(category => category.Name).HasMaxLength(120).IsRequired();
            entity.Property(category => category.AttributeDefinitionsJson).IsRequired();
        });

        modelBuilder.Entity<BusinessConfiguration>(entity =>
        {
            entity.HasKey(configuration => configuration.Id);
            entity.Property(configuration => configuration.BusinessName).HasMaxLength(200).IsRequired();
            entity.Property(configuration => configuration.TradeName).HasMaxLength(200);
            entity.Property(configuration => configuration.OwnerName).HasMaxLength(200);
            entity.Property(configuration => configuration.Gstin).HasMaxLength(15);
            entity.Property(configuration => configuration.PhoneNumber).HasMaxLength(30);
            entity.Property(configuration => configuration.AlternatePhoneNumber).HasMaxLength(30);
            entity.Property(configuration => configuration.EmailAddress).HasMaxLength(254);
            entity.Property(configuration => configuration.AddressLine1).HasMaxLength(200);
            entity.Property(configuration => configuration.AddressLine2).HasMaxLength(200);
            entity.Property(configuration => configuration.City).HasMaxLength(100);
            entity.Property(configuration => configuration.State).HasMaxLength(100);
            entity.Property(configuration => configuration.StateCode).HasMaxLength(2);
            entity.Property(configuration => configuration.PostalCode).HasMaxLength(12);
            entity.Property(configuration => configuration.SalesInvoicePrefix).HasMaxLength(12).IsRequired();
            entity.Property(configuration => configuration.PurchaseNumberPrefix).HasMaxLength(12).IsRequired();
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(product => product.Id);
            entity.HasIndex(product => product.Sku).IsUnique();
            entity.HasIndex(product => product.Barcode).IsUnique();
            entity.Property(product => product.Name).HasMaxLength(200).IsRequired();
            entity.Property(product => product.Sku).HasMaxLength(80).IsRequired();
            entity.Property(product => product.BaseUnitCode).HasMaxLength(24).IsRequired();
            entity.Property(product => product.AttributesJson).IsRequired();
            entity.Property(product => product.GstRatePercent).HasPrecision(6, 3);
            entity.Property(product => product.PurchasePrice).HasPrecision(18, 4);
            entity.Property(product => product.SellingPrice).HasPrecision(18, 4);
            entity.Property(product => product.ReorderLevel).HasPrecision(18, 4);
            entity.HasOne(product => product.Category)
                .WithMany(category => category.Products)
                .HasForeignKey(product => product.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.HasKey(movement => movement.Id);
            entity.HasIndex(movement => new { movement.ProductId, movement.OccurredAtUtc });
            entity.Property(movement => movement.QuantityInBaseUnit).HasPrecision(18, 4);
            entity.Property(movement => movement.BaseUnitCode).HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.Reference).HasMaxLength(120).IsRequired();
            entity.HasOne(movement => movement.Product)
                .WithMany(product => product.StockMovements)
                .HasForeignKey(movement => movement.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesInvoice>(entity =>
        {
            entity.HasKey(invoice => invoice.Id);
            entity.HasIndex(invoice => invoice.InvoiceNumber).IsUnique();
            entity.Property(invoice => invoice.InvoiceNumber).HasMaxLength(40).IsRequired();
            entity.Property(invoice => invoice.CustomerName).HasMaxLength(200).IsRequired();
            entity.Property(invoice => invoice.CustomerGstin).HasMaxLength(15);
            entity.Property(invoice => invoice.SellerStateCode).HasMaxLength(2).IsRequired();
            entity.Property(invoice => invoice.PlaceOfSupplyStateCode).HasMaxLength(2).IsRequired();
            entity.Property(invoice => invoice.PaymentMode).HasMaxLength(24).IsRequired();
            entity.Property(invoice => invoice.TaxableAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.DiscountAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.CgstAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.SgstAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.IgstAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.GrandTotal).HasPrecision(18, 2);
            entity.Property(invoice => invoice.AmountPaid).HasPrecision(18, 2);
        });

        modelBuilder.Entity<SalesInvoiceLine>(entity =>
        {
            entity.HasKey(line => line.Id);
            entity.Property(line => line.ItemName).HasMaxLength(200).IsRequired();
            entity.Property(line => line.UnitCode).HasMaxLength(24).IsRequired();
            entity.Property(line => line.HsnSac).HasMaxLength(12);
            entity.Property(line => line.Quantity).HasPrecision(18, 4);
            entity.Property(line => line.UnitPrice).HasPrecision(18, 4);
            entity.Property(line => line.DiscountPercent).HasPrecision(6, 3);
            entity.Property(line => line.GstRatePercent).HasPrecision(6, 3);
            entity.Property(line => line.TaxableAmount).HasPrecision(18, 2);
            entity.Property(line => line.CgstAmount).HasPrecision(18, 2);
            entity.Property(line => line.SgstAmount).HasPrecision(18, 2);
            entity.Property(line => line.IgstAmount).HasPrecision(18, 2);
            entity.Property(line => line.LineTotal).HasPrecision(18, 2);
            entity.HasOne(line => line.Invoice)
                .WithMany(invoice => invoice.Lines)
                .HasForeignKey(line => line.SalesInvoiceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Product>()
                .WithMany()
                .HasForeignKey(line => line.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustomerCreditNote>(entity =>
        {
            entity.HasKey(note => note.Id);
            entity.HasIndex(note => note.SalesInvoiceId).IsUnique();
            entity.Property(note => note.CustomerName).HasMaxLength(200).IsRequired();
            entity.Property(note => note.PhoneNumber).HasMaxLength(30).IsRequired();
            entity.Property(note => note.AmountDue).HasPrecision(18, 2);
            entity.Property(note => note.NotificationStatus).HasMaxLength(24).IsRequired();
            entity.Property(note => note.WhatsAppMessageId).HasMaxLength(120);
            entity.Property(note => note.LastNotificationError).HasMaxLength(1000);
            entity.HasOne(note => note.SalesInvoice)
                .WithOne()
                .HasForeignKey<CustomerCreditNote>(note => note.SalesInvoiceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(note => note.Customer)
                .WithMany()
                .HasForeignKey(note => note.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.HasKey(customer => customer.Id);
            entity.HasIndex(customer => customer.Name);
            entity.HasIndex(customer => customer.Gstin)
                .IsUnique()
                .HasFilter("\"Gstin\" IS NOT NULL");
            entity.Property(customer => customer.Name).HasMaxLength(200).IsRequired();
            entity.Property(customer => customer.ContactPerson).HasMaxLength(200);
            entity.Property(customer => customer.Gstin).HasMaxLength(15);
            entity.Property(customer => customer.PhoneNumber).HasMaxLength(30);
            entity.Property(customer => customer.AlternatePhoneNumber).HasMaxLength(30);
            entity.Property(customer => customer.HasWhatsAppConsent).IsRequired();
            entity.Property(customer => customer.EmailAddress).HasMaxLength(254);
            entity.Property(customer => customer.AddressLine1).HasMaxLength(200);
            entity.Property(customer => customer.AddressLine2).HasMaxLength(200);
            entity.Property(customer => customer.City).HasMaxLength(100);
            entity.Property(customer => customer.State).HasMaxLength(100);
            entity.Property(customer => customer.StateCode).HasMaxLength(2);
            entity.Property(customer => customer.PostalCode).HasMaxLength(12);
            entity.Property(customer => customer.CreditLimit).HasPrecision(18, 2);
            entity.Property(customer => customer.Notes).HasMaxLength(1000);
        });

        modelBuilder.Entity<PurchaseInvoice>(entity =>
        {
            entity.HasKey(invoice => invoice.Id);
            entity.HasIndex(invoice => invoice.PurchaseNumber).IsUnique();
            entity.Property(invoice => invoice.PurchaseNumber).HasMaxLength(40).IsRequired();
            entity.Property(invoice => invoice.SupplierName).HasMaxLength(200).IsRequired();
            entity.Property(invoice => invoice.SupplierInvoiceNumber).HasMaxLength(80);
            entity.Property(invoice => invoice.SupplierGstin).HasMaxLength(15);
            entity.Property(invoice => invoice.SellerStateCode).HasMaxLength(2).IsRequired();
            entity.Property(invoice => invoice.SupplierStateCode).HasMaxLength(2).IsRequired();
            entity.Property(invoice => invoice.PaymentMode).HasMaxLength(24).IsRequired();
            entity.Property(invoice => invoice.TaxableAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.DiscountAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.CgstAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.SgstAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.IgstAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.AdditionalCharges).HasPrecision(18, 2);
            entity.Property(invoice => invoice.GrandTotal).HasPrecision(18, 2);
            entity.Property(invoice => invoice.AmountPaid).HasPrecision(18, 2);
        });

        modelBuilder.Entity<PurchaseInvoiceLine>(entity =>
        {
            entity.HasKey(line => line.Id);
            entity.Property(line => line.ItemName).HasMaxLength(200).IsRequired();
            entity.Property(line => line.UnitCode).HasMaxLength(24).IsRequired();
            entity.Property(line => line.HsnSac).HasMaxLength(12);
            entity.Property(line => line.Quantity).HasPrecision(18, 4);
            entity.Property(line => line.UnitPrice).HasPrecision(18, 4);
            entity.Property(line => line.DiscountPercent).HasPrecision(6, 3);
            entity.Property(line => line.GstRatePercent).HasPrecision(6, 3);
            entity.Property(line => line.TaxableAmount).HasPrecision(18, 2);
            entity.Property(line => line.CgstAmount).HasPrecision(18, 2);
            entity.Property(line => line.SgstAmount).HasPrecision(18, 2);
            entity.Property(line => line.IgstAmount).HasPrecision(18, 2);
            entity.Property(line => line.LineTotal).HasPrecision(18, 2);
            entity.HasOne<PurchaseInvoice>()
                .WithMany(invoice => invoice.Lines)
                .HasForeignKey(line => line.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Product>()
                .WithMany()
                .HasForeignKey(line => line.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.HasKey(supplier => supplier.Id);
            entity.HasIndex(supplier => supplier.FirmName);
            entity.HasIndex(supplier => supplier.Gstin)
                .IsUnique()
                .HasFilter("\"Gstin\" IS NOT NULL");
            entity.Property(supplier => supplier.FirmName).HasMaxLength(200).IsRequired();
            entity.Property(supplier => supplier.OwnerName).HasMaxLength(200);
            entity.Property(supplier => supplier.Gstin).HasMaxLength(15);
            entity.Property(supplier => supplier.PhoneNumber).HasMaxLength(30);
            entity.Property(supplier => supplier.AlternatePhoneNumber).HasMaxLength(30);
            entity.Property(supplier => supplier.EmailAddress).HasMaxLength(254);
            entity.Property(supplier => supplier.AddressLine1).HasMaxLength(200);
            entity.Property(supplier => supplier.AddressLine2).HasMaxLength(200);
            entity.Property(supplier => supplier.City).HasMaxLength(100);
            entity.Property(supplier => supplier.State).HasMaxLength(100);
            entity.Property(supplier => supplier.StateCode).HasMaxLength(2);
            entity.Property(supplier => supplier.PostalCode).HasMaxLength(12);
            entity.Property(supplier => supplier.Notes).HasMaxLength(1000);
        });
    }
}
