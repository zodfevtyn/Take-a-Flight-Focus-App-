"""Generate editable airline brand/usage colors from the local light PNGs.

Run from any directory: python tools/build_airline_colors.py
Uses only the Python standard library. Source PNGs must be non-interlaced,
8-bit RGBA (the format produced by tools/build_airline_icons.mjs).
"""
from __future__ import annotations

import json
import struct
import zlib
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "TakeAFlight.App" / "Assets" / "Airlines"
OUTPUT = ASSETS / "airline-colors.json"
WHITE = (255, 255, 255)
MIN_CONTRAST = 4.5


def read_rgba(path: Path) -> Counter[tuple[int, int, int]]:
    """Count fully opaque RGB pixels, ignoring transparency and antialiasing."""
    data = path.read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"Not a PNG: {path}")
    offset, compressed = 8, bytearray()
    width = height = 0
    while offset < len(data):
        length = struct.unpack_from(">I", data, offset)[0]
        kind = data[offset + 4:offset + 8]
        payload = data[offset + 8:offset + 8 + length]
        if kind == b"IHDR":
            width, height, depth, color_type, compression, filtering, interlace = struct.unpack(">IIBBBBB", payload)
            if (depth, color_type, compression, filtering, interlace) != (8, 6, 0, 0, 0):
                raise ValueError(f"Expected non-interlaced 8-bit RGBA: {path}")
        elif kind == b"IDAT":
            compressed.extend(payload)
        elif kind == b"IEND":
            break
        offset += length + 12

    raw = zlib.decompress(compressed)
    stride = width * 4
    rows = bytearray()
    previous = bytearray(stride)
    position = 0
    for _ in range(height):
        filter_type = raw[position]
        row = bytearray(raw[position + 1:position + 1 + stride])
        position += stride + 1
        for index in range(stride):
            left = row[index - 4] if index >= 4 else 0
            up = previous[index]
            upper_left = previous[index - 4] if index >= 4 else 0
            if filter_type == 0:
                predictor = 0
            elif filter_type == 1:
                predictor = left
            elif filter_type == 2:
                predictor = up
            elif filter_type == 3:
                predictor = (left + up) // 2
            elif filter_type == 4:
                estimate = left + up - upper_left
                distances = (abs(estimate - left), abs(estimate - up), abs(estimate - upper_left))
                predictor = (left, up, upper_left)[distances.index(min(distances))]
            else:
                raise ValueError(f"Unsupported PNG filter {filter_type}: {path}")
            row[index] = (row[index] + predictor) & 255
        rows.extend(row)
        previous = row

    return Counter(
        (rows[index], rows[index + 1], rows[index + 2])
        for index in range(0, len(rows), 4)
        if rows[index + 3] == 255
    )


def luminance(color: tuple[int, int, int]) -> float:
    channels = [channel / 255 for channel in color]
    linear = [channel / 12.92 if channel <= 0.04045 else ((channel + 0.055) / 1.055) ** 2.4 for channel in channels]
    return 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2]


def contrast_on_white(color: tuple[int, int, int]) -> float:
    return 1.05 / (luminance(color) + 0.05)


def usage_color(brand: tuple[int, int, int]) -> tuple[int, int, int]:
    """Preserve brand hue by scaling RGB toward black until text is readable."""
    if contrast_on_white(brand) >= MIN_CONTRAST:
        return brand
    low, high = 0.0, 1.0
    for _ in range(20):
        scale = (low + high) / 2
        candidate = tuple(round(channel * scale) for channel in brand)
        if contrast_on_white(candidate) >= MIN_CONTRAST:
            low = scale
        else:
            high = scale
    return tuple(round(channel * low) for channel in brand)


def hex_color(color: tuple[int, int, int]) -> str:
    return "#" + "".join(f"{channel:02X}" for channel in color)


def main() -> None:
    colors = []
    for line in (ASSETS / "available-logos.txt").read_text(encoding="utf-8-sig").splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        code, source, _ = (field.strip() for field in line.split("|"))
        counts = read_rgba(ASSETS / source)
        if not counts:
            raise ValueError(f"No opaque pixels in {source}")
        brand = max(counts, key=lambda color: (counts[color], sum(color)))
        colors.append({
            "code": code.upper(),
            "brandColor": hex_color(brand),
            "usageColor": hex_color(usage_color(brand)),
            "sourceFile": source,
        })
    OUTPUT.write_text(json.dumps(colors, indent=2) + "\n", encoding="utf-8")
    print(f"Generated {len(colors)} airline colors in {OUTPUT}")


if __name__ == "__main__":
    main()
