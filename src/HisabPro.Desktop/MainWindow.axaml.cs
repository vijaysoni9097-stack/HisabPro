using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HisabPro.Desktop.ViewModels;
using System.ComponentModel;

namespace HisabPro.Desktop;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        using var iconStream = AssetLoader.Open(new Uri("avares://HisabPro.Desktop/Assets/hisabpro-app.ico"));
        Icon = new WindowIcon(iconStream);
        if (DataContext is MainWindowViewModel viewModel)
        {
            ConfigureLowStockTicker(viewModel);
            void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(viewModel.IsAuthenticated) && !viewModel.IsAuthenticated)
                    Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("LoginUsernameInput")?.Focus(), DispatcherPriority.Loaded);
            }
            viewModel.PropertyChanged += OnSessionChanged;
            Closed += (_, _) => viewModel.PropertyChanged -= OnSessionChanged;
            viewModel.ConfigureStoragePickers(
                () => PickFolderAsync("Choose a backup folder"),
                () => PickFolderAsync("Choose a folder for CSV files"),
                PickBackupFileAsync);
            viewModel.ConfigureLicensePickers(PickLicenseFileAsync, PickOwnerRecoveryFileAsync);
        }
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.FirstOrDefault()?.Path.LocalPath;
    }

    private async Task<string?> PickBackupFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a HisabPro backup",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("HisabPro database backup") { Patterns = ["*.db"] },
                new FilePickerFileType("All files") { Patterns = ["*"] }
            ]
        });
        return files.FirstOrDefault()?.Path.LocalPath;
    }

    private async Task<string?> PickLicenseFileAsync() =>
        await PickSignedFileAsync("Choose a HisabPro license or renewal file", "license");

    private async Task<string?> PickOwnerRecoveryFileAsync() =>
        await PickSignedFileAsync("Choose a signed owner recovery file", "recovery");

    private async Task<string?> PickSignedFileAsync(string title, string fileDescription)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType($"HisabPro {fileDescription} file") { Patterns = ["*.json"] },
                new FilePickerFileType("All files") { Patterns = ["*"] }
            ]
        });
        return files.FirstOrDefault()?.Path.LocalPath;
    }
}
