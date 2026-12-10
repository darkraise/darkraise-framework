#!/usr/bin/env python3
"""The FBX conformance set of tests/assets/verification/conformance/fbx.

--generate writes it:
  - blender/<case>/: scenes Blender builds (tools/assets/fbx_blender_scenes.py), each exported as FBX and as GLB; the
    reader's FBX is compared with the glTF reader's GLB of the same scene (FbxConformanceTests).
  - generated/<case>.fbx: transforms Blender never writes (pivots, offsets, pre- and post-rotation, the six rotation
    orders, geometric transforms, an inactive rotation, axes and units, 64-bit offsets with compressed arrays), written
    by this script; expected.json holds each named node's world matrix and each mesh's world positions, computed here
    from the FBX SDK's documented formula in column-vector form, independently of the reader.
  source.json records Blender's version, the scripts' SHA-256 and each file's SHA-256.
--check compares the files with source.json and expected.json with a fresh computation.

Blender is found at --blender, else $BLENDER, else the default Windows install path. Blender writes timestamps into
FBX files, so regenerated files differ in bytes from the committed ones while reading the same.
"""

import argparse
import hashlib
import json
import math
import os
import shutil
import struct
import subprocess
import sys
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SET = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "fbx")
SCENES = os.path.join(ROOT, "tools", "assets", "fbx_blender_scenes.py")
DEFAULT_BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"

# ---------------------------------------------------------------------------------------------------- binary writer


def _property(value, compress):
    if isinstance(value, bool):
        return b"C" + struct.pack("<B", value)
    if isinstance(value, int):
        return b"L" + struct.pack("<q", value) if abs(value) > 2**31 - 1 or isinstance(value, Long) else b"I" + struct.pack("<i", value)
    if isinstance(value, float):
        return b"D" + struct.pack("<d", value)
    if isinstance(value, str):
        data = value.encode("utf-8")
        return b"S" + struct.pack("<I", len(data)) + data
    if isinstance(value, bytes):
        return b"R" + struct.pack("<I", len(value)) + value
    if isinstance(value, Array):
        raw = struct.pack("<" + value.code * len(value.items), *value.items)
        stored = zlib.compress(raw) if compress else raw
        return value.type.encode() + struct.pack("<III", len(value.items), 1 if compress else 0, len(stored)) + stored
    raise TypeError(value)


class Long(int):
    """An integer written as an FBX 64-bit property."""


class Array:
    def __init__(self, type_, items):
        self.type = type_
        self.code = {"d": "d", "i": "i", "l": "q", "f": "f"}[type_]
        self.items = list(items)


def record(name, *properties, children=()):
    return (name, properties, list(children))


def _record_bytes(rec, offset, wide, compress):
    name, properties, children = rec
    props = b"".join(_property(p, compress) for p in properties)
    head = 25 if wide else 13
    body_start = offset + head + len(name)
    child_bytes = b""
    if children:
        position = body_start + len(props)
        for child in children:
            data = _record_bytes(child, position, wide, compress)
            child_bytes += data
            position += len(data)
        child_bytes += b"\0" * head
    end = body_start + len(props) + len(child_bytes)
    pack = "<QQQ" if wide else "<III"
    return struct.pack(pack, end, len(properties), len(props)) + struct.pack("<B", len(name)) + name.encode() + props + child_bytes


def write_fbx(roots, version=7400, compress=False):
    wide = version >= 7500
    data = b"Kaydara FBX Binary  \x00\x1a\x00" + struct.pack("<I", version)
    for rec in roots:
        data += _record_bytes(rec, len(data), wide, compress)
    return data + b"\0" * (25 if wide else 13) + b"\0" * 16


def p70(*props):
    return record("Properties70", children=[record("P", name, kind, "", "A", *values) for name, kind, values in props])


def vec(name, x, y, z):
    return (name, name if name.startswith("Lcl ") else "Vector3D", [float(x), float(y), float(z)])


def num(name, value):
    return (name, "double", [float(value)])


def integer(name, value):
    return (name, "int", [int(value)])


def scene(objects, links, settings=None, version=7400, compress=False):
    settings = settings or p70(num("UnitScaleFactor", 100))
    return write_fbx(
        [
            record("FBXHeaderExtension", children=[record("FBXHeaderVersion", 1003)]),
            record("GlobalSettings", children=[record("Version", 1000), settings]),
            record("Objects", children=objects),
            record("Connections", children=[record("C", "OO", Long(child), Long(parent)) for child, parent in links]),
        ],
        version,
        compress,
    )


def model(id_, name, kind, *props):
    return record("Model", Long(id_), name + "\x00\x01Model", kind, children=[record("Version", 232), p70(*props)])


def mesh(id_, name, vertices, polygons):
    return record(
        "Geometry",
        Long(id_),
        name + "\x00\x01Geometry",
        "Mesh",
        children=[record("Vertices", Array("d", vertices)), record("PolygonVertexIndex", Array("i", polygons))],
    )


# ---------------------------------------------------------------------------------- the SDK's formula, column vectors


def mat_mul(a, b):
    return [[sum(a[r][k] * b[k][c] for k in range(4)) for c in range(4)] for r in range(4)]


def identity():
    return [[1.0 if r == c else 0.0 for c in range(4)] for r in range(4)]


def translation(v):
    m = identity()
    m[0][3], m[1][3], m[2][3] = v
    return m


def scaling(v):
    m = identity()
    m[0][0], m[1][1], m[2][2] = v
    return m


def axis_rotation(axis, degrees):
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    m = identity()
    i, j = {"x": (1, 2), "y": (2, 0), "z": (0, 1)}[axis]
    m[i][i], m[i][j], m[j][i], m[j][j] = c, -s, s, c
    return m


ORDERS = {0: "xyz", 1: "xzy", 2: "yzx", 3: "yxz", 4: "zxy", 5: "zyx", 6: "xyz"}


def euler(angles, order=0):
    """The rotation applying the axes in the order's sequence, first letter first."""
    m = identity()
    for axis in ORDERS[order]:
        m = mat_mul(axis_rotation(axis, angles["xyz".index(axis)]), m)
    return m


def transpose(m):
    return [[m[c][r] for c in range(4)] for r in range(4)]


def local_matrix(props):
    get = lambda name, default: props.get(name, default)  # noqa: E731
    active = get("RotationActive", 0) == 1
    t = translation(get("Lcl Translation", (0, 0, 0)))
    r = euler(get("Lcl Rotation", (0, 0, 0)), get("RotationOrder", 0) if active else 0)
    s = scaling(get("Lcl Scaling", (1, 1, 1)))
    pre = euler(get("PreRotation", (0, 0, 0)) if active else (0, 0, 0))
    post = euler(get("PostRotation", (0, 0, 0)) if active else (0, 0, 0))
    rp = get("RotationPivot", (0, 0, 0))
    sp = get("ScalingPivot", (0, 0, 0))
    chain = [
        t,
        translation(get("RotationOffset", (0, 0, 0))),
        translation(rp),
        pre,
        r,
        transpose(post),
        translation([-x for x in rp]),
        translation(get("ScalingOffset", (0, 0, 0))),
        translation(sp),
        s,
        translation([-x for x in sp]),
    ]
    m = identity()
    for part in chain:
        m = mat_mul(m, part)
    return m


def geometric_matrix(props):
    m = mat_mul(translation(props.get("GeometricTranslation", (0, 0, 0))), euler(props.get("GeometricRotation", (0, 0, 0))))
    return mat_mul(m, scaling(props.get("GeometricScaling", (1, 1, 1))))


def conversion(settings):
    up, front, coord = settings.get("UpAxis", 1), settings.get("FrontAxis", 2), settings.get("CoordAxis", 0)
    unit = settings.get("UnitScaleFactor", 1.0) / 100
    m = [[0.0] * 4 for _ in range(4)]
    m[3][3] = 1.0
    m[0][coord] = settings.get("CoordAxisSign", 1) * unit
    m[1][up] = settings.get("UpAxisSign", 1) * unit
    m[2][front] = settings.get("FrontAxisSign", 1) * unit
    return m


def apply(m, point):
    return [sum(m[r][c] * (list(point) + [1.0])[c] for c in range(4)) for r in range(3)]


# ----------------------------------------------------------------------------------------------- generated cases

TRIANGLE = [0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0, 0.0]


def generated_cases():
    """Each case: (id, nodes, settings, version, compress). A node: (id, name, parent id, props, has a triangle)."""
    pivot = {
        "Lcl Translation": (1, 2, 3),
        "Lcl Rotation": (30, 45, 60),
        "Lcl Scaling": (2, 0.5, 1.5),
        "RotationActive": 1,
        "RotationOrder": 3,
        "PreRotation": (10, 0, -20),
        "PostRotation": (0, 15, 5),
        "RotationOffset": (0.5, -1, 2),
        "RotationPivot": (1, 1, 0),
        "ScalingOffset": (-0.25, 0, 0.5),
        "ScalingPivot": (0, 2, -1),
    }
    geometric = {
        "Lcl Translation": (0, 1, 0),
        "GeometricTranslation": (3, 0, 0),
        "GeometricRotation": (0, 0, 90),
        "GeometricScaling": (1, 2, 1),
    }
    yield ("pivots", [(1, "Pivoted", 0, pivot, True), (2, "Shaped", 1, geometric, True)], {}, 7400, False)
    yield (
        "orders",
        [
            (10 + order, f"Order{order}", 0, {"Lcl Rotation": (30, 45, 60), "RotationOrder": order, "RotationActive": 1}, True)
            for order in range(6)
        ],
        {},
        7400,
        False,
    )
    inactive = {"Lcl Rotation": (30, 45, 60), "RotationOrder": 4, "PreRotation": (90, 0, 0), "PostRotation": (0, 0, 45)}
    yield ("inactive", [(1, "Ignored", 0, inactive, True)], {}, 7400, False)
    zup = {"UpAxis": 2, "UpAxisSign": 1, "FrontAxis": 1, "FrontAxisSign": -1, "CoordAxis": 0, "CoordAxisSign": 1, "UnitScaleFactor": 1.0}
    yield ("z-up-centimetres", [(1, "Pole", 0, {"Lcl Translation": (0, 0, 100), "Lcl Rotation": (90, 0, 0)}, True)], zup, 7400, False)
    deep = [(1, "Base", 0, {"Lcl Translation": (0, 0, 1), "Lcl Rotation": (0, 90, 0)}, False)]
    deep += [(1 + i, f"Link{i}", i, {"Lcl Translation": (1, 0, 0), "Lcl Rotation": (0, 0, 15)}, i % 2 == 0) for i in range(1, 6)]
    yield ("wide-compressed", deep, {}, 7500, True)


def build_generated(case):
    case_id, nodes, settings, version, compress = case
    objects, links = [], []
    for node_id, name, parent, props, has_mesh in nodes:
        values = []
        for key, value in props.items():
            if isinstance(value, tuple):
                values.append(vec(key, *value))
            else:
                values.append(integer(key, value))
        objects.append(model(node_id, name, "Mesh" if has_mesh else "Null", *values))
        links.append((node_id, parent))
        if has_mesh:
            objects.append(mesh(node_id + 1000, name, TRIANGLE, [0, 1, -3]))
            links.append((node_id + 1000, node_id))
    settings_record = None
    if settings:
        settings_record = p70(*[num(k, v) if isinstance(v, float) else integer(k, v) for k, v in settings.items()])
    data = scene(objects, links, settings_record, version, compress)

    worlds, positions = {}, {}
    by_id = {node[0]: node for node in nodes}
    root = conversion({"UnitScaleFactor": 100.0, **settings})
    for node_id, name, parent, props, has_mesh in nodes:
        world = local_matrix(props)
        ancestor = parent
        while ancestor:
            world = mat_mul(local_matrix(by_id[ancestor][3]), world)
            ancestor = by_id[ancestor][2]
        world = mat_mul(root, world)
        worlds[name] = [round(v, 9) for row in transpose(world) for v in row]
        if has_mesh:
            shape = mat_mul(world, geometric_matrix(props))
            positions[name] = [[round(v, 9) for v in apply(shape, TRIANGLE[i : i + 3])] for i in range(0, 9, 3)]
    return data, {"id": case_id, "file": f"generated/{case_id}.fbx", "worlds": worlds, "positions": positions}


# ----------------------------------------------------------------------------------------------------------- driver


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def files():
    for folder, _, names in os.walk(SET):
        for name in sorted(names):
            path = os.path.join(folder, name)
            relative = os.path.relpath(path, SET).replace(os.sep, "/")
            if relative not in ("source.json", "expected.json"):
                yield relative, path


def blender_version(blender):
    output = subprocess.run([blender, "-b", "--factory-startup", "--version"], capture_output=True, text=True, timeout=120).stdout
    return output.splitlines()[0].strip()


def generate(blender):
    for folder in ("blender", "generated"):
        shutil.rmtree(os.path.join(SET, folder), ignore_errors=True)
    subprocess.run([blender, "-b", "--factory-startup", "--python", SCENES, "--", os.path.join(SET, "blender")], check=True, timeout=1800)
    # An embedded texture must not also be found beside the file.
    for case in ("textured-embedded", "normal-map"):
        shutil.rmtree(os.path.join(SET, "blender", case, "textures"), ignore_errors=True)

    os.makedirs(os.path.join(SET, "generated"), exist_ok=True)
    cases = []
    for case in generated_cases():
        data, expected = build_generated(case)
        with open(os.path.join(SET, expected["file"]), "wb") as f:
            f.write(data)
        cases.append(expected)
    write_json(os.path.join(SET, "expected.json"), {"schemaVersion": 1, "tolerance": 1e-4, "cases": cases})

    source = {
        "schemaVersion": 1,
        "origin": "made by tools/assets/fbx_conformance.py --generate; no third-party content",
        "licence": "generated for this repository",
        "blender": blender_version(blender),
        "scripts": {
            "tools/assets/fbx_conformance.py": sha256(os.path.abspath(__file__)),
            "tools/assets/fbx_blender_scenes.py": sha256(SCENES),
        },
        "files": {relative: sha256(path) for relative, path in sorted(files())},
    }
    write_json(os.path.join(SET, "source.json"), source)
    print(f"wrote {len(source['files'])} files")


def check():
    with open(os.path.join(SET, "source.json"), encoding="utf-8") as f:
        source = json.load(f)
    problems = []
    present = dict(files())
    for relative, digest in source["files"].items():
        if relative not in present:
            problems.append(f"{relative} is missing")
        elif sha256(present[relative]) != digest:
            problems.append(f"{relative} has sha256 {sha256(present[relative])}, source.json says {digest}")
    problems += [f"{relative} is not in source.json" for relative in present if relative not in source["files"]]
    with open(os.path.join(SET, "expected.json"), encoding="utf-8") as f:
        expected = json.load(f)
    fresh = [build_generated(case)[1] for case in generated_cases()]
    if expected["cases"] != fresh:
        problems.append("expected.json differs from a fresh computation")
    for problem in problems:
        print(f"::error::{problem}")
    return 1 if problems else 0


def write_json(path, value):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(value, f, indent=2)
        f.write("\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--generate", action="store_true")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--blender", default=os.environ.get("BLENDER", DEFAULT_BLENDER))
    arguments = parser.parse_args()
    if arguments.generate:
        generate(arguments.blender)
        return 0
    if arguments.check:
        return check()
    parser.print_help()
    return 2


if __name__ == "__main__":
    sys.exit(main())
