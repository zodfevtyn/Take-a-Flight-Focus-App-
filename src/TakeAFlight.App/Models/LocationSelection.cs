namespace TakeAFlight.App.Models;

public enum LocationKind { Country, City, Airport }

public sealed record LocationSelection(LocationKind Kind, string Label, string CountryCode, int AirportId = 0, string City = "")
{
    public bool IsBroad => Kind != LocationKind.Airport;

    public static LocationSelection Country(string code, string name) => new(LocationKind.Country, name, code);
    public static LocationSelection Place(string code, string city) => new(LocationKind.City, city, code, City: city);
    public static LocationSelection Airport(WorldAirport airport) => new(LocationKind.Airport, airport.Name, airport.CountryCode, airport.Id, airport.Municipality);
}

public sealed record LocationSearchResult(LocationSelection Selection, IReadOnlyList<WorldAirport> Airports)
{
    public LocationKind Kind => Selection.Kind;
    public string Title => Selection.Label;
    public string Subtitle => Selection.Kind switch
    {
        LocationKind.Country => $"{Selection.CountryCode} · {Airports.Count} airports",
        LocationKind.City => $"{Selection.Label} · {Selection.CountryCode}",
        _ => Selection.Label
    };
    public string Code => Airports.FirstOrDefault()?.DisplayCode ?? Selection.CountryCode;
    public bool Descending { get; init; }
    public IReadOnlyList<WorldAirport> DisplayAirports => Descending ? Airports.Reverse().ToArray() : Airports;
    public IReadOnlyList<LocationSearchResult> Cities
    {
        get
        {
            var groups = Airports
                .Where(airport => !string.IsNullOrWhiteSpace(airport.Municipality))
                .GroupBy(airport => airport.Municipality, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .AsEnumerable();
            if (Descending)
                groups = groups.Reverse();
            return groups.Select(group => new LocationSearchResult(LocationSelection.Place(Selection.CountryCode, group.Key), group.ToArray())).ToArray();
        }
    }
}

public sealed record RouteChoice(WorldAirport Origin, WorldAirport Destination)
{
    public double DistanceKm { get; init; }
    public string Label => $"{Origin.DisplayCode} → {Destination.DisplayCode}";
    public string CityLabel => $"{Origin.Municipality} → {Destination.Municipality}";
}
