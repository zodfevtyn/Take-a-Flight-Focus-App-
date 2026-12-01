using System.Windows;
using System.Windows.Media;

namespace TakeAFlight.App.Rendering;

public static class ContinuousGeometry
{
    private static readonly object Sync = new();
    private static readonly Dictionary<(double Width, double Height, double Radius), Geometry> Cache = [];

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
        if (radius > 0.01 && radius >= half - 0.25)
        {
            if (Math.Abs(width - height) <= 1)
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
            const int segments = 8;
            const double exponent = 4;
            var u = new double[segments + 1];
            var v = new double[segments + 1];
            for (var i = 0; i <= segments; i++)
            {
                var phi = Math.PI * 0.5 * i / segments;
                u[i] = 1 - Math.Pow(Math.Max(0, Math.Cos(phi)), 2 / exponent);
                v[i] = 1 - Math.Pow(Math.Max(0, Math.Sin(phi)), 2 / exponent);
            }

            context.BeginFigure(new Point(radius, 0), true, true);
            context.LineTo(new Point(width - radius, 0), true, true);
            AddCorner(context, width, height, radius, 0, u, v, segments);
            context.LineTo(new Point(width, height - radius), true, true);
            AddCorner(context, width, height, radius, 1, u, v, segments);
            context.LineTo(new Point(radius, height), true, true);
            AddCorner(context, width, height, radius, 2, u, v, segments);
            context.LineTo(new Point(0, radius), true, true);
            AddCorner(context, width, height, radius, 3, u, v, segments);
        }
        context.Close();
        return geometry;
    }

    private static void AddCorner(StreamGeometryContext context, double width, double height, double radius,
        int corner, double[] u, double[] v, int segments)
    {
        if (radius <= 0.01)
            return;
        var points = new Point[segments + 1];
        for (var i = 0; i <= segments; i++)
        {
            var cu = u[i] * radius;
            var cv = v[i] * radius;
            points[i] = corner switch
            {
                0 => new Point(width - cv, cu),
                1 => new Point(width - cu, height - cv),
                2 => new Point(cv, height - cu),
                _ => new Point(cu, cv)
            };
        }

        var startTangents = new[] { new Vector(1, 0), new Vector(0, 1), new Vector(-1, 0), new Vector(0, -1) };
        var endTangents = new[] { new Vector(0, 1), new Vector(-1, 0), new Vector(0, -1), new Vector(1, 0) };
        for (var i = 0; i < segments; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var ta = i == 0 ? startTangents[corner] : Unit(points[i + 1] - points[i - 1]);
            var tb = i + 1 == segments ? endTangents[corner] : Unit(points[i + 2] - points[i]);
            var handle = (b - a).Length * 0.42;
            context.BezierTo(a + ta * handle, b - tb * handle, b, true, true);
        }
    }

    private static Vector Unit(Vector value)
    {
        var length = value.Length;
        return length < 1e-4 ? new Vector() : value / length;
    }
}
