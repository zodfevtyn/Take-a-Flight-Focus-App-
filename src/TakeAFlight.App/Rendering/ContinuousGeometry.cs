using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace TakeAFlight.App.Rendering;

public static class ContinuousGeometry
{
    private static readonly object Sync = new();
    private static readonly (Point Start, Point Control1, Point Control2, Point End)[] CornerHalf = BuildCornerHalf();
    private static readonly Dictionary<(double Width, double Height, double Radius), Geometry> Cache = [];
    private static readonly ConditionalWeakTable<Geometry, string> ClipPaths = new();

    public static void DrawInsideOutline(DrawingContext drawingContext, Geometry geometry, Brush brush, double thickness)
    {
        // WPF centers the pen on the contour. Clip the outer half to keep
        // the full requested thickness inside the original shape.
        drawingContext.PushClip(geometry);
        drawingContext.DrawGeometry(null, new Pen(brush, thickness * 2), geometry);
        drawingContext.Pop();
    }

    public static Geometry Create(double width, double height, double radius)
    {
        if (width <= 0 || height <= 0)
            return new RectangleGeometry();
        var limit = Math.Min(width, height) * 0.5;
        radius = Math.Clamp(radius, 0, limit);
        var key = (Math.Round(width, 2), Math.Round(height, 2), Math.Round(radius, 2));
        lock (Sync)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
            var geometry = Build(width, height, radius);
            geometry.Freeze();
            Cache[key] = geometry;
            return geometry;
        }
    }

    private static Geometry Build(double width, double height, double radius)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var half = Math.Min(width, height) * 0.5;
        if (radius > 0 && radius == half)
        {
            if (width == height)
            {
                context.BeginFigure(new Point(half, 0), true, true);
                context.ArcTo(new Point(width, half), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
                context.ArcTo(new Point(half, height), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
                context.ArcTo(new Point(0, half), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
                context.ArcTo(new Point(half, 0), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
            }
            else if (width > height)
            {
                context.BeginFigure(new Point(half, 0), true, true);
                context.LineTo(new Point(width - half, 0), true, true);
                context.ArcTo(new Point(width - half, height), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
                context.LineTo(new Point(half, height), true, true);
                context.ArcTo(new Point(half, 0), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
            }
            else
            {
                context.BeginFigure(new Point(0, half), true, true);
                context.LineTo(new Point(0, height - half), true, true);
                context.ArcTo(new Point(width, height - half), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
                context.LineTo(new Point(width, half), true, true);
                context.ArcTo(new Point(0, half), new Size(half, half), 0, false, SweepDirection.Clockwise, true, true);
            }
        }
        else
        {
            context.BeginFigure(new Point(Reach(width, height, radius), 0), true, true);
            for (var corner = 0; corner < 4; corner++)
                AddCorner(context, width, height, radius, corner);
        }
        context.Close();
        return geometry;
    }

    private static void AddCorner(StreamGeometryContext context, double width, double height, double radius, int corner)
    {
        Point Transform(double x, double y) => corner switch
        {
            0 => new Point(width - x, y),
            1 => new Point(width - y, height - x),
            2 => new Point(x, height - y),
            _ => new Point(y, x)
        };

        var scale = Reach(width, height, radius);
        Point At(Point point) => Transform(point.X * scale, point.Y * scale);
        static Point Reflect(Point point) => new(point.Y, point.X);
        context.LineTo(Transform(scale, 0), true, true);
        if (scale <= 0)
            return;
        foreach (var part in CornerHalf)
            context.BezierTo(At(part.Control1), At(part.Control2), At(part.End), true, true);
        for (var i = CornerHalf.Length - 1; i >= 0; i--)
        {
            var part = CornerHalf[i];
            context.BezierTo(At(Reflect(part.Control2)), At(Reflect(part.Control1)), At(Reflect(part.Start)), true, true);
        }
    }

    private static double Reach(double width, double height, double nominalRadius)
    {
        // Keep the nominal radius at 45° and give curvature a longer transition along each edge.
        var diagonal = CornerHalf[^1].End.X;
        return Math.Min(Math.Min(width, height) / 2, nominalRadius * (1 - 1 / Math.Sqrt(2)) / diagonal);
    }

    public static string ClipPath(double width, double height, double radius) =>
        ClipPaths.GetValue(Create(width, height, radius), static geometry =>
        {
            var path = PathGeometry.CreateFromGeometry(geometry).ToString(CultureInfo.InvariantCulture);
            return (path.StartsWith("F0") || path.StartsWith("F1") ? path[2..] : path).TrimStart();
        });

    private static (Point Start, Point Control1, Point Control2, Point End)[] BuildCornerHalf()
    {
        // Progress is proportional to arc length. The tangent turns from 0 to 45°,
        // with curvature rising monotonically and a stationary slope at the midpoint.
        static Vector Tangent(double t)
        {
            var angle = Math.PI / 4 * (t - Math.Sin(Math.PI * t) / Math.PI);
            return new Vector(-Math.Cos(angle), Math.Sin(angle));
        }
        const int segments = 8;
        const int integrationSteps = 16;
        var absolute = new Point[segments + 1];
        for (var i = 1; i <= segments; i++)
        {
            var point = absolute[i - 1];
            for (var j = 0; j < integrationSteps; j++)
            {
                const double dt = 1.0 / (segments * integrationSteps);
                var start = ((i - 1) * integrationSteps + j) * dt;
                point += (Tangent(start) + 4 * Tangent(start + dt / 2) + Tangent(start + dt)) * (dt / 6);
            }
            absolute[i] = point;
        }
        var reach = absolute[^1].Y - absolute[^1].X;
        var result = new (Point, Point, Point, Point)[segments];
        for (var i = 0; i < segments; i++)
        {
            var start = new Point(1 + absolute[i].X / reach, absolute[i].Y / reach);
            var end = new Point(1 + absolute[i + 1].X / reach, absolute[i + 1].Y / reach);
            if (i == segments - 1)
                end.X = end.Y;
            var handle = 1.0 / (3 * segments * reach);
            var control2 = end - Tangent((double)(i + 1) / segments) * handle;
            if (i == 0)
                control2.Y = 0;
            result[i] = (start, start + Tangent((double)i / segments) * handle, control2, end);
        }
        return result;
    }
}
