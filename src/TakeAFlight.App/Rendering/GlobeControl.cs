using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using TakeAFlight.App.Models;
using TakeAFlight.App.Rendering;

namespace TakeAFlight.App;

public sealed class GlobeControl : SKElement
{
    private readonly Stopwatch clock = new();
    private readonly Services.FlightCatalog catalog = new();
    private IReadOnlyList<LandPolygon> land = [];
    private IReadOnlyList<AmbientVisual> ambient = [];
    private Vec3[] selectedRoute = [];
    private FlightOption? rebuiltFlight;
    private double currentLongitude = 110;
    private double currentLatitude = 20;
    private double targetLongitude = 110;
    private double targetLatitude = 20;
    private float currentZoom = 0.42f;
    private float targetZoom = 0.42f;
    private float globeBlend = 1f;
    private double lastFrameSeconds;
    private double lastInvalidation;
    private double lastInteraction = -10;
    private bool isDragging;
    private bool routeFitActive;
    private Point lastPointer;

    public GlobeControl()
    {
        IgnorePixelScaling = false;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        Loaded += (_, _) =>
        {
            LoadAssets();
            CompositionTarget.Rendering += OnRendering;
            clock.Start();
        };
        Unloaded += (_, _) =>
        {
            CompositionTarget.Rendering -= OnRendering;
            clock.Stop();
        };
        SizeChanged += (_, _) =>
        {
            if (routeFitActive)
                UpdateSelectedCamera();
        };
    }

    public static readonly DependencyProperty SelectedFlightProperty = DependencyProperty.Register(nameof(SelectedFlight), typeof(FlightOption), typeof(GlobeControl), new PropertyMetadata(null, OnVisualPropertyChanged));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(GlobeControl), new PropertyMetadata(0d, OnVisualPropertyChanged));
    public static readonly DependencyProperty IsFocusModeProperty = DependencyProperty.Register(nameof(IsFocusMode), typeof(bool), typeof(GlobeControl), new PropertyMetadata(false, OnVisualPropertyChanged));
    public static readonly DependencyProperty SidebarExpandedProperty = DependencyProperty.Register(nameof(SidebarExpanded), typeof(bool), typeof(GlobeControl), new PropertyMetadata(true, (d, _) => ((GlobeControl)d).InvalidateVisual()));
    public static readonly DependencyProperty FollowAircraftProperty = DependencyProperty.Register(nameof(FollowAircraft), typeof(bool), typeof(GlobeControl), new PropertyMetadata(false, OnVisualPropertyChanged));
    public static readonly DependencyProperty ReducedMotionProperty = DependencyProperty.Register(nameof(ReducedMotion), typeof(bool), typeof(GlobeControl), new PropertyMetadata(false, OnVisualPropertyChanged));
    public static readonly DependencyProperty AmbientFlightsProperty = DependencyProperty.Register(nameof(AmbientFlights), typeof(IReadOnlyList<GlobeRoute>), typeof(GlobeControl), new PropertyMetadata(null, OnVisualPropertyChanged));
    public static readonly DependencyProperty IsVectorMapPendingProperty = DependencyProperty.Register(nameof(IsVectorMapPending), typeof(bool), typeof(GlobeControl), new PropertyMetadata(true));
    public static readonly DependencyProperty IsDarkThemeProperty = DependencyProperty.Register(nameof(IsDarkTheme), typeof(bool), typeof(GlobeControl), new PropertyMetadata(false, (d, _) => ((GlobeControl)d).InvalidateVisual()));

    public FlightOption? SelectedFlight { get => (FlightOption?)GetValue(SelectedFlightProperty); set => SetValue(SelectedFlightProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public bool IsFocusMode { get => (bool)GetValue(IsFocusModeProperty); set => SetValue(IsFocusModeProperty, value); }
    public bool SidebarExpanded { get => (bool)GetValue(SidebarExpandedProperty); set => SetValue(SidebarExpandedProperty, value); }
    public bool FollowAircraft { get => (bool)GetValue(FollowAircraftProperty); set => SetValue(FollowAircraftProperty, value); }
    public bool ReducedMotion { get => (bool)GetValue(ReducedMotionProperty); set => SetValue(ReducedMotionProperty, value); }
    public IReadOnlyList<GlobeRoute>? AmbientFlights { get => (IReadOnlyList<GlobeRoute>?)GetValue(AmbientFlightsProperty); set => SetValue(AmbientFlightsProperty, value); }
    public bool IsVectorMapPending { get => (bool)GetValue(IsVectorMapPendingProperty); set => SetValue(IsVectorMapPendingProperty, value); }
    public bool IsDarkTheme { get => (bool)GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    public void ActivateFallback()
    {
        IsVectorMapPending = false;
        targetZoom = 1.05f;
        targetLatitude = 20;
        InvalidateVisual();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not GlobeControl control)
            return;
        control.RebuildVisualRoutes();
        if (e.Property == FollowAircraftProperty)
            control.UpdateSelectedCamera();
    }

    private void RebuildVisualRoutes()
    {
        if (AmbientFlights is not null && ambient.Count == 0)
            ambient = AmbientFlights.Select(r => new AmbientVisual(GlobeGeometry.GreatCircle(r.StartLat, r.StartLon, r.EndLat, r.EndLon, 72), r)).ToArray();
        if (SelectedFlight is not null && !ReferenceEquals(SelectedFlight, rebuiltFlight))
        {
            var origin = GetFlightAirport(SelectedFlight.Route.Origin);
            var destination = GetFlightAirport(SelectedFlight.Route.Destination);
            if (origin is not null && destination is not null)
            {
                selectedRoute = GlobeGeometry.GreatCircle(origin.Latitude, origin.Longitude, destination.Latitude, destination.Longitude);
                targetLatitude = (origin.Latitude + destination.Latitude) / 2;
                targetLongitude = GlobeGeometry.MidLongitude(origin.Longitude, destination.Longitude);
                rebuiltFlight = SelectedFlight;
                routeFitActive = true;
                UpdateSelectedCamera();
            }
        }
        else if (SelectedFlight is null)
        {
            selectedRoute = [];
            rebuiltFlight = null;
            routeFitActive = false;
            if (!IsVectorMapPending)
                targetZoom = 1.05f;
            targetLatitude = 20;
        }
        InvalidateVisual();
    }

    private void FitSelectedRoute()
    {
        if (SelectedFlight is null || ActualWidth < 20 || ActualHeight < 20)
            return;
        var origin = GetFlightAirport(SelectedFlight.Route.Origin);
        var destination = GetFlightAirport(SelectedFlight.Route.Destination);
        if (origin is null || destination is null)
            return;
        targetLatitude = (origin.Latitude + destination.Latitude) / 2;
        targetLongitude = GlobeGeometry.MidLongitude(origin.Longitude, destination.Longitude);
        var baseScale = ActualHeight / 150.0;
        var longitudeSpan = Math.Abs(GlobeGeometry.DeltaLongitude(destination.Longitude, origin.Longitude));
        var latitudeSpan = Math.Abs(destination.Latitude - origin.Latitude);
        var availableWidth = ActualWidth * 0.42;
        var availableHeight = ActualHeight * 0.52;
        var horizontalFit = availableWidth / (Math.Max(longitudeSpan, 8) * baseScale);
        var verticalFit = availableHeight / (Math.Max(latitudeSpan, 5) * baseScale);
        targetZoom = Math.Clamp((float)Math.Min(horizontalFit, verticalFit), 0.72f, 3.6f);
    }

    private void UpdateSelectedCamera()
    {
        if (SelectedFlight is null || selectedRoute.Length < 2)
            return;
        if (!FollowAircraft)
        {
            FitSelectedRoute();
            return;
        }
        var (latitude, longitude) = GlobeGeometry.ToLatLon(GlobeGeometry.PositionOnRoute(selectedRoute, Progress));
        targetLatitude = latitude;
        targetLongitude = longitude;
        targetZoom = Math.Max(targetZoom, 3.8f);
    }

    private void LoadAssets()
    {
        if (land.Count > 0)
            return;
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/world.geojson"))?.Stream;
        if (stream is not null)
            using (stream)
                land = GlobeGeometry.LoadLand(stream);
        RebuildVisualRoutes();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!IsVisible || ActualWidth < 20 || ActualHeight < 20)
            return;
        var now = clock.Elapsed.TotalSeconds;
        var delta = Math.Min(0.05, now - lastFrameSeconds);
        lastFrameSeconds = now;

        if (!isDragging && SelectedFlight is null && !ReducedMotion && now - lastInteraction > 1.5)
        {
            const double idleDriftReferenceZoom = 1.05;
            const double idleDriftZoomFalloff = 1.25;
            var scale = Math.Max(1, currentZoom / idleDriftReferenceZoom);
            targetLongitude += delta * 1.15 * Math.Pow(scale, -idleDriftZoomFalloff);
        }
        if (IsFocusMode && FollowAircraft && selectedRoute.Length > 1)
            UpdateSelectedCamera();

        var ease = 1 - Math.Exp(-delta * 3.2);
        currentLongitude += GlobeGeometry.ShortestAngle(currentLongitude, targetLongitude) * ease;
        currentLatitude += (targetLatitude - currentLatitude) * ease;
        currentZoom += (targetZoom - currentZoom) * (float)ease;
        var targetBlend = Math.Clamp((0.92f - currentZoom) / (0.92f - 0.42f), 0f, 1f);
        globeBlend += (targetBlend - globeBlend) * (float)(1 - Math.Exp(-delta * 4));
        var cameraSettled = Math.Abs(GlobeGeometry.ShortestAngle(currentLongitude, targetLongitude)) < 0.01 &&
            Math.Abs(currentLatitude - targetLatitude) < 0.01 &&
            Math.Abs(currentZoom - targetZoom) < 0.005 &&
            Math.Abs(globeBlend - targetBlend) < 0.005;
        if (IsFocusMode && cameraSettled && !isDragging)
            return;
        var frameInterval = IsFocusMode ? 0.1 : 1.0 / 60.0;
        if (now - lastInvalidation >= frameInterval)
        {
            lastInvalidation = now;
            InvalidateVisual();
        }
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var width = e.Info.Width;
        var height = e.Info.Height;
        canvas.Clear(IsDarkTheme ? new SKColor(23, 19, 41) : new SKColor(246, 248, 249));
        if (width < 20 || height < 20)
            return;
        var centerX = IsFocusMode || !SidebarExpanded ? width * 0.5f : (width + 296) * 0.5f;
        var centerY = IsFocusMode ? (height + 58 - 220) * 0.5f : SidebarExpanded ? (height + 58) * 0.5f : height * 0.5f;
        var radius = Math.Min(height * 0.50f, width * 0.34f) * currentZoom;

        DrawFlatMap(canvas, width, height, centerX, centerY);
        if (globeBlend > 0.002f)
            DrawGlobe(canvas, centerX, centerY, radius);
        if (!IsFocusMode && !IsVectorMapPending)
            DrawAmbientRoutes(canvas, centerX, centerY, radius);
        if (selectedRoute.Length > 1 && SelectedFlight is not null)
            DrawSelectedRoute(canvas, centerX, centerY, radius);
        if (SelectedFlight is not null)
            DrawAirportLabels(canvas, centerX, centerY, radius);
    }

    private void DrawFlatMap(SKCanvas canvas, int width, int height, float centerX, float centerY)
    {
        var alpha = (byte)(255 * (1 - globeBlend));
        if (alpha == 0)
            return;
        using var gridPaint = new SKPaint { Color = IsDarkTheme ? new SKColor(176, 158, 214, (byte)(28 * (1 - globeBlend))) : new SKColor(126, 157, 166, (byte)(24 * (1 - globeBlend))), Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f, IsAntialias = true };
        var scale = height / 150f * currentZoom;
        for (var longitude = -180; longitude < 180; longitude += 30)
        {
            using var path = new SKPath();
            for (var latitude = -90; latitude <= 90; latitude += 2)
                AppendFlatPoint(path, Vec3.FromLatLon(latitude, longitude), centerX, centerY, scale, 0);
            canvas.DrawPath(path, gridPaint);
        }
        for (var latitude = -75; latitude <= 75; latitude += 15)
        {
            using var path = new SKPath();
            for (var longitude = -180; longitude <= 180; longitude += 3)
                AppendFlatPoint(path, Vec3.FromLatLon(latitude, longitude), centerX, centerY, scale, 0);
            canvas.DrawPath(path, gridPaint);
        }

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = IsDarkTheme ? new SKColor(53, 43, 75, alpha) : new SKColor(226, 235, 238, alpha) };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = IsDarkTheme ? new SKColor(92, 76, 122, alpha) : new SKColor(197, 214, 219, alpha), StrokeWidth = 0.7f };
        foreach (var polygon in land)
        {
            foreach (var offset in new[] { -360, 0, 360 })
            {
                using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                AddFlatRing(path, polygon.Outer, centerX, centerY, scale, offset);
                foreach (var hole in polygon.Holes)
                    AddFlatRing(path, hole, centerX, centerY, scale, offset);
                if (path.Bounds.IsEmpty || path.Bounds.Right < 0 || path.Bounds.Left > width || path.Bounds.Bottom < 0 || path.Bounds.Top > height)
                    continue;
                canvas.DrawPath(path, fill);
                canvas.DrawPath(path, stroke);
            }
        }
    }

    private void DrawGlobe(SKCanvas canvas, float centerX, float centerY, float radius)
    {
        using var halo = SKShader.CreateRadialGradient(new SKPoint(centerX, centerY), radius * 1.18f,
            [SKColors.Transparent, new SKColor(93, 174, 171, (byte)(18 * globeBlend)), SKColors.Transparent], [0.82f, 0.94f, 1], SKShaderTileMode.Clamp);
        using var haloPaint = new SKPaint { Shader = halo, IsAntialias = true };
        canvas.DrawCircle(centerX, centerY, radius * 1.18f, haloPaint);

        canvas.Save();
        using (var clip = new SKPath())
        {
            clip.AddCircle(centerX, centerY, radius);
            canvas.ClipPath(clip);
        }
        using var ocean = SKShader.CreateRadialGradient(new SKPoint(centerX - radius * 0.32f, centerY - radius * 0.36f), radius * 1.45f,
            IsDarkTheme
                ? [new SKColor(31, 25, 49), new SKColor(24, 20, 40), new SKColor(18, 15, 31)]
                : [new SKColor(238, 246, 247), new SKColor(218, 232, 235), new SKColor(202, 221, 226)], [0, 0.68f, 1], SKShaderTileMode.Clamp);
        using var oceanPaint = new SKPaint { Shader = ocean, IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * globeBlend)) };
        canvas.DrawCircle(centerX, centerY, radius, oceanPaint);
        DrawGlobeGrid(canvas, centerX, centerY, radius);
        DrawGlobeLand(canvas, centerX, centerY, radius);
        canvas.Restore();

        using var edge = new SKPaint { Color = new SKColor(150, 183, 190, (byte)(150 * globeBlend)), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
        canvas.DrawCircle(centerX, centerY, radius, edge);
    }

    private void DrawGlobeGrid(SKCanvas canvas, float centerX, float centerY, float radius)
    {
        using var paint = new SKPaint { Color = IsDarkTheme ? new SKColor(176, 158, 214, (byte)(34 * globeBlend)) : new SKColor(112, 151, 160, (byte)(34 * globeBlend)), Style = SKPaintStyle.Stroke, StrokeWidth = 0.65f, IsAntialias = true };
        for (var longitude = -180; longitude < 180; longitude += 30)
        {
            using var path = GlobePath(Enumerable.Range(0, 91).Select(i => Vec3.FromLatLon(-90 + i * 2, longitude)).ToArray(), centerX, centerY, radius);
            if (path is not null) canvas.DrawPath(path, paint);
        }
        for (var latitude = -75; latitude <= 75; latitude += 15)
        {
            using var path = GlobePath(Enumerable.Range(0, 181).Select(i => Vec3.FromLatLon(latitude, -180 + i * 2)).ToArray(), centerX, centerY, radius);
            if (path is not null) canvas.DrawPath(path, paint);
        }
    }

    private void DrawGlobeLand(SKCanvas canvas, float centerX, float centerY, float radius)
    {
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = IsDarkTheme ? new SKColor(53, 43, 75, (byte)(255 * globeBlend)) : new SKColor(185, 207, 211, (byte)(255 * globeBlend)) };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = IsDarkTheme ? new SKColor(99, 82, 130, (byte)(180 * globeBlend)) : new SKColor(137, 171, 179, (byte)(170 * globeBlend)), StrokeWidth = 0.6f };
        foreach (var polygon in land)
        {
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            AddGlobeRing(path, polygon.Outer, centerX, centerY, radius);
            foreach (var hole in polygon.Holes)
                AddGlobeRing(path, hole, centerX, centerY, radius);
            if (path.Bounds.IsEmpty)
                continue;
            canvas.DrawPath(path, fill);
            canvas.DrawPath(path, stroke);
        }
    }

    private void AddFlatRing(SKPath path, Vec3[] ring, float centerX, float centerY, float scale, int longitudeOffset)
    {
        var started = false;
        foreach (var point in ring)
        {
            var (latitude, longitude) = GlobeGeometry.ToLatLon(point);
            var screen = new SKPoint(centerX + (float)GlobeGeometry.DeltaLongitude(longitude + longitudeOffset, currentLongitude) * scale,
                centerY - (float)(latitude - currentLatitude) * scale);
            if (!started)
            {
                path.MoveTo(screen);
                started = true;
            }
            else
            {
                path.LineTo(screen);
            }
        }
        path.Close();
    }

    private void AppendFlatPoint(SKPath path, Vec3 point, float centerX, float centerY, float scale, int longitudeOffset)
    {
        var (latitude, longitude) = GlobeGeometry.ToLatLon(point);
        var screen = new SKPoint(centerX + (float)GlobeGeometry.DeltaLongitude(longitude + longitudeOffset, currentLongitude) * scale,
            centerY - (float)(latitude - currentLatitude) * scale);
        if (path.IsEmpty) path.MoveTo(screen); else path.LineTo(screen);
    }

    private void AddGlobeRing(SKPath path, Vec3[] ring, float centerX, float centerY, float radius)
    {
        var visible = GlobeGeometry.ClipToHorizon(ring, currentLongitude, currentLatitude);
        if (visible.Length < 3)
            return;
        path.MoveTo(GlobeGeometry.Project(visible[0], currentLongitude, currentLatitude, centerX, centerY, radius, 1));
        for (var i = 1; i < visible.Length; i++)
            path.LineTo(GlobeGeometry.Project(visible[i], currentLongitude, currentLatitude, centerX, centerY, radius, 1));
        path.Close();
    }

    private SKPath? GlobePath(Vec3[] points, float centerX, float centerY, float radius)
    {
        var path = new SKPath();
        var inSegment = false;
        foreach (var point in points)
        {
            if (!GlobeGeometry.IsVisible(point, currentLongitude, currentLatitude))
            {
                inSegment = false;
                continue;
            }
            var screen = GlobeGeometry.Project(point, currentLongitude, currentLatitude, centerX, centerY, radius, 1);
            if (!inSegment)
            {
                path.MoveTo(screen);
                inSegment = true;
            }
            else
            {
                path.LineTo(screen);
            }
        }
        return path.Bounds.IsEmpty ? null : path;
    }

    private SKPoint ProjectMap(Vec3 point, float centerX, float centerY, float radius)
    {
        var (latitude, longitude) = GlobeGeometry.ToLatLon(point);
        var scale = (float)(centerY / 0.48 / 150.0) * currentZoom;
        var flat = new SKPoint(centerX + (float)GlobeGeometry.DeltaLongitude(longitude, currentLongitude) * scale,
            centerY - (float)(latitude - currentLatitude) * scale);
        var globe = GlobeGeometry.Project(point, currentLongitude, currentLatitude, centerX, centerY, radius, 1);
        return new SKPoint(flat.X + (globe.X - flat.X) * globeBlend, flat.Y + (globe.Y - flat.Y) * globeBlend);
    }

    private SKPath? MapPath(Vec3[] points, float centerX, float centerY, float radius, double? progress = null, double altitude = 0)
    {
        var path = new SKPath();
        var inSegment = false;
        SKPoint? previous = null;
        var count = progress is null ? points.Length : Math.Max(2, (int)Math.Ceiling(progress.Value * (points.Length - 1)) + 1);
        for (var i = 0; i < count; i++)
        {
            if (globeBlend > 0.5f && !GlobeGeometry.IsVisible(points[i], currentLongitude, currentLatitude))
            {
                inSegment = false;
                previous = null;
                continue;
            }
            var lift = 1 + altitude * Math.Sin(Math.PI * (double)i / (points.Length - 1)) * globeBlend;
            var screen = ProjectMap(points[i], centerX, centerY, radius * (float)lift);
            if (previous is not null && Math.Abs(screen.X - previous.Value.X) > centerX * 1.4f)
                inSegment = false;
            if (!inSegment)
            {
                path.MoveTo(screen);
                inSegment = true;
            }
            else
            {
                path.LineTo(screen);
            }
            previous = screen;
        }
        return path.Bounds.IsEmpty ? null : path;
    }

    private void DrawAmbientRoutes(SKCanvas canvas, float centerX, float centerY, float radius)
    {
        using var routePaint = new SKPaint { Color = new SKColor(77, 137, 139, 48), Style = SKPaintStyle.Stroke, StrokeWidth = 0.9f, IsAntialias = true };
        using var planePaint = new SKPaint { Color = new SKColor(22, 140, 124, 145), IsAntialias = true };
        var time = ReducedMotion ? 0 : clock.Elapsed.TotalSeconds;
        foreach (var visual in ambient)
        {
            using var path = MapPath(visual.Route, centerX, centerY, radius, altitude: 0.035);
            if (path is not null)
                canvas.DrawPath(path, routePaint);
            var progress = (visual.Definition.Phase + time * visual.Definition.Speed) % 1;
            var point = GlobeGeometry.PositionOnRoute(visual.Route, progress);
            if (globeBlend > 0.5f && !GlobeGeometry.IsVisible(point, currentLongitude, currentLatitude))
                continue;
            var position = ProjectMap(point, centerX, centerY, radius);
            var next = GlobeGeometry.PositionOnRoute(visual.Route, Math.Min(1, progress + 0.003));
            var nextPosition = ProjectMap(next, centerX, centerY, radius);
            var angle = Math.Atan2(nextPosition.Y - position.Y, nextPosition.X - position.X) * 180 / Math.PI + 90;
            DrawPlane(canvas, position, angle, 4.3f, planePaint, false);
        }
    }

    private void DrawSelectedRoute(SKCanvas canvas, float centerX, float centerY, float radius)
    {
        using var planned = MapPath(selectedRoute, centerX, centerY, radius, altitude: 0.07);
        using var plannedPaint = new SKPaint
        {
            Color = new SKColor(22, 140, 124, 135), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f,
            IsAntialias = true, PathEffect = SKPathEffect.CreateDash([5f, 7f], 0)
        };
        if (planned is not null)
            canvas.DrawPath(planned, plannedPaint);

        if (Progress > 0.001)
        {
            using var completed = MapPath(selectedRoute, centerX, centerY, radius, Progress, 0.07);
            using var completedPaint = new SKPaint { Color = new SKColor(185, 123, 37, 245), Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, IsAntialias = true };
            if (completed is not null)
                canvas.DrawPath(completed, completedPaint);
        }

        DrawAirportPulse(canvas, selectedRoute[0], centerX, centerY, radius, new SKColor(22, 140, 124, 220));
        DrawAirportPulse(canvas, selectedRoute[^1], centerX, centerY, radius, new SKColor(185, 123, 37, 220));
        var positionPoint = GlobeGeometry.PositionOnRoute(selectedRoute, Progress);
        if (globeBlend > 0.5f && !GlobeGeometry.IsVisible(positionPoint, currentLongitude, currentLatitude))
            return;
        var position = ProjectMap(positionPoint, centerX, centerY, radius);
        var nextPoint = GlobeGeometry.PositionOnRoute(selectedRoute, Math.Min(1, Progress + 0.002));
        var nextPosition = ProjectMap(nextPoint, centerX, centerY, radius);
        var angle = Math.Atan2(nextPosition.Y - position.Y, nextPosition.X - position.X) * 180 / Math.PI + 90;
        using var planePaint = new SKPaint { Color = new SKColor(22, 140, 124, 255), IsAntialias = true };
        DrawPlane(canvas, position, angle, IsFocusMode ? 10f : 8f, planePaint, true);
    }

    private void DrawAirportPulse(SKCanvas canvas, Vec3 point, float centerX, float centerY, float radius, SKColor color)
    {
        if (globeBlend > 0.5f && !GlobeGeometry.IsVisible(point, currentLongitude, currentLatitude))
            return;
        var screen = ProjectMap(point, centerX, centerY, radius);
        var pulse = ReducedMotion ? 0.5 : (clock.Elapsed.TotalSeconds * 0.55) % 1;
        using var paint = new SKPaint { Color = color.WithAlpha((byte)(150 * (1 - pulse))), Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, IsAntialias = true };
        canvas.DrawCircle(screen.X, screen.Y, 4 + (float)pulse * 12, paint);
        using var dot = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawCircle(screen.X, screen.Y, 3.2f, dot);
    }

    private void DrawPlane(SKCanvas canvas, SKPoint position, double angle, float scale, SKPaint paint, bool glow)
    {
        canvas.Save();
        canvas.Translate(position.X, position.Y);
        canvas.RotateDegrees((float)angle);
        canvas.Scale(scale / 10f);
        if (glow)
        {
            using var glowPaint = new SKPaint { Color = new SKColor(22, 140, 124, 55), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 7) };
            canvas.DrawCircle(0, 0, 7, glowPaint);
        }
        using var path = new SKPath();
        path.MoveTo(0, -11);
        path.LineTo(2.2f, -4.5f);
        path.LineTo(10, 1.5f);
        path.LineTo(10, 3.3f);
        path.LineTo(2.2f, 1.2f);
        path.LineTo(1.8f, 7.2f);
        path.LineTo(4.5f, 9.5f);
        path.LineTo(4.5f, 10.8f);
        path.LineTo(0, 9.3f);
        path.LineTo(-4.5f, 10.8f);
        path.LineTo(-4.5f, 9.5f);
        path.LineTo(-1.8f, 7.2f);
        path.LineTo(-2.2f, 1.2f);
        path.LineTo(-10, 3.3f);
        path.LineTo(-10, 1.5f);
        path.LineTo(-2.2f, -4.5f);
        path.Close();
        canvas.DrawPath(path, paint);
        canvas.Restore();
    }

    private void DrawAirportLabels(SKCanvas canvas, float centerX, float centerY, float radius)
    {
        if (SelectedFlight is null)
            return;
        var origin = GetFlightAirport(SelectedFlight.Route.Origin);
        var destination = GetFlightAirport(SelectedFlight.Route.Destination);
        if (origin is not null)
            DrawLabel(canvas, Vec3.FromLatLon(origin.Latitude, origin.Longitude), centerX, centerY, radius, $"{origin.CityEnglish}  {origin.Iata}", false);
        if (destination is not null)
            DrawLabel(canvas, Vec3.FromLatLon(destination.Latitude, destination.Longitude), centerX, centerY, radius, $"{destination.CityEnglish}  {destination.Iata}", true);
    }

    private Airport? GetFlightAirport(string code)
    {
        var airport = catalog.FindAirport(code);
        if (airport is not null)
            return airport;
        var world = Services.WorldAirportRepository.Instance.FindAirport(code);
        return world is null ? null : new Airport
        {
            Iata = world.DisplayCode,
            Icao = world.IcaoCode,
            City = world.Municipality,
            CityEnglish = string.IsNullOrWhiteSpace(world.Municipality) ? world.Name : world.Municipality,
            Country = world.CountryName,
            CountryCode = world.CountryCode,
            Latitude = world.Latitude,
            Longitude = world.Longitude
        };
    }

    private void DrawLabel(SKCanvas canvas, Vec3 point, float centerX, float centerY, float radius, string text, bool destination)
    {
        if (globeBlend > 0.5f && !GlobeGeometry.IsVisible(point, currentLongitude, currentLatitude))
            return;
        var position = ProjectMap(point, centerX, centerY, radius);
        using var font = new SKFont(SKTypeface.FromFamilyName("SF Pro Text"), 11) { Subpixel = false };
        using var fontPaint = new SKPaint(font)
        {
            IsAntialias = true,
            Color = destination ? new SKColor(185, 123, 37) : new SKColor(22, 140, 124)
        };
        var bounds = new SKRect();
        fontPaint.MeasureText(text, ref bounds);
        var labelWidth = 20 + bounds.Width;
        var labelLeft = position.X + 10;
        if (labelLeft + labelWidth > canvas.LocalClipBounds.Right - 8)
            labelLeft = position.X - 10 - labelWidth;
        var box = new SKRect(labelLeft, position.Y - 30, labelLeft + labelWidth, position.Y - 7);
        using var background = new SKPaint { Color = IsDarkTheme ? new SKColor(36, 28, 53, 242) : new SKColor(255, 255, 255, 238), IsAntialias = true };
        using var border = new SKPaint { Color = IsDarkTheme ? new SKColor(74, 59, 97, 230) : new SKColor(205, 220, 224, 220), Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f, IsAntialias = true };
        using var outline = new SKPath();
        var curve = ContinuousGeometry.Create(box.Width, box.Height, 7).GetFlattenedPathGeometry();
        foreach (var figure in curve.Figures)
        {
            outline.MoveTo(box.Left + (float)figure.StartPoint.X, box.Top + (float)figure.StartPoint.Y);
            foreach (var segment in figure.Segments)
            {
                if (segment is System.Windows.Media.PolyLineSegment lines)
                    foreach (var vertex in lines.Points)
                        outline.LineTo(box.Left + (float)vertex.X, box.Top + (float)vertex.Y);
                else if (segment is System.Windows.Media.LineSegment line)
                    outline.LineTo(box.Left + (float)line.Point.X, box.Top + (float)line.Point.Y);
            }
            outline.Close();
        }
        canvas.DrawPath(outline, background);
        canvas.DrawPath(outline, border);
        canvas.DrawText(text, labelLeft + 5, position.Y - 14, fontPaint);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2)
        {
            if (SelectedFlight is not null)
            {
                routeFitActive = true;
                UpdateSelectedCamera();
            }
            else
            {
                targetZoom = 1.05f;
                targetLongitude = 110;
                targetLatitude = 20;
            }
            return;
        }
        isDragging = true;
        lastPointer = e.GetPosition(this);
        lastInteraction = clock.Elapsed.TotalSeconds;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!isDragging)
            return;
        var position = e.GetPosition(this);
        var dx = position.X - lastPointer.X;
        var dy = position.Y - lastPointer.Y;
        var flatScale = ActualHeight / 150.0 * currentZoom;
        var longitudeFactor = globeBlend > 0.5f ? 0.22 / currentZoom : 1 / Math.Max(1, flatScale);
        var latitudeFactor = globeBlend > 0.5f ? 0.18 / currentZoom : 1 / Math.Max(1, flatScale);
        targetLongitude -= dx * longitudeFactor;
        targetLatitude = Math.Clamp(targetLatitude + dy * latitudeFactor, -65, 65);
        currentLongitude = targetLongitude;
        currentLatitude = targetLatitude;
        lastPointer = position;
        lastInteraction = clock.Elapsed.TotalSeconds;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        isDragging = false;
        ReleaseMouseCapture();
    }

    public void ZoomBy(int delta)
    {
        routeFitActive = false;
        var steps = Math.Max(1, Math.Abs(delta) / 120.0);
        var factor = (float)Math.Pow(delta > 0 ? 1.13 : 0.885, steps);
        targetZoom = Math.Clamp(targetZoom * factor, 0.32f, 4.5f);
        lastInteraction = clock.Elapsed.TotalSeconds;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomBy(e.Delta);
    }

    private sealed class AmbientVisual(Vec3[] route, GlobeRoute definition)
    {
        public Vec3[] Route { get; } = route;
        public GlobeRoute Definition { get; } = definition;
    }
}
