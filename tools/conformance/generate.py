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
FORMATS = {"png": {"source": "png_reference.c", "pkg_config": "libpng", "apt": "libpng-dev"}}
CASE_TIMEOUT_SECONDS = 60
STRICT_CASE_FIELDS = ("id", "input", "sha256", "outcome", "reference")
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

        inputs = gather_inputs(source, carry_from, carried, work)
        tool = reference_tool or compile_tool(spec, work)
        version = run([tool, "--version"]).stdout.strip()
        compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
        pending = {c["id"]: c["pending"] for c in (carried or {}).get("cases", []) if c.get("pending")}

        cases = []
        for case_id in sorted(inputs):
            cases.append(reference_case(tool, case_id, inputs[case_id], tree, pending.get(case_id)))

        manifest = {
            "schemaVersion": 1,
            "format": name,
            "toleranceId": f"conformance/{name}",
            "reference": {
                "library": spec["pkg_config"],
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
    """Returns {case id: path} from the pinned archive, or from the committed cases when it cannot be fetched."""
    try:
        archive = fetch(source)
    except FetchError as error:
        if not carried or not carried.get("cases"):
            raise
        print(f"::notice::archive unavailable ({error}); using the committed cases in {carry_from}")
        inputs = {}
        for case in carried["cases"]:
            path = os.path.join(carry_from, case["input"])
            with open(path, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
            if digest != case["sha256"]:
                raise GenerateError(f"committed case {case['id']} has sha256 {digest}, its manifest says {case['sha256']}")
            inputs[case["id"]] = path
        return inputs

    inputs = {}
    extracted = os.path.join(work, "inputs")
    os.makedirs(extracted)
    with tarfile.open(archive) as tar:
        for member in tar.getmembers():
            base = os.path.basename(member.name)
            if not member.isfile() or not fnmatch.fnmatchcase(base, source["member"]):
                continue
            case_id = os.path.splitext(base)[0]
            if case_id in inputs:
                raise GenerateError(f"archive holds two members named {base}")
            path = os.path.join(extracted, base)
            with tar.extractfile(member) as data, open(path, "wb") as f:
                shutil.copyfileobj(data, f)
            inputs[case_id] = path
    if not inputs:
        raise GenerateError(f"no archive member matches {source['member']}")
    return inputs


def fetch(source):
    url, want = source["url"], source["sha256"]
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


def compile_tool(spec, work):
    flags = run(["pkg-config", "--cflags", "--libs", spec["pkg_config"]]).stdout
    tool = os.path.join(work, os.path.splitext(spec["source"])[0])
    run(["cc", "-O2", "-o", tool, os.path.join(HERE, spec["source"]), *shlex.split(flags)])
    return tool


def reference_case(tool, case_id, input_path, tree, pending):
    base = os.path.basename(input_path)
    case_input = f"cases/{base}"
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    reference = f"references/{case_id}.pam"
    reference_path = os.path.join(tree, reference)
    try:
        result = subprocess.run(
            [tool, input_path, reference_path], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS
        )
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {case_id}: timed out after {CASE_TIMEOUT_SECONDS} s")
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if result.returncode == 0 and os.path.isfile(reference_path):
        case.update(outcome="decode", reference=reference)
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


def run(command):
    result = subprocess.run(command, capture_output=True, text=True, timeout=300)
    if result.returncode != 0:
        raise GenerateError(f"{' '.join(command)} exited {result.returncode}: {result.stderr.strip()}")
    return result


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
