#!/usr/bin/env python3
"""Runs the benchmark rows of tests/Darkraise.Benchmarks/rows.json: managed against native, on one pinned CPU."""
import argparse
import datetime
import json
import os
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
DEFAULT_ASSETS = os.path.join(ROOT, "tests", "assets", "verification")
HARNESS_TOOLS = ["clang", "pkg:zlib=zlib1g-dev", "python3", "git-lfs", "taskset=util-linux"]
COMPARE_MODES = ("exact",)
KEPT_STDERR = 20


class BadArguments(Exception):
    pass


class Parser(argparse.ArgumentParser):
    def error(self, message):
        raise BadArguments(message)


def parse(argv):
    if argv[:1] == ["ledger"]:
        parser = Parser(prog="run.py ledger")
        parser.add_argument("command")
        parser.add_argument("report")
        parser.add_argument("results")
        return parser.parse_args(argv)
    parser = Parser(prog="run.py")
    parser.add_argument("--managed")
    parser.add_argument("--out")
    parser.add_argument("--summary")
    parser.add_argument("--rows")
    parser.add_argument("--rounds", type=int, default=5)
    parser.add_argument("--passes", type=int, default=5)
    parser.add_argument("--warmup", type=int, default=1)
    parser.add_argument("--timeout", type=float, default=300)
    parser.add_argument("--table", default=DEFAULT_TABLE)
    parser.add_argument("--assets-root", default=DEFAULT_ASSETS)
    parser.add_argument("--tools", action="store_true")
    args = parser.parse_args(argv)
    args.command = "tools" if args.tools else "run"
    if args.command == "run":
        if not args.managed or not args.out:
            raise BadArguments("--managed and --out are required")
        if args.rounds < 1 or args.passes < 1 or args.warmup < 0:
            raise BadArguments("--rounds and --passes must be at least 1, --warmup at least 0")
    return args


def load_table(path):
    with open(path, encoding="utf-8") as f:
        table = json.load(f)
    if not isinstance(table, dict) or not isinstance(table.get("rows"), list) or not isinstance(table.get("natives"), dict):
        raise ValueError("expected an object with rows and natives")
    return table


def tools_line(table):
    seen = []
    for native in table["natives"].values():
        for spec in native.get("tools", []):
            if spec not in seen:
                seen.append(spec)
    for spec in HARNESS_TOOLS:
        if spec not in seen:
            seen.append(spec)
    return " ".join(seen)


def commit():
    sha = os.environ.get("GITHUB_SHA")
    if sha:
        return sha
    proc = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT, capture_output=True, text=True)
    return proc.stdout.strip()


def utc_now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def tail(text):
    return [line for line in text.splitlines() if line.strip()][-KEPT_STDERR:]


def fail_row(row, where, message, stderr_lines=()):
    row["error"] = "\n".join([message, *stderr_lines])
    print(f"::error::{row['id']} {where}: {message}")
    for line in stderr_lines:
        print(f"::error::{line}")


def resolve_corpus(assets_root, corpus):
    """The sorted input paths of a register asset, or the error message that refuses them."""
    with open(os.path.join(assets_root, "register.json"), encoding="utf-8") as f:
        register = json.load(f)
    asset = next((a for a in register.get("assets", []) if a.get("id") == corpus), None)
    if asset is None:
        return None, f"unknown corpus {corpus}"
    path_glob = asset["pathGlob"]
    if not path_glob.endswith("/**"):
        return None, f"corpus {corpus} has pathGlob {path_glob}, not <dir>/**"
    directory = os.path.join(assets_root, path_glob[: -len("/**")])
    images = os.path.join(directory, "images")
    try:
        with open(os.path.join(directory, "source.json"), encoding="utf-8") as f:
            pins = {entry["name"]: entry["size"] for entry in json.load(f)["files"]}
    except OSError:
        return None, "input missing: source.json"
    present = sorted(os.listdir(images)) if os.path.isdir(images) else []
    for name in sorted(pins):
        if name not in present:
            return None, f"input missing: {name}"
    for name in sorted(pins):
        if os.path.getsize(os.path.join(images, name)) != pins[name]:
            return None, f"input not fetched (LFS pointer or wrong size): {name}"
    for name in present:
        if name not in pins:
            return None, f"input not pinned in source.json: {name}"
    return [os.path.join(images, name) for name in present], None


def build_natives(table, rows, build_dir):
    """Builds each native tool a row still needs, once; returns {key: path} and fails the rows of a failed build."""
    built = {}
    failed = {}
    for row in rows:
        if row["error"] is not None:
            continue
        key = row["spec"]["native"]
        if key not in built and key not in failed:
            native = table["natives"][key]
            source = native["source"]
            if not os.path.isabs(source):
                source = os.path.join(ROOT, source)
            out = os.path.join(build_dir, key)
            command = native["build"].replace("{source}", source).replace("{out}", out)
            proc = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True)
            if proc.returncode == 0:
                built[key] = out
            else:
                failed[key] = (f"native {key} failed to build: exit {proc.returncode}", tail(proc.stderr))
        if key in failed:
            message, lines = failed[key]
            fail_row(row, "build", message, lines)
    return built


def write_report(path, report):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)
        f.write("\n")


def run(args):
    report = {
        "schemaVersion": 1,
        "commit": commit(),
        "runId": os.environ.get("GITHUB_RUN_ID") or "local",
        "startedUtc": utc_now(),
        "errors": [],
        "rows": [],
    }
    try:
        table = load_table(args.table)
    except (OSError, ValueError) as e:
        report["errors"].append(f"cannot read the table: {e}")
        return finish(args, report)
    table_ids = [row["id"] for row in table["rows"]]
    selected = table_ids
    if args.rows:
        selected = args.rows.split(",")
        for row_id in selected:
            if row_id not in table_ids:
                print(f"unknown row {row_id}", file=sys.stderr)
                return 2

    try:
        proc = subprocess.run([args.managed, "list"], capture_output=True, text=True, timeout=args.timeout)
    except (OSError, subprocess.TimeoutExpired) as e:
        report["errors"].append(f"darkraise-bench list failed: {e}")
        return finish(args, report)
    if proc.returncode != 0:
        report["errors"].append(f"darkraise-bench list failed: exit {proc.returncode}")
        return finish(args, report)
    listed = [line.strip() for line in proc.stdout.splitlines() if line.strip()]
    for row_id in table_ids:
        if row_id not in listed:
            report["errors"].append(f"row {row_id} is in the table but darkraise-bench does not list it")
    for row_id in listed:
        if row_id not in table_ids:
            report["errors"].append(f"row {row_id} is listed by darkraise-bench but not in the table")
    if report["errors"]:
        return finish(args, report)

    rows = []
    for spec in table["rows"]:
        if spec["id"] not in selected:
            continue
        row = {"id": spec["id"], "compare": spec["compare"], "error": None, "spec": spec}
        rows.append(row)
        if spec["compare"] not in COMPARE_MODES:
            fail_row(row, "table", f"compare mode {spec['compare']} is not implemented")
            continue
        inputs, message = resolve_corpus(args.assets_root, spec["corpus"])
        if message is not None:
            fail_row(row, "inputs", message)
            continue
        row["inputs"] = inputs

    with tempfile.TemporaryDirectory() as build_dir:
        build_natives(table, rows, build_dir)

    report["rows"] = [{"id": row["id"], "compare": row["compare"], "error": row["error"]} for row in rows]
    return finish(args, report)


def finish(args, report):
    if report["errors"]:
        report["rows"] = []
        for error in report["errors"]:
            print(f"::error::{error}")
    write_report(args.out, report)
    failed = bool(report["errors"]) or any(row["error"] is not None for row in report["rows"])
    return 1 if failed else 0


def main(argv: list[str]) -> int:
    try:
        args = parse(argv)
    except BadArguments as e:
        print(f"run.py: {e}", file=sys.stderr)
        return 2
    if args.command == "tools":
        try:
            print(tools_line(load_table(args.table)))
        except (OSError, ValueError) as e:
            print(f"cannot read the table: {e}", file=sys.stderr)
            return 1
        return 0
    if args.command == "ledger":
        print("ledger: not implemented", file=sys.stderr)
        return 2
    return run(args)


sys.exit(main(sys.argv[1:]))
