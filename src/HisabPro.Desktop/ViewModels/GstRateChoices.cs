namespace HisabPro.Desktop.ViewModels;

public static class GstRateChoices
{
    public static IReadOnlyList<decimal> All { get; } = Array.AsReadOnly([5m, 18m, 40m]);
}
