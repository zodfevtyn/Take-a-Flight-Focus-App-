using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using TakeAFlight.App.Models;
using TakeAFlight.App.Rendering;
using TakeAFlight.App.Services;

namespace TakeAFlight.App;

public sealed class VectorMapControl : UserControl
{
    private readonly WebView2CompositionControl webView = new();
    private readonly FlightCatalog catalog = new();
    private readonly LocationSearchService locationSearch = new(WorldAirportRepository.Instance);
    private readonly SemaphoreSlim scriptLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private bool isReady;
    private bool initializationStarted;
    private bool glassGeometryDirty;
    private bool glassGeometryUpdateScheduled;
    private string selectedGeometryKey = "";
    private string previewKey = "";
    private long stateSequence;
    private double[][] selectedRoute = [];
    private double[][][] previewRoutes = [];
    private MapLocation? originLocation;
    private MapLocation? destinationLocation;

    public VectorMapControl()
    {
        Content = webView;
        webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(246, 248, 249);
        Loaded += async (_, _) =>
        {
            if (initializationStarted)
                return;
            initializationStarted = true;
            await InitializeAsync();
        };
    }

    public event Action? MapReady;
    public event Action<string>? MapFailed;
    public event Action<double>? FrameRateUpdated;
    public event Action? EscapePressed;
    public event Action<byte>? ClockBackdropUpdated;
    public bool IsMapReady => isReady;

    public static readonly DependencyProperty SelectedFlightProperty = DependencyProperty.Register(
        nameof(SelectedFlight), typeof(FlightOption), typeof(VectorMapControl), new PropertyMetadata(null, OnMapPropertyChanged));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(VectorMapControl), new PropertyMetadata(0d, OnMapPropertyChanged));
    public static readonly DependencyProperty IsFocusModeProperty = DependencyProperty.Register(
        nameof(IsFocusMode), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty SidebarExpandedProperty = DependencyProperty.Register(
        nameof(SidebarExpanded), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(true, OnMapPropertyChanged));
    public static readonly DependencyProperty IsMapImmersiveProperty = DependencyProperty.Register(
        nameof(IsMapImmersive), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty FollowLocalTimeProperty = DependencyProperty.Register(
        nameof(FollowLocalTime), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(true, OnMapPropertyChanged));
    public static readonly DependencyProperty FollowAircraftProperty = DependencyProperty.Register(
        nameof(FollowAircraft), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty ReducedMotionProperty = DependencyProperty.Register(
        nameof(ReducedMotion), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(
        nameof(Palette), typeof(ThemeSnapshot), typeof(VectorMapControl), new PropertyMetadata(null, OnMapPropertyChanged));
    public static readonly DependencyProperty OriginSelectionProperty = DependencyProperty.Register(
        nameof(OriginSelection), typeof(LocationSelection), typeof(VectorMapControl), new PropertyMetadata(null, OnMapPropertyChanged));
    public static readonly DependencyProperty DestinationSelectionProperty = DependencyProperty.Register(
        nameof(DestinationSelection), typeof(LocationSelection), typeof(VectorMapControl), new PropertyMetadata(null, OnMapPropertyChanged));
    public static readonly DependencyProperty RoutePreviewActiveProperty = DependencyProperty.Register(
        nameof(RoutePreviewActive), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty HasSearchFlightsProperty = DependencyProperty.Register(
        nameof(HasSearchFlights), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty GlassIslandsProperty = DependencyProperty.Register(
        nameof(GlassIslands), typeof(IReadOnlyList<GlassIsland>), typeof(VectorMapControl), new PropertyMetadata(null, OnGlassGeometryChanged));
    public static readonly DependencyProperty SidebarRectProperty = DependencyProperty.Register(
        nameof(SidebarRect), typeof(Rect), typeof(VectorMapControl), new PropertyMetadata(Rect.Empty, OnGlassGeometryChanged));

    public static readonly DependencyProperty SidebarTransitionProperty = DependencyProperty.Register(
        nameof(SidebarTransition), typeof(SidebarGlassTransition), typeof(VectorMapControl), new PropertyMetadata(null, OnGlassGeometryChanged));
    public static readonly DependencyProperty SidebarGlassToolbarProperty = DependencyProperty.Register(
        nameof(SidebarGlassToolbar), typeof(SidebarGlassToolbar), typeof(VectorMapControl), new PropertyMetadata(null, OnGlassGeometryChanged));

    public SidebarGlassTransition? SidebarTransition { get => (SidebarGlassTransition?)GetValue(SidebarTransitionProperty); set => SetValue(SidebarTransitionProperty, value); }
    public SidebarGlassToolbar? SidebarGlassToolbar { get => (SidebarGlassToolbar?)GetValue(SidebarGlassToolbarProperty); set => SetValue(SidebarGlassToolbarProperty, value); }

    public FlightOption? SelectedFlight { get => (FlightOption?)GetValue(SelectedFlightProperty); set => SetValue(SelectedFlightProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public bool IsFocusMode { get => (bool)GetValue(IsFocusModeProperty); set => SetValue(IsFocusModeProperty, value); }
    public bool SidebarExpanded { get => (bool)GetValue(SidebarExpandedProperty); set => SetValue(SidebarExpandedProperty, value); }
    public bool IsMapImmersive { get => (bool)GetValue(IsMapImmersiveProperty); set => SetValue(IsMapImmersiveProperty, value); }
    public bool FollowLocalTime { get => (bool)GetValue(FollowLocalTimeProperty); set => SetValue(FollowLocalTimeProperty, value); }
    public bool FollowAircraft { get => (bool)GetValue(FollowAircraftProperty); set => SetValue(FollowAircraftProperty, value); }
    public bool ReducedMotion { get => (bool)GetValue(ReducedMotionProperty); set => SetValue(ReducedMotionProperty, value); }
    public ThemeSnapshot? Palette { get => (ThemeSnapshot?)GetValue(PaletteProperty); set => SetValue(PaletteProperty, value); }
    public LocationSelection? OriginSelection { get => (LocationSelection?)GetValue(OriginSelectionProperty); set => SetValue(OriginSelectionProperty, value); }
    public LocationSelection? DestinationSelection { get => (LocationSelection?)GetValue(DestinationSelectionProperty); set => SetValue(DestinationSelectionProperty, value); }
    public bool RoutePreviewActive { get => (bool)GetValue(RoutePreviewActiveProperty); set => SetValue(RoutePreviewActiveProperty, value); }
    public bool HasSearchFlights { get => (bool)GetValue(HasSearchFlightsProperty); set => SetValue(HasSearchFlightsProperty, value); }
    public IReadOnlyList<GlassIsland>? GlassIslands { get => (IReadOnlyList<GlassIsland>?)GetValue(GlassIslandsProperty); set => SetValue(GlassIslandsProperty, value); }
    public Rect SidebarRect { get => (Rect)GetValue(SidebarRectProperty); set => SetValue(SidebarRectProperty, value); }

    private static Airport? ToAirport(WorldAirport? airport) => airport is null ? null : new Airport
    {
        Iata = airport.DisplayCode,
        Icao = airport.IcaoCode,
        City = airport.Municipality,
        CityEnglish = airport.Municipality,
        Country = airport.CountryName,
        CountryCode = airport.CountryCode,
        Latitude = airport.Latitude,
        Longitude = airport.Longitude
    };

    private async Task InitializeAsync()
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--force_high_performance_gpu --use-angle=d3d11 --enable-gpu --ignore-gpu-blocklist --enable-gpu-rasterization --force-color-profile=srgb --disable-lcd-text --disable-font-subpixel-positioning"
            };
            var environment = await CoreWebView2Environment.CreateAsync(null, null, options);
            await webView.EnsureCoreWebView2Async(environment);
            var core = webView.CoreWebView2;
            var assetPath = ExtractMapAssets();
            core.SetVirtualHostNameToFolderMapping("appassets", assetPath, CoreWebView2HostResourceAccessKind.Allow);
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.WebMessageReceived += OnWebMessageReceived;
            webView.Source = new Uri("https://appassets/index.html");
        }
        catch (Exception ex)
        {
            MapFailed?.Invoke(ex.Message);
        }
    }

    private static string ExtractMapAssets()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TakeAFlight", "Map", "v17");
        Directory.CreateDirectory(directory);
        string[] files = ["index.html", "map.css", "app.js", "solar-lighting.js", "maplibre-gl.css", "maplibre-gl.mjs", "maplibre-gl-worker.mjs", "MapLibre-LICENSE.txt", "world-airports-map.json", "world-routes-map.json", "world-country-boundaries.json"];
        foreach (var file in files)
        {
            var resourcePath = file.StartsWith("world-", StringComparison.Ordinal) ? "Assets/WorldData" : "Assets/Map";
            var resource = Application.GetResourceStream(new Uri($"pack://application:,,,/{resourcePath}/{file}"));
            if (resource is null)
                continue;
            using var source = resource.Stream;
            using var target = File.Create(Path.Combine(directory, file));
            source.CopyTo(target);
        }
        return directory;
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var type = message.RootElement.GetProperty("type").GetString();
            if (type == "ready")
            {
                isReady = true;
                MapReady?.Invoke();
                PostState();
                QueueGlassGeometryUpdate();
            }
            else if (type == "error")
            {
                MapFailed?.Invoke(message.RootElement.GetProperty("message").GetString() ?? "Map initialization failed");
            }
            else if (type == "frame")
            {
                var text = message.RootElement.GetProperty("message").GetString();
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) && double.IsFinite(fps) && fps >= 0)
                    FrameRateUpdated?.Invoke(fps);
            }
            else if (type == "clock-backdrop" &&
                byte.TryParse(message.RootElement.GetProperty("message").GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var luma))
                ClockBackdropUpdated?.Invoke(luma);
            else if (type == "escape")
                EscapePressed?.Invoke();
        }
        catch (JsonException)
        {
        }
    }

    private static void OnMapPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (VectorMapControl)d;
        if (e.Property == ProgressProperty)
            control.PostProgress();
        else
            control.PostState();
    }

    private void PostProgress()
    {
        if (!isReady) return;
        var progress = Progress.ToString("R", CultureInfo.InvariantCulture);
        _ = SendScriptAsync($"window.takeAFlight?.updateProgress({progress});");
    }

    private static void OnGlassGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((VectorMapControl)d).QueueGlassGeometryUpdate();

    private void QueueGlassGeometryUpdate()
    {
        if (!isReady)
            return;
        glassGeometryDirty = true;
        if (glassGeometryUpdateScheduled)
            return;
        glassGeometryUpdateScheduled = true;
        _ = Dispatcher.InvokeAsync(SendGlassGeometryUpdatesAsync, DispatcherPriority.Loaded);
    }

    private async Task SendGlassGeometryUpdatesAsync()
    {
        try
        {
            while (glassGeometryDirty)
            {
                glassGeometryDirty = false;
                var sidebar = SidebarRect;
                var geometry = new
                {
                    islands = GlassIslands ?? Array.Empty<GlassIsland>(),
                    sidebarTransition = SidebarTransition,
                    sidebarToolbar = SidebarGlassToolbar,
                    sidebar = sidebar.IsEmpty ? null : new { x = sidebar.X, y = sidebar.Y, w = sidebar.Width, h = sidebar.Height, path = ContinuousGeometry.ClipPath(sidebar.Width, sidebar.Height, 24) }
                };
                var json = JsonSerializer.Serialize(geometry, JsonOptions);
                await SendScriptAsync($"window.takeAFlight?.updateGlassGeometry({json});");
            }
        }
        finally
        {
            glassGeometryUpdateScheduled = false;
        }
    }

    private void PostState()
    {
        if (!isReady)
            return;
        // Solar tint is painted per geographic pixel in the map, over its daylight colors.
        var palette = TimeTheme.Create(default, 0, 0, 0, false);
        if (palette != lastPalette)
        {
            var color = (Color)ColorConverter.ConvertFromString(palette.Background)!;
            webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
            lastPalette = palette;
        }
        var selected = SelectedFlight;
        var selectedKey = selected is null ? "" : $"{selected.FlightNumber}:{selected.Route.Origin}:{selected.Route.Destination}";
        var origin = selected is null ? null : catalog.FindAirport(selected.Route.Origin) ?? ToAirport(WorldAirportRepository.Instance.FindAirport(selected.Route.Origin));
        var destination = selected is null ? null : catalog.FindAirport(selected.Route.Destination) ?? ToAirport(WorldAirportRepository.Instance.FindAirport(selected.Route.Destination));
        if (selectedGeometryKey != selectedKey)
        {
            selectedGeometryKey = selectedKey;
            selectedRoute = origin is not null && destination is not null
                ? ToCoordinates(GlobeGeometry.GreatCircle(origin.Latitude, origin.Longitude, destination.Latitude, destination.Longitude, 48))
                : [];
        }
        var preview = BuildPreview(origin, destination);
        long? solarDepartureUtc = null;
        if (IsFocusMode && selected is not null && origin is not null)
        {
            var departure = selected.DepartureLocal == default ? DateTime.Today + selected.Departure : selected.DepartureLocal;
            var zone = WorldAirportRepository.FindTimeZone(origin) ?? GeographicTimeZones.FindZone(origin.Latitude, origin.Longitude);
            var offset = zone?.GetUtcOffset(DateTime.SpecifyKind(departure, DateTimeKind.Unspecified)).TotalHours ?? origin.UtcOffset;
            solarDepartureUtc = new DateTimeOffset(DateTime.SpecifyKind(departure.AddHours(-offset), DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        }
        originLocation = BuildLocation(OriginSelection, originLocation);
        destinationLocation = BuildLocation(DestinationSelection, destinationLocation);
        var state = new
        {
            sequence = ++stateSequence,
            progress = Progress,
            focusMode = IsFocusMode,
            sidebarExpanded = SidebarExpanded,
            mapImmersive = IsMapImmersive,
            followLocalTime = FollowLocalTime,
            followAircraft = IsFocusMode && FollowAircraft,
            solarDepartureUtc,
            solarFlightMinutes = selected?.Route.DurationMinutes ?? 0,
            reducedMotion = ReducedMotion,
            originLocation,
            destinationLocation,
            selectedKey,
            selected = selected is null ? null : new
            {
                originCode = selected.Route.Origin,
                destinationCode = selected.Route.Destination,
                originCity = origin?.CityEnglish ?? selected.Route.Origin,
                destinationCity = destination?.CityEnglish ?? selected.Route.Destination,
                route = selectedRoute
            },
            preview = preview.Routes.Length == 0 ? null : new
            {
                key = preview.Key,
                routes = preview.Routes
            },
            theme = new
            {
                dark = palette.IsDark,
                background = palette.Background,
                panel = palette.Panel,
                border = palette.Border,
                text = palette.Text,
                muted = palette.Muted,
                accent = palette.Accent,
                gold = palette.Gold,
                water = palette.MapOcean,
                land = palette.MapLand
            }
        };
        var json = JsonSerializer.Serialize(state, JsonOptions);
        _ = SendScriptAsync($"window.takeAFlight?.updateState({json});");
    }

    private sealed record MapLocation(string Key, string Kind, string Label, string Code, string CountryCode, double[][] Points);

    private static MapLocation? BuildLocation(LocationSelection? selection, MapLocation? current)
    {
        if (selection is null)
            return null;
        var key = SelectionKey(selection);
        if (current?.Key == key)
            return current;

        var repository = WorldAirportRepository.Instance;
        double[][] points;
        if (selection.Kind == LocationKind.Airport)
        {
            var airport = repository.GetAirport(selection.AirportId);
            points = airport is null ? [] : [[airport.Longitude, airport.Latitude]];
        }
        else
        {
            var airports = repository.SelectableAirportsFor(selection);
            if (selection.Kind == LocationKind.Country)
                airports = airports.OrderByDescending(airport => airport.ScheduledService)
                    .ThenByDescending(airport => airport.Type == "large_airport").Take(1);
            points = airports.Select(airport => new[] { airport.Longitude, airport.Latitude }).ToArray();
        }
        return new MapLocation(key, selection.Kind.ToString().ToLowerInvariant(), selection.Label,
            selection.AirportCode, selection.CountryCode, points);
    }

    private (string Key, double[][][] Routes) BuildPreview(Airport? selectedOrigin, Airport? selectedDestination)
    {
        if (!RoutePreviewActive || OriginSelection is null || DestinationSelection is null)
        {
            previewKey = "";
            previewRoutes = [];
            return ("", previewRoutes);
        }
        var key = $"{SelectionKey(OriginSelection)}|{SelectionKey(DestinationSelection)}";
        if (key != previewKey)
        {
            previewKey = key;
            var routes = new List<double[][]>();
            var seen = new HashSet<string>();
            foreach (var choice in locationSearch.ResolveRoutes(OriginSelection, DestinationSelection, 0))
            {
                var pair = choice.Origin.Id < choice.Destination.Id
                    ? $"{choice.Origin.Id}:{choice.Destination.Id}"
                    : $"{choice.Destination.Id}:{choice.Origin.Id}";
                if (!seen.Add(pair))
                    continue;
                routes.Add(ToCoordinates(GlobeGeometry.GreatCircle(
                    choice.Origin.Latitude, choice.Origin.Longitude,
                    choice.Destination.Latitude, choice.Destination.Longitude, 40)));
            }
            previewRoutes = routes.ToArray();
        }
        if (previewRoutes.Length == 0 && selectedRoute.Length > 0 && selectedOrigin is not null && selectedDestination is not null)
            return (previewKey, [selectedRoute]);
        if (previewRoutes.Length == 0 && HasSearchFlights &&
            OriginSelection.Kind == LocationKind.Airport && DestinationSelection.Kind == LocationKind.Airport)
        {
            var repository = WorldAirportRepository.Instance;
            var origin = repository.GetAirport(OriginSelection.AirportId);
            var destination = repository.GetAirport(DestinationSelection.AirportId);
            if (origin is not null && destination is not null)
                return (previewKey, [ToCoordinates(GlobeGeometry.GreatCircle(
                    origin.Latitude, origin.Longitude, destination.Latitude, destination.Longitude, 40))]);
        }
        return (previewKey, previewRoutes);
    }

    private static string SelectionKey(LocationSelection selection)
        => $"{selection.Kind}:{selection.CountryCode}:{selection.AirportId}:{selection.Label}";

    private async Task SendScriptAsync(string script)
    {
        await scriptLock.WaitAsync();
        try
        {
            await await webView.Dispatcher.InvokeAsync(() => webView.ExecuteScriptAsync(script));
        }
        catch
        {
        }
        finally
        {
            scriptLock.Release();
        }
    }

    private ThemeSnapshot? lastPalette;

    private static double[][] ToCoordinates(IEnumerable<Vec3> points)
        => points.Select(p =>
        {
            var (latitude, longitude) = GlobeGeometry.ToLatLon(p);
            return new[] { longitude, latitude };
        }).ToArray();
}

public sealed record GlassIsland(string Key, double X, double Y, double Width, double Height, double Radius, string? Path = null);


public sealed record SidebarGlassToolbar(double CollapsedLeft, double ExpandedLeft, double Top, double Width, double Height);

public sealed record SidebarGlassTransition(double From, double To, long StartedAt, int Duration, double Travel)
{
    public bool IsFinished(long now) => now - StartedAt >= Duration;

    public double ProgressAt(long now)
    {
        if (Duration <= 0)
            return To;
        var t = Math.Clamp((now - StartedAt) / (double)Duration, 0, 1);
        var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        return From + (To - From) * eased;
    }
}
