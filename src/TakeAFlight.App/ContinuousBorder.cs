using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TakeAFlight.App.Rendering;

namespace TakeAFlight.App;

public sealed class ContinuousBorder : Border
{
    static ContinuousBorder()
    {
        RenderOptions.EdgeModeProperty.OverrideMetadata(typeof(ContinuousBorder), new FrameworkPropertyMetadata(EdgeMode.Unspecified));
        RenderOptions.BitmapScalingModeProperty.OverrideMetadata(typeof(ContinuousBorder), new FrameworkPropertyMetadata(BitmapScalingMode.HighQuality));
    }

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(ContinuousBorder), new PropertyMetadata(18d, OnShapeChanged));

    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface), typeof(Brush), typeof(ContinuousBorder), new PropertyMetadata(null, OnShapeChanged));

    public static readonly DependencyProperty OutlineProperty = DependencyProperty.Register(
        nameof(Outline), typeof(Brush), typeof(ContinuousBorder), new PropertyMetadata(null, OnShapeChanged));

    public static readonly DependencyProperty OutlineThicknessProperty = DependencyProperty.Register(
        nameof(OutlineThickness), typeof(double), typeof(ContinuousBorder), new PropertyMetadata(1d, OnShapeChanged));

    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    public Brush? Surface
    {
        get => (Brush?)GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    public Brush? Outline
    {
        get => (Brush?)GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    public double OutlineThickness
    {
        get => (double)GetValue(OutlineThicknessProperty);
        set => SetValue(OutlineThicknessProperty, value);
    }

    private static void OnShapeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((ContinuousBorder)d).InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        var geometry = ContinuousGeometry.Create(ActualWidth, ActualHeight, Radius);
        if (Surface is not null)
            drawingContext.DrawGeometry(Surface, null, geometry);
        if (Outline is not null && OutlineThickness > 0)
        {
            var pen = new Pen(Outline, OutlineThickness);
            drawingContext.DrawGeometry(null, pen, geometry);
        }
    }
}
