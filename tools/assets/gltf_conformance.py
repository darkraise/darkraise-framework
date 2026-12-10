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
"""

import argparse
import hashlib
import json
import os
import struct
import sys
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SET = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "gltf")
REPOSITORY = "https://github.com/KhronosGroup/glTF-Sample-Assets"
COMMIT = "e124e8d8d7330a5372bc2b4d00d39a4a9d7997ea"
RAW = f"https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/{COMMIT}/Models"

# Extensions the reader supports; any other in extensionsRequired refuses the file, and in extensionsUsed is noted.
SUPPORTED = {"KHR_mesh_quantization"}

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
    ("MeshPrimitiveModes", "glTF"),
    ("MultiUVTest", "glTF-Binary"),
    ("OrientationTest", "glTF-Binary"),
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
        document, _ = parse(os.path.join(SET, "models", model, variant, name))
        case = {"id": f"{model}/{variant}", "file": f"models/{model}/{variant}/{name}"}
        refusing = [e for e in document.get("extensionsRequired", []) if e not in SUPPORTED]
        if refusing:
            case["outcome"] = "refuse"
            case["extension"] = refusing[0]
            cases.append(case)
            continue
        case["outcome"] = "load"
        case.update(counts(document))
        cases.append(case)
    return {"schemaVersion": 1, "cases": cases}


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
            if primitive.get("targets"):
                notes.add("SkippedMorphTargets")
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
    # Skins and clips load; a channel is not played when it moves morph target weights or a node given as a matrix.
    nodes = document.get("nodes", [])
    for animation in document.get("animations", []):
        for channel in animation.get("channels", []):
            target = channel.get("target", {})
            if "node" not in target:
                continue
            if target.get("path") not in ("translation", "rotation", "scale") or "matrix" in nodes[target["node"]]:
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
