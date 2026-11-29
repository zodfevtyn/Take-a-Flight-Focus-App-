namespace TakeAFlight.App.Models;

public sealed class WorldAirport
{
    public int Id { get; init; }
    public required string Ident { get; init; }
    public required string Type { get; init; }
    public required string Name { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string Continent { get; init; } = "";
    public string CountryCode { get; init; } = "";
    public string CountryName { get; init; } = "";
    public string RegionCode { get; init; } = "";
    public string Municipality { get; init; } = "";
    public bool ScheduledService { get; init; }
    public string IcaoCode { get; init; } = "";
    public string IataCode { get; init; } = "";
    public string GpsCode { get; init; } = "";
    public string LocalCode { get; init; } = "";

    public string DisplayCode => string.IsNullOrWhiteSpace(IataCode) ? Ident : IataCode;
    public string Display => $"{DisplayCode}  {Name} · {CountryCode}";
}

public sealed record WorldRoute(int OriginId, int DestinationId);
