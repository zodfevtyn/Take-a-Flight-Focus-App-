using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TakeAFlight.App;

public partial class RecentFlightsPanel : UserControl
{
    private const double CardHeight = 112;
    private const double CardWidth = 256;
    private const double CardGap = 10;
    private const double PrevStep = 34;
    private const double NextStep = 8;
    private const int MaxStackPeek = 2;
    private const double ViewportHeightFallback = 300;

    public const double MinimumHeight = CardHeight * 2 + CardGap + (PrevStep + NextStep) * MaxStackPeek;

    public static double FittedHeight(double available, int count)
    {
        var zones = (PrevStep + NextStep) * MaxStackPeek;
        var fit = (int)Math.Floor((available + CardGap - zones) / (CardHeight + CardGap));
        fit = Math.Clamp(fit, 1, Math.Max(1, count));
        return fit * CardHeight + (fit - 1) * CardGap + zones;
    }

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(System.Collections.IEnumerable), typeof(RecentFlightsPanel), new PropertyMetadata(null));
    public static readonly DependencyProperty CardTemplateProperty = DependencyProperty.Register(
        nameof(CardTemplate), typeof(DataTemplate), typeof(RecentFlightsPanel), new PropertyMetadata(null));

    private double position;
    private double targetPosition;
    private double velocity;
    private bool dragging;
    private bool dragMoved;
    private Point dragStart;
    private double dragStartPosition;
    private double lastDragPosition;
    private long lastDragTicks;
    private double wheelAccumulator;
    private long lastWheelTicks;
    private long lastWheelStepTicks;
    private bool refreshing;
    private bool animationAttached;
    private double lastRenderSeconds;

    public RecentFlightsPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshCards();
        Unloaded += (_, _) => StopAnimation();
        SizeChanged += (_, _) => RefreshCards();
        DataContextChanged += (_, _) => RefreshCards();
        Cards.ItemContainerGenerator.StatusChanged += (_, _) => Dispatcher.BeginInvoke(RefreshCards);
    }

    public System.Collections.IEnumerable? ItemsSource { get => (System.Collections.IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public DataTemplate? CardTemplate { get => (DataTemplate?)GetValue(CardTemplateProperty); set => SetValue(CardTemplateProperty, value); }

    private void RefreshCards()
    {
        if (refreshing || Cards is null)
            return;
        refreshing = true;
        try
        {
            Cards.UpdateLayout();
            var maximum = GetMaximum();
            position = Math.Clamp(position, 0, maximum);
            targetPosition = Math.Clamp(targetPosition, 0, maximum);
            UpdateCardPositions();
        }
        finally
        {
            refreshing = false;
        }
    }

    private double EffectiveHeight => ActualHeight > 0 ? ActualHeight : ViewportHeightFallback;

    private int VisibleCount()
    {
        var count = Cards.ItemContainerGenerator.Items.Count;
        if (count == 0)
            return 0;
        var stackZones = (PrevStep + NextStep) * MaxStackPeek - CardGap;
        var fit = (int)Math.Floor((EffectiveHeight - stackZones) / (CardHeight + CardGap));
        return Math.Clamp(fit, 1, count);
    }

    private int GetMaximum()
    {
        var count = Cards.ItemContainerGenerator.Items.Count;
        var visible = VisibleCount();
        return Math.Max(0, count - visible);
    }

    private void UpdateCardPositions()
    {
        var count = Cards.ItemContainerGenerator.Items.Count;
        if (count == 0)
            return;
        var height = Math.Max(0, EffectiveHeight);
        var visible = VisibleCount();
        var contentHeight = visible * (CardHeight + CardGap) - CardGap + (PrevStep + NextStep) * MaxStackPeek;
        var blockTop = Math.Max(0, height - contentHeight);
        var anchorTop = blockTop + PrevStep * MaxStackPeek;
        var bottomAnchorTop = anchorTop + (visible - 1) * (CardHeight + CardGap);
        var left = Math.Max(0, (ActualWidth - CardWidth) / 2);
        var centerIndex = position + Math.Max(0, visible - 1) / 2.0;

        var placements = new System.Collections.Generic.List<(int Index, double Top, int Z, FrameworkElement Container)>(count);
        for (var index = 0; index < count; index++)
        {
            if (Cards.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container)
                continue;
            var relative = index - position;
            double top;
            if (relative <= 0)
                top = anchorTop - PrevStep * Math.Min(MaxStackPeek, -relative);
            else if (relative < visible - 1)
                top = anchorTop + relative * (CardHeight + CardGap);
            else
                top = bottomAnchorTop + NextStep * Math.Min(MaxStackPeek, relative - (visible - 1));
            if (container.RenderTransform is not TranslateTransform transform)
            {
                transform = new TranslateTransform();
                container.RenderTransform = transform;
            }
            transform.Y = top;
            Canvas.SetLeft(container, left);
            Canvas.SetTop(container, 0);
            if (container.Clip is not null)
                container.Clip = null;
            var z = 1000 - (int)Math.Round(Math.Abs(index - centerIndex) * 100);
            if (Panel.GetZIndex(container) != z)
                Panel.SetZIndex(container, z);
            placements.Add((index, top, z, container));
        }

        // Cards clamped to the same stack slot are fully covered; hiding them
        // stops their drop shadows from accumulating on the exposed strips.
        foreach (var placement in placements)
        {
            var covered = false;
            foreach (var other in placements)
            {
                if (other.Index == placement.Index || Math.Abs(other.Top - placement.Top) > 0.5)
                    continue;
                if (other.Z > placement.Z || (other.Z == placement.Z && other.Index > placement.Index))
                {
                    covered = true;
                    break;
                }
            }
            var opacity = covered ? 0 : 1;
            if (Math.Abs(placement.Container.Opacity - opacity) > 0.001)
                placement.Container.Opacity = opacity;
        }
    }

    private void Panel_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || GetMaximum() <= 0)
            return;
        dragging = true;
        dragMoved = false;
        dragStart = e.GetPosition(this);
        dragStartPosition = position;
        lastDragPosition = position;
        lastDragTicks = Environment.TickCount64;
        velocity = 0;
        StopAnimation();
    }

    private void Panel_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!dragging)
            return;
        var current = e.GetPosition(this);
        var delta = dragStart.Y - current.Y;
        if (Math.Abs(delta) > 3)
            dragMoved = true;
        if (!dragMoved)
            return;
        if (!IsMouseCaptured)
            CaptureMouse();
        var maximum = GetMaximum();
        var raw = dragStartPosition + delta / (CardHeight + CardGap);
        position = RubberBand(raw, maximum);
        targetPosition = position;
        var now = Environment.TickCount64;
        var elapsedSeconds = Math.Max(8, now - lastDragTicks) / 1000.0;
        velocity = (position - lastDragPosition) / elapsedSeconds;
        lastDragPosition = position;
        lastDragTicks = now;
        UpdateCardPositions();
    }

    private void Panel_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!dragging)
            return;
        dragging = false;
        ReleaseMouseCapture();
        if (!dragMoved)
            return;
        e.Handled = true;
        var flick = Math.Clamp(velocity * 0.10, -1.5, 1.5);
        targetPosition = Math.Clamp(Math.Round(position + flick), 0, GetMaximum());
        StartAnimation();
    }

    private void Panel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var count = Cards.ItemContainerGenerator.Items.Count;
        if (count == 0)
            return;
        var maximum = GetMaximum();
        if (maximum > 0)
        {
            var now = Environment.TickCount64;
            if (now - lastWheelTicks > 350)
                wheelAccumulator = 0;
            lastWheelTicks = now;
            wheelAccumulator = Math.Clamp(wheelAccumulator + e.Delta, -480, 480);
            var steps = (int)(wheelAccumulator / 120.0);
            if (steps != 0 && now - lastWheelStepTicks >= 70)
            {
                steps = Math.Clamp(steps, -1, 1);
                wheelAccumulator -= steps * 120;
                lastWheelStepTicks = now;
                targetPosition = Math.Clamp(Math.Round(targetPosition) - steps, 0, maximum);
                velocity = 0;
                StartAnimation();
            }
        }
        e.Handled = true;
    }

    private static double RubberBand(double value, double maximum)
        => value < 0 ? value * 0.25 : value > maximum ? maximum + (value - maximum) * 0.25 : value;

    private void StartAnimation()
    {
        if (animationAttached)
            return;
        animationAttached = true;
        lastRenderSeconds = -1;
        CompositionTarget.Rendering += OnRenderFrame;
    }

    private void StopAnimation()
    {
        if (!animationAttached)
            return;
        animationAttached = false;
        CompositionTarget.Rendering -= OnRenderFrame;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs rendering ? rendering.RenderingTime.TotalSeconds : 0;
        var delta = lastRenderSeconds < 0 ? 1.0 / 60.0 : Math.Clamp(now - lastRenderSeconds, 1.0 / 240.0, 1.0 / 30.0);
        lastRenderSeconds = now;
        AnimateScroll(delta);
    }

    private void AnimateScroll(double delta)
    {
        var distance = targetPosition - position;
        velocity += (distance * 190 - velocity * 26) * delta;
        position += velocity * delta;
        if (Math.Abs(targetPosition - position) < 0.0005 && Math.Abs(velocity) < 0.01)
        {
            position = targetPosition;
            velocity = 0;
            UpdateCardPositions();
            StopAnimation();
            return;
        }
        UpdateCardPositions();
    }
}

public sealed class OutlinedGlyph : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(OutlinedGlyph),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(OutlinedGlyph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(OutlinedGlyph),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    static OutlinedGlyph()
    {
        FocusableProperty.OverrideMetadata(typeof(OutlinedGlyph), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(OutlinedGlyph), new FrameworkPropertyMetadata(false));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (string.IsNullOrEmpty(Text) || ActualWidth <= 0 || ActualHeight <= 0)
            return;
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var formattedText = new FormattedText(
            Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, FontSize, Brushes.Transparent,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var geometry = formattedText.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        geometry.Transform = new TranslateTransform(
            (ActualWidth - bounds.Width) / 2 - bounds.Left,
            (ActualHeight - bounds.Height) / 2 - bounds.Top);
        geometry.Freeze();
        if (Stroke is not null && StrokeThickness > 0)
            drawingContext.DrawGeometry(null, new Pen(Stroke, StrokeThickness), geometry);
        drawingContext.DrawGeometry(Foreground, null, geometry);
    }
}
