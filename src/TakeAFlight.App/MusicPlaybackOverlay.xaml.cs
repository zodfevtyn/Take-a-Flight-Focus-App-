using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TakeAFlight.App.Rendering;
using TakeAFlight.App.Services;

namespace TakeAFlight.App;

public sealed partial class MusicPlaybackOverlay : UserControl
{
    private static readonly FontFamily SymbolFont = new("SF Pro Text");
    private static readonly FontFamily FallbackFont = new("Segoe UI Symbol");
    private readonly SystemMediaPlayback playback;
    private readonly DispatcherTimer progressTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private bool monitoring;
    private bool reducedMotion;
    private bool controlsShown;
    private bool keyboardControls;

    public MusicPlaybackOverlay()
    {
        InitializeComponent();
        playback = new SystemMediaPlayback(Dispatcher);
        playback.Changed += RefreshPlayback;
        progressTimer.Tick += (_, _) => RefreshProgress();
        Track.SizeChanged += (_, _) => LayoutProgressTrack();
        Cover.SizeChanged += (_, _) => CoverClip.Rect = new Rect(Cover.RenderSize);
        Artwork.SizeChanged += (_, _) => ArtworkClip.Rect = new Rect(Artwork.RenderSize);
        MouseEnter += (_, _) => UpdateHover();
        MouseLeave += (_, _) => UpdateHover();
        IsKeyboardFocusWithinChanged += (_, _) =>
        {
            keyboardControls = IsKeyboardFocusWithin && !IsMouseOver;
            UpdateHover();
        };
        PreviewKeyDown += (_, _) => { keyboardControls = true; UpdateHover(); };
        Unloaded += (_, _) => SetTracking(false, reducedMotion);
        SetGlyph(Previous, "􀊊", "⏮", 20);
        SetGlyph(Next, "􀊌", "⏭", 20);
        RefreshPlayback();
    }

    public void SetTracking(bool active, bool reduceMotion)
    {
        if (reducedMotion != reduceMotion)
        {
            reducedMotion = reduceMotion;
            Song.ReducedMotion = Artist.ReducedMotion = reducedMotion;
            UpdateHover(force: true);
        }
        if (monitoring == active)
            return;
        monitoring = active;
        playback.SetActive(active);
        RefreshPlayback();
        UpdateHover();
    }

    private void UpdateHover(bool force = false)
    {
        var show = monitoring && (IsMouseOver || keyboardControls);
        if (show == controlsShown && !force) return;
        controlsShown = show;
        var duration = reducedMotion || !IsVisible ? TimeSpan.Zero : TimeSpan.FromMilliseconds(230);
        Animate(Cover, WidthProperty, show ? 42 : 60, duration);
        Animate(Cover, HeightProperty, show ? 42 : 60, duration);
        Animate(Song, System.Windows.Documents.TextElement.FontSizeProperty, show ? 14 : 16, duration);
        AnimateMargin(Metadata, new Thickness(show ? 84 : 112, Cover.Margin.Top, 26, 0), duration);
        AnimateMargin(Artist, new Thickness(0, show ? 0 : 4, 0, 0), duration);
        Transport.IsHitTestVisible = show;
        if (show) Transport.Visibility = Visibility.Visible;
        Animate(Transport, OpacityProperty, show ? 1 : 0, duration, () =>
        {
            if (!controlsShown) Transport.Visibility = Visibility.Hidden;
        });
    }

    private static void Animate(UIElement element, DependencyProperty property, double to, TimeSpan duration, Action? completed = null)
    {
        var from = (double)element.GetValue(property);
        element.BeginAnimation(property, null);
        element.SetValue(property, to);
        if (duration == TimeSpan.Zero || from == to)
        {
            completed?.Invoke();
            return;
        }
        var animation = new DoubleAnimation(from, to, duration) { EasingFunction = Ease(), FillBehavior = FillBehavior.Stop };
        if (completed is not null) animation.Completed += (_, _) => completed();
        element.BeginAnimation(property, animation);
    }

    private static void AnimateMargin(FrameworkElement element, Thickness to, TimeSpan duration)
    {
        var from = element.Margin;
        element.BeginAnimation(MarginProperty, null);
        element.Margin = to;
        if (duration > TimeSpan.Zero && from != to)
            element.BeginAnimation(MarginProperty, new ThicknessAnimation(from, to, duration) { EasingFunction = Ease(), FillBehavior = FillBehavior.Stop });
    }

    private static CubicEase Ease() => new() { EasingMode = EasingMode.EaseInOut };

    private void RefreshPlayback()
    {
        var hasTrack = monitoring && playback.Title.Length > 0;
        Song.Text = hasTrack ? playback.Title : "No Playing";
        Artist.Text = hasTrack ? playback.Artist : string.Empty;
        Artist.Visibility = Artist.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Artwork.Source = hasTrack ? playback.Artwork : null;
        var playing = hasTrack && playback.IsPlaying;
        var label = playing ? "Pause" : "Play";
        SetGlyph(PlayPause, playing ? "􀊆" : "􀊄", playing ? "⏸" : "▶", 26);
        AutomationProperties.SetName(PlayPause, label);
        PlayPause.ToolTip = label;
        PlayPause.IsEnabled = hasTrack && playback.CanToggle;
        Previous.IsEnabled = hasTrack && playback.CanPrevious;
        Next.IsEnabled = hasTrack && playback.CanNext;
        RefreshProgress();
        progressTimer.IsEnabled = playing && playback.GetProgress() is not null;
    }

    private void RefreshProgress()
    {
        if (!monitoring || playback.GetProgress() is not { } progress)
        {
            Elapsed.Text = Remaining.Text = "--:--";
            ProgressReveal.X = 0;
            return;
        }
        var elapsed = FormatTime(Math.Floor(progress.Position));
        var remaining = "−" + FormatTime(Math.Ceiling(progress.Duration - progress.Position));
        if (Elapsed.Text != elapsed) Elapsed.Text = elapsed;
        if (Remaining.Text != remaining) Remaining.Text = remaining;
        ProgressReveal.X = Track.ActualWidth * (progress.Position / progress.Duration);
    }

    private void LayoutProgressTrack()
    {
        ProgressWindow.Clip = ContinuousGeometry.Create(Track.ActualWidth, Track.ActualHeight, 3);
        ProgressFill.Width = Track.ActualWidth + Track.ActualHeight;
        ProgressFill.Height = Track.ActualHeight;
        Canvas.SetLeft(ProgressFill, -ProgressFill.Width);
        RefreshProgress();
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }

    private static void SetGlyph(Button button, string glyph, string fallback, double size)
    {
        if (button.Tag as string == glyph) return;
        button.Tag = glyph;
        var available = MainWindow.HasFlightGlyph(glyph);
        button.Content = new TextBlock { Text = available ? glyph : fallback, FontFamily = available ? SymbolFont : FallbackFont, FontSize = size };
    }

    private async void Previous_Click(object sender, RoutedEventArgs e) => await playback.PreviousAsync();
    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await playback.ToggleAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await playback.NextAsync();
}
