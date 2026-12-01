using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using TakeAFlight.App.Rendering;

namespace TakeAFlight.App;

public sealed class OutsideShadow : Decorator
{
    private readonly Silhouette caster = new();

    public OutsideShadow()
    {
        IsHitTestVisible = false;
        Child = caster;
    }

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(OutsideShadow),
        new FrameworkPropertyMetadata(18d, FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty RoundedCornersProperty = DependencyProperty.Register(
        nameof(RoundedCorners), typeof(bool), typeof(OutsideShadow),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty CasterBrushProperty = DependencyProperty.Register(
        nameof(CasterBrush), typeof(Brush), typeof(OutsideShadow),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty ShadowProperty = DependencyProperty.Register(
        nameof(Shadow), typeof(DropShadowEffect), typeof(OutsideShadow),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsArrange));

    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public bool RoundedCorners { get => (bool)GetValue(RoundedCornersProperty); set => SetValue(RoundedCornersProperty, value); }
    public Brush? CasterBrush { get => (Brush?)GetValue(CasterBrushProperty); set => SetValue(CasterBrushProperty, value); }
    public DropShadowEffect? Shadow { get => (DropShadowEffect?)GetValue(ShadowProperty); set => SetValue(ShadowProperty, value); }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        base.ArrangeOverride(arrangeSize);
        var brush = CasterBrush;
        if (Shadow is not { } shadow || brush is null || brush.Opacity == 0 ||
            brush is SolidColorBrush { Color.A: 0 } || arrangeSize.Width <= 0 || arrangeSize.Height <= 0)
        {
            Clip = null;
            caster.SetShape(null, null, null);
            return arrangeSize;
        }

        var shape = RoundedCorners
            ? new RectangleGeometry(new Rect(arrangeSize), Radius, Radius)
            : ContinuousGeometry.Create(arrangeSize.Width, arrangeSize.Height, Radius);
        var extent = new Rect(arrangeSize);
        var bleed = shadow.BlurRadius + shadow.ShadowDepth + 2;
        extent.Inflate(bleed, bleed);
        // Clip the parent after the child has cast its shadow. The centre stays clear
        // even when the surface drawn above this element is translucent.
        var exterior = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(extent), shape);
        exterior.Freeze();
        Clip = exterior;
        caster.SetShape(brush, shape, shadow);
        return arrangeSize;
    }

    private sealed class Silhouette : FrameworkElement
    {
        private Brush? fill;
        private Geometry? geometry;

        public void SetShape(Brush? brush, Geometry? shape, DropShadowEffect? shadow)
        {
            fill = brush;
            geometry = shape;
            Effect = shadow;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (fill is not null && geometry is not null)
                drawingContext.DrawGeometry(fill, null, geometry);
        }
    }
}
