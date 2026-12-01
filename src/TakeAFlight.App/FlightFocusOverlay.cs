using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TakeAFlight.App.Models;
using TakeAFlight.App.Rendering;
using TakeAFlight.App.Services;
using TakeAFlight.App.ViewModels;

namespace TakeAFlight.App;

public sealed class FlightFocusOverlay : Canvas
{
    private static readonly FontFamily ProFamily = new("SF Pro Display, SF Pro Text, Segoe UI Variable, Segoe UI");
    private static readonly FontFamily MonoFamily = new("SF Mono, Consolas");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly Dictionary<string, Brush> BrushCache = [];
    private MainViewModel? viewModel;

    public FlightFocusOverlay()
    {
        Background = Brushes.Transparent;
        IsHitTestVisible = true;
        DataContextChanged += (_, _) => BindViewModel();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (DataContext is not MainViewModel model || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        viewModel = model;
        var palette = model.Palette;
        var cardWidth = Math.Min(720, ActualWidth - 48);
        var cardHeight = 174d;
        var left = (ActualWidth - cardWidth) / 2;
        var top = ActualHeight - cardHeight - 24;
        var card = new Rect(left, top, cardWidth, cardHeight);
        var radius = Math.Min(28, cardHeight / 2);
        var geometry = ContinuousGeometry.Create(card.Width, card.Height, radius).Clone();
        geometry.Transform = new TranslateTransform(card.X, card.Y);
        geometry.Freeze();
        var shadowColor = palette.IsDark ? "#08050E" : "#40535C";
        drawingContext.DrawGeometry(Brush(shadowColor, 13), null, OffsetGeometry(card, 0, 8, radius));
        drawingContext.DrawGeometry(Brush(shadowColor, 20), null, OffsetGeometry(card, 0, 3, radius));
        drawingContext.DrawGeometry(Brush(palette.Panel), null, geometry);
        ContinuousGeometry.DrawInsideOutline(drawingContext, geometry, Brush(palette.Border), 1);

        if (cardWidth < 560)
            return;

        var flight = model.SelectedFlight;
        if (flight is null)
            return;

        var accent = Brush(palette.Accent);
        var text = Brush(palette.Text);
        var muted = Brush(palette.Muted);
        var gold = Brush(palette.Gold);
        var progress = Math.Clamp(model.Progress, 0, 1);

        DrawText(drawingContext, IconGlyphs.Airplane, left + 22, top + 19, 19, accent, false, FontWeights.Normal);
        var aircraft = flight.AircraftDisplayName;
        var flightLabel = aircraft.Length == 0 ? flight.FlightNumber : $"{aircraft} · {flight.FlightNumber}";
        DrawText(drawingContext, flightLabel, left + 49, top + 22, 14, text);
        DrawText(drawingContext, model.RemainingLabel, left + cardWidth / 2, top + 16, 39, text, true, FontWeights.Light, TextAlignment.Center);
        DrawText(drawingContext, $"{model.FocusMinutes} min focus", left + cardWidth / 2, top + 62, 10, muted, false, FontWeights.Normal, TextAlignment.Center);
        DrawText(drawingContext, RouteDistance.Format(model.CurrentSession?.DistanceKm ?? flight.DistanceKm), left + cardWidth - 22, top + 21, 20, text, true, FontWeights.Normal, TextAlignment.Right);
        DrawText(drawingContext, $"{palette.Phase} · {model.FlightLocalTimeLabel}", left + cardWidth - 22, top + 52, 10, accent, false, FontWeights.Normal, TextAlignment.Right);

        DrawText(drawingContext, flight.Route.Origin, left + 22, top + 82, 23, accent, true, FontWeights.SemiBold);
        DrawText(drawingContext, model.OriginCity, left + 22, top + 111, 10, muted);
        DrawText(drawingContext, flight.Route.Destination, left + cardWidth - 22, top + 82, 23, gold, true, FontWeights.SemiBold, TextAlignment.Right);
        DrawText(drawingContext, model.DestinationCity, left + cardWidth - 22, top + 111, 10, muted, false, FontWeights.Normal, TextAlignment.Right);

        var lineLeft = left + 22;
        var lineRight = left + cardWidth - 22;
        var lineY = top + 136;
        drawingContext.DrawLine(new Pen(Brush(palette.Border), 3), new Point(lineLeft, lineY), new Point(lineRight, lineY));
        if (progress > 0)
            drawingContext.DrawLine(new Pen(accent, 3), new Point(lineLeft, lineY), new Point(lineLeft + (lineRight - lineLeft) * progress, lineY));

        var planeX = lineLeft + (lineRight - lineLeft) * progress;
        drawingContext.DrawEllipse(Brush(palette.Panel), new Pen(accent, 1.5), new Point(planeX, lineY), 13, 13);
        DrawText(drawingContext, IconGlyphs.Airplane, planeX, lineY, 15, accent, false, FontWeights.Normal, TextAlignment.Center, true);

        DrawText(drawingContext, ClockLabel(flight.Departure), lineLeft, top + 150, 9, muted);
        DrawText(drawingContext, model.ProgressPercent, left + cardWidth / 2, top + 150, 9, muted, false, FontWeights.Normal, TextAlignment.Center);
        DrawText(drawingContext, ClockLabel(flight.Arrival), lineRight, top + 150, 9, muted, false, FontWeights.Normal, TextAlignment.Right);
    }

    private static Geometry OffsetGeometry(Rect rect, double x, double y, double radius)
    {
        var geometry = ContinuousGeometry.Create(rect.Width, rect.Height, radius).Clone();
        geometry.Transform = new TranslateTransform(rect.X + x, rect.Y + y);
        geometry.Freeze();
        return geometry;
    }

    private static string ClockLabel(TimeSpan time)
        => DateTime.Today.Add(time).ToString("h:mmtt", English).ToUpperInvariant();

    private void DrawText(DrawingContext context, string text, double x, double y, double size,
        Brush foreground, bool mono = false, FontWeight? weight = null,
        TextAlignment alignment = TextAlignment.Left, bool centeredVertically = false)
    {
        var formatted = new FormattedText(text, English, FlowDirection.LeftToRight,
            new Typeface(mono ? MonoFamily : ProFamily, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal),
            size, foreground, VisualTreeHelper.GetDpi(this).DpiScaleY)
        {
            TextAlignment = alignment
        };
        var left = alignment switch
        {
            TextAlignment.Center => x - formatted.Width / 2,
            TextAlignment.Right => x - formatted.Width,
            _ => x
        };
        var top = centeredVertically ? y - formatted.Height / 2 : y;
        context.DrawText(formatted, new Point(left, top));
    }

    private static Brush Brush(string color, byte alpha = 255)
    {
        var key = $"{color}:{alpha}";
        if (BrushCache.TryGetValue(key, out var cached))
            return cached;
        var parsed = (Color)ColorConverter.ConvertFromString(color)!;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, parsed.R, parsed.G, parsed.B));
        brush.Freeze();
        BrushCache[key] = brush;
        return brush;
    }

    private void BindViewModel()
    {
        if (viewModel is not null)
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        viewModel = DataContext as MainViewModel;
        if (viewModel is not null)
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        InvalidateVisual();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.RemainingLabel) or nameof(MainViewModel.Progress) or
            nameof(MainViewModel.ProgressPercent) or nameof(MainViewModel.IsPaused) or
            nameof(MainViewModel.Palette) or nameof(MainViewModel.ThemePhaseLabel) or
            nameof(MainViewModel.FlightLocalTimeLabel) or nameof(MainViewModel.SelectedFlight) or
            nameof(MainViewModel.CurrentSession) or nameof(MainViewModel.OriginCity) or
            nameof(MainViewModel.DestinationCity))
        {
            InvalidateVisual();
        }
    }
}
