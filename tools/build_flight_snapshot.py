"""Build the offline historical flight catalog from staged HKIA, BTS and ANAC files.

Usage: python tools/build_flight_snapshot.py INPUT_DIR SOARING_SYMBOLS_PACKAGE
Use the HKIA past API to save hk-YYYY-MM-DD-{true,false}.json, BTS extracts
projected to the fields in us_rows as us-*.json, and ANAC VRA CSV as br-*.csv.
For BTS aircraft, also stage aircraft.csv.gz from tar1090-db and BTS tail numbers
as tails-*.json mapping BTS row IDs to registrations.
On Windows install Python's tzdata package if the system has no IANA database.
"""

import argparse
import csv
import gzip
import json
import math
import re
from collections import Counter
from datetime import datetime, timedelta, timezone
from pathlib import Path
from zoneinfo import ZoneInfo, ZoneInfoNotFoundError

ROOT = Path(__file__).resolve().parents[1]
WORLD = ROOT / "src/TakeAFlight.App/Assets/WorldData"
HONG_KONG = timezone(timedelta(hours=8))
BRASILIA = timezone(timedelta(hours=-3))
FLIGHT_NUMBER = re.compile(r"([A-Z0-9]{2})\s*(\d+[A-Z]?)")
# The VRA line codes also occur on cargo flights. Keep known scheduled passenger
# carriers and omit unclassified operators from the consumer search.
BR_PASSENGER_OPERATORS = set("""
    AAL ACA ACN AEA AFR AMX ANS ARG AVA AZP AZU BAW CCA CMP CSN DAL DLH DWI ELY
    ETH FBZ GLO IBE ITY JAT JES KLM LAN LAE LNE LPE LTU NOS OAL PTB QTR
    SAA SLM SKU SWR TAM TAP THY UAE UAL
""".split())


def airport_catalog():
    with (WORLD / "world-airports.txt").open(encoding="utf-8") as file:
        airports = {
            row["iata_code"]: row
            for row in csv.DictReader(file, delimiter="|")
            if len(row["iata_code"]) == 3 and row["type"] in {
                "large_airport", "medium_airport", "small_airport", "airport", "seaplane_base"
            }
        }
    icao = {}
    for row in airports.values():
        for code in (row["icao_code"], row["gps_code"], row["ident"]):
            if len(code) == 4:
                icao.setdefault(code, row["iata_code"])
    zones = {"HKG": HONG_KONG}
    with (ROOT / "data/world/openflights-airports.dat").open(encoding="utf-8") as file:
        for row in csv.reader(file):
            code = icao.get(row[5], row[4])
            if code not in airports or code in zones:
                continue
            try:
                zones[code] = ZoneInfo(row[11])
            except (ValueError, ZoneInfoNotFoundError):
                continue
    if len(zones) < 100:
        raise RuntimeError("IANA time zones unavailable. Install the Python tzdata package.")
    return airports, icao, zones


def airline_catalog(package):
    by_iata = {
        "HX": "Hong Kong Airlines", "UO": "HK Express", "HB": "Greater Bay Airlines", "2Z": "Voepass",
        "9E": "Endeavor Air", "G7": "GoJet Airlines", "MQ": "Envoy Air",
        "OH": "PSA Airlines", "OO": "SkyWest Airlines", "PT": "Piedmont Airlines", "F9": "Frontier Airlines",
        "QX": "Horizon Air", "YV": "Mesa Airlines", "YX": "Republic Airways",
    }
    by_icao = {
        "AZU": ("AD", "Azul Brazilian Airlines"), "GLO": ("G3", "GOL Linhas Aéreas"),
        "TAM": ("LA", "LATAM Airlines Brasil"), "PTB": ("2Z", "Voepass"),
        "CRK": ("HX", "Hong Kong Airlines"), "HKE": ("UO", "HK Express"),
        "ACN": ("AD", "Azul Conecta"), "SKU": ("H2", "Sky Airline"),
        "JAT": ("JA", "JetSMART"), "JES": ("WJ", "JetSMART Argentina"),
        "FBZ": ("FO", "Flybondi"), "DWI": ("DM", "Arajet"), "SAA": ("SA", "South African Airways"),
        "SLM": ("PY", "Surinam Airways"), "ANS": ("ANS", "Andes Líneas Aéreas"),
    }
    for airline in json.loads((package / "dist/airlines.json").read_text(encoding="utf-8")):
        if airline.get("defunct"):
            continue
        iata, icao, name = airline.get("iata"), airline.get("icao"), airline["name"]
        if iata and len(iata) == 2:
            by_iata.setdefault(iata, name)
        if icao:
            by_icao.setdefault(icao, (iata or icao, name))
    return by_iata, by_icao


def estimate_duration(origin, destination):
    lat1, lon1, lat2, lon2 = (
        math.radians(float(airport[field]))
        for airport in (origin, destination)
        for field in ("latitude_deg", "longitude_deg")
    )
    h = math.sin((lat2 - lat1) / 2) ** 2 + math.cos(lat1) * math.cos(lat2) * math.sin((lon2 - lon1) / 2) ** 2
    km = 12742 * math.asin(math.sqrt(min(1, h)))
    return max(45, round((km / 13.5 + 35) / 5) * 5)


def hk_rows(paths, airports, zones, names, airline_codes):
    for path in paths:
        for day in json.loads(path.read_bytes()):
            inbound = day["arrival"]
            for record in day["list"]:
                flight = next(iter(record.get("flight") or []), {})
                ident = FLIGHT_NUMBER.fullmatch(flight.get("no", "").strip())
                stops = record.get("origin" if inbound else "destination")
                if not ident or not stops or "cancel" in (record.get("status") or "").lower():
                    continue
                other = stops[-1] if inbound else stops[0]
                if other == "HKG" or other not in zones:
                    continue
                origin, destination = (other, "HKG") if inbound else ("HKG", other)
                try:
                    hkg_time = datetime.fromisoformat(f"{day['date']}T{record['time']}").replace(tzinfo=HONG_KONG)
                except ValueError:
                    continue
                duration = estimate_duration(airports[origin], airports[destination])
                if inbound:
                    arrival = hkg_time
                    departure = (arrival - timedelta(minutes=duration)).astimezone(zones[origin])
                else:
                    departure = hkg_time
                    arrival = (departure + timedelta(minutes=duration)).astimezone(zones[destination])
                code, flight_id = ident.groups()
                carrier = flight.get("airline")
                name = airline_codes.get(carrier, (code, names.get(code, code)))[1]
                yield row("HK", origin, destination, code, name, flight_id, departure, arrival, duration)


def br_rows(paths, icao, zones, airline_codes):
    for path in paths:
        with path.open(encoding="utf-8-sig", newline="") as file:
            next(file)  # Publication date
            for entry in csv.DictReader(file, delimiter=";"):
                origin = icao.get(entry["ICAO Aeródromo Origem"])
                destination = icao.get(entry["ICAO Aeródromo Destino"])
                airline = entry["ICAO Empresa Aérea"]
                if (origin == destination or origin not in zones or destination not in zones
                        or entry["Situação Voo"] != "REALIZADO" or entry["Código Tipo Linha"] not in {"N", "I"}
                        or airline not in BR_PASSENGER_OPERATORS):
                    continue
                try:
                    departure = datetime.fromisoformat(entry["Partida Prevista"]).replace(tzinfo=BRASILIA)
                    arrival = datetime.fromisoformat(entry["Chegada Prevista"]).replace(tzinfo=BRASILIA)
                except ValueError:
                    continue
                duration = int((arrival - departure).total_seconds() / 60)
                code, name = airline_codes.get(airline, (airline, airline))
                yield row("BR", origin, destination, code, name, entry["Número Voo"],
                          departure.astimezone(zones[origin]), arrival.astimezone(zones[destination]), duration)


def clock_minutes(clock):
    hour, minute = divmod(int(clock), 100)
    if hour > 24 or minute > 59 or (hour == 24 and minute != 0):
        raise ValueError(clock)
    return hour * 60 + minute


def us_rows(paths, airports, names, tails, aircraft_types):
    for path in paths:
        for entry in json.loads(path.read_bytes()):
            origin, destination = entry["origin"], entry["dest"]
            if origin == destination or origin not in airports or destination not in airports:
                continue
            try:
                day = datetime.fromisoformat(entry["flightdate"])
                dep = clock_minutes(entry["crsdeptime"])
                arr = clock_minutes(entry["crsarrtime"])
                duration = int(float(entry["crselapsedtime"]))
            except (TypeError, ValueError):
                continue
            offset = (arr - dep - duration + 720) % 1440 - 720
            departure = day + timedelta(minutes=dep)
            arrival = departure + timedelta(minutes=duration + offset)
            code = entry["iata_code_reporting_airline"]
            tail = entry.get("tail_number") or tails.get(entry.get("rid"))
            registration = (tail or "").strip().upper()
            if re.match(r"^[1-9]", registration):
                registration = "N" + registration
            aircraft, built_year = aircraft_types.get(registration, ("", 0))
            if built_year > departure.year:
                aircraft = ""
            yield row("US", origin, destination, code, names.get(code, code),
                      entry["flight_number_reporting_airline"], departure, arrival, duration, aircraft)


def row(source, origin, destination, code, name, number, departure, arrival, duration, aircraft=""):
    return (source, origin, destination, code, name, number,
            departure.isoformat(timespec="minutes")[:16], arrival.strftime("%H:%M"), duration,
            int((arrival.replace(tzinfo=None) - departure.replace(tzinfo=None)).total_seconds() / 60) - duration,
            aircraft)


def read_aircraft_types(path):
    if not path.is_file():
        return {}
    aircraft_types = {}
    with gzip.open(path, "rt", encoding="utf-8", errors="replace", newline="") as file:
        for fields in csv.reader(file, delimiter=";", quoting=csv.QUOTE_NONE):
            if len(fields) < 6:
                continue
            _, registration, aircraft_type = fields[:3]
            if not registration or not re.fullmatch(r"[A-Z0-9]{2,4}", aircraft_type):
                continue
            built = int(fields[5]) if re.fullmatch(r"\d{4}", fields[5]) else 0
            # Registrations with conflicting type assignments cannot identify a model.
            prior, _ = aircraft_types.setdefault(registration, (aircraft_type, built))
            if prior != aircraft_type:
                aircraft_types[registration] = ("", 0)
    return aircraft_types


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input_dir", type=Path)
    parser.add_argument("soaring_symbols_package", type=Path)
    parser.add_argument("--aircraft-observations", type=Path)
    parser.add_argument("--output", type=Path, default=WORLD / "historical-flights.txt.gz")
    args = parser.parse_args()
    airports, icao, zones = airport_catalog()
    names, airline_codes = airline_catalog(args.soaring_symbols_package)
    tails = {}
    for path in sorted(args.input_dir.glob("tails-*.json")):
        tails.update(json.loads(path.read_bytes()))
    aircraft_types = read_aircraft_types(args.input_dir / "aircraft.csv.gz")
    hkg_aircraft = {}
    if args.aircraft_observations:
        with args.aircraft_observations.open(encoding="utf-8") as file:
            hkg_aircraft = {
                (entry["origin"], entry["destination"], entry["flight"], entry["departure_date"]): entry["aircraft_type"]
                for entry in csv.DictReader(file)
            }
    groups = (
        hk_rows(sorted(args.input_dir.glob("hk-*.json")), airports, zones, names, airline_codes),
        br_rows(sorted(args.input_dir.glob("br-*.csv")), icao, zones, airline_codes),
        us_rows(sorted(args.input_dir.glob("us-*.json")), airports, names, tails, aircraft_types),
    )
    flights = {}
    for group in groups:
        for entry in group:
            source, origin, destination, code, _, number, departure, _, duration, _, _ = entry
            if not code or not number or not 0 < duration <= 1440:
                continue
            key = (source, origin, destination, code, number.lstrip("0") or "0")
            if key not in flights or departure > flights[key][6]:
                flights[key] = entry
    lines = []
    equipped = Counter()
    for (source, origin, destination, code, number), entry in sorted(flights.items()):
        aircraft = entry[-1]
        if source == "HK":
            aircraft = hkg_aircraft.get((origin, destination, code + number, entry[6][:10]), "")
        if aircraft:
            equipped[source] += 1
        lines.append("|".join(map(str, (*entry[:-1], aircraft))))
    if {key[0] for key in flights} != {"HK", "BR", "US"}:
        raise RuntimeError("Expected records from HKIA, ANAC and BTS before replacing the snapshot.")
    data = ("\n".join(lines) + "\n").encode("utf-8")
    compressed = gzip.compress(data, mtime=0)
    args.output.write_bytes(compressed)
    print(dict(Counter(key[0] for key in flights)), f"{len(compressed):,} bytes")
    print("Aircraft coverage:", dict(equipped))


if __name__ == "__main__":
    main()
