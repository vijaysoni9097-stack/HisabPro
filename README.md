# HisabPro

![HisabPro logo](src/HisabPro.Desktop/Assets/hisabpro-logo.svg)

HisabPro is a cross-platform desktop application for managing shop inventory, purchasing, sales, GST billing, payments, and accounts. It is designed to run on both Windows and macOS, with a local SQLite database.

## Planned technology

- C# and .NET 10
- Avalonia UI with MVVM for Windows and macOS
- SQLite with Entity Framework Core migrations
- Local, user-managed backups

The full product scope and delivery pipeline are documented in [`.azure/project-plan.md`](.azure/project-plan.md).

## Development status

The cross-platform application includes product and stock management, sales and GST invoicing, purchases, customer and supplier directories, business settings, accounts and reports, a live business overview, local database backup/restore, CSV migration, and offline signed-license activation.

## Build and run

Install the .NET 10 SDK, then run:

```sh
dotnet restore HisabPro.slnx
dotnet build HisabPro.slnx
dotnet run --project src/HisabPro.Desktop/HisabPro.Desktop.csproj
```

The desktop app stores its SQLite database in the current user's local application-data folder. A signed license file is required to sign in; the developer issuer is documented below. Build, run, printing, and packaging still need verification on both Windows and macOS.

The login screen and every authenticated module display this notice: "Licensed software. Use requires a valid license. Unauthorized use, copying, or distribution, or unlawful handling of personal data, may result in legal action under applicable law. (c) EngineerSquare."

For a macOS app with the HisabPro Dock/Finder icon, run `./scripts/package-macos.sh`. Launching with `dotnet run` does not create a `.app` bundle, so macOS displays its generic app icon. The bundle script publishes the app into `artifacts/macos/HisabPro.app`, includes the macOS icon and bundle metadata, and opens it. The app uses [`hisabpro-app.ico`](src/HisabPro.Desktop/Assets/hisabpro-app.ico) for the Windows executable and window.

The sales screen supports customer details, intra-/inter-state GST preview, GST-inclusive or exclusive prices, discounts, catalog-backed stock deductions, manual non-inventory lines, payment collection, and recent invoices. Enter the seller and place-of-supply state codes before saving. Tax invoice compliance and statutory exports require validation for the business's registration and current rules.

Unpaid sales to a saved customer create a local customer credit record linked to the invoice. If the customer has a phone number and explicitly opted in to WhatsApp messages, HisabPro sends an approved template through Meta's WhatsApp Business Cloud API after saving the sale. Configure the phone number ID, system-user access token, approved template name, language code, and Graph API version under System settings → WhatsApp settings. The approved template must have five body parameters, ordered as customer name, invoice number, invoice total, amount paid, and balance due. Failed sends are recorded with an error and can be retried from the credit record. The API's accepted status is not confirmation of delivery. These customer credit records document unpaid sales; they are not GST statutory credit notes.

WhatsApp messaging requires internet access, a Meta WhatsApp Business account, a valid Cloud API setup, and may incur Meta charges. The access token is stored unencrypted in the user's local desktop-settings file (owner-only file permissions on macOS; Windows application-data protections apply); protect the computer account and rotate/revoke the token if exposed. Message content and customer contact details are sent to Meta to deliver the notification.

The Products & stock section lets you create product categories (for example Saree, Shirt, Jeans, or Grains), select a category from a dropdown when adding a product, and configure category-specific details. Define dropdown attributes such as `Brand=FabIndia|Biba|Other` and `Size!=S|M|L|XL`; `!` makes a selection required. Free-text and typed attributes such as `Material` and `Weight:number` are also supported. The catalog also supports SKU/barcode, GST and pricing details, opening stock, reorder alerts, search/filter, product editing/archive, and auditable signed stock adjustments.

The Purchases section records supplier invoices with catalog products and optional service/charge lines, GST split by supplier state, additional charges, payment and outstanding amounts. Posting a purchase adds catalog quantities to the stock ledger and updates each product's latest purchase price. Extra charges entered separately are added without GST; enter freight or services as a line when they carry a supplier-applicable GST rate. Supplier payments after posting and purchase returns will be connected through the supplier ledger workflow.

The Customers & suppliers section keeps searchable customer and supplier directories together, with separate tabs for each. Customer records include contact, GSTIN, phone and alternate phone, email, address, state code, postal code, credit limit, and notes. Supplier records include firm and owner/contact names, GSTIN, contact details, address, and notes. Records can be edited or archived/reactivated. Active customers can be selected in Sales, and active suppliers can be selected in Purchases, to fill in saved tax and state details.

Accounts & reports summarizes sales and purchase invoices, recorded payments, invoice receivables/payables, invoice GST totals, recent activity, and a current stock-value estimate with month, financial-year, and all-time periods. GST net and inventory values are indicative only. A cash/bank book, expense entries, later payment allocation, statutory GST reports, and costing-policy-based stock valuation require their dedicated accounting workflows.

Business settings stores the registered/trade name, owner and contact details, GSTIN, business address and state code, financial-year start month, and sales/purchase document prefixes. The business state is used as the default seller state, the financial-year setting drives report filters, and saved prefixes apply to newly created invoice numbers.

The Overview dashboard summarizes current-financial-year sales and purchases, invoice receivables and payables, low-stock products, and recent invoice activity. It also provides shortcuts to the main business workflows.

On first launch, the app displays an installation ID. Send it to HisabPro support to receive a signed license file; import the file, then create the owner's username and password. Owner credentials are stored as salted PBKDF2 hashes in the user's application-data directory. There is no shared `admin/admin` login. For owner recovery, support verifies the customer and supplies a signed, single-use recovery file that authorizes the customer to set a new username and password.

The developer-only license issuer is [`HisabPro.LicenseIssuer`](tools/HisabPro.LicenseIssuer/HisabPro.LicenseIssuer.csproj). For example:

```sh
dotnet run --project tools/HisabPro.LicenseIssuer -- issue /secure/path/private.pem <installation-id> "Sample Shop" 2027-11-02 /secure/path/license.json
dotnet run --project tools/HisabPro.LicenseIssuer -- recover /secure/path/private.pem <installation-id> "Sample Shop" /secure/path/recovery.json
```

The issue command takes an expiry date in UTC (`yyyy-MM-dd`); that date is valid through its end. Recovery files are valid for seven days and can be used once. Keep the signing private key backed up in an encrypted, access-controlled location and never include it in customer installers or source control. The desktop app embeds only the public verification key. Replacing the signing key requires updating the app's public key and distributing an app update.

Offline licenses are signed and tied to an installation ID. The app warns within 30 days of expiry and switches to read-only behavior at expiry while preserving viewing and backup access; renewal requires importing another signed file. Offline mode cannot instantly revoke a license or reliably prevent system-clock rollback or local binary modification. A new computer needs a newly issued license for its own installation ID. Support can issue replacement license and recovery files from any machine holding the protected private key, then send them to the customer.

Backup settings and Restore & import are separate sections. Backup settings supports a user-selected folder, daily-to-yearly automatic backups and retention, and immediate backups. Restore & import restores a HisabPro database backup or imports CSV data by module; this section is only available after signing in with the customer's owner account. HisabPro does not use a shared support or developer login. Database restore first creates a safety copy in the chosen backup folder. Prefer an external drive or a cloud-synced folder on a different drive. Database backups are not encrypted; protect the chosen folder accordingly. The backup folder and schedule are stored in machine-specific settings, separate from the business database, and must be configured again on a different computer.

For migration from another application, choose a folder and download templates separately for Products & stock, Customers & suppliers, Sales & billing, and Purchases. Fill and import one module at a time; each module can be imported only once. Import Products & stock before invoices that reference product SKUs. Dates should use ISO 8601 and decimal numbers should use a dot. Each module import validates references and runs as one transaction. Import opening stock at the migration cutoff rather than reapplying historical stock movements, which would double-count stock. For moving an existing HisabPro installation, use database backup/restore instead of CSV migration.
