#!/usr/bin/env python3
"""Runs the benchmark rows of tests/Darkraise.Benchmarks/rows.json: managed against native, on one pinned CPU."""
import argparse
import datetime
import hashlib
import json
import math
import os
import platform
import re
import shlex
import socket
import statistics
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
DEFAULT_ASSETS = os.path.join(ROOT, "tests", "assets", "verification")
HARNESS_TOOLS = ["clang", "pkg:zlib=zlib1g-dev", "python3", "git-lfs", "taskset=util-linux"]
COMPARE_MODES = ("exact",)
KEPT_STDERR = 20
ROW_KEYS = ("id", "corpus", "native", "operation", "compare", "options", "bar", "gated")
BUILD_TIMEOUT = 600
CPUINFO = "/proc/cpuinfo"
V3_FLAGS = ("avx2", "bmi1", "bmi2", "fma", "abm", "movbe")
# A tool-spec part reaches apt and pkg-config through an unquoted expansion, and a natives key names a build output.
TOOL_PART = re.compile(r"[A-Za-z0-9][A-Za-z0-9.+_-]*")
NATIVE_KEY = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]*")
ROW_STRINGS = ("id", "corpus", "native", "operation", "compare")
HOST_FACTS = ("hostname", "cpu", "pinnedCpu", "virtualization")
# The harness's own pinned process plus one more.
LOAD_LIMIT = 2.0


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


def is_tool_spec(spec):
    """<command>, <command>=<apt package> or pkg:<module>=<apt package>, each part matching TOOL_PART."""
    if not isinstance(spec, str):
        return False
    if spec.startswith("pkg:"):
        module, sep, package = spec[len("pkg:"):].partition("=")
        parts = [module, package] if sep else [None]
    else:
        name, sep, package = spec.partition("=")
        parts = [name, package] if sep else [name]
    return all(part is not None and TOOL_PART.fullmatch(part) for part in parts)


def load_table(path):
    with open(path, encoding="utf-8") as f:
        table = json.load(f)
    if not isinstance(table, dict) or not isinstance(table.get("rows"), list) or not isinstance(table.get("natives"), dict):
        raise ValueError("expected an object with rows and natives")
    for key, native in table["natives"].items():
        if not NATIVE_KEY.fullmatch(key):
            raise ValueError(f"native key {key} must match ^{NATIVE_KEY.pattern}$")
        if not isinstance(native, dict) or not all(isinstance(native.get(k), str) for k in ("source", "build")):
            raise ValueError(f"native {key} needs a source and a build")
        tools = native.get("tools", [])
        if not isinstance(tools, list):
            raise ValueError(f"native {key} tools must be a list of tool specs")
        for spec in tools:
            if not is_tool_spec(spec):
                raise ValueError(
                    f"native {key} tools: {spec} is not <command>[=<apt package>] or pkg:<module>=<apt package> "
                    f"with each part matching ^{TOOL_PART.pattern}$"
                )
    seen = set()
    for index, row in enumerate(table["rows"]):
        if not isinstance(row, dict) or any(k not in row for k in ROW_KEYS):
            raise ValueError(f"every row needs {', '.join(ROW_KEYS)}")
        for key in ROW_STRINGS:
            if not isinstance(row[key], str):
                raise ValueError(f"rows[{index}].{key} must be a string")
        if not is_positive(row["bar"]):
            raise ValueError(f"rows[{index}].bar must be a number above zero")
        if not isinstance(row["gated"], bool):
            raise ValueError(f"rows[{index}].gated must be true or false")
        if not isinstance(row["options"], dict):
            raise ValueError(f"rows[{index}].options must be an object")
        if row["id"] in seen:
            raise ValueError(f"duplicate row id {row['id']}")
        if row["native"] not in table["natives"]:
            raise ValueError(f"row {row['id']} names an unknown native {row['native']}")
        seen.add(row["id"])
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
    try:
        proc = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT, capture_output=True, text=True, timeout=60)
    except (OSError, subprocess.TimeoutExpired):
        return None
    if proc.returncode != 0:
        return None
    return proc.stdout.strip() or None


def run_attempt():
    value = os.environ.get("GITHUB_RUN_ATTEMPT", "")
    if re.fullmatch(r"[0-9]+", value) and int(value) > 0:
        return int(value)
    return None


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
    try:
        return read_corpus(assets_root, corpus)
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as e:
        return None, f"cannot read the corpus {corpus}: {e!r}"


def read_corpus(assets_root, corpus):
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
            pins = {entry["name"]: entry for entry in json.load(f)["files"]}
    except OSError:
        return None, "input missing: source.json"
    for name in sorted(pins):
        if not isinstance(pins[name].get("sha256"), str):
            return None, f"input not pinned by hash: {name}"
    present = sorted(os.listdir(images)) if os.path.isdir(images) else []
    for name in sorted(pins):
        if name not in present:
            return None, f"input missing: {name}"
    for name in sorted(pins):
        if os.path.getsize(os.path.join(images, name)) != pins[name]["size"]:
            return None, f"input not fetched (LFS pointer or wrong size): {name}"
    for name in sorted(pins):
        if sha256(os.path.join(images, name)) != pins[name]["sha256"].lower():
            return None, f"input does not match its sha256 pin: {name}"
    for name in present:
        if name not in pins:
            return None, f"input not pinned in source.json: {name}"
    return [os.path.join(images, name) for name in present], None


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def build_command(template, source, out):
    """The build line with every {source} and {out} replaced by its value, quoted for bash."""
    values = {"source": shlex.quote(source), "out": shlex.quote(out)}
    return re.sub(r"\{(source|out)\}", lambda match: values[match.group(1)], template)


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
            command = build_command(native["build"], source, out)
            try:
                proc = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True, timeout=BUILD_TIMEOUT)
            except subprocess.TimeoutExpired as e:
                failed[key] = (f"native {key} failed to build: timed out after {BUILD_TIMEOUT} s", tail(as_text(e.stderr)))
            else:
                if proc.returncode == 0:
                    built[key] = out
                else:
                    failed[key] = (f"native {key} failed to build: exit {proc.returncode}", tail(proc.stderr))
        if key in failed:
            message, lines = failed[key]
            fail_row(row, "build", message, lines)
    return built


def cpuinfo_path():
    return os.environ.get("BENCH_CPUINFO") or CPUINFO


def missing_v3_flags(cpuinfo):
    if platform.machine() not in ("x86_64", "AMD64"):
        return []
    flags = proc_field(cpuinfo, "flags")
    if flags is None:
        # An x86_64 host whose flags cannot be read is refused: the binary is built for x86-64-v3.
        return [f"none readable from {cpuinfo}"]
    present = set(flags.split())
    return [name for name in V3_FLAGS if name not in present]


def proc_field(path, key):
    try:
        with open(path, encoding="utf-8") as f:
            for line in f:
                name, _, value = line.partition(":")
                if name.strip() == key:
                    return value.strip()
    except OSError:
        pass
    return None


def os_name():
    try:
        with open("/etc/os-release", encoding="utf-8") as f:
            for line in f:
                if line.startswith("PRETTY_NAME="):
                    return line.split("=", 1)[1].strip().strip('"')
    except OSError:
        pass
    return None


def virtualization():
    try:
        proc = subprocess.run(["systemd-detect-virt"], capture_output=True, text=True, timeout=30)
    except (OSError, subprocess.TimeoutExpired):
        return None
    return proc.stdout.strip() or None


def loadavg():
    try:
        with open("/proc/loadavg", encoding="utf-8") as f:
            return " ".join(f.read().split()[:3])
    except OSError:
        return None


def load_warning(load):
    """Prints a warning when the one-minute load after the rows is above LOAD_LIMIT; never fails the run."""
    try:
        one_minute = float(load.split()[0])
    except (AttributeError, IndexError, ValueError):
        return
    if one_minute > LOAD_LIMIT:
        print(f"::warning::one-minute load average {one_minute:g} after the rows is above {LOAD_LIMIT:g}: "
              "other work shared the host while it was measured")


def first_line(command):
    try:
        proc = subprocess.run(command, capture_output=True, text=True, timeout=30)
    except (OSError, subprocess.TimeoutExpired):
        return None
    lines = proc.stdout.splitlines()
    return lines[0] if lines else None


def host_block(system, cpuinfo):
    """The same keys on every host; off Linux the Linux-only facts are null and nothing Linux-only is called."""
    linux = system == "Linux"
    mem = proc_field("/proc/meminfo", "MemTotal") if linux else None
    return {
        "hostname": socket.gethostname(),
        "system": system,
        "cpu": proc_field(cpuinfo, "model name") if linux else None,
        "cpuinfoPath": cpuinfo if linux else None,
        "logicalCpus": os.cpu_count(),
        "memTotalKb": int(mem.split()[0]) if mem else None,
        "kernel": platform.release(),
        "os": os_name() if linux else None,
        "virtualization": virtualization() if linux else None,
        "pinnedCpu": max(os.sched_getaffinity(0)) if linux else None,
        "loadavgBefore": loadavg() if linux else None,
        "loadavgAfter": None,
    }


def as_text(value):
    if isinstance(value, bytes):
        return value.decode("utf-8", "replace")
    return value or ""


def is_positive(value):
    if not isinstance(value, (int, float)) or isinstance(value, bool):
        return False
    try:
        return math.isfinite(value) and value > 0
    except OverflowError:
        return False


def side_command(row, side, natives, args):
    spec = row["spec"]
    options = json.dumps(spec["options"], separators=(",", ":"))
    common = ["--warmup", str(args.warmup), "--passes", str(args.passes), "--options", options, *row["inputs"]]
    if side == "managed":
        return [args.managed, "run", spec["id"], *common]
    return [natives[spec["native"]], spec["operation"], *common]


def run_side(row, side, natives, cpu, args):
    """One process of one side pinned to cpu: (result, stderr lines, None), or (None, lines, message) when it failed."""
    command = ["taskset", "-c", str(cpu), *side_command(row, side, natives, args)]
    try:
        proc = subprocess.run(command, capture_output=True, text=True, timeout=args.timeout)
    except subprocess.TimeoutExpired as e:
        # TimeoutExpired can carry bytes even under text=True.
        return None, tail(as_text(e.stderr)), f"{side} process timed out after {args.timeout:g} s"
    except OSError as e:
        return None, [], f"{side} process could not start: {e}"
    lines = tail(proc.stderr)
    if proc.returncode != 0:
        return None, lines, f"{side} process exited {proc.returncode}"
    try:
        result = json.loads(proc.stdout.strip())
    except ValueError:
        result = None
    if not isinstance(result, dict):
        return None, lines, f"{side} printed no single JSON object"
    message = result_problem(row, side, result, args.passes)
    return (None, lines, message) if message is not None else (result, lines, None)


def result_problem(row, side, result, passes):
    """Why one side's JSON result is unusable, or None."""
    spec = row["spec"]
    times = result.get("passesMs")
    if not isinstance(times, list) or len(times) != passes or not all(is_positive(v) for v in times):
        return f"{side} returned an invalid passesMs: expected {passes} positive values"
    if spec["operation"] == "encode":
        sizes = result.get("bytesOut")
        count = len(row["inputs"])
        if not isinstance(sizes, list) or len(sizes) != count or not all(is_positive(v) for v in sizes):
            return f"{side} returned an invalid bytesOut: expected {count} positive sizes"
    if not isinstance(result.get("checksum"), str):
        return f"{side} returned no checksum"
    if side == "managed" and result.get("aot") is not True:
        return "not a NativeAOT build"
    if result.get("side") != side:
        return f"{side} result names side {result.get('side')!r}"
    expected = spec["id"] if side == "managed" else f"{spec['native']}.{spec['operation']}"
    if result.get("row") != expected:
        return f"{side} result names row {result.get('row')!r}, not {expected}"
    return None


def checksum_problem(results, side, checksum):
    """The error for a result whose checksum differs from the row's first result, or None."""
    if checksum == (results["managed"] or results["native"])[0]["checksum"]:
        return None
    own = results[side][0]["checksum"]
    if checksum != own:
        return f"{side} checksums differ between rounds: {own}, {checksum}"
    return f"checksum differs: managed {results['managed'][0]['checksum']}, native {results['native'][0]['checksum']}"


def sizes_problem(results, side):
    """The error for an encode result whose bytesOut differs from its side's round one, or None."""
    first, last = results[side][0]["bytesOut"], results[side][-1]["bytesOut"]
    for index, (a, b) in enumerate(zip(first, last)):
        if a != b:
            return f"{side} bytesOut differs between rounds for input {index}: {a}, {b}"
    return None


def measure(row, natives, cpu, args, toolchain):
    """Runs the row's rounds, odd rounds managed first; stops at the row's first failure."""
    results = row["results"]
    key = row["spec"]["native"]
    for number in range(1, args.rounds + 1):
        for side in ("managed", "native") if number % 2 == 1 else ("native", "managed"):
            result, lines, message = run_side(row, side, natives, cpu, args)
            if number == 1:
                row["stderr"][side] = lines
            if message is not None:
                fail_row(row, side, message, lines)
                return
            results[side].append(result)
            if side == "managed" and toolchain["runtime"] is None:
                toolchain["runtime"] = result.get("runtime")
                toolchain["aot"] = result.get("aot")
                toolchain["simd"] = result.get("simd")
            if side == "native" and key not in toolchain["natives"]:
                toolchain["natives"][key] = {"library": result.get("library"), "zlib": result.get("zlib")}
            problem = checksum_problem(results, side, result["checksum"])
            if problem is not None:
                fail_row(row, "checksum", problem)
                return
            if row["spec"]["operation"] == "encode":
                problem = sizes_problem(results, side)
                if problem is not None:
                    fail_row(row, "bytesOut", problem)
                    return


def check_encodes(rows):
    """An encode row must reproduce the pixels its corpus's decode row checksummed."""
    decoded = {}
    for row in rows:
        if row["spec"]["operation"] == "decode" and row["error"] is None:
            decoded[row["spec"]["corpus"]] = row["results"]["managed"][0]["checksum"]
    for row in rows:
        spec = row["spec"]
        if spec["operation"] != "encode" or row["error"] is not None or spec["corpus"] not in decoded:
            continue
        checksum = row["results"]["managed"][0]["checksum"]
        if checksum != decoded[spec["corpus"]]:
            fail_row(row, "checksum", f"encode checksum {checksum} differs from the decode checksum {decoded[spec['corpus']]}")


def report_row(row):
    spec = row["spec"]
    results = row["results"]
    passes = {side: [r["passesMs"] for r in results[side]] for side in ("managed", "native")}
    encode = spec["operation"] == "encode"
    bytes_out = None
    if encode and results["managed"] and results["native"]:
        bytes_out = {side: results[side][0]["bytesOut"] for side in ("managed", "native")}
    first = (results["managed"] or results["native"] or [None])[0]
    out = {
        "id": spec["id"],
        "compare": spec["compare"],
        "managedMs": None,
        "nativeMs": None,
        "ratio": None,
        "spread": None,
        "bar": spec["bar"],
        "gated": spec["gated"],
        "overBar": None,
        "sizeRatio": None,
        "nativeSettings": results["native"][0].get("settings") if results["native"] else None,
        "bytesOut": bytes_out,
        "checksum": first["checksum"] if first else None,
        "passesMs": passes,
        "stderr": row["stderr"],
        "error": row["error"],
    }
    if row["error"] is None:
        managed = float(statistics.median([v for p in passes["managed"] for v in p]))
        native = float(statistics.median([v for p in passes["native"] for v in p]))
        rounds = [statistics.median(m) / statistics.median(n) for m, n in zip(passes["managed"], passes["native"])]
        out["managedMs"] = managed
        out["nativeMs"] = native
        out["ratio"] = managed / native
        out["spread"] = [min(rounds), max(rounds)]
        out["overBar"] = out["ratio"] > spec["bar"]
        if encode:
            out["sizeRatio"] = sum(bytes_out["managed"]) / sum(bytes_out["native"])
    return out


def flag(value):
    return "unknown" if value is None else str(value).lower()


def fact(value):
    return "unknown" if value is None else value


def host_line(report):
    host = report["host"]
    simd = (report["toolchain"] or {}).get("simd") or {}
    return (
        f"Host {fact(host['hostname'])}: {fact(host['cpu'])}, pinned CPU {fact(host['pinnedCpu'])}, "
        f"virtualization {fact(host['virtualization'])}; "
        f"managed SIMD vector128 {flag(simd.get('vector128'))}, vector256 {flag(simd.get('vector256'))}"
    )


def summary_lines(report):
    if report["errors"]:
        lines = ["Harness errors: " + "; ".join(report["errors"])]
        if report["host"]:
            lines += ["", host_line(report)]
        return lines
    lines = [
        "| Row | Managed ms | Native ms | Ratio | Spread | Size ratio | Bar | Gated |",
        "|---|---|---|---|---|---|---|---|",
    ]
    for row in report["rows"]:
        gated = "yes" if row["gated"] else "no"
        if row["error"] is not None:
            lines.append(f"| {row['id']} | error: {row['error'].splitlines()[0]} | | | | | {row['bar']:.1f} | {gated} |")
            continue
        ratio = f"{row['ratio']:.2f}"
        if row["overBar"]:
            ratio += f", over {row['bar']:.1f}x ({'gated' if row['gated'] else 'not gated'})"
        low, high = row["spread"]
        size = "-" if row["sizeRatio"] is None else f"{row['sizeRatio']:.2f}"
        lines.append(
            f"| {row['id']} | {row['managedMs']:.2f} | {row['nativeMs']:.2f} | {ratio} | {low:.2f}–{high:.2f} | {size} "
            f"| {row['bar']:.1f} | {gated} |"
        )
    lines += ["", host_line(report)]
    return lines


def ledger_line(report):
    """The ledger line of a report; raises KeyError, TypeError or AttributeError when the report lacks a key."""
    host, toolchain = report["host"], report["toolchain"]
    return {
        "commit": report["commit"],
        "runId": report["runId"],
        "runAttempt": report.get("runAttempt"),
        "startedUtc": report["startedUtc"],
        "hostname": host["hostname"],
        "cpu": host["cpu"],
        "pinnedCpu": host["pinnedCpu"],
        "virtualization": host["virtualization"],
        "natives": toolchain["natives"],
        "runtime": toolchain["runtime"],
        "simd": toolchain["simd"],
        "protocol": report["protocol"],
        "rows": [
            {key: row[key] for key in ("id", "managedMs", "nativeMs", "ratio", "spread", "sizeRatio", "nativeSettings")}
            for row in report["rows"]
        ],
    }


def ledger(report_path, results_path):
    try:
        with open(report_path, encoding="utf-8") as f:
            report = json.load(f)
        errors = list(report["errors"])
        row_errors = [(row["id"], row["error"]) for row in report["rows"]]
        line = ledger_line(report)
    except OSError as e:
        return f"cannot read the report: {e}"
    except ValueError as e:
        return f"cannot read the report: not JSON: {e}"
    except (KeyError, TypeError, AttributeError) as e:
        return f"cannot read the report: missing or malformed {e}"
    if errors:
        return "the report has errors"
    for row_id, error in row_errors:
        if error is not None:
            return f"row {row_id} has an error"
    if not isinstance(line["commit"], str) or not re.fullmatch(r"[0-9a-f]{40}", line["commit"]):
        return f"commit {line['commit']!r} is not 40 hex digits"
    if not isinstance(line["runId"], str) or line["runId"] in ("", "local"):
        return f"run id {line['runId']!r} is not a CI run id"
    attempt = line["runAttempt"]
    if attempt is not None and not (isinstance(attempt, int) and not isinstance(attempt, bool) and attempt > 0):
        return f"run attempt {attempt!r} is not a positive integer"
    for key in HOST_FACTS:
        if line[key] is None:
            return f"host {key} is null"
    attempt = attempt or 1
    if os.path.exists(results_path):
        try:
            with open(results_path, encoding="utf-8") as f:
                kept_lines = list(enumerate(f, 1))
        except (OSError, UnicodeDecodeError) as e:
            return f"cannot read {os.path.basename(results_path)}: {e}"
        for number, text in kept_lines:
            if not text.strip():
                continue
            try:
                kept = json.loads(text)
            except ValueError:
                kept = None
            if not isinstance(kept, dict):
                return f"{os.path.basename(results_path)} line {number} is corrupt"
            if kept.get("runId") == line["runId"] and (kept.get("runAttempt") or 1) == attempt:
                return f"run {line['runId']} attempt {attempt} is already in the ledger"
    with open(results_path, "a", encoding="utf-8") as f:
        f.write(json.dumps(line, separators=(",", ":")) + "\n")
    return None


def write_report(path, report):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)
        f.write("\n")


def run(args):
    system = platform.system()
    cpuinfo = cpuinfo_path()
    report = {
        "schemaVersion": 1,
        "commit": commit(),
        "runId": os.environ.get("GITHUB_RUN_ID") or "local",
        "runAttempt": run_attempt(),
        "startedUtc": utc_now(),
        "host": host_block(system, cpuinfo),
        # runtime, simd and natives come from the measured processes; a run stopped before them keeps cc only.
        "toolchain": {"cc": first_line(["cc", "--version"]), "runtime": None, "aot": None, "simd": None, "natives": {}},
        "protocol": {"rounds": args.rounds, "passes": args.passes, "warmup": args.warmup},
        "errors": [],
        "rows": [],
    }
    if system != "Linux":
        report["errors"].append(f"host system {system} is not Linux: the harness pins a CPU with taskset and reads /proc")
        return finish(args, report)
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

    missing = missing_v3_flags(cpuinfo)
    if missing:
        report["errors"].append(f"host lacks x86-64-v3 CPU flags: {', '.join(missing)}")
        return finish(args, report)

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
        row = {
            "id": spec["id"],
            "error": None,
            "spec": spec,
            "results": {"managed": [], "native": []},
            "stderr": {"managed": [], "native": []},
        }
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
        natives = build_natives(table, rows, build_dir)
        for row in rows:
            if row["error"] is None:
                measure(row, natives, report["host"]["pinnedCpu"], args, report["toolchain"])
    check_encodes(rows)
    report["host"]["loadavgAfter"] = loadavg()
    load_warning(report["host"]["loadavgAfter"])
    report["rows"] = [report_row(row) for row in rows]
    return finish(args, report)


def finish(args, report):
    if report["errors"]:
        report["rows"] = []
        for error in report["errors"]:
            print(f"::error::{error}")
    write_report(args.out, report)
    if args.summary:
        text = "\n".join(summary_lines(report)) + "\n"
        with open(args.summary, "a", encoding="utf-8") as f:
            f.write(text)
        # The job log keeps what the job summary shows.
        print(text, end="")
    failed = bool(report["errors"]) or any(
        row["error"] is not None or (row["gated"] and row["overBar"]) for row in report["rows"]
    )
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
        refusal = ledger(args.report, args.results)
        if refusal is not None:
            print(f"ledger refused: {refusal}", file=sys.stderr)
            return 1
        return 0
    return run(args)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
