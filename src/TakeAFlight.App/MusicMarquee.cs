using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace TakeAFlight.App;

public sealed class MusicMarquee : Grid
{
    private readonly TranslateTransform offset = new();
    private readonly TextBlock label = new() { TextWrapping = TextWrapping.NoWrap };
    private readonly DispatcherTimer rebuildTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private bool reducedMotion;

    public MusicMarquee()
    {
        BindTypography(TextElement.FontSizeProperty);
        BindTypography(TextElement.FontFamilyProperty);
        BindTypography(TextElement.FontWeightProperty);
        BindTypography(TextElement.ForegroundProperty);
        var viewport = new Canvas { ClipToBounds = true };
        label.RenderTransform = offset;
        viewport.Children.Add(label);
        Children.Add(viewport);
        SizeChanged += (_, _) => QueueRebuild();
        label.SizeChanged += (_, _) => QueueRebuild();
        IsVisibleChanged += (_, _) => QueueRebuild();
        Unloaded += (_, _) => { rebuildTimer.Stop(); StopScrolling(); };
        rebuildTimer.Tick += (_, _) => { rebuildTimer.Stop(); Rebuild(); };
    }

    private void BindTypography(DependencyProperty property)
    {
        label.SetBinding(property, new Binding { Source = this, Path = new PropertyPath("(0)", property), Mode = BindingMode.OneWay });
    }

    public string Text
    {
        get => label.Text;
        set
        {
            if (label.Text == value) return;
            label.Text = value;
            QueueRebuild();
        }
    }

    public bool ReducedMotion
    {
        set
        {
            if (reducedMotion == value) return;
            reducedMotion = value;
            label.TextTrimming = value ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            if (!value) label.MaxWidth = double.PositiveInfinity;
            QueueRebuild();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        base.MeasureOverride(availableSize);
        return new Size(Math.Min(availableSize.Width, label.DesiredSize.Width), label.DesiredSize.Height);
    }

    private void StopScrolling()
    {
        offset.BeginAnimation(TranslateTransform.XProperty, null);
        OpacityMask = null;
    }

    private void QueueRebuild()
    {
        StopScrolling();
        rebuildTimer.Stop();
        if (IsVisible) rebuildTimer.Start();
    }

    private void Rebuild()
    {
        if (!IsVisible || ActualWidth <= 0) return;
        if (reducedMotion)
        {
            label.MaxWidth = ActualWidth;
            return;
        }

        var distance = label.DesiredSize.Width - ActualWidth;
        if (distance <= 1) return;
        var start = TimeSpan.FromSeconds(5);
        var travel = TimeSpan.FromSeconds(Math.Clamp(distance / 32, .65, 12));
        var far = start + travel;
        var back = far + TimeSpan.FromSeconds(1);
        var end = back + travel;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var motion = new DoubleAnimationUsingKeyFrames { Duration = end, RepeatBehavior = RepeatBehavior.Forever };
        motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(start)));
        motion.KeyFrames.Add(new EasingDoubleKeyFrame(-distance, KeyTime.FromTimeSpan(far), ease));
        motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(-distance, KeyTime.FromTimeSpan(back)));
        motion.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(end), ease));

        var fadeWidth = Math.Min(.2, 12 / ActualWidth);
        var left = new GradientStop(Colors.Black, 0);
        var right = new GradientStop(Colors.Transparent, 1);
        OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            left, new(Colors.Black, fadeWidth), new(Colors.Black, 1 - fadeWidth), right
        }, new Point(0, .5), new Point(1, .5));
        var edgeTime = TimeSpan.FromMilliseconds(180);
        AnimateEdge(left, end, (start, Colors.Black), (start + edgeTime, Colors.Transparent),
            (end - edgeTime, Colors.Transparent), (end, Colors.Black));
        AnimateEdge(right, end, (far - edgeTime, Colors.Transparent), (far, Colors.Black),
            (back, Colors.Black), (back + edgeTime, Colors.Transparent));
        offset.BeginAnimation(TranslateTransform.XProperty, motion);
    }

    private static void AnimateEdge(GradientStop stop, TimeSpan duration, params (TimeSpan At, Color Color)[] points)
    {
        var animation = new ColorAnimationUsingKeyFrames { Duration = duration, RepeatBehavior = RepeatBehavior.Forever };
        foreach (var (at, color) in points)
            animation.KeyFrames.Add(new LinearColorKeyFrame(color, KeyTime.FromTimeSpan(at)));
        stop.BeginAnimation(GradientStop.ColorProperty, animation);
    }
}
