"""Draws the Dropkeeper icons (monogram D) without external libraries.

Writes src/Dropkeeper.App/Assets/app.ico (16, 24, 32, 48, 64, 128, 256 px, PNG entries),
the tray icons tray-*.png (32 px) and packaging/linux/dropkeeper.png (256 px, the Linux menu icon).
Run from the repository root:

    python3 tools/icons/generate.py

Geometry is in a 64x64 box, the same as the design's SVG:
  tile  rounded square, radius 14
  D     M16 13 H31 C44 13 51 21.5 51 32 C51 42.5 44 51 31 51 H16 Z
  drop  M32 22 C32 22 25.5 30.5 25.5 35 A6.5 6.5 0 0 0 38.5 35 C38.5 30.5 32 22 32 22 Z
"""

import math
import struct
import zlib
from pathlib import Path

BLACK = (0x17, 0x1A, 0x21)
NAVY = (0x1B, 0x28, 0x38)
WHITE = (0xFF, 0xFF, 0xFF)

# Tray: the drop shows the state. Steam-like hues, told apart by lightness too.
TRAY = {
    "tray-farming": (0x66, 0xC0, 0xF4),  # light blue: farming / connecting
    "tray-paused": (0x8F, 0x98, 0xA0),   # grey: paused by the user
    "tray-playing": (0xF4, 0xB9, 0x42),  # amber: a real game is open elsewhere
    "tray-done": (0x90, 0xBA, 0x3C),     # green: no cards left
    "tray-login": (0xE0, 0x5D, 0x44),    # red-orange: needs login / error
}

SS = 8  # supersampling per axis


def cubic(p0, p1, p2, p3, n=24):
    pts = []
    for i in range(1, n + 1):
        t = i / n
        u = 1 - t
        pts.append((
            u**3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t**3 * p3[0],
            u**3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t**3 * p3[1],
        ))
    return pts


def tile():
    r, pts = 14, []
    for cx, cy, a0 in ((64 - r, r, -90), (64 - r, 64 - r, 0), (r, 64 - r, 90), (r, r, 180)):
        for i in range(0, 25):
            a = math.radians(a0 + 90 * i / 24)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def letter_d():
    pts = [(16, 13), (31, 13)]
    pts += cubic((31, 13), (44, 13), (51, 21.5), (51, 32))
    pts += cubic((51, 32), (51, 42.5), (44, 51), (31, 51))
    pts += [(16, 51)]
    return pts


def drop():
    pts = [(32, 22)]
    pts += cubic((32, 22), (32, 22), (25.5, 30.5), (25.5, 35))
    for i in range(1, 25):  # lower half circle, left to right through the bottom
        a = math.pi - math.pi * i / 24
        pts.append((32 + 6.5 * math.cos(a), 35 + 6.5 * math.sin(a)))
    pts += cubic((38.5, 35), (38.5, 30.5), (32, 22), (32, 22))
    return pts


def coverage(poly, size):
    """Fraction of each pixel inside poly (even-odd), by supersampled scanlines."""
    scale = size / 64
    edges = [((x0 * scale, y0 * scale), (x1 * scale, y1 * scale))
             for (x0, y0), (x1, y1) in zip(poly, poly[1:] + poly[:1]) if y0 != y1]
    cov = [[0.0] * size for _ in range(size)]
    step = 1 / SS
    for row in range(size * SS):
        y = (row + 0.5) * step
        xs = sorted(x0 + (y - y0) * (x1 - x0) / (y1 - y0)
                    for (x0, y0), (x1, y1) in edges if min(y0, y1) <= y < max(y0, y1))
        line = cov[row // SS]
        for a, b in zip(xs[0::2], xs[1::2]):
            for col in range(max(0, int(a * SS)), min(size * SS, int(math.ceil(b * SS)))):
                cx = (col + 0.5) * step
                if a <= cx < b:
                    line[col // SS] += 1 / (SS * SS)
    return cov


def render(size, drop_color):
    px = [[(0.0, 0.0, 0.0, 0.0)] * size for _ in range(size)]  # premultiplied rgba

    def paint(poly, color):
        cov = coverage(poly, size)
        for y in range(size):
            for x in range(size):
                c = min(cov[y][x], 1.0)
                if c:
                    r, g, b, a = px[y][x]
                    px[y][x] = (color[0] / 255 * c + r * (1 - c), color[1] / 255 * c + g * (1 - c),
                                color[2] / 255 * c + b * (1 - c), c + a * (1 - c))

    paint(tile(), BLACK)
    paint(letter_d(), WHITE)
    paint(drop(), drop_color)
    return px


def png(px):
    size = len(px)
    raw = bytearray()
    for row in px:
        raw.append(0)
        for r, g, b, a in row:
            if a:
                raw += bytes((round(r / a * 255), round(g / a * 255), round(b / a * 255), round(a * 255)))
            else:
                raw += b"\0\0\0\0"

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))


def ico(images):
    head = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries, blobs = b"", b""
    for size, data in images:
        entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
        blobs += data
    return head + entries + blobs


def main():
    root = Path(__file__).resolve().parents[2]
    assets = root / "src" / "Dropkeeper.App" / "Assets"
    sizes = (16, 24, 32, 48, 64, 128, 256)
    (assets / "app.ico").write_bytes(ico([(s, png(render(s, NAVY))) for s in sizes]))
    for name, color in TRAY.items():
        (assets / f"{name}.png").write_bytes(png(render(32, color)))
    linux = root / "packaging" / "linux"
    linux.mkdir(parents=True, exist_ok=True)
    (linux / "dropkeeper.png").write_bytes(png(render(256, NAVY)))
    print("wrote app.ico, packaging/linux/dropkeeper.png and", ", ".join(TRAY))


if __name__ == "__main__":
    main()
