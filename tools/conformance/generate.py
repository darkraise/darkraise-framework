#!/usr/bin/env python3
"""Generates a format's conformance corpus from its pinned archive and a reference decoder, or compares two corpora.

generate.py <format> --tools
generate.py <format> <out-dir> [--carry-from <dir>] [--root <dir>] [--reference-tool <exe>]
generate.py <format> --verify <generated-dir> <committed-dir>
generate.py <format> --materialize <dir> [--root <dir>] [--reference-tool <exe>] [--generator-tool <exe>]
"""

import argparse
import fnmatch
import hashlib
import json
import os
import platform
import shlex
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.parse
import urllib.request
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_ROOT = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "assets", "verification", "conformance")
FORMATS = {
    "png": {
        "source": "png_reference.c",
        "pkg_config": "libpng",
        "apt": "libpng-dev",
        "tolerance": "conformance/png",
        "kind": "decode",
    },
    "jpeg": {"source": "jpeg_reference.c", "build": "libjpeg-turbo", "tolerance": "conformance/jpeg", "kind": "decode"},
    "jpeg-full": {"source": "jpeg_reference.c", "build": "libjpeg-turbo", "tolerance": "conformance/jpeg", "kind": "decode"},
}
CASE_TIMEOUT_SECONDS = 60
LIBJPEG_TURBO_BUILD_TIMEOUT_SECONDS = 900
BOUND_EXCEEDED_EXIT = 3
GENERATOR_TIMEOUT_SECONDS = 1800
DECODE_PAIR = {"jpeg": "jpeg-full", "jpeg-full": "jpeg"}
DECODE_CASE_CAP = 2000
COMMIT_DERIVED = {
    "huffman": ("trunc-50", "trunc-sos-header", "trunc-after-sos", "bad-restart", "garbage-before-marker", "flip-huffman"),
    "arithmetic": ("flip-arith",),
}
DERIVED_KINDS = (
    "trunc-25", "trunc-50", "trunc-75", "trunc-sos-header", "trunc-after-sos", "bad-restart", "garbage-before-marker",
    "flip-huffman", "flip-arith",
)
HUFFMAN_SEQUENTIAL, HUFFMAN_PROGRESSIVE, ARITHMETIC_SEQUENTIAL, ARITHMETIC_PROGRESSIVE = (0xC0, 0xC1), (0xC2,), (0xC9,), (0xCA,)
STRICT_CASE_FIELDS = ("id", "input", "sha256", "outcome", "reference", "referenceSha256", "decode")
REFERENCE_FIELDS = ("library", "version", "compiler", "os", "canonical")


class GenerateError(Exception):
    pass


class FetchError(GenerateError):
    pass


def main(argv):
    parser = argparse.ArgumentParser(prog="generate.py")
    parser.add_argument("format")
    parser.add_argument("out_dir", nargs="?")
    parser.add_argument("--tools", action="store_true")
    parser.add_argument("--verify", nargs=2, metavar=("GENERATED", "COMMITTED"))
    parser.add_argument("--materialize", metavar="DIR")
    parser.add_argument("--carry-from")
    parser.add_argument("--root", default=DEFAULT_ROOT)
    parser.add_argument("--reference-tool")
    parser.add_argument("--generator-tool")
    try:
        args = parser.parse_args(argv)
    except SystemExit as stop:
        return stop.code if isinstance(stop.code, int) else 2

    modes = sum([args.tools, args.verify is not None, args.materialize is not None, args.out_dir is not None])
    if modes != 1 or args.format not in FORMATS:
        parser.print_usage(sys.stderr)
        print(f"generate.py: give exactly one of --tools, --verify, --materialize or <out-dir> for one of {sorted(FORMATS)}",
              file=sys.stderr)
        return 2
    spec = FORMATS[args.format]
    if args.tools:
        if spec.get("build") == "libjpeg-turbo":
            print("cc=gcc cmake python3 curl git-lfs")
        else:
            print(f"cc=gcc pkg-config=pkg-config pkg:{spec['pkg_config']}={spec['apt']} python3 curl git-lfs")
        return 0
    try:
        if args.verify:
            return verify(*args.verify)
        if args.materialize:
            materialize(args.format, spec, args.materialize, args.root, args.reference_tool, args.generator_tool)
            return 0
        generate(args.format, spec, args.out_dir, args.carry_from, args.root, args.reference_tool, args.generator_tool)
        return 0
    except (GenerateError, OSError, ValueError, KeyError) as error:
        message = str(error)
        print(message if message.startswith("::error::") else f"::error::{message}", file=sys.stderr)
        return 1


def generate(name, spec, out_dir, carry_from, root, reference_tool, generator_tool=None):
    out_dir = os.path.abspath(out_dir)
    if os.path.lexists(out_dir):
        raise GenerateError(f"out-dir exists: {out_dir}")
    with open(os.path.join(root, name, "source.json"), encoding="utf-8") as f:
        source = json.load(f)
    carried = load_manifest(carry_from) if carry_from else None

    parent = os.path.dirname(out_dir)
    os.makedirs(parent, exist_ok=True)
    build = tempfile.mkdtemp(dir=parent, prefix=".generate-")
    try:
        tree = os.path.join(build, "tree")
        work = os.path.join(build, "work")
        for directory in (os.path.join(tree, "cases"), os.path.join(tree, "references"), work):
            os.makedirs(directory)

        inputs, scales = gather_inputs(source, carry_from, carried, work, generator_tool)
        tool = reference_tool or compile_tool(spec, source, work)
        version = run([tool, "--version"]).stdout.strip()
        compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
        pending = {c["id"]: c["pending"] for c in (carried or {}).get("cases", []) if c.get("pending")}
        excluded = {entry["id"] for entry in source.get("excluded", [])}
        hash_references = "sources" in source

        cases = []
        visits = None
        for case_id in sorted(inputs):
            if case_id in excluded:
                continue
            # A corrupted copy can decode to coefficients the managed IDCT is not exact for; it is left out, not fixed.
            derived = case_id.endswith(tuple(f"-{kind}" for kind in DERIVED_KINDS))
            case = reference_case(tool, case_id, inputs[case_id], tree, pending.get(case_id), hash_references,
                                  drop_over_bound=derived)
            if case is None:
                print(f"::notice::{case_id} exceeds bound B; the derived copy is not written")
                continue
            cases.append(case)
            if case["outcome"] != "decode":
                continue
            if spec.get("build") == "libjpeg-turbo":
                ratio = scan_visits(inputs[case_id])
                if ratio is not None and (visits is None or ratio > visits[0]):
                    visits = (ratio, case_id)
            cases.extend(scale_cases(tool, case_id, inputs[case_id], tree, scales.get(case_id), pending, hash_references))
        cases.sort(key=lambda c: c["id"])
        if visits is not None:
            print(f"::notice::max visits per block {visits[0]:g} ({visits[1]})")
        check_caps(name, source, tree, len(cases), root)

        manifest = {
            "schemaVersion": 1,
            "format": name,
            "toleranceId": spec.get("tolerance", f"conformance/{name}"),
            "reference": {
                "library": spec.get("pkg_config") or spec["build"],
                "version": version,
                "compiler": compiler,
                "os": os_name(),
                "canonical": "rgba16",
            },
            "cases": cases,
        }
        with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(manifest, indent=2) + "\n")
        os.replace(tree, out_dir)
    finally:
        shutil.rmtree(build, ignore_errors=True)


def corpus_cache():
    return os.environ.get("DARKRAISE_CORPUS_CACHE") or os.path.join(
        os.path.expanduser("~"), ".cache", "darkraise-framework-corpus")


def materialize(name, spec, target, root, reference_tool, generator_tool=None):
    """Copies a generated corpus's cases and references into target from the cache entry keyed by its committed
    manifest's sha256, generating the entry with the format's recipe first when it is absent. Every file is checked
    against the committed manifest before anything is copied."""
    manifest_path = os.path.join(root, name, "manifest.json")
    entry = os.path.join(corpus_cache(), name, file_sha256(manifest_path))
    if not os.path.isdir(entry):
        os.makedirs(os.path.dirname(entry), exist_ok=True)
        staging = tempfile.mkdtemp(dir=os.path.dirname(entry), prefix=".materialize-")
        try:
            tree = os.path.join(staging, "tree")
            generate(name, spec, tree, None, root, reference_tool, generator_tool)
            os.replace(tree, entry)
        finally:
            shutil.rmtree(staging, ignore_errors=True)

    with open(manifest_path, encoding="utf-8") as f:
        cases = json.load(f).get("cases", [])
    files = {}
    for case in cases:
        for rel, digest in ((case.get("input"), case.get("sha256")), (case.get("reference"), case.get("referenceSha256"))):
            if rel and digest and rel not in files:
                files[rel] = digest
    for rel, digest in sorted(files.items()):
        path = os.path.join(entry, rel)
        if not os.path.isfile(path):
            raise GenerateError(f"::error::{rel} is missing from the corpus cache {entry}")
        actual = file_sha256(path)
        if actual != digest:
            raise GenerateError(f"::error::{rel} has sha256 {actual}, the manifest says {digest}")
    for rel in sorted(files):
        destination = os.path.join(target, rel)
        os.makedirs(os.path.dirname(destination), exist_ok=True)
        shutil.copyfile(os.path.join(entry, rel), destination)
    print(f"::notice::materialized {len(files)} files of {name} into {target}")


def gather_inputs(source, carry_from, carried, work, generator_tool=None):
    """Returns ({case id: path}, {case id: [scale]}) from the pinned archives and the generator, or from the committed
    cases when one cannot be fetched."""
    try:
        return archive_inputs(source, work, generator_tool)
    except FetchError as error:
        if not carried or not carried.get("cases"):
            raise
        print(f"::notice::archive unavailable ({error}); using the committed cases in {carry_from}")
        inputs, by_input, scales = {}, {}, {}
        for case in carried["cases"]:
            if "decode" in case:
                continue
            path = os.path.join(carry_from, case["input"])
            with open(path, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
            if digest != case["sha256"]:
                raise GenerateError(f"committed case {case['id']} has sha256 {digest}, its manifest says {case['sha256']}")
            inputs[case["id"]] = path
            by_input[case["input"]] = case["id"]
        for case in carried["cases"]:
            if "decode" in case and case["input"] in by_input:
                scales.setdefault(by_input[case["input"]], []).append(case["decode"]["scale"])
        return inputs, scales


def archive_inputs(source, work, generator_tool=None):
    extracted = os.path.join(work, "inputs")
    os.makedirs(extracted)
    inputs, scales = {}, {}
    if "sources" not in source:
        extract_members(fetch(source), source["member"], extracted, inputs)
        return inputs, scales
    generators = []
    for entry in source["sources"]:
        if entry["kind"] == "library":
            continue
        if entry["kind"] == "generator":
            generators.append(entry)
            continue
        if entry["kind"] != "archive":
            raise GenerateError(f"source {entry['name']} has kind {entry['kind']}, which generate.py does not read")
        added = extract_members(fetch(entry), entry.get("member", "*"), extracted, inputs)
        add_scales(entry, added, scales)
    if generators:
        generated = generator_inputs(source, generators, work, generator_tool)
        for entry in generators:
            add_scales(entry, [case_id for case_id in generated if case_id.startswith(entry["name"] + "-")], scales)
        generated.update(derive_copies(generated, source.get("set"), work))
        for case_id, path in generated.items():
            if case_id in inputs:
                raise GenerateError(f"the generator and an archive both hold {case_id}")
            inputs[case_id] = path
    return inputs, scales


def add_scales(entry, case_ids, scales):
    """Gives each case the entry's scales, limited to its scaleIds when it lists them."""
    if not entry.get("scales"):
        return
    allowed = entry.get("scaleIds")
    for case_id in case_ids:
        if allowed is None or case_id in allowed:
            scales[case_id] = list(entry["scales"])


def generator_inputs(source, entries, work, tool):
    """Runs the matrix generator over the entries' images (one per entry, named by it); returns {case id: path}."""
    images = os.path.join(work, "generator-sources")
    os.makedirs(images)
    for entry in entries:
        path = fetch(entry)
        if entry.get("member"):
            members = {}
            extracted = os.path.join(work, "generator-members", entry["name"])
            os.makedirs(extracted)
            extract_members(path, entry["member"], extracted, members)
            if len(members) != 1:
                raise GenerateError(f"generator source {entry['name']}: {entry['member']} matches {len(members)} members")
            path = next(iter(members.values()))
        write_pam(path, os.path.join(images, f"{entry['name']}.pam"))
    if tool is None:
        tool = os.path.join(work, "jpeg_generate")
        include, library = build_libjpeg_turbo(source, work)
        run(["cc", "-O2", "-o", tool, os.path.join(HERE, "jpeg_generate.c"), *include, library, "-lm"])
    out = os.path.join(work, "generated")
    os.makedirs(out)
    run([tool, "--set", source.get("set", ""), images, out], timeout=GENERATOR_TIMEOUT_SECONDS)
    return {os.path.splitext(name)[0]: os.path.join(out, name) for name in sorted(os.listdir(out)) if name.endswith(".jpg")}


def write_pam(path, out):
    """Copies a binary PNM or PAM file, or converts an 8- or 16-bit non-interlaced PNG to an 8-bit PAM."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:2] in (b"P5", b"P6", b"P7"):
        with open(out, "wb") as f:
            f.write(data)
        return
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise GenerateError(f"{path} is neither PNM, PAM nor PNG")
    at, idat, palette = 8, [], None
    while at + 8 <= len(data):
        length, kind = int.from_bytes(data[at : at + 4], "big"), data[at + 4 : at + 8]
        body = data[at + 8 : at + 8 + length]
        at += 12 + length
        if kind == b"IHDR":
            width, height = int.from_bytes(body[0:4], "big"), int.from_bytes(body[4:8], "big")
            depth, color, interlace = body[8], body[9], body[12]
        elif kind == b"PLTE":
            palette = body
        elif kind == b"IDAT":
            idat.append(body)
        elif kind == b"IEND":
            break
    channels = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}.get(color)
    if channels is None or interlace != 0 or depth not in (8, 16) or (color == 3 and (depth != 8 or palette is None)):
        raise GenerateError(f"{path}: PNG colour type {color} at depth {depth}, interlace {interlace} is not read")
    step = channels * depth // 8
    stride = width * step
    raw = zlib.decompress(b"".join(idat))
    rows, previous, at = [], bytearray(stride), 0
    for _ in range(height):
        kind, line = raw[at], bytearray(raw[at + 1 : at + 1 + stride])
        at += 1 + stride
        for i in range(stride):
            left = line[i - step] if i >= step else 0
            up, corner = previous[i], previous[i - step] if i >= step else 0
            if kind == 1:
                line[i] = (line[i] + left) & 255
            elif kind == 2:
                line[i] = (line[i] + up) & 255
            elif kind == 3:
                line[i] = (line[i] + (left + up) // 2) & 255
            elif kind == 4:
                p = left + up - corner
                pa, pb, pc = abs(p - left), abs(p - up), abs(p - corner)
                line[i] = (line[i] + (left if pa <= pb and pa <= pc else up if pb <= pc else corner)) & 255
            elif kind != 0:
                raise GenerateError(f"{path}: PNG filter {kind}")
        rows.append(bytes(line))
        previous = line
    out_channels = 3 if color in (2, 3, 6) else 1
    pixels = bytearray()
    for line in rows:
        samples = line[:: depth // 8]
        for x in range(width):
            if color == 3:
                pixels += palette[3 * samples[x] : 3 * samples[x] + 3]
            else:
                pixels += samples[x * channels : x * channels + out_channels]
    with open(out, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {out_channels}\nMAXVAL 255\nENDHDR\n".encode() + pixels)


def jpeg_layout(data):
    """The first SOF marker, the first SOS segment's offset and end, the entropy-coded byte offsets (restart markers
    and stuffed zeros left out), the restart markers' offsets and the EOI's offset (None when absent)."""
    layout = {"sof": None, "sos": None, "sos_end": None, "entropy": [], "restarts": [], "eoi": None}
    at = 2
    while at + 1 < len(data):
        if data[at] != 0xFF or data[at + 1] == 0xFF:
            at += 1
            continue
        marker = data[at + 1]
        if marker == 0xD9:
            layout["eoi"] = at
            break
        if at + 4 > len(data):
            break
        end = at + 2 + int.from_bytes(data[at + 2 : at + 4], "big")
        if 0xC0 <= marker <= 0xCF and marker not in (0xC4, 0xC8, 0xCC) and layout["sof"] is None:
            layout["sof"] = marker
        if marker != 0xDA:
            at = end
            continue
        if layout["sos"] is None:
            layout["sos"], layout["sos_end"] = at, end
        at = end
        while at < len(data):
            if data[at] == 0xFF and at + 1 < len(data):
                follower = data[at + 1]
                if 0xD0 <= follower <= 0xD7:
                    layout["restarts"].append(at)
                    at += 2
                    continue
                if follower != 0:
                    break
                layout["entropy"].append(at)
                at += 2
                continue
            layout["entropy"].append(at)
            at += 1
    return layout


def derive_copies(generated, set_name, work):
    """The truncated and corrupted copies spec §6 asks for: {case id: path}."""
    layouts = {}
    for case_id, path in generated.items():
        with open(path, "rb") as f:
            layouts[case_id] = jpeg_layout(f.read())
    plan = []
    if set_name == "commit":
        base = pick_file(layouts, layouts, HUFFMAN_SEQUENTIAL, need_restart=True)
        arith = pick_file(layouts, layouts, ARITHMETIC_SEQUENTIAL + ARITHMETIC_PROGRESSIVE)
        for chosen, kinds, label in ((base, COMMIT_DERIVED["huffman"], "baseline Huffman file with restart markers"),
                                     (arith, COMMIT_DERIVED["arithmetic"], "arithmetic file")):
            if chosen is None:
                print(f"::notice::no {label} to derive copies from")
            else:
                plan.append((chosen, kinds))
    elif set_name == "full":
        for prefix in sorted({case_id.split("-")[0] for case_id in generated}):
            own = {c: l for c, l in layouts.items() if c.split("-")[0] == prefix and not c.endswith("-large")}
            for sofs in (HUFFMAN_SEQUENTIAL, HUFFMAN_PROGRESSIVE, ARITHMETIC_SEQUENTIAL, ARITHMETIC_PROGRESSIVE):
                chosen = pick_file(own, layouts, sofs)
                if chosen is None:
                    continue
                kinds = ["trunc-25", "trunc-50", "trunc-75", "trunc-sos-header", "trunc-after-sos"]
                if layouts[chosen]["restarts"]:
                    kinds.append("bad-restart")
                kinds += ["garbage-before-marker", "flip-arith" if sofs[0] >= 0xC9 else "flip-huffman"]
                plan.append((chosen, kinds))
    out = os.path.join(work, "derived")
    os.makedirs(out, exist_ok=True)
    derived = {}
    for case_id, kinds in plan:
        with open(generated[case_id], "rb") as f:
            data = f.read()
        for kind in kinds:
            copy = derive(data, layouts[case_id], kind)
            if copy is None:
                continue
            path = os.path.join(out, f"{case_id}-{kind}.jpg")
            with open(path, "wb") as f:
                f.write(copy)
            derived[f"{case_id}-{kind}"] = path
    return derived


def pick_file(candidates, layouts, sofs, need_restart=False):
    """The first case id, by name, whose frame is one of sofs, preferring one with restart markers."""
    matching = sorted(c for c in candidates if layouts[c]["sof"] in sofs and layouts[c]["sos"] is not None)
    with_restarts = [c for c in matching if layouts[c]["restarts"]]
    if with_restarts:
        return with_restarts[0]
    return None if need_restart or not matching else matching[0]


def derive(data, layout, kind):
    """One derived copy of a JPEG stream, or None when the kind does not apply to it."""
    if kind.startswith("trunc-") and kind[6:].isdigit():
        return data[: len(data) * int(kind[6:]) // 100]
    if kind == "trunc-sos-header":
        return data[: layout["sos"] + 3]
    if kind == "trunc-after-sos":
        return data[: layout["sos_end"]]
    if kind == "bad-restart":
        if not layout["restarts"]:
            return None
        at = layout["restarts"][0] + 1
        return data[:at] + bytes([0xD0 + (data[at] - 0xD0 + 3) % 8]) + data[at + 1 :]
    if kind == "garbage-before-marker":
        if layout["eoi"] is None:
            return None
        return data[: layout["eoi"]] + b"\x00\x11\x22" + data[layout["eoi"] :]
    if kind in ("flip-huffman", "flip-arith"):
        entropy = layout["entropy"]
        for at in entropy[len(entropy) // 2 :]:
            if data[at] != 0xFF and data[at - 1] != 0xFF and data[at] ^ 1 != 0xFF:
                return data[:at] + bytes([data[at] ^ 1]) + data[at + 1 :]
        return None
    raise GenerateError(f"unknown derived kind {kind}")


def check_caps(name, source, tree, case_count, root):
    """Fails over source.json's byteCap, and over the case cap the two JPEG decode directories share."""
    cap = source.get("byteCap")
    if cap is not None:
        size = sum(os.path.getsize(os.path.join(directory, entry))
                   for directory in (os.path.join(tree, "cases"), os.path.join(tree, "references"))
                   for entry in os.listdir(directory))
        if size > cap:
            raise GenerateError(f"::error::generated directory is {size} bytes; byteCap is {cap}")
    other = DECODE_PAIR.get(name)
    if other is not None:
        manifest = os.path.join(root, other, "manifest.json")
        total = case_count + (len(load_manifest(os.path.dirname(manifest))["cases"]) if os.path.isfile(manifest) else 0)
        if total > DECODE_CASE_CAP:
            raise GenerateError(f"::error::the decode directories would hold {total} cases; the cap is {DECODE_CASE_CAP}")


def extract_members(archive, pattern, extracted, inputs):
    """Adds the archive's files matching pattern to inputs and returns their case ids. A pattern holding a / matches
    the member's path, any other its file name."""
    added = []
    with tarfile.open(archive) as tar:
        for member in tar.getmembers():
            base = os.path.basename(member.name)
            if not member.isfile() or not fnmatch.fnmatchcase(member.name if "/" in pattern else base, pattern):
                continue
            case_id = os.path.splitext(base)[0]
            if case_id in inputs:
                raise GenerateError(f"archive holds two members named {base}")
            path = os.path.join(extracted, base)
            with tar.extractfile(member) as data, open(path, "wb") as f:
                shutil.copyfileobj(data, f)
            inputs[case_id] = path
            added.append(case_id)
    if not added:
        raise GenerateError(f"no archive member matches {pattern}")
    return added


def fetch(source):
    try:
        return fetch_url(source, source["url"])
    except FetchError:
        if not source.get("mirror"):
            raise
        print(f"::notice::{source['url']} unavailable; fetching the mirror {source['mirror']}")
        return fetch_url(source, source["mirror"])


def fetch_url(source, url):
    want = source["sha256"]
    path = urllib.parse.urlparse(url).path
    extension = "tar.gz" if path.endswith(".tar.gz") else os.path.splitext(path)[1].lstrip(".") or "archive"
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    os.makedirs(cache, exist_ok=True)
    cached = os.path.join(cache, f"{want}.{extension}")
    if os.path.isfile(cached):
        if file_sha256(cached) == want:
            return cached
        os.remove(cached)

    partial = cached + ".partial"
    try:
        if url.startswith("file://"):
            with urllib.request.urlopen(url) as response, open(partial, "wb") as f:
                shutil.copyfileobj(response, f)
        else:
            result = subprocess.run(
                ["curl", "--fail", "--silent", "--show-error", "--location", "--max-time", "120", "-o", partial, url],
                capture_output=True,
                text=True,
            )
            if result.returncode != 0:
                raise FetchError(f"curl exit {result.returncode}: {result.stderr.strip()}")
    except (OSError, FetchError) as error:
        if os.path.exists(partial):
            os.remove(partial)
        if isinstance(error, FetchError):
            raise
        raise FetchError(f"{url}: {error}") from error

    got = file_sha256(partial)
    if got != want:
        os.remove(partial)
        raise GenerateError(f"archive sha256 {got} does not match the pin {want}")
    size = os.path.getsize(partial)
    if "size" in source and size != source["size"]:
        os.remove(partial)
        raise GenerateError(f"archive size {size} does not match the pin {source['size']}")
    os.replace(partial, cached)
    return cached


def compile_tool(spec, source, work):
    tool = os.path.join(work, os.path.splitext(spec["source"])[0])
    if spec.get("build") == "libjpeg-turbo":
        include, library = build_libjpeg_turbo(source, work)
        run(["cc", "-O2", "-o", tool, os.path.join(HERE, spec["source"]), *include, library, "-lm"])
        return tool
    flags = run(["pkg-config", "--cflags", "--libs", spec["pkg_config"]]).stdout
    run(["cc", "-O2", "-o", tool, os.path.join(HERE, spec["source"]), *shlex.split(flags)])
    return tool


def build_libjpeg_turbo(source, work):
    """Builds the pinned library archive static, without SIMD; returns the include flags and libjpeg.a."""
    library = [entry for entry in source.get("sources", []) if entry["kind"] == "library"]
    if len(library) != 1:
        raise GenerateError("source.json must list exactly one library source")
    unpacked = os.path.join(work, "libjpeg-turbo")
    build = os.path.join(work, "libjpeg-turbo-build")

    def built(tree):
        headers = os.path.join(tree, "src") if os.path.isfile(os.path.join(tree, "src", "jpeglib.h")) else tree
        return [f"-I{headers}", f"-I{build}"], os.path.join(build, "libjpeg.a")

    if os.path.isdir(unpacked):
        return built(os.path.join(unpacked, os.listdir(unpacked)[0]))
    with tarfile.open(fetch(library[0])) as tar:
        if hasattr(tarfile, "data_filter"):
            tar.extractall(unpacked, filter="data")
        else:
            tar.extractall(unpacked)
    tops = os.listdir(unpacked)
    if len(tops) != 1:
        raise GenerateError(f"the library archive holds {len(tops)} top-level entries, not one")
    tree = os.path.join(unpacked, tops[0])
    timeout = LIBJPEG_TURBO_BUILD_TIMEOUT_SECONDS
    run(
        [
            "cmake",
            "-S",
            tree,
            "-B",
            build,
            "-G",
            "Unix Makefiles",
            "-DCMAKE_BUILD_TYPE=Release",
            "-DWITH_SIMD=0",
            "-DENABLE_SHARED=0",
            "-DWITH_TURBOJPEG=0",
        ],
        timeout=timeout,
    )
    run(["cmake", "--build", build, "-j", "2"], timeout=timeout)
    return built(tree)


def reference_case(tool, case_id, input_path, tree, pending, hash_reference=False, scale=None, drop_over_bound=False):
    """Runs the reference tool on one case and returns its manifest row, or None for a case over bound B when
    drop_over_bound is set."""
    base = os.path.basename(input_path)
    case_input = f"cases/{base}"
    reference = f"references/{case_id}.pam"
    reference_path = os.path.join(tree, reference)
    command = [tool, *(["--scale", scale] if scale else []), input_path, reference_path]
    try:
        result = subprocess.run(command, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {case_id}: timed out after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode == BOUND_EXCEEDED_EXIT:
        if os.path.exists(reference_path):
            os.remove(reference_path)
        if drop_over_bound:
            return None
        raise GenerateError(f"::error::{case_id} exceeds bound B: {result.stderr.strip()}")
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if result.returncode == 0 and os.path.isfile(reference_path):
        case.update(outcome="decode", reference=reference)
        if hash_reference:
            case["referenceSha256"] = file_sha256(reference_path)
        if scale:
            case["decode"] = {"scale": scale}
    elif result.returncode == 2:
        if os.path.exists(reference_path):
            os.remove(reference_path)
        case.update(outcome="refuse", referenceMessage=result.stderr.strip())
    else:
        raise GenerateError(
            f"::error::reference tool failed on {case_id}: exit {result.returncode}: {result.stderr.strip()}"
        )
    if pending:
        case["pending"] = pending
    return case


def scale_cases(tool, case_id, input_path, tree, scales, pending, hash_reference):
    """The scaled rows of a decoded case, kept only when every scale gives a different size: libjpeg returns a
    lossless file, and a file too small to shrink, at one size whatever the scale asks."""
    if not scales:
        return []
    rows = []
    for scale in scales:
        scale_id = f"{case_id}-scale{scale.split('/')[1]}"
        row = reference_case(tool, scale_id, input_path, tree, pending.get(scale_id), hash_reference, scale)
        if row["outcome"] != "decode":
            raise GenerateError(f"::error::{scale_id}: the reference refused a scale of a file it decodes")
        rows.append(row)
    sizes = {pam_size(os.path.join(tree, row["reference"])) for row in rows}
    sizes.add(pam_size(os.path.join(tree, f"references/{case_id}.pam")))
    if len(sizes) == len(rows) + 1:
        return rows
    for row in rows:
        os.remove(os.path.join(tree, row["reference"]))
    return []


def pam_size(path):
    with open(path, "rb") as f:
        header = f.read(256).split(b"ENDHDR", 1)[0].decode("ascii")
    fields = dict(line.split(" ", 1) for line in header.splitlines()[1:] if " " in line)
    return int(fields["WIDTH"]), int(fields["HEIGHT"])


def scan_visits(path):
    """Coefficient-block visits per block: the blocks of every scan's components over the frame's blocks.
    None when the file has no frame or ends before one."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:2] != b"\xff\xd8":
        return None
    blocks, total, visits, at = {}, 0, 0, 2
    while at + 4 <= len(data):
        if data[at] != 0xFF:
            at += 1
            continue
        marker = data[at + 1]
        if marker == 0xFF:
            at += 1
            continue
        if marker == 0xD9:
            break
        if 0xD0 <= marker <= 0xD7 or marker == 0x01:
            at += 2
            continue
        length = int.from_bytes(data[at + 2 : at + 4], "big")
        payload = data[at + 4 : at + 2 + length]
        at += 2 + length
        if 0xC0 <= marker <= 0xCF and marker not in (0xC4, 0xC8, 0xCC):
            if len(payload) < 6:
                return None
            height, width, count = int.from_bytes(payload[1:3], "big"), int.from_bytes(payload[3:5], "big"), payload[5]
            if count == 0 or len(payload) < 6 + 3 * count:
                return None
            sampling = [(payload[6 + 3 * k], payload[7 + 3 * k] >> 4, payload[7 + 3 * k] & 15) for k in range(count)]
            h_max, v_max = max(h for _, h, _ in sampling), max(v for _, _, v in sampling)
            if h_max == 0 or v_max == 0:
                return None
            for component, h, v in sampling:
                columns = ceil_div(ceil_div(width * h, h_max), 8)
                rows = ceil_div(ceil_div(height * v, v_max), 8)
                blocks[component] = columns * rows
            total = sum(blocks.values())
        elif marker == 0xDA:
            count = min(payload[0], (len(payload) - 1) // 2) if payload else 0
            visits += sum(blocks.get(payload[1 + 2 * k], 0) for k in range(count))
            while at + 1 < len(data) and not is_marker_after_scan(data[at], data[at + 1]):
                at += 1
    return visits / total if total else None


def is_marker_after_scan(first, second):
    """True for a marker that ends entropy-coded data: not a stuffed zero and not a restart marker."""
    return first == 0xFF and second != 0 and not 0xD0 <= second <= 0xD7


def ceil_div(a, b):
    return -(-a // b)


def verify(generated, committed):
    strict = []
    for sub in ("cases", "references"):
        a, b = list_files(generated, sub), list_files(committed, sub)
        for rel in sorted(a.keys() | b.keys()):
            if rel not in a or rel not in b or a[rel] != b[rel]:
                strict.append(f"differs: {rel}")

    notices = []
    first, second = load_manifest(generated), load_manifest(committed)
    for field in ("schemaVersion", "format", "toleranceId"):
        if first.get(field) != second.get(field):
            strict.append(f"differs: manifest/{field}")
    for field in REFERENCE_FIELDS:
        if first.get("reference", {}).get(field) != second.get("reference", {}).get(field):
            notices.append(f"::notice::reference block differs: {field}")
    cases_a = {c["id"]: c for c in first.get("cases", [])}
    cases_b = {c["id"]: c for c in second.get("cases", [])}
    for case_id in sorted(cases_a.keys() | cases_b.keys()):
        if case_id not in cases_a or case_id not in cases_b:
            strict.append(f"differs: {case_id}")
            continue
        for field in STRICT_CASE_FIELDS:
            if cases_a[case_id].get(field) != cases_b[case_id].get(field):
                strict.append(f"differs: {case_id}/{field}")
        if cases_a[case_id].get("referenceMessage") != cases_b[case_id].get("referenceMessage"):
            notices.append(f"::notice::{case_id} referenceMessage differs")

    for line in notices + strict:
        print(line)
    return 1 if strict else 0


def list_files(root, sub):
    base = os.path.join(root, sub)
    files = {}
    for directory, _, names in os.walk(base):
        for file_name in names:
            path = os.path.join(directory, file_name)
            files[os.path.relpath(path, root).replace(os.sep, "/")] = file_sha256(path)
    return files


def load_manifest(directory):
    with open(os.path.join(directory, "manifest.json"), encoding="utf-8") as f:
        return json.load(f)


def file_sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def os_name():
    try:
        with open("/etc/os-release", encoding="utf-8") as f:
            for line in f:
                if line.startswith("PRETTY_NAME="):
                    return line.split("=", 1)[1].strip().strip('"')
    except OSError:
        pass
    return platform.platform()


def run(command, timeout=300):
    result = subprocess.run(command, capture_output=True, text=True, timeout=timeout)
    if result.returncode != 0:
        raise GenerateError(f"{' '.join(command)} exited {result.returncode}: {result.stderr.strip()}")
    return result


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
