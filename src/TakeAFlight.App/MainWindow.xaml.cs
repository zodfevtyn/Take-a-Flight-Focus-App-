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
using System.Windows.Media.Effects;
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
    private WindowState restoreWindowState = WindowState.Normal;
    private Rect restoreWindowBounds;
    private bool immersiveWindowActive;
    private bool manualMaximized;
    private Rect manualRestoreBounds;

    public MainWindow()
    {
        InitializeComponent();
        viewModel = new MainViewModel();
        viewModel.IsSidebarCollapsed = false;
        viewModel.IsMapImmersive = false;
        DataContext = viewModel;
        VectorMap.MapReady += PresentVectorMapAsync;
        VectorMap.MapFailed += _ =>
        {
            Globe.ActivateFallback();
            UpdateChromeVisibility();
        };
        VectorMap.FrameRateUpdated += fps => RenderStatsOverlay.ReportMapFrameRate(fps);
        viewModel.ReuseRouteCompleted += ScrollResultsToStart;
        SidebarPageHost.SizeChanged += (_, _) => UpdateSidebarClip();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Page))
            {
                OriginSelector.ClosePopup();
                DestinationSelector.ClosePopup();
                UpdateChromeVisibility();
                AnimatePage();
            }
            if (e.PropertyName == nameof(MainViewModel.SidebarExpanded))
                UpdateChromeVisibility();
            if (e.PropertyName == nameof(MainViewModel.IsMapImmersive))
            {
                ApplyImmersiveWindow(viewModel.IsMapImmersive);
                UpdateChromeVisibility();
            }
            if (e.PropertyName == nameof(MainViewModel.SidebarView))
                AnimateSidebarPage();
            if (e.PropertyName is nameof(MainViewModel.SearchMessage) or nameof(MainViewModel.HasSearchError) or nameof(MainViewModel.RouteChoices))
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(AdjustHomeCardViewport));
            if (e.PropertyName == nameof(MainViewModel.Palette))
                ApplyTheme();
            if (e.PropertyName == nameof(MainViewModel.ShowArrival) && viewModel.ShowArrival)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => CaptureDebugVisual("arrival")));
            if (e.PropertyName == nameof(MainViewModel.ShowSettings) && viewModel.ShowSettings)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => CaptureDebugVisual("settings")));
            if (e.PropertyName is nameof(MainViewModel.ShowArrival) or nameof(MainViewModel.ShowSettings))
                UpdateChromeVisibility();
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
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            UpdateSidebarClip();
            AdjustHomeCardViewport();
            UpdateGlassIslands();
        }));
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

    private void ApplyImmersiveWindow(bool immersive)
    {
        if (immersive && !immersiveWindowActive)
        {
            immersiveWindowActive = true;
            restoreWindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            restoreWindowBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight)
                : RestoreBounds;
            Topmost = true;
            WindowState = WindowState.Normal;
            ApplyMonitorBounds();
        }
        else if (!immersive && immersiveWindowActive)
        {
            immersiveWindowActive = false;
            Topmost = false;
            WindowState = WindowState.Normal;
            Left = restoreWindowBounds.Left;
            Top = restoreWindowBounds.Top;
            Width = restoreWindowBounds.Width;
            Height = restoreWindowBounds.Height;
            if (restoreWindowState == WindowState.Maximized)
                WindowState = WindowState.Maximized;
        }
    }

    private void ApplyMonitorBounds()
    {
        var monitor = MonitorFromWindow(new WindowInteropHelper(this).Handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;
        var dpi = VisualTreeHelper.GetDpi(this);
        Left = info.Monitor.Left / dpi.DpiScaleX;
        Top = info.Monitor.Top / dpi.DpiScaleY;
        Width = (info.Monitor.Right - info.Monitor.Left) / dpi.DpiScaleX;
        Height = (info.Monitor.Bottom - info.Monitor.Top) / dpi.DpiScaleY;
    }

    private void ToggleMaximize()
    {
        if (manualMaximized)
        {
            manualMaximized = false;
            WindowState = WindowState.Normal;
            Left = manualRestoreBounds.Left;
            Top = manualRestoreBounds.Top;
            Width = manualRestoreBounds.Width;
            Height = manualRestoreBounds.Height;
            MaximizeTraffic.Content = IconGlyphs.Maximize;
            return;
        }
        var monitor = MonitorFromWindow(new WindowInteropHelper(this).Handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;
        manualRestoreBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(this);
        WindowState = WindowState.Normal;
        Left = info.Work.Left / dpi.DpiScaleX;
        Top = info.Work.Top / dpi.DpiScaleY;
        Width = (info.Work.Right - info.Work.Left) / dpi.DpiScaleX;
        Height = (info.Work.Bottom - info.Work.Top) / dpi.DpiScaleY;
        manualMaximized = true;
        MaximizeTraffic.Content = IconGlyphs.Restore;
    }

    private void UpdateSidebarClip()
    {
        if (SidebarPageHost is null || SidebarPageHost.ActualWidth < 1 || SidebarPageHost.ActualHeight < 1)
            return;
        var clip = new RectangleGeometry(new Rect(0, 0, SidebarPageHost.ActualWidth, SidebarPageHost.ActualHeight), 24, 24);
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
        SidebarShadow.Background = new SolidColorBrush(Colors.White) { Opacity = 0.60 };
        SidebarShadow.Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Color = Colors.Black, Opacity = 0.16 };
        SidebarSurface.Background = Brushes.Transparent;
        SidebarSurface.BorderBrush = new SolidColorBrush(Colors.White) { Opacity = 0.20 };
        ConfigureGlassButtons(usesMapGlass);
        ScheduleGlassUpdate();
        PassportPage.Visibility = immersive || viewModel.Page != AppPage.Passport ? Visibility.Collapsed : Visibility.Visible;
        HeaderActions.Visibility = !focus && !immersive ? Visibility.Visible : Visibility.Collapsed;
        HeaderActions.IsHitTestVisible = !focus && !immersive;
        FlightHeaderControls.Visibility = focus && !immersive ? Visibility.Visible : Visibility.Collapsed;
        FlightHeaderControls.IsHitTestVisible = focus && !immersive;
        SidebarToolbar.Visibility = !focus && !immersive ? Visibility.Visible : Visibility.Collapsed;
        SidebarBackButton.Visibility = !focus && !immersive && viewModel.SidebarView == SidebarPage.Results ? Visibility.Visible : Visibility.Collapsed;
        TrafficLights.Visibility = immersive ? Visibility.Collapsed : Visibility.Visible;
        ImmersiveExitButton.Visibility = immersive ? Visibility.Visible : Visibility.Collapsed;
        RenderStatsOverlay.Visibility = immersive ? Visibility.Collapsed : Visibility.Visible;
        DataSourceLabel.Visibility = immersive || focus ? Visibility.Collapsed : Visibility.Visible;
        FocusPage.IsHitTestVisible = focus;
        ClockPanel.Margin = new Thickness(sidebarExpanded ? 296 : 0, 16, 0, 0);
        AnimateTranslate(HeaderActionsTransform, focus || immersive ? 220 : 0, 0);
        AnimateTranslate(FlightHeaderControlsTransform, focus && !immersive ? 0 : 220, 0);
        AnimateTranslate(FocusPageTransform, 0, focus ? 0 : 1000);
        var maximizePad = WindowState == WindowState.Maximized ? 8.0 : 0.0;
        Sidebar.Margin = new Thickness(8 + maximizePad, 8 + maximizePad, 8, 8);
        AnimateTranslate(SidebarToolbarTransform, sidebarExpanded ? 200 : 96, 16);
        AnimateTranslate(TrafficLightsTransform, 28 + maximizePad, 28 + maximizePad);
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
        SetGlassButton(PauseFocusButton, enabled);
        SetGlassButton(EndFocusButton, enabled);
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

    private void UpdateGlassIslands()
    {
        var enabled = UseMapGlass();
        var toolbarIsland = enabled && !viewModel.SidebarExpanded && viewModel.Page != AppPage.Focus;
        SetSidebarToolbarGlass(toolbarIsland);
        VectorMap.SidebarRect = SettledSidebarRect();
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
        AddGlassIsland(islands, PauseFocusButton, "pause");
        AddGlassIsland(islands, EndFocusButton, "end");
        if (toolbarIsland)
            AddGlassIsland(islands, SidebarToolbar, "sidebar-tools", 18);
        VectorMap.GlassIslands = islands;
    }

    private Rect SettledSidebarRect()
    {
        if (Sidebar.ActualWidth < 1 || Sidebar.ActualHeight < 1 || Root.ActualWidth < 1)
            return Rect.Empty;
        var offsetX = Sidebar.RenderTransform is TranslateTransform translate ? translate.X : 0;
        var position = Sidebar.TransformToAncestor(Root).Transform(new Point(0, 0));
        return new Rect(position.X - offsetX, position.Y, Sidebar.ActualWidth, Sidebar.ActualHeight);
    }

    private void SetSidebarToolbarGlass(bool glass)
    {
        SidebarToolbarSurface.Surface = glass ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        SidebarToolbarOutline.Outline = glass ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(0x33, 0x88, 0x88, 0x88));
    }

    private void AddGlassIsland(List<GlassIsland> islands, FrameworkElement element, string key, double? radius = null)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            return;
        try
        {
            var position = element.TransformToAncestor(Root).Transform(new Point(0, 0));
            var cornerRadius = radius ?? Math.Min(element.ActualWidth, element.ActualHeight) / 2;
            islands.Add(new GlassIsland(key, Math.Round(position.X, 2), Math.Round(position.Y, 2),
                Math.Round(element.ActualWidth, 2), Math.Round(element.ActualHeight, 2), Math.Round(cornerRadius, 2)));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private async void ScrollResultsToStart()
    {
        await Task.Delay(380);
        SidebarResultsScroll?.ScrollToEnd();
    }

    private void SidebarScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        => UpdateSidebarTopFade();

    private void UpdateSidebarTopFade()
    {
        if (SidebarTopFade is null)
            return;
        var active = viewModel.SidebarView == SidebarPage.Results ? SidebarResultsScroll : SidebarHomeScroll;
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
            var formBottom = HomeFormPanel.TranslatePoint(new Point(0, HomeFormPanel.ActualHeight), SidebarHomeScroll).Y + SidebarHomeScroll.VerticalOffset;
            var titleHeight = RecentFlightsTitle.ActualHeight;
            var count = HomeFlightsPanel.ItemsSource is System.Collections.ICollection collection ? collection.Count : 0;
            var available = viewport - formBottom - TitleMinGap - titleHeight - TitlePanelGap - PanelBottomGap;
            var contentHeight = count > 0 ? RecentFlightsPanel.FittedHeight(available, count) : RecentFlightsPanel.MinimumHeight;
            var spacer = Math.Max(TitleMinGap, viewport - formBottom - titleHeight - contentHeight - TitlePanelGap - PanelBottomGap);
            if (available > 0 && ActualHeight > 0)
            {
                var required = Math.Ceiling(ActualHeight - available + RecentFlightsPanel.MinimumHeight);
                if (required > MinHeight && required <= 1000)
                    MinHeight = required;
            }
            if (Math.Abs(HomeFlightsPanel.Height - contentHeight) > 0.5)
                HomeFlightsPanel.Height = contentHeight;
            if (Math.Abs(RecentFlightsTitle.Margin.Top - spacer) > 0.5)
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
        {
            AnimateSidebar();
            return;
        }
        page.Opacity = 0;
        var translate = new TranslateTransform(12, 0);
        page.RenderTransform = translate;
        var opacityAnimation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
#if DEBUG
        opacityAnimation.Completed += (_, _) => CaptureDebugVisual(viewModel.Page.ToString().ToLowerInvariant());
#endif
        page.BeginAnimation(OpacityProperty, opacityAnimation);
        translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        AnimateSidebar();
    }

    private void AnimateSidebarPage()
    {
        var results = viewModel.SidebarView == SidebarPage.Results;
        SidebarHomePage.IsHitTestVisible = !results;
        SidebarResultsPage.IsHitTestVisible = results;
        SidebarBackButton.Visibility = viewModel.Page != AppPage.Focus && !viewModel.IsMapImmersive && results
            ? Visibility.Visible
            : Visibility.Collapsed;
        AnimateTranslate(SidebarPagesTransform, results ? -288 : 0, 0);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            UpdateSidebarTopFade();
            AdjustHomeCardViewport();
            UpdateGlassIslands();
        }));
    }

    private void AnimateSidebar()
    {
        var expanded = viewModel.SidebarExpanded;
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        if (Sidebar.RenderTransform is not TranslateTransform translate)
        {
            translate = new TranslateTransform();
            Sidebar.RenderTransform = translate;
        }
        if (expanded)
            Sidebar.Visibility = Visibility.Visible;
        var opacity = new DoubleAnimation(Sidebar.Opacity, expanded ? 1d : 0d, TimeSpan.FromMilliseconds(240)) { EasingFunction = easing };
        if (!expanded)
        {
            opacity.Completed += (_, _) =>
            {
                if (!viewModel.SidebarExpanded)
                    Sidebar.Visibility = Visibility.Collapsed;
            };
        }
        Sidebar.BeginAnimation(OpacityProperty, opacity);
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(translate.X, expanded ? 0d : -320d, TimeSpan.FromMilliseconds(320)) { EasingFunction = easing });
        Sidebar.IsHitTestVisible = expanded;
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

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        viewModel.ApiKeyInput = ApiKeyBox.Password;
        viewModel.SaveSettingsCommand.Execute(null);
        ApiKeyBox.Clear();
    }

    private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        => viewModel.ApiKeyInput = ApiKeyBox.Password;

    private void TimeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (var character in e.Text)
        {
            if (!char.IsDigit(character) && character != ':')
            {
                e.Handled = true;
                break;
            }
        }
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
            if (viewModel.IsMapImmersive)
                viewModel.IsMapImmersive = false;
            else if (viewModel.ShowSettings)
                viewModel.ShowSettings = false;
            else if (viewModel.ShowArrival)
                viewModel.ShowArrival = false;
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
