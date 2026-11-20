using Avalonia;
using Avalonia.iOS;
using CoreImage;
using Foundation;
using HisabPro.Desktop;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using UIKit;
namespace HisabPro.iOS;
[Register("AppDelegate")]
public sealed class AppDelegate:AvaloniaAppDelegate<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        LocalDatabase.ApplicationDataDirectoryOverride=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HisabPro");
        DeviceSyncService.Current.Secrets=new IosSyncSecretStore();
        DeviceSyncService.Current.ScanQrCodeAsync=ScanAsync;
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
    private static Task<string?> ScanAsync()
    {
        if(!UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera))
            throw new InvalidOperationException("A camera is not available. Paste the pairing key instead.");
        var completion=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker=new UIImagePickerController {SourceType=UIImagePickerControllerSourceType.Camera};
        picker.Canceled+=(_,_)=>{picker.DismissViewController(true,null);completion.TrySetResult(null);};
        picker.FinishedPickingMedia+=(_,args)=>
        {
            try
            {
                using var image=CIImage.FromCGImage(args.OriginalImage.CGImage!);
                using var detector=CIDetector.CreateQRDetector(null,new CIDetectorOptions {Accuracy=CIDetectorAccuracy.High});
                var text=detector.FeaturesInImage(image).OfType<CIQRCodeFeature>().FirstOrDefault()?.MessageString;
                if(text is null)throw new InvalidOperationException("QR not found. Photograph the whole QR in good light or paste the key.");
                completion.TrySetResult(text);
            }
            catch(Exception exception){completion.TrySetException(exception);}
            finally {picker.DismissViewController(true,null);}
        };
        var root=UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>().SelectMany(scene=>scene.Windows).FirstOrDefault(w=>w.IsKeyWindow)?.RootViewController;
        if(root is null)throw new InvalidOperationException("The camera could not open. Paste the pairing key instead.");
        while(root.PresentedViewController is not null)root=root.PresentedViewController;
        root.PresentViewController(picker,true,null);
        return completion.Task;
    }
}
