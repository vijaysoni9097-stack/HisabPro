using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace HisabPro.Desktop.ViewModels;

public partial class CustomersAndSuppliersViewModel : ObservableObject
{
    [ObservableProperty]
    private bool isCustomersTab = true;

    public bool IsSuppliersTab => !IsCustomersTab;

    public CustomersViewModel Customers { get; } = new();
    public SuppliersViewModel Suppliers { get; } = new();

    partial void OnIsCustomersTabChanged(bool value) =>
        OnPropertyChanged(nameof(IsSuppliersTab));

    [RelayCommand]
    private void ShowCustomers() => IsCustomersTab = true;

    [RelayCommand]
    private void ShowSuppliers() => IsCustomersTab = false;

    public async Task LoadAsync()
    {
        await Task.WhenAll(Customers.LoadAsync(), Suppliers.LoadAsync());
    }
}
