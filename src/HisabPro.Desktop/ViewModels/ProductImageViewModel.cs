using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace HisabPro.Desktop.ViewModels;

public partial class ProductImageViewModel : ObservableObject
{
    public const int MaxStoredBytes = 256 * 1024;
    private byte[]? data;
    private string baseline = string.Empty;
    private string fingerprint = string.Empty;

    public byte[]? Data => data?.ToArray();
    public bool HasImage => data is not null;
    public bool HasChanges => fingerprint != baseline;
    public Task LoadTask { get; private set; } = Task.CompletedTask;
    public string ChooseButtonText => HasImage ? "Replace image" : "Add image";
    public bool HasError => ErrorMessage.Length > 0;

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string errorMessage = string.Empty;

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    public void SetImage(byte[]? value)
    {
        if (value is { Length: 0 } || value?.Length > MaxStoredBytes)
            throw new ArgumentException("Choose an image up to 256 KB after resizing.", nameof(value));
        data = value?.ToArray();
        fingerprint = data is null ? string.Empty : Convert.ToHexString(SHA256.HashData(data));
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(Data));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(ChooseButtonText));
    }

    public void Load(Func<Task<byte[]?>> load) => LoadTask = LoadAsync(load);

    private async Task LoadAsync(Func<Task<byte[]?>> load)
    {
        IsBusy = true;
        try
        {
            SetImage(await load());
            baseline = fingerprint;
            OnPropertyChanged(nameof(HasChanges));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ErrorMessage = $"Could not load the product image. {exception.Message}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void RemoveImage() => SetImage(null);
}
