using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TakeAFlight.App.Models;

namespace TakeAFlight.App;

public partial class FlightTicketCard : UserControl
{
    public FlightTicketCard()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty FlightProperty = DependencyProperty.Register(
        nameof(Flight), typeof(FlightOption), typeof(FlightTicketCard), new PropertyMetadata(null, OnSelectionChanged));
    public static readonly DependencyProperty SelectedFlightProperty = DependencyProperty.Register(
        nameof(SelectedFlight), typeof(FlightOption), typeof(FlightTicketCard), new PropertyMetadata(null, OnSelectionChanged));
    public static readonly DependencyProperty DoubleClickCommandProperty = DependencyProperty.Register(
        nameof(DoubleClickCommand), typeof(ICommand), typeof(FlightTicketCard), new PropertyMetadata(null));
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(FlightTicketCard), new PropertyMetadata(null));
    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(FlightTicketCard), new PropertyMetadata(null));
    public static readonly DependencyProperty AutomationNameProperty = DependencyProperty.Register(
        nameof(AutomationName), typeof(string), typeof(FlightTicketCard), new PropertyMetadata(""));

    public FlightOption? Flight { get => (FlightOption?)GetValue(FlightProperty); set => SetValue(FlightProperty, value); }
    public FlightOption? SelectedFlight { get => (FlightOption?)GetValue(SelectedFlightProperty); set => SetValue(SelectedFlightProperty, value); }
    public ICommand? DoubleClickCommand { get => (ICommand?)GetValue(DoubleClickCommandProperty); set => SetValue(DoubleClickCommandProperty, value); }
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    public object? CommandParameter { get => GetValue(CommandParameterProperty); set => SetValue(CommandParameterProperty, value); }
    public string AutomationName { get => (string)GetValue(AutomationNameProperty); set => SetValue(AutomationNameProperty, value); }

    private static void OnSelectionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var card = (FlightTicketCard)sender;
        if (card.CardOutline is null)
            return;
        var flight = card.Flight;
        var selected = flight is not null && ReferenceEquals(flight, card.SelectedFlight);
        card.CardOutline.OutlineThickness = selected ? 3 : 1;
        var color = selected ? (Color)ColorConverter.ConvertFromString(flight!.AirlineBrandColor)! : Color.FromArgb(0x33, 0, 0, 0);
        card.CardOutline.Outline = new SolidColorBrush(color);
    }

    private void Card_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && DoubleClickCommand is { } command && command.CanExecute(CommandParameter))
        {
            e.Handled = true;
            command.Execute(CommandParameter);
        }
    }
}
