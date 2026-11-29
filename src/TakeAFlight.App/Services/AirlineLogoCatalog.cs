using System.IO;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public static class AirlineLogoCatalog
{
    private static readonly Lazy<Dictionary<string, (string Light, string Dark)>> Logos = new(Load);

    public static string? GetPath(string? airlineCode, bool dark = false)
    {
        if (string.IsNullOrWhiteSpace(airlineCode) || !Logos.Value.TryGetValue(airlineCode.Trim().ToUpperInvariant(), out var files))
            return null;
        var file = dark ? files.Dark : files.Light;
        return $"pack://application:,,,/TakeAFlight;component/Assets/Airlines/{file}";
    }

    private static Dictionary<string, (string Light, string Dark)> Load()
    {
        using var stream = typeof(AirlineLogoCatalog).Assembly.GetManifestResourceStream("TakeAFlight.App.Assets.Airlines.available-logos.txt")
            ?? throw new InvalidOperationException("Airline logo manifest not found.");
        using var reader = new StreamReader(stream);
        var logos = new Dictionary<string, (string Light, string Dark)>(StringComparer.OrdinalIgnoreCase);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;
            var fields = line.Split('|');
            if (fields.Length == 3)
                logos[fields[0]] = (fields[1], fields[2]);
        }
        return logos;
    }
}
