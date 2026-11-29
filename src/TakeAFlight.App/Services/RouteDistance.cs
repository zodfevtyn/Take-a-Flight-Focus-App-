using System.Globalization;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public static class RouteDistance
{
    private const double EarthRadiusKm = 6371.0088;

    public static double Between(Airport origin, Airport destination)
    {
        var latitude1 = origin.Latitude * Math.PI / 180;
        var latitude2 = destination.Latitude * Math.PI / 180;
        var deltaLatitude = latitude2 - latitude1;
        var deltaLongitude = (destination.Longitude - origin.Longitude) * Math.PI / 180;
        var haversine = Math.Sin(deltaLatitude / 2) * Math.Sin(deltaLatitude / 2) +
                        Math.Cos(latitude1) * Math.Cos(latitude2) *
                        Math.Sin(deltaLongitude / 2) * Math.Sin(deltaLongitude / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
    }

    public static double Between(WorldAirport origin, WorldAirport destination)
        => Between(origin.Latitude, origin.Longitude, destination.Latitude, destination.Longitude);

    public static double Between(double originLatitude, double originLongitude, double destinationLatitude, double destinationLongitude)
    {
        var latitude1 = originLatitude * Math.PI / 180;
        var latitude2 = destinationLatitude * Math.PI / 180;
        var deltaLatitude = latitude2 - latitude1;
        var deltaLongitude = (destinationLongitude - originLongitude) * Math.PI / 180;
        var haversine = Math.Sin(deltaLatitude / 2) * Math.Sin(deltaLatitude / 2) +
                        Math.Cos(latitude1) * Math.Cos(latitude2) *
                        Math.Sin(deltaLongitude / 2) * Math.Sin(deltaLongitude / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
    }

    public static string Format(double kilometers)
        => kilometers >= 1000
            ? $"{kilometers.ToString("#,##0", CultureInfo.InvariantCulture)} km"
            : $"{kilometers.ToString("0", CultureInfo.InvariantCulture)} km";
}
