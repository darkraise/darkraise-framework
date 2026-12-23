#!/usr/bin/env python3
"""The asset-viewer programme's fixtures under tests/assets/verification/fixtures, made for the tests.

  tools/assets/fixtures.py            write the fixtures this script makes byte for byte
  tools/assets/fixtures.py --encoded  write those, and the ones an encoder makes: jpg (Pillow), ogg and mp3
                                      (libsndfile through soundfile); their bytes follow the encoder's version
  tools/assets/fixtures.py --check    exit 1 when a byte-for-byte fixture on disk differs from what this script makes

--out DIR names another folder than the committed one. Each file's origin and licence are in fixtures.json beside
the fixtures: a file added here is added there.
"""

import argparse
import base64
import io
import json
import os
import struct
import sys
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))

import jbig2_reference  # noqa: E402
import jbig2_writer  # noqa: E402

FIXTURES = os.path.join(ROOT, "tests", "assets", "verification", "fixtures")
GENERATOR = "darkraise tools/assets/fixtures.py"
SIZE = 16


def picture():
    """Rows of (r, g, b, a): red rises to the right, green downwards, and the lower half is half transparent."""
    return [[(x * 17, y * 17, 255 - x * 17, 255 if y < SIZE // 2 else 128) for x in range(SIZE)] for y in range(SIZE)]


# ---------------------------------------------------------------- images


def stored_zlib(data):
    """A zlib stream of one stored block, so the bytes do not depend on the zlib build."""
    assert len(data) < 65536
    return b"\x78\x01\x01" + struct.pack("<HH", len(data), len(data) ^ 0xFFFF) + data + struct.pack(">I", zlib.adler32(data))


def png_chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


def png(rows):
    raw = b"".join(b"\x00" + bytes(channel for pixel in row for channel in pixel) for row in rows)
    header = struct.pack(">IIBBBBB", len(rows[0]), len(rows), 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", header) + png_chunk(b"IDAT", stored_zlib(raw)) + png_chunk(b"IEND", b"")


def bmp(rows):
    width, height = len(rows[0]), len(rows)
    stride = (width * 3 + 3) & ~3
    pixels = b"".join(
        bytes(channel for r, g, b, _ in row for channel in (b, g, r)).ljust(stride, b"\x00") for row in reversed(rows)
    )
    info = struct.pack("<IiiHHIIiiII", 40, width, height, 1, 24, 0, len(pixels), 2835, 2835, 0, 0)
    return b"BM" + struct.pack("<IHHI", 54 + len(pixels), 0, 0, 54) + info + pixels


GIF_PALETTE = [(17, 24, 39), (239, 68, 68), (34, 197, 94), (250, 204, 21)]


def gif_lzw(code_size, indices):
    clear, end = 1 << code_size, (1 << code_size) + 1
    table = {(index,): index for index in range(clear)}
    width, free = code_size + 1, end + 1
    bits = count = 0
    out = bytearray()

    def emit(code):
        nonlocal bits, count, width
        bits |= code << count
        count += width
        while count >= 8:
            out.append(bits & 0xFF)
            bits >>= 8
            count -= 8
        # The decoder adds its entry one code later, so the width grows after the code that fills it is written.
        if free >= 1 << width and width < 12:
            width += 1

    emit(clear)
    prefix = ()
    for index in indices:
        if prefix + (index,) in table:
            prefix += (index,)
            continue
        emit(table[prefix])
        table[prefix + (index,)] = free
        free += 1
        assert free < 4096, "the picture is too large for one table"
        prefix = (index,)
    emit(table[prefix])
    emit(end)
    if count:
        out.append(bits & 0xFF)
    return bytes(out)


def gif(frames, delay):
    """An animation that loops for ever; `delay` is in hundredths of a second."""
    width, height = len(frames[0][0]), len(frames[0])
    out = bytearray(b"GIF89a" + struct.pack("<HHBBB", width, height, 0xF1, 0, 0))
    out += bytes(channel for colour in GIF_PALETTE for channel in colour)
    out += b"\x21\xff\x0bNETSCAPE2.0\x03\x01\x00\x00\x00"
    for frame in frames:
        out += b"\x21\xf9\x04\x04" + struct.pack("<H", delay) + b"\x00\x00"
        out += b"\x2c" + struct.pack("<HHHHB", 0, 0, width, height, 0)
        data = gif_lzw(2, [index for row in frame for index in row])
        out += b"\x02" + b"".join(bytes([len(data[i : i + 255])]) + data[i : i + 255] for i in range(0, len(data), 255))
        out += b"\x00"
    return bytes(out) + b"\x3b"


def quadrants(turn):
    half = SIZE // 2
    return [[((x >= half) + 2 * (y >= half) + turn) % 4 for x in range(SIZE)] for y in range(SIZE)]


def dds_header(width, height, flags, pitch, mips, pixel_format, caps):
    return b"DDS " + struct.pack("<7I44x", 124, flags, height, width, pitch, 0, mips) + pixel_format + struct.pack("<5I", caps, 0, 0, 0, 0)


def dds_bgra(rows):
    """Uncompressed A8R8G8B8 behind the legacy header."""
    pixel_format = struct.pack("<8I", 32, 0x41, 0, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)
    pixels = b"".join(bytes((b, g, r, a)) for row in rows for r, g, b, a in row)
    return dds_header(len(rows[0]), len(rows), 0x100F, len(rows[0]) * 4, 0, pixel_format, 0x1000) + pixels


def bc1_block(first, second):
    """A four-colour block: each row runs from `first` to `second` through the two colours between them."""

    def rgb565(r, g, b):
        return (r >> 3) << 11 | (g >> 2) << 5 | b >> 3

    high, low = rgb565(*first), rgb565(*second)
    assert high > low, "the first colour must be the larger value for the four-colour mode"
    return struct.pack("<HH", high, low) + bytes([0b01111000]) * 4


def dds_bc1_mips():
    """An 8x8 DXT1 texture with its four mip levels: 2x2 blocks, then one block per smaller level."""
    pixel_format = struct.pack("<2I4s5I", 32, 0x4, b"DXT1", 0, 0, 0, 0, 0)
    blocks = [
        bc1_block((255, 255, 255), (0, 0, 0)),
        bc1_block((255, 64, 64), (64, 0, 0)),
        bc1_block((64, 255, 64), (0, 64, 0)),
        bc1_block((96, 96, 255), (0, 0, 64)),
        bc1_block((255, 255, 0), (0, 0, 128)),
        bc1_block((0, 255, 255), (0, 0, 96)),
        bc1_block((255, 0, 255), (0, 128, 0)),
    ]
    return dds_header(8, 8, 0xA1007, 32, 4, pixel_format, 0x401008) + b"".join(blocks)


SVG = """<?xml version="1.0" encoding="UTF-8"?>
<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
  <defs>
    <linearGradient id="sky" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#3b82f6"/>
      <stop offset="1" stop-color="#dbeafe"/>
    </linearGradient>
  </defs>
  <rect width="64" height="64" fill="url(#sky)"/>
  <circle cx="46" cy="18" r="8" fill="#fde047"/>
  <path d="M0 64 L20 30 L34 48 L46 36 L64 64 Z" fill="#166534"/>
  <rect x="6" y="44" width="12" height="12" rx="2" fill="none" stroke="#111827" stroke-width="2"/>
</svg>
"""

# ---------------------------------------------------------------- models

CUBE_VERTICES = [(-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1), (-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)]
# Each face counter-clockwise seen from outside, with its normal.
CUBE_FACES = [
    ((4, 5, 6, 7), (0, 0, 1)),
    ((1, 0, 3, 2), (0, 0, -1)),
    ((5, 1, 2, 6), (1, 0, 0)),
    ((0, 4, 7, 3), (-1, 0, 0)),
    ((3, 7, 6, 2), (0, 1, 0)),
    ((0, 1, 5, 4), (0, -1, 0)),
]
CORNER_UVS = [(0, 0), (1, 0), (1, 1), (0, 1)]
RED = (0.8, 0.2, 0.2)


def gltf_triangle():
    """A coloured triangle whose buffer is a data URI."""
    indices = struct.pack("<3H2x", 0, 1, 2)
    positions = struct.pack("<9f", 0, 0, 0, 1, 0, 0, 0, 1, 0)
    colours = struct.pack("<9f", 1, 0, 0, 0, 1, 0, 0, 0, 1)
    buffer = indices + positions + colours
    document = {
        "asset": {"version": "2.0", "generator": GENERATOR},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"name": "triangle", "mesh": 0}],
        "meshes": [{"primitives": [{"attributes": {"POSITION": 1, "COLOR_0": 2}, "indices": 0}]}],
        "accessors": [
            {"bufferView": 0, "componentType": 5123, "count": 3, "type": "SCALAR"},
            {"bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3", "min": [0, 0, 0], "max": [1, 1, 0]},
            {"bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC3"},
        ],
        "bufferViews": [
            {"buffer": 0, "byteOffset": 0, "byteLength": 6, "target": 34963},
            {"buffer": 0, "byteOffset": 8, "byteLength": 36, "target": 34962},
            {"buffer": 0, "byteOffset": 44, "byteLength": 36, "target": 34962},
        ],
        "buffers": [
            {
                "byteLength": len(buffer),
                "uri": "data:application/octet-stream;base64," + base64.b64encode(buffer).decode("ascii"),
            }
        ],
    }
    return (json.dumps(document, indent=2) + "\n").encode("utf-8")


def glb_quad(texture):
    """A textured quad: positions, normals, texture coordinates and the PNG `texture` in the binary chunk."""
    parts = [
        struct.pack("<6H", 0, 1, 2, 0, 2, 3),
        struct.pack("<12f", -1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0),
        struct.pack("<12f", *(0, 0, 1) * 4),
        struct.pack("<8f", 0, 1, 1, 1, 1, 0, 0, 0),
        texture,
    ]
    views, binary = [], bytearray()
    for part, target in zip(parts, (34963, 34962, 34962, 34962, None)):
        view = {"buffer": 0, "byteOffset": len(binary), "byteLength": len(part)}
        if target:
            view["target"] = target
        views.append(view)
        binary += part + bytes(-len(part) % 4)
    document = {
        "asset": {"version": "2.0", "generator": GENERATOR},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"name": "quad", "mesh": 0}],
        "meshes": [
            {"primitives": [{"attributes": {"POSITION": 1, "NORMAL": 2, "TEXCOORD_0": 3}, "indices": 0, "material": 0}]}
        ],
        "materials": [
            {"name": "picture", "pbrMetallicRoughness": {"baseColorTexture": {"index": 0}, "metallicFactor": 0}, "alphaMode": "BLEND"}
        ],
        "textures": [{"sampler": 0, "source": 0}],
        "samplers": [{"magFilter": 9728, "minFilter": 9728, "wrapS": 33071, "wrapT": 33071}],
        "images": [{"bufferView": 4, "mimeType": "image/png"}],
        "accessors": [
            {"bufferView": 0, "componentType": 5123, "count": 6, "type": "SCALAR"},
            {"bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC3", "min": [-1, -1, 0], "max": [1, 1, 0]},
            {"bufferView": 2, "componentType": 5126, "count": 4, "type": "VEC3"},
            {"bufferView": 3, "componentType": 5126, "count": 4, "type": "VEC2"},
        ],
        "bufferViews": views,
        "buffers": [{"byteLength": len(binary)}],
    }
    text = json.dumps(document, separators=(",", ":")).encode("utf-8")
    text += b" " * (-len(text) % 4)
    chunks = struct.pack("<II", len(text), 0x4E4F534A) + text + struct.pack("<II", len(binary), 0x004E4942) + binary
    return struct.pack("<III", 0x46546C67, 2, 12 + len(chunks)) + chunks


def obj_cube():
    lines = ["# " + GENERATOR, "mtllib cube.mtl", "o cube"]
    lines += ["v {} {} {}".format(*vertex) for vertex in CUBE_VERTICES]
    lines += ["vt {} {}".format(*uv) for uv in CORNER_UVS]
    lines += ["vn {} {} {}".format(*normal) for _, normal in CUBE_FACES]
    lines += ["usemtl red"]
    for number, (corners, _) in enumerate(CUBE_FACES, 1):
        lines.append("f " + " ".join(f"{vertex + 1}/{corner + 1}/{number}" for corner, vertex in enumerate(corners)))
    return ("\n".join(lines) + "\n").encode("ascii")


def mtl_cube():
    lines = ["# " + GENERATOR, "newmtl red", "Ka 0 0 0", "Kd {} {} {}".format(*RED), "Ks 0.5 0.5 0.5", "Ns 32", "d 1", "illum 2"]
    return ("\n".join(lines) + "\n").encode("ascii")


def fbx_int(value):
    return b"I" + struct.pack("<i", value)


def fbx_long(value):
    return b"L" + struct.pack("<q", value)


def fbx_double(value):
    return b"D" + struct.pack("<d", value)


def fbx_text(value):
    data = value.encode("ascii")
    return b"S" + struct.pack("<I", len(data)) + data


def fbx_array(kind, values):
    """An uncompressed array of doubles (`d`) or 32-bit integers (`i`)."""
    data = struct.pack(f"<{len(values)}{kind}", *values)
    return kind.encode("ascii") + struct.pack("<III", len(values), 0, len(data)) + data


def fbx_node(offset, name, properties=(), children=(), last=False):
    """The record of one node written at `offset`, laid out as Blender's exporter does (version 7400)."""
    name = name.encode("ascii")
    start = offset + 13 + len(name)
    body = bytearray(b"".join(properties))
    listed = len(body)
    if children:
        for position, child in enumerate(children):
            body += fbx_node(start + len(body), *child, last=position == len(children) - 1)
        body += bytes(13)
    elif not properties and not last:
        body += bytes(13)
    return struct.pack("<IIIB", start + len(body), len(properties), listed, len(name)) + name + bytes(body)


def fbx_cube():
    """A cube of six quads with normals and texture coordinates per polygon vertex and one material."""

    def property70(name, kind, label, flags, *values):
        return ("P", [fbx_text(name), fbx_text(kind), fbx_text(label), fbx_text(flags), *values])

    def layer_element(kind, name, mapping, reference, *data):
        children = [
            ("Version", [fbx_int(101)]),
            ("Name", [fbx_text(name)]),
            ("MappingInformationType", [fbx_text(mapping)]),
            ("ReferenceInformationType", [fbx_text(reference)]),
            *data,
        ]
        return (kind, [fbx_int(0)], children)

    geometry, model, material = 1000, 2000, 3000
    polygons = [index for corners, _ in CUBE_FACES for index in (*corners[:3], ~corners[3])]
    axes = [("UpAxis", 1), ("UpAxisSign", 1), ("FrontAxis", 2), ("FrontAxisSign", 1), ("CoordAxis", 0), ("CoordAxisSign", 1)]
    settings = [property70(name, "int", "Integer", "", fbx_int(value)) for name, value in axes]
    settings.append(property70("UnitScaleFactor", "double", "Number", "", fbx_double(1)))
    nodes = [
        (
            "FBXHeaderExtension",
            [],
            [("FBXHeaderVersion", [fbx_int(1003)]), ("FBXVersion", [fbx_int(7400)]), ("Creator", [fbx_text(GENERATOR)])],
        ),
        ("GlobalSettings", [], [("Version", [fbx_int(1000)]), ("Properties70", [], settings)]),
        (
            "Documents",
            [],
            [
                ("Count", [fbx_int(1)]),
                ("Document", [fbx_long(4000), fbx_text("Scene"), fbx_text("Scene")], [("RootNode", [fbx_long(0)])]),
            ],
        ),
        ("References", [], []),
        (
            "Definitions",
            [],
            [("Version", [fbx_int(100)]), ("Count", [fbx_int(4)])]
            + [
                ("ObjectType", [fbx_text(kind)], [("Count", [fbx_int(1)])])
                for kind in ("GlobalSettings", "Geometry", "Model", "Material")
            ],
        ),
        (
            "Objects",
            [],
            [
                (
                    "Geometry",
                    [fbx_long(geometry), fbx_text("Cube\x00\x01Geometry"), fbx_text("Mesh")],
                    [
                        ("Vertices", [fbx_array("d", [axis for vertex in CUBE_VERTICES for axis in vertex])]),
                        ("PolygonVertexIndex", [fbx_array("i", polygons)]),
                        ("GeometryVersion", [fbx_int(124)]),
                        layer_element(
                            "LayerElementNormal",
                            "",
                            "ByPolygonVertex",
                            "Direct",
                            ("Normals", [fbx_array("d", [axis for _, normal in CUBE_FACES for axis in normal * 4])]),
                        ),
                        layer_element(
                            "LayerElementUV",
                            "UVMap",
                            "ByPolygonVertex",
                            "IndexToDirect",
                            ("UV", [fbx_array("d", [axis for uv in CORNER_UVS for axis in uv])]),
                            ("UVIndex", [fbx_array("i", [0, 1, 2, 3] * len(CUBE_FACES))]),
                        ),
                        layer_element(
                            "LayerElementMaterial", "", "AllSame", "IndexToDirect", ("Materials", [fbx_array("i", [0])])
                        ),
                        (
                            "Layer",
                            [fbx_int(0)],
                            [("Version", [fbx_int(100)])]
                            + [
                                ("LayerElement", [], [("Type", [fbx_text(kind)]), ("TypedIndex", [fbx_int(0)])])
                                for kind in ("LayerElementNormal", "LayerElementUV", "LayerElementMaterial")
                            ],
                        ),
                    ],
                ),
                (
                    "Model",
                    [fbx_long(model), fbx_text("Cube\x00\x01Model"), fbx_text("Mesh")],
                    [
                        ("Version", [fbx_int(232)]),
                        (
                            "Properties70",
                            [],
                            [
                                property70(
                                    "Lcl Translation", "Lcl Translation", "", "A", fbx_double(0), fbx_double(1), fbx_double(0)
                                ),
                                property70("Lcl Scaling", "Lcl Scaling", "", "A", fbx_double(1), fbx_double(1), fbx_double(1)),
                            ],
                        ),
                        ("Shading", [b"C\x01"]),
                        ("Culling", [fbx_text("CullingOff")]),
                    ],
                ),
                (
                    "Material",
                    [fbx_long(material), fbx_text("Red\x00\x01Material"), fbx_text("")],
                    [
                        ("Version", [fbx_int(102)]),
                        ("ShadingModel", [fbx_text("phong")]),
                        ("MultiLayer", [fbx_int(0)]),
                        ("Properties70", [], [property70("DiffuseColor", "Color", "", "A", *map(fbx_double, RED))]),
                    ],
                ),
            ],
        ),
        (
            "Connections",
            [],
            [
                ("C", [fbx_text("OO"), fbx_long(model), fbx_long(0)]),
                ("C", [fbx_text("OO"), fbx_long(geometry), fbx_long(model)]),
                ("C", [fbx_text("OO"), fbx_long(material), fbx_long(model)]),
            ],
        ),
        ("Takes", [], [("Current", [fbx_text("")])]),
    ]

    out = bytearray(b"Kaydara FBX Binary  \x00\x1a\x00" + struct.pack("<I", 7400))
    for node in nodes:
        out += fbx_node(len(out), *node)
    out += bytes(13)
    out += bytes.fromhex("fabcab09d0c8d466b176fb831cf7267e") + bytes(4)
    out += bytes(-len(out) % 16 or 16)
    out += struct.pack("<I", 7400) + bytes(120) + bytes.fromhex("f85a8c6adef5d97eece90ce3758f290b")
    return bytes(out)


# ---------------------------------------------------------------- audio


def wav_tone():
    """A quarter of a second of a 440 Hz triangle wave: 16-bit mono PCM at 8 kHz, in whole numbers only."""
    rate, samples = 8000, []
    for n in range(rate // 4):
        phase = n * 440 % rate
        samples.append(6 * (phase if phase < 2000 else 4000 - phase if phase < 6000 else phase - 8000))
    data = struct.pack(f"<{len(samples)}h", *samples)
    header = struct.pack("<4sI4s4sIHHIIHH4sI", b"RIFF", 36 + len(data), b"WAVE", b"fmt ", 16, 1, 1, rate, rate * 2, 2, 16, b"data", len(data))
    return header + data


def jbig2_checks():
    """A page of 4x4 checks as one generic region, the first check black."""
    page = [[(x // 4 + y // 4 + 1) % 2 for x in range(SIZE)] for y in range(SIZE)]
    segments = [
        jbig2_writer.page_information(0, SIZE, SIZE),
        jbig2_writer.generic_region(1, page, template=0),
        jbig2_writer.end_of_page(2),
        jbig2_writer.end_of_file(3),
    ]
    return jbig2_reference.file_bytes(segments, pages=1)


def scripted():
    """Each fixture whose every byte this script writes, by its path under the fixture folder."""
    rows = picture()
    return {
        "png/picture.png": png(rows),
        "bmp/picture.bmp": bmp(rows),
        "gif/quadrants.gif": gif([quadrants(turn) for turn in range(4)], delay=25),
        "dds/bgra8.dds": dds_bgra(rows),
        "dds/bc1-mips.dds": dds_bc1_mips(),
        "jbig2/checks.jb2": jbig2_checks(),
        "svg/landscape.svg": SVG.encode("utf-8"),
        "gltf/triangle.gltf": gltf_triangle(),
        "glb/quad.glb": glb_quad(png(rows)),
        "wavefront/cube.obj": obj_cube(),
        "wavefront/cube.mtl": mtl_cube(),
        "fbx/cube.fbx": fbx_cube(),
        "wav/tone.wav": wav_tone(),
    }


def encoded():
    """The fixtures an encoder makes: the picture as JPEG, and half a second of a 440 Hz sine as Vorbis and MP3."""
    import numpy
    import soundfile
    from PIL import Image

    image = Image.new("RGB", (SIZE, SIZE))
    image.putdata([(r, g, b) for row in picture() for r, g, b, _ in row])
    jpg = io.BytesIO()
    image.save(jpg, "JPEG", quality=90)

    rate = 22050
    tone = (0.4 * numpy.sin(2 * numpy.pi * 440 * numpy.arange(rate // 2) / rate)).astype("float32")
    ogg, mp3 = io.BytesIO(), io.BytesIO()
    soundfile.write(ogg, tone, rate, format="OGG", subtype="VORBIS")
    soundfile.write(mp3, tone, rate, format="MP3", subtype="MPEG_LAYER_III")
    return {"jpg/picture.jpg": jpg.getvalue(), "ogg/tone.ogg": ogg.getvalue(), "mp3/tone.mp3": mp3.getvalue()}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--encoded", action="store_true")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--out", default=FIXTURES)
    args = parser.parse_args()

    if args.check:
        differences = 0
        for name, content in scripted().items():
            path = os.path.join(args.out, name)
            if not os.path.exists(path):
                print(f"missing: {name}")
                differences += 1
                continue
            with open(path, "rb") as handle:
                if handle.read() != content:
                    print(f"differs: {name}")
                    differences += 1
        return 1 if differences else 0

    files = scripted()
    if args.encoded:
        files.update(encoded())
    for name, content in files.items():
        path = os.path.join(args.out, name)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as handle:
            handle.write(content)
    return 0


if __name__ == "__main__":
    sys.exit(main())
