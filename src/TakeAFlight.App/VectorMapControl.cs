using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
    private readonly SemaphoreSlim scriptLock = new(1, 1);
    private bool isReady;
    private bool initializationStarted;
    private string selectedGeometryKey = "";
    private double[][] selectedRoute = [];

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
    public bool IsMapReady => isReady;

    public static readonly DependencyProperty SelectedFlightProperty = DependencyProperty.Register(
        nameof(SelectedFlight), typeof(FlightOption), typeof(VectorMapControl), new PropertyMetadata(null, OnMapPropertyChanged));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(VectorMapControl), new PropertyMetadata(0d, OnMapPropertyChanged));
    public static readonly DependencyProperty IsFocusModeProperty = DependencyProperty.Register(
        nameof(IsFocusMode), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty ReducedMotionProperty = DependencyProperty.Register(
        nameof(ReducedMotion), typeof(bool), typeof(VectorMapControl), new PropertyMetadata(false, OnMapPropertyChanged));
    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(
        nameof(Palette), typeof(ThemeSnapshot), typeof(VectorMapControl), new PropertyMetadata(null, OnMapPropertyChanged));

    public FlightOption? SelectedFlight { get => (FlightOption?)GetValue(SelectedFlightProperty); set => SetValue(SelectedFlightProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public bool IsFocusMode { get => (bool)GetValue(IsFocusModeProperty); set => SetValue(IsFocusModeProperty, value); }
    public bool ReducedMotion { get => (bool)GetValue(ReducedMotionProperty); set => SetValue(ReducedMotionProperty, value); }
    public ThemeSnapshot? Palette { get => (ThemeSnapshot?)GetValue(PaletteProperty); set => SetValue(PaletteProperty, value); }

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
                AdditionalBrowserArguments = "--force_high_performance_gpu --use-angle=d3d11 --enable-gpu --ignore-gpu-blocklist --enable-gpu-rasterization"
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
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TakeAFlight", "Map", "v10");
        Directory.CreateDirectory(directory);
        string[] files = ["index.html", "map.css", "app.js", "maplibre-gl.css", "maplibre-gl.mjs", "maplibre-gl-worker.mjs", "MapLibre-LICENSE.txt", "world-airports-map.json", "world-routes-map.json"];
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
            }
            else if (type == "error")
            {
                MapFailed?.Invoke(message.RootElement.GetProperty("message").GetString() ?? "Map initialization failed");
            }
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

    private void PostState()
    {
        if (!isReady)
            return;
        var palette = Palette ?? TimeTheme.Create(DateTime.Now, 31.1443, 121.808, 8, false);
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
        var state = new
        {
            progress = Progress,
            focusMode = IsFocusMode,
            sidebarExpanded = !IsFocusMode,
            reducedMotion = ReducedMotion,
            selectedKey,
            selected = selected is null ? null : new
            {
                originCode = selected.Route.Origin,
                destinationCode = selected.Route.Destination,
                originCity = origin?.CityEnglish ?? selected.Route.Origin,
                destinationCity = destination?.CityEnglish ?? selected.Route.Destination,
                route = selectedRoute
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
        var json = JsonSerializer.Serialize(state);
        _ = SendScriptAsync($"window.takeAFlight?.updateState({json});");
    }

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
