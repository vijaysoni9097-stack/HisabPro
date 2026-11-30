using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using HisabPro.Infrastructure.Licensing;
namespace HisabPro.Desktop.Controls;
public sealed class InstallationActivationView : UserControl
{
    public InstallationActivationView(Func<Task> onActivated)
    {
        var name=new TextBox { Watermark="Your full name",MaxLength=160 };
        var email=new TextBox { Watermark="Email address",MaxLength=200 };
        var phone=new TextBox { Watermark="Phone (optional)",MaxLength=40 };
        var business=new TextBox { Watermark="Business name (optional)",MaxLength=160 };
        var consent=new CheckBox { Content=new TextBlock { Text="Register my contact details, computer name, hashed device ID, OS, app version, and last online IP with Engineer Square for activation and support.",TextWrapping=TextWrapping.Wrap } };
        var message=new TextBlock { TextWrapping=TextWrapping.Wrap };
        var register=new Button { Content="Register this computer",Classes={"primary"} };
        var form=new StackPanel { Spacing=12,Children={name,email,phone,business,consent,register} };
        var code=new TextBox { Watermark="Five-digit activation or renewal code",MaxLength=5 };
        var activate=new Button { Content="Activate / apply renewal",Classes={"primary"} };
        var refresh=new Button { Content="Check approval / renewal" };
        var import=new Button { Content="Import licence file" };
        var approval=new StackPanel { Spacing=12,Children={new TextBlock { Text="Your computer is registered. Engineer Square can now see your pending request. Contact info@engineersquare.in for a five-digit code.",TextWrapping=TextWrapping.Wrap },code,activate,refresh,import} };
        void Update(){form.IsVisible=!UniversalLicensing.IsRegistered;approval.IsVisible=UniversalLicensing.IsRegistered;}
        Update();
        var panel=new StackPanel { Spacing=18,MaxWidth=540,Margin=new Thickness(28),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Children={new TextBlock {Text="Welcome to HisabPro",FontSize=28,FontWeight=FontWeight.Bold},
                new TextBlock {Text="One download for every customer. Register this computer, then enter the activation code from Engineer Square. Internet is needed to register and activate. An activated licence works offline until its expiry.",TextWrapping=TextWrapping.Wrap},form,approval,message} };
        async Task Work(Func<Task> action){panel.IsEnabled=false;message.Text="Connecting…";try{await action();Update();}catch(Exception e)when(e is HttpRequestException or OperationCanceledException){message.Text="Connect to the internet and try again. Your request can be retried safely.";}catch(Exception e)when(e is InvalidOperationException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException){message.Text=e.Message;}finally{panel.IsEnabled=true;}}
        register.Click+=async(_,_)=>{
            if(consent.IsChecked!=true||string.IsNullOrWhiteSpace(name.Text)||!System.Net.Mail.MailAddress.TryCreate(email.Text,out _)){message.Text="Enter your name and email, then agree to register this computer.";return;}
            await Work(async()=>{await UniversalLicensing.RegisterAsync(name.Text,email.Text!,phone.Text??"",business.Text??"");message.Text="Registered as Pending. Contact Engineer Square for your code. Reference: "+UniversalLicensing.Reference;});
        };
        activate.Click+=async(_,_)=>await Work(async()=>{await UniversalLicensing.ActivateAsync(code.Text??"");code.Text="";await onActivated();});
        refresh.Click+=async(_,_)=>await Work(async()=>{await UniversalLicensing.RefreshAsync();if(WindowsActivation.IsActivated&&!UniversalLicensing.IsRevoked)await onActivated();else message.Text=UniversalLicensing.IsRevoked?"This computer was revoked. Contact Engineer Square for a new licence.":"Approval is pending. Ask Engineer Square for your activation code.";});
        import.Click+=async(_,_)=>await Work(async()=>{
            var storage=TopLevel.GetTopLevel(this)?.StorageProvider;if(storage is null)return;
            var files=await storage.OpenFilePickerAsync(new FilePickerOpenOptions {Title="Import your HisabPro licence",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("Licence JSON") { Patterns=new[]{"*.json"} }}});
            if(files.Count==0)return;await using var stream=await files[0].OpenReadAsync();using var reader=new StreamReader(stream);var json=await reader.ReadToEndAsync();
            if(json.Length>32768)throw new InvalidOperationException("Choose a valid licence file.");
            var validation=LicenseService.ImportLicenseJson(json);if(!validation.IsSignatureValid||validation.IsExpired)throw new InvalidOperationException(validation.Message);
            await onActivated();
        });
        Content=new ScrollViewer { Content=panel };
    }
}
