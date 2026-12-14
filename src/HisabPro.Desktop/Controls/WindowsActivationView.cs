using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HisabPro.Infrastructure.Licensing;

namespace HisabPro.Desktop.Controls;

// Also protects first launch if an unactivated app folder is copied around setup.
public sealed class WindowsActivationView : UserControl
{
    public WindowsActivationView(ActivationOffer offer, Func<Task> onActivated)
    {
        var code = new TextBox { MaxLength = 5, Watermark = "Five-digit activation code" };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var activate = new Button { Content = "Activate this computer", Classes = { "primary" } };
        var panel = new StackPanel
        {
            Spacing = 16, MaxWidth = 440, Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Activate HisabERP", FontSize = 26, FontWeight = FontWeight.Bold },
                new TextBlock
                {
                    Text = "Enter the five-digit code supplied with your installer. Internet is required once. After activation, you can use HisabERP offline on this computer.",
                    TextWrapping = TextWrapping.Wrap
                },
                code, activate, message
            }
        };
        activate.Click += async (_, _) =>
        {
            if (!ActivationRequest.IsFiveDigitCode(code.Text))
            {
                message.Text = "Enter a five-digit number from 10000 to 99999.";
                return;
            }
            activate.IsEnabled = false;
            code.IsEnabled = false;
            message.Text = "Activating this computer…";
            try
            {
                await WindowsActivation.ActivateAsync(offer, code.Text!);
                code.Text = string.Empty;
                await onActivated();
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
            { message.Text = "Connect to the internet and try again. You can retry an interrupted activation on the same computer."; }
            catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException)
            { message.Text = exception.Message; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or System.Security.SecurityException)
            { message.Text = "Activation could not be saved or verified. Contact HisabERP support."; }
            finally { activate.IsEnabled = true; code.IsEnabled = true; }
        };
        Content = panel;
    }
}
