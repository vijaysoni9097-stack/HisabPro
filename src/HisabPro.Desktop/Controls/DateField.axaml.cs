using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;

namespace HisabPro.Desktop.Controls;

public sealed partial class DateField : UserControl
{
    public static readonly StyledProperty<DateTime?> SelectedDateProperty =
        AvaloniaProperty.Register<DateField, DateTime?>(nameof(SelectedDate), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<bool> IsCalendarOpenProperty =
        AvaloniaProperty.Register<DateField, bool>(nameof(IsCalendarOpen));

    public DateTime? SelectedDate
    {
        get => GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }
    public bool IsCalendarOpen
    {
        get => GetValue(IsCalendarOpenProperty);
        set => SetValue(IsCalendarOpenProperty, value);
    }
    public DateField() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedDateProperty) SetCurrentValue(IsCalendarOpenProperty, false);
    }
    private void OpenCalendar(object? sender, RoutedEventArgs args)
    {
        this.FindControl<Calendar>("DateCalendar")!.DisplayDate = SelectedDate ?? DateTime.Today;
        SetCurrentValue(IsCalendarOpenProperty, !IsCalendarOpen);
    }
    private void SelectToday(object? sender, RoutedEventArgs args)
    {
        SetCurrentValue(SelectedDateProperty, DateTime.Today);
        SetCurrentValue(IsCalendarOpenProperty, false);
    }
}
