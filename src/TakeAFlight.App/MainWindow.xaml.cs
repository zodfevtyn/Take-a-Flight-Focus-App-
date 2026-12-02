using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TakeAFlight.App.Models;
using TakeAFlight.App.Services;
using TakeAFlight.App.ViewModels;

namespace TakeAFlight.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private readonly DispatcherTimer glassTimer = new() { Interval = TimeSpan.FromMilliseconds(360) };
    private bool vectorMapHandoffComplete;
    private bool flightMusicActive;
    private bool clockUsesLightText;
    private bool offlineSkyVisible;
    private double pauseButtonTarget = 36;
    private WindowState restoreWindowState = WindowState.Normal;
    private Rect restoreWindowBounds;
    private bool fullScreen;
    private bool restoreTopmost;
    private ResizeMode restoreResizeMode;
    private Size restoreMinimumSize;
    private double flightControlsLeft = 16;
    private AirportSelector? airportMenuTarget;
    private bool resizeUpdateQueued;
    private const double SidebarTravel = 320;
    private const double ToolbarCollapsedLeft = 96;
    private static readonly Brush SidebarTint = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255));
    private SidebarGlassTransition sidebarTransition = new(1, 1, 0, 0, SidebarTravel);
    private bool renderingSidebar;
#if DEBUG
    private static readonly bool captureDebugVisuals = Environment.GetEnvironmentVariable("TAKEAFLIGHT_CAPTURE_DEBUG_VISUALS") == "1";
#endif

    public MainWindow()
    {
        InitializeComponent();
        FlightOverlay.RenderTransform = flightCardTransform;
        MusicOverlay.RenderTransform = musicCardTransform;
        viewModel = new MainViewModel();
        viewModel.IsSidebarCollapsed = false;
        viewModel.IsMapImmersive = false;
        DataContext = viewModel;
        AirportMenu.Confirmed += ConfirmAirportSelection;
        AirportMenu.Dismissed += CloseAirportMenu;
        Root.PreviewMouseDown += (_, _) =>
        {
            if (airportMenuTarget is not null && !AirportMenu.IsMouseOver && !OriginSelector.IsMouseOver && !DestinationSelector.IsMouseOver)
                CloseAirportMenu();
        };
        HomeSidebarContent.Margin = new Thickness(16, 0, 16, PanelBottomGap - SidebarSurface.BorderThickness.Bottom);
        viewModel.RecentRoutes.CollectionChanged += (_, _) =>
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(AdjustHomeCardViewport));
        VectorMap.MapReady += PresentVectorMapAsync;
        VectorMap.EscapePressed += HandleEscape;
        VectorMap.ClockBackdropUpdated += UpdateClockBackdrop;
        VectorMap.MapFailed += _ =>
        {
            Globe.ActivateFallback();
            UpdateChromeVisibility();
        };
        VectorMap.FrameRateUpdated += fps => RenderStatsOverlay.ReportMapFrameRate(fps);
        viewModel.ReuseRouteCompleted += SidebarResultsPage.ResetPosition;
        viewModel.FlightOptions.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                SidebarResultsPage.ResetPosition();
        };
        TrafficLights.SizeChanged += (_, _) => PositionFlightControls();
        FlightHeaderControls.LayoutUpdated += (_, _) =>
        {
            if (FlightHeaderControls.IsVisible && UseMapGlass())
                UpdateGlassIslands();
        };
        SidebarPageHost.SizeChanged += (_, _) => UpdateSidebarClip();
        SidebarToolbar.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged && e.NewSize.Width > 0)
            {
                ApplySidebarFrame(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                ScheduleGlassUpdate();
            }
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Page))
            {
                flightMusicActive = false;
                CloseAirportMenu();
                UpdateChromeVisibility();
                AnimatePage();
            }
            if (e.PropertyName == nameof(MainViewModel.SidebarExpanded))
                UpdateChromeVisibility();
            if (e.PropertyName == nameof(MainViewModel.IsMapImmersive))
            {
                UpdateChromeVisibility();
            }
            if (e.PropertyName == nameof(MainViewModel.SidebarView))
            {
                CloseAirportMenu();
                AnimateSidebarPage();
            }
            if (e.PropertyName == nameof(MainViewModel.Palette))
            {
                ApplyTheme();
                RefreshFlightSky();
            }
            if (e.PropertyName is nameof(MainViewModel.PauseCounter) or nameof(MainViewModel.IsPaused)
                or nameof(MainViewModel.FollowAircraft) or nameof(MainViewModel.FollowLocalTime))
                RefreshFlightButtons();
            if (e.PropertyName is nameof(MainViewModel.FlightSun) or nameof(MainViewModel.FollowLocalTime))
                RefreshFlightSky();
#if DEBUG
            if (captureDebugVisuals && e.PropertyName == nameof(MainViewModel.ShowArrival) && viewModel.ShowArrival)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => CaptureDebugVisual("arrival")));
            if (captureDebugVisuals && e.PropertyName == nameof(MainViewModel.ShowSettings) && viewModel.ShowSettings)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => CaptureDebugVisual("settings")));
#endif
            if (e.PropertyName is nameof(MainViewModel.ShowArrival) or nameof(MainViewModel.ShowSettings))
                UpdateChromeVisibility();
            if (e.PropertyName == nameof(MainViewModel.ReducedMotion))
                UpdateMusicCards();
        };
        glassTimer.Tick += (_, _) =>
        {
            glassTimer.Stop();
            UpdateGlassIslands();
        };
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            UpdateSidebarClip();
            AdjustHomeCardViewport();
            UpdateSidebarTopFade();
            UpdateGlassIslands();
        }));
        SizeChanged += (_, _) => QueueResizeUpdate();
        StateChanged += (_, _) => UpdateChromeVisibility();
        ApplyTheme();
        AnimatePage();
        UpdateChromeVisibility();
        AnimateSidebarPage();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowMessageHook);
        var cornerPreference = 2;
        DwmSetWindowAttribute(handle, 33, ref cornerPreference, sizeof(int));
        var borderColor = unchecked((int)0xFFFFFFFF);
        DwmSetWindowAttribute(handle, 34, ref borderColor, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private const int WmGetMinMaxInfo = 0x0024;

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmGetMinMaxInfo)
            return IntPtr.Zero;
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return IntPtr.Zero;
        var minMax = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        minMax.MaxPosition.X = info.Work.Left;
        minMax.MaxPosition.Y = info.Work.Top;
        minMax.MaxSize.X = info.Work.Right - info.Work.Left;
        minMax.MaxSize.Y = info.Work.Bottom - info.Work.Top;
        minMax.MaxTrackSize.X = Math.Max(minMax.MaxTrackSize.X, info.Monitor.Right - info.Monitor.Left);
        minMax.MaxTrackSize.Y = Math.Max(minMax.MaxTrackSize.Y, info.Monitor.Bottom - info.Monitor.Top);
        var dpi = VisualTreeHelper.GetDpi(this);
        minMax.MinTrackSize.X = Math.Max(minMax.MinTrackSize.X, (int)Math.Ceiling(MinWidth * dpi.DpiScaleX));
        minMax.MinTrackSize.Y = Math.Max(minMax.MinTrackSize.Y, (int)Math.Ceiling(MinHeight * dpi.DpiScaleY));
        Marshal.StructureToPtr(minMax, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    private void SetFullScreen(bool enabled)
    {
        if (enabled == fullScreen)
            return;
        if (enabled)
        {
            var handle = new WindowInteropHelper(this).Handle;
            var monitor = MonitorFromWindow(handle, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info))
                return;

            restoreWindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            restoreWindowBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            restoreTopmost = Topmost;
            restoreResizeMode = ResizeMode;
            restoreMinimumSize = new Size(MinWidth, MinHeight);
            fullScreen = true;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = MinHeight = 0;
            Topmost = true;
            SetWindowPos(handle, IntPtr.Zero, info.Monitor.Left, info.Monitor.Top,
                info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top, 0x0014);
        }
        else
        {
            fullScreen = false;
            ResizeMode = restoreResizeMode;
            MinWidth = restoreMinimumSize.Width;
            MinHeight = restoreMinimumSize.Height;
            Topmost = restoreTopmost;
            Left = restoreWindowBounds.Left;
            Top = restoreWindowBounds.Top;
            Width = restoreWindowBounds.Width;
            Height = restoreWindowBounds.Height;
            WindowState = restoreWindowState;
        }
        MaximizeTraffic.Content = fullScreen ? IconGlyphs.Restore : IconGlyphs.Maximize;
        UpdateChromeVisibility();
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    private void UpdateSidebarClip()
    {
        if (SidebarPageHost is null || SidebarPageHost.ActualWidth < 1 || SidebarPageHost.ActualHeight < 1)
            return;
        var clip = Rendering.ContinuousGeometry.Create(Sidebar.ActualWidth, Sidebar.ActualHeight, 24).Clone();
        var inset = SidebarSurface.BorderThickness;
        clip.Transform = new TranslateTransform(-inset.Left, -inset.Top);
        clip.Freeze();
        SidebarPageHost.Clip = clip;
    }

    private void ApplyTheme()
    {
        var palette = viewModel.Palette;
        SetBrush("BgBrush", palette.Background);
        SetBrush("PanelBrush", palette.Panel);
        SetBrush("PanelRaisedBrush", palette.Raised);
        SetBrush("BorderBrush", palette.Border);
        SetBrush("TextBrush", palette.Text);
        SetBrush("MutedBrush", palette.Muted);
        SetBrush("AccentBrush", palette.Accent);
        SetBrush("GoldBrush", palette.Gold);
        SetBrush("HoverBrush", palette.Raised);
    }

    private void EndFlight_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel.Page != AppPage.Focus || viewModel.ShowArrival)
            return;
        if (viewModel.ActiveFlightElapsed >= TimeSpan.FromMinutes(1) &&
            MessageBox.Show(this, "End this flight and discard the current focus session?", "End flight",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        if (!viewModel.ShowArrival)
            viewModel.EndCommand.Execute(null);
    }

    private void Music_Click(object sender, RoutedEventArgs e)
    {
        flightMusicActive = !flightMusicActive;
        RefreshFlightButtons();
        UpdateMusicCards(animate: true);
    }

    private void RefreshFlightButtons()
    {
        var animate = IsLoaded && !viewModel.ReducedMotion;
        SetFlightGlyph(EndFocusButton, "􀅾", "×", Colors.Red, 20, animate);
        SetFlightGlyph(PauseGlyph, viewModel.IsPaused ? "􀊄" : "􀊆", viewModel.IsPaused ? "▶" : "Ⅱ",
            Colors.Black, 16, animate);
        SetFlightGlyph(FlightMoreButton, "􀍠", "⋯", Colors.Black, 16, animate);
        SetFlightGlyph(FollowModeButton, viewModel.FollowAircraft ? "􀋘" : "􂤜", viewModel.FollowAircraft ? "➤" : "◎",
            viewModel.FollowAircraft ? Color.FromRgb(0, 85, 255) : Colors.Black, 16, animate);
        SetFlightGlyph(MusicButton, "􀑪", "♫", flightMusicActive ? Colors.Red : Colors.Black, 16, animate);
        SetFlightGlyph(TimeThemeButton, viewModel.FollowLocalTime ? "􂱢" : "􀻞", viewModel.FollowLocalTime ? "☀" : "☼",
            viewModel.FollowLocalTime ? Color.FromRgb(255, 136, 0) : Colors.Black, 16, animate);

        var counter = viewModel.PauseCounter;
        if (PauseCounter.Text != counter)
            PauseCounter.Text = counter;
        PauseCounter.Visibility = counter.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        PauseCounter.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = counter.Length == 0 ? 36 : Math.Ceiling(16 + PauseCounter.DesiredSize.Width + 18);
        if (width == pauseButtonTarget)
            return;
        pauseButtonTarget = width;
        var previousWidth = PauseFocusButton.ActualWidth;
        PauseFocusButton.BeginAnimation(WidthProperty, null);
        PauseFocusButton.Width = width;
        if (animate && previousWidth > 0)
            PauseFocusButton.BeginAnimation(WidthProperty, new DoubleAnimation(previousWidth, width, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    private static readonly FontFamily FlightSymbolFont = new("SF Pro Text");
    private static readonly FontFamily FlightFallbackFont = new("Segoe UI Symbol");
    internal static bool HasFlightGlyph(string glyph) =>
        new Typeface(FlightSymbolFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)
            .TryGetGlyphTypeface(out var face) && face.CharacterToGlyphMap.ContainsKey(char.ConvertToUtf32(glyph, 0));

    private static void SetFlightGlyph(ContentControl button, string glyph, string fallback, Color color, double size, bool animate)
    {
        button.Tag = glyph;
        if (button.Content is TextBlock current && current.Tag as string == glyph &&
            current.Foreground is SolidColorBrush previous)
        {
            if (current.Opacity < 1 && current.Effect is not null)
            {
                current.BeginAnimation(OpacityProperty, null);
                current.Opacity = 1;
                current.Effect = null;
                current.RenderTransform = Transform.Identity;
            }
            if (previous.Color != color)
            {
                var from = previous.Color;
                previous.BeginAnimation(SolidColorBrush.ColorProperty, null);
                previous.Color = color;
                if (animate)
                    previous.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, color, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
            }
            return;
        }

        var available = HasFlightGlyph(glyph);
        var symbol = new TextBlock
        {
            Tag = glyph, Text = available ? glyph : fallback,
            FontFamily = available ? FlightSymbolFont : FlightFallbackFont,
            FontSize = size, Foreground = new SolidColorBrush(color),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        if (!animate || button.Content is not TextBlock outgoing)
        {
            button.Content = symbol;
            return;
        }

        var rotationOut = new ScaleTransform(1, 1);
        var blurOut = new System.Windows.Media.Effects.BlurEffect { Radius = 0 };
        outgoing.RenderTransform = rotationOut;
        outgoing.Effect = blurOut;
        var outTime = TimeSpan.FromMilliseconds(85);
        outgoing.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, outTime));
        blurOut.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, new DoubleAnimation(0, 4, outTime));
        var flip = new DoubleAnimation(1, 0, outTime);
        flip.Completed += (_, _) =>
        {
            if (!ReferenceEquals(button.Content, outgoing) || !Equals(button.Tag, glyph))
                return;
            button.Content = symbol;
            var duration = TimeSpan.FromMilliseconds(155);
            var transform = new ScaleTransform(1, 0);
            var blur = new System.Windows.Media.Effects.BlurEffect { Radius = 4 };
            symbol.RenderTransform = transform;
            symbol.Effect = blur;
            var reveal = new DoubleAnimation(0, 1, duration);
            reveal.Completed += (_, _) => symbol.Effect = null;
            symbol.BeginAnimation(OpacityProperty, reveal);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, duration));
            blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, new DoubleAnimation(4, 0, duration));
        };
        rotationOut.BeginAnimation(ScaleTransform.ScaleYProperty, flip);
    }

    private void RefreshFlightSky()
    {
        var hasOnlineMap = VectorMap.IsVisible && VectorMap.IsMapReady && vectorMapHandoffComplete;
        if (!viewModel.FollowLocalTime)
            SetClockInk(false);
        else if (!hasOnlineMap)
            UpdateClockBackdrop(viewModel.FlightSun.Elevation < -14 ? (byte)78 : (byte)172);
        if (!viewModel.FollowLocalTime || hasOnlineMap || viewModel.FlightSun.Elevation >= -0.83)
        {
            SetOfflineSkyVisible(false, hasOnlineMap);
            return;
        }
        var sun = viewModel.FlightSun;
        var azimuth = sun.Azimuth * Math.PI / 180;
        var x = Math.Sin(azimuth) * 0.5;
        var y = -Math.Cos(azimuth) * 0.5;
        var sky = new LinearGradientBrush
        {
            StartPoint = new Point(0.5 + x, 0.5 + y),
            EndPoint = new Point(0.5 - x, 0.5 - y)
        };
        var baseColor = (Color)ColorConverter.ConvertFromString(viewModel.Palette.Background)!;
        var lightColor = (Color)ColorConverter.ConvertFromString(viewModel.Palette.MapLand)!;
        var strength = Math.Clamp((-0.83 - sun.Elevation) / 7, 0, 1);
        sky.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(155 * strength), lightColor.R, lightColor.G, lightColor.B), 0));
        sky.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(35 * strength), baseColor.R, baseColor.G, baseColor.B), 0.52));
        sky.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(105 * strength), baseColor.R, baseColor.G, baseColor.B), 1));
        sky.Freeze();
        FlightSky.Fill = sky;
        SetOfflineSkyVisible(true, false);
    }

    private void SetOfflineSkyVisible(bool visible, bool immediate)
    {
        if (offlineSkyVisible == visible)
            return;
        offlineSkyVisible = visible;
        var from = FlightSky.Opacity;
        var to = visible ? 1d : 0d;
        FlightSky.BeginAnimation(OpacityProperty, null);
        FlightSky.Opacity = to;
        if (!immediate && !viewModel.ReducedMotion)
            FlightSky.BeginAnimation(OpacityProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    private void UpdateClockBackdrop(byte luma)
    {
        if (viewModel.FollowLocalTime)
            SetClockInk(clockUsesLightText ? luma < 126 : luma <= 104);
    }

    private void SetClockInk(bool useLightText)
    {
        if (clockUsesLightText == useLightText)
            return;
        clockUsesLightText = useLightText;
        HeaderClockTime.Foreground = HeaderClockDate.Foreground = useLightText ? Brushes.White : Brushes.Black;
    }

    private void SetBrush(string key, string color)
        => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);

    public static Airport Tokyo => FlightCatalogBridge.Airports.First(a => a.Iata == "HND");
    public static Airport Paris => FlightCatalogBridge.Airports.First(a => a.Iata == "CDG");
    public static Airport NewYork => FlightCatalogBridge.Airports.First(a => a.Iata == "JFK");
    public static Airport Singapore => FlightCatalogBridge.Airports.First(a => a.Iata == "SIN");
    public static IValueConverter PauseTextConverter { get; } = new BoolTextConverter("In focus", "Paused");
    public static IValueConverter ZeroToVisibilityConverter { get; } = new ZeroCountConverter();

    private static readonly FlightCatalog FlightCatalogBridge = new();

    private void UpdateChromeVisibility()
    {
        var focus = viewModel.Page == AppPage.Focus;
        var immersive = viewModel.IsMapImmersive;
        var sidebarExpanded = viewModel.SidebarExpanded;
        var mapVisible = (viewModel.Page != AppPage.Passport || immersive) && !viewModel.ShowSettings && !viewModel.ShowArrival;
        var usesMapGlass = UseMapGlass();
        if (!sidebarExpanded || viewModel.ShowSettings || viewModel.ShowArrival)
            CloseAirportMenu();
        SidebarSurface.Surface = Brushes.Transparent;
        SidebarSurface.Outline = new SolidColorBrush(Colors.White) { Opacity = 0.20 };
        ConfigureGlassButtons(usesMapGlass);
        ScheduleGlassUpdate();
        PassportPage.Visibility = immersive || viewModel.Page != AppPage.Passport ? Visibility.Collapsed : Visibility.Visible;
        HeaderActions.Visibility = immersive ? Visibility.Collapsed : Visibility.Visible;
        PassportTopButton.Visibility = focus ? Visibility.Collapsed : Visibility.Visible;
        FollowModeButton.Visibility = MusicButton.Visibility = focus ? Visibility.Visible : Visibility.Collapsed;
        FlightHeaderControls.Visibility = focus && !immersive ? Visibility.Visible : Visibility.Collapsed;
        FlightHeaderControls.IsHitTestVisible = focus && !immersive;
        SidebarToolbar.Visibility = !focus && !immersive ? Visibility.Visible : Visibility.Collapsed;
        UpdateSidebarBackButton();
        TrafficLights.Visibility = immersive || (focus && fullScreen) ? Visibility.Collapsed : Visibility.Visible;
        ClockPanel.Visibility = immersive ? Visibility.Collapsed : Visibility.Visible;
        ImmersiveExitButton.Visibility = immersive ? Visibility.Visible : Visibility.Collapsed;
        RenderStatsOverlay.Visibility = immersive ? Visibility.Collapsed : Visibility.Visible;
        DataSourceLabel.Visibility = immersive || focus ? Visibility.Collapsed : Visibility.Visible;
        FocusPage.IsHitTestVisible = focus && !immersive && !viewModel.ShowArrival && !viewModel.ShowSettings;
        FlightOverlay.Visibility = focus && !immersive ? Visibility.Visible : Visibility.Collapsed;
        UpdateMusicCards();
        RefreshFlightButtons();
        RefreshFlightSky();
        ClockPanel.Margin = new Thickness(sidebarExpanded ? 296 : 0, 16, 0, 0);
        AnimateTranslate(FocusPageTransform, 0, focus ? 0 : 1000);
        var maximizePad = WindowState == WindowState.Maximized ? 8.0 : 0.0;
        Sidebar.Margin = new Thickness(8 + maximizePad, 8 + maximizePad, 8, 8);
        SidebarBackButton.Margin = new Thickness(96 + maximizePad, 16, 0, 0);
        AnimateTranslate(TrafficLightsTransform, focus ? 26 : 28 + maximizePad, focus ? 28 : 28 + maximizePad);
        PositionFlightControls();
        AnimateSidebar();
        VectorMap.Visibility = mapVisible ? Visibility.Visible : Visibility.Collapsed;
        Globe.Visibility = !mapVisible || !VectorMap.IsMapReady || !vectorMapHandoffComplete ? Visibility.Visible : Visibility.Collapsed;
        if (!mapVisible)
        {
            Globe.BeginAnimation(OpacityProperty, null);
            Globe.Opacity = 1;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(AdjustHomeCardViewport));
    }

    private static void AnimateTranslate(TranslateTransform transform, double x, double y)
    {
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(transform.X, x, TimeSpan.FromMilliseconds(320)) { EasingFunction = easing });
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(transform.Y, y, TimeSpan.FromMilliseconds(320)) { EasingFunction = easing });
    }

    private void ConfigureGlassButtons(bool enabled)
    {
        SetGlassButton(PassportTopButton, enabled);
        SetGlassButton(TimeThemeButton, enabled);
        SetGlassButton(ImmersiveMapButton, enabled);
        SetGlassButton(FollowModeButton, enabled);
        SetGlassButton(MusicButton, enabled);
        SetGlassButton(EndFocusButton, enabled);
        SetGlassButton(PauseFocusButton, enabled);
        SetGlassButton(FlightMoreButton, enabled);
    }

    private static void SetGlassButton(Button button, bool enabled)
    {
        if (enabled)
        {
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
        }
        else
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
        }
    }

    private bool UseMapGlass()
    {
        var mapVisible = (viewModel.Page != AppPage.Passport || viewModel.IsMapImmersive) && !viewModel.ShowSettings && !viewModel.ShowArrival;
        return mapVisible && !viewModel.IsMapImmersive && VectorMap.IsMapReady && vectorMapHandoffComplete;
    }

    private void ScheduleGlassUpdate()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateGlassIslands));
        glassTimer.Stop();
        glassTimer.Start();
    }

    private void QueueResizeUpdate()
    {
        if (resizeUpdateQueued)
            return;
        resizeUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            resizeUpdateQueued = false;
            AdjustHomeCardViewport();
            PositionAirportMenu();
            UpdateGlassIslands();
        }));
    }

    private void UpdateGlassIslands()
    {
        var enabled = UseMapGlass();
        var sidebar = enabled ? SettledSidebarRect() : Rect.Empty;
        SidebarBackdrop.Surface = sidebar.IsEmpty ? SidebarTint : Brushes.Transparent;
        VectorMap.SidebarRect = sidebar;
        VectorMap.SidebarTransition = sidebarTransition;
        VectorMap.SidebarGlassToolbar = enabled && SidebarToolbar.IsVisible && SidebarToolbar.ActualWidth > 0
            ? new SidebarGlassToolbar(ToolbarCollapsedLeft, ToolbarExpandedLeft, 16, SidebarToolbar.ActualWidth, SidebarToolbar.ActualHeight)
            : null;
        if (!enabled || !VectorMap.IsMapReady || Root.ActualWidth <= 0)
        {
            VectorMap.GlassIslands = null;
            return;
        }
        var islands = new List<GlassIsland>();
        AddGlassIsland(islands, PassportTopButton, "passport");
        AddGlassIsland(islands, TimeThemeButton, "theme");
        AddGlassIsland(islands, ImmersiveMapButton, "fullscreen");
        AddGlassIsland(islands, FollowModeButton, "follow");
        AddGlassIsland(islands, MusicButton, "music");
        AddGlassIsland(islands, EndFocusButton, "end");
        AddGlassIsland(islands, PauseFocusButton, "pause");
        AddGlassIsland(islands, FlightMoreButton, "flight-more");
        AddGlassIsland(islands, FlightOverlay, "flight-panel", 24);
        AddGlassIsland(islands, MusicOverlay, "music-panel", 24);
        if (airportMenuTarget is not null)
            AddGlassIsland(islands, AirportMenu, "airport-picker", 24);
        if (VectorMap.GlassIslands is not { } previous || !previous.SequenceEqual(islands))
            VectorMap.GlassIslands = islands;
    }

    private Rect SettledSidebarRect()
    {
        if (Sidebar.ActualWidth < 1 || Sidebar.ActualHeight < 1 || Root.ActualWidth < 1)
            return Rect.Empty;
        var offsetX = SidebarTransform.X;
        var position = Sidebar.TransformToAncestor(Root).Transform(new Point(0, 0));
        return new Rect(position.X - offsetX, position.Y, Sidebar.ActualWidth, Sidebar.ActualHeight);
    }

    private void PositionFlightControls()
    {
        if (viewModel.Page != AppPage.Focus)
            return;
        var width = TrafficLights.ActualWidth > 0 ? TrafficLights.ActualWidth : 52;
        var left = fullScreen ? 16 : 26 + width + 16;
        if (flightControlsLeft == left)
            return;
        flightControlsLeft = left;
        if (viewModel.ReducedMotion)
        {
            FlightControlsTransform.BeginAnimation(TranslateTransform.XProperty, null);
            FlightControlsTransform.X = left;
        }
        else
            AnimateTranslate(FlightControlsTransform, left, 0);
    }

    private double ToolbarExpandedLeft => 288 - SidebarToolbar.ActualWidth;

    private void AddGlassIsland(List<GlassIsland> islands, FrameworkElement element, string key, double? radius = null)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            return;
        try
        {
            var position = element.TransformToAncestor(Root).Transform(new Point(0, 0));
            var cornerRadius = radius ?? Math.Min(element.ActualWidth, element.ActualHeight) / 2;
            islands.Add(new GlassIsland(key, Math.Round(position.X, 2), Math.Round(position.Y, 2),
                Math.Round(element.ActualWidth, 2), Math.Round(element.ActualHeight, 2), Math.Round(cornerRadius, 2),
                radius == 24 ? Rendering.ContinuousGeometry.ClipPath(element.ActualWidth, element.ActualHeight, 24) : null));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void SidebarScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateSidebarTopFade();
        if (sender == SidebarHomeScroll && PositionAirportMenu())
            ScheduleGlassUpdate();
    }

    private void AirportSelector_OpenRequested(object sender, RoutedEventArgs e)
    {
        if (sender is not AirportSelector selector)
            return;
        if (airportMenuTarget == selector)
        {
            CloseAirportMenu();
            return;
        }

        airportMenuTarget = selector;
        PositionAirportMenu();
        AirportMenu.BeginAnimation(OpacityProperty, null);
        AirportMenu.Visibility = Visibility.Visible;
        AirportMenu.IsHitTestVisible = true;
        AirportMenu.Open(selector.PlaceholderText, selector.Glyph, selector.SelectedLocation);
        ScheduleGlassUpdate();
    }

    private bool PositionAirportMenu()
    {
        if (airportMenuTarget is null)
            return false;
        var left = Sidebar.TranslatePoint(new Point(Sidebar.ActualWidth, 0), Root).X + 16;
        var top = airportMenuTarget.TranslatePoint(new Point(), Root).Y - AirportPicker.TitleHeight;
        top = Math.Clamp(top, 0, Math.Max(0, Root.ActualHeight - AirportMenu.Height));
        var margin = new Thickness(left, top, 0, 0);
        if (AirportMenu.Margin == margin)
            return false;
        AirportMenu.Margin = margin;
        return true;
    }

    private void ConfirmAirportSelection(LocationSelection? selection)
    {
        if (airportMenuTarget is { } selector)
            selector.SelectedLocation = selection;
        if (selection is not null)
            CloseAirportMenu();
    }

    private void CloseAirportMenu()
    {
        if (airportMenuTarget is null)
            return;
        airportMenuTarget = null;
        AirportMenu.CancelSearch();
        AirportMenu.IsHitTestVisible = false;
        if (AirportMenu.IsKeyboardFocusWithin)
            Keyboard.ClearFocus();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            if (airportMenuTarget is null)
            {
                AirportMenu.Visibility = Visibility.Collapsed;
                AirportMenu.BeginAnimation(OpacityProperty, null);
            }
        };
        AirportMenu.BeginAnimation(OpacityProperty, fade);
        ScheduleGlassUpdate();
    }

    private void UpdateSidebarTopFade()
    {
        if (SidebarTopFade is null)
            return;
        var active = viewModel.SidebarView == SidebarPage.Home ? SidebarHomeScroll : null;
        var opacity = active is null ? 0 : Math.Clamp(active.VerticalOffset / 12.0, 0, 1);
        SidebarTopFade.Opacity = opacity;
    }

    private const double TitleMinGap = 24;
    private const double TitlePanelGap = 16;
    private const double PanelBottomGap = 16;

    private void AdjustHomeCardViewport()
    {
        if (HomeFlightsPanel is null || SidebarHomeScroll is null || RecentFlightsTitle is null || HomeFormPanel is null)
            return;
        if (SidebarHomeScroll.ActualHeight <= 0 || RecentFlightsTitle.ActualHeight <= 0)
            return;
        try
        {
            var viewport = SidebarHomeScroll.ActualHeight;
            var formBottom = SidebarHomeScroll.Padding.Top + HomeSidebarContent.Margin.Top +
                HomeFocusTitle.ActualHeight + HomeFormPanel.Margin.Top + HomeFormPanel.ActualHeight;
            var titleHeight = RecentFlightsTitle.ActualHeight;
            var roomForCardsAndSpacer = viewport - formBottom - titleHeight - TitlePanelGap - HomeSidebarContent.Margin.Bottom;
            var contentHeight = HomeFlightsPanel.FittedHeight(roomForCardsAndSpacer - TitleMinGap, viewModel.RecentRoutes.Count);
            var spacer = Math.Max(TitleMinGap, roomForCardsAndSpacer - contentHeight);
            if (HomeFlightsPanel.Height != contentHeight)
                HomeFlightsPanel.Height = contentHeight;
            if (Math.Abs(RecentFlightsTitle.Margin.Top - spacer) > 0.01)
                RecentFlightsTitle.Margin = new Thickness(0, spacer, 0, TitlePanelGap);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private async void PresentVectorMapAsync()
    {
        await Task.Delay(180);
        if (!VectorMap.IsMapReady)
            return;
        vectorMapHandoffComplete = true;
        UpdateChromeVisibility();
    }

    private void AnimatePage()
    {
        var page = viewModel.Page switch
        {
            AppPage.Home => HomePage,
            AppPage.Focus => FocusPage,
            AppPage.Passport => PassportPage,
            _ => null
        };
        if (page is null)
            return;
        if (ReferenceEquals(page, FocusPage))
            return;
        page.Opacity = 0;
        var translate = new TranslateTransform(12, 0);
        page.RenderTransform = translate;
        var opacityAnimation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
#if DEBUG
        if (captureDebugVisuals)
            opacityAnimation.Completed += (_, _) => CaptureDebugVisual(viewModel.Page.ToString().ToLowerInvariant());
#endif
        page.BeginAnimation(OpacityProperty, opacityAnimation);
        translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void AnimateSidebarPage()
    {
        var results = viewModel.SidebarView == SidebarPage.Results;
        SidebarHomePage.IsHitTestVisible = !results;
        SidebarResultsPage.IsHitTestVisible = results;
        UpdateSidebarBackButton();
        AnimateTranslate(SidebarPagesTransform, results ? -288 : 0, 0);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            UpdateSidebarTopFade();
            AdjustHomeCardViewport();
            UpdateGlassIslands();
        }));
    }

    private void UpdateSidebarBackButton()
        => SidebarBackButton.Visibility = viewModel.SidebarExpanded && viewModel.SidebarView == SidebarPage.Results
            ? Visibility.Visible : Visibility.Collapsed;

    private void AnimateSidebar()
    {
        var expanded = viewModel.SidebarExpanded;
        var target = expanded ? 1d : 0d;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (sidebarTransition.To != target || (viewModel.ReducedMotion && renderingSidebar))
        {
            var from = sidebarTransition.ProgressAt(now);
            sidebarTransition = new SidebarGlassTransition(from, target, now,
                IsLoaded && !viewModel.ReducedMotion ? 320 : 0, SidebarTravel);
            VectorMap.SidebarTransition = sidebarTransition;
        }
        Sidebar.IsHitTestVisible = expanded;
        ApplySidebarFrame(now);
        if (!renderingSidebar && !sidebarTransition.IsFinished(now))
        {
            renderingSidebar = true;
            CompositionTarget.Rendering += RenderSidebarTransition;
        }
    }

    private void RenderSidebarTransition(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        ApplySidebarFrame(now);
        if (sidebarTransition.IsFinished(now))
        {
            renderingSidebar = false;
            CompositionTarget.Rendering -= RenderSidebarTransition;
        }
    }

    private void ApplySidebarFrame(long now)
    {
        var progress = sidebarTransition.ProgressAt(now);
        SidebarTransform.X = -SidebarTravel * (1 - progress);
        Sidebar.Opacity = progress;
        Sidebar.Visibility = progress > 0 || sidebarTransition.To > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (SidebarToolbar.ActualWidth > 0)
            SidebarToolbarTransform.X = ToolbarCollapsedLeft + (ToolbarExpandedLeft - ToolbarCollapsedLeft) * progress;
    }

    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= RenderSidebarTransition;
        StopMusicCardAnimation();
        MusicOverlay.SetTracking(false, viewModel.ReducedMotion);
        glassTimer.Stop();
        base.OnClosed(e);
    }

    private void CaptureDebugVisual(string name)
    {
#if DEBUG
        try
        {
            UpdateLayout();
            if (Root.ActualWidth < 1 || Root.ActualHeight < 1)
                return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(Root.ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(Root.ActualHeight * dpi.DpiScaleY),
                dpi.DpiScaleX, dpi.DpiScaleY, PixelFormats.Pbgra32);
            bitmap.Render(Root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(Path.GetTempPath(), $"TakeAFlight-{name}.png"));
            encoder.Save(stream);
        }
        catch (IOException)
        {
        }
#endif
    }

    private void MapContainer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (VectorMap.IsMapReady)
            return;
        Globe.ZoomBy(e.Delta);
        e.Handled = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => SetFullScreen(!fullScreen);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        viewModel.ApiKeyInput = ApiKeyBox.Password;
        viewModel.SaveSettingsCommand.Execute(null);
        ApiKeyBox.Clear();
    }

    private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        => viewModel.ApiKeyInput = ApiKeyBox.Password;

    private void HandleEscape()
    {
        if (fullScreen)
            SetFullScreen(false);
        else if (viewModel.IsMapImmersive)
            viewModel.IsMapImmersive = false;
        else if (viewModel.ShowSettings)
            viewModel.ShowSettings = false;
        else if (viewModel.ShowArrival)
            viewModel.ShowArrival = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
            (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift && e.Key == Key.A)
        {
            viewModel.CompleteNow();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            HandleEscape();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Space && viewModel.Page == AppPage.Focus && !viewModel.ShowArrival &&
            Keyboard.FocusedElement is not TextBox and not PasswordBox)
        {
            viewModel.PauseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}

public static class IconGlyphs
{
    public const string Close = "\U0010017E";
    public const string Minimize = "\U0010017D";
    public const string Maximize = "\U00100C76";
    public const string Restore = "\U0010014B";
    public const string Document = "\U0010023F";
    public const string More = "\U00100360";
    public const string Sidebar = "\U00100C31";
    public const string Chevron = "\U0010018F";
    public const string Search = "\U001002AB";
    public const string Airplane = "\U00100453";
    public const string StartFlight = "\U001002D4";
    public const string FlightSettings = "\U001008CB";
    public const string BackToSearch = "\U00100BF6";
    public const string Departure = "\U00100DF0";
    public const string Arrival = "\U00100DEF";
    public const string Swap = "\U0010012C";
    public const string Clock = "\U001032CC";
    public const string Passport = "\U00100ED2";
    public const string EnterFullscreen = "\U0010211D";
    public const string ExitFullscreen = "\U0010212C";
}

public sealed class BoolTextConverter(string falseText, string trueText) : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? trueText : falseText;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ZeroCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int count && count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
