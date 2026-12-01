#!/usr/bin/env python3
"""Generates a format's conformance corpus from its pinned archive and a reference decoder, or compares two corpora.

generate.py <format> --tools
generate.py <format> <out-dir> [--carry-from <dir>] [--root <dir>] [--reference-tool <exe>]
generate.py <format> --verify <generated-dir> <committed-dir>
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
    parser.add_argument("--carry-from")
    parser.add_argument("--root", default=DEFAULT_ROOT)
    parser.add_argument("--reference-tool")
    try:
        args = parser.parse_args(argv)
    except SystemExit as stop:
        return stop.code if isinstance(stop.code, int) else 2

    modes = sum([args.tools, args.verify is not None, args.out_dir is not None])
    if modes != 1 or args.format not in FORMATS:
        parser.print_usage(sys.stderr)
        print(f"generate.py: give exactly one of --tools, --verify or <out-dir> for one of {sorted(FORMATS)}", file=sys.stderr)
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
        generate(args.format, spec, args.out_dir, args.carry_from, args.root, args.reference_tool)
        return 0
    except (GenerateError, OSError, ValueError, KeyError) as error:
        message = str(error)
        print(message if message.startswith("::error::") else f"::error::{message}", file=sys.stderr)
        return 1


def generate(name, spec, out_dir, carry_from, root, reference_tool):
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

        inputs, scales = gather_inputs(source, carry_from, carried, work)
        tool = reference_tool or compile_tool(spec, source, work)
        version = run([tool, "--version"]).stdout.strip()
        compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
        pending = {c["id"]: c["pending"] for c in (carried or {}).get("cases", []) if c.get("pending")}
        excluded = {entry["id"] for entry in source.get("excluded", [])}
        hash_references = "sources" in source

        cases = []
        visits = None
        for case_id in sorted(inputs):
            case = reference_case(tool, case_id, inputs[case_id], tree, pending.get(case_id), excluded, hash_references)
            if case is None:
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


def gather_inputs(source, carry_from, carried, work):
    """Returns ({case id: path}, {case id: [scale]}) from the pinned archives, or from the committed cases when one
    cannot be fetched."""
    try:
        return archive_inputs(source, work)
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


def archive_inputs(source, work):
    extracted = os.path.join(work, "inputs")
    os.makedirs(extracted)
    inputs, scales = {}, {}
    if "sources" not in source:
        extract_members(fetch(source), source["member"], extracted, inputs)
        return inputs, scales
    for entry in source["sources"]:
        if entry["kind"] == "library":
            continue
        if entry["kind"] != "archive":
            raise GenerateError(f"source {entry['name']} has kind {entry['kind']}, which generate.py does not read")
        added = extract_members(fetch(entry), entry.get("member", "*"), extracted, inputs)
        if entry.get("scales"):
            for case_id in added:
                scales[case_id] = list(entry["scales"])
    return inputs, scales


def extract_members(archive, pattern, extracted, inputs):
    """Adds the archive's files matching pattern to inputs and returns their case ids."""
    added = []
    with tarfile.open(archive) as tar:
        for member in tar.getmembers():
            base = os.path.basename(member.name)
            if not member.isfile() or not fnmatch.fnmatchcase(base, pattern):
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
    with tarfile.open(fetch(library[0])) as tar:
        if hasattr(tarfile, "data_filter"):
            tar.extractall(unpacked, filter="data")
        else:
            tar.extractall(unpacked)
    tops = os.listdir(unpacked)
    if len(tops) != 1:
        raise GenerateError(f"the library archive holds {len(tops)} top-level entries, not one")
    tree = os.path.join(unpacked, tops[0])
    headers = os.path.join(tree, "src") if os.path.isfile(os.path.join(tree, "src", "jpeglib.h")) else tree
    build = os.path.join(work, "libjpeg-turbo-build")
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
    return [f"-I{headers}", f"-I{build}"], os.path.join(build, "libjpeg.a")


def reference_case(tool, case_id, input_path, tree, pending, excluded=(), hash_reference=False, scale=None):
    """Runs the reference tool on one case; returns the manifest row, or None for an excluded case over bound B."""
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
        if case_id in excluded:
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
        row = reference_case(tool, scale_id, input_path, tree, pending.get(scale_id), (), hash_reference, scale)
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
