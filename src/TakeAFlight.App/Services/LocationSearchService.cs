using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public sealed class LocationSearchService(WorldAirportRepository repository)
{
    public IReadOnlyList<LocationSearchResult> Search(string query, LocationSelection? opposite, bool descending = false)
    {
        var eligible = GetEligibleAirports(opposite).Select(repository.GetAirport).OfType<WorldAirport>().ToArray();
        if (eligible.Length == 0)
            return Array.Empty<LocationSearchResult>();
        query = query.Trim();
        var results = new List<LocationSearchResult>();
        if (query.Length == 0)
        {
            results.AddRange(GroupCountries(eligible, descending: descending).Take(12));
        }
        else
        {
            results.AddRange(GroupCountries(eligible, query, descending));
            results.AddRange(GroupCities(eligible, query, descending));
            foreach (var airport in eligible)
            {
                if (MatchesAirport(airport, query))
                    results.Add(new LocationSearchResult(LocationSelection.Airport(airport), [airport]));
            }
        }

        var ordered = results
            .GroupBy(result => (result.Kind, result.Selection.CountryCode, result.Selection.Label))
            .Select(group => group.First())
            .OrderBy(result => query.Length > 0 && result.Kind == LocationKind.Airport ? 0 : 1)
            .ThenBy(result => result.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(result => result.Code, StringComparer.OrdinalIgnoreCase)
            .AsEnumerable();
        return (descending ? ordered.Reverse() : ordered).ToArray();
    }

    public IReadOnlyList<RouteChoice> ResolveRoutes(LocationSelection origin, LocationSelection destination, int limit = 100)
    {
        var origins = repository.RouteAirportsFor(origin);
        var destinations = repository.RouteAirportsFor(destination);
        if (origins.Count == 0 || destinations.Count == 0)
            return Array.Empty<RouteChoice>();
        var destinationIds = destinations.Select(airport => airport.Id).ToHashSet();
        var choices = new List<RouteChoice>();
        foreach (var airport in origins)
        {
            foreach (var route in repository.GetRoutes(airport.Id))
            {
                var otherId = route.OriginId == airport.Id ? route.DestinationId : route.OriginId;
                if (!destinationIds.Contains(otherId))
                    continue;
                var other = repository.GetAirport(otherId)!;
                choices.Add(new RouteChoice(airport, other)
                {
                    DistanceKm = RouteDistance.Between(airport, other)
                });
            }
        }
        var resolved = choices
            .GroupBy(choice => (choice.Origin.Id, choice.Destination.Id))
            .Select(group => group.First())
            .OrderBy(choice => choice.DistanceKm)
            .ThenBy(choice => choice.Label);
        return (limit > 0 ? resolved.Take(limit) : resolved).ToArray();
    }

    private HashSet<int> GetEligibleAirports(LocationSelection? opposite)
    {
        if (opposite is null)
            return repository.RouteAirportIds.ToHashSet();
        var result = new HashSet<int>();
        foreach (var airport in repository.RouteAirportsFor(opposite))
        {
            foreach (var route in repository.GetRoutes(airport.Id))
            {
                result.Add(route.OriginId);
                result.Add(route.DestinationId);
            }
        }
        result.RemoveWhere(id => id == opposite.AirportId);
        return result;
    }

    private static IEnumerable<LocationSearchResult> GroupCountries(IReadOnlyCollection<WorldAirport> airports, string? query = null, bool descending = false)
    {
        return airports
            .GroupBy(airport => airport.CountryCode)
            .Where(group =>
            {
                var first = group.First();
                var name = string.IsNullOrWhiteSpace(first.CountryName) ? first.CountryCode : first.CountryName;
                return query is null || Contains(name, query) || Contains(group.Key, query);
            })
            .OrderBy(group => group.First().CountryName)
            .Select(group => new LocationSearchResult(
                LocationSelection.Country(group.Key, string.IsNullOrWhiteSpace(group.First().CountryName) ? group.Key : group.First().CountryName),
                group.OrderBy(airport => airport.Municipality, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(airport => airport.Name, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                Descending = descending
            });
    }

    private static IEnumerable<LocationSearchResult> GroupCities(IReadOnlyCollection<WorldAirport> airports, string query, bool descending)
        => airports
            .Where(airport => Contains(airport.Municipality, query))
            .GroupBy(airport => (airport.CountryCode.ToUpperInvariant(), airport.Municipality.ToUpperInvariant()))
            .OrderBy(group => group.First().Municipality)
            .Select(group => new LocationSearchResult(
                LocationSelection.Place(group.First().CountryCode, group.First().Municipality, group.First().CountryName),
                group.OrderBy(airport => airport.Name, StringComparer.OrdinalIgnoreCase).ToArray())
            {
                Descending = descending
            });

    private static bool MatchesAirport(WorldAirport airport, string query)
        => Contains(airport.Name, query) || Contains(airport.Municipality, query) ||
           Contains(airport.IataCode, query) || Contains(airport.IcaoCode, query) ||
           Contains(airport.GpsCode, query) || Contains(airport.Ident, query) || Contains(airport.LocalCode, query);

    private static bool Contains(string value, string query)
        => value.Contains(query, StringComparison.OrdinalIgnoreCase);
}
