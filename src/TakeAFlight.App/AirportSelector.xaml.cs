using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TakeAFlight.App.Models;
using TakeAFlight.App.Services;

namespace TakeAFlight.App;

public partial class AirportSelector : UserControl
{
    private bool loadingResults;
    private bool descending;

    public AirportSelector()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => RefreshSelectionText();
        Loaded += (_, _) => RefreshSelectionText();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                ResultsPopup.IsOpen = false;
            else
                RefreshSelectionText();
        };
    }

    public static readonly DependencyProperty SelectedLocationProperty = DependencyProperty.Register(
        nameof(SelectedLocation), typeof(LocationSelection), typeof(AirportSelector),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectionChanged));
    public static readonly DependencyProperty OppositeLocationProperty = DependencyProperty.Register(
        nameof(OppositeLocation), typeof(LocationSelection), typeof(AirportSelector), new PropertyMetadata(null));
    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(AirportSelector), new PropertyMetadata("Country, city or airport", OnPlaceholderChanged));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(AirportSelector), new PropertyMetadata("\U00100DF0"));
    public static readonly DependencyProperty TrailingWidthProperty = DependencyProperty.Register(
        nameof(TrailingWidth), typeof(double), typeof(AirportSelector), new PropertyMetadata(0d));

    public LocationSelection? SelectedLocation { get => (LocationSelection?)GetValue(SelectedLocationProperty); set => SetValue(SelectedLocationProperty, value); }
    public LocationSelection? OppositeLocation { get => (LocationSelection?)GetValue(OppositeLocationProperty); set => SetValue(OppositeLocationProperty, value); }
    public string PlaceholderText { get => (string)GetValue(PlaceholderTextProperty); set => SetValue(PlaceholderTextProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public double TrailingWidth { get => (double)GetValue(TrailingWidthProperty); set => SetValue(TrailingWidthProperty, value); }

    private static void OnSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((AirportSelector)d).RefreshSelectionText();

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((AirportSelector)d).Placeholder.Text = e.NewValue?.ToString() ?? "";

    private void RefreshSelectionText()
    {
        if (SearchBox is null)
            return;
        SearchBox.Text = SelectedLocation?.DisplayLabel ?? "";
        SelectionText.Text = SearchBox.Text;
        SearchBox.CaretIndex = 0;
        SearchBox.ScrollToHorizontalOffset(0);
        Placeholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ClosePopup() => ResultsPopup.IsOpen = false;

    private void OpenPopup()
    {
        QueryBox.Text = "";
        Filter();
        ResultsPopup.IsOpen = true;
        Dispatcher.BeginInvoke(new Action(() => QueryBox.Focus()));
    }

    private void OnGotFocus(object sender, RoutedEventArgs e) => OpenPopup();

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!ResultsPopup.IsOpen)
            return;
        Filter();
    }

    private void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        if (ResultsList.SelectedItem is LocationSearchResult result)
            Choose(result);
        else if (ResultsList.Items.Count > 0)
            Choose((LocationSearchResult)ResultsList.Items[0]);
        e.Handled = true;
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        Filter();
        ResultsList.Focus();
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        descending = !descending;
        SortButton.Content = descending ? "A–Z ↑" : "A–Z ↓";
        Filter();
    }

    private void Filter()
    {
        var results = new LocationSearchService(WorldAirportRepository.Instance).Search(QueryBox.Text, OppositeLocation, descending);
        loadingResults = true;
        ResultsList.ItemsSource = results;
        if (results.Count > 0)
            ResultsList.SelectedIndex = 0;
        loadingResults = false;
        StatusText.Text = OppositeLocation is null
            ? $"{results.Count} locations with direct routes"
            : $"{results.Count} locations connected to {OppositeLocation.Label}";
        SortButton.Visibility = results.Any(result => result.Kind != LocationKind.Airport) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loadingResults && ResultsList.SelectedItem is LocationSearchResult result)
            Choose(result);
    }

    private void ResultsList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ResultsList.SelectedItem is LocationSearchResult result)
            Choose(result);
    }

    private void Choose(LocationSearchResult result)
    {
        SelectedLocation = result.Selection;
        ResultsPopup.IsOpen = false;
        Keyboard.ClearFocus();
    }
}
