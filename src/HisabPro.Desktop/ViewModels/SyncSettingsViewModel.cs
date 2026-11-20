using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Sync;
using QRCoder;

namespace HisabPro.Desktop.ViewModels;
public partial class SyncSettingsViewModel : ObservableObject
{
    private readonly DeviceSyncService service=DeviceSyncService.Current;
    public bool ActivateAfterPairing { get; init; }
    [ObservableProperty] private string relayUrl="";
    [ObservableProperty] private string enteredKey="";
    [ObservableProperty] private string status="";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string error="";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool showKey;
    [ObservableProperty] private string pairingKey="";
    [ObservableProperty] private Bitmap? qrCode;
    public bool HasError=>!string.IsNullOrEmpty(Error);
    public bool IsConfigured=>service.IsConfigured;
    public bool CanShowKey=>service.PairingKey is not null;
    public string ActiveRelayAddress=>service.ActiveRelayAddress ?? "";
    public bool CanScan=>service.ScanQrCodeAsync is not null;
    public bool CanHostLocal=>!OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS();
    public SyncSettingsViewModel()
    {
        Refresh();
        service.StateChanged+=()=>Dispatcher.UIThread.Post(Refresh);
    }
    private void Refresh()
    {
        Status=service.Status;OnPropertyChanged(nameof(IsConfigured));OnPropertyChanged(nameof(CanShowKey));
        OnPropertyChanged(nameof(ActiveRelayAddress));
        if (!CanShowKey) ClearShownKey();
    }
    private async Task RunAsync(Func<Task> action)
    {
        if(IsBusy)return;
        IsBusy=true;Error="";
        try {await action();}
        catch(Exception exception) when(exception is IOException or InvalidOperationException or FormatException or System.Net.WebSockets.WebSocketException or System.Security.Cryptography.CryptographicException or PlatformNotSupportedException or OperationCanceledException)
        {Error=exception is System.Net.WebSockets.WebSocketException or OperationCanceledException ? "Could not reach the relay. Check your internet connection and relay address." : exception.Message;}
        finally {IsBusy=false;Refresh();}
    }
    [RelayCommand] private Task StartHostingAsync()=>RunAsync(async()=>{ClearShownKey(); await service.CreateHostAsync(RelayUrl);});
    [RelayCommand] private Task StartLocalHostingAsync()=>RunAsync(async()=>{ClearShownKey(); await service.CreateLocalHostAsync();});
    [RelayCommand] private Task JoinAsync()=>RunAsync(async()=>{await service.JoinAsync(EnteredKey, ActivateAfterPairing);EnteredKey="";});
    [RelayCommand] private Task ReconnectAsync()=>RunAsync(service.ReconnectAsync);
    [RelayCommand] private Task DisconnectAsync()=>RunAsync(async()=>{await service.DisconnectAsync();ClearShownKey();});
    private void ClearShownKey()
    {
        ShowKey=false;PairingKey="";QrCode?.Dispose();QrCode=null;
    }
    [RelayCommand] private void RevealKey()
    {
        PairingKey=service.PairingKey??"";
        if(PairingKey.Length==0){ClearShownKey();Error="Connect to a running relay first. A pairing QR cannot be shown while relay setup is incomplete.";return;}
        using var data=QRCodeGenerator.GenerateQrCode(PairingKey,QRCodeGenerator.ECCLevel.M);
        using var renderer=new PngByteQRCode(data);
        using var stream=new MemoryStream(renderer.GetGraphic(6));
        QrCode?.Dispose();QrCode=new Bitmap(stream);ShowKey=true;
    }
    [RelayCommand] private Task ScanAsync()=>RunAsync(async()=>
    {
        if(service.ScanQrCodeAsync is null)throw new InvalidOperationException("Paste the manual pairing key on this device.");
        var key=await service.ScanQrCodeAsync();if(key is not null)EnteredKey=key;
    });
}
