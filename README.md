# TakeAFlight

**Turn focus time into a journey.**

TakeAFlight is a native Windows focus timer that turns a work session into a flight. Choose an origin and destination, find a nearby departure, watch the aircraft follow a great-circle route, and collect the completed journey in a personal flight passport.

[简体中文](README.zh-CN.md) · [Map customization guide](docs/MAP_CUSTOMIZATION.md) · [Data and third-party notices](src/TakeAFlight.App/Assets/DATA_SOURCES.txt)

![TakeAFlight home screen](docs/images/home.png)

## Highlights

- **Native Windows experience** — Built with WPF on .NET 8, with rounded Windows 11 chrome, macOS-style window controls, smooth transitions, and a map-first layout.
- **Stacked flight deck** — Recent journeys stack like a deck of boarding passes: earlier flights peek above with their airline and flight number, later flights peek below as thin edges, the deck stays anchored 16 px above the sidebar bottom, and extra middle cards appear as the window gets taller.
- **Immersive flight map** — A full-window MapLibre map with an animated globe-to-map introduction, weighted ambient routes, moving aircraft, and a SkiaSharp offline globe fallback.
- **Global location search** — Search by country, city, airport name, IATA, ICAO, GPS, or local code. Results are filtered by real direct-route connectivity and support country/city/airport cross-matching.
- **Route-first flight lookup** — Broad locations resolve to concrete airport pairs before timetable lookup, with A–Z and reverse sorting for countries and cities.
- **Focus as flight** — A selected route becomes a boarding pass, a live flight progress view, and a passport record on arrival.
- **Time-aware themes** — Daylight, golden hour, blue hour, and night palettes follow the flight's local time.
- **Local airline identity** — Bundled airline icons load locally, with dark variants and a code-badge fallback for missing airlines.
- **Performance visibility** — A compact always-on overlay shows WPF render FPS, frame time, and a rolling fluctuation graph.
- **Offline-friendly core** — Airport data, route data, icons, and the fallback globe are bundled. The online vector map needs internet access.

## How it works

1. Pick a focus length and departure time.
2. Choose an origin and destination as a country, city, or airport.
3. TakeAFlight checks the bundled undirected route graph and shows matching direct airport pairs.
4. Confirm a route, then query the nearest offline demo times or optional live AirLabs schedules.
5. Start the focus session and follow the aircraft along a great-circle route.
6. When the session ends, the ticket and distance are saved to the local passport.

The bundled route table is a static snapshot, not a live schedule. Offline flight times are representative or estimated and must not be used for real travel decisions.

## Technology stack

| Area | Technology |
|---|---|
| Application | C# / .NET 8 / WPF |
| Map rendering | MapLibre GL JS 6.20.0 inside WebView2 |
| WebView2 | Microsoft.Web.WebView2 1.0.4370.26 |
| Offline globe | SkiaSharp 2.88.9 and SkiaSharp.Views.WPF 2.88.9 |
| Map tiles | OpenFreeMap vector tiles based on OpenStreetMap |
| Projection | Globe / Mercator interpolation with great-circle routes |
| Local data | Embedded text resources and bundled JSON |
| Optional live data | AirLabs Schedules API with a user-supplied key |
| Secret storage | Windows DPAPI through `ProtectedData` |
| Icons | Soaring Symbols 0.6.1, rendered to local PNG assets |
| Typography | SF Pro / SF Mono when installed, with Segoe UI / Consolas fallbacks |

No proprietary SF font files are bundled.

## Getting started

### Requirements

- Windows 10 or Windows 11, x64
- .NET 8 SDK for source builds
- Microsoft Edge WebView2 Runtime for the online vector map
- A hardware-accelerated GPU is recommended

### Build and run

```bash
git clone https://github.com/zodfevtyn/Take-a-Flight-Focus-App-.git
cd Take-a-Flight-Focus-App-
dotnet restore TakeAFlight.sln
dotnet build TakeAFlight.sln -c Release
dotnet run --project src/TakeAFlight.App/TakeAFlight.App.csproj -c Release
```

If WebView2 is unavailable, the application keeps the bundled SkiaSharp globe as a fallback.

### Run tests

```bash
dotnet run --project tests/TakeAFlight.Tests/TakeAFlight.Tests.csproj -c Release
```

The test suite covers the flight catalog, global airport and route data, location search, cross-level route resolution, airline logo lookup, geometry, themes, and UI geometry.

### Publish a single-file build

```bash
dotnet publish src/TakeAFlight.App/TakeAFlight.App.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -o artifacts/publish
```

The output is written to the ignored `artifacts/` directory.

## Data and resources

| Resource | Usage | License / notice |
|---|---|---|
| [OurAirports](https://davidmegginson.github.io/ourairports-data/) | Global airport and country data | Public domain |
| [OpenFlights](https://openflights.org/data.html) | Static direct-route graph and airport lookup | Open Database License, ODbL |
| [OpenFreeMap](https://openfreemap.org/) | Online vector map tiles | Free tile service; map data © OpenStreetMap contributors, ODbL |
| [OpenStreetMap](https://www.openstreetmap.org/copyright) | Base map data | ODbL 1.0 |
| [MapLibre GL JS](https://maplibre.org/) | Vector map rendering | BSD-3-Clause |
| [Natural Earth](https://www.naturalearthdata.com/about/terms-of-use/) | Bundled fallback globe land geometry | Public domain |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | Offline globe rendering | MIT |
| [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) | WPF map composition host | MIT |
| [Soaring Symbols](https://github.com/soaring-symbols/soaring-symbols) | Airline logos and metadata | Code/data MIT; airline marks remain trademarks of their owners |
| [AirLabs](https://airlabs.co/docs/) | Optional live schedule lookup | AirLabs API terms; user-provided API key |

Current bundled data snapshot:

- **86,418** airports and landing sites
- **3,416** airports with route records
- **19,235** unique undirected direct-route pairs
- **43** locally bundled airline icon sets

See [DATA_SOURCES.txt](src/TakeAFlight.App/Assets/DATA_SOURCES.txt) for the full notice and the included Soaring Symbols license and disclaimer.

## Project structure

```text
TakeAFlight/
├─ src/
│  └─ TakeAFlight.App/
│     ├─ Assets/
│     │  ├─ Airlines/       Local PNG airline icons and notices
│     │  ├─ Map/            MapLibre HTML, CSS, JS, and licenses
│     │  └─ WorldData/      Generated airport and route datasets
│     ├─ Models/            Flight, location, and route models
│     ├─ Services/          Search, catalogs, data access, and APIs
│     ├─ Rendering/         SkiaSharp globe and geometry
│     ├─ ViewModels/        Focus and flight state
│     ├─ MainWindow.xaml    Main WPF interface
│     ├─ FlightTicketCard   Boarding-pass style flight card
│     ├─ RecentFlightsPanel Stacked, draggable recent-flight deck
│     └─ RenderStatsOverlay FPS and frame-time overlay
├─ tests/TakeAFlight.Tests/
├─ tools/                   Data and airline icon generation scripts
└─ docs/
   ├─ MAP_CUSTOMIZATION.md
   └─ images/home.png
```

## Customization

- Map colors, layers, labels, projection behavior, and performance settings are documented in [MAP_CUSTOMIZATION.md](docs/MAP_CUSTOMIZATION.md).
- Theme palettes live in `src/TakeAFlight.App/Services/TimeTheme.cs`.
- Ambient route selection and map animation live in `src/TakeAFlight.App/Assets/Map/app.js`.
- Global airport and route data can be regenerated with `tools/build_world_data.py`.
- Airline PNG assets can be regenerated with `tools/build_airline_icons.mjs`.

The raw `data/` folder and downloaded icon package are ignored by Git. Generated assets required for normal builds are committed under `src/TakeAFlight.App/Assets/`.

## Privacy and offline behavior

- Focus history, recent routes, and settings are stored under `%LOCALAPPDATA%\TakeAFlight`.
- The optional AirLabs key is encrypted with Windows DPAPI for the current Windows user.
- Airline icons and global route data are loaded locally; the application does not call an icon CDN at runtime.
- The online map contacts OpenFreeMap. Without internet, the bundled globe remains available.
- No account or cloud sync is required.

## Known limitations

- The global route graph is a static 2026-11-29 snapshot and does not guarantee current service.
- Offline timetables are illustrative or estimated. Enable AirLabs with your own key for live schedule queries, subject to its free-plan limits.
- The vector map requires WebView2 and internet access.
- Airline icon coverage is partial; unknown airlines display a compact code badge.
- The render overlay measures the WPF render loop, not the internal frame rate of the WebView2 map.
- TakeAFlight currently targets Windows x64 only.

## Third-party trademarks

Airline names, logos, and liveries are trademarks of their respective owners. Their inclusion is for identification only and does not imply endorsement. Review each brand's guidelines before commercial redistribution.
