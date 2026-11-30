namespace TakeAFlight.App.Models;

public enum LocationKind { Country, City, Airport }

public sealed record LocationSelection(LocationKind Kind, string Label, string CountryCode, int AirportId = 0, string City = "", string AirportCode = "", string CountryName = "")
{
    public bool IsBroad => Kind != LocationKind.Airport;
    public string DisplayLabel => Kind switch
    {
        LocationKind.Airport => $"{(string.IsNullOrWhiteSpace(City) ? CountryName : City)} · {AirportCode}",
        LocationKind.City => string.IsNullOrWhiteSpace(CountryName) ? Label : $"{Label} · {CountryName}",
        _ => string.IsNullOrWhiteSpace(CountryName) ? Label : CountryName
    };

    public static LocationSelection Country(string code, string name) => new(LocationKind.Country, name, code, CountryName: name);
    public static LocationSelection Place(string code, string city, string countryName = "") => new(LocationKind.City, city, code, City: city, CountryName: countryName);
    public static LocationSelection Airport(WorldAirport airport) => new(LocationKind.Airport, airport.Name, airport.CountryCode, airport.Id, airport.Municipality, airport.DisplayCode, airport.CountryName);
}

public sealed record LocationSearchResult(LocationSelection Selection, IReadOnlyList<WorldAirport> Airports)
{
    public LocationKind Kind => Selection.Kind;
    public string Title => Selection.Label;
    public string Subtitle => Selection.Kind switch
    {
        LocationKind.Country => $"{Selection.CountryCode} · {Airports.Count} airports",
        LocationKind.City => string.IsNullOrWhiteSpace(Selection.CountryName) ? Selection.CountryCode : Selection.CountryName,
        _ => ""
    };
    public string Code => Selection.Kind == LocationKind.Airport ? Selection.AirportCode : Selection.CountryCode;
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
            return groups.Select(group => new LocationSearchResult(LocationSelection.Place(Selection.CountryCode, group.Key, Selection.CountryName), group.ToArray())).ToArray();
        }
    }
}

public sealed record RouteChoice(WorldAirport Origin, WorldAirport Destination)
{
    public double DistanceKm { get; init; }
    public string Label => $"{Origin.DisplayCode} → {Destination.DisplayCode}";
    public string CityLabel => $"{Origin.Municipality} → {Destination.Municipality}";
}
