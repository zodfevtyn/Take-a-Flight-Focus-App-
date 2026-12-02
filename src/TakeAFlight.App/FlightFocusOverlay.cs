using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TakeAFlight.App.Models;
using TakeAFlight.App.ViewModels;

namespace TakeAFlight.App;

public sealed partial class FlightFocusOverlay : UserControl
{
    private MainViewModel? model;
    private int shownMinutes = -1;
    private FlightOption? lastFlight;
    private double clockLeft;
    private double catchUpLeft;
    private double zoneWidth;
    private readonly TranslateTransform planeCutoutOffset = new();
    private static readonly Size Unconstrained = new(double.PositiveInfinity, double.PositiveInfinity);

    public FlightFocusOverlay()
    {
        InitializeComponent();
        if (!MainWindow.HasFlightGlyph(IconGlyphs.Airplane))
        {
            Plane.Text = "✈";
            Plane.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol");
        }
        Loaded += (_, _) => Bind();
        Unloaded += (_, _) => Unbind();
        DataContextChanged += (_, _) => { if (IsLoaded) Bind(); };
        Track.SizeChanged += (_, _) => { UpdateTrackCutout(); Refresh(); };
        Plane.SizeChanged += (_, _) => UpdateTrackCutout();
        Departure.SizeChanged += (_, _) => Refresh();
        Arrival.SizeChanged += (_, _) => Refresh();
    }

    private void Unbind()
    {
        if (model is not null)
            model.PropertyChanged -= ModelChanged;
        model = null;
    }

    private void Bind()
    {
        Unbind();
        model = DataContext as MainViewModel;
        if (model is not null)
            model.PropertyChanged += ModelChanged;
        Refresh();
    }

    private void ModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Progress) or nameof(MainViewModel.SelectedFlight) or nameof(MainViewModel.CurrentSession))
            Refresh();
    }

    private void Refresh()
    {
        if (model?.SelectedFlight is not { } flight)
            return;
        var x = Track.ActualWidth * model.Progress;
        ProgressFill.Width = x;
        var planeLeft = x - Plane.Width / 2;
        Canvas.SetLeft(Plane, planeLeft);
        planeCutoutOffset.X = planeLeft;

        var initial = !ReferenceEquals(lastFlight, flight) || model.Progress == 0;
        if (initial)
        {
            lastFlight = flight;
            catchUpLeft = 0;
        }
        var flightClock = model.SimulatedFlightClock;
        var clock = flightClock?.Local.ToString("h:mmtt", CultureInfo.GetCultureInfo("en-US")) ?? flight.DepartureCardLabel;
        if (FlightClock.Text != clock)
        {
            FlightClock.Text = clock;
            FlightClock.Measure(Unconstrained);
        }
        var hours = flightClock?.OffsetChange.TotalHours ?? 0;
        var zone = Math.Abs(hours) < 0.01 ? "" : hours.ToString("+0.##;-0.##", CultureInfo.InvariantCulture);
        var changedZone = CurrentZone.Text != zone;
        var animate = changedZone && !initial && !model.ReducedMotion;
        var oldWidth = zoneWidth;
        if (changedZone)
        {
            PreviousZone.Text = animate ? CurrentZone.Text : "";
            CurrentZone.Text = zone;
            CurrentZone.Measure(Unconstrained);
            zoneWidth = zone.Length == 0 ? 0 : CurrentZone.DesiredSize.Width + 8;
            ClockZone.Width = Math.Max(zoneWidth, oldWidth) - (Math.Max(zoneWidth, oldWidth) > 0 ? 8 : 0);
            if (!initial)
                catchUpLeft = Math.Max(0, clockLeft + zoneWidth - oldWidth);
            RollZone(animate);
        }
        var baseLeft = Departure.ActualWidth + 16;
        var max = Math.Max(baseLeft + zoneWidth, Times.ActualWidth - Arrival.ActualWidth - 16 - FlightClock.DesiredSize.Width);
        var left = Math.Clamp(Math.Max(x, catchUpLeft), baseLeft + zoneWidth, max);
        Canvas.SetLeft(ClockZone, left - (zoneWidth > 0 ? zoneWidth : oldWidth));
        Canvas.SetLeft(FlightClock, left);
        if (animate)
        {
            var transform = (TranslateTransform)FlightClock.RenderTransform;
            transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(clockLeft - left, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
        }
        clockLeft = left;

        var minutes = model.CurrentSession is { } session
            ? model.Progress >= 1 ? session.FocusMinutes : (int)model.ActiveFlightElapsed.TotalMinutes
            : 0;
        if (shownMinutes == minutes)
            return;
        shownMinutes = minutes;
        Elapsed.Inlines.Clear();
        if (minutes >= 60)
        {
            Elapsed.Inlines.Add(new Run((minutes / 60).ToString()) { FontSize = 14 });
            Elapsed.Inlines.Add(new Run(" HR ") { FontSize = 10 });
        }
        Elapsed.Inlines.Add(new Run((minutes % 60).ToString()) { FontSize = 14 });
        Elapsed.Inlines.Add(new Run(" MIN") { FontSize = 10 });
    }

    private void UpdateTrackCutout()
    {
        var glyph = Plane.CreateGlyphGeometry();
        if (glyph is null || Track.ActualWidth <= 0 || Track.ActualHeight <= 0)
        {
            TrackPaint.Clip = null;
            return;
        }

        var outline = glyph.GetWidenedPathGeometry(new Pen(Brushes.Black, 3) { LineJoin = PenLineJoin.Round });
        var footprint = new CombinedGeometry(GeometryCombineMode.Union, glyph, outline);
        footprint.Freeze();
        planeCutoutOffset.Y = Canvas.GetTop(Plane);
        var movingFootprint = new GeometryGroup { Children = { footprint }, Transform = planeCutoutOffset };
        TrackPaint.Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(Track.RenderSize)), movingFootprint);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateTrackCutout();
    }

    private void RollZone(bool animate)
    {
        var previous = (TranslateTransform)PreviousZone.RenderTransform;
        var current = (TranslateTransform)CurrentZone.RenderTransform;
        previous.BeginAnimation(TranslateTransform.YProperty, null);
        current.BeginAnimation(TranslateTransform.YProperty, null);
        if (!animate)
            return;
        var duration = TimeSpan.FromMilliseconds(180);
        var outgoing = new DoubleAnimation(0, -16, duration);
        outgoing.Completed += (_, _) =>
        {
            PreviousZone.Text = "";
            ClockZone.Width = Math.Max(0, zoneWidth - 8);
        };
        previous.BeginAnimation(TranslateTransform.YProperty, outgoing);
        current.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, duration));
    }
}
