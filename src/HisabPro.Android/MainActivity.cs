using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Avalonia;
using Avalonia.Android;
using HisabPro.Desktop;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using ZXing;
using AndroidActivityResult = Android.App.Result;
using Path = System.IO.Path;

namespace HisabPro.Android;
[Activity(Label="HisabERP",Theme="@style/HisabProTheme",Icon="@drawable/hisabpro_icon",MainLauncher=true,Exported=true,
 ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.UiMode,
 WindowSoftInputMode=global::Android.Views.SoftInput.AdjustResize)]
public sealed class MainActivity:AvaloniaMainActivity<App>
{
    private TaskCompletionSource<string?>? scanning;
    private string? photoPath;
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        LocalDatabase.ApplicationDataDirectoryOverride=Path.Combine(FilesDir!.AbsolutePath,"HisabPro");
        DeviceSyncService.Current.Secrets=new AndroidSyncSecretStore(this);
        DeviceSyncService.Current.ScanQrCodeAsync=ScanAsync;
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
    private Task<string?> ScanAsync()
    {
        if(scanning is not null)throw new InvalidOperationException("A QR scan is already open.");
        var intent=new Intent(MediaStore.ActionImageCapture);
        if(intent.ResolveActivity(PackageManager!) is null)throw new InvalidOperationException("No camera app is available. Paste the pairing key instead.");
        var directory=Path.Combine(CacheDir!.AbsolutePath,"qr");Directory.CreateDirectory(directory);
        photoPath=Path.Combine(directory,Guid.NewGuid()+".jpg");
        var uri=AndroidX.Core.Content.FileProvider.GetUriForFile(this,"com.engineersquare.hisabpro.files",new Java.IO.File(photoPath));
        intent.PutExtra(MediaStore.ExtraOutput,uri);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission|ActivityFlags.GrantWriteUriPermission);
        scanning=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try {StartActivityForResult(intent,701);return scanning.Task;}
        catch {scanning=null;throw;}
    }
    protected override void OnActivityResult(int requestCode,AndroidActivityResult resultCode,Intent? data)
    {
        base.OnActivityResult(requestCode,resultCode,data);
        if(requestCode!=701||scanning is null)return;
        var completion=scanning;scanning=null;
        try
        {
            if(resultCode!=AndroidActivityResult.Ok){completion.TrySetResult(null);return;}
            using var bounds=new BitmapFactory.Options {InJustDecodeBounds=true};
            BitmapFactory.DecodeFile(photoPath!,bounds);
            var sample=1;
            while(Math.Max(bounds.OutWidth,bounds.OutHeight)/sample>2048)sample*=2;
            using var decode=new BitmapFactory.Options {InSampleSize=sample};
            using var bitmap=BitmapFactory.DecodeFile(photoPath!,decode);
            if(bitmap is null)throw new InvalidOperationException("Could not read that photo. Paste the key instead.");
            var pixels=new int[bitmap.Width*bitmap.Height];bitmap.GetPixels(pixels,0,bitmap.Width,0,0,bitmap.Width,bitmap.Height);
            var rgb=new byte[pixels.Length*3];
            for(var i=0;i<pixels.Length;i++){rgb[i*3]=(byte)(pixels[i]>>16);rgb[i*3+1]=(byte)(pixels[i]>>8);rgb[i*3+2]=(byte)pixels[i];}
            var reader=new BarcodeReaderGeneric {Options=new ZXing.Common.DecodingOptions {TryHarder=true,PossibleFormats=[BarcodeFormat.QR_CODE]}};
            var result=reader.Decode(new RGBLuminanceSource(rgb,bitmap.Width,bitmap.Height,RGBLuminanceSource.BitmapFormat.RGB24));
            if(result is null)throw new InvalidOperationException("QR not found. Photograph the whole QR in good light or paste the key.");
            completion.TrySetResult(result.Text);
        }
        catch(Exception exception){completion.TrySetException(exception);}
        finally {if(photoPath is not null)File.Delete(photoPath);photoPath=null;}
    }
}
