using System.Globalization;
using System.IO;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public sealed class WorldAirportRepository
{
    private static readonly Lazy<WorldAirportRepository> InstanceFactory = new(Load);
    private static readonly Lazy<Dictionary<string, string>> TimeZones = new(LoadTimeZones);
    private readonly Dictionary<int, WorldAirport> airportsById;
    private readonly Dictionary<string, WorldAirport> airportsByIata;
    private readonly Dictionary<string, WorldAirport> airportsByIcao;
    private readonly Dictionary<string, WorldAirport> airportsByIdent;
    private readonly Dictionary<string, WorldAirport> airportsByLocalCode;
    private readonly Dictionary<int, List<WorldRoute>> routesByAirport;
    private readonly HashSet<(int Origin, int Destination)> routePairs;

    private WorldAirportRepository(List<WorldAirport> airports, List<WorldRoute> routes)
    {
        Airports = airports;
        SelectableAirports = airports.Where(IsSelectableAirport).ToArray();
        Routes = routes;
        RouteAirportIds = routes.SelectMany(route => new[] { route.OriginId, route.DestinationId }).ToHashSet();
        routePairs = routes.Select(route => (route.OriginId, route.DestinationId)).ToHashSet();
        RouteAirports = airports.Where(airport => RouteAirportIds.Contains(airport.Id)).ToArray();
        airportsById = airports.ToDictionary(airport => airport.Id);
        airportsByIata = new Dictionary<string, WorldAirport>(StringComparer.OrdinalIgnoreCase);
        airportsByIcao = new Dictionary<string, WorldAirport>(StringComparer.OrdinalIgnoreCase);
        airportsByIdent = new Dictionary<string, WorldAirport>(StringComparer.OrdinalIgnoreCase);
        airportsByLocalCode = new Dictionary<string, WorldAirport>(StringComparer.OrdinalIgnoreCase);
        foreach (var airport in airports)
        {
            AddCode(airportsByIata, airport.IataCode, airport);
            AddCode(airportsByIcao, airport.IcaoCode, airport);
            AddCode(airportsByIcao, airport.GpsCode, airport);
            AddCode(airportsByIdent, airport.Ident, airport);
            AddCode(airportsByLocalCode, airport.LocalCode, airport);
        }

        routesByAirport = airports.ToDictionary(airport => airport.Id, _ => new List<WorldRoute>());
        foreach (var route in routes)
        {
            if (!routesByAirport.TryGetValue(route.OriginId, out var originRoutes) ||
                !routesByAirport.TryGetValue(route.DestinationId, out var destinationRoutes))
                continue;
            originRoutes.Add(route);
            destinationRoutes.Add(route);
        }
    }

    private static void AddCode(Dictionary<string, WorldAirport> lookup, string code, WorldAirport airport)
    {
        if (!string.IsNullOrWhiteSpace(code))
            lookup.TryAdd(code, airport);
    }

    public static WorldAirportRepository Instance => InstanceFactory.Value;

    public static TimeZoneInfo? FindTimeZone(Airport airport)
    {
        var zoneId = TimeZones.Value.GetValueOrDefault(airport.Icao) ?? TimeZones.Value.GetValueOrDefault(airport.Iata);
        return zoneId is not null && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone) ? zone : null;
    }

    private static Dictionary<string, string> LoadTimeZones()
    {
        using var stream = OpenResource("airport-time-zones.txt");
        using var reader = new StreamReader(stream);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
                continue;
            var separator = line.IndexOf('|');
            if (separator > 0)
                result[line[..separator]] = line[(separator + 1)..];
        }
        return result;
    }
    public IReadOnlyList<WorldAirport> Airports { get; }
    public IReadOnlyList<WorldAirport> SelectableAirports { get; }
    public IReadOnlyList<WorldRoute> Routes { get; }
    public int AirportCount => Airports.Count;
    public int RouteCount => Routes.Count;
    public IReadOnlySet<int> RouteAirportIds { get; }
    public IReadOnlyList<WorldAirport> RouteAirports { get; }

    public bool HasRoute(int originId, int destinationId)
        => routePairs.Contains((Math.Min(originId, destinationId), Math.Max(originId, destinationId)));

    private static bool IsSelectableAirport(WorldAirport airport)
        => airport.Type is "large_airport" or "medium_airport" or "small_airport" or "airport"
            || (airport.Type == "seaplane_base" && airport.ScheduledService);

    public IEnumerable<WorldAirport> SelectableAirportsFor(LocationSelection selection)
    {
        return SelectableAirports.Where(airport => selection.Kind switch
        {
            LocationKind.Airport => airport.Id == selection.AirportId,
            LocationKind.City => string.Equals(airport.Municipality, selection.Label, StringComparison.OrdinalIgnoreCase) &&
                                 string.Equals(airport.CountryCode, selection.CountryCode, StringComparison.OrdinalIgnoreCase),
            LocationKind.Country => string.Equals(airport.CountryCode, selection.CountryCode, StringComparison.OrdinalIgnoreCase),
            _ => false
        });
    }

    public IReadOnlyList<WorldAirport> RouteAirportsFor(LocationSelection selection)
        => SelectableAirportsFor(selection).Where(airport => RouteAirportIds.Contains(airport.Id)).ToArray();

    public WorldAirport? FindAirport(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        var normalized = code.Trim();
        return airportsByIata.GetValueOrDefault(normalized)
            ?? airportsByIcao.GetValueOrDefault(normalized)
            ?? airportsByIdent.GetValueOrDefault(normalized)
            ?? airportsByLocalCode.GetValueOrDefault(normalized);
    }

    public IReadOnlyList<WorldRoute> GetRoutes(string code)
    {
        var airport = FindAirport(code);
        return airport is null ? Array.Empty<WorldRoute>() : routesByAirport[airport.Id];
    }

    public IReadOnlyList<WorldRoute> GetRoutes(int airportId)
        => routesByAirport.TryGetValue(airportId, out var routes) ? routes : Array.Empty<WorldRoute>();

    public WorldAirport? GetAirport(int airportId) => airportsById.GetValueOrDefault(airportId);

    private static WorldAirportRepository Load()
    {
        var airports = LoadAirports();
        var routes = LoadRoutes();
        return new WorldAirportRepository(airports, routes);
    }

    private static List<WorldAirport> LoadAirports()
    {
        using var stream = OpenResource("world-airports.txt");
        using var reader = new StreamReader(stream);
        var airports = new List<WorldAirport>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("id|", StringComparison.Ordinal))
                continue;
            var fields = line.Split('|');
            if (fields.Length < 16)
                continue;
            airports.Add(new WorldAirport
            {
                Id = int.Parse(fields[0], CultureInfo.InvariantCulture),
                Ident = fields[1],
                Type = fields[2],
                Name = fields[3],
                Latitude = double.Parse(fields[4], CultureInfo.InvariantCulture),
                Longitude = double.Parse(fields[5], CultureInfo.InvariantCulture),
                Continent = fields[6],
                CountryCode = fields[7],
                CountryName = fields[15],
                RegionCode = fields[8],
                Municipality = fields[9],
                ScheduledService = fields[10] == "1",
                IcaoCode = fields[11],
                IataCode = fields[12],
                GpsCode = fields[13],
                LocalCode = fields[14]
            });
        }
        return airports;
    }

    private static List<WorldRoute> LoadRoutes()
    {
        using var stream = OpenResource("world-routes.txt");
        using var reader = new StreamReader(stream);
        var routes = new List<WorldRoute>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("origin_id|", StringComparison.Ordinal))
                continue;
            var fields = line.Split('|');
            if (fields.Length < 2)
                continue;
            routes.Add(new WorldRoute(
                int.Parse(fields[0], CultureInfo.InvariantCulture),
                int.Parse(fields[1], CultureInfo.InvariantCulture)));
        }
        return routes;
    }

    private static Stream OpenResource(string fileName)
        => typeof(WorldAirportRepository).Assembly.GetManifestResourceStream($"TakeAFlight.App.Assets.WorldData.{fileName}")
            ?? throw new InvalidOperationException($"World data resource not found: {fileName}");
}
