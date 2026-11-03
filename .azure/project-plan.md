# HisabPro — Full Desktop Application Plan

## Status

Approved direction: build the full-featured Windows and macOS desktop product, not an MVP. The implementation will be delivered in coherent, testable modules while retaining the complete scope below.

## Product goal

HisabPro is an offline-first desktop business-management application for Indian retailers, commodity shops, wholesalers, and other small businesses. It manages flexible products and variants, inventory, purchasing, sales, GST invoices, payments, party ledgers, accounting, and business reports from a local database.

## Platform and architecture

- Cross-platform Windows and macOS desktop application built with C# and .NET 10 using Avalonia UI.
- MVVM presentation pattern with clear separation between UI, application/domain logic, and persistence.
- SQLite database stored locally per OS user (Windows LocalAppData or macOS Application Support), with EF Core migrations for schema upgrades.
- Offline operation is the default. No cloud account or hosted service is required.
- Local backup and restore, with validation before restoring a database.
- Indian rupees and configurable GST rates; tax output and statutory formats must be validated against current requirements before release.
- Keyboard-first workflows, accessible forms, searchable lists, and configurable invoice printing.
- Build and package separately for Windows and macOS; validate native file locations, printing, permissions, and upgrades on both systems.

## Full functional scope

### Business setup and access

- Business profile, financial year, invoice prefixes/sequences, GSTIN and place-of-supply settings.
- Multiple businesses/books in one installation, with isolated records.
- Local user accounts, roles, permissions, and audit history for sensitive changes.
- Data backup, restore, export, and database health/version information.

### Product catalog

- Categories and subcategories; configurable attributes; products and SKU/barcode variants.
- Common fields for descriptions, HSN/SAC, GST rate, prices, cost, reorder levels, and status.
- Category-specific characteristics such as clothing size/color, grain grade/moisture, or arbitrary user-defined fields.
- Units of measure, decimal quantities, configurable conversions, and package/bag definitions.
- Retail, wholesale, and customer-specific price lists; item-wise and bill-wise discounts.
- Bulk import/export with preview and validation.

### Inventory and commodities

- Opening stock, stock ledger, adjustments, damaged/expired stock, returns, and stock valuation.
- Multiple warehouses/godowns and inter-location transfers.
- Lot/batch tracking, supplier/source references, quality measurements, accepted weight, and configurable deductions.
- Weight-based transactions with gross, tare, net, and rate-per-unit calculations.
- Low-stock/reorder alerts and fast-/slow-moving stock reports.
- Inventory costing policy selected during business setup and applied consistently to reports.

### Purchasing and suppliers

- Supplier directory and ledger, purchase orders, purchase invoices, and purchase returns.
- Supplier payments, outstanding balances, freight/loading/unloading costs, and purchase history.
- Purchase quantities in one unit with inventory recorded in the configured base unit.

### Sales, POS, and customers

- POS and detailed sales invoices, quotations, held bills, sales returns, and credit notes.
- Customer records, credit limits, history, ledgers, balances, and payment reminders.
- Cash, UPI, card, bank, and split payments; receipts and refunds.
- Barcode-assisted item entry, printable invoices, PDF export, and invoice sharing.
- Keyboard-operated billing and configurable thermal/A4 print layouts.

### GST, accounting, and reports

- Configurable GST tax treatment and invoice numbering; CGST/SGST/IGST calculations as applicable.
- Tax summaries and exportable reports; statutory filing/e-invoice/e-way-bill integrations only after requirements and external credentials are confirmed.
- Cash/bank/day books, income and expenses, debit/credit entries, payment allocation, and party ledgers.
- Sales, purchases, stock, tax, cash, outstanding, margin, and profitability reports with date/party/item filters.

### Hardware

- Barcode scanners through standard keyboard input and the operating system's installed printer drivers.
- Printing through the platform's installed printer drivers, with Windows and macOS layout/print behavior verified separately.
- Scale integration through explicitly supported vendor protocols after device models and connection interfaces are confirmed.
- Hardware integrations must fail visibly and must not silently change a transaction's weight or amount.

## Data integrity and safety

- Use decimal arithmetic for quantity, rate, discount, and tax calculations; centralize rounding rules.
- Store completed invoices and their line snapshots so later catalog changes cannot rewrite historical documents.
- Treat stock as a ledger of movements; corrections are auditable reversals/adjustments rather than destructive edits.
- Use database transactions for invoice posting, stock movements, and payment allocation.
- Validate backup files and create a recoverable pre-restore copy.
- Preserve user data during upgrades and provide explicit errors for failed migrations or backups.

## Delivery pipeline

1. Establish the Avalonia solution, application shell, local SQLite persistence, migration baseline, and automated test projects.
2. Implement business setup, permissions/audit, catalog attributes/variants, units, and product import/export.
3. Implement stock ledger, warehouses, conversions, lot/quality/weight tracking, and inventory reports.
4. Implement supplier and purchasing workflows, returns, and purchase payment allocation.
5. Implement customer records, POS, sales/returns, GST invoices, receipts, print/PDF layouts, and payment modes.
6. Implement accounting, ledgers, tax summaries, and management reports.
7. Implement backup/restore, barcode/printing/scale integrations, packaging, upgrade verification, and release documentation.

Each module is covered by unit/integration tests before being connected to the next module. Tax behavior and statutory documents require review against current official requirements and representative business invoices before production use.

## Decisions to confirm before affected features

- Inventory costing method (weighted average is a reasonable default; FIFO is an alternative).
- Whether the first installation is single-PC or shared over a local network.
- Exact statutory scope for e-invoicing, e-way bills, and GST return formats.
- Weighing-scale make/model and connection protocol.

These are deliberately not prerequisites for starting the desktop and database foundation; affected features must remain configurable and must not assume unsupported statutory behavior.
