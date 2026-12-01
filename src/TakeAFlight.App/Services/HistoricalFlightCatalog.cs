using System.Globalization;
using System.IO;
using System.IO.Compression;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

internal static class HistoricalFlightCatalog
{
    private static readonly Lazy<Dictionary<(string Origin, string Destination), List<Entry>>> Flights = new(Load);

    public static IEnumerable<RouteChoice> ResolveRoutes(
        WorldAirportRepository repository, LocationSelection origin, LocationSelection destination)
    {
        var origins = repository.SelectableAirportsFor(origin).Select(airport => airport.Id).ToHashSet();
        var destinations = repository.SelectableAirportsFor(destination).Select(airport => airport.Id).ToHashSet();
        foreach (var pair in Flights.Value.Keys)
        {
            if (repository.FindAirport(pair.Origin) is { } from && origins.Contains(from.Id) &&
                repository.FindAirport(pair.Destination) is { } to && destinations.Contains(to.Id))
                yield return new RouteChoice(from, to) { DistanceKm = RouteDistance.Between(from, to) };
        }
    }

    public static IReadOnlyList<FlightOption> FindFlights(RouteChoice pair, IReadOnlyList<RouteDefinition> demoRoutes)
    {
        if (!Flights.Value.TryGetValue((pair.Origin.IataCode, pair.Destination.IataCode), out var entries))
            return [];

        var distance = RouteDistance.Between(pair.Origin, pair.Destination);
        return entries.Select(entry =>
        {
            var flightNumber = entry.Code + " " + entry.Number;
            // The demo catalog can supply a reference type only for the same flight and route.
            var demoAircraft = entry.Aircraft.Length == 0
                ? demoRoutes.FirstOrDefault(route => route.AirlineCode == entry.Code &&
                    route.FlightPrefix.StartsWith(entry.Code + " ", StringComparison.Ordinal) &&
                    route.FlightPrefix[(entry.Code.Length + 1)..].TrimStart('0') == entry.Number.TrimStart('0'))?.Aircraft
                : null;
            var aircraft = demoAircraft ?? entry.Aircraft;
            var route = new RouteDefinition
            {
                Origin = pair.Origin.IataCode, Destination = pair.Destination.IataCode,
                AirlineName = entry.Airline, AirlineCode = entry.Code, Aircraft = aircraft,
                DurationMinutes = entry.DurationMinutes, Departures = [(int)entry.Departure.TimeOfDay.TotalMinutes],
                FlightPrefix = flightNumber
            };
            return new FlightOption
            {
                Route = route, FlightNumber = flightNumber, AirlineName = entry.Airline, Aircraft = aircraft,
                AircraftIsEstimated = demoAircraft is not null,
                Departure = entry.Departure.TimeOfDay, Arrival = entry.Arrival,
                DepartureLocal = entry.Departure, Source = entry.Source,
                OriginCity = pair.Origin.Municipality, DestinationCity = pair.Destination.Municipality,
                DistanceKm = distance, UtcOffsetDifference = entry.OffsetMinutes / 60.0
            };
        }).ToArray();
    }

    private static Dictionary<(string Origin, string Destination), List<Entry>> Load()
    {
        const string resource = "TakeAFlight.App.Assets.WorldData.historical-flights.txt.gz";
        using var stream = typeof(HistoricalFlightCatalog).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing resource: {resource}");
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        var flights = new Dictionary<(string Origin, string Destination), List<Entry>>();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('|');
            var source = fields[0] switch
            {
                "HK" => "Historical HKIA · non-HKG times estimated",
                "BR" => "Historical ANAC timetable",
                "US" => "Historical BTS timetable",
                _ => throw new InvalidDataException($"Unknown flight source: {fields[0]}")
            };
            var pair = (fields[1], fields[2]);
            if (!flights.TryGetValue(pair, out var entries))
                flights.Add(pair, entries = []);
            entries.Add(new Entry(source, fields[3], fields[4], fields[5],
                DateTime.ParseExact(fields[6], "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
                TimeSpan.ParseExact(fields[7], @"hh\:mm", CultureInfo.InvariantCulture),
                int.Parse(fields[8], CultureInfo.InvariantCulture), int.Parse(fields[9], CultureInfo.InvariantCulture),
                fields.Length > 10 ? fields[10] : ""));
        }
        return flights;
    }

    private sealed record Entry(string Source, string Code, string Airline, string Number,
        DateTime Departure, TimeSpan Arrival, int DurationMinutes, int OffsetMinutes, string Aircraft);
}
