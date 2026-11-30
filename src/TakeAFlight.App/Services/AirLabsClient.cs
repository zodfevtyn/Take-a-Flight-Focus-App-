using System.Net.Http;
using System.Net.Http.Json;
using System.Globalization;
using System.Text.Json;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public sealed class AirLabsClient(HttpClient http)
{
    public async Task<IReadOnlyList<FlightOption>> SearchSchedulesAsync(
        Airport origin,
        Airport destination,
        string apiKey,
        TimeOnly requestedTime,
        CancellationToken cancellationToken = default)
    {
        var url = $"https://airlabs.co/api/v9/schedules?dep_iata={Uri.EscapeDataString(origin.Iata)}&arr_iata={Uri.EscapeDataString(destination.Iata)}&api_key={Uri.EscapeDataString(apiKey)}";
        using var response = await http.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"AirLabs returned {(int)response.StatusCode}");

        using var document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
        if (document is null)
            return [];
        var results = new List<FlightOption>();
        var distanceKm = RouteDistance.Between(origin, destination);
        if (document.RootElement.TryGetProperty("response", out var flights) && flights.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in flights.EnumerateArray())
            {
                if (!TryReadTime(item, "dep_time", out var departure) || !TryReadTime(item, "arr_time", out var arrival))
                    continue;

                var airlineCode = ReadString(item, "airline_iata", "TA");
                var airlineName = ReadString(item, "airline_name", airlineCode);
                var flightNumber = ReadString(item, "flight_iata", ReadString(item, "flight_number", airlineCode + " 100"));
                var duration = Math.Max(1, (int)Math.Round((arrival - departure).TotalMinutes));
                if (duration > 1440)
                    duration -= 1440;
                results.Add(new FlightOption
                {
                    Route = new RouteDefinition
                    {
                        Origin = origin.Iata, Destination = destination.Iata, AirlineName = airlineName,
                        AirlineCode = airlineCode, Aircraft = ReadString(item, "aircraft_type", "Aircraft TBD"),
                        DurationMinutes = duration, Departures = [departure.Hours * 60 + departure.Minutes], FlightPrefix = flightNumber
                    },
                    Departure = departure,
                    Arrival = arrival,
                    FlightNumber = flightNumber,
                    AirlineName = airlineName,
                    Aircraft = ReadString(item, "aircraft_type", "Aircraft TBD"),
                    DepartureLocal = DateTime.Today + departure,
                    Source = "AirLabs live timetable",
                    DistanceKm = distanceKm,
                    OriginCity = origin.CityEnglish,
                    DestinationCity = destination.CityEnglish,
                    UtcOffsetDifference = destination.UtcOffset - origin.UtcOffset
                });
            }
        }

        return results
            .OrderBy(f => FlightCatalog.CircularMinuteDistance(f.Departure.TotalMinutes, requestedTime.ToTimeSpan().TotalMinutes))
            .Take(4)
            .ToArray();
    }

    private static bool TryReadTime(JsonElement item, string property, out TimeSpan time)
    {
        time = default;
        var value = ReadString(item, property, "");
        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out time))
            return true;
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTime))
        {
            time = dateTime.TimeOfDay;
            return true;
        }
        return false;
    }

    private static string ReadString(JsonElement item, string property, string fallback)
    {
        if (!item.TryGetProperty(property, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return fallback;
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : value.ToString();
    }
}
