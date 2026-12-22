#!/usr/bin/env python3
"""The glTF conformance set under tests/assets/verification/conformance/gltf: Khronos sample models and their expected
counts, which GltfConformanceTests checks the reader against.

  tools/assets/gltf_conformance.py --fetch   download the pinned models, write source.json (origin, licence and
                                             SHA-256 per file), then expected.json
  tools/assets/gltf_conformance.py           write expected.json from the files on disk
  tools/assets/gltf_conformance.py --check   exit 1 when a file differs from its SHA-256 in source.json or
                                             expected.json differs from what this script computes

The expected values come from the glTF JSON and its buffers as the glTF 2.0 specification reads them, never from the
reader under test: nodes, meshes, triangle primitives, vertices, triangles, materials, textures, images, texture
coordinate sets, coloured primitives, the bounds of the positions (from the accessors' min and max), the load note
kinds and, for a refused file, the required extension that refuses it.

For a model with clips it also writes reference poses: at several times of each clip, every node's world transform
and the bounds of the skinned primitives deformed by linear-blend skinning, sampled here from the clip's keys as
glTF 2.0 §3.11 and Appendix C define step, linear (spherical for rotations) and cubic-spline interpolation.
GltfConformanceTests compares ModelPose with them within POSE_TOLERANCE.
"""

import argparse
import base64
import hashlib
import json
import math
import os
import struct
import sys
import urllib.parse
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SET = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "gltf")
REPOSITORY = "https://github.com/KhronosGroup/glTF-Sample-Assets"
COMMIT = "e124e8d8d7330a5372bc2b4d00d39a4a9d7997ea"
RAW = f"https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/{COMMIT}/Models"

# Extensions the reader supports; any other in extensionsRequired refuses the file, and in extensionsUsed is noted.
SUPPORTED = {"KHR_mesh_quantization", "KHR_materials_emissive_strength"}

# (model, variant): every variant of the committed set.
CASES = [
    ("AnimatedTriangle", "glTF-Embedded"),
    ("Box", "glTF"),
    ("Box", "glTF-Binary"),
    ("Box", "glTF-Draco"),
    ("Box", "glTF-Embedded"),
    ("BoxInterleaved", "glTF-Binary"),
    ("BoxTextured", "glTF"),
    ("BoxVertexColors", "glTF-Binary"),
    ("Cameras", "glTF"),
    ("InterpolationTest", "glTF-Binary"),
    ("MeshPrimitiveModes", "glTF"),
    ("MultiUVTest", "glTF-Binary"),
    ("OrientationTest", "glTF-Binary"),
    ("RiggedFigure", "glTF-Binary"),
    ("SimpleMeshes", "glTF"),
    ("SimpleMorph", "glTF-Embedded"),
    ("SimpleSkin", "glTF"),
    ("SimpleSparseAccessor", "glTF"),
    ("TextureCoordinateTest", "glTF-Embedded"),
    ("TextureSettingsTest", "glTF-Binary"),
    ("Triangle", "glTF"),
    ("TriangleWithoutIndices", "glTF-Embedded"),
    ("VertexColorTest", "glTF-Binary"),
]

# The largest difference allowed between a reference pose and ModelPose, relative to max(1, |value|): single-precision
# sampling and composition against this script's double precision, over joint chains a few levels deep.
POSE_TOLERANCE = 1e-4

# Where each clip is sampled, as fractions of its key span; outside [0, 1] holds the first or the last key.
POSE_FRACTIONS = [-0.25, 0, 0.13, 0.37, 0.5, 0.81, 1, 1.25]

COMPONENTS = {5120: ("b", 1), 5121: ("B", 1), 5122: ("h", 2), 5123: ("H", 2), 5125: ("I", 4), 5126: ("f", 4)}


def download(url):
    with urllib.request.urlopen(url, timeout=60) as response:
        return response.read()


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def entry_name(model, variant):
    return f"{model}.glb" if variant == "glTF-Binary" else f"{model}.gltf"


def parse(path):
    """The JSON document and the GLB binary chunk (None for a .gltf)."""
    with open(path, "rb") as handle:
        data = handle.read()
    if not data.startswith(b"glTF"):
        return json.loads(data.decode("utf-8")), None
    length = struct.unpack_from("<I", data, 12)[0]
    document = json.loads(data[20 : 20 + length].decode("utf-8"))
    binary = None
    at = 20 + length
    if at + 8 <= len(data):
        size, kind = struct.unpack_from("<II", data, at)
        if kind == 0x004E4942:
            binary = data[at + 8 : at + 8 + size]
    return document, binary


def external_uris(document):
    uris = [b.get("uri") for b in document.get("buffers", [])] + [i.get("uri") for i in document.get("images", [])]
    return [u for u in uris if u and not u.startswith("data:")]


def fetch():
    source = {
        "schemaVersion": 1,
        "repository": REPOSITORY,
        "commit": COMMIT,
        "note": "Each model's files are copied unchanged from Models/<model>/<variant>/ at the commit, with the model's "
        "LICENSE.md; tools/assets/gltf_conformance.py --fetch writes them and this file.",
        "models": {},
    }
    for model in sorted({m for m, _ in CASES}):
        metadata = json.loads(download(f"{RAW}/{model}/metadata.json"))
        files = {}
        licence = download(f"{RAW}/{model}/LICENSE.md")
        write(os.path.join(SET, "models", model, "LICENSE.md"), licence)
        files["LICENSE.md"] = sha256(licence)
        for variant in [v for m, v in CASES if m == model]:
            name = entry_name(model, variant)
            entry = download(f"{RAW}/{model}/{variant}/{name}")
            write(os.path.join(SET, "models", model, variant, name), entry)
            files[f"{variant}/{name}"] = sha256(entry)
            if not entry.startswith(b"glTF"):
                for uri in external_uris(json.loads(entry.decode("utf-8"))):
                    content = download(f"{RAW}/{model}/{variant}/{uri}")
                    write(os.path.join(SET, "models", model, variant, uri), content)
                    files[f"{variant}/{uri}"] = sha256(content)
        source["models"][model] = {
            "legal": [
                {"licence": entry.get("license"), "artist": entry.get("artist"), "owner": entry.get("owner")}
                for entry in metadata.get("legal", [])
            ],
            "files": dict(sorted(files.items())),
        }
    write_json(os.path.join(SET, "source.json"), source)


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as handle:
        handle.write(data)


def write_json(path, value):
    write(path, (json.dumps(value, indent=2) + "\n").encode("utf-8"))


def expected():
    cases = []
    for model, variant in CASES:
        name = entry_name(model, variant)
        path = os.path.join(SET, "models", model, variant, name)
        document, binary = parse(path)
        case = {"id": f"{model}/{variant}", "file": f"models/{model}/{variant}/{name}"}
        refusing = [e for e in document.get("extensionsRequired", []) if e not in SUPPORTED]
        if refusing:
            case["outcome"] = "refuse"
            case["extension"] = refusing[0]
            cases.append(case)
            continue
        case["outcome"] = "load"
        case.update(counts(document))
        sampled = poses(document, Buffers(document, binary, os.path.dirname(path))) if document.get("animations") else []
        if sampled:
            case["poses"] = sampled
        cases.append(case)
    return {"schemaVersion": 1, "poseTolerance": POSE_TOLERANCE, "cases": cases}


class Buffers:
    """Reads accessors as the specification lays them out (§3.6): views, strides, normalised integers."""

    def __init__(self, document, binary, folder):
        self.document = document
        self.data = []
        for buffer in document.get("buffers", []):
            uri = buffer.get("uri")
            if uri is None:
                self.data.append(binary)
            elif uri.startswith("data:"):
                self.data.append(base64.b64decode(uri.split(",", 1)[1]))
            else:
                with open(os.path.join(folder, urllib.parse.unquote(uri)), "rb") as handle:
                    self.data.append(handle.read())

    def read(self, index):
        accessor = self.document["accessors"][index]
        width = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[accessor["type"]]
        code, size = COMPONENTS[accessor["componentType"]]
        count = accessor["count"]
        values = [0.0] * (count * width)
        if "bufferView" in accessor:
            view = self.document["bufferViews"][accessor["bufferView"]]
            data = self.data[view["buffer"]]
            start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
            stride = view.get("byteStride") or width * size
            for i in range(count):
                element = struct.unpack_from(f"<{width}{code}", data, start + i * stride)
                values[i * width : (i + 1) * width] = element
        if accessor.get("normalized"):
            # §3.11: signed values clamp at -1, unsigned divide by their largest value.
            scale = {"b": 127, "B": 255, "h": 32767, "H": 65535}[code]
            values = [max(v / scale, -1.0) for v in values]
        return [values[i * width : (i + 1) * width] for i in range(count)]


def multiply(a, b):
    return [[sum(a[r][k] * b[k][c] for k in range(4)) for c in range(4)] for r in range(4)]


def from_column_major(values):
    return [[values[c * 4 + r] for c in range(4)] for r in range(4)]


def column_major(m):
    return [m[r][c] for c in range(4) for r in range(4)]


def trs(translation, rotation, scale):
    x, y, z, w = rotation
    rot = [
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ]
    m = [[rot[r][c] * scale[c] for c in range(3)] + [translation[r]] for r in range(3)]
    return m + [[0.0, 0.0, 0.0, 1.0]]


def normalise(q):
    length = math.sqrt(sum(c * c for c in q))
    return [c / length for c in q]


def slerp(a, b, t):
    dot = sum(x * y for x, y in zip(a, b))
    if dot < 0:
        b = [-c for c in b]
        dot = -dot
    if dot > 0.9995:
        return normalise([x + (y - x) * t for x, y in zip(a, b)])
    angle = math.acos(min(dot, 1.0))
    wa = math.sin((1 - t) * angle) / math.sin(angle)
    wb = math.sin(t * angle) / math.sin(angle)
    return normalise([wa * x + wb * y for x, y in zip(a, b)])


def sample(times, values, interpolation, rotation, time):
    """One channel's value at a time (glTF 2.0 Appendix C)."""
    cubic = interpolation == "CUBICSPLINE"
    keys = [values[k * 3 + 1] for k in range(len(times))] if cubic else values
    if time <= times[0] or len(times) == 1:
        value = keys[0]
    elif time >= times[-1]:
        value = keys[-1]
    else:
        k = max(i for i in range(len(times)) if times[i] <= time)
        gap = times[k + 1] - times[k]
        t = (time - times[k]) / gap
        if interpolation == "STEP":
            value = keys[k]
        elif interpolation == "LINEAR":
            value = slerp(keys[k], keys[k + 1], t) if rotation else [a + (b - a) * t for a, b in zip(keys[k], keys[k + 1])]
        else:
            out_tangent, in_tangent = values[k * 3 + 2], values[(k + 1) * 3]
            t2, t3 = t * t, t * t * t
            value = [
                (2 * t3 - 3 * t2 + 1) * v0 + gap * (t3 - 2 * t2 + t) * b + (-2 * t3 + 3 * t2) * v1 + gap * (t3 - t2) * a
                for v0, b, v1, a in zip(keys[k], out_tangent, keys[k + 1], in_tangent)
            ]
    return normalise(value) if rotation else value


def poses(document, buffers):
    nodes = document.get("nodes", [])
    parents = {child: index for index, node in enumerate(nodes) for child in node.get("children", [])}
    result = []
    for clip_index, animation in enumerate(document["animations"]):
        channels = []
        for channel in animation["channels"]:
            target = channel["target"]
            path = target.get("path")
            if "node" not in target or path not in ("translation", "rotation", "scale"):
                continue
            if "matrix" in nodes[target["node"]]:
                continue
            sampler = animation["samplers"][channel["sampler"]]
            times = [t[0] for t in buffers.read(sampler["input"])]
            values = buffers.read(sampler["output"])
            channels.append((target["node"], path, times, values, sampler.get("interpolation", "LINEAR")))
        if not channels:
            continue
        start = min(c[2][0] for c in channels)
        end = max(c[2][-1] for c in channels)
        for fraction in POSE_FRACTIONS:
            time = round(start + (end - start) * fraction, 6)
            rest = {}
            for index, node in enumerate(nodes):
                rest[index] = {
                    "translation": node.get("translation", [0.0, 0.0, 0.0]),
                    "rotation": node.get("rotation", [0.0, 0.0, 0.0, 1.0]),
                    "scale": node.get("scale", [1.0, 1.0, 1.0]),
                }
            for node, path, times, values, interpolation in channels:
                rest[node][path] = sample(times, values, interpolation, path == "rotation", time)
            local = [
                from_column_major(node["matrix"])
                if "matrix" in node
                else trs(rest[i]["translation"], rest[i]["rotation"], rest[i]["scale"])
                for i, node in enumerate(nodes)
            ]
            world = [None] * len(nodes)

            def compose(i):
                if world[i] is None:
                    world[i] = multiply(compose(parents[i]), local[i]) if i in parents else local[i]
                return world[i]

            for i in range(len(nodes)):
                compose(i)
            pose = {"clip": clip_index, "time": time, "worlds": [[round(v, 7) for v in column_major(m)] for m in world]}
            deformed = skinned_bounds(document, buffers, world)
            if deformed:
                pose["skinnedBounds"] = [round(v, 7) for v in deformed]
            result.append(pose)
    return result


def skinned_bounds(document, buffers, world):
    """The bounds of every skinned triangle primitive deformed by its joints' matrices (§3.7.3), in model space."""
    low = [float("inf")] * 3
    high = [float("-inf")] * 3
    found = False
    for node in document.get("nodes", []):
        if "skin" not in node or "mesh" not in node:
            continue
        skin = document["skins"][node["skin"]]
        joints = skin["joints"]
        inverse = (
            [from_column_major(m) for m in buffers.read(skin["inverseBindMatrices"])]
            if "inverseBindMatrices" in skin
            else [trs([0, 0, 0], [0, 0, 0, 1], [1, 1, 1])] * len(joints)
        )
        matrices = [multiply(world[joint], inverse[j]) for j, joint in enumerate(joints)]
        for primitive in document["meshes"][node["mesh"]]["primitives"]:
            attributes = primitive["attributes"]
            if primitive.get("mode", 4) < 4 or "JOINTS_0" not in attributes:
                continue
            positions = buffers.read(attributes["POSITION"])
            sets = []
            n = 0
            while f"JOINTS_{n}" in attributes:
                sets.append((buffers.read(attributes[f"JOINTS_{n}"]), buffers.read(attributes[f"WEIGHTS_{n}"])))
                n += 1
            for v, position in enumerate(positions):
                out = [0.0, 0.0, 0.0]
                for joint_set, weight_set in sets:
                    for joint, weight in zip(joint_set[v], weight_set[v]):
                        if weight == 0:
                            continue
                        m = matrices[int(joint)]
                        for r in range(3):
                            out[r] += weight * (sum(m[r][c] * position[c] for c in range(3)) + m[r][3])
                for axis in range(3):
                    low[axis] = min(low[axis], out[axis])
                    high[axis] = max(high[axis], out[axis])
                found = True
    return low + high if found else None


def counts(document):
    notes = set()
    if any(e not in SUPPORTED for e in document.get("extensionsUsed", [])):
        notes.add("IgnoredExtension")
    accessors = document.get("accessors", [])
    primitives = vertices = triangles = coloured = 0
    texcoord_sets = 0
    low = [float("inf")] * 3
    high = [float("-inf")] * 3
    for mesh in document.get("meshes", []):
        for primitive in mesh["primitives"]:
            mode = primitive.get("mode", 4)
            if mode < 4:
                notes.add("SkippedPrimitive")
                continue
            attributes = primitive["attributes"]
            position = accessors[attributes["POSITION"]]
            count = position["count"]
            listed = accessors[primitive["indices"]]["count"] if "indices" in primitive else count
            # 4 triangles, 5 strip, 6 fan (glTF 2.0 §3.7.2.1).
            triangles += listed // 3 if mode == 4 else max(listed - 2, 0)
            primitives += 1
            vertices += count
            sets = 0
            while f"TEXCOORD_{sets}" in attributes:
                sets += 1
            texcoord_sets = max(texcoord_sets, sets)
            if "COLOR_0" in attributes:
                coloured += 1
            for axis in range(3):
                low[axis] = min(low[axis], position["min"][axis])
                high[axis] = max(high[axis], position["max"][axis])
    if document.get("cameras"):
        notes.add("SkippedCamera")
    # Skins, clips and morph targets load; a channel is not played when its path is unknown, when it moves the weights
    # of a node whose mesh has no morph target, or when it moves a node given as a matrix.
    nodes = document.get("nodes", [])
    meshes = document.get("meshes", [])
    for animation in document.get("animations", []):
        for channel in animation.get("channels", []):
            target = channel.get("target", {})
            if "node" not in target:
                continue
            node = nodes[target["node"]]
            path = target.get("path")
            if path == "weights":
                mesh = meshes[node["mesh"]] if "mesh" in node else None
                if mesh is None or not mesh["primitives"][0].get("targets"):
                    notes.add("SkippedAnimation")
            elif path not in ("translation", "rotation", "scale") or "matrix" in node:
                notes.add("SkippedAnimation")
    return {
        "nodes": len(document.get("nodes", [])),
        "meshes": len(document.get("meshes", [])),
        "primitives": primitives,
        "vertices": vertices,
        "triangles": triangles,
        "materials": len(document.get("materials", [])),
        "textures": len(document.get("textures", [])),
        "images": len(document.get("images", [])),
        "texCoordSets": texcoord_sets,
        "colouredPrimitives": coloured,
        "bounds": low + high if primitives else [],
        "notes": sorted(notes),
    }


def check():
    problems = []
    with open(os.path.join(SET, "source.json"), encoding="utf-8") as handle:
        source = json.load(handle)
    for model, entry in source["models"].items():
        for name, digest in entry["files"].items():
            path = os.path.join(SET, "models", model, name)
            if not os.path.exists(path):
                problems.append(f"missing: models/{model}/{name}")
                continue
            with open(path, "rb") as handle:
                if sha256(handle.read()) != digest:
                    problems.append(f"differs from source.json: models/{model}/{name}")
    with open(os.path.join(SET, "expected.json"), encoding="utf-8") as handle:
        if json.load(handle) != expected():
            problems.append("expected.json differs from what this script computes")
    for problem in problems:
        print(problem)
    return 1 if problems else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--fetch", action="store_true")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    if args.check:
        return check()
    if args.fetch:
        fetch()
    write_json(os.path.join(SET, "expected.json"), expected())
    return 0


if __name__ == "__main__":
    sys.exit(main())
