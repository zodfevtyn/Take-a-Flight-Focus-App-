using System.IO;
using System.Windows;
using System.Windows.Media;
using TakeAFlight.App.Models;
using TakeAFlight.App.Rendering;
using TakeAFlight.App.Services;

var includesLocalAssets = args.Contains("--local-assets", StringComparer.Ordinal);
var passed = 0;
void Check(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine($"PASS  {name}");
}

Check("catalog covers representative global airports and routes", () =>
{
    var catalog = new FlightCatalog();
    Assert(catalog.Airports.Count >= 85, $"Expected at least 85 airports, got {catalog.Airports.Count}");
    Assert(catalog.Routes.Count >= 140, $"Expected at least 140 routes, got {catalog.Routes.Count}");
    Assert(catalog.FindAirport("PVG")?.City == "上海", "Shanghai airport missing");
    Assert(catalog.FindAirport("JFK")?.City == "纽约", "New York airport missing");
});

Check("world airport repository contains global codes and coordinates", () =>
{
    var repository = WorldAirportRepository.Instance;
    Assert(repository.AirportCount >= 86000, $"Expected at least 86,000 airports, got {repository.AirportCount}");
    Assert(repository.FindAirport("PVG")?.IataCode == "PVG", "PVG IATA lookup failed");
    Assert(repository.FindAirport("zspd")?.Ident == "ZSPD", "ICAO lookup failed");
    Assert(repository.FindAirport("JFK")?.CountryCode == "US", "JFK lookup failed");
    Assert(repository.Airports.All(airport => airport.Latitude is >= -90 and <= 90), "Invalid airport latitude");
    Assert(repository.Airports.All(airport => airport.Longitude is >= -180 and <= 180), "Invalid airport longitude");
});

Check("world routes are direct, undirected, deduplicated, and queryable", () =>
{
    var repository = WorldAirportRepository.Instance;
    Assert(repository.RouteCount >= 19000, $"Expected at least 19,000 routes, got {repository.RouteCount}");
    Assert(repository.Routes.All(route => route.OriginId < route.DestinationId), "Route pairs are not normalized");
    var route = repository.GetRoutes("PVG").FirstOrDefault() ?? throw new InvalidOperationException("PVG has no routes");
    var pvg = repository.FindAirport("PVG")!;
    var otherId = route.OriginId == pvg.Id ? route.DestinationId : route.OriginId;
    var other = repository.GetAirport(otherId)!;
    Assert(repository.GetRoutes(other.Ident).Contains(route), "Route adjacency is not symmetric");
});

Check("country and city search are classified and alphabetically sorted", () =>
{
    var search = new LocationSearchService(WorldAirportRepository.Instance);
    var countries = search.Search("United");
    var country = countries.Single(result => result.Kind == LocationKind.Country && result.Selection.CountryCode == "US");
    Assert(country.Title == "United States", "Country should display its name");
    Assert(country.Airports.Count > 50, "US route airports missing");
    Assert(country.Cities.Select(city => city.Title).SequenceEqual(country.Cities.Select(city => city.Title).OrderBy(name => name, StringComparer.OrdinalIgnoreCase)), "Cities are not A-Z");
    var cities = search.Search("Shang");
    var shanghai = cities.Single(result => result.Kind == LocationKind.City && result.Selection.Label == "Shanghai");
    Assert(shanghai.Subtitle == "China", "City should display its country name");
    Assert(shanghai.Selection.DisplayLabel == "Shanghai · China", "Selected city should display city and country");
    Assert(cities.Where(result => result.Kind == LocationKind.City).All(result => result.Airports.Count >= 1), "City result has no airports");
});

Check("airport names and partial codes return matching airports", () =>
{
    var search = new LocationSearchService(WorldAirportRepository.Instance);
    var narita = search.Search("Narita").Single(result => result.Kind == LocationKind.Airport && result.Selection.AirportId == WorldAirportRepository.Instance.FindAirport("NRT")!.Id);
    Assert(narita.Title.Contains("Narita", StringComparison.OrdinalIgnoreCase), "Airport search results should keep the full airport name");
    Assert(narita.Selection.DisplayLabel == "Tokyo · NRT", "Selected airport should display city and code");
    Assert(search.Search("pv").Any(result => result.Kind == LocationKind.Airport && result.Code == "PVG"), "Partial code search failed");
    var ascending = search.Search("United").Where(result => result.Kind == LocationKind.Country).Select(result => result.Title).ToArray();
    var reverse = search.Search("United", descending: true).Where(result => result.Kind == LocationKind.Country).Select(result => result.Title).ToArray();
    Assert(reverse.SequenceEqual(ascending.Reverse()), "Reverse sort failed");
});

Check("airport directory includes airports outside the bundled direct network", () =>
{
    var repository = WorldAirportRepository.Instance;
    var search = new LocationSearchService(repository);
    var origin = LocationSelection.Airport(repository.FindAirport("PVG")!);
    var daxing = search.Search("PKX").Single(result => result.Kind == LocationKind.Airport && result.Code == "PKX");
    Assert(search.ResolveRoutes(origin, daxing.Selection).Count == 0, "A missing direct route was inferred from the airport directory");
    Assert(!search.Search("DE-0456").Any(result => result.Kind == LocationKind.Airport && result.Code == "DE-0456"), "Closed airport leaked into the directory");
});

Check("country, city, and airport selections resolve cross-level direct routes", () =>
{
    var repository = WorldAirportRepository.Instance;
    var search = new LocationSearchService(repository);
    var china = LocationSelection.Country("CN", "China");
    var japan = LocationSelection.Country("JP", "Japan");
    var shanghai = LocationSelection.Place("CN", "Shanghai");
    var tokyo = LocationSelection.Place("JP", "Tokyo");
    var pvg = LocationSelection.Airport(repository.FindAirport("PVG")!);
    Assert(search.ResolveRoutes(china, japan).Count > 0, "Country-country route missing");
    Assert(search.ResolveRoutes(shanghai, japan).Count > 0, "City-country route missing");
    Assert(search.ResolveRoutes(pvg, japan).Count > 0, "Airport-country route missing");
    Assert(search.ResolveRoutes(japan, china).Count == search.ResolveRoutes(china, japan).Count, "Reverse country search differs");
    Assert(search.ResolveRoutes(shanghai, tokyo).Any(choice => choice.Origin.IataCode == "SHA" && choice.Destination.IataCode == "HND"), "Shanghai-Tokyo airport pair missing");
});

Check("route preview can request the complete direct network", () =>
{
    var search = new LocationSearchService(WorldAirportRepository.Instance);
    var china = LocationSelection.Country("CN", "China");
    var japan = LocationSelection.Country("JP", "Japan");
    var all = search.ResolveRoutes(china, japan, 0);
    var limited = search.ResolveRoutes(china, japan, 3);
    Assert(all.Count >= limited.Count, "Unlimited route query returned fewer routes");
    Assert(limited.Count == 3, $"Expected three limited routes, got {limited.Count}");
    Assert(all.Count > 3, "Country network preview should include more than three direct routes");
});

Check("local airline logo catalog resolves known brands and falls back safely", () =>
{
    Assert(AirlineLogoCatalog.GetPath("MU")?.EndsWith("/MU.png") == true, "China Eastern logo missing");
    Assert(AirlineLogoCatalog.GetPath("AA", true)?.EndsWith("/AA-dark.png") == true, "Dark logo missing");
    Assert(AirlineLogoCatalog.GetPath("MU", true)?.EndsWith("/MU.png") == true, "Missing dark variant should reuse the light logo");
    var hxLogo = AirlineLogoCatalog.GetPath("HX");
    Assert(includesLocalAssets ? hxLogo?.EndsWith("/HX.png") == true : hxLogo is null, "Unexpected local Hong Kong Airlines icon");
    if (includesLocalAssets)
    {
        var resources = new System.Resources.ResourceManager("TakeAFlight.g", typeof(AirlineLogoCatalog).Assembly);
        using var icon = resources.GetStream("assets/airlines/hx.png", System.Globalization.CultureInfo.InvariantCulture);
        Assert(icon is not null, "The local Hong Kong Airlines PNG was not packaged");
    }
    Assert(AirlineLogoCatalog.GetPath("UO")?.EndsWith("/UO.png") == true, "HK Express icon missing");
    Assert(AirlineLogoCatalog.GetPath("3L")?.EndsWith("/3L.png") == true, "Shared airline marks are missing");
    Assert(AirlineLogoCatalog.GetPath("ZZZ") is null, "Unknown airline should use the code badge");
});

Check("ambient routes include dense regional connections in both directions", () =>
{
    var catalog = new FlightCatalog();
    var ambient = catalog.AmbientRoutes();
    Assert(ambient.Count > 250, $"Expected a dense ambient network, got {ambient.Count} routes");
    Assert(ReferenceEquals(ambient, catalog.AmbientRoutes()), "Ambient routes should be cached");
    Assert(ambient.Any(r => r.Origin == "DFW" && r.Destination == "MIA"), "US domestic route missing");
    Assert(ambient.Any(r => r.Origin == "LAX" && r.Destination == "SEA"), "US west-coast route missing");
    Assert(ambient.Any(r => r.Origin == "PVG" && r.Destination == "NKG"), "China domestic route missing");
    Assert(ambient.All(r => r.DistanceKm > 0), "Ambient route distance missing");
});

Check("flight search sorts by circular distance to requested clock time", () =>
{
    var catalog = new FlightCatalog();
    var flights = catalog.FindFlights("PVG", "HND", new TimeOnly(16, 30), new DateTime(2026, 11, 28));
    Assert(flights.Count == 4, $"Expected four options, got {flights.Count}");
    Assert(flights[0].DepartureLabel == "18:20", $"Expected 18:20 first, got {flights[0].DepartureLabel}");
    Assert(flights.All(f => f.Route.Origin == "PVG" && f.Route.Destination == "HND"), "Route mismatch");
});

Check("offline search loads historical Hong Kong, U.S. and Brazilian flights", () =>
{
    var catalog = new FlightCatalog();
    var airports = WorldAirportRepository.Instance;
    var requestedDate = new DateTime(2026, 12, 1);
    IReadOnlyList<FlightOption> Search(string from, string to) => catalog.FindFlights(
        new RouteChoice(airports.FindAirport(from)!, airports.FindAirport(to)!), new TimeOnly(12, 0), requestedDate);

    foreach (var flights in new[] { Search("HKG", "BKK"), Search("BKK", "HKG") })
    {
        Assert(flights.Any(flight => flight.Route.AirlineCode == "HX"), "Hong Kong Airlines missing");
        Assert(flights.Any(flight => flight.Route.AirlineCode == "UO"), "HK Express missing");
        Assert(flights.All(flight => flight.Source.Contains("non-HKG times estimated")), "HKIA timing label missing");
        Assert(flights.All(flight => flight.DepartureLocal < requestedDate), "Historical date lost");
        if (includesLocalAssets)
        {
            Assert(flights.Where(flight => flight.Route.AirlineCode is "HX" or "UO")
                .All(flight => flight.AircraftDisplayName.Length > 0 && !flight.AircraftIsEstimated),
                "Observed Hong Kong aircraft models missing from the local build");
        }
    }

    var express = Search("HKG", "BKK").Single(flight => flight.FlightNumber == "UO 704");
    Assert(express.AircraftFlightLabel == (includesLocalAssets ? "A321neo·UO704" : "UO704"),
        "The card should display a model only when available in this build");
    var bts = Search("JFK", "LAX");
    Assert(bts.Any(flight => flight.Source == "Historical BTS timetable" && flight.UtcOffsetDifference == -3), "BTS flight and timezone missing");
    Assert(bts.Count(flight => flight.AircraftDisplayName.Length > 0) > 30, "BTS tail number join dropped aircraft models");
    var anac = Search("GRU", "GIG");
    Assert(anac.Any(flight => flight.Source == "Historical ANAC timetable" && flight.Route.AirlineCode == "G3"), "ANAC GOL flight missing");
    Assert(anac.Any(flight => flight.AircraftDisplayName.Length == 0 &&
        flight.AircraftFlightLabel == flight.FlightNumber.Replace(" ", string.Empty)), "Unknown equipment should show just the flight number");
});

Check("clock distance wraps across midnight", () =>
{
    Assert(FlightCatalog.CircularMinuteDistance(1430, 10) == 20, "Midnight wrap failed");
    Assert(FlightCatalog.CircularMinuteDistance(600, 600) == 0, "Identical time failed");
});

Check("route distance uses great-circle kilometers", () =>
{
    var catalog = new FlightCatalog();
    var origin = catalog.FindAirport("PVG")!;
    var destination = catalog.FindAirport("HND")!;
    var distance = RouteDistance.Between(origin, destination);
    Assert(distance > 1700 && distance < 1800, $"Unexpected PVG-HND distance: {distance}");
    var flights = catalog.FindFlights("PVG", "HND", new TimeOnly(18, 0), new DateTime(2026, 11, 28));
    Assert(flights.All(f => Math.Abs(f.DistanceKm - distance) < 0.001), "Flight options are missing route distance");
    Assert(flights[0].OriginCity == "Shanghai" && flights[0].DestinationCity == "Tokyo", "Flight card cities are missing");
    Assert(flights[0].DepartureCardLabel == "6:20PM" && flights[0].ArrivalCardLabel == "8:40PM", "Flight card times are not formatted for display");
    Assert(flights[0].UtcOffsetLabel == "+1", "Flight card timezone difference is missing");
});

Check("airline color catalog preserves brand and readable usage colors", () =>
{
    var color = AirlineColorCatalog.Get("CX");
    Assert(color.BrandColor == "#005D63", "Cathay brand color missing");
    Assert(color.UsageColor == "#005D63", "Cathay usage color missing");
    Assert(AirlineColorCatalog.Get("ZZ").UsageColor == "#595959", "Unknown airline color fallback failed");
});

Check("local-time theme follows day phases", () =>
{
    var noon = TimeTheme.Create(new DateTime(2026, 6, 21, 12, 0, 0), 0, 0, 0, true);
    var midnight = TimeTheme.Create(new DateTime(2026, 6, 21, 0, 0, 0), 0, 0, 0, true);
    var blueHour = TimeTheme.Create(new DateTime(2026, 3, 20, 5, 45, 0), 0, 0, 0, true);
    var goldenHour = TimeTheme.Create(new DateTime(2026, 3, 20, 6, 15, 0), 0, 0, 0, true);
    var manual = TimeTheme.Create(new DateTime(2026, 6, 21, 0, 0, 0), 0, 0, 0, false);
    Assert(noon.Phase == "Daylight" && !noon.IsDark, "Noon should use daylight palette");
    Assert(midnight.Phase == "Night" && midnight.IsDark, "Midnight should use night palette");
    Assert(blueHour.Phase == "Blue hour", "Early twilight should use blue-hour palette");
    Assert(goldenHour.Phase == "Golden hour", "Sunrise should use golden-hour palette");
    Assert(manual.Phase == "Daylight" && !manual.IsDark, "Manual mode should stay in daylight");
    var june = TimeTheme.GetSolarPosition(new DateTime(2026, 6, 21, 20, 0, 0), 52, 0, 0);
    var december = TimeTheme.GetSolarPosition(new DateTime(2026, 12, 21, 20, 0, 0), 52, 0, 0);
    Assert(june.Elevation > december.Elevation + 20, "Northern summer should have later daylight");
    var morning = TimeTheme.GetSolarPosition(new DateTime(2026, 3, 20, 6, 0, 0), 25, 0, 0);
    var evening = TimeTheme.GetSolarPosition(new DateTime(2026, 3, 20, 18, 0, 0), 25, 0, 0);
    Assert(morning.Azimuth is > 70 and < 110 && evening.Azimuth is > 250 and < 290,
        "Twilight should follow the sun from east to west");
    var jfk = new FlightCatalog().FindAirport("JFK")!;
    var jfkZone = WorldAirportRepository.FindTimeZone(jfk);
    Assert(jfkZone is not null && jfkZone.GetUtcOffset(new DateTime(2026, 7, 1)) == TimeSpan.FromHours(-4) &&
        jfkZone.GetUtcOffset(new DateTime(2026, 1, 1)) == TimeSpan.FromHours(-5), "Airport daylight saving offsets should follow the date");
});

Check("geographic flight zones change at boundaries and support fractional offsets", () =>
{
    var winter = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    var denver = GeographicTimeZones.FindZone(39.8561, -104.6737)!;
    var chicago = GeographicTimeZones.FindZone(41.9742, -87.9073)!;
    Assert(chicago.GetUtcOffset(winter) - denver.GetUtcOffset(winter) == TimeSpan.FromHours(1),
        "Crossing from Mountain to Central Time should add one hour");
    var delhi = GeographicTimeZones.FindZone(28.5562, 77.1000)!;
    Assert(delhi.GetUtcOffset(winter) == TimeSpan.FromMinutes(330), "Delhi should retain its half-hour offset");
    Assert(GeographicTimeZones.FindZone(0, 179.99) is not null && GeographicTimeZones.FindZone(0, -179.99) is not null,
        "Both sides of the antimeridian must resolve");
});

Check("great-circle route has unit endpoints and a valid midpoint", () =>
{
    var route = GlobeGeometry.GreatCircle(31.1443, 121.808, 35.5494, 139.7798, 64);
    Assert(route.Length == 65, "Unexpected route point count");
    Assert(Math.Abs(route[0].Length - 1) < 1e-6, "Start is not on unit sphere");
    Assert(Math.Abs(route[^1].Length - 1) < 1e-6, "End is not on unit sphere");
    Assert(route.All(p => Math.Abs(p.Length - 1) < 1e-6), "Interpolation left sphere");
});

Check("horizon clipping only returns visible points", () =>
{
    var ring = new[]
    {
        Vec3.FromLatLon(20, -70), Vec3.FromLatLon(20, 70),
        Vec3.FromLatLon(-20, 70), Vec3.FromLatLon(-20, -70)
    };
    var clipped = GlobeGeometry.ClipToHorizon(ring, 0, 0);
    Assert(clipped.Length >= 3, "Polygon was completely clipped");
    Assert(clipped.All(p => GlobeGeometry.View(p, 0, 0).Z >= -1e-8), "Behind-globe point survived clipping");
});

Check("bundled Natural Earth polygons load without errors", () =>
{
    var path = Path.Combine(AppContext.BaseDirectory, "world.geojson");
    using var stream = File.OpenRead(path);
    var polygons = GlobeGeometry.LoadLand(stream);
    Assert(polygons.Count >= 120, $"Expected world land polygons, got {polygons.Count}");
    Assert(polygons.All(p => p.Outer.Length >= 3), "Invalid land ring");
});

Check("continuous-curvature geometry fills its bounds", () =>
{
    Exception? failure = null;
    var thread = new Thread(() =>
    {
        try
        {
            var geometry = ContinuousGeometry.Create(240, 120, 28);
            Assert(Math.Abs(geometry.Bounds.Width - 240) < 0.01, "Geometry width mismatch");
            Assert(Math.Abs(geometry.Bounds.Height - 120) < 0.01, "Geometry height mismatch");
            var diagonal = 24 * (1 - 1 / Math.Sqrt(2));
            foreach (var (width, height) in new[] { (288, 824), (640, 144) })
            {
                var panel = ContinuousGeometry.Create(width, height, 24);
                var path = ContinuousGeometry.ClipPath(width, height, 24);
                Assert(path.StartsWith('M') && path.Contains('C'), "The glass mask must get the same cubic path");
                Assert(!panel.FillContains(new System.Windows.Point(diagonal - 0.25, diagonal - 0.25), 0.02, System.Windows.Media.ToleranceType.Absolute),
                    "A 24 px corner must remain outside the diagonal radius");
                Assert(panel.FillContains(new System.Windows.Point(diagonal + 0.25, diagonal + 0.25), 0.02, System.Windows.Media.ToleranceType.Absolute),
                    "A 24 px corner must cover the inside of the diagonal radius");
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if (failure is not null)
        throw failure;
});

Check("bundled SF fonts load from application resources", () =>
{
    Exception? failure = null;
    var thread = new Thread(() =>
    {
        Application? app = null;
        try
        {
            app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var theme = new ResourceDictionary
            {
                Source = new Uri("/TakeAFlight;component/Theme.xaml", UriKind.Relative)
            };

            static string ResolveFamilyName(ResourceDictionary theme, string key)
            {
                var family = (FontFamily)theme[key];
                var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                if (!typeface.TryGetGlyphTypeface(out var glyphTypeface))
                    throw new InvalidOperationException($"{key} did not resolve to a bundled font");
                return glyphTypeface.FamilyNames.Values.FirstOrDefault() ?? string.Empty;
            }

            Assert(ResolveFamilyName(theme, "ProFont") == "SF Pro Text", "ProFont must resolve to bundled SF Pro Text");
            Assert(ResolveFamilyName(theme, "RoundedFont") == "SF Pro Rounded", "RoundedFont must resolve to bundled SF Pro Rounded");
            Assert(ResolveFamilyName(theme, "MonoFont") == "SF Mono", "MonoFont must resolve to bundled SF Mono");

            var pro = (FontFamily)theme["ProFont"];
            Assert(pro.GetTypefaces().Any(typeface => typeface.Weight == FontWeights.Light), "Light SF Pro Text weight must be bundled");
            Assert(pro.GetTypefaces().Any(typeface => typeface.Weight == FontWeights.Bold), "Bold SF Pro Text weight must be bundled");
            var regular = new Typeface(pro, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Assert(regular.TryGetGlyphTypeface(out var regularGlyphs), "Regular SF Pro Text must resolve");
            Assert(regularGlyphs.CharacterToGlyphMap.ContainsKey(0x100453), "SF Pro Text must contain the icon glyphs used by the UI");

            var mono = (FontFamily)theme["MonoFont"];
            Assert(mono.GetTypefaces().Any(typeface => typeface.Weight == FontWeights.SemiBold), "Semibold SF Mono weight must be bundled");
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            app?.Shutdown();
        }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if (failure is not null)
        throw failure;
});

Console.WriteLine($"\n{passed} tests passed.");
return 0;

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
