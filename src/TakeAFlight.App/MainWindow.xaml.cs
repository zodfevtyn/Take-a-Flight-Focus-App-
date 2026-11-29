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
    private bool vectorMapHandoffComplete;

    public MainWindow()
    {
        InitializeComponent();
        viewModel = new MainViewModel();
        DataContext = viewModel;
        VectorMap.MapReady += PresentVectorMapAsync;
        VectorMap.MapFailed += _ =>
        {
            Globe.ActivateFallback();
            UpdateChromeVisibility();
        };
        Root.SizeChanged += (_, _) => DataModeBadge.Visibility = Root.ActualWidth < 1200 ? Visibility.Collapsed : Visibility.Visible;
        DataModeBadge.Visibility = Root.ActualWidth < 1200 ? Visibility.Collapsed : Visibility.Visible;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Page))
            {
                OriginSelector.ClosePopup();
                DestinationSelector.ClosePopup();
                UpdateChromeVisibility();
                AnimatePage();
            }
            if (e.PropertyName == nameof(MainViewModel.SelectedFlight) && viewModel.SelectedFlight is not null)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => StartFocusButton.BringIntoView()));
            if (e.PropertyName == nameof(MainViewModel.Palette))
                ApplyTheme();
            if (e.PropertyName == nameof(MainViewModel.ShowArrival) && viewModel.ShowArrival)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => CaptureDebugVisual("arrival")));
            if (e.PropertyName == nameof(MainViewModel.ShowSettings) && viewModel.ShowSettings)
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => CaptureDebugVisual("settings")));
            if (e.PropertyName is nameof(MainViewModel.ShowArrival) or nameof(MainViewModel.ShowSettings))
                UpdateChromeVisibility();
        };
        ApplyTheme();
        AnimatePage();
        UpdateChromeVisibility();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var cornerPreference = 2;
        DwmSetWindowAttribute(handle, 33, ref cornerPreference, sizeof(int));
        var borderColor = unchecked((int)0xFFFFFFFF);
        DwmSetWindowAttribute(handle, 34, ref borderColor, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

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
        var mapVisible = viewModel.Page != AppPage.Passport && !viewModel.ShowSettings && !viewModel.ShowArrival;
        HeaderActions.IsHitTestVisible = !focus;
        FlightHeaderControls.IsHitTestVisible = focus;
        FocusPage.IsHitTestVisible = focus;
        AnimateTranslate(HeaderActionsTransform, focus ? 220 : 0, 0);
        AnimateTranslate(FlightHeaderControlsTransform, focus ? 0 : 220, 0);
        AnimateTranslate(FocusPageTransform, 0, focus ? 0 : 1000);
        VectorMap.Visibility = mapVisible ? Visibility.Visible : Visibility.Collapsed;
        Globe.Visibility = !mapVisible || !VectorMap.IsMapReady || !vectorMapHandoffComplete ? Visibility.Visible : Visibility.Collapsed;
        if (!mapVisible)
        {
            Globe.BeginAnimation(OpacityProperty, null);
            Globe.Opacity = 1;
        }
    }

    private static void AnimateTranslate(TranslateTransform transform, double x, double y)
    {
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(transform.X, x, TimeSpan.FromMilliseconds(320)) { EasingFunction = easing });
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(transform.Y, y, TimeSpan.FromMilliseconds(320)) { EasingFunction = easing });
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

    private void AnimateSidebar()
    {
        var expanded = viewModel.Page != AppPage.Focus;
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
                if (viewModel.Page == AppPage.Focus)
                    Sidebar.Visibility = Visibility.Collapsed;
            };
        }
        Sidebar.BeginAnimation(OpacityProperty, opacity);
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(translate.X, expanded ? 0d : -380d, TimeSpan.FromMilliseconds(320)) { EasingFunction = easing });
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

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        MaximizeTraffic.Content = WindowState == WindowState.Maximized ? IconGlyphs.Restore : IconGlyphs.Maximize;
    }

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
            if (viewModel.ShowSettings)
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
    public const string Chevron = "\U0010018F";
    public const string Search = "\U001002AB";
    public const string Airplane = "\U00100453";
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
