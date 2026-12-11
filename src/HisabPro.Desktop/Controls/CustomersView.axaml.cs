using Avalonia.Controls;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class CustomersView : UserControl
{
    public CustomersView() => InitializeComponent();

    private async void OnCustomerSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is CustomersViewModel model && sender is ListBox list)
        {
            await model.SelectCustomerAsync(list.SelectedItem as CustomerDirectoryRow);
        }
    }
}
