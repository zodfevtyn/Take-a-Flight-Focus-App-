using System.IO;
using System.Text.Json;
using SkiaSharp;

namespace TakeAFlight.App.Rendering;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 FromLatLon(double latitude, double longitude)
    {
        var lat = latitude * Math.PI / 180;
        var lon = longitude * Math.PI / 180;
        var cosLat = Math.Cos(lat);
        return new Vec3(cosLat * Math.Sin(lon), Math.Sin(lat), cosLat * Math.Cos(lon));
    }

    public double Dot(Vec3 other) => X * other.X + Y * other.Y + Z * other.Z;

    public double Length => Math.Sqrt(Dot(this));

    public Vec3 Normalized()
    {
        var length = Length;
        return length < 1e-9 ? this : new Vec3(X / length, Y / length, Z / length);
    }

    public static Vec3 Lerp(Vec3 start, Vec3 end, double amount)
        => new Vec3(start.X + (end.X - start.X) * amount, start.Y + (end.Y - start.Y) * amount, start.Z + (end.Z - start.Z) * amount).Normalized();

    public static Vec3 Slerp(Vec3 start, Vec3 end, double amount)
    {
        var dot = Math.Clamp(start.Dot(end), -1, 1);
        var omega = Math.Acos(dot);
        if (omega < 1e-6)
            return Lerp(start, end, amount);
        var sinOmega = Math.Sin(omega);
        var a = Math.Sin((1 - amount) * omega) / sinOmega;
        var b = Math.Sin(amount * omega) / sinOmega;
        return new Vec3(start.X * a + end.X * b, start.Y * a + end.Y * b, start.Z * a + end.Z * b).Normalized();
    }
}

public sealed class LandPolygon(Vec3[] outer, Vec3[][] holes)
{
    public Vec3[] Outer { get; } = outer;
    public Vec3[][] Holes { get; } = holes;
}

public static class GlobeGeometry
{
    public static IReadOnlyList<LandPolygon> LoadLand(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        var polygons = new List<LandPolygon>();
        if (!document.RootElement.TryGetProperty("features", out var features))
            return polygons;

        foreach (var feature in features.EnumerateArray())
        {
            if (!feature.TryGetProperty("geometry", out var geometry))
                continue;
            if (geometry.TryGetProperty("geometries", out var geometries) && geometries.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in geometries.EnumerateArray())
                    AddGeometry(child, polygons);
            }
            else if (geometry.TryGetProperty("coordinates", out var coordinates))
            {
                AddGeometry(coordinates, polygons);
            }
        }
        return polygons;
    }

    private static void AddGeometry(JsonElement geometry, List<LandPolygon> polygons)
    {
        if (geometry.ValueKind != JsonValueKind.Array || geometry.GetArrayLength() == 0)
            return;
        if (IsCoordinate(geometry[0]))
        {
            polygons.Add(new LandPolygon(ParseRing(geometry), []));
        }
        else if (geometry[0].ValueKind == JsonValueKind.Array && geometry[0].GetArrayLength() > 0 && IsCoordinate(geometry[0][0]))
        {
            var outer = ParseRing(geometry[0]);
            var holes = geometry.EnumerateArray().Skip(1).Select(ParseRing).ToArray();
            polygons.Add(new LandPolygon(outer, holes));
        }
        else
        {
            foreach (var polygon in geometry.EnumerateArray())
                AddGeometry(polygon, polygons);
        }
    }

    private static bool IsCoordinate(JsonElement element)
        => element.ValueKind == JsonValueKind.Array && element.GetArrayLength() >= 2 &&
           element[0].ValueKind == JsonValueKind.Number && element[1].ValueKind == JsonValueKind.Number;

    private static Vec3[] ParseRing(JsonElement ring)
    {
        var points = new List<Vec3>();
        foreach (var coordinate in ring.EnumerateArray())
        {
            if (!IsCoordinate(coordinate))
                continue;
            points.Add(Vec3.FromLatLon(coordinate[1].GetDouble(), coordinate[0].GetDouble()));
        }
        return points.ToArray();
    }

    public static (double X, double Y, double Z) View(Vec3 point, double centerLongitude, double centerLatitude)
    {
        var lon = -centerLongitude * Math.PI / 180;
        var cos = Math.Cos(lon);
        var sin = Math.Sin(lon);
        var x = point.X * cos + point.Z * sin;
        var z = -point.X * sin + point.Z * cos;
        var y = point.Y;
        var lat = centerLatitude * Math.PI / 180;
        cos = Math.Cos(lat);
        sin = Math.Sin(lat);
        var viewY = y * cos - z * sin;
        var viewZ = y * sin + z * cos;
        return (x, viewY, viewZ);
    }

    public static SKPoint Project(Vec3 point, double centerLongitude, double centerLatitude, float centerX, float centerY, float radius, float zoom)
    {
        var (x, y, _) = View(point, centerLongitude, centerLatitude);
        return new SKPoint(centerX + (float)x * radius * zoom, centerY - (float)y * radius * zoom);
    }

    public static bool IsVisible(Vec3 point, double centerLongitude, double centerLatitude)
        => View(point, centerLongitude, centerLatitude).Z >= 0;

    public static Vec3[] ClipToHorizon(Vec3[] polygon, double centerLongitude, double centerLatitude)
    {
        if (polygon.Length < 3)
            return [];
        var output = new List<Vec3>(polygon.Length + 4);
        var previous = polygon[^1];
        var previousView = View(previous, centerLongitude, centerLatitude);
        var previousInside = previousView.Z >= 0;

        foreach (var current in polygon)
        {
            var currentView = View(current, centerLongitude, centerLatitude);
            var currentInside = currentView.Z >= 0;
            if (currentInside != previousInside)
            {
                var t = previousView.Z / (previousView.Z - currentView.Z);
                output.Add(Vec3.Lerp(previous, current, t));
            }
            if (currentInside)
                output.Add(current);
            previous = current;
            previousView = currentView;
            previousInside = currentInside;
        }
        return output.ToArray();
    }

    public static Vec3[] GreatCircle(double startLat, double startLon, double endLat, double endLon, int segments = 96)
    {
        var start = Vec3.FromLatLon(startLat, startLon);
        var end = Vec3.FromLatLon(endLat, endLon);
        return Enumerable.Range(0, segments + 1).Select(i => Vec3.Slerp(start, end, (double)i / segments)).ToArray();
    }

    public static (double Latitude, double Longitude) ToLatLon(Vec3 point)
        => (Math.Asin(Math.Clamp(point.Y, -1, 1)) * 180 / Math.PI,
            Math.Atan2(point.X, point.Z) * 180 / Math.PI);

    public static double DeltaLongitude(double longitude, double centerLongitude)
        => ((longitude - centerLongitude + 540) % 360) - 180;

    public static double MidLongitude(double first, double second)
        => first + DeltaLongitude(second, first) / 2;

    public static double ShortestAngle(double current, double target)
        => ((target - current + 540) % 360) - 180;

    public static Vec3 PositionOnRoute(Vec3[] route, double progress)
    {
        var scaled = Math.Clamp(progress, 0, 1) * (route.Length - 1);
        var index = (int)scaled;
        if (index >= route.Length - 1)
            return route[^1];
        return Vec3.Slerp(route[index], route[index + 1], scaled - index);
    }
}
