using System.IO;

namespace TakeAFlight.App.Services;

public static class GeographicTimeZones
{
    private static readonly Lazy<(string Tree, string[] Zones)> Data = new(Load);

    public static string FindZoneId(double latitude, double longitude)
    {
        if (!(latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180))
            throw new ArgumentOutOfRangeException(nameof(latitude), "Coordinates must be within geographic bounds.");
        if (latitude == 90)
            return "Etc/GMT";

        // PhotoStructure tz-lookup encodes a 48 × 24 root grid followed by quadtree nodes.
        var (tree, zones) = Data.Value;
        var x = (180 + longitude) * 48 / 360.00000000000006;
        var y = (90 - latitude) * 24 / 180.00000000000003;
        var column = (int)x;
        var row = (int)y;
        var value = Read(row * 96 + column * 2);
        var node = -1;
        var firstZone = 3136 - zones.Length;
        while (value < firstZone)
        {
            node += value + 1;
            x = (x - column) * 2;
            y = (y - row) * 2;
            column = (int)x;
            row = (int)y;
            value = Read(2304 + node * 8 + row * 4 + column * 2);
        }

        return zones[value - firstZone];

        int Read(int index) => tree[index] * 56 + tree[index + 1] - 1995;
    }

    public static TimeZoneInfo? FindZone(double latitude, double longitude) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(FindZoneId(latitude, longitude), out var zone) ? zone : null;

    private static (string, string[]) Load()
    {
        using var stream = typeof(GeographicTimeZones).Assembly.GetManifestResourceStream(
            "TakeAFlight.App.Assets.WorldData.geographic-time-zones.txt")
            ?? throw new InvalidOperationException("Geographic time-zone resource not found.");
        using var reader = new StreamReader(stream);
        var tree = reader.ReadLine() ?? throw new InvalidDataException("Geographic time-zone tree not found.");
        var zones = new List<string>();
        while (reader.ReadLine() is { } zone)
            zones.Add(zone);
        return (tree, zones.ToArray());
    }
}
