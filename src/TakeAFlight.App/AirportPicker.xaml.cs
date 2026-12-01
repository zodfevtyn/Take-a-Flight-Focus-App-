using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TakeAFlight.App.Models;
using TakeAFlight.App.Services;

namespace TakeAFlight.App;

public partial class AirportPicker : UserControl
{
    public const double TitleHeight = 32;
    private const double WheelDistance = 48;
    private const double MaximumPull = 96;
    private const double ElasticRange = 48;
    private const int LocationPageSize = 32;
    private static readonly Typeface symbolTypeface = new(
        new FontFamily("SF Pro Text"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);

    private readonly LocationSearchService search = new(WorldAirportRepository.Instance);
    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly List<(char Letter, FrameworkElement Header)> letterHeaders = [];
    private IReadOnlyList<LocationSearchResult>? countries;
    private IReadOnlyList<LocationSearchResult>? searchResults;
    private LocationSearchResult? firstResult;
    private LocationSelection? pending;
    private LocationSearchResult? country;
    private LocationSearchResult? city;
    private FrameworkElement? activeStickyHeader;
    private bool descending;
    private bool updatingQuery;
    private bool scrollAnimationRunning;
    private double scrollPosition;
    private double scrollTarget;
    private double scrollVelocity;
    private double lastRenderTime;
    private long wheelReleaseTime;

    public AirportPicker()
    {
        InitializeComponent();
        searchTimer.Tick += (_, _) => ApplySearch();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                StopScrollAnimation();
        };
        SortButton.Content = AccessibleGlyph(IconGlyphs.Swap, "↕");
        ConfirmButton.Content = AccessibleGlyph("\U00100185", "✓");
    }

    public event Action<LocationSelection?>? Confirmed;
    public event Action? Dismissed;

    public void Open(string title, string glyph, LocationSelection? selection)
    {
        CancelSearch();
        PickerTitle.Text = title;
        PickerGlyph.Text = AccessibleGlyph(glyph, glyph == IconGlyphs.Arrival ? "↘" : "↗");
        countries ??= search.BrowseCountries();
        country = null;
        city = null;
        descending = false;
        SetPending(selection);
        ShowBrowsePage();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && IsHitTestVisible)
            {
                QueryBox.Focus();
                if (pending is not null && IsLabelFullyVisible())
                    QueryBox.SelectAll();
            }
        }));
    }

    public void CancelSearch() => searchTimer.Stop();

    private static string AccessibleGlyph(string glyph, string fallback)
        => symbolTypeface.TryGetGlyphTypeface(out var font) && font.CharacterToGlyphMap.ContainsKey(char.ConvertToUtf32(glyph, 0))
            ? glyph
            : fallback;

    private bool IsLabelFullyVisible() => QueryBox.ExtentWidth <= QueryBox.ViewportWidth;

    private void SetPending(LocationSelection? selection)
    {
        pending = selection;
        var cityLabel = selection is null ? "" : string.Join(", ", new[] { selection.City, selection.CountryName }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        updatingQuery = true;
        QueryBox.Text = selection?.Kind switch
        {
            LocationKind.Airport => string.IsNullOrEmpty(cityLabel) ? selection.AirportCode : $"{selection.AirportCode} · {cityLabel}",
            LocationKind.City => cityLabel,
            LocationKind.Country => selection.Label,
            _ => ""
        };
        updatingQuery = false;
        ConfirmButton.Visibility = selection is null ? Visibility.Collapsed : Visibility.Visible;
        UpdatePlaceholder();
        QueryBox.CaretIndex = QueryBox.Text.Length;
        if (selection is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (ReferenceEquals(pending, selection))
                    QueryBox.ScrollToHorizontalOffset(Math.Max(0, QueryBox.ExtentWidth - QueryBox.ViewportWidth));
            }));
    }

    private void UpdatePlaceholder() =>
        QueryPlaceholder.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (QueryPlaceholder is null || updatingQuery)
            return;
        UpdatePlaceholder();
        pending = null;
        ConfirmButton.Visibility = Visibility.Collapsed;
        CancelSearch();
        if (string.IsNullOrWhiteSpace(QueryBox.Text))
        {
            country = null;
            city = null;
            ShowBrowsePage();
        }
        else
        {
            searchTimer.Start();
        }
    }

    private void ApplySearch()
    {
        CancelSearch();
        searchResults = search.Search(QueryBox.Text);
        RenderList();
    }

    private void ShowBrowsePage()
    {
        searchResults = null;
        RenderList();
    }

    private void RenderList()
    {
        var isSearch = searchResults is not null;
        BackButton.Visibility = isSearch || country is not null || city is not null ? Visibility.Visible : Visibility.Collapsed;
        firstResult = null;
        activeStickyHeader = null;
        letterHeaders.Clear();
        BrowseRows.Children.Clear();
        BrowseClip.Clip = null;
        StickyHeader.Visibility = Visibility.Collapsed;
        SectionTitle.Text = isSearch ? "Search results"
            : city is not null ? "Airports"
            : country is not null ? "Cities" : "Countries & Regions";
        EmptyMessage.Text = "";

        if (!isSearch && city is not null)
        {
            var heading = string.Join(", ", new[] { city.Selection.City, city.Selection.CountryName }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
            var airports = city.Airports.Select(AirportResult);
            BrowseRows.Children.Add(CreateHeader(heading, city.Airports.Count));
            AddLocationPages(Sort(airports));
        }
        else
        {
            var locations = searchResults ?? LocationsInCountry();
            var groups = locations.GroupBy(result => Initial(result.Title))
                .OrderBy(group => group.Key == '#')
                .ThenBy(group => descending ? -group.Key : group.Key);
            foreach (var section in groups)
            {
                var header = CreateHeader(section.Key.ToString());
                BrowseRows.Children.Add(header);
                letterHeaders.Add((section.Key, header));
                AddLocationPages(Sort(section));
            }
            if (locations.Count == 0)
                EmptyMessage.Text = isSearch ? "No matching locations"
                    : country is null ? "No available locations" : "No cities with airports";
        }

        UpdateLetterRail();
        JumpTo(0);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateStickyHeader));
    }

    private IReadOnlyList<LocationSearchResult> LocationsInCountry()
    {
        if (country is null)
            return countries ?? [];
        var airportsWithoutCity = country.Airports.Where(airport => string.IsNullOrWhiteSpace(airport.Municipality))
            .Select(AirportResult).ToArray();
        if (airportsWithoutCity.Length > 0)
            SectionTitle.Text = "Cities & airports";
        return [.. country.Cities, .. airportsWithoutCity];
    }

    private static LocationSearchResult AirportResult(WorldAirport airport)
        => new(LocationSelection.Airport(airport), [airport]);

    private IEnumerable<LocationSearchResult> Sort(IEnumerable<LocationSearchResult> results)
    {
        var byKind = results.OrderBy(result => result.Kind);
        return descending
            ? byKind.ThenByDescending(result => result.Title, StringComparer.OrdinalIgnoreCase)
            : byKind.ThenBy(result => result.Title, StringComparer.OrdinalIgnoreCase);
    }

    private static char Initial(string title)
    {
        var initial = char.ToUpperInvariant(title.Normalize(NormalizationForm.FormD).FirstOrDefault());
        return initial is >= 'A' and <= 'Z' ? initial : '#';
    }

    private static FrameworkElement CreateHeader(string title, int? airportCount = null)
    {
        var heading = new DockPanel();
        if (airportCount is { } count)
        {
            var countLabel = new TextBlock
            {
                Text = count.ToString(CultureInfo.CurrentCulture), FontSize = 16, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.Black, Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(countLabel, Dock.Right);
            heading.Children.Add(countLabel);
        }
        heading.Children.Add(new TextBlock
        {
            Text = title, FontSize = airportCount is null ? 14 : 16, FontWeight = FontWeights.SemiBold,
            Foreground = airportCount is null ? new SolidColorBrush(Color.FromArgb(102, 0, 0, 0)) : Brushes.Black,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(heading);
        header.Children.Add(new Border
        {
            Height = 1, CornerRadius = new CornerRadius(0.5),
            Background = new SolidColorBrush(Color.FromArgb(51, 0, 0, 0)),
            Margin = new Thickness(0, airportCount is null ? 4 : 10, 0, 0)
        });
        return header;
    }

    private void AddLocationPages(IEnumerable<LocationSearchResult> locations)
    {
        var rows = locations.ToArray();
        if (rows.Length == 0)
            return;
        firstResult ??= rows[0];
        var style = (Style)FindResource("LocationRow");
        var section = new StackPanel();
        BrowseRows.Children.Add(section);
        var more = new Button { Style = style, Foreground = Brushes.DimGray };
        var loaded = 0;
        void LoadPage()
        {
            section.Children.Remove(more);
            var end = Math.Min(loaded + LocationPageSize, rows.Length);
            for (; loaded < end; loaded++)
                section.Children.Add(new Button { Style = style, DataContext = rows[loaded], Content = rows[loaded].Title });
            if (loaded < rows.Length)
            {
                more.Content = $"Show more ({rows.Length - loaded})";
                section.Children.Add(more);
            }
        }
        more.Click += (_, _) => LoadPage();
        LoadPage();
    }

    private void UpdateLetterRail()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        LetterRail.Children.Clear();
        foreach (var letter in descending ? alphabet.Reverse() : alphabet.AsEnumerable())
        {
            var button = new Button
            {
                Style = (Style)FindResource("LetterButton"),
                Content = letter.ToString(),
                IsEnabled = letterHeaders.Any(header => header.Letter == letter)
            };
            button.Click += (_, _) =>
            {
                var header = letterHeaders.First(section => section.Letter == letter).Header;
                JumpTo(OffsetOf(header));
            };
            LetterRail.Children.Add(button);
        }
    }

    private double OffsetOf(FrameworkElement header) => header.TranslatePoint(new Point(), BrowseRows).Y;

    private double MaximumScroll => Math.Max(0, BrowseRows.ActualHeight - BrowseViewport.ActualHeight);

    private void BrowseLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!scrollAnimationRunning)
            JumpTo(scrollPosition);
        else
            UpdateScrollVisual();
    }

    private void JumpTo(double offset)
    {
        StopScrollAnimation();
        scrollPosition = scrollTarget = Math.Clamp(offset, 0, MaximumScroll);
        scrollVelocity = 0;
        UpdateScrollVisual();
    }

    private void Picker_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((!BrowseViewport.IsMouseOver && !LetterRail.IsMouseOver) || BrowseRows.Children.Count == 0)
            return;
        scrollTarget = Math.Clamp(scrollTarget - e.Delta / 120.0 * WheelDistance, -MaximumPull, MaximumScroll + MaximumPull);
        wheelReleaseTime = Environment.TickCount64 + 120;
        StartScrollAnimation();
        e.Handled = true;
    }

    private void BrowseViewport_ManipulationStarting(object sender, ManipulationStartingEventArgs e)
    {
        if (BrowseRows.Children.Count == 0)
        {
            e.Cancel();
            return;
        }
        StopScrollAnimation();
        scrollTarget = scrollPosition;
        scrollVelocity = 0;
        e.ManipulationContainer = BrowseViewport;
        e.Mode = ManipulationModes.TranslateY;
        e.Handled = true;
    }

    private void BrowseViewport_ManipulationDelta(object sender, ManipulationDeltaEventArgs e)
    {
        scrollPosition = Math.Clamp(scrollPosition - e.DeltaManipulation.Translation.Y, -MaximumPull, MaximumScroll + MaximumPull);
        UpdateScrollVisual();
        if (e.IsInertial && Math.Abs(scrollPosition - Math.Clamp(scrollPosition, 0, MaximumScroll)) >= 32)
            e.Complete();
        e.Handled = true;
    }

    private void BrowseViewport_ManipulationInertiaStarting(object sender, ManipulationInertiaStartingEventArgs e)
    {
        e.TranslationBehavior.DesiredDeceleration = 0.004;
        e.Handled = true;
    }

    private void BrowseViewport_ManipulationCompleted(object sender, ManipulationCompletedEventArgs e)
    {
        scrollTarget = Math.Clamp(scrollPosition, 0, MaximumScroll);
        if (scrollPosition != scrollTarget)
            StartScrollAnimation();
        e.Handled = true;
    }

    private void BrowseViewport_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetObject is not FrameworkElement row || !BrowseRows.IsAncestorOf(row))
            return;
        var top = OffsetOf(row);
        var headerHeight = StickyHeader.IsVisible ? StickyHeader.ActualHeight : 0;
        if (top < scrollPosition + headerHeight)
            JumpTo(top - headerHeight);
        else if (top + row.ActualHeight > scrollPosition + BrowseViewport.ActualHeight)
            JumpTo(top + row.ActualHeight - BrowseViewport.ActualHeight);
        e.Handled = true;
    }

    private void StartScrollAnimation()
    {
        if (scrollAnimationRunning)
            return;
        scrollAnimationRunning = true;
        lastRenderTime = -1;
        CompositionTarget.Rendering += AnimateScroll;
    }

    private void StopScrollAnimation()
    {
        if (!scrollAnimationRunning)
            return;
        scrollAnimationRunning = false;
        CompositionTarget.Rendering -= AnimateScroll;
    }

    private void AnimateScroll(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame)
            return;
        var now = frame.RenderingTime.TotalSeconds;
        var delta = lastRenderTime < 0 ? 1.0 / 60.0 : Math.Clamp(now - lastRenderTime, 0, 1.0 / 15.0);
        lastRenderTime = now;

        var restingTarget = Math.Clamp(scrollTarget, 0, MaximumScroll);
        if (Environment.TickCount64 >= wheelReleaseTime)
            scrollTarget = restingTarget;

        // A critically damped spring preserves velocity between wheel events.
        const double response = 19;
        var distance = scrollPosition - scrollTarget;
        var step = (scrollVelocity + response * distance) * delta;
        var decay = Math.Exp(-response * delta);
        scrollPosition = scrollTarget + (distance + step) * decay;
        scrollVelocity = (scrollVelocity - response * step) * decay;
        if (scrollTarget == restingTarget && Math.Abs(scrollPosition - scrollTarget) < 0.15 && Math.Abs(scrollVelocity) < 2)
        {
            JumpTo(scrollTarget);
            return;
        }
        UpdateScrollVisual();
    }

    private void UpdateScrollVisual()
    {
        var clamped = Math.Clamp(scrollPosition, 0, MaximumScroll);
        var pull = scrollPosition - clamped;
        var resistedPull = pull * ElasticRange / (Math.Abs(pull) + ElasticRange);
        // Move the rows without rearranging the list on every frame.
        BrowseOffset.Y = -(clamped + resistedPull);
        UpdateStickyHeader();
    }

    private void UpdateStickyHeader()
    {
        if (letterHeaders.Count == 0 || BrowseViewport.ActualHeight <= 0)
            return;

        var offset = -BrowseOffset.Y;
        var index = 0;
        while (index + 1 < letterHeaders.Count && OffsetOf(letterHeaders[index + 1].Header) <= offset)
            index++;
        var section = letterHeaders[index];
        if (activeStickyHeader != section.Header)
        {
            if (activeStickyHeader is not null)
                activeStickyHeader.Opacity = 1;
            activeStickyHeader = section.Header;
            // The sticky copy supplies the header while the rows can stretch past the top.
            activeStickyHeader.Opacity = 0;
        }
        StickyHeader.Visibility = Visibility.Visible;
        StickyTitle.Text = section.Letter.ToString();
        var lineBottom = section.Header.ActualHeight;
        var bounds = new Rect(0, lineBottom, BrowseViewport.ActualWidth, Math.Max(0, BrowseViewport.ActualHeight - lineBottom));
        if (BrowseClip.Clip is not RectangleGeometry clip || clip.Rect != bounds)
            BrowseClip.Clip = new RectangleGeometry(bounds);

        var nextY = index + 1 < letterHeaders.Count
            ? OffsetOf(letterHeaders[index + 1].Header) - offset
            : double.PositiveInfinity;
        IncomingTitle.Visibility = nextY < lineBottom ? Visibility.Visible : Visibility.Collapsed;
        if (IncomingTitle.Visibility == Visibility.Visible)
        {
            IncomingTitle.Text = letterHeaders[index + 1].Letter.ToString();
            IncomingOffset.Y = nextY;
        }
        StickyTitle.Opacity = lineBottom > 0 ? Math.Clamp(nextY / lineBottom, 0, 1) : 1;
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        descending = !descending;
        if (searchTimer.IsEnabled)
            ApplySearch();
        else
            RenderList();
    }

    private void Location_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LocationSearchResult result })
        {
            CancelSearch();
            SetPending(result.Selection);
        }
    }

    private void Location_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not Button { DataContext: LocationSearchResult result })
            return;
        CancelSearch();
        SetPending(result.Selection);
        if (result.Kind == LocationKind.Country)
        {
            country = result;
            city = null;
            ShowBrowsePage();
        }
        else if (result.Kind == LocationKind.City)
        {
            country = countries?.FirstOrDefault(item => item.Selection.CountryCode == result.Selection.CountryCode);
            city = result;
            ShowBrowsePage();
        }
        e.Handled = true;
    }

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    private void GoBack()
    {
        CancelSearch();
        if (searchResults is null)
        {
            if (city is not null)
                city = null;
            else
                country = null;
        }
        SetPending(city?.Selection ?? country?.Selection);
        ShowBrowsePage();
        QueryBox.Focus();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => Confirm();

    private void Confirm()
    {
        if (pending is { } selection)
            Confirmed?.Invoke(selection);
    }

    private void Picker_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Dismissed?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt && BackButton.IsVisible)
        {
            GoBack();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && QueryBox.IsKeyboardFocusWithin)
        {
            if (string.IsNullOrWhiteSpace(QueryBox.Text))
            {
                SetPending(null);
                Confirmed?.Invoke(null);
            }
            else if (pending is not null)
                Confirm();
            else
            {
                if (searchTimer.IsEnabled)
                    ApplySearch();
                if (searchResults is not null && firstResult is { } result)
                    SetPending(result.Selection);
            }
            e.Handled = true;
        }
    }
}
