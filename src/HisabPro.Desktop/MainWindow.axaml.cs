using Avalonia.Controls;
using Avalonia.Platform;
namespace HisabPro.Desktop;
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        using var stream = AssetLoader.Open(new Uri("avares://HisabPro.UI/Assets/hisabpro-app.ico"));
        Icon = new WindowIcon(stream);
    }
}
