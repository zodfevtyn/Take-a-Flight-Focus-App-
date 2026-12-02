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
    private const double StackShadowFadeDistance = 12;
    private const double ViewportHeightFallback = 300;

    public bool StartWithTopStack { get; set; }
    public bool CenterCardStack { get; set; }

    public double FittedHeight(double available, int count)
    {
        var visible = VisibleCount(available, count);
        return visible == 0 ? 0 : ContentHeight(visible, count);
    }

    private static double ContentHeight(int visible, int count)
    {
        // Budget for the tallest stack arrangement so the number of full
        // cards stays fixed while scrolling.
        var hidden = count - visible;
        var upper = Math.Min(MaxStackPeek, hidden);
        var lower = Math.Min(MaxStackPeek, hidden - upper);
        return visible * (CardHeight + CardGap) - CardGap + upper * PrevStep + lower * NextStep;
    }

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(System.Collections.IEnumerable), typeof(RecentFlightsPanel), new PropertyMetadata(null));
    public static readonly DependencyProperty CardTemplateProperty = DependencyProperty.Register(
        nameof(CardTemplate), typeof(DataTemplate), typeof(RecentFlightsPanel), new PropertyMetadata(null));

    private double position;
    private double targetPosition;
    private bool initialPositionSet;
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

    public void ResetPosition()
    {
        StopAnimation();
        dragging = dragMoved = false;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        position = targetPosition = velocity = 0;
        wheelAccumulator = 0;
        UpdateCardPositions();
    }

    private void RefreshCards()
    {
        if (refreshing || Cards is null)
            return;
        refreshing = true;
        try
        {
            Cards.UpdateLayout();
            var maximum = GetMaximum();
            if (!initialPositionSet && Cards.Items.Count > 0)
            {
                position = targetPosition = StartWithTopStack ? Math.Min(MaxStackPeek, maximum) : 0;
                initialPositionSet = true;
            }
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

    private int VisibleCount(double height, int count)
    {
        if (count == 0)
            return 0;
        if (CenterCardStack)
        {
            var fit = Math.Clamp((int)Math.Floor((height + CardGap) / (CardHeight + CardGap)), 1, count);
            while (fit < count && fit > 1 &&
                fit * (CardHeight + CardGap) - CardGap + NextStep * Math.Min(MaxStackPeek, count - fit) > height)
                fit--;
            return fit;
        }
        var limit = StartWithTopStack ? Math.Max(1, count - MaxStackPeek) : count;
        var visible = 1;
        while (visible < limit && ContentHeight(visible + 1, count) <= height)
            visible++;
        return visible;
    }

    private int GetMaximum()
    {
        var count = Cards.ItemContainerGenerator.Items.Count;
        var visible = VisibleCount(EffectiveHeight, count);
        return Math.Max(0, count - visible);
    }

    private void UpdateCardPositions()
    {
        var count = Cards.ItemContainerGenerator.Items.Count;
        if (count == 0)
            return;
        var visible = VisibleCount(EffectiveHeight, count);
        var placementPosition = CenterCardStack ? Math.Clamp(position, 0, count - visible) : position;
        var bottomStackDepth = Math.Clamp(count - visible - placementPosition, 0, MaxStackPeek);
        var bottomAnchorTop = EffectiveHeight - CardHeight - NextStep * bottomStackDepth;
        var anchorTop = bottomAnchorTop - (visible - 1) * (CardHeight + CardGap);
        var prevStep = PrevStep;
        if (CenterCardStack)
        {
            var plainHeight = visible * (CardHeight + CardGap) - CardGap;
            var upperDepth = Math.Min(MaxStackPeek, placementPosition);
            var lowerHeight = NextStep * bottomStackDepth;
            var remaining = Math.Max(0, EffectiveHeight - plainHeight - lowerHeight);
            if (upperDepth > 0)
                prevStep = Math.Min(PrevStep, remaining / upperDepth);
            var upperHeight = prevStep * upperDepth;
            var blockHeight = plainHeight + upperHeight + lowerHeight;
            var bounce = Math.Clamp((placementPosition - position) * (CardHeight + CardGap), -24, 24);
            anchorTop = (EffectiveHeight - blockHeight) / 2 + upperHeight + bounce;
            bottomAnchorTop = anchorTop + (visible - 1) * (CardHeight + CardGap);
        }
        var left = Math.Max(0, (ActualWidth - CardWidth) / 2);
        var centerIndex = placementPosition + Math.Max(0, visible - 1) / 2.0;

        for (var index = 0; index < count; index++)
        {
            if (Cards.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container)
                continue;
            var relative = index - placementPosition;
            double top;
            if (relative <= 0)
                top = anchorTop - prevStep * Math.Min(MaxStackPeek, -relative);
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
            var opacity = relative < 0
                ? StackOpacity(-relative, PrevStep) * (CenterCardStack ? Math.Clamp(prevStep / NextStep, 0, 1) : 1)
                : StackOpacity(relative - (visible - 1), NextStep);
            container.Opacity = opacity;
            container.IsHitTestVisible = opacity > 0;
        }
    }

    private static double StackOpacity(double depth, double step)
    {
        if (depth <= MaxStackPeek)
            return 1;
        // Fade the outgoing shadow as its card closes the gap to the one in front.
        var gap = Math.Max(0, MaxStackPeek + 1 - depth) * step;
        return Math.Min(1, gap / Math.Min(step, StackShadowFadeDistance));
    }

    private void Panel_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || Cards.Items.Count == 0 || (!CenterCardStack && GetMaximum() <= 0))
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
        if (maximum > 0 || CenterCardStack)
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
                var nextPosition = Math.Clamp(Math.Round(targetPosition) - steps, 0, maximum);
                if (CenterCardStack && targetPosition == nextPosition)
                    velocity = -steps * 4;
                else
                    velocity = 0;
                targetPosition = nextPosition;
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
        var geometry = CreateGlyphGeometry();
        if (geometry is null) return;
        if (Stroke is not null && StrokeThickness > 0)
            drawingContext.DrawGeometry(null, new Pen(Stroke, StrokeThickness), geometry);
        drawingContext.DrawGeometry(Foreground, null, geometry);
    }

    internal Geometry? CreateGlyphGeometry()
    {
        if (string.IsNullOrEmpty(Text) || ActualWidth <= 0 || ActualHeight <= 0)
            return null;
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var formattedText = new FormattedText(
            Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, FontSize, Brushes.Transparent,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var geometry = formattedText.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return null;
        geometry.Transform = new TranslateTransform(
            (ActualWidth - bounds.Width) / 2 - bounds.Left,
            (ActualHeight - bounds.Height) / 2 - bounds.Top);
        geometry.Freeze();
        return geometry;
    }
}
