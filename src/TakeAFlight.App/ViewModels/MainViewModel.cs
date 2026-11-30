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
    private readonly FlightCatalog catalog = new();
    private readonly LocationSearchService locationSearch = new(WorldAirportRepository.Instance);
    private readonly IReadOnlyList<GlobeRoute> ambientFlights;
    private readonly LocalStore store = new();
    private readonly AirLabsClient airLabs;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch stopwatch = new();
    private TimeSpan elapsedBeforePause;
    private TimeSpan requestedDeparture;
    private bool completionTriggered;

    public MainViewModel()
    {
        airLabs = new AirLabsClient(new HttpClient { Timeout = TimeSpan.FromSeconds(12) });
        airports = catalog.Airports;
        ambientFlights = catalog.AmbientRoutes();
        originAirport = catalog.FindAirport("PVG")!;
        destinationAirport = catalog.FindAirport("HND")!;
        originSelection = LocationSelection.Airport(WorldAirports.FindAirport("PVG")!);
        destinationSelection = LocationSelection.Airport(WorldAirports.FindAirport("HND")!);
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
        timer.Tick += (_, _) => Tick();
        timer.Start();
        SearchCommand = new RelayCommand(async _ => await SearchAsync(), _ => !IsBusy && OriginSelection is not null && DestinationSelection is not null);
        ConfirmRouteCommand = new RelayCommand(async _ => await ConfirmRouteAsync(), _ => !IsBusy && SelectedRouteChoice is not null);
        SelectFlightCommand = new RelayCommand(flight => SelectedFlight = flight as FlightOption, _ => FlightOptions.Count > 0);
        CloseSidebarResultsCommand = new RelayCommand(_ => SidebarView = SidebarPage.Home);
        StartCommand = new RelayCommand(_ => StartFocus());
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
        ToggleMapImmersiveCommand = new RelayCommand(_ => IsMapImmersive = !IsMapImmersive, _ => Page != AppPage.Focus);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? VisualChanged;
    public event Action? ReuseRouteCompleted;

    public IReadOnlyList<Airport> Airports => airports;
    public IReadOnlyList<GlobeRoute> AmbientFlights => ambientFlights;
    public WorldAirportRepository WorldAirports => WorldAirportRepository.Instance;
    private readonly IReadOnlyList<Airport> airports;
    public ObservableCollection<FlightOption> FlightOptions { get; } = [];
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
            if (!Set(ref originSelection, value))
                return;
            ApplySelection(value, true);
            ClearRouteResults();
            RoutePreviewActive = true;
        }
    }

    private LocationSelection? destinationSelection;
    public LocationSelection? DestinationSelection
    {
        get => destinationSelection;
        set
        {
            if (!Set(ref destinationSelection, value))
                return;
            ApplySelection(value, false);
            ClearRouteResults();
            RoutePreviewActive = true;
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
            var first = WorldAirports.RouteAirportsFor(selection).FirstOrDefault();
            world ??= first;
        }
        var airport = world is null ? null : catalog.FindAirport(world.DisplayCode) ?? new Airport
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
    }

    public string OriginCode => OriginSelection is null ? "—" : OriginSelection.Kind == LocationKind.Airport ? OriginAirport?.Iata ?? OriginSelection.CountryCode : OriginSelection.CountryCode;
    public string DestinationCode => DestinationSelection is null ? "—" : DestinationSelection.Kind == LocationKind.Airport ? DestinationAirport?.Iata ?? DestinationSelection.CountryCode : DestinationSelection.CountryCode;
    public string OriginCity => OriginSelection?.Label ?? "Choose origin";
    public string DestinationCity => DestinationSelection?.Label ?? "Choose destination";
    public ObservableCollection<RouteChoice> RouteChoices { get; } = [];
    private RouteChoice? selectedRouteChoice;
    public RouteChoice? SelectedRouteChoice
    {
        get => selectedRouteChoice;
        set
        {
            if (Set(ref selectedRouteChoice, value))
                CommandManager.InvalidateRequerySuggested();
        }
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
    public FlightOption? SelectedFlight
    {
        get => selectedFlight;
        set
        {
            if (!Set(ref selectedFlight, value))
                return;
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
    public string AircraftLabel => SelectedFlight?.Aircraft ?? "—";
    public string FlightDurationLabel => SelectedFlight?.DurationLabel ?? "—";
    public string FlightDepartureLabel => SelectedFlight?.DepartureLabel ?? "--:--";
    public string FlightArrivalLabel => SelectedFlight?.ArrivalLabel ?? "--:--";

    public ICommand SearchCommand { get; }
    public ICommand ConfirmRouteCommand { get; }
    public ICommand SelectFlightCommand { get; }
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
        if (OriginSelection is null || DestinationSelection is null || OriginAirport is null || DestinationAirport is null)
            return;
        RoutePreviewActive = true;
        SidebarView = SidebarPage.Results;
        if (OriginSelection.Kind == LocationKind.Airport && DestinationSelection.Kind == LocationKind.Airport &&
            OriginSelection.AirportId == DestinationSelection.AirportId)
        {
            HasSearchError = true;
            SearchMessage = "Origin and destination must be different. Try another city.";
            return;
        }
        if (OriginSelection.IsBroad || DestinationSelection.IsBroad)
        {
            IsBusy = true;
            ClearRouteResults();
            try
            {
                var choices = locationSearch.ResolveRoutes(OriginSelection, DestinationSelection);
                foreach (var choice in choices)
                    RouteChoices.Add(choice);
                SelectedRouteChoice = choices.FirstOrDefault();
                SearchMessage = choices.Count == 0
                    ? "No direct route connects these locations in the bundled route database."
                    : $"Found {choices.Count} direct airport pairs. Choose a route before looking up flight times.";
                HasSearchError = choices.Count == 0;
            }
            finally
            {
                IsBusy = false;
            }
            return;
        }
        await SearchFlightTimesAsync(OriginAirport, DestinationAirport);
    }

    private async Task ConfirmRouteAsync()
    {
        var choice = SelectedRouteChoice;
        if (choice is null)
            return;
        OriginSelection = LocationSelection.Airport(choice.Origin);
        DestinationSelection = LocationSelection.Airport(choice.Destination);
        await SearchFlightTimesAsync(OriginAirport!, DestinationAirport!);
    }

    private async Task SearchFlightTimesAsync(Airport origin, Airport destination)
    {
        SidebarView = SidebarPage.Results;
        IsBusy = true;
        HasSearchError = false;
        SearchMessage = "";
        FlightOptions.Clear();
        SelectedFlight = null;
        try
        {
            IReadOnlyList<FlightOption>? liveFlights = null;
            if (LiveDataEnabled)
            {
                var key = LocalStore.Unprotect(ProtectedApiKey);
                if (string.IsNullOrWhiteSpace(key))
                {
                    HasSearchError = true;
                    SearchMessage = "Live flight data is enabled, but no AirLabs key is configured. Showing offline demo flights.";
                }
                else
                {
                    try
                    {
                        liveFlights = await airLabs.SearchSchedulesAsync(origin, destination, key,
                            TimeOnly.FromTimeSpan(DepartureTime));
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
                    {
                        HasSearchError = true;
                        SearchMessage = "Live flight times are unavailable right now. Switched to offline demo flights.";
                    }
                }
            }

            var flights = liveFlights is { Count: > 0 }
                ? liveFlights
                : catalog.FindFlights(origin.Iata, destination.Iata, TimeOnly.FromTimeSpan(DepartureTime), DateTime.Today);
            if (flights.Count == 0)
                flights = catalog.FindWorldFlights(WorldAirports.FindAirport(origin.Iata) ?? WorldAirports.GetAirport(OriginSelection!.AirportId)!,
                    WorldAirports.FindAirport(destination.Iata) ?? WorldAirports.GetAirport(DestinationSelection!.AirportId)!, TimeOnly.FromTimeSpan(DepartureTime), DateTime.Today);

            if (flights.Count == 0)
            {
                HasSearchError = true;
                SearchMessage = "No direct flight was found. Try a nearby airport or connect live flight data in Settings.";
                DataSourceLabel = "No flights available";
                return;
            }

            foreach (var flight in flights)
                FlightOptions.Add(flight);
            SelectedFlight = flights[0];
            RememberRoute(flights[0]);
            DataSourceLabel = flights[0].Source;
            if (HasSearchError)
                SearchMessage += " Offline results are shown.";
            else
                SearchMessage = $"Found {flights.Count} flights near your departure time";
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(FlightRouteLabel));
            OnPropertyChanged(nameof(FlightNumberLabel));
            OnPropertyChanged(nameof(AirlineLabel));
            OnPropertyChanged(nameof(AircraftLabel));
            OnPropertyChanged(nameof(FlightDurationLabel));
            OnPropertyChanged(nameof(FlightDepartureLabel));
            OnPropertyChanged(nameof(FlightArrivalLabel));
            OnPropertyChanged(nameof(SelectedDistanceLabel));
        }
    }

    private void StartFocus()
    {
        if (SelectedFlight is null)
            return;
        stopwatch.Reset();
        elapsedBeforePause = TimeSpan.Zero;
        completionTriggered = false;
        IsPaused = false;
        Progress = 0;
        RemainingLabel = FormatRemaining(TimeSpan.FromMinutes(FocusMinutes));
        ElapsedLabel = "00:00";
        Page = AppPage.Focus;
        CurrentSession = CreateSession();
        UpdateTheme();
        stopwatch.Start();
        SearchMessage = "";
    }

    private FocusSession CreateSession()
    {
        var startedAt = DateTime.Now;
        var stable = SelectedFlight!.FlightNumber.GetHashCode(StringComparison.Ordinal);
        return new FocusSession
        {
            Id = Guid.NewGuid().ToString("N"),
            Flight = SelectedFlight,
            FocusMinutes = FocusMinutes,
            StartedAt = startedAt,
            ArrivedAt = startedAt.AddMinutes(FocusMinutes),
            Seat = $"{(char)('A' + Math.Abs(stable % 6))}{Math.Abs(stable % 38) + 1}",
            Gate = $"{((stable & 1) == 0 ? "A" : "B")}{Math.Abs(stable % 28) + 1}",
            BoardingPass = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{SelectedFlight.FlightNumber}-{startedAt:O}")))[..6],
            DistanceKm = SelectedFlight.DistanceKm > 0 ? SelectedFlight.DistanceKm : DistanceFor(SelectedFlight)
        };
    }

    private void TogglePause()
    {
        if (Page != AppPage.Focus || ShowArrival)
            return;
        if (IsPaused)
        {
            stopwatch.Start();
            IsPaused = false;
        }
        else
        {
            stopwatch.Stop();
            elapsedBeforePause += stopwatch.Elapsed;
            stopwatch.Reset();
            IsPaused = true;
        }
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
        if (Page != AppPage.Focus || SelectedFlight is null || completionTriggered)
            return;
        completionTriggered = true;
        stopwatch.Stop();
        Progress = 1;
        RemainingLabel = "00:00";
        ElapsedLabel = FormatRemaining(TimeSpan.FromMinutes(FocusMinutes));
        var session = CurrentSession ?? CreateSession();
        session.ArrivedAt = DateTime.Now;
        CurrentSession = session;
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
        UpdateTheme();
        if (Page != AppPage.Focus || completionTriggered)
            return;

        var elapsed = elapsedBeforePause + (IsPaused ? TimeSpan.Zero : stopwatch.Elapsed);
        var total = TimeSpan.FromMinutes(FocusMinutes);
        Progress = elapsed.TotalSeconds / total.TotalSeconds;
        RemainingLabel = FormatRemaining(total - elapsed);
        ElapsedLabel = FormatRemaining(elapsed);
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
        RouteChoices.Clear();
        SelectedRouteChoice = null;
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

    private void UpdateTheme()
    {
        var latitude = DestinationAirport?.Latitude ?? OriginAirport?.Latitude ?? 31.1443;
        var longitude = DestinationAirport?.Longitude ?? OriginAirport?.Longitude ?? 121.808;
        var utcOffset = DestinationAirport?.UtcOffset ?? OriginAirport?.UtcOffset ?? 8;
        if (Page == AppPage.Focus && OriginAirport is not null && DestinationAirport is not null)
        {
            latitude = OriginAirport.Latitude + (DestinationAirport.Latitude - OriginAirport.Latitude) * Progress;
            longitude = OriginAirport.Longitude + GlobeGeometry.DeltaLongitude(DestinationAirport.Longitude, OriginAirport.Longitude) * Progress;
            utcOffset = OriginAirport.UtcOffset + (DestinationAirport.UtcOffset - OriginAirport.UtcOffset) * Progress;
        }
        var systemOffset = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalHours;
        var localTime = DateTime.Now.AddHours(utcOffset - systemOffset);
        var localLabel = localTime.ToString("HH:mm");
        if (FlightLocalTimeLabel != localLabel)
        {
            FlightLocalTimeLabel = localLabel;
            OnPropertyChanged(nameof(FlightLocalTimeLabel));
        }
        var updated = TimeTheme.Create(localTime, latitude, longitude, utcOffset, FollowLocalTime);
        if (palette == updated)
            return;
        if (palette.Phase == updated.Phase && (DateTime.Now - lastThemeUpdate).TotalSeconds < 60)
            return;
        palette = updated;
        lastThemeUpdate = DateTime.Now;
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
            ? $"{seconds / 3600:D2}:{seconds % 3600 / 60:D2}:{seconds % 60:D2}"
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
