using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using TakeAFlight.App.Services;

namespace TakeAFlight.App.Models;

public enum AppPage { Home, Focus, Passport }
public enum SidebarPage { Home, Results }

public sealed class Airport
{
    public required string Iata { get; init; }
    public required string Icao { get; init; }
    public required string City { get; init; }
    public required string CityEnglish { get; init; }
    public required string Country { get; init; }
    public required string CountryCode { get; init; }
    public required double Latitude { get; init; }
    public required double Longitude { get; init; }
    public double UtcOffset { get; init; }

    public string Display => $"{Iata}  {CityEnglish} · {CountryCode}";
    public string SearchText => $"{Iata} {Icao} {City} {CityEnglish} {Country}".ToLowerInvariant();
}

public sealed class RouteDefinition
{
    public required string Origin { get; init; }
    public required string Destination { get; init; }
    public required string AirlineName { get; init; }
    public required string AirlineCode { get; init; }
    public required string Aircraft { get; init; }
    public required int DurationMinutes { get; init; }
    public required int[] Departures { get; init; }
    public string FlightPrefix { get; init; } = "";
    public string Accent { get; init; } = "#78E6D5";
    public string AirlineDisplayName => AirlineNames.GetValueOrDefault(AirlineCode, AirlineName);

    private static readonly Dictionary<string, string> AirlineNames = new()
    {
        ["NH"] = "All Nippon Airways", ["JL"] = "Japan Airlines", ["MU"] = "China Eastern",
        ["CA"] = "Air China", ["CZ"] = "China Southern", ["HX"] = "Hong Kong Airlines",
        ["BR"] = "EVA Air", ["KE"] = "Korean Air", ["FM"] = "Shanghai Airlines",
        ["SQ"] = "Singapore Airlines", ["TG"] = "Thai Airways", ["CX"] = "Cathay Pacific",
        ["VN"] = "Vietnam Airlines", ["AI"] = "Air India", ["EK"] = "Emirates",
        ["QR"] = "Qatar Airways", ["TK"] = "Turkish Airlines", ["LH"] = "Lufthansa",
        ["VS"] = "Virgin Atlantic", ["BA"] = "British Airways", ["AF"] = "Air France",
        ["KL"] = "KLM", ["AA"] = "American Airlines", ["ITA"] = "ITA Airways",
        ["LX"] = "Swiss", ["EI"] = "Aer Lingus", ["TP"] = "TAP Air Portugal",
        ["SK"] = "SAS", ["DY"] = "Norwegian", ["AY"] = "Finnair", ["LO"] = "LOT Polish Airlines",
        ["OK"] = "Czech Airlines", ["SU"] = "Aeroflot", ["QF"] = "Qantas",
        ["KQ"] = "Kenya Airways", ["ET"] = "Ethiopian Airlines", ["AS"] = "Alaska Airlines",
        ["UA"] = "United Airlines", ["DL"] = "Delta", ["B6"] = "JetBlue",
        ["AC"] = "Air Canada", ["AR"] = "Aerolíneas Argentinas", ["AV"] = "Avianca",
        ["LA"] = "LATAM", ["SA"] = "South African Airways", ["OS"] = "Austrian Airlines"
    };
}

public sealed class FlightOption
{
    public required RouteDefinition Route { get; init; }
    public required TimeSpan Departure { get; init; }
    public required TimeSpan Arrival { get; init; }
    public required string FlightNumber { get; init; }
    public required string AirlineName { get; init; }
    public required string Aircraft { get; init; }
    public required DateTime DepartureLocal { get; init; }
    public required string Source { get; init; }
    public bool AircraftIsEstimated { get; init; }
    public double DistanceKm { get; init; }
    public string OriginCity { get; set; } = "";
    public string DestinationCity { get; set; } = "";
    public double UtcOffsetDifference { get; set; }
    public string DepartureLabel => Departure.ToString(@"hh\:mm");
    public string ArrivalLabel => Arrival.ToString(@"hh\:mm");
    public string DepartureCardLabel => DateTime.Today.Add(Departure).ToString("h:mmtt", CultureInfo.InvariantCulture);
    public string ArrivalCardLabel => DateTime.Today.Add(Arrival).ToString("h:mmtt", CultureInfo.InvariantCulture);
    public string DurationLabel => $"{Route.DurationMinutes / 60}h {Route.DurationMinutes % 60:D2}m";
    public int DurationHours => Route.DurationMinutes / 60;
    public int DurationRemainderMinutes => Route.DurationMinutes % 60;
    [JsonIgnore]
    public string AircraftDisplayName
    {
        get
        {
            var name = Aircraft?.Trim() switch
            {
                null or "" or "Aircraft TBD" or "Schedule unavailable" => "",
                "A19N" => "A319neo", "A20N" => "A320neo", "A21N" => "A321neo",
                "A332" => "A330-200", "A333" => "A330-300", "A338" => "A330-800", "A339" => "A330-900",
                "A359" => "A350-900", "A35K" => "A350-1000", "A388" => "A380-800",
                "B37M" => "B737 MAX 7", "B38M" => "B737 MAX 8", "B39M" => "B737 MAX 9",
                "B736" => "B737-600", "B737" => "B737-700", "B738" => "B737-800", "B739" => "B737-900",
                "B752" => "B757-200", "B753" => "B757-300", "B763" => "B767-300", "B764" => "B767-400",
                "B772" => "B777-200", "B77L" => "B777-200LR", "B773" => "B777-300", "B77W" => "B777-300ER",
                "B788" => "B787-8", "B789" => "B787-9", "B78X" => "B787-10",
                "BCS1" => "A220-100", "BCS3" => "A220-300", "E75L" or "E75S" => "E175",
                "CRJ7" => "CRJ700", "CRJ9" => "CRJ900",
                var type => type
            };
            return AircraftIsEstimated && name.Length > 0 ? "≈" + name : name;
        }
    }

    public string AircraftFlightLabel
    {
        get
        {
            var aircraft = AircraftDisplayName;
            var number = FlightNumber.Replace(" ", string.Empty);
            return aircraft.Length == 0 ? number : $"{aircraft}·{number}";
        }
    }

    [JsonIgnore]
    public string DetailsSource => AircraftIsEstimated ? Source + " · reference aircraft from demo catalog" : Source;
    public string UtcOffsetLabel => Math.Abs(UtcOffsetDifference) < 0.01
        ? ""
        : $"{(UtcOffsetDifference > 0 ? "+" : "-")}{Math.Abs(UtcOffsetDifference):0.#}";
    [JsonIgnore]
    public string? AirlineLogoLight => AirlineLogoCatalog.GetPath(Route.AirlineCode);
    [JsonIgnore]
    public string? AirlineLogoDark => AirlineLogoCatalog.GetPath(Route.AirlineCode, true);
    [JsonIgnore]
    public string AirlineBrandColor => AirlineColorCatalog.Get(Route.AirlineCode).BrandColor;
    [JsonIgnore]
    public string AirlineUsageColor => AirlineColorCatalog.Get(Route.AirlineCode).UsageColor;
    [JsonIgnore]
    public bool HasAirlineLogo => AirlineLogoLight is not null;
    [JsonIgnore]
    public string AirlineBadge => Route.AirlineCode.Length <= 3 ? Route.AirlineCode : Route.AirlineCode[..2];
}

public sealed class FocusSession
{
    public required string Id { get; init; }
    public required FlightOption Flight { get; init; }
    public required int FocusMinutes { get; init; }
    public required DateTime StartedAt { get; init; }
    public DateTime ArrivedAt { get; set; }
    public required string Seat { get; init; }
    public required string Gate { get; init; }
    public required string BoardingPass { get; init; }
    public double DistanceKm { get; set; }
    [JsonIgnore]
    public string DistanceLabel => DistanceKm > 0 ? $"{DistanceKm:N0} km" : "—";
}

public sealed class RecentRoute
{
    public required FlightOption Flight { get; init; }
    public double DistanceKm { get; init; }
    public DateTime LastUsedAt { get; init; }
    public string RouteLabel => $"{Flight.Route.Origin} → {Flight.Route.Destination}";
    public string DistanceLabel => DistanceKm > 0 ? $"{DistanceKm:N0} km" : "—";
}

public sealed class GlobeRoute
{
    public required string Origin { get; init; }
    public required string Destination { get; init; }
    public required double StartLat { get; init; }
    public required double StartLon { get; init; }
    public required double EndLat { get; init; }
    public required double EndLon { get; init; }
    public required string Accent { get; init; }
    public double Phase { get; init; }
    public double Speed { get; init; }
    public double DistanceKm { get; init; }
}
