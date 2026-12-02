using System.Net.Http;
using System.Text.Json;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using TakeAFlight.App.Models;
using TakeAFlight.App.Rendering;
using TakeAFlight.App.Services;

namespace TakeAFlight.App.ViewModels;

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => execute(parameter);
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private const int MaxLiveAirportPairs = 4;
    private const int MaxBroadSearchResults = 100;
    private readonly FlightCatalog catalog = new();
    private readonly LocationSearchService locationSearch = new(WorldAirportRepository.Instance);
    private readonly IReadOnlyList<GlobeRoute> ambientFlights;
    private readonly LocalStore store = new();
    private readonly AirLabsClient airLabs;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch stopwatch = new();
    private TimeSpan elapsedBeforePause;
    private readonly Stopwatch pauseStopwatch = new();
    private TimeSpan totalPauseTime;
    private int pauseCount;
    public TimeSpan ActiveFlightElapsed => elapsedBeforePause + stopwatch.Elapsed;
    public string PauseCounter
    {
        get
        {
            if (pauseCount == 0)
                return "";
            var seconds = (int)(IsPaused ? pauseStopwatch.Elapsed : totalPauseTime).TotalSeconds;
            return seconds < 60 ? $"{pauseCount}·{seconds}s" : $"{pauseCount}·{seconds / 60}min{seconds % 60:D2}s";
        }
    }
    private TimeSpan requestedDeparture;
    private bool completionTriggered;

    public MainViewModel()
    {
        airLabs = new AirLabsClient(new HttpClient { Timeout = TimeSpan.FromSeconds(12) });
        airports = catalog.Airports;
        ambientFlights = catalog.AmbientRoutes();
        requestedDeparture = RoundToHalfHour(DateTime.Now.TimeOfDay);
        var settings = store.LoadSettings();
        liveDataEnabled = settings.LiveDataEnabled;
        soundEnabled = settings.SoundEnabled;
        reducedMotion = settings.ReducedMotion;
        followLocalTime = settings.FollowLocalTime;
        protectedApiKey = settings.ProtectedApiKey;
        foreach (var record in store.LoadPassport().OrderByDescending(r => r.ArrivedAt))
        {
            if (record.DistanceKm <= 0)
                record.DistanceKm = DistanceFor(record.Flight);
            passportRecords.Add(record);
        }
        foreach (var route in store.LoadRecentRoutes().OrderByDescending(r => r.LastUsedAt))
        {
            BackfillFlightDisplay(route.Flight);
            recentRoutes.Add(route);
        }
        if (recentRoutes.Count < 10)
            SeedRecentRoutes();
        RefreshPassportStats();
        UpdateTheme();
        FlightOptions.CollectionChanged += (_, _) =>
        {
            if (FlightOptions.Count <= 1)
            {
                OnPropertyChanged(nameof(HasSearchFlights));
                RefreshSearchSummary();
            }
        };
        timer.Tick += (_, _) => Tick();
        timer.Start();
        SearchCommand = new RelayCommand(async _ => await SearchAsync(), _ => !IsBusy && OriginSelection is not null && DestinationSelection is not null);
        SelectFlightCommand = new RelayCommand(flight => SelectedFlight = (FlightOption)flight!, CanChooseFlight);
        StartFlightCommand = new RelayCommand(flight =>
        {
            SelectedFlight = (FlightOption)flight!;
            StartFocus();
        }, CanChooseFlight);
        CloseSidebarResultsCommand = new RelayCommand(_ => SidebarView = SidebarPage.Home);
        StartCommand = new RelayCommand(_ => StartFocus(), _ => Page == AppPage.Home && !IsBusy && SelectedFlight is not null);
        UseFlightDurationCommand = new RelayCommand(_ =>
        {
            if (SelectedFlight is not null)
                FocusMinutes = SelectedFlight.Route.DurationMinutes;
        }, _ => SelectedFlight is not null);
        PauseCommand = new RelayCommand(_ => TogglePause(), _ => Page == AppPage.Focus);
        EndCommand = new RelayCommand(_ => EndFocus());
        SetDurationCommand = new RelayCommand(p => FocusMinutes = int.Parse(p?.ToString() ?? "25"));
        SwapCommand = new RelayCommand(_ => SwapAirports());
        ChooseDestinationCommand = new RelayCommand(async p =>
        {
            if (p is Airport airport)
            {
                var world = WorldAirports.FindAirport(airport.Iata);
                if (world is not null)
                    DestinationSelection = LocationSelection.Airport(world);
                await SearchAsync();
            }
        });
        SaveSettingsCommand = new RelayCommand(_ => SaveSettings());
        TestConnectionCommand = new RelayCommand(async _ => await TestConnectionAsync(), _ => !IsTestingConnection);
        GoHomeCommand = new RelayCommand(_ => GoHome());
        OpenPassportCommand = new RelayCommand(_ => { ShowArrival = false; ShowSettings = false; SidebarView = SidebarPage.Home; Page = AppPage.Passport; });
        OpenSettingsCommand = new RelayCommand(_ => { ShowSettings = true; });
        CloseSettingsCommand = new RelayCommand(_ => { ShowSettings = false; });
        CloseArrivalCommand = new RelayCommand(_ => { ShowArrival = false; GoHome(); });
        ReuseRouteCommand = new RelayCommand(p =>
        {
            if (p is RecentRoute route)
                ReuseRoute(route);
        });
        ToggleTimeThemeCommand = new RelayCommand(_ =>
        {
            FollowLocalTime = !FollowLocalTime;
            UpdateTheme();
            SaveSettings();
        });
        ToggleFollowAircraftCommand = new RelayCommand(_ => FollowAircraft = !FollowAircraft, _ => Page == AppPage.Focus);
        ToggleSidebarCommand = new RelayCommand(_ => IsSidebarCollapsed = !IsSidebarCollapsed, _ => Page != AppPage.Focus);
        ToggleMapImmersiveCommand = new RelayCommand(_ => IsMapImmersive = !IsMapImmersive);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? VisualChanged;
    public event Action? ReuseRouteCompleted;

    public IReadOnlyList<Airport> Airports => airports;
    public IReadOnlyList<GlobeRoute> AmbientFlights => ambientFlights;
    public WorldAirportRepository WorldAirports => WorldAirportRepository.Instance;
    private readonly IReadOnlyList<Airport> airports;
    public ObservableCollection<FlightOption> FlightOptions { get; } = [];
    public bool HasSearchFlights => FlightOptions.Count > 0;
    public ObservableCollection<FocusSession> PassportRecords => passportRecords;
    private readonly ObservableCollection<FocusSession> passportRecords = [];
    public ObservableCollection<RecentRoute> RecentRoutes => recentRoutes;
    private readonly ObservableCollection<RecentRoute> recentRoutes = [];

    private AppPage page;
    public AppPage Page
    {
        get => page;
        set
        {
            if (value != AppPage.Focus)
                FollowAircraft = false;
            if (!Set(ref page, value))
                return;
            OnPropertyChanged(nameof(SidebarExpanded));
            CommandManager.InvalidateRequerySuggested();
            VisualChanged?.Invoke();
        }
    }

    private SidebarPage sidebarView;
    public SidebarPage SidebarView
    {
        get => sidebarView;
        set
        {
            if (Set(ref sidebarView, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private bool routePreviewActive;
    public bool RoutePreviewActive
    {
        get => routePreviewActive;
        private set => Set(ref routePreviewActive, value);
    }

    private bool isSidebarCollapsed;
    public bool IsSidebarCollapsed
    {
        get => isSidebarCollapsed;
        set
        {
            if (Set(ref isSidebarCollapsed, value))
                OnPropertyChanged(nameof(SidebarExpanded));
        }
    }

    private bool isMapImmersive;
    public bool IsMapImmersive
    {
        get => isMapImmersive;
        set
        {
            if (Set(ref isMapImmersive, value))
                OnPropertyChanged(nameof(SidebarExpanded));
        }
    }

    public bool SidebarExpanded => Page != AppPage.Focus && !IsSidebarCollapsed && !IsMapImmersive;

    private LocationSelection? originSelection;
    public LocationSelection? OriginSelection
    {
        get => originSelection;
        set
        {
            if (Equals(originSelection, value))
                return;
            RoutePreviewActive = false;
            ClearRouteResults();
            Set(ref originSelection, value);
            ApplySelection(value, true);
        }
    }

    private LocationSelection? destinationSelection;
    public LocationSelection? DestinationSelection
    {
        get => destinationSelection;
        set
        {
            if (Equals(destinationSelection, value))
                return;
            RoutePreviewActive = false;
            ClearRouteResults();
            Set(ref destinationSelection, value);
            ApplySelection(value, false);
        }
    }

    public Airport? OriginAirport => originAirport;
    public Airport? DestinationAirport => destinationAirport;
    private Airport? originAirport;
    private Airport? destinationAirport;

    private void ApplySelection(LocationSelection? selection, bool origin)
    {
        var world = selection is null ? null : WorldAirports.GetAirport(selection.AirportId);
        if (selection is not null && selection.Kind != LocationKind.Airport)
        {
            world ??= WorldAirports.RouteAirportsFor(selection).FirstOrDefault()
                ?? WorldAirports.SelectableAirportsFor(selection).FirstOrDefault();
        }
        var airport = world is null ? null : ToAirport(world);
        if (origin)
            originAirport = airport;
        else
            destinationAirport = airport;
        OnPropertyChanged(nameof(OriginAirport));
        OnPropertyChanged(nameof(DestinationAirport));
        OnPropertyChanged(nameof(OriginCode));
        OnPropertyChanged(nameof(DestinationCode));
        OnPropertyChanged(nameof(OriginCity));
        OnPropertyChanged(nameof(DestinationCity));
        RefreshSearchSummary();
    }

    private Airport ToAirport(WorldAirport world) => catalog.FindAirport(world.DisplayCode) ?? new Airport
        {
            Iata = world.DisplayCode,
            Icao = world.IcaoCode,
            City = world.Municipality,
            CityEnglish = string.IsNullOrWhiteSpace(world.Municipality) ? world.Name : world.Municipality,
            Country = string.IsNullOrWhiteSpace(world.CountryName) ? world.CountryCode : world.CountryName,
            CountryCode = world.CountryCode,
            Latitude = world.Latitude,
            Longitude = world.Longitude,
            UtcOffset = catalog.FindAirport(world.DisplayCode)?.UtcOffset ?? 0
        };

    public string OriginCode => SelectedFlight?.Route.Origin ?? (OriginSelection is null ? "—" : OriginSelection.Kind == LocationKind.Airport ? OriginAirport?.Iata ?? OriginSelection.CountryCode : OriginSelection.CountryCode);
    public string DestinationCode => SelectedFlight?.Route.Destination ?? (DestinationSelection is null ? "—" : DestinationSelection.Kind == LocationKind.Airport ? DestinationAirport?.Iata ?? DestinationSelection.CountryCode : DestinationSelection.CountryCode);
    public string OriginCity => SelectedFlight?.OriginCity is { Length: > 0 } city ? city : OriginSelection?.Label ?? "Choose origin";
    public string DestinationCity => SelectedFlight?.DestinationCity is { Length: > 0 } city ? city : DestinationSelection?.Label ?? "Choose destination";
    private FlightOption? SearchSummaryFlight => SelectedFlight ?? FlightOptions.FirstOrDefault();
    public string SearchOriginCode => SearchSummaryFlight?.Route.Origin ?? (OriginSelection?.IsBroad == true ? "—" : OriginCode);
    public string SearchDestinationCode => SearchSummaryFlight?.Route.Destination ?? (DestinationSelection?.IsBroad == true ? "—" : DestinationCode);
    public string SearchOriginName => SearchSummaryFlight?.OriginCity is { Length: > 0 } city
        ? city : OriginSelection?.Kind == LocationKind.Airport ? OriginAirport?.CityEnglish ?? OriginCity : OriginCity;
    public string SearchDestinationName => SearchSummaryFlight?.DestinationCity is { Length: > 0 } city
        ? city : DestinationSelection?.Kind == LocationKind.Airport ? DestinationAirport?.CityEnglish ?? DestinationCity : DestinationCity;
    public string SearchDistanceLabel => SearchSummaryFlight is { } flight ? RouteDistance.Format(flight.DistanceKm)
        : OriginSelection?.Kind == LocationKind.Airport && DestinationSelection?.Kind == LocationKind.Airport &&
          OriginAirport is { } origin && DestinationAirport is { } destination ? RouteDistance.Format(RouteDistance.Between(origin, destination)) : "—";

    private void RefreshSearchSummary()
    {
        OnPropertyChanged(nameof(SearchOriginCode));
        OnPropertyChanged(nameof(SearchDestinationCode));
        OnPropertyChanged(nameof(SearchOriginName));
        OnPropertyChanged(nameof(SearchDestinationName));
        OnPropertyChanged(nameof(SearchDistanceLabel));
    }

    private TimeSpan DepartureTime
    {
        get => requestedDeparture;
        set
        {
            requestedDeparture = value;
            OnPropertyChanged(nameof(DepartureTimeText));
        }
    }

    public string DepartureTimeText
    {
        get => requestedDeparture.ToString(@"hh\:mm");
        set
        {
            if (TimeSpan.TryParse(value, out var parsed))
                requestedDeparture = parsed;
            OnPropertyChanged(nameof(DepartureTimeText));
        }
    }

    private int focusMinutes = 60;
    public int FocusMinutes
    {
        get => focusMinutes;
        set
        {
            var normalized = Math.Clamp(value, 60, 720);
            if (!Set(ref focusMinutes, normalized))
                return;
            OnPropertyChanged(nameof(FocusMinutesLabel));
            OnPropertyChanged(nameof(TravelTimeLabel));
            OnPropertyChanged(nameof(FocusHours));
            OnPropertyChanged(nameof(FocusMinutePart));
        }
    }
    public string FocusMinutesLabel => $"{focusMinutes} min";
    public string TravelTimeLabel => focusMinutes % 60 == 0
        ? $"{focusMinutes / 60}HR"
        : $"{focusMinutes / 60}HR {focusMinutes % 60:D2}MIN";
    public int FocusHours
    {
        get => focusMinutes / 60;
        set
        {
            var normalized = Math.Clamp(value, 1, 12);
            FocusMinutes = normalized * 60 + focusMinutes % 60;
        }
    }
    public int FocusMinutePart
    {
        get => focusMinutes % 60;
        set
        {
            var normalized = Math.Clamp((int)Math.Round(value / 5.0) * 5, 0, 55);
            FocusMinutes = focusMinutes - focusMinutes % 60 + normalized;
        }
    }
    public IReadOnlyList<int> HourOptions { get; } = Enumerable.Range(1, 12).ToArray();
    public IReadOnlyList<int> MinuteOptions { get; } = Enumerable.Range(0, 12).Select(value => value * 5).ToArray();

    private bool isBusy;
    public bool IsBusy
    {
        get => isBusy;
        set
        {
            if (Set(ref isBusy, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private string searchMessage = "";
    public string SearchMessage
    {
        get => searchMessage;
        set { if (Set(ref searchMessage, value)) OnPropertyChanged(nameof(HasSearchMessage)); }
    }
    public bool HasSearchMessage => !string.IsNullOrWhiteSpace(SearchMessage);

    private bool hasSearchError;
    public bool HasSearchError
    {
        get => hasSearchError;
        set => Set(ref hasSearchError, value);
    }

    private FlightOption? selectedFlight;
    private Airport? selectedOriginAirport;
    private Airport? selectedDestinationAirport;
    public FlightOption? SelectedFlight
    {
        get => selectedFlight;
        set
        {
            if (!Set(ref selectedFlight, value))
                return;
            selectedOriginAirport = value is null ? null : FindFlightAirport(value.Route.Origin);
            selectedDestinationAirport = value is null ? null : FindFlightAirport(value.Route.Destination);
            OnPropertyChanged(nameof(OriginCode));
            OnPropertyChanged(nameof(DestinationCode));
            OnPropertyChanged(nameof(OriginCity));
            OnPropertyChanged(nameof(DestinationCity));
            RefreshSearchSummary();
            OnPropertyChanged(nameof(FlightRouteLabel));
            OnPropertyChanged(nameof(FlightNumberLabel));
            OnPropertyChanged(nameof(AirlineLabel));
            OnPropertyChanged(nameof(AircraftLabel));
            OnPropertyChanged(nameof(FlightDurationLabel));
            OnPropertyChanged(nameof(FlightDepartureLabel));
            OnPropertyChanged(nameof(FlightArrivalLabel));
            OnPropertyChanged(nameof(SelectedDistanceLabel));
            CommandManager.InvalidateRequerySuggested();
            UpdateTheme();
            VisualChanged?.Invoke();
        }
    }

    private Airport? FindFlightAirport(string code)
        => WorldAirports.FindAirport(code) is { } world ? ToAirport(world) : catalog.FindAirport(code);

    private bool isPaused;
    public bool IsPaused
    {
        get => isPaused;
        set { if (Set(ref isPaused, value)) OnPropertyChanged(nameof(PauseLabel)); }
    }
    public string PauseLabel => IsPaused ? "Resume" : "Pause";

    private double progress;
    public double Progress
    {
        get => progress;
        set { if (Set(ref progress, Math.Clamp(value, 0, 1))) OnPropertyChanged(nameof(ProgressPercent)); }
    }
    public string ProgressPercent => $"{Progress:P0}";

    private string remainingLabel = "25:00";
    public string RemainingLabel
    {
        get => remainingLabel;
        set => Set(ref remainingLabel, value);
    }

    private string elapsedLabel = "00:00";
    public string ElapsedLabel
    {
        get => elapsedLabel;
        set => Set(ref elapsedLabel, value);
    }

    private string clockTimeText = DateTime.Now.ToString("HH:mm:ss");
    public string ClockTimeText
    {
        get => clockTimeText;
        set => Set(ref clockTimeText, value);
    }

    private string clockPeriodText = "";
    public string ClockPeriodText
    {
        get => clockPeriodText;
        set => Set(ref clockPeriodText, value);
    }

    private string dateText = DateTime.Now.ToString("ddd, d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
    public string DateText
    {
        get => dateText;
        set => Set(ref dateText, value);
    }

    private bool showArrival;
    public bool ShowArrival
    {
        get => showArrival;
        set => Set(ref showArrival, value);
    }

    private bool showSettings;
    public bool ShowSettings
    {
        get => showSettings;
        set => Set(ref showSettings, value);
    }

    private bool liveDataEnabled;
    public bool LiveDataEnabled
    {
        get => liveDataEnabled;
        set
        {
            if (Set(ref liveDataEnabled, value))
                OnPropertyChanged(nameof(DataModeLabel));
        }
    }

    private bool soundEnabled = true;
    public bool SoundEnabled
    {
        get => soundEnabled;
        set => Set(ref soundEnabled, value);
    }

    private bool reducedMotion;
    public bool ReducedMotion
    {
        get => reducedMotion;
        set
        {
            if (Set(ref reducedMotion, value))
                VisualChanged?.Invoke();
        }
    }

    private bool followAircraft;
    public bool FollowAircraft
    {
        get => followAircraft;
        set
        {
            if (Set(ref followAircraft, value))
                OnPropertyChanged(nameof(FollowModeLabel));
        }
    }
    public string FollowModeLabel => FollowAircraft ? "Full route" : "Follow aircraft";

    private bool followLocalTime;
    public bool FollowLocalTime
    {
        get => followLocalTime;
        set
        {
            if (Set(ref followLocalTime, value))
            {
                OnPropertyChanged(nameof(TimeThemeLabel));
                lastThemeUpdate = DateTime.MinValue;
                UpdateTheme();
            }
        }
    }
    public string TimeThemeLabel => FollowLocalTime ? "Local time" : "Daylight";

    private ThemeSnapshot palette = TimeTheme.Create(DateTime.Now, 31.1443, 121.808, 8, false);
    private DateTime lastThemeUpdate = DateTime.MinValue;
    public ThemeSnapshot Palette => palette;
    public string ThemePhaseLabel => palette.Phase;
    public bool IsDarkTheme => palette.IsDark;
    public string FlightLocalTimeLabel { get; private set; } = "--:--";
    public string SelectedDistanceLabel => SelectedFlight is null ? "—" : RouteDistance.Format(SelectedFlight.DistanceKm);
    public string CurrentDistanceLabel => CurrentSession is null ? SelectedDistanceLabel : RouteDistance.Format(CurrentSession.DistanceKm);

    private string protectedApiKey = "";
    public string ProtectedApiKey
    {
        get => protectedApiKey;
        set => Set(ref protectedApiKey, value);
    }

    private string apiKeyInput = "";
    public string ApiKeyInput
    {
        get => apiKeyInput;
        set => Set(ref apiKeyInput, value);
    }

    private bool isTestingConnection;
    public bool IsTestingConnection
    {
        get => isTestingConnection;
        set => Set(ref isTestingConnection, value);
    }

    private string settingsMessage = "";
    public string SettingsMessage
    {
        get => settingsMessage;
        set => Set(ref settingsMessage, value);
    }

    private string dataSourceLabel = "Offline demo routes · No connection needed";
    public string DataSourceLabel
    {
        get => dataSourceLabel;
        set => Set(ref dataSourceLabel, value);
    }
    public string DataModeLabel => LiveDataEnabled ? "LIVE DATA" : "OFFLINE DEMO";

    private FocusSession? currentSession;
    public FocusSession? CurrentSession
    {
        get => currentSession;
        set
        {
            if (Set(ref currentSession, value))
            {
                OnPropertyChanged(nameof(CurrentSeat));
                OnPropertyChanged(nameof(CurrentGate));
                OnPropertyChanged(nameof(CurrentBoardingPass));
                OnPropertyChanged(nameof(CurrentDistanceLabel));
            }
        }
    }
    public string CurrentSeat => CurrentSession?.Seat ?? "—";
    public string CurrentGate => CurrentSession?.Gate ?? "—";
    public string CurrentBoardingPass => CurrentSession?.BoardingPass ?? "—";

    private int passportCount;
    public int PassportCount
    {
        get => passportCount;
        set => Set(ref passportCount, value);
    }

    private int totalFocusMinutes;
    public int TotalFocusMinutes
    {
        get => totalFocusMinutes;
        set
        {
            if (Set(ref totalFocusMinutes, value))
            {
                OnPropertyChanged(nameof(TotalFocusLabel));
                OnPropertyChanged(nameof(TotalHoursLabel));
            }
        }
    }
    public string TotalFocusLabel => $"{TotalFocusMinutes} min";
    public string TotalHoursLabel => $"{(TotalFocusMinutes / 60.0):0.0} hours";
    public string TotalDistanceLabel => RouteDistance.Format(passportRecords.Sum(r => r.DistanceKm));

    private int destinationCount;
    public int DestinationCount
    {
        get => destinationCount;
        set => Set(ref destinationCount, value);
    }

    public string FlightRouteLabel => SelectedFlight is null ? $"{OriginCode} → {DestinationCode}" : $"{SelectedFlight.Route.Origin} → {SelectedFlight.Route.Destination}";
    public string FlightNumberLabel => SelectedFlight?.FlightNumber ?? "—";
    public string AirlineLabel => SelectedFlight?.AirlineName ?? "—";
    public string AircraftLabel => SelectedFlight?.AircraftDisplayName is { Length: > 0 } name ? name : "—";
    public string FlightDurationLabel => SelectedFlight?.DurationLabel ?? "—";
    public string FlightDepartureLabel => SelectedFlight?.DepartureLabel ?? "--:--";
    public string FlightArrivalLabel => SelectedFlight?.ArrivalLabel ?? "--:--";

    public ICommand SearchCommand { get; }
    public ICommand SelectFlightCommand { get; }
    public ICommand StartFlightCommand { get; }
    public ICommand CloseSidebarResultsCommand { get; }
    public ICommand StartCommand { get; }
    public ICommand UseFlightDurationCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand EndCommand { get; }
    public ICommand SetDurationCommand { get; }
    public ICommand SwapCommand { get; }
    public ICommand ChooseDestinationCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand TestConnectionCommand { get; }
    public ICommand GoHomeCommand { get; }
    public ICommand OpenPassportCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand CloseSettingsCommand { get; }
    public ICommand CloseArrivalCommand { get; }
    public ICommand ReuseRouteCommand { get; }
    public ICommand ToggleTimeThemeCommand { get; }
    public ICommand ToggleFollowAircraftCommand { get; }
    public ICommand ToggleSidebarCommand { get; }
    public ICommand ToggleMapImmersiveCommand { get; }

    private async Task SearchAsync()
    {
        if (IsBusy || OriginSelection is not { } origin || DestinationSelection is not { } destination)
            return;

        ClearRouteResults();
        RoutePreviewActive = false;
        SidebarView = SidebarPage.Results;
        if (origin.Kind == LocationKind.Airport && destination.Kind == LocationKind.Airport && origin.AirportId == destination.AirportId)
        {
            HasSearchError = true;
            SearchMessage = "Origin and destination must be different. Try another airport.";
            DataSourceLabel = "No flights available";
            return;
        }

        IsBusy = true;
        try
        {
            var pairs = GetSearchPairs(origin, destination);
            RoutePreviewActive = true;
            var requestedTime = TimeOnly.FromTimeSpan(DepartureTime);
            var date = DateTime.Today;
            var liveKey = LiveDataEnabled ? LocalStore.Unprotect(ProtectedApiKey) : null;
            var results = await Task.WhenAll(pairs.Select((pair, index) => FindFlightsForPairAsync(
                pair, requestedTime, date, index < MaxLiveAirportPairs ? liveKey : null)));
            if (!Equals(OriginSelection, origin) || !Equals(DestinationSelection, destination))
                return;

            var rankedFlights = results.SelectMany(result => result.Flights.Select(flight => (Flight: flight, result.IsEstimate)))
                .OrderBy(result => result.IsEstimate)
                .ThenBy(result => FlightCatalog.CircularMinuteDistance(result.Flight.Departure.TotalMinutes, requestedTime.ToTimeSpan().TotalMinutes))
                .ThenBy(result => result.Flight.Departure)
                .Select(result => result.Flight);
            var flights = (origin.IsBroad || destination.IsBroad ? rankedFlights.Take(MaxBroadSearchResults) : rankedFlights).ToArray();
            if (flights.Length == 0)
            {
                HasSearchError = true;
                SearchMessage = origin.IsBroad || destination.IsBroad
                    ? "The bundled route database has no direct route for these locations. Try selecting individual airports to look up live flights."
                    : "No direct flight was found in the available sources for these airports.";
                DataSourceLabel = "No flights available";
                return;
            }

            foreach (var flight in flights)
                FlightOptions.Add(flight);
            RememberRoute(flights[0]);
            DataSourceLabel = flights.All(flight => flight.Source == flights[0].Source)
                ? flights[0].Source
                : "Mixed sources · see individual flight for source";
            if (LiveDataEnabled && string.IsNullOrWhiteSpace(liveKey))
            {
                HasSearchError = true;
                SearchMessage = "No AirLabs key is configured. Showing offline results.";
            }
            else if (results.Any(result => result.LiveFailed))
            {
                HasSearchError = true;
                SearchMessage = "Some live flight times are unavailable. Offline results are shown where available.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private IReadOnlyList<RouteChoice> GetSearchPairs(LocationSelection origin, LocationSelection destination)
    {
        if (origin.IsBroad || destination.IsBroad)
            return HistoricalFlightCatalog.ResolveRoutes(WorldAirports, origin, destination)
                .OrderBy(pair => pair.DistanceKm)
                .ThenBy(pair => pair.Label)
                .Concat(locationSearch.ResolveRoutes(origin, destination))
                .DistinctBy(pair => (pair.Origin.Id, pair.Destination.Id))
                .Take(100)
                .ToArray();
        return WorldAirports.GetAirport(origin.AirportId) is { } originAirport &&
               WorldAirports.GetAirport(destination.AirportId) is { } destinationAirport
            ? [new RouteChoice(originAirport, destinationAirport)]
            : [];
    }

    private async Task<(IReadOnlyList<FlightOption> Flights, bool LiveFailed, bool IsEstimate)> FindFlightsForPairAsync(
        RouteChoice pair, TimeOnly requestedTime, DateTime date, string? liveKey)
    {
        var liveFailed = false;
        if (!string.IsNullOrWhiteSpace(liveKey) && pair.Origin.IataCode.Length == 3 && pair.Destination.IataCode.Length == 3)
        {
            try
            {
                var live = await airLabs.SearchSchedulesAsync(ToAirport(pair.Origin), ToAirport(pair.Destination), liveKey, requestedTime);
                if (live.Count > 0)
                    return (live, false, false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
            {
                liveFailed = true;
            }
        }

        var flights = catalog.FindFlights(pair, requestedTime, date);
        if (flights.Count > 0 || !WorldAirports.HasRoute(pair.Origin.Id, pair.Destination.Id))
            return (flights, liveFailed, false);
        return (catalog.FindWorldFlights(pair.Origin, pair.Destination, requestedTime, date), liveFailed, true);
    }

    private void StartFocus()
    {
        if (SelectedFlight is not { } flight)
            return;
        stopwatch.Reset();
        elapsedBeforePause = TimeSpan.Zero;
        completionTriggered = false;
        pauseStopwatch.Reset();
        totalPauseTime = TimeSpan.Zero;
        pauseCount = 0;
        IsPaused = false;
        FollowAircraft = false;
        OnPropertyChanged(nameof(PauseCounter));
        Progress = 0;
        var session = CreateSession(flight);
        CurrentSession = session;
        RemainingLabel = FormatRemaining(TimeSpan.FromMinutes(session.FocusMinutes));
        ElapsedLabel = "00:00";
        Page = AppPage.Focus;
        lastThemeUpdate = DateTime.MinValue;
        UpdateTheme();
        stopwatch.Start();
        SearchMessage = "";
    }

    private bool CanChooseFlight(object? candidate)
        => Page == AppPage.Home && !IsBusy && candidate is FlightOption flight && FlightOptions.Contains(flight);

    private FocusSession CreateSession(FlightOption flight)
    {
        var startedAt = DateTime.Now;
        var duration = Math.Max(1, flight.Route.DurationMinutes);
        var stable = flight.FlightNumber.GetHashCode(StringComparison.Ordinal);
        return new FocusSession
        {
            Id = Guid.NewGuid().ToString("N"),
            Flight = flight,
            FocusMinutes = duration,
            StartedAt = startedAt,
            ArrivedAt = startedAt.AddMinutes(duration),
            Seat = $"{(char)('A' + Math.Abs(stable % 6))}{Math.Abs(stable % 38) + 1}",
            Gate = $"{((stable & 1) == 0 ? "A" : "B")}{Math.Abs(stable % 28) + 1}",
            BoardingPass = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{flight.FlightNumber}-{startedAt:O}")))[..6],
            DistanceKm = flight.DistanceKm > 0 ? flight.DistanceKm : DistanceFor(flight)
        };
    }

    private void TogglePause()
    {
        if (Page != AppPage.Focus || ShowArrival)
            return;
        if (IsPaused)
        {
            pauseStopwatch.Stop();
            totalPauseTime += pauseStopwatch.Elapsed;
            stopwatch.Start();
            IsPaused = false;
        }
        else
        {
            stopwatch.Stop();
            elapsedBeforePause += stopwatch.Elapsed;
            stopwatch.Reset();
            pauseCount++;
            pauseStopwatch.Restart();
            IsPaused = true;
        }
        OnPropertyChanged(nameof(PauseCounter));
    }

    private void EndFocus()
    {
        stopwatch.Stop();
        stopwatch.Reset();
        elapsedBeforePause = TimeSpan.Zero;
        IsPaused = false;
        ShowArrival = false;
        SidebarView = SidebarPage.Home;
        Page = AppPage.Home;
        Progress = 0;
        SelectedFlight = null;
        CurrentSession = null;
    }

    public void CompleteNow()
    {
        if (Page != AppPage.Focus || SelectedFlight is not { } flight || completionTriggered)
            return;
        completionTriggered = true;
        stopwatch.Stop();
        var session = CurrentSession ?? CreateSession(flight);
        CurrentSession = session;
        Progress = 1;
        RemainingLabel = "00:00";
        ElapsedLabel = FormatRemaining(TimeSpan.FromMinutes(session.FocusMinutes));
        session.ArrivedAt = DateTime.Now;
        passportRecords.Insert(0, session);
        store.SavePassport(passportRecords);
        RefreshPassportStats();
        ShowArrival = true;
        if (SoundEnabled)
            System.Media.SystemSounds.Asterisk.Play();
    }

    public void GoHome()
    {
        stopwatch.Stop();
        stopwatch.Reset();
        elapsedBeforePause = TimeSpan.Zero;
        IsPaused = false;
        ShowArrival = false;
        ShowSettings = false;
        SidebarView = SidebarPage.Home;
        Page = AppPage.Home;
    }

    private void Tick()
    {
        var now = DateTime.Now;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var use12Hour = culture.DateTimeFormat.ShortTimePattern.Contains('h');
        ClockTimeText = now.ToString(use12Hour ? "%h:mm:ss" : "%H:mm:ss", culture);
        ClockPeriodText = use12Hour ? now.ToString(" tt", culture) : "";
        DateText = now.ToString("ddd, d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        if (Page != AppPage.Focus || completionTriggered || CurrentSession is not { } session)
        {
            UpdateTheme();
            return;
        }

        if (IsPaused)
            OnPropertyChanged(nameof(PauseCounter));
        var elapsed = ActiveFlightElapsed;
        var total = TimeSpan.FromMinutes(session.FocusMinutes);
        Progress = elapsed.TotalSeconds / total.TotalSeconds;
        RemainingLabel = FormatRemaining(total - elapsed);
        ElapsedLabel = FormatRemaining(elapsed);
        UpdateTheme();
        if (elapsed >= total)
            CompleteNow();
    }

    private void RefreshPassportStats()
    {
        PassportCount = passportRecords.Count;
        TotalFocusMinutes = passportRecords.Sum(r => r.FocusMinutes);
        DestinationCount = passportRecords.Select(r => r.Flight.Route.Destination).Distinct().Count();
        OnPropertyChanged(nameof(TotalDistanceLabel));
    }

    private void SaveSettings()
    {
        var settings = new AppSettings
        {
            LiveDataEnabled = LiveDataEnabled,
            SoundEnabled = SoundEnabled,
            ReducedMotion = ReducedMotion,
            FollowLocalTime = FollowLocalTime,
            ProtectedApiKey = string.IsNullOrWhiteSpace(ApiKeyInput) ? ProtectedApiKey : LocalStore.Protect(ApiKeyInput.Trim())
        };
        ProtectedApiKey = settings.ProtectedApiKey;
        ApiKeyInput = "";
        store.SaveSettings(settings);
        SettingsMessage = "Settings saved. The key is stored only for the current Windows user.";
        VisualChanged?.Invoke();
    }

    private async Task TestConnectionAsync()
    {
        if (string.IsNullOrWhiteSpace(ApiKeyInput))
        {
            SettingsMessage = "Paste your AirLabs API key first.";
            return;
        }
        IsTestingConnection = true;
        SettingsMessage = "Connecting to AirLabs…";
        try
        {
            var origin = OriginAirport ?? catalog.Airports[0];
            var destination = DestinationAirport ?? catalog.Airports[1];
            var flights = await airLabs.SearchSchedulesAsync(origin, destination, ApiKeyInput.Trim(),
                TimeOnly.FromTimeSpan(DepartureTime));
            SettingsMessage = flights.Count > 0 ? $"Connected. Found {flights.Count} flights." : "Connected, but this route returned no flight times.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
        {
            SettingsMessage = "Connection failed. Check the key, network and free-plan limits. Offline mode still works.";
        }
        finally
        {
            IsTestingConnection = false;
        }
    }

    private void SwapAirports()
    {
        (OriginSelection, DestinationSelection) = (DestinationSelection, OriginSelection);
        ClearRouteResults();
    }

    private void ClearRouteResults()
    {
        FlightOptions.Clear();
        SelectedFlight = null;
        SearchMessage = "";
        HasSearchError = false;
    }

    private void RememberRoute(FlightOption flight)
    {
        var distance = flight.DistanceKm > 0 ? flight.DistanceKm : DistanceFor(flight);
        var existing = recentRoutes.FirstOrDefault(r => r.Flight.Route.Origin == flight.Route.Origin && r.Flight.Route.Destination == flight.Route.Destination);
        if (existing is not null)
            recentRoutes.Remove(existing);
        recentRoutes.Insert(0, new RecentRoute { Flight = flight, DistanceKm = distance, LastUsedAt = DateTime.Now });
        while (recentRoutes.Count > 10)
            recentRoutes.RemoveAt(recentRoutes.Count - 1);
        store.SaveRecentRoutes(recentRoutes);
    }

    private void BackfillFlightDisplay(FlightOption flight)
    {
        var origin = catalog.FindAirport(flight.Route.Origin);
        var destination = catalog.FindAirport(flight.Route.Destination);
        flight.OriginCity = origin?.CityEnglish ?? WorldAirports.FindAirport(flight.Route.Origin)?.Municipality ?? flight.Route.Origin;
        flight.DestinationCity = destination?.CityEnglish ?? WorldAirports.FindAirport(flight.Route.Destination)?.Municipality ?? flight.Route.Destination;
        flight.UtcOffsetDifference = (destination?.UtcOffset ?? 0) - (origin?.UtcOffset ?? 0);
    }

    private void SeedRecentRoutes()
    {
        string[][] routes =
        [
            ["PVG", "HND"], ["PVG", "ICN"], ["SHA", "HND"], ["HKG", "BKK"], ["SIN", "KUL"],
            ["PVG", "NRT"], ["PEK", "HND"], ["TPE", "HND"], ["HKG", "SIN"], ["BKK", "KUL"]
        ];
        foreach (var pair in routes)
        {
            if (recentRoutes.Count >= 10)
                break;
            if (recentRoutes.Any(recent => recent.Flight.Route.Origin == pair[0] && recent.Flight.Route.Destination == pair[1]))
                continue;
            var flight = catalog.FindFlights(pair[0], pair[1], TimeOnly.FromTimeSpan(requestedDeparture), DateTime.Today).FirstOrDefault();
            if (flight is not null)
                RememberRoute(flight);
        }
    }

    private void ReuseRoute(RecentRoute recent)
    {
        var origin = WorldAirports.FindAirport(recent.Flight.Route.Origin);
        var destination = WorldAirports.FindAirport(recent.Flight.Route.Destination);
        if (origin is not null)
            OriginSelection = LocationSelection.Airport(origin);
        if (destination is not null)
            DestinationSelection = LocationSelection.Airport(destination);
        FlightOptions.Clear();
        FlightOptions.Add(recent.Flight);
        SelectedFlight = recent.Flight;
        SidebarView = SidebarPage.Results;
        Page = AppPage.Home;
        ShowArrival = false;
        SearchMessage = "Route restored from your recent journeys";
        HasSearchError = false;
        var updated = new RecentRoute { Flight = recent.Flight, DistanceKm = recent.DistanceKm, LastUsedAt = DateTime.Now };
        recentRoutes.Remove(recent);
        recentRoutes.Insert(0, updated);
        store.SaveRecentRoutes(recentRoutes);
        ReuseRouteCompleted?.Invoke();
    }

    private double DistanceFor(FlightOption flight)
    {
        var origin = catalog.FindAirport(flight.Route.Origin);
        var destination = catalog.FindAirport(flight.Route.Destination);
        return origin is not null && destination is not null ? RouteDistance.Between(origin, destination) : flight.DistanceKm;
    }

    private double AirportUtcOffset(Airport airport, DateTime localTime) =>
        (WorldAirportRepository.FindTimeZone(airport) ?? GeographicTimeZones.FindZone(airport.Latitude, airport.Longitude))?.GetUtcOffset(DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified)).TotalHours
        ?? catalog.FindAirport(airport.Iata)?.UtcOffset ?? Math.Round(airport.Longitude / 15);

    public (DateTime Local, TimeSpan OffsetChange)? SimulatedFlightClock =>
        SimulatedFlightTime() is { } flight ? (flight.Local, TimeSpan.FromHours(flight.OffsetChange)) : null;
    public SolarPosition FlightSun { get; private set; }

    private (DateTime Local, double Latitude, double Longitude, double Offset, double OffsetChange)? SimulatedFlightTime()
    {
        if (SelectedFlight is not { } flight || selectedOriginAirport is not { } origin || selectedDestinationAirport is not { } destination)
            return null;
        var start = Vec3.FromLatLon(origin.Latitude, origin.Longitude);
        var end = Vec3.FromLatLon(destination.Latitude, destination.Longitude);
        var (latitude, longitude) = GlobeGeometry.ToLatLon(Vec3.Slerp(start, end, Progress));
        var date = flight.DepartureLocal == default ? DateTime.Today + flight.Departure : flight.DepartureLocal;
        var originOffset = AirportUtcOffset(origin, date);
        var departureUtc = DateTime.SpecifyKind(date.AddHours(-originOffset), DateTimeKind.Utc);
        var nowUtc = departureUtc.AddMinutes(flight.Route.DurationMinutes * Progress);
        var zone = Progress <= 0 ? WorldAirportRepository.FindTimeZone(origin)
            : Progress >= 1 ? WorldAirportRepository.FindTimeZone(destination)
            : GeographicTimeZones.FindZone(latitude, longitude);
        var offset = zone?.GetUtcOffset(nowUtc).TotalHours ?? (Progress >= 1
            ? originOffset + flight.UtcOffsetDifference
            : Progress <= 0 ? originOffset : Math.Round(longitude / 15));
        return (nowUtc.AddHours(offset), latitude, longitude, offset, offset - originOffset);
    }

    private void UpdateTheme()
    {
        var inFlight = Page == AppPage.Focus ? SimulatedFlightTime() : null;
        var airport = DestinationAirport ?? OriginAirport;
        var latitude = inFlight?.Latitude ?? airport?.Latitude ?? 31.1443;
        var longitude = inFlight?.Longitude ?? airport?.Longitude ?? 121.808;
        var utcOffset = inFlight?.Offset ?? (airport is null ? 8 : AirportUtcOffset(airport, DateTime.UtcNow));
        var localTime = inFlight?.Local ?? DateTime.UtcNow.AddHours(utcOffset);
        var localLabel = localTime.ToString("HH:mm");
        if (FlightLocalTimeLabel != localLabel)
        {
            FlightLocalTimeLabel = localLabel;
            OnPropertyChanged(nameof(FlightLocalTimeLabel));
        }

        var now = DateTime.UtcNow;
        if ((now - lastThemeUpdate).TotalMilliseconds < 800)
            return;
        lastThemeUpdate = now;
        if (FollowLocalTime)
        {
            var sun = TimeTheme.GetSolarPosition(localTime, latitude, longitude, utcOffset);
            if (FlightSun != sun)
            {
                FlightSun = sun;
                OnPropertyChanged(nameof(FlightSun));
            }
        }
        var updated = TimeTheme.Create(localTime, latitude, longitude, utcOffset, FollowLocalTime);
        if (palette == updated)
            return;
        palette = updated;
        OnPropertyChanged(nameof(Palette));
        OnPropertyChanged(nameof(ThemePhaseLabel));
        OnPropertyChanged(nameof(IsDarkTheme));
    }

    private static TimeSpan RoundToHalfHour(TimeSpan value)
    {
        var minutes = (int)Math.Ceiling(value.TotalMinutes / 30) * 30;
        return TimeSpan.FromMinutes(minutes % 1440);
    }

    private static string FormatRemaining(TimeSpan value)
    {
        value = value < TimeSpan.Zero ? TimeSpan.Zero : value;
        var seconds = (int)Math.Ceiling(value.TotalSeconds);
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds % 3600 / 60:D2}:{seconds % 60:D2}"
            : $"{seconds / 60:D2}:{seconds % 60:D2}";
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
