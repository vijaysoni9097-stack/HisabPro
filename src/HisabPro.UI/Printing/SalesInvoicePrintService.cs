using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.UI.Printing;

public static class SalesInvoicePrintService
{
    private static readonly string PrintDirectory =
        Path.Combine(Path.GetTempPath(), "HisabPro", "InvoicePrint");

    public static void OpenPrintDialog(SalesInvoiceDetailsViewModel invoice)
    {
        Directory.CreateDirectory(PrintDirectory);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(PrintDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        RemoveExpiredPrintFiles();

        var filename = Path.Combine(PrintDirectory, $"hisabpro-invoice-{Guid.NewGuid():N}.html");
        File.WriteAllText(filename, RenderHtml(invoice), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(filename, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = filename,
            UseShellExecute = true
        });
        if (process is null)
            throw new InvalidOperationException("The invoice file could not be opened.");
    }

    public static string RenderHtml(SalesInvoiceDetailsViewModel invoice)
    {
        var rows = invoice.Items.Count == 0
            ? "<tr><td colspan=\"7\">Item details were not recorded for this older invoice.</td></tr>"
            : string.Join(Environment.NewLine, invoice.Items.Select((item, index) => $$"""
                <tr>
                  <td>{{index + 1}}</td>
                  <td>{{Encode(item.ItemName)}}<small>{{Encode(item.UnitCode)}}</small></td>
                  <td>{{Encode(item.HsnSac ?? "—")}}</td>
                  <td class="number">{{item.Quantity.ToString("0.####", CultureInfo.InvariantCulture)}}</td>
                  <td class="number">{{Money(item.UnitPrice)}}</td>
                  <td class="number">{{item.DiscountPercent.ToString("0.##", CultureInfo.InvariantCulture)}}% / {{item.GstRatePercent.ToString("0.##", CultureInfo.InvariantCulture)}}%</td>
                  <td class="number">{{Money(item.LineTotal)}}</td>
                </tr>
                """));
        var businessName = string.IsNullOrWhiteSpace(invoice.BusinessDisplayName)
            ? "Business name not configured"
            : invoice.BusinessDisplayName;
        var businessAddress = string.IsNullOrWhiteSpace(invoice.BusinessAddress)
            ? string.Empty
            : $"<p>{Encode(invoice.BusinessAddress)}</p>";
        var businessGstin = string.IsNullOrWhiteSpace(invoice.BusinessGstin)
            ? string.Empty
            : $"<p>GSTIN: {Encode(invoice.BusinessGstin)}</p>";
        var businessContact = string.Join(" · ", new[] { invoice.BusinessPhone, invoice.BusinessEmail }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(Encode));

        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{Encode(invoice.InvoiceNumber)}}</title>
              <style>
                @page { size: A4; margin: 14mm; }
                * { box-sizing: border-box; }
                body { color: #17202a; font: 10pt Arial, sans-serif; line-height: 1.45; margin: 0; }
                header { align-items: flex-start; border-bottom: 2px solid #263746; display: flex; justify-content: space-between; margin-bottom: 18px; padding-bottom: 12px; }
                h1 { font-size: 19pt; margin: 0 0 5px; }
                h2 { font-size: 14pt; margin: 0 0 8px; }
                p { margin: 3px 0; }
                .meta { text-align: right; }
                .meta strong { display: block; font-size: 13pt; margin-top: 5px; }
                .parties { border: 1px solid #cbd5df; display: grid; gap: 18px; grid-template-columns: 1fr 1fr; margin-bottom: 18px; padding: 12px; }
                .label { color: #596875; font-size: 8pt; font-weight: bold; letter-spacing: .5px; text-transform: uppercase; }
                table { border-collapse: collapse; font-size: 8pt; margin: 0 0 18px; width: 100%; }
                th, td { border: 1px solid #cbd5df; padding: 6px 5px; vertical-align: top; }
                th { background: #eef2f5; text-align: left; }
                td small { color: #596875; display: block; }
                .number { text-align: right; white-space: nowrap; }
                .summary { display: grid; gap: 24px; grid-template-columns: 1fr 250px; }
                .totals p { border-bottom: 1px solid #e3e8ed; display: flex; justify-content: space-between; gap: 12px; padding: 5px 0; }
                .totals .grand { border-bottom: 2px solid #263746; border-top: 2px solid #263746; font-size: 13pt; font-weight: bold; margin-top: 8px; }
                .balance { font-size: 11pt; font-weight: bold; }
                footer { border-top: 1px solid #cbd5df; color: #596875; display: flex; justify-content: space-between; margin-top: 35px; padding-top: 10px; }
                .signature { min-width: 180px; padding-top: 24px; text-align: right; }
                @media screen { body { margin: 24px auto; max-width: 190mm; padding: 0 12px; } }
                @media print { body { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }
              </style>
            </head>
            <body>
              <header>
                <div>
                  <h1>{{Encode(businessName)}}</h1>
                  {{businessAddress}}
                  {{businessGstin}}
                  {{(businessContact.Length > 0 ? $"<p>{businessContact}</p>" : string.Empty)}}
                </div>
                <div class="meta">
                  <div class="label">Sales invoice</div>
                  <strong>{{Encode(invoice.InvoiceNumber)}}</strong>
                  <p>Date: {{Encode(invoice.InvoiceDate)}}</p>
                  <p>Seller state: {{Encode(invoice.SellerStateCode)}}</p>
                  <p>Place of supply: {{Encode(invoice.PlaceOfSupplyStateCode)}}</p>
                </div>
              </header>
              <section class="parties">
                <div>
                  <div class="label">Bill to</div>
                  <h2>{{Encode(invoice.CustomerName)}}</h2>
                  <p>Phone: {{Encode(invoice.PhoneNumber)}}</p>
                  <p>Customer GSTIN: {{Encode(invoice.CustomerGstin)}}</p>
                </div>
                <div>
                  <div class="label">Payment</div>
                  <h2>{{Encode(invoice.PaymentStatus)}}</h2>
                  <p>Method: {{Encode(invoice.PaymentMethodLabel)}}</p>
                  <p>{{Encode(invoice.PriceBasis)}}</p>
                </div>
              </section>
              <table>
                <thead>
                  <tr><th>#</th><th>Item</th><th>HSN / SAC</th><th class="number">Qty</th><th class="number">Rate</th><th class="number">Disc. / GST</th><th class="number">Amount</th></tr>
                </thead>
                <tbody>{{rows}}</tbody>
              </table>
              <section class="summary">
                <div>
                  <p>{{Encode(invoice.PaymentSummary)}}</p>
                  <p>{{Encode(invoice.PaymentDateSummary)}}</p>
                  {{(invoice.HasCreditApplied ? $"<p>Customer credit applied: {Money(invoice.CreditApplied)}</p>" : string.Empty)}}
                </div>
                <div class="totals">
                  <p><span>Amount before GST</span><strong>{{Money(invoice.TaxableAmount)}}</strong></p>
                  <p><span>Discount</span><strong>{{Money(invoice.DiscountAmount)}}</strong></p>
                  <p><span>CGST</span><strong>{{Money(invoice.CgstAmount)}}</strong></p>
                  <p><span>SGST</span><strong>{{Money(invoice.SgstAmount)}}</strong></p>
                  <p><span>IGST</span><strong>{{Money(invoice.IgstAmount)}}</strong></p>
                  <p class="grand"><span>Invoice total</span><strong>{{Money(invoice.GrandTotal)}}</strong></p>
                  <p><span>Payments received</span><strong>{{Money(invoice.AmountPaid)}}</strong></p>
                  <p class="balance"><span>Balance due</span><strong>{{Money(invoice.BalanceDue)}}</strong></p>
                </div>
              </section>
              <footer>
                <p>Please keep this invoice for your records.</p>
                <p class="signature">Authorised signatory</p>
              </footer>
              <script>window.addEventListener("load", () => window.print(), { once: true });</script>
            </body>
            </html>
            """;
    }

    private static string Encode(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

    private static string Money(decimal amount) =>
        $"₹{amount.ToString("#,##0.00", CultureInfo.GetCultureInfo("en-IN"))}";

    private static void RemoveExpiredPrintFiles()
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        foreach (var filename in Directory.EnumerateFiles(PrintDirectory, "hisabpro-invoice-*.html"))
        {
            if (File.GetLastWriteTimeUtc(filename) < cutoff)
                File.Delete(filename);
        }
    }
}
