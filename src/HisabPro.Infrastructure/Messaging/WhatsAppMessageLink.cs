namespace HisabPro.Infrastructure.Messaging;

public static class WhatsAppMessageLink
{
    public static Uri CreateCreditMessageUri(WhatsAppCreditMessage message)
    {
        var recipient = NormalizePhoneNumber(message.RecipientPhoneNumber);
        var text =
            $"Hello {message.CustomerName}, here is your credit balance for invoice {message.InvoiceNumber}. " +
            $"Invoice total: INR {FormatAmount(message.InvoiceTotal)}. " +
            $"Paid: INR {FormatAmount(message.AmountPaid)}. " +
            $"Balance due: INR {FormatAmount(message.AmountDue)}. " +
            "Please contact us if you have any questions.";
        return new Uri($"https://wa.me/{recipient}?text={Uri.EscapeDataString(text)}");
    }

    public static string NormalizePhoneNumber(string phoneNumber)
    {
        if (!phoneNumber.TrimStart().StartsWith('+'))
        {
            throw new InvalidOperationException(
                "Enter the customer's WhatsApp number in international format, starting with + and the country code.");
        }

        var digits = new string(phoneNumber.Where(char.IsDigit).ToArray());
        if (digits.Length is < 8 or > 15)
        {
            throw new InvalidOperationException(
                "Enter a valid WhatsApp number with its country calling code (8 to 15 digits).");
        }

        return digits;
    }

    private static string FormatAmount(decimal amount) =>
        amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
