using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TakeAFlight.App.Models;
using TakeAFlight.App.ViewModels;

namespace TakeAFlight.App;

public partial class FlightSearchResults : UserControl
{
    private static readonly Color IdleColor = Color.FromArgb(0x33, 0, 0, 0);
    private readonly SolidColorBrush startTint = new(IdleColor);

    public FlightSearchResults()
    {
        InitializeComponent();
        StartSurface.Surface = startTint;
    }

    public static readonly DependencyProperty SelectedFlightProperty = DependencyProperty.Register(
        nameof(SelectedFlight), typeof(FlightOption), typeof(FlightSearchResults), new PropertyMetadata(null, OnSelectedFlightChanged));

    public FlightOption? SelectedFlight { get => (FlightOption?)GetValue(SelectedFlightProperty); set => SetValue(SelectedFlightProperty, value); }

    public void ResetPosition() => ResultCards.ResetPosition();

    private static void OnSelectedFlightChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        => ((FlightSearchResults)sender).UpdateStartAppearance();

    private void UpdateStartAppearance()
    {
        if (StartLabel is null)
            return;
        var flight = SelectedFlight;
        var color = flight is null ? IdleColor : (Color)ColorConverter.ConvertFromString(flight.AirlineBrandColor)!;
        var duration = TimeSpan.FromMilliseconds(DataContext is MainViewModel { ReducedMotion: true } ? 0 : 200);
        startTint.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(startTint.Color, color, duration));
        StartLabel.BeginAnimation(OpacityProperty, new DoubleAnimation(StartLabel.Opacity, flight is null ? 0.60 : 1.0, duration));
    }
}
