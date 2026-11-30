using System.IO;
using System.Text.Json;

namespace TakeAFlight.App.Services;

public sealed record AirlineColorInfo(string Code, string BrandColor, string UsageColor, string SourceFile);

public static class AirlineColorCatalog
{
    public static AirlineColorInfo Default { get; } = new("", "#808080", "#595959", "");

    private static readonly Lazy<Dictionary<string, AirlineColorInfo>> Colors = new(Load);

    public static AirlineColorInfo Get(string? airlineCode)
    {
        if (string.IsNullOrWhiteSpace(airlineCode) || !Colors.Value.TryGetValue(airlineCode.Trim().ToUpperInvariant(), out var color))
            return Default;
        return color;
    }

    private static Dictionary<string, AirlineColorInfo> Load()
    {
        var colors = new Dictionary<string, AirlineColorInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = typeof(AirlineColorCatalog).Assembly.GetManifestResourceStream("TakeAFlight.App.Assets.Airlines.airline-colors.json")
                ?? throw new InvalidDataException("Airline color manifest not found.");
            var entries = JsonSerializer.Deserialize<List<AirlineColorInfo>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new JsonException("Airline color manifest is empty.");
            foreach (var entry in entries)
            {
                if (entry is not null && !string.IsNullOrWhiteSpace(entry.Code) && IsHexColor(entry.BrandColor) && IsHexColor(entry.UsageColor))
                    colors[entry.Code.Trim()] = entry;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or NotSupportedException)
        {
            // Missing or malformed data must not prevent flights from rendering.
            return colors;
        }
        return colors;
    }

    private static bool IsHexColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);
}
