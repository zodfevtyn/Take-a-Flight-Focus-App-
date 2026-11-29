from __future__ import annotations

import csv
import json
from collections import defaultdict
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
RAW = ROOT / "data" / "world"
OUT = ROOT / "src" / "TakeAFlight.App" / "Assets" / "WorldData"

AIRPORT_FIELDS = [
    "id", "ident", "type", "name", "latitude_deg", "longitude_deg", "continent",
    "iso_country", "iso_region", "municipality", "scheduled_service", "icao_code",
    "iata_code", "gps_code", "local_code", "country_name",
]


def clean(value: str | None) -> str:
    if value is None:
        return ""
    return value.replace("|", "/").replace("\r", " ").replace("\n", " ").strip()


def city_name(value: str | None) -> str:
    city = clean(value)
    return city.split(" (", 1)[0].strip()


def load_country_names() -> dict[str, str]:
    with (RAW / "ourairports-countries.csv").open(encoding="utf-8-sig", newline="") as stream:
        return {row["code"].upper(): clean(row["name"]) for row in csv.DictReader(stream)}


def load_ourairports(countries: dict[str, str]) -> list[dict]:
    airports: list[dict] = []
    with (RAW / "ourairports-airports.csv").open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            airports.append({
                "id": int(row["id"]),
                "ident": clean(row["ident"]),
                "type": clean(row["type"]),
                "name": clean(row["name"]),
                "latitude_deg": float(row["latitude_deg"]),
                "longitude_deg": float(row["longitude_deg"]),
                "continent": clean(row["continent"]),
                "iso_country": clean(row["iso_country"]),
                "iso_region": clean(row["iso_region"]),
                "municipality": city_name(row["municipality"]),
                "scheduled_service": clean(row["scheduled_service"]).lower() == "yes",
                "icao_code": clean(row["icao_code"]),
                "iata_code": clean(row["iata_code"]),
                "gps_code": clean(row["gps_code"]),
                "local_code": clean(row["local_code"]),
                "country_name": countries.get(clean(row["iso_country"]).upper(), ""),
            })
    return airports


def load_openflights_airports() -> dict[int, dict]:
    airports: dict[int, dict] = {}
    with (RAW / "openflights-airports.dat").open(encoding="utf-8", newline="") as stream:
        for row in csv.reader(stream):
            if len(row) < 14:
                continue
            airport_id = int(row[0])
            airports[airport_id] = {
                "id": airport_id,
                "name": clean(row[1]),
                "city": clean(row[2]),
                "country": clean(row[3]),
                "iata": clean(row[4]),
                "icao": clean(row[5]),
                "lat": float(row[6]),
                "lon": float(row[7]),
                "type": clean(row[12]) or "airport",
            }
    return airports


def build_lookups(airports: list[dict]) -> tuple[dict[str, set[int]], dict[str, set[int]], dict[str, set[int]]]:
    by_iata: dict[str, set[int]] = defaultdict(set)
    by_icao: dict[str, set[int]] = defaultdict(set)
    by_ident: dict[str, set[int]] = defaultdict(set)
    for airport in airports:
        airport_id = airport["id"]
        if airport["iata_code"]:
            by_iata[airport["iata_code"].upper()].add(airport_id)
        for code in (airport["icao_code"], airport["gps_code"]):
            if code:
                by_icao[code.upper()].add(airport_id)
        if airport["ident"]:
            by_ident[airport["ident"].upper()].add(airport_id)
    return by_iata, by_icao, by_ident


def resolve_openflights_airport(
    airport_id: int,
    openflights: dict[int, dict],
    by_iata: dict[str, set[int]],
    by_icao: dict[str, set[int]],
    by_ident: dict[str, set[int]],
    resolved: dict[int, int],
    supplemental: list[dict],
    countries_by_name: dict[str, str],
) -> int:
    if airport_id in resolved:
        return resolved[airport_id]
    source = openflights.get(airport_id)
    if source is None:
        raise ValueError(f"Missing OpenFlights airport {airport_id}")

    candidates: list[int] = []
    if source["iata"]:
        candidates.extend(by_iata.get(source["iata"].upper(), set()))
    if source["icao"]:
        candidates.extend(by_icao.get(source["icao"].upper(), set()))
    if len(set(candidates)) == 1:
        resolved[airport_id] = candidates[0]
        return candidates[0]

    ident_match = by_ident.get((source["icao"] or source["iata"]).upper(), set())
    if len(ident_match) == 1:
        resolved[airport_id] = next(iter(ident_match))
        return resolved[airport_id]

    supplemental_id = -airport_id
    country_code = countries_by_name.get(source["country"].casefold(), "")
    ident = source["icao"] or source["iata"] or f"OF{airport_id}"
    supplemental.append({
        "id": supplemental_id,
        "ident": ident,
        "type": source["type"],
        "name": source["name"],
        "latitude_deg": source["lat"],
        "longitude_deg": source["lon"],
        "continent": "",
        "iso_country": country_code,
        "iso_region": "",
        "municipality": city_name(source["city"]),
        "scheduled_service": True,
        "icao_code": source["icao"],
        "iata_code": source["iata"],
        "gps_code": source["icao"],
        "local_code": "",
        "country_name": source["country"],
    })
    resolved[airport_id] = supplemental_id
    return supplemental_id


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    countries = load_country_names()
    airports = load_ourairports(countries)
    openflights = load_openflights_airports()
    countries_by_name = {name.casefold(): code for code, name in countries.items()}
    by_iata, by_icao, by_ident = build_lookups(airports)
    resolved: dict[int, int] = {}
    supplemental: list[dict] = []
    routes: set[tuple[int, int]] = set()
    route_counts: dict[tuple[int, int], int] = defaultdict(int)
    route_rows = 0
    direct_rows = 0

    def resolve_route_endpoint(id_text: str, code: str) -> int | None:
        numeric_id = int(id_text) if id_text.strip().isdigit() else None
        if numeric_id is not None and (numeric_id in openflights or numeric_id in resolved):
            return resolve_openflights_airport(numeric_id, openflights, by_iata, by_icao, by_ident, resolved, supplemental, countries_by_name)
        normalized = clean(code).upper()
        candidates = set(by_iata.get(normalized, set()))
        candidates.update(by_icao.get(normalized, set()))
        candidates.update(by_ident.get(normalized, set()))
        return next(iter(candidates)) if len(candidates) == 1 else None

    with (RAW / "openflights-routes.dat").open(encoding="utf-8", newline="") as stream:
        for row in csv.reader(stream):
            if len(row) < 9:
                continue
            route_rows += 1
            if row[7].strip() not in {"0", ""}:
                continue
            direct_rows += 1
            source_id = resolve_route_endpoint(row[3], row[2])
            destination_id = resolve_route_endpoint(row[5], row[4])
            if source_id is None or destination_id is None or source_id == destination_id:
                continue
            route_key = tuple(sorted((source_id, destination_id)))
            routes.add(route_key)
            route_counts[route_key] += 1

    all_airports = airports + supplemental
    city_overrides = {
        world_id: city_name(openflights[source_id]["city"])
        for source_id, world_id in resolved.items()
        if city_name(openflights[source_id]["city"])
    }
    for airport in all_airports:
        if airport["id"] in city_overrides:
            airport["municipality"] = city_overrides[airport["id"]]
    all_airports.sort(key=lambda airport: airport["ident"].upper())

    with (OUT / "world-airports.txt").open("w", encoding="utf-8", newline="\n") as stream:
        stream.write("|".join(AIRPORT_FIELDS) + "\n")
        for airport in all_airports:
            values = []
            for field in AIRPORT_FIELDS:
                value = airport[field]
                if isinstance(value, bool):
                    value = "1" if value else "0"
                elif isinstance(value, float):
                    value = f"{value:.6f}"
                values.append(clean(str(value)))
            stream.write("|".join(values) + "\n")

    with (OUT / "world-routes.txt").open("w", encoding="utf-8", newline="\n") as stream:
        stream.write("origin_id|destination_id\n")
        for origin_id, destination_id in sorted(routes):
            stream.write(f"{origin_id}|{destination_id}\n")

    route_airport_ids = {airport_id for route in routes for airport_id in route}
    map_airports = [
        [
            airport["latitude_deg"],
            airport["longitude_deg"],
            airport["ident"],
            airport["iata_code"],
            airport["icao_code"] or airport["gps_code"],
            airport["name"],
            airport["type"],
            airport["iso_country"],
            1 if airport["id"] in route_airport_ids else 0,
        ]
        for airport in all_airports
        if -90 <= airport["latitude_deg"] <= 90 and -180 <= airport["longitude_deg"] <= 180
    ]
    with (OUT / "world-airports-map.json").open("w", encoding="utf-8", newline="\n") as stream:
        json.dump({"airports": map_airports}, stream, ensure_ascii=False, separators=(",", ":"))

    airport_by_id = {airport["id"]: airport for airport in all_airports}
    map_routes = []
    for origin_id, destination_id in sorted(routes):
        origin = airport_by_id[origin_id]
        destination = airport_by_id[destination_id]
        frequency = route_counts[(origin_id, destination_id)]
        map_routes.append([
            origin["latitude_deg"],
            origin["longitude_deg"],
            destination["latitude_deg"],
            destination["longitude_deg"],
            origin["ident"],
            destination["ident"],
            frequency,
            frequency * frequency,
            f"{origin['ident']}>{destination['ident']}",
        ])
    with (OUT / "world-routes-map.json").open("w", encoding="utf-8", newline="\n") as stream:
        json.dump({"routes": map_routes}, stream, ensure_ascii=False, separators=(",", ":"))

    meta = {
        "generatedAt": date.today().isoformat(),
        "airportCount": len(all_airports),
        "ourairportsCount": len(airports),
        "supplementalCount": len(supplemental),
        "routeRowCount": route_rows,
        "directRouteRowCount": direct_rows,
        "undirectedRouteCount": len(routes),
        "airportsWithRoutes": len(route_airport_ids),
        "maxRouteFrequency": max(route_counts.values()),
        "sources": {
            "airports": "https://davidmegginson.github.io/ourairports-data/airports.csv",
            "countries": "https://davidmegginson.github.io/ourairports-data/countries.csv",
            "routes": "https://raw.githubusercontent.com/jpatokal/openflights/master/data/routes.dat",
            "routeAirports": "https://raw.githubusercontent.com/jpatokal/openflights/master/data/airports.dat",
        },
    }
    with (OUT / "world-data-meta.json").open("w", encoding="utf-8", newline="\n") as stream:
        json.dump(meta, stream, ensure_ascii=False, indent=2)

    print(json.dumps(meta, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
