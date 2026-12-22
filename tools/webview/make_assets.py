#!/usr/bin/env python3
"""Writes the images of the webview corpus and blind pages (plan D13, D15) into tests/assets/verification/webview/assets.

make_assets.py [--out DIR] [--check]

Every file is drawn here (no outside image): renders, shots, icons, sprites, turntable frames and model previews for
the blind pages; for the corpus a 16x16 sprite, transparent PNGs, a before/after pair, a Display P3 JPEG (its
profile written here from the published primaries), an EXIF-rotated JPEG, an animated GIF and WebP with unequal
delays, and a 4,000x3,000 JPEG under 2 MB. SPEC lists each file's format, size and frame count and needs only the
standard library, so tools/tests/test_webview_assets.py reads it without Pillow. Pillow decides the bytes, so writing
refuses any Pillow but PILLOW. --check rebuilds into a scratch folder and compares bytes with the committed files.
"""

import argparse
import colorsys
import filecmp
import math
import os
import random
import shutil
import struct
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
DEFAULT_OUT = os.path.join(ROOT, "tests", "assets", "verification", "webview", "assets")
PILLOW = "12.3.0"
LARGE_LIMIT = 2 * 1024 * 1024
GIF_DELAYS = [100, 200, 300, 400]
ICONS = ("sword", "shield", "potion", "scroll")


def _spec():
    entries = []

    def add(path, fmt, width, height, maker, *args, frames=1):
        entries.append({"path": path, "format": fmt, "width": width, "height": height, "frames": frames,
                        "maker": maker, "args": args})

    for n in range(1, 13):
        add(f"renders/render-{n:02d}.png", "png", 1024, 768, "render", n)
    for n in range(1, 17):
        add(f"shots/shot-{n:02d}.jpg", "jpeg", 800, 600, "shot", n)
    for icon in ICONS:
        for variant in "abc":
            add(f"icons/{icon}-{variant}.png", "png", 128, 128, "icon", icon, variant)
    for variant in ("before", "after"):
        add(f"sprites/knight-{variant}.png", "png", 64, 64, "knight", variant)
    for export in ("gltf", "fbx", "obj"):
        add(f"models/oak-{export}.png", "png", 512, 512, "oak", export)
    for i in range(24):
        add(f"turntable/frame-{i:02d}.png", "png", 1024, 1024, "turntable", i)
    add("sprites/hero-16.png", "png", 16, 16, "hero")
    add("alpha/alpha-gradient.png", "png", 256, 256, "alpha_gradient")
    add("alpha/alpha-palette.png", "png", 128, 128, "alpha_palette")
    add("alpha/alpha-cutout.png", "png", 256, 256, "alpha_cutout")
    for variant in ("before", "after"):
        add(f"compare/{variant}.png", "png", 960, 640, "compare", variant)
    add("colour/p3-swatches.jpg", "jpeg", 400, 300, "p3_swatches")
    # Stored 600x400 with EXIF orientation 6: shown 400x600, the stored left edge on top.
    add("colour/exif-rotated.jpg", "jpeg", 600, 400, "exif_rotated")
    add("colour/spinner.gif", "gif", 96, 96, "spinner_gif", frames=len(GIF_DELAYS))
    add("colour/spinner.webp", "webp", 96, 96, "spinner_webp", frames=len(GIF_DELAYS))
    add("colour/large-4000x3000.jpg", "jpeg", 4000, 3000, "large")
    return entries


SPEC = _spec()

# Display P3: the DCI-P3 primaries with the D65 white and the sRGB curve.
P3_PRIMARIES = ((0.680, 0.320), (0.265, 0.690), (0.150, 0.060))
D65 = (0.3127, 0.3290)
D50_XYZ = (0.9642, 1.0, 0.8249)
# The P3-encoded values of the four swatches, top-left, top-right, bottom-left, bottom-right; each inside sRGB's gamut
# but the first, so the probes see the profile applied and one clipped colour.
P3_SWATCHES = ((255, 0, 0), (200, 120, 60), (80, 140, 200), (120, 200, 90))


def _rgb_to_xyz_matrix(primaries, white):
    def xyz(x, y):
        return (x / y, 1.0, (1 - x - y) / y)

    columns = [xyz(*p) for p in primaries]
    m = [[columns[c][r] for c in range(3)] for r in range(3)]
    w = xyz(*white)
    s = _solve(m, w)
    return [[m[r][c] * s[c] for c in range(3)] for r in range(3)]


def _solve(m, v):
    det = _det(m)
    out = []
    for c in range(3):
        mc = [row[:] for row in m]
        for r in range(3):
            mc[r][c] = v[r]
        out.append(_det(mc) / det)
    return out


def _det(m):
    return (m[0][0] * (m[1][1] * m[2][2] - m[1][2] * m[2][1]) - m[0][1] * (m[1][0] * m[2][2] - m[1][2] * m[2][0])
            + m[0][2] * (m[1][0] * m[2][1] - m[1][1] * m[2][0]))


def _mul(a, b):
    return [[sum(a[r][k] * b[k][c] for k in range(3)) for c in range(3)] for r in range(3)]


def _inverse(m):
    det = _det(m)
    cof = [[0.0] * 3 for _ in range(3)]
    for r in range(3):
        for c in range(3):
            minor = [[m[i][j] for j in range(3) if j != c] for i in range(3) if i != r]
            cof[c][r] = ((-1) ** (r + c)) * (minor[0][0] * minor[1][1] - minor[0][1] * minor[1][0]) / det
    return cof


def _bradford(source_white_xyz, target_white_xyz):
    b = [[0.8951, 0.2664, -0.1614], [-0.7502, 1.7135, 0.0367], [0.0389, -0.0685, 1.0296]]
    s = [sum(b[r][k] * source_white_xyz[k] for k in range(3)) for r in range(3)]
    t = [sum(b[r][k] * target_white_xyz[k] for k in range(3)) for r in range(3)]
    scale = [[t[r] / s[r] if r == c else 0.0 for c in range(3)] for r in range(3)]
    return _mul(_inverse(b), _mul(scale, b))


def display_p3_profile():
    """A v4 matrix/TRC ICC profile of Display P3 (D50-adapted colorants, a chad tag, the sRGB curve as para type 3)."""
    to_xyz = _rgb_to_xyz_matrix(P3_PRIMARIES, D65)
    d65_xyz = (D65[0] / D65[1], 1.0, (1 - D65[0] - D65[1]) / D65[1])
    chad = _bradford(d65_xyz, D50_XYZ)
    adapted = _mul(chad, to_xyz)

    def s15(v):
        return struct.pack(">i", int(round(v * 65536)))

    def xyz_tag(x, y, z):
        return b"XYZ " + b"\0" * 4 + s15(x) + s15(y) + s15(z)

    def mluc(text):
        data = text.encode("utf-16-be")
        return b"mluc" + b"\0" * 4 + struct.pack(">II", 1, 12) + b"enUS" + struct.pack(">II", len(data), 28) + data

    para = b"para" + b"\0" * 4 + struct.pack(">HH", 3, 0) + b"".join(
        s15(v) for v in (2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045))
    chad_tag = b"sf32" + b"\0" * 4 + b"".join(s15(chad[r][c]) for r in range(3) for c in range(3))
    tags = [
        (b"desc", mluc("Display P3 (Darkraise webview)")),
        (b"cprt", mluc("No copyright, use freely")),
        (b"wtpt", xyz_tag(*D50_XYZ)),
        (b"chad", chad_tag),
        (b"rXYZ", xyz_tag(*(adapted[r][0] for r in range(3)))),
        (b"gXYZ", xyz_tag(*(adapted[r][1] for r in range(3)))),
        (b"bXYZ", xyz_tag(*(adapted[r][2] for r in range(3)))),
        (b"rTRC", para),
        (b"gTRC", para),
        (b"bTRC", para),
    ]
    table_size = 4 + 12 * len(tags)
    offset = 128 + table_size
    directory, body, placed = b"", b"", {}
    for signature, data in tags:
        if data in placed:
            directory += signature + struct.pack(">II", placed[data], len(data))
            continue
        while (offset + len(body)) % 4:
            body += b"\0"
        placed[data] = offset + len(body)
        directory += signature + struct.pack(">II", placed[data], len(data))
        body += data
    while len(body) % 4:
        body += b"\0"
    size = 128 + table_size + len(body)
    header = (struct.pack(">I", size) + b"\0" * 4 + struct.pack(">I", 0x04300000) + b"mntrRGB XYZ "
              + struct.pack(">6H", 2026, 12, 17, 0, 0, 0) + b"acsp" + b"\0" * 4 + struct.pack(">I", 0) + b"\0" * 8
              + b"\0" * 8 + struct.pack(">I", 0) + s15(D50_XYZ[0]) + s15(D50_XYZ[1]) + s15(D50_XYZ[2]) + b"\0" * 4
              + b"\0" * 16 + b"\0" * 28)
    assert len(header) == 128
    return header + struct.pack(">I", len(tags)) + directory + body


# ---- drawing (Pillow) ----

def _font(size):
    from PIL import ImageFont

    return ImageFont.load_default(size=size)


def _hsv(h, s, v):
    r, g, b = colorsys.hsv_to_rgb(h % 1.0, s, v)
    return (round(r * 255), round(g * 255), round(b * 255))


def _vertical_gradient(image, top, bottom, y0=0, y1=None):
    from PIL import ImageDraw

    draw = ImageDraw.Draw(image)
    y1 = image.height if y1 is None else y1
    for y in range(y0, y1):
        t = (y - y0) / max(1, y1 - y0 - 1)
        draw.line([(0, y), (image.width, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)))


def make_render(n):
    from PIL import Image, ImageDraw

    hue = (n - 1) / 12
    image = Image.new("RGB", (1024, 768))
    _vertical_gradient(image, _hsv(hue, 0.35, 0.95), _hsv(hue + 0.05, 0.55, 0.65), 0, 520)
    _vertical_gradient(image, _hsv(hue + 0.5, 0.25, 0.55), _hsv(hue + 0.5, 0.35, 0.3), 520, 768)
    draw = ImageDraw.Draw(image)
    cx, cy, radius = 300 + (n * 47) % 420, 420, 110 + (n % 4) * 20
    for step in range(radius, 0, -4):
        light = 0.35 + 0.6 * (1 - step / radius)
        draw.ellipse([cx - step - radius * 0.25 * (1 - step / radius), cy - step, cx + step, cy + step],
                     fill=_hsv(hue + 0.33, 0.6, light))
    draw.ellipse([cx - radius, 600, cx + radius, 640], fill=_hsv(hue + 0.5, 0.4, 0.2))
    draw.rectangle([700, 380, 860, 600], fill=_hsv(hue + 0.66, 0.5, 0.7), outline=(20, 20, 20), width=3)
    draw.text((32, 28), f"Render {n:02d}", font=_font(40), fill=(255, 255, 255))
    return image


def make_shot(n):
    from PIL import Image, ImageDraw

    rng = random.Random(20261217 + n)
    image = Image.new("RGB", (800, 600))
    _vertical_gradient(image, _hsv(rng.random(), 0.3, 0.9), _hsv(rng.random(), 0.4, 0.4))
    draw = ImageDraw.Draw(image)
    for _ in range(9):
        x, y = rng.randrange(0, 700), rng.randrange(200, 560)
        w, h = rng.randrange(40, 180), rng.randrange(40, 200)
        colour = _hsv(rng.random(), 0.55, 0.45 + rng.random() * 0.5)
        if rng.random() < 0.5:
            draw.rectangle([x, y - h, x + w, y], fill=colour, outline=(30, 30, 30), width=2)
        else:
            draw.ellipse([x, y - h, x + w, y], fill=colour, outline=(30, 30, 30), width=2)
    draw.text((24, 20), f"Shot {n:02d}", font=_font(32), fill=(255, 255, 255))
    return image


def make_icon(icon, variant):
    from PIL import Image, ImageDraw

    tint = {"a": 0.0, "b": 0.33, "c": 0.62}[variant]
    image = Image.new("RGBA", (128, 128), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    main, dark = _hsv(0.08 + tint, 0.6, 0.9) + (255,), _hsv(0.08 + tint, 0.7, 0.4) + (255,)
    if icon == "sword":
        draw.polygon([(60, 10), (68, 10), (68, 84), (60, 84)], fill=(210, 215, 225, 255), outline=dark)
        draw.rectangle([38, 84, 90, 94], fill=main, outline=dark)
        draw.rectangle([59, 94, 69, 116], fill=dark)
        draw.ellipse([56, 112, 72, 126], fill=main)
    elif icon == "shield":
        draw.polygon([(20, 18), (108, 18), (108, 64), (64, 118), (20, 64)], fill=main, outline=dark, width=4)
        draw.line([(64, 22), (64, 110)], fill=dark, width=6)
        draw.line([(24, 52), (104, 52)], fill=dark, width=6)
    elif icon == "potion":
        draw.rectangle([54, 10, 74, 38], fill=(200, 180, 150, 255), outline=dark)
        draw.ellipse([22, 34, 106, 118], fill=main, outline=dark, width=4)
        draw.ellipse([40, 50, 60, 66], fill=(255, 255, 255, 180))
    else:
        draw.rectangle([26, 24, 102, 104], fill=(235, 220, 180, 255), outline=dark, width=3)
        draw.ellipse([16, 16, 36, 36], fill=main)
        draw.ellipse([92, 92, 112, 112], fill=main)
        for y in range(40, 96, 12):
            draw.line([(38, y), (90, y)], fill=dark, width=3)
    if variant != "a":
        draw.ellipse([100, 4, 124, 28], fill=dark)
    return image


KNIGHT = [
    "................",
    "......XXXX......",
    ".....XHHHHX.....",
    ".....XHVVHX.....",
    ".....XHHHHX.....",
    "......XXXX......",
    "....XXAAAAXX....",
    "...XAAAAAAAAX.SS",
    "..XSSXAAAAAAX.S.",
    "..XSSXAAAAAAXS..",
    "..XSSXAAAAAASS..",
    "...XX.AAAAAA....",
    "......LL..LL....",
    "......LL..LL....",
    ".....BBB..BBB...",
    "................",
]


def _pixel_map(rows, palette, scale):
    from PIL import Image

    image = Image.new("RGBA", (len(rows[0]) * scale, len(rows) * scale), (0, 0, 0, 0))
    pixels = image.load()
    for y, row in enumerate(rows):
        for x, key in enumerate(row):
            if key == ".":
                continue
            for dy in range(scale):
                for dx in range(scale):
                    pixels[x * scale + dx, y * scale + dy] = palette[key]
    return image


def make_knight(variant):
    palette = {"X": (24, 24, 32, 255), "H": (170, 175, 190, 255), "V": (40, 200, 255, 255),
               "A": (120, 125, 140, 255), "S": (200, 40, 40, 255), "L": (80, 60, 40, 255), "B": (50, 35, 25, 255)}
    if variant == "after":
        palette.update({"S": (40, 90, 220, 255), "V": (255, 200, 40, 255), "A": (150, 140, 110, 255)})
    return _pixel_map(KNIGHT, palette, 4)


HERO = [
    "......RRRR......",
    ".....RRRRRR.....",
    ".....SSKSKS.....",
    "....SSSSSSSS....",
    ".....SSSSSS.....",
    "....GGGYYGGG....",
    "...GGGGYYGGGG...",
    "..SSGGGGGGGGSS..",
    "..SS.GGGGGG.SS..",
    ".....BBBBBB.....",
    ".....BBBBBB.....",
    ".....BB..BB.....",
    "....WWW..WWW....",
    "................",
    "C.C.C.C.C.C.C.C.",
    ".M.M.M.M.M.M.M.M",
]


def make_hero():
    palette = {"R": (220, 30, 30, 255), "S": (255, 205, 160, 255), "K": (0, 0, 0, 255), "G": (20, 160, 60, 255),
               "Y": (250, 220, 0, 255), "B": (30, 60, 200, 255), "W": (110, 70, 30, 255), "C": (0, 255, 255, 255),
               "M": (255, 0, 255, 255)}
    return _pixel_map(HERO, palette, 1)


def make_alpha_gradient():
    from PIL import Image

    image = Image.new("RGBA", (256, 256))
    pixels = image.load()
    for y in range(256):
        for x in range(256):
            d = math.hypot(x - 127.5, y - 127.5) / 128
            pixels[x, y] = (230, 80, 40, max(0, round(255 * (1 - d))))
    return image


def make_alpha_palette():
    from PIL import Image, ImageDraw

    image = Image.new("P", (128, 128), 0)
    image.putpalette([0, 0, 0, 40, 120, 220, 250, 200, 0, 20, 160, 60] + [0] * (256 - 4) * 3)
    draw = ImageDraw.Draw(image)
    draw.rectangle([16, 16, 111, 111], fill=1)
    draw.ellipse([36, 36, 91, 91], fill=2)
    draw.rectangle([56, 0, 71, 127], fill=3)
    draw.ellipse([52, 52, 75, 75], fill=0)
    image.info["transparency"] = 0
    return image


def make_alpha_cutout():
    from PIL import Image, ImageDraw

    image = Image.new("RGBA", (256, 256), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    points = []
    for k in range(10):
        radius = 120 if k % 2 == 0 else 50
        angle = math.pi / 2 + k * math.pi / 5
        points.append((128 + radius * math.cos(angle), 128 - radius * math.sin(angle)))
    draw.polygon(points, fill=(40, 40, 200, 255))
    draw.ellipse([108, 108, 148, 148], fill=(255, 255, 255, 128))
    return image


def make_compare(variant):
    from PIL import Image, ImageDraw

    image = Image.new("RGB", (960, 640))
    if variant == "before":
        _vertical_gradient(image, (120, 160, 210), (60, 70, 90))
    else:
        _vertical_gradient(image, (235, 170, 110), (90, 60, 70))
    draw = ImageDraw.Draw(image)
    draw.rectangle([0, 460, 960, 640], fill=(70, 90, 60) if variant == "before" else (90, 80, 50))
    draw.polygon([(300, 460), (420, 200), (540, 460)], fill=(130, 130, 140) if variant == "before" else (170, 150, 140))
    draw.ellipse([600, 300, 780, 480], fill=(200, 60, 60) if variant == "before" else (220, 120, 40))
    if variant == "after":
        draw.ellipse([760, 60, 860, 160], fill=(255, 230, 150))
    draw.text((24, 20), variant.capitalize(), font=_font(48), fill=(255, 255, 255))
    return image


def make_p3_swatches():
    from PIL import Image, ImageDraw

    image = Image.new("RGB", (400, 300))
    draw = ImageDraw.Draw(image)
    for i, colour in enumerate(P3_SWATCHES):
        x, y = (i % 2) * 200, (i // 2) * 150
        draw.rectangle([x, y, x + 199, y + 149], fill=colour)
    return image


def make_exif_rotated():
    from PIL import Image, ImageDraw

    image = Image.new("RGB", (600, 400), (235, 235, 235))
    draw = ImageDraw.Draw(image)
    draw.rectangle([0, 0, 79, 399], fill=(200, 30, 30))
    draw.polygon([(160, 200), (300, 80), (300, 320)], fill=(30, 30, 30))
    draw.rectangle([520, 0, 599, 399], fill=(30, 120, 200))
    return image


def _spinner_frames():
    from PIL import Image, ImageDraw

    colours = [(220, 50, 50), (240, 180, 30), (40, 170, 80), (50, 100, 220)]
    frames = []
    for k, colour in enumerate(colours):
        image = Image.new("RGB", (96, 96), (245, 245, 245))
        draw = ImageDraw.Draw(image)
        draw.ellipse([8, 8, 87, 87], outline=(200, 200, 200), width=12)
        draw.pieslice([8, 8, 87, 87], start=-90 + k * 90, end=k * 90, fill=colour)
        draw.ellipse([26, 26, 69, 69], fill=(245, 245, 245))
        draw.rectangle([44, 44, 51, 51], fill=colour)
        frames.append(image)
    return frames


def make_large():
    from PIL import Image, ImageDraw

    image = Image.new("RGB", (4000, 3000))
    _vertical_gradient(image, (40, 60, 110), (200, 140, 90))
    draw = ImageDraw.Draw(image)
    for x in range(0, 4000, 250):
        draw.line([(x, 0), (x, 2999)], fill=(255, 255, 255), width=4)
    for y in range(0, 3000, 250):
        draw.line([(0, y), (3999, y)], fill=(255, 255, 255), width=4)
    draw.ellipse([1400, 900, 2600, 2100], fill=(230, 200, 60), outline=(20, 20, 20), width=12)
    draw.text((120, 100), "4000 x 3000", font=_font(160), fill=(255, 255, 255))
    return image


def make_oak(export):
    from PIL import Image, ImageDraw

    image = Image.new("RGB", (512, 512), (52, 56, 64))
    draw = ImageDraw.Draw(image)
    draw.ellipse([136, 440, 376, 480], fill=(36, 38, 44))
    draw.rectangle([236, 280, 276, 460], fill=(110, 75, 45))
    if export != "obj":
        draw.line([(256, 330), (190, 270)], fill=(110, 75, 45), width=14)
    green = {"gltf": (70, 150, 70), "fbx": (50, 115, 55), "obj": (80, 160, 60)}[export]
    for x, y, r in ((256, 170, 110), (170, 230, 80), (342, 230, 80), (256, 260, 90)):
        draw.ellipse([x - r, y - r, x + r, y + r], fill=green)
    draw.text((16, 12), f"oak.{export}", font=_font(28), fill=(230, 230, 230))
    return image


def make_turntable(i):
    from PIL import Image, ImageDraw

    image = Image.new("RGB", (1024, 1024), (60, 64, 72))
    draw = ImageDraw.Draw(image)
    draw.ellipse([262, 760, 762, 860], fill=(44, 46, 52))
    angle = math.radians(i * 15)
    corners = [(-1, -1), (1, -1), (1, 1), (-1, 1)]

    def project(x, z, y):
        rx = x * math.cos(angle) - z * math.sin(angle)
        rz = x * math.sin(angle) + z * math.cos(angle)
        return (512 + rx * 200, 520 - y * 220 + rz * 70)

    faces = []
    for k in range(4):
        a, b = corners[k], corners[(k + 1) % 4]
        mid_z = ((a[0] + b[0]) / 2) * math.sin(angle) + ((a[1] + b[1]) / 2) * math.cos(angle)
        polygon = [project(a[0], a[1], -1), project(b[0], b[1], -1), project(b[0], b[1], 1), project(a[0], a[1], 1)]
        faces.append((mid_z, k, polygon))
    shades = [(200, 90, 70), (90, 170, 90), (80, 120, 210), (220, 190, 80)]
    for _, k, polygon in sorted(faces):
        draw.polygon(polygon, fill=shades[k], outline=(20, 20, 20))
    draw.polygon([project(x, z, 1) for x, z in corners], fill=(235, 235, 235), outline=(20, 20, 20))
    draw.text((32, 28), f"{i * 15:03d}\u00b0", font=_font(56), fill=(240, 240, 240))
    return image


def write(entry, out):
    from PIL import Image

    path = os.path.join(out, entry["path"])
    os.makedirs(os.path.dirname(path), exist_ok=True)
    maker = entry["maker"]
    if maker == "spinner_gif":
        frames = _spinner_frames()
        frames[0].save(path, save_all=True, append_images=frames[1:], duration=GIF_DELAYS, loop=0, optimize=False,
                       disposal=1)
        return
    if maker == "spinner_webp":
        frames = _spinner_frames()
        frames[0].save(path, save_all=True, append_images=frames[1:], duration=GIF_DELAYS, loop=0, lossless=True,
                       method=4)
        return
    image = globals()["make_" + maker](*entry["args"])
    if maker == "p3_swatches":
        image.save(path, quality=95, subsampling=0, icc_profile=display_p3_profile())
    elif maker == "exif_rotated":
        exif = Image.Exif()
        exif[0x0112] = 6
        image.save(path, quality=90, exif=exif.tobytes())
    elif maker == "large":
        image.save(path, quality=80)
    elif entry["format"] == "jpeg":
        image.save(path, quality=85)
    else:
        image.save(path, optimize=True)


def write_all(out):
    import PIL

    if PIL.__version__ != PILLOW:
        raise SystemExit(f"make_assets.py needs Pillow {PILLOW} (found {PIL.__version__}): it decides the bytes")
    for entry in SPEC:
        write(entry, out)
    large = os.path.join(out, "colour", "large-4000x3000.jpg")
    if os.path.getsize(large) >= LARGE_LIMIT:
        raise SystemExit(f"{large} is {os.path.getsize(large)} bytes, over the 2 MB the corpus allows")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", default=DEFAULT_OUT)
    parser.add_argument("--check", action="store_true", help="rebuild into a scratch folder and compare with --out")
    args = parser.parse_args(argv)

    if not args.check:
        expected = {os.path.normpath(e["path"]) for e in SPEC}
        if os.path.isdir(args.out):
            for folder, _, files in os.walk(args.out):
                for name in files:
                    path = os.path.join(folder, name)
                    if os.path.normpath(os.path.relpath(path, args.out)) not in expected:
                        os.remove(path)
        write_all(args.out)
        print(f"{len(SPEC)} files in {args.out}")
        return 0

    scratch = tempfile.mkdtemp()
    try:
        write_all(scratch)
        differ = [e["path"] for e in SPEC
                  if not os.path.isfile(os.path.join(args.out, e["path"]))
                  or not filecmp.cmp(os.path.join(scratch, e["path"]), os.path.join(args.out, e["path"]), shallow=False)]
    finally:
        shutil.rmtree(scratch)
    for path in differ:
        print(f"differs from a fresh build: {path}")
    print("assets match" if not differ else f"{len(differ)} of {len(SPEC)} files differ")
    return 1 if differ else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
