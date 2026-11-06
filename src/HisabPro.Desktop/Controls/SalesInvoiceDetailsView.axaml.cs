using Avalonia.Controls;
using Avalonia.Threading;

namespace HisabPro.Desktop.Controls;

public sealed partial class SalesInvoiceDetailsView : UserControl
{
    public SalesInvoiceDetailsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not null)
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsEffectivelyVisible) return;
                    this.FindControl<ScrollViewer>("InvoiceDetailsScroll")!.Offset = default;
                    this.FindControl<Button>("BackToInvoiceHistory")?.Focus();
                });
        };
    }
}
