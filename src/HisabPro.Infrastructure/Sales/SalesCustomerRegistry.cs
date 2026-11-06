using System.Text.RegularExpressions;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Infrastructure.Sales;

public sealed record SalesCustomerEntry(string Name, string PhoneNumber, string? Gstin,
    int? ExistingCustomerId, bool? WhatsAppConsentUpdate, bool UpdateGstin = true);

public static class SalesCustomerRegistry
{
    // The caller owns the transaction so the customer, invoice, and stock post together.
    public static async Task<Customer> SaveAsync(HisabProDbContext database, SalesCustomerEntry entry)
    {
        if (database.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Customer details must be saved in a transaction.");
        if (string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Trim().Length > 200)
            throw new InvalidOperationException("Enter the customer's name (up to 200 characters).");
        var phone = CustomerPhone.Normalize(entry.PhoneNumber);
        var gstin = !entry.UpdateGstin || string.IsNullOrWhiteSpace(entry.Gstin) ? null : entry.Gstin.Trim().ToUpperInvariant();
        if (gstin is not null && !Regex.IsMatch(gstin, @"^\d{2}[A-Z]{5}\d{4}[A-Z][A-Z0-9]Z[A-Z0-9]$"))
            throw new InvalidOperationException("Check the customer GSTIN, or leave it blank.");
        var customers = await database.Customers.ToListAsync();
        var matches = customers.Where(customer => CustomerPhone.TryNormalize(customer.PhoneNumber, out var existing) && existing == phone).ToList();
        Customer? customer;
        if (entry.ExistingCustomerId is int selectedId)
        {
            customer = matches.SingleOrDefault(item => item.Id == selectedId)
                ?? throw new InvalidOperationException("This phone no longer matches the selected customer. Check the number again.");
        }
        else
        {
            if (matches.Count > 1)
                throw new InvalidOperationException("Multiple customers share this phone number. Choose the correct registered customer.");
            customer = matches.SingleOrDefault();
            if (customer is not null && !string.Equals(customer.Name.Trim(), entry.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This phone was registered with another name. Check the number again before updating the customer.");
        }
        if (gstin is not null && customers.Any(item => item.Id != customer?.Id &&
                string.Equals(item.Gstin?.Trim(), gstin, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("This GSTIN belongs to another customer. Check the phone number or leave GST details blank.");
        if (customer is null)
        {
            customer = new Customer { Name = entry.Name.Trim(), PhoneNumber = phone, StateCode = gstin?[..2] };
            database.Customers.Add(customer);
        }
        customer.Name = entry.Name.Trim();
        customer.PhoneNumber = phone;
        if (entry.UpdateGstin)
        {
            customer.Gstin = gstin;
            if (gstin is not null) customer.StateCode = gstin[..2];
        }
        if (entry.WhatsAppConsentUpdate is bool consent) customer.HasWhatsAppConsent = consent;
        return customer;
    }
}
