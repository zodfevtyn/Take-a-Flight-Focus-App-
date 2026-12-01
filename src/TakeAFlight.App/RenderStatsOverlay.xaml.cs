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
    private readonly DispatcherTimer sampleTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Queue<(double Wpf, double? Map)> fpsSamples = new();
    private readonly Stopwatch timestamp = new();
    private long frameCount;
    private long lastTimestamp;
    private TimeSpan? lastRenderingTime;
    private (double Fps, long Timestamp)? latestMapSample;

    public RenderStatsOverlay()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            timestamp.Restart();
            lastTimestamp = 0;
            frameCount = 0;
            lastRenderingTime = null;
            latestMapSample = null;
            fpsSamples.Clear();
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
        => latestMapSample = (fps, timestamp.ElapsedMilliseconds);

    private void OnRendering(object? _, EventArgs e)
    {
        if (e is not RenderingEventArgs frame || frame.RenderingTime == lastRenderingTime)
            return;
        lastRenderingTime = frame.RenderingTime;
        frameCount++;
    }

    private void OnSample(object? _, EventArgs __)
    {
        var now = timestamp.ElapsedMilliseconds;
        var elapsed = Math.Max(1, now - lastTimestamp);
        lastTimestamp = now;
        var wpfFps = frameCount * 1000.0 / elapsed;
        frameCount = 0;
        double? mapFps = latestMapSample is { } map && now - map.Timestamp < 1200 ? map.Fps : null;

        WpfFpsText.Text = wpfFps.ToString("F0", CultureInfo.InvariantCulture);
        MapFpsText.Text = mapFps?.ToString("F0", CultureInfo.InvariantCulture) ?? "--";

        fpsSamples.Enqueue((wpfFps, mapFps));
        if (fpsSamples.Count > SampleCapacity)
            fpsSamples.Dequeue();
        DrawGraph();
    }

    private void DrawGraph()
    {
        var width = Graph.ActualWidth;
        var height = Graph.ActualHeight;
        var maximum = Math.Max(65, fpsSamples.Max(sample => Math.Max(sample.Wpf, sample.Map ?? 0)) * 1.08);
        double ToY(double fps) => height - 1 - fps / maximum * Math.Max(0, height - 2);

        TargetLine.X2 = width;
        TargetLine.Y1 = TargetLine.Y2 = ToY(60);
        WpfGraph.Data = DrawSeries(fpsSamples.Select(sample => (double?)sample.Wpf));
        MapGraph.Data = DrawSeries(fpsSamples.Select(sample => sample.Map));

        StreamGeometry DrawSeries(IEnumerable<double?> samples)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                var index = SampleCapacity - fpsSamples.Count;
                var connected = false;
                foreach (var fps in samples)
                {
                    var x = index++ * width / (SampleCapacity - 1);
                    if (fps is null)
                    {
                        connected = false;
                        continue;
                    }
                    var point = new Point(x, ToY(fps.Value));
                    if (connected)
                        context.LineTo(point, true, false);
                    else
                        context.BeginFigure(point, false, false);
                    connected = true;
                }
            }
            geometry.Freeze();
            return geometry;
        }
    }
}
