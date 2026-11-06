using System.Globalization;

namespace HisabPro.Desktop.ViewModels;

internal static class MoneyText
{
    private static readonly CultureInfo IndianCulture = CultureInfo.GetCultureInfo("en-IN");
    public static string Format(decimal amount) => (amount < 0 ? "-₹" : "₹") + Math.Abs(amount).ToString("N2", IndianCulture);
    public static string Rate(decimal amount) => "₹" + amount.ToString("0.00##", IndianCulture);
}
