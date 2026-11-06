namespace HisabPro.Core.Sales;

public static class CustomerPhone
{
    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        if (text.Any(character => !(character is >= '0' and <= '9' || character is '+' or '-' or '(' or ')' or '.' || char.IsWhiteSpace(character))))
            return false;
        if (text.Count(character => character == '+') > 1 || (text.Contains('+') && text[0] != '+')) return false;
        var digits = new string(text.Where(character => character is >= '0' and <= '9').ToArray());
        if (text.StartsWith('+')) { }
        else if (digits.StartsWith("00")) digits = digits[2..];
        else if (digits.Length == 10 && digits[0] != '0') digits = "91" + digits;
        else if (digits.Length == 11 && digits[0] == '0' && digits[1] != '0') digits = "91" + digits[1..];
        else if (digits.Length != 12 || !digits.StartsWith("91")) return false;
        if (digits.Length is < 8 or > 15 || digits[0] == '0') return false;
        normalized = "+" + digits;
        return true;
    }

    public static string Normalize(string value) => TryNormalize(value, out var normalized)
        ? normalized
        : throw new InvalidOperationException("Enter a 10-digit Indian phone number, or include + and the country code for another country.");
}
