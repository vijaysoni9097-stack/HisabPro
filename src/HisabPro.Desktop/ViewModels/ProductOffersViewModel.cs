using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Desktop.ViewModels;

public sealed class ProductOffer
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public List<string> TargetApps { get; set; } = [];
    public string? CtaLabel { get; set; }
    public string? CtaLink { get; set; }
}

public sealed class ProductOfferFeed
{
    public List<ProductOffer>? Items { get; set; }
}

public sealed class ProductOfferCard : ObservableObject
{
    private static readonly Uri Site = new("https://www.engineersquare.in");
    private string openError = string.Empty;

    public string Title { get; }
    public string Message { get; }
    public string DateRange { get; }
    public string? CtaLabel { get; }
    public bool HasCta => !string.IsNullOrWhiteSpace(CtaLabel);
    public string OpenError { get => openError; private set => SetProperty(ref openError, value); }
    public IRelayCommand OpenCtaCommand { get; }

    public ProductOfferCard(ProductOffer offer)
    {
        Title = offer.Title;
        Message = offer.Message;
        DateRange = $"{offer.StartDate} – {offer.EndDate}";
        CtaLabel = offer.CtaLabel;
        OpenCtaCommand = new RelayCommand(() => OpenLink(offer.CtaLink));
    }

    private void OpenLink(string? link)
    {
        OpenError = string.Empty;
        if (string.IsNullOrWhiteSpace(link)) return;
        var uri = link.StartsWith("/", StringComparison.Ordinal) && !link.StartsWith("//", StringComparison.Ordinal)
            ? new Uri(Site, link)
            : Uri.TryCreate(link, UriKind.Absolute, out var absolute) && absolute.Scheme == Uri.UriSchemeHttps
                ? absolute
                : null;
        if (uri is null)
        {
            OpenError = "This offer link is not valid.";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            OpenError = "The offer link could not be opened on this device.";
        }
    }
}

public partial class ProductOffersViewModel : ObservableObject
{
    private const string ProductId = "hisabpro";
    private const string OffersUrl = "https://www.engineersquare.in/api/offers?product=hisabpro";
    private const string CacheFileName = "product-offers-hisabpro.json";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [ObservableProperty]
    private ObservableCollection<ProductOfferCard> items = [];

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private bool isLoading;

    public bool HasOffers => Items.Count > 0;
    public bool ShowEmpty => !HasOffers && !IsLoading && !HasError;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    partial void OnItemsChanged(ObservableCollection<ProductOfferCard> value) =>
        OnPropertyChanged(nameof(HasOffers));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmpty));

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        var cached = ReadCache(out var cacheError);
        if (cached is not null) ReplaceItems(cached);

        try
        {
            using var response = await Http.GetAsync(OffersUrl);
            response.EnsureSuccessStatusCode();
            var feed = await response.Content.ReadFromJsonAsync<ProductOfferFeed>(JsonOptions);
            var current = CurrentOffers(ValidateFeed(feed));
            ReplaceItems(current);
            try
            {
                await WriteCacheAsync(current);
                StatusMessage = current.Count == 0
                    ? "No current offers. This result is saved for offline viewing."
                    : "Offers are up to date and saved for offline viewing.";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                StatusMessage = "Offers are up to date, but could not be saved for offline viewing.";
            }
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
        {
            if (cached is not null)
            {
                ReplaceItems(cached);
                StatusMessage = "Offline: showing saved offers still within their date range.";
            }
            else
            {
                StatusMessage = string.Empty;
                ErrorMessage = cacheError is null
                    ? "Offers could not be loaded. Connect to the internet and retry."
                    : "Offers could not be loaded, and the saved offer data could not be read.";
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static List<ProductOffer> ValidateFeed(ProductOfferFeed? feed)
    {
        if (feed?.Items is null) throw new InvalidDataException("The offers response is invalid.");
        foreach (var item in feed.Items)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Id) ||
                string.IsNullOrEmpty(item.Title) || item.Title.Length > 120 ||
                string.IsNullOrEmpty(item.Message) || item.Message.Length > 2000 ||
                !DateOnly.TryParseExact(item.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !DateOnly.TryParseExact(item.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
                end < start ||
                item.TargetApps is null || (item.CtaLabel is null) != (item.CtaLink is null) ||
                (item.CtaLink is not null && !IsSafeLink(item.CtaLink)))
                throw new InvalidDataException("An offer in the response is invalid.");
        }
        return feed.Items.Where(item => item.TargetApps.Contains(ProductId, StringComparer.Ordinal)).ToList();
    }

    private static bool IsSafeLink(string link) =>
        (link.StartsWith("/", StringComparison.Ordinal) && !link.StartsWith("//", StringComparison.Ordinal)) ||
        (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps);

    private static List<ProductOffer> CurrentOffers(IEnumerable<ProductOffer> offers)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return offers.Where(offer =>
            DateOnly.TryParseExact(offer.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            DateOnly.TryParseExact(offer.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) &&
            start <= today && end >= today).ToList();
    }

    private void ReplaceItems(IEnumerable<ProductOffer> offers) =>
        Items = new ObservableCollection<ProductOfferCard>(offers.Select(offer => new ProductOfferCard(offer)));

    private static string CachePath =>
        Path.Combine(LocalDatabase.GetApplicationDataDirectory(), CacheFileName);

    private static List<ProductOffer>? ReadCache(out Exception? error)
    {
        error = null;
        try
        {
            if (!File.Exists(CachePath)) return null;
            var saved = JsonSerializer.Deserialize<OfferCache>(File.ReadAllText(CachePath), JsonOptions);
            if (saved?.Version != 1 || saved.Items is null)
                throw new InvalidDataException("The saved offer data is invalid.");
            return CurrentOffers(ValidateFeed(new ProductOfferFeed { Items = saved.Items }));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            error = exception;
            return null;
        }
    }

    private static async Task WriteCacheAsync(List<ProductOffer> offers)
    {
        var path = CachePath;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new OfferCache { Version = 1, Items = offers }, JsonOptions));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private sealed class OfferCache
    {
        public int Version { get; set; }
        public List<ProductOffer>? Items { get; set; }
    }
}
