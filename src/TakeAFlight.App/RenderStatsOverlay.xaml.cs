using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace TakeAFlight.App;

public partial class RenderStatsOverlay : UserControl
{
    private const int SampleCapacity = 48;
    private readonly DispatcherTimer sampleTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Queue<double> fpsSamples = new();
    private readonly Stopwatch timestamp = new();
    private long frameCount;
    private long lastTimestamp;
    private long lastMapSample;
    private double displayFps;

    public RenderStatsOverlay()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            timestamp.Restart();
            lastTimestamp = timestamp.ElapsedMilliseconds;
            frameCount = 0;
            CompositionTarget.Rendering += OnRendering;
            sampleTimer.Tick += OnSample;
            sampleTimer.Start();
        };
        Unloaded += (_, _) =>
        {
            CompositionTarget.Rendering -= OnRendering;
            sampleTimer.Tick -= OnSample;
            sampleTimer.Stop();
        };
    }

    public void ReportMapFrameRate(double fps)
    {
        if (fps <= 0)
            return;
        lastMapSample = Environment.TickCount64;
        displayFps = displayFps <= 0 ? fps : displayFps * 0.35 + fps * 0.65;
        FpsText.Text = displayFps.ToString("F0", CultureInfo.InvariantCulture);
        FrameTimeText.Text = $"{(1000.0 / displayFps).ToString("F1", CultureInfo.InvariantCulture)} ms";
        fpsSamples.Enqueue(fps);
        while (fpsSamples.Count > SampleCapacity)
            fpsSamples.Dequeue();
        DrawGraph();
    }

    private void OnRendering(object? _, EventArgs __) => frameCount++;

    private void OnSample(object? _, EventArgs __)
    {
        if (Environment.TickCount64 - lastMapSample < 1200)
            return;
        var now = timestamp.ElapsedMilliseconds;
        var elapsed = Math.Max(1, now - lastTimestamp);
        lastTimestamp = now;
        var fps = frameCount * 1000.0 / elapsed;
        frameCount = 0;
        if (fps <= 0)
            return;

        displayFps = displayFps <= 0 ? fps : displayFps * 0.55 + fps * 0.45;
        FpsText.Text = displayFps.ToString("F0", CultureInfo.InvariantCulture);
        FrameTimeText.Text = $"{(1000.0 / displayFps).ToString("F1", CultureInfo.InvariantCulture)} ms";

        fpsSamples.Enqueue(fps);
        while (fpsSamples.Count > SampleCapacity)
            fpsSamples.Dequeue();
        DrawGraph();
    }

    private void DrawGraph()
    {
        var width = Graph.ActualWidth > 0 ? Graph.ActualWidth : 108;
        var height = Graph.ActualHeight > 0 ? Graph.ActualHeight : 30;
        var maximum = Math.Max(65, fpsSamples.DefaultIfEmpty(0).Max() * 1.08);
        TargetLine.Y1 = TargetLine.Y2 = height - 60 / maximum * height;
        var points = new PointCollection();
        var samples = fpsSamples.ToArray();
        for (var i = 0; i < samples.Length; i++)
        {
            var x = samples.Length <= 1 ? 0 : i / (double)(samples.Length - 1) * width;
            var y = height - Math.Clamp(samples[i] / maximum, 0, 1) * height;
            points.Add(new Point(x, y));
        }
        GraphLine.Points = points;
    }
}
