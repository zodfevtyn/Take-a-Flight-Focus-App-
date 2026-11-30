using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TakeAFlight.App.Models;

namespace TakeAFlight.App;

public partial class FlightTicketCard : UserControl
{
    public FlightTicketCard()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty FlightProperty = DependencyProperty.Register(
        nameof(Flight), typeof(FlightOption), typeof(FlightTicketCard), new PropertyMetadata(null));
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(FlightTicketCard), new PropertyMetadata(null));
    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(FlightTicketCard), new PropertyMetadata(null));
    public static readonly DependencyProperty AutomationNameProperty = DependencyProperty.Register(
        nameof(AutomationName), typeof(string), typeof(FlightTicketCard), new PropertyMetadata(""));

    public FlightOption? Flight { get => (FlightOption?)GetValue(FlightProperty); set => SetValue(FlightProperty, value); }
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    public object? CommandParameter { get => GetValue(CommandParameterProperty); set => SetValue(CommandParameterProperty, value); }
    public string AutomationName { get => (string)GetValue(AutomationNameProperty); set => SetValue(AutomationNameProperty, value); }
}
