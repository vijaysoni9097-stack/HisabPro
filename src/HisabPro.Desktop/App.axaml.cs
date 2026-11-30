using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Desktop.Controls;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop;

public class App : Application
{
    public static Func<Window>? DesktopWindowFactory { get; set; }
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = DesktopWindowFactory!();
            desktop.MainWindow = window;
            _ = InitializeBusinessAsync(view => window.Content = view);
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime mobile)
        {
            mobile.MainView = new TextBlock { Text = "Opening HisabPro…", Margin = new Thickness(24) };
            _ = InitializeBusinessAsync(view => mobile.MainView = view);
        }
        base.OnFrameworkInitializationCompleted();
    }
    private static bool refreshStarted;
    private static void StartLicenceRefresh()
    {
        if (refreshStarted) return;
        refreshStarted=true;
        _ = Task.Run(async () => {
            using var timer=new PeriodicTimer(TimeSpan.FromMinutes(15));
            while (await timer.WaitForNextTickAsync()) await UniversalLicensing.RefreshWhenAvailableAsync();
        });
    }
    private static async Task InitializeBusinessAsync(Action<Control> show)
    {
        try
        {
            if (OperatingSystem.IsWindows() && ActivationOffer.LoadEmbedded() is { } offer && !WindowsActivation.IsActivated)
            {
                show(new WindowsActivationView(offer, () => InitializeBusinessAsync(show)));
                return;
            }
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            {
                await UniversalLicensing.RefreshWhenAvailableAsync();
                if (!UniversalLicensing.IsRegistered || !WindowsActivation.IsActivated || UniversalLicensing.IsRevoked)
                {
                    show(new InstallationActivationView(() => InitializeBusinessAsync(show)));
                    return;
                }
                StartLicenceRefresh();
            }
            await DeviceSyncService.Current.RestoreAsync();
            if (!LocalDatabase.IsPairedClient)
            {
                await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
                await database.Database.MigrateAsync();
            }
            show(new MainView());
        }
        catch (Exception exception)
        {
            var retry = new Button { Content = "Try again", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            retry.Click += async (_, _) => await InitializeBusinessAsync(show);
            show(new StackPanel { Margin = new Thickness(24), Spacing = 12,
                Children = { new TextBlock { Text = "HisabPro could not open. " + exception.Message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, retry } });
        }
    }
}
