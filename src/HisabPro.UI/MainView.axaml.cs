using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HisabPro.Desktop.ViewModels;
using System.ComponentModel;

namespace HisabPro.Desktop;

public sealed partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateLayoutForWidth();
        if (DataContext is MainWindowViewModel viewModel)
        {
            ConfigureLowStockTicker(viewModel);
            void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(viewModel.PageTitle)) { menuOpen = false; UpdateLayoutForWidth(); }
                if (args.PropertyName == nameof(viewModel.IsAuthenticated) && !viewModel.IsAuthenticated)
                    Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("LoginUsernameInput")?.Focus(), DispatcherPriority.Loaded);
            }
            viewModel.PropertyChanged += OnSessionChanged;
            void OnGalleryChanged(object? sender, PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(viewModel.Gallery.IsShowcase)) UpdateLayoutForWidth();
            }
            viewModel.Gallery.PropertyChanged += OnGalleryChanged;
            DetachedFromVisualTree += (_, _) => viewModel.PropertyChanged -= OnSessionChanged;
            DetachedFromVisualTree += (_, _) => viewModel.Gallery.PropertyChanged -= OnGalleryChanged;
            viewModel.ConfigureStoragePickers(
                () => PickFolderAsync("Choose a backup folder"),
                () => PickFolderAsync("Choose a folder for CSV files"),
                PickBackupFileAsync);
            viewModel.ConfigureLicensePickers(PickLicenseFileAsync, PickOwnerRecoveryFileAsync);
            if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
                viewModel.BackupImport.ConfigurePortableStorage(SavePortableFileAsync);
        }
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
        {
            if (title.Contains("CSV", StringComparison.OrdinalIgnoreCase)) return await PickCsvFilesAsync();
            var directory = Path.Combine(HisabPro.Infrastructure.Persistence.LocalDatabase.GetApplicationDataDirectory(), "Backups");
            Directory.CreateDirectory(directory);
            return directory;
        }
        var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickBackupFileAsync()
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a HisabPro backup",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("HisabPro database backup") { Patterns = ["*.db"] },
                new FilePickerFileType("All files") { Patterns = ["*"] }
            ]
        });
        return await CachePickedFileAsync(files.FirstOrDefault());
    }

    private async Task<string?> PickLicenseFileAsync() =>
        await PickSignedFileAsync("Choose a HisabPro license or renewal file", "license");

    private async Task<string?> PickOwnerRecoveryFileAsync() =>
        await PickSignedFileAsync("Choose a signed owner recovery file", "recovery");

    private async Task<string?> PickSignedFileAsync(string title, string fileDescription)
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType($"HisabPro {fileDescription} file") { Patterns = ["*.json"] },
                new FilePickerFileType("All files") { Patterns = ["*"] }
            ]
        });
        return await CachePickedFileAsync(files.FirstOrDefault());
    }
    private static async Task<string?> CachePickedFileAsync(IStorageFile? file)
    {
        if (file is null) return null;
        if (file.TryGetLocalPath() is { } localPath) return localPath;
        // Android's document picker returns content:// URLs, not filesystem paths.
        var directory = Path.Combine(Path.GetTempPath(), "HisabPro-imports", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, Path.GetFileName(file.Name));
        await using var input = await file.OpenReadAsync();
        await using var output = File.Create(destination);
        await input.CopyToAsync(output);
        return destination;
    }

    private async Task<bool> SavePortableFileAsync(string path)
    {
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save HisabPro file", SuggestedFileName = Path.GetFileName(path), ShowOverwritePrompt = true
        });
        if (file is null) return false;
        await using var output = await file.OpenWriteAsync();
        await using var input = File.OpenRead(path);
        await input.CopyToAsync(output);
        return true;
    }
    private async Task<string?> PickCsvFilesAsync()
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select completed CSV files for this module", AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }]
        });
        if (files.Count == 0) return null;
        var directory = Path.Combine(Path.GetTempPath(), "HisabPro-CSV-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        foreach (var file in files)
        {
            await using var input = await file.OpenReadAsync();
            await using var output = File.Create(Path.Combine(directory, Path.GetFileName(file.Name)));
            await input.CopyToAsync(output);
        }
        return directory;
    }

    private bool menuOpen;
    private void ToggleMenu(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        menuOpen = !menuOpen;
        UpdateLayoutForWidth();
    }

    private void UpdateLayoutForWidth()
    {
        var compact = Bounds.Width < 760;
        var showcase = DataContext is MainWindowViewModel { IsGallery: true, Gallery.IsShowcase: true };
        Classes.Set("compact", compact);
        var workspace = this.FindControl<Grid>("WorkspaceGrid")!;
        workspace.ColumnDefinitions = new ColumnDefinitions(compact || showcase ? "*" : "212,*");
        var navigation = this.FindControl<Border>("NavigationPanel")!;
        navigation.IsVisible = !showcase && (!compact || menuOpen);
        navigation.Width = compact ? Math.Min(280, Bounds.Width) : double.NaN;
        navigation.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        navigation.ZIndex = 10;
        var content = this.FindControl<Grid>("WorkspaceContent")!;
        Grid.SetColumn(content, compact || showcase ? 0 : 1);
        this.FindControl<Border>("WorkspaceHeader")!.IsVisible = !showcase;
        this.FindControl<Border>("WorkspaceTicker")!.IsVisible = !showcase;
        this.FindControl<Button>("MenuButton")!.IsVisible = compact;
        var login = this.FindControl<Grid>("LoginGrid")!;
        login.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "*,*");
        this.FindControl<Border>("LoginBrand")!.IsVisible = !compact;
        var form = this.FindControl<Border>("LoginForm")!;
        Grid.SetColumn(form, compact ? 0 : 1);
        form.Padding = new Avalonia.Thickness(compact ? 12 : 40);
    }
}
