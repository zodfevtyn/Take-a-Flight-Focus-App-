using System.Windows;
using System.Windows.Controls;
using TakeAFlight.App.Models;

namespace TakeAFlight.App;

public partial class AirportSelector : UserControl
{
    public AirportSelector() => InitializeComponent();

    public static readonly DependencyProperty SelectedLocationProperty = DependencyProperty.Register(
        nameof(SelectedLocation), typeof(LocationSelection), typeof(AirportSelector),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(AirportSelector), new PropertyMetadata("Country, city or airport"));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(AirportSelector), new PropertyMetadata(IconGlyphs.Departure));
    public static readonly DependencyProperty TrailingWidthProperty = DependencyProperty.Register(
        nameof(TrailingWidth), typeof(GridLength), typeof(AirportSelector), new PropertyMetadata(new GridLength(0)));

    public LocationSelection? SelectedLocation { get => (LocationSelection?)GetValue(SelectedLocationProperty); set => SetCurrentValue(SelectedLocationProperty, value); }
    public string PlaceholderText { get => (string)GetValue(PlaceholderTextProperty); set => SetValue(PlaceholderTextProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public GridLength TrailingWidth { get => (GridLength)GetValue(TrailingWidthProperty); set => SetValue(TrailingWidthProperty, value); }

    public event RoutedEventHandler? OpenRequested;

    private void Open_Click(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(this, e);
}
