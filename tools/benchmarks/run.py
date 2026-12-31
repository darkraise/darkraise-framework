#!/usr/bin/env python3
"""Runs the benchmark rows of tests/Darkraise.Benchmarks/rows.json: managed against native, on one pinned CPU."""
import argparse
import contextlib
import datetime
import hashlib
import json
import math
import os
import platform
import re
import shlex
import signal
import socket
import statistics
import subprocess
import sys
import tempfile
import threading
import time

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
DEFAULT_ASSETS = os.path.join(ROOT, "tests", "assets", "verification")
DEFAULT_RULINGS = os.path.join(ROOT, "tools", "gates", "data-speed-rulings.txt")
HARNESS_TOOLS = ["clang", "pkg:zlib=zlib1g-dev", "python3", "git-lfs", "taskset=util-linux"]
COMPARE_MODES = ("exact", "self")
KEPT_STDERR = 20
ROW_KEYS = ("id", "corpus", "native", "operation", "compare", "options", "bar", "gated")
BUILD_TIMEOUT = 600
# serve and stop of the ssh rows' reference tool.
SSH_SERVER_TIMEOUT = 120
# What a session gets between SIGTERM and SIGKILL, to end the programs it started.
SESSION_GRACE = 10
CPUINFO = "/proc/cpuinfo"
PROVIDERS = ("postgres", "mysql", "sqlserver", "sqlite")
V3_FLAGS = ("avx2", "bmi1", "bmi2", "fma", "abm", "movbe")
# A tool-spec part reaches apt and pkg-config through an unquoted expansion, and a natives key names a build output.
TOOL_PART = re.compile(r"[A-Za-z0-9][A-Za-z0-9.+_-]*")
NATIVE_KEY = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]*")
ROW_STRINGS = ("id", "corpus", "native", "operation", "compare")
HOST_FACTS = ("hostname", "cpu", "pinnedCpu", "virtualization")
NON_PENDING = ("managedMs", "ratio", "spread")
# The harness's own pinned process plus one more.
LOAD_LIMIT = 2.0
COLD_START = "orm.coldstart"
# The managed side as its project publishes it, and as NativeAOT's default does, which no line of the ledger holds.
BUILDS = ("v3", "default")
# A pass of an SFTP row begins with a connect; this row says what one takes.
CONNECT_ROW = "remote.connect-ed25519"
# How long the JIT reference warms up before its timed passes; a kept run with a lower floor proves nothing. It is 1.5 times
# the longest any operation took to settle on the hosted CPU models (--mode settle: 44.5 s, MySQL's updates, 2026-12-24).
FLOOR_MS = 67_000
STEP = 5
# The two-sided 95 % quantile of Student's t for the rounds after which a row is judged.
STUDENT_T = {5: 2.776, 10: 2.262, 15: 2.145}
# A reference still falling by more than this in its timed passes has not settled.
SETTLED_SHARE = 0.85
SETTLED_WINDOW = 7
# Above this share of its bar a row needs two CPU models: a ratio moves by about 13 % from one model to the next.
NEAR_BAR = 0.8
MAX_DISPATCHES = 4
RETRACE_SECONDS = 300
MODES = ("measure", "settle", "compare")
VERDICT_KEYS = ("centre", "low", "high", "rounds", "verdict")
DATA_ROW_KEYS = ("floorMs", "settled", "roundMedians", *VERDICT_KEYS)
SQLITE_PATH = f"/dev/shm/darkraise-bench-{os.getpid()}.db"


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
    if argv[:1] == ["met"]:
        parser = Parser(prog="run.py met")
        parser.add_argument("command")
        parser.add_argument("results")
        parser.add_argument("--provider", choices=PROVIDERS)
        parser.add_argument("--table", default=DEFAULT_TABLE)
        parser.add_argument("--rulings")
        return with_rulings(parser.parse_args(argv))
    parser = Parser(prog="run.py")
    parser.add_argument("--mode", default="")
    parser.add_argument("--managed")
    parser.add_argument("--old")
    parser.add_argument("--out")
    parser.add_argument("--summary")
    parser.add_argument("--rows")
    parser.add_argument("--rounds", type=int, default=STEP)
    parser.add_argument("--max-rounds", type=int, default=max(STUDENT_T))
    parser.add_argument("--floor", type=int, default=FLOOR_MS)
    parser.add_argument("--minutes", type=float)
    parser.add_argument("--seconds", type=int, default=60)
    parser.add_argument("--passes", type=int, default=5)
    parser.add_argument("--warmup", type=int, default=1)
    parser.add_argument("--timeout", type=float, default=300)
    parser.add_argument("--table", default=DEFAULT_TABLE)
    parser.add_argument("--rulings")
    parser.add_argument("--assets-root", default=DEFAULT_ASSETS)
    parser.add_argument("--tools", action="store_true")
    parser.add_argument("--list", action="store_true")
    parser.add_argument("--plan", action="store_true")
    parser.add_argument("--preflight", action="store_true")
    parser.add_argument("--servers")
    parser.add_argument("--build", choices=BUILDS, default=BUILDS[0])
    args = with_rulings(parser.parse_args(argv))
    args.command = ("tools" if args.tools else "list" if args.list else "plan" if args.plan
                    else "preflight" if args.preflight else "run")
    # The workflow passes an empty mode for a measurement.
    args.mode = args.mode or "measure"
    if args.command in ("run", "plan"):
        check_mode(args)
    if args.command == "run":
        check_run_arguments(args)
    return args


def with_rulings(args):
    """The repository's rulings are for its own table; another table has none unless --rulings names them."""
    if args.rulings is None and os.path.realpath(args.table) == os.path.realpath(DEFAULT_TABLE):
        args.rulings = DEFAULT_RULINGS
    return args


def check_mode(args):
    """What the bench job's plan refuses too, before it publishes a binary and starts the servers."""
    if args.mode not in MODES:
        raise BadArguments(f"unknown mode {args.mode}")
    if args.mode == "compare" and not args.old:
        raise BadArguments("--mode compare needs --old")
    if args.floor < 0 or args.seconds < 1 or (args.minutes is not None and not args.minutes >= 0):
        raise BadArguments("--floor and --minutes must be at least 0, --seconds at least 1")


def check_run_arguments(args):
    if args.mode == "settle":
        if not args.out:
            raise BadArguments("--out is required")
    elif not args.managed or not args.out:
        raise BadArguments("--managed and --out are required")
    if args.rounds < 1 or args.passes < 1 or args.warmup < 0:
        raise BadArguments("--rounds and --passes must be at least 1, --warmup at least 0")
    steps = ", ".join(str(n) for n in STUDENT_T)
    if args.max_rounds not in STUDENT_T:
        raise BadArguments(f"--max-rounds must be one of {steps}")
    if args.mode == "compare" and args.rounds not in STUDENT_T:
        raise BadArguments(f"--mode compare takes --rounds {steps}")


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
        table = parse_json(f.read())
    if not isinstance(table, dict) or not isinstance(table.get("rows"), list) or not isinstance(table.get("natives"), dict):
        raise ValueError("expected an object with rows and natives")
    for key, native in table["natives"].items():
        if not NATIVE_KEY.fullmatch(key):
            raise ValueError(f"native key {key} must match ^{NATIVE_KEY.pattern}$")
        if not isinstance(native, dict) or not all(isinstance(native.get(k), str) for k in ("source", "build")):
            raise ValueError(f"native {key} needs a source and a build")
        if not isinstance(native.get("lossy", False), bool):
            raise ValueError(f"native {key} lossy must be true or false")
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
            # check_data_keys allows a null corpus only on a provider row and on an ssh row.
            if not isinstance(row[key], str) and not (key == "corpus" and row[key] is None):
                raise ValueError(f"rows[{index}].{key} must be a string")
        if not is_positive(row["bar"]) and not (row["bar"] is None and is_ssh_row(row) and not row["gated"]):
            raise ValueError(f"rows[{index}].bar must be a number above zero")
        if not isinstance(row["gated"], bool):
            raise ValueError(f"rows[{index}].gated must be true or false")
        if not isinstance(row["options"], dict):
            raise ValueError(f"rows[{index}].options must be an object")
        if row["id"] in seen:
            raise ValueError(f"duplicate row id {row['id']}")
        if row["native"] not in table["natives"]:
            raise ValueError(f"row {row['id']} names an unknown native {row['native']}")
        check_data_keys(row, table.get("servers", {}))
        seen.add(row["id"])
    return table


def check_data_keys(row, servers):
    """The optional keys: provider and managed of a data row, ssh and cpus of an ssh row, and a corpus that may be null
    only on a row that runs against a server."""
    provider = row.get("provider")
    if provider is not None and provider not in PROVIDERS:
        raise ValueError(f"row {row['id']} names an unknown provider {provider}")
    if "ssh" in row and (row["ssh"] is not True or row["corpus"] is not None or "provider" in row or "managed" in row):
        raise ValueError(f"row {row['id']} is no ssh row: it needs ssh true and a null corpus, and neither provider nor managed")
    if "cpus" in row and (not is_ssh_row(row) or type(row["cpus"]) is not int or row["cpus"] not in (1, 2)):
        raise ValueError(f"row {row['id']} has cpus {row['cpus']!r}; only an ssh row takes it, as 1 or 2")
    if row["corpus"] is None and provider is None and not is_ssh_row(row):
        raise ValueError(f"row {row['id']} has no corpus and no provider")
    if "managed" in row and row["managed"] != "pending":
        raise ValueError(f"row {row['id']} has managed {row['managed']!r}; only \"pending\" is allowed")
    if provider not in (None, "sqlite") and not isinstance(servers.get(provider), str):
        raise ValueError(f"row {row['id']} names provider {provider}, which servers does not map")


def is_data_row(spec):
    return "provider" in spec or "managed" in spec


def is_ssh_row(spec):
    """A row whose two sides are SSH clients of the one server that SshServer runs."""
    return spec.get("ssh") is True


def is_encode(spec):
    """An encode row, such as encode or encode.progressive: its results carry bytesOut."""
    return spec["operation"] == "encode" or spec["operation"].startswith("encode.")


def is_pending(spec):
    return spec.get("managed") == "pending"


def is_server_row(spec):
    return spec.get("provider") not in (None, "sqlite")


def is_judged(spec):
    """A row that bounds and a verdict can be worked out for: a provider's, measured on both sides."""
    return "provider" in spec and not is_pending(spec)


def provider_of(row_id):
    """The provider a row id names, or None; a report's rows carry no provider key."""
    parts = row_id.split(".")
    return parts[1] if len(parts) > 2 and parts[0] == "data" and parts[1] in PROVIDERS else None


def is_cold(row_id):
    return row_id.endswith(f".{COLD_START}")


def read_rulings(path, table):
    """{row id: bar} of the owner's rulings, each a bar that replaces the one in the table; none without a path."""
    rulings = {}
    if path is None:
        return rulings
    data_rows = {row["id"] for row in table["rows"] if "provider" in row}
    with open(path, encoding="utf-8") as f:
        for number, text in enumerate(f, 1):
            line = text.rstrip("\n")
            if not line.strip() or line.startswith("#"):
                continue
            fields = line.split("\t")
            where = f"{os.path.basename(path)} line {number}"
            if len(fields) != 4 or not all(field.strip() for field in fields):
                raise ValueError(f"{where}: expected <row>, <bar>, <YYYY-MM-DD> and <words>, separated by tabs")
            row_id, bar, date, _ = fields
            if row_id not in data_rows:
                raise ValueError(f"{where}: {row_id} is not a data row of the table")
            if row_id in rulings:
                raise ValueError(f"{where}: a second ruling for {row_id}")
            if not re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}", date):
                raise ValueError(f"{where}: {date} is not YYYY-MM-DD")
            try:
                datetime.date.fromisoformat(date)
                rulings[row_id] = float(bar)
            except ValueError as e:
                raise ValueError(f"{where}: {e}") from None
            if not is_positive(rulings[row_id]):
                raise ValueError(f"{where}: the bar must be a number above zero")
    return rulings


def bounds(ratios):
    """(centre, low, high) of the rounds' ratios, each round one process of each side; None for a number of rounds
    without a t. They are worked out on logarithms, so that a ratio and its inverse are judged alike."""
    t = STUDENT_T.get(len(ratios))
    if t is None:
        return None
    logs = [math.log(ratio) for ratio in ratios]
    mean = statistics.fmean(logs)
    half = t * statistics.stdev(logs) / math.sqrt(len(logs))
    return math.exp(mean), math.exp(mean - half), math.exp(mean + half)


def verdict(round_ratios, bar):
    """The bounds and what they say about the bar; the verdict is None while five more rounds could decide."""
    out = {"centre": None, "low": None, "high": None, "rounds": len(round_ratios), "verdict": None}
    found = bounds(round_ratios)
    if found is None:
        return out
    out["centre"], out["low"], out["high"] = found
    if out["high"] <= bar:
        out["verdict"] = "within"
    elif out["low"] > bar:
        out["verdict"] = "over"
    elif len(round_ratios) == max(STUDENT_T):
        out["verdict"] = "undecided"
    return out


def has_settled(results):
    """Whether the reference had stopped getting faster by its last timed pass; None without its warm-up passes."""
    shares = []
    for result in results:
        warmup = result.get("warmupMs")
        if not warmup:
            return None
        shares.append(result["passesMs"][-1] / statistics.median(warmup[-SETTLED_WINDOW:]))
    return statistics.median(shares) >= SETTLED_SHARE if shares else None


def settling(warmup_ms, cpu_ms, trace_ms):
    """When the median of seven passes first comes within 15 % of the last ones, in seconds and CPU seconds."""
    tail_passes = warmup_ms[-max(10, len(warmup_ms) // 5):]
    first, final = statistics.median(warmup_ms[:STEP]), statistics.median(tail_passes)
    index = next(
        (i for i in range(len(warmup_ms)) if statistics.median(warmup_ms[i:i + SETTLED_WINDOW]) <= 1.15 * final),
        len(warmup_ms) - 1,
    )
    share = sum(warmup_ms[: index + 1]) / sum(warmup_ms)
    return {
        # The floor's clock runs through a pass's untimed set-up too, so the passes are laid over the whole trace.
        "seconds": share * max(trace_ms, sum(warmup_ms)) / 1000,
        "cpuSeconds": cpu_ms[index] / 1000,
        "settled": share <= 2 / 3,
        "firstMs": first,
        "finalMs": final,
    }


def kept_ratios(kept, asked):
    """The round ratios of a ledger line's row when that run counts, or None: a failed row, a run asked for another
    number of rounds than the verdict starts from, a reference that had not settled, or one whose floor was lower than
    today's proves nothing."""
    medians = kept.get("roundMedians")
    if not isinstance(medians, dict) or asked != STEP:
        return None
    warm = kept.get("settled") is True and is_number(kept.get("floorMs")) and kept["floorMs"] >= FLOOR_MS
    if not warm and not is_cold(kept["id"]):
        return None
    ratios = [m / n for m, n in zip(medians["managed"], medians["native"])]
    return ratios if len(ratios) in STUDENT_T else None


def judge_row(runs, bar, ruled):
    """(status, why) of one row from its kept runs at one commit, a list of (CPU model, round ratios) in the order they
    were measured, without ratios for a run that does not count. The first run that decides counts for its model; an
    undecided one says nothing."""
    if not runs:
        return "missing", "no kept line"
    decided = {}
    counted = []
    for cpu, ratios in runs:
        if ratios is None:
            continue
        result = verdict(ratios, bar)
        counted.append((cpu, result))
        if result["verdict"] in ("within", "over"):
            decided.setdefault(cpu, result)
    over = [f"over on {cpu}, {interval(result)}" for cpu, result in decided.items() if result["verdict"] == "over"]
    if over:
        return "missed", "; ".join(over)
    spent = len(runs) >= MAX_DISPATCHES
    if not decided:
        why = "undecided" if counted else "no run counts: unsettled, failed, no verdict, or a floor too low"
        return ("missed" if spent else "open"), f"{why}, {len(runs)} of {MAX_DISPATCHES} dispatches"
    shown = "; ".join(f"within on {cpu}, {interval(result)}" for cpu, result in decided.items())
    near = not ruled and counted[0][1]["high"] > NEAR_BAR * bar
    if not near or len(decided) > 1:
        return "met", shown
    if not spent:
        return "open", f"{shown}, above {NEAR_BAR:g} of the bar: needs a second CPU model"
    if len({cpu for cpu, _ in counted}) == 1:
        return "met", f"{shown}, the only CPU model in {len(runs)} dispatches"
    return "missed", f"{shown}, not on a second CPU model in {len(runs)} dispatches"


def interval(result):
    return f"{result['centre']:.2f} ({result['low']:.2f} to {result['high']:.2f})"


def judge_ledger(lines, table, rulings, provider=None):
    """[(row id, commit or None, status, why)] for the table's provider rows: each provider is judged at the newest
    commit it has kept lines of, on all of them together. The ledger is not in the order the runs were made."""
    ordered = sorted(lines, key=lambda line: str(line.get("startedUtc")))
    judged = []
    for name in PROVIDERS if provider is None else (provider,):
        own = [line for line in ordered if any(provider_of(row["id"]) == name for row in line["rows"])]
        newest = own[-1]["commit"] if own else None
        own = [line for line in own if line["commit"] == newest]
        for spec in table["rows"]:
            if spec.get("provider") != name:
                continue
            row_id = spec["id"]
            runs = [(line["cpu"], kept_ratios(row, line["protocol"]["rounds"]))
                    for line in own for row in line["rows"] if row["id"] == row_id]
            status, why = judge_row(runs, rulings.get(row_id, spec["bar"]), row_id in rulings)
            judged.append((row_id, newest, status, why))
    return judged


def met(args):
    """Prints every data row's standing in the ledger; 0 only when each is met."""
    try:
        table = load_table(args.table)
        rulings = read_rulings(args.rulings, table)
        with open(args.results, encoding="utf-8") as f:
            lines = [parse_json(text) for text in f if text.strip()]
        judged = judge_ledger(lines, table, rulings, args.provider)
    except (OSError, ValueError, KeyError, TypeError, AttributeError, ArithmeticError) as e:
        print(f"met: cannot read the ledger, the table or the rulings: {e!r}", file=sys.stderr)
        return 2
    for row_id, newest, status, why in judged:
        print(f"{status}: {row_id} at {newest[:9] if newest else 'no commit'}: {why}")
    return 0 if judged and all(status == "met" for _, _, status, _ in judged) else 1


def read_servers(path):
    with open(path, encoding="utf-8") as f:
        servers = parse_json(f.read())
    if not isinstance(servers, list) or not all(isinstance(entry, dict) and "id" in entry for entry in servers):
        raise ValueError("expected a list of servers with ids")
    return {entry["id"]: entry for entry in servers}


def write_connection(directory, provider, server):
    """Writes a provider's connection file, readable by its owner only; returns its path."""
    if server is None:
        content = {"provider": "sqlite", "path": SQLITE_PATH}
    else:
        content = {key: server[key] for key in ("id", "provider", "host", "port", "user", "password", "database")}
        content["provider"] = provider
        content["tls"] = "off"
    path = os.path.join(directory, f"connection-{provider}.json")
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        json.dump(content, f)
    return path


def seed(binary, connection, args):
    """Runs the reference tool's seed: (serverVersion, None), or (None, stderr lines) when it failed."""
    try:
        proc = subprocess.run([binary, "seed", connection], capture_output=True, text=True, timeout=args.timeout)
    except subprocess.TimeoutExpired as e:
        return None, [f"timed out after {args.timeout:g} s", *tail(as_text(e.stderr))]
    except OSError as e:
        return None, [f"could not start: {e}"]
    try:
        result = parse_json(proc.stdout.strip())
    except ValueError:
        result = None
    if proc.returncode != 0 or not isinstance(result, dict) or not isinstance(result.get("serverVersion"), str):
        return None, tail(proc.stderr)
    return result["serverVersion"], None


def select_rows(table_ids, spec):
    """The ids --rows names, in its order: exact ids or *-suffixed prefixes; empty or absent selects every row."""
    if not spec:
        return list(table_ids)
    selected = []
    for item in spec.split(","):
        if item.endswith("*"):
            matches = [row_id for row_id in table_ids if row_id.startswith(item[:-1])]
        else:
            matches = [row_id for row_id in table_ids if row_id == item]
        if not matches:
            raise BadArguments(f"unknown row {item}")
        selected += [row_id for row_id in matches if row_id not in selected]
    return selected


def plan_lines(table, selected):
    rows = [row for row in table["rows"] if row["id"] in selected]
    corpora = sorted({row["corpus"] for row in rows if row["corpus"] is not None})
    servers = table.get("servers", {})
    services = sorted({servers[row["provider"]] for row in rows if row.get("provider") in servers})
    return [f"corpora: {' '.join(corpora)}", f"services: {' '.join(services)}"]


def check_time(specs, args):
    """Refuses a measurement whose first rounds cannot end within --minutes, which stops only the rounds after them."""
    steady = sum("provider" in spec and spec["operation"] != COLD_START for spec in specs)
    warmup = steady * args.rounds * args.floor / 60_000
    if args.mode == "measure" and args.minutes is not None and steady and warmup >= args.minutes:
        raise BadArguments(f"{args.rounds} rounds of {steady} data rows warm their reference up for {warmup:.0f} minutes, and "
                           f"--minutes is {args.minutes:g}: select the rows of one provider at a time, such as data.postgres.*")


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
        register = parse_json(f.read())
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
            pins = {entry["name"]: entry for entry in parse_json(f.read())["files"]}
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
                proc = run_session(["bash", "-c", command], BUILD_TIMEOUT, cwd=ROOT)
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


def run_session(command, timeout, cwd=None):
    """subprocess.run for a program that starts programs of its own: it gets a session, and one that is not done in time,
    or whose caller is interrupted, gets SIGTERM, on which it ends what it started, and then SIGKILL with all its group."""
    with tempfile.TemporaryFile("w+", encoding="utf-8", errors="replace") as out, \
            tempfile.TemporaryFile("w+", encoding="utf-8", errors="replace") as err:

        def text(stream):
            stream.seek(0)
            return stream.read()

        proc = subprocess.Popen(command, cwd=cwd, stdin=subprocess.DEVNULL, stdout=out, stderr=err, start_new_session=True)
        try:
            proc.wait(timeout)
        except subprocess.TimeoutExpired:
            end_session(proc)
            raise subprocess.TimeoutExpired(command, timeout, stderr=text(err)) from None
        finally:
            end_session(proc)
        return subprocess.CompletedProcess(command, proc.returncode, text(out), text(err))


def end_session(proc):
    """Ends what is left of a session; nothing when it ended by itself."""
    try:
        if proc.poll() is None:
            signal_group(proc, signal.SIGTERM)
            proc.wait(SESSION_GRACE)
    except subprocess.TimeoutExpired:
        pass
    finally:
        signal_group(proc, signal.SIGKILL)
        proc.wait()


def signal_group(proc, number):
    try:
        os.killpg(proc.pid, number)
    except (ProcessLookupError, PermissionError):
        pass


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
    """Prints a warning when the one-minute load after the rows is above LOAD_LIMIT; never fails the run. Not for data
    rows, whose database server is itself part of the load."""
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


def parse_json(text):
    try:
        return json.loads(text)
    except RecursionError:
        raise ValueError("JSON nested too deeply") from None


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
    warmup = ["--warmup", str(args.warmup)]
    common = ["--passes", str(args.passes), "--options", options, *row["inputs"]]
    if side == "managed":
        return [args.managed, "run", spec["id"], *warmup, *common]
    if "provider" in spec:
        warmup += ["--floor", str(warmup_floor(spec, args))]
    return [natives[spec["native"]], spec["operation"], *warmup, *common]


def warmup_floor(spec, args):
    """The reference's least warm-up in ms; a cold start is meant to be cold."""
    return 0 if spec["operation"] == COLD_START else args.floor


def pinned_cpus(spec, cpu):
    """The CPUs of a side, as taskset takes them: cpu, or on a row with cpus so many of the highest of the mask."""
    if "cpus" not in spec:
        return str(cpu)
    return ",".join(str(number) for number in sorted(os.sched_getaffinity(0))[-spec["cpus"]:])


def run_side(row, side, natives, cpu, args):
    """One process of one side on its CPUs: (result, stderr lines, None), or (None, lines, message) when it failed."""
    if row["spec"]["operation"] == COLD_START:
        return cold_start(row, side, natives, cpu, args)
    command = ["taskset", "-c", pinned_cpus(row["spec"], cpu), *side_command(row, side, natives, args)]
    timeout = args.timeout
    if side == "native" and "provider" in row["spec"]:
        timeout += args.floor / 1000
    try:
        if is_ssh_row(row["spec"]):
            proc = run_session(command, timeout)
        else:
            proc = subprocess.run(command, capture_output=True, text=True, timeout=timeout)
    except subprocess.TimeoutExpired as e:
        # TimeoutExpired can carry bytes even under text=True.
        return None, tail(as_text(e.stderr)), f"{side} process timed out after {timeout:g} s"
    except OSError as e:
        return None, [], f"{side} process could not start: {e}"
    lines = tail(proc.stderr)
    if proc.returncode != 0:
        return None, lines, f"{side} process exited {proc.returncode}"
    result, lines, message = check_result(row, side, proc.stdout, lines, args.passes)
    if message is None and side == "native" and "provider" in row["spec"]:
        floor = result.get("floorMs")
        if is_number(floor) and floor < args.floor:
            return None, lines, f"native warmed up for a floor of {floor:g} ms, not {args.floor}"
    return result, lines, message


def check_result(row, side, stdout, lines, expected_passes):
    """(result, lines, None), or (None, lines, message) when the result is refused; a cold-start child reports no
    passes of its own."""
    try:
        result = parse_json(stdout.strip())
    except ValueError:
        result = None
    if not isinstance(result, dict):
        return None, lines, f"{side} printed no single JSON object"
    message = result_problem(row, side, result, expected_passes)
    return (None, lines, message) if message is not None else (result, lines, None)


def result_problem(row, side, result, passes):
    """Why one side's JSON result is unusable, or None."""
    spec = row["spec"]
    times = result.get("passesMs")
    if not isinstance(times, list) or len(times) != passes or not all(is_positive(v) for v in times):
        if passes == 0:
            return f"{side} returned an invalid passesMs: a cold-start child reports an empty list"
        return f"{side} returned an invalid passesMs: expected {passes} positive values"
    if is_data_row(spec):
        alloc = result.get("allocBytesPerOp")
        if spec["operation"] == COLD_START:
            if alloc is not None:
                return f"{side} returned an allocBytesPerOp for a cold start, which has none"
        elif not is_allocation(alloc):
            return f"{side} returned an invalid allocBytesPerOp: expected a number of bytes"
    if is_ssh_row(spec) and side == "managed" and not is_allocation(result.get("allocBytesPerOp")):
        return f"{side} returned an invalid allocBytesPerOp: expected a number of bytes"
    if side == "native" and "provider" in spec:
        warmup = result.get("warmupMs")
        if warmup is not None and not (isinstance(warmup, list) and all(is_positive(v) for v in warmup)):
            return f"{side} returned an invalid warmupMs: expected positive values"
    if is_encode(spec):
        # One size per input the operation encodes, which may be a subset (the JPEG rows encode the sequential files);
        # sizes_problem requires both sides to report the same number.
        sizes = result.get("bytesOut")
        count = len(row["inputs"])
        if not isinstance(sizes, list) or not 1 <= len(sizes) <= count or not all(is_positive(v) for v in sizes):
            return f"{side} returned an invalid bytesOut: expected 1 to {count} positive sizes"
    if not isinstance(result.get("checksum"), str):
        return f"{side} returned no checksum"
    if side == "managed" and result.get("aot") is not True and not row.get("jitAllowed"):
        return "not a NativeAOT build"
    if result.get("side") != side:
        return f"{side} result names side {result.get('side')!r}"
    # A provider row's reference tool runs every provider's rows, so it names the provider too: data.<provider>.<op>,
    # which is the row id.
    by_id = side == "managed" or spec.get("provider") is not None
    expected = spec["id"] if by_id else f"{spec['native']}.{spec['operation']}"
    if result.get("row") != expected:
        return f"{side} result names row {result.get('row')!r}, not {expected}"
    return None


def cold_start(row, side, natives, cpu, args):
    """Times --warmup untimed and --passes timed launches of a child from Popen to its first-row line."""
    launch_args = argparse.Namespace(**dict(vars(args), warmup=0, passes=1))
    command = ["taskset", "-c", str(cpu), *side_command(row, side, natives, launch_args)]
    times = []
    result = None
    lines = []
    for number in range(args.warmup + args.passes):
        elapsed, stdout, lines, failure = launch(command, side, args.timeout)
        if failure is not None:
            message, lines = failure
            return None, lines, message
        first = result
        result, lines, message = check_result(row, side, stdout, lines, 0)
        if message is not None:
            return None, lines, message
        if first is not None and result["checksum"] != first["checksum"]:
            return None, lines, f"{side} checksums differ between launches: {first['checksum']}, {result['checksum']}"
        if number >= args.warmup:
            times.append(elapsed)
    result["passesMs"] = times
    return result, lines, None


def launch(command, side, timeout):
    """One launch in its own session: (ms to first-row, the rest of stdout, stderr lines, None), or a failure; the
    session's group is killed after every launch, so a descendant that outlives the child does not survive it."""
    deadline = time.monotonic() + timeout
    with tempfile.TemporaryFile("w+", encoding="utf-8") as err:

        def stderr_lines():
            err.seek(0)
            return tail(err.read())

        def failed(message):
            return None, None, None, (message, stderr_lines())

        start = time.perf_counter()
        try:
            # Unbuffered bytes: a buffered readline can read past first-row and take the result line with it, which
            # communicate() then never sees, since it reads the pipe itself.
            proc = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=err, bufsize=0, start_new_session=True)
        except OSError as e:
            return None, None, None, (f"{side} process could not start: {e}", [])
        try:
            first = []
            reader = threading.Thread(target=lambda: first.append(proc.stdout.readline()), daemon=True)
            reader.start()
            reader.join(max(0.0, deadline - time.monotonic()))
            elapsed = (time.perf_counter() - start) * 1000
            if reader.is_alive():
                return failed(f"{side} process timed out after {timeout:g} s")
            line = first[0].decode("utf-8", "replace")
            if line.rstrip("\n") != "first-row":
                return failed(f"{side} printed {line.strip() or 'nothing'} before first-row")
            try:
                rest, _ = proc.communicate(timeout=max(0.0, deadline - time.monotonic()))
            except subprocess.TimeoutExpired:
                return failed(f"{side} process timed out after {timeout:g} s")
            if proc.returncode != 0:
                return failed(f"{side} process exited {proc.returncode}")
            return elapsed, rest.decode("utf-8", "replace"), stderr_lines(), None
        finally:
            try:
                os.killpg(proc.pid, signal.SIGKILL)
            except (ProcessLookupError, PermissionError):
                pass
            proc.wait()
            proc.stdout.close()


def checksum_problem(row, side, checksum):
    """The error for a result whose checksum differs from its side's round one or, on an exact row, from the other
    side's, or None. Each side checksums the output of its own last timed pass."""
    results = row["results"]
    own = results[side][0]["checksum"]
    if checksum != own:
        return f"{side} checksums differ between rounds 1 and {len(results[side])}: {own}, {checksum}"
    if row["spec"]["compare"] != "exact" or not results["managed"] or not results["native"]:
        return None
    managed, native = results["managed"][0]["checksum"], results["native"][0]["checksum"]
    if managed != native:
        return f"checksum mismatch: managed {managed}, native {native}"
    return None


def sizes_problem(results, side):
    """The error for an encode result whose bytesOut differs from its side's round one, or from the other side's in
    length, or None."""
    first, last = results[side][0]["bytesOut"], results[side][-1]["bytesOut"]
    if len(first) != len(last):
        return f"{side} bytesOut counts differ between rounds: {len(first)}, {len(last)}"
    for index, (a, b) in enumerate(zip(first, last)):
        if a != b:
            return f"{side} bytesOut differs between rounds for input {index}: {a}, {b}"
    if results["managed"] and results["native"]:
        managed, native = len(results["managed"][0]["bytesOut"]), len(results["native"][0]["bytesOut"])
        if managed != native:
            return f"bytesOut counts differ: managed {managed}, native {native}"
    return None


def measure(row, natives, cpu, args, toolchain):
    """Runs the row's first --rounds rounds; stops at the row's first failure."""
    for number in range(1, args.rounds + 1):
        if not run_round(row, number, natives, cpu, args, toolchain):
            return


def run_round(row, number, natives, cpu, args, toolchain):
    """One process of each side, managed first in odd rounds; False when the row failed."""
    results = row["results"]
    key = row["spec"]["native"]
    pending = is_pending(row["spec"])
    for side in ("managed", "native") if number % 2 == 1 else ("native", "managed"):
        if pending and side == "managed":
            continue
        result, lines, message = run_side(row, side, natives, cpu, args)
        if number == 1:
            row["stderr"][side] = lines
        if message is not None:
            fail_row(row, side, message, lines)
            return False
        results[side].append(result)
        if side == "managed" and toolchain["runtime"] is None:
            toolchain["runtime"] = result.get("runtime")
            toolchain["aot"] = result.get("aot")
            toolchain["simd"] = result.get("simd")
        if side == "native" and key not in toolchain["natives"]:
            if is_data_row(row["spec"]):
                toolchain["natives"][key] = {"runtime": result.get("runtime"), "versions": result.get("versions")}
            else:
                toolchain["natives"][key] = {"library": result.get("library"), "zlib": result.get("zlib")}
        problem = checksum_problem(row, side, result["checksum"])
        if problem is not None:
            fail_row(row, "checksum", problem)
            return False
        if is_encode(row["spec"]):
            problem = sizes_problem(results, side)
            if problem is not None:
                fail_row(row, "bytesOut", problem)
                return False
    return True


def add_rounds(rows, natives, cpu, args, toolchain, deadline, save):
    """Five more rounds at a time for the data rows whose bounds do not decide yet, up to --max-rounds; no round
    starts after the deadline. Leaves a reason in each row that stays undecided."""
    def undecided():
        return [row for row in rows if row["error"] is None and "reason" not in row and is_judged(row["spec"])
                and verdict(round_ratios(row), row["spec"]["bar"])["verdict"] in (None, "undecided")]

    if args.rounds != STEP:
        return
    for done in range(STEP, args.max_rounds, STEP):
        for row in undecided():
            for number in range(done + 1, done + STEP + 1):
                if deadline is not None and time.monotonic() >= deadline:
                    # Bounds exist for whole steps only.
                    for side in row["results"].values():
                        del side[done:]
                    row["reason"] = f"no round starts after {args.minutes:g} minutes"
                    break
                if not run_round(row, number, natives, cpu, args, toolchain):
                    break
            save()
    for row in undecided():
        row["reason"] = f"{args.max_rounds} rounds"


def round_medians(results):
    return {side: [float(statistics.median(r["passesMs"])) for r in results[side]] for side in ("managed", "native")}


def round_ratios(row):
    medians = round_medians(row["results"])
    return [m / n for m, n in zip(medians["managed"], medians["native"])]


def check_encodes(table, rows):
    """An encode row of a lossless native must reproduce the pixels its corpus's decode row checksummed."""
    decoded = {}
    for row in rows:
        if row["spec"]["operation"] == "decode" and row["error"] is None:
            decoded[row["spec"]["corpus"]] = row["results"]["managed"][0]["checksum"]
    for row in rows:
        spec = row["spec"]
        if not is_encode(spec) or row["error"] is not None or spec["corpus"] not in decoded:
            continue
        if table["natives"][spec["native"]].get("lossy", False):
            continue
        # Such a row checksums its encoded bytes on both sides, which no decode row's pixels can equal.
        if spec["options"].get("checksum") == "bytes":
            continue
        checksum = row["results"]["managed"][0]["checksum"]
        if checksum != decoded[spec["corpus"]]:
            fail_row(row, "checksum", f"encode checksum {checksum} differs from the decode checksum {decoded[spec['corpus']]}")


def report_row(row):
    spec = row["spec"]
    results = row["results"]
    passes = {side: [r["passesMs"] for r in results[side]] for side in ("managed", "native")}
    encode = is_encode(spec)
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
    if row["error"] is None and is_pending(spec):
        out["nativeMs"] = float(statistics.median([v for p in passes["native"] for v in p]))
    elif row["error"] is None:
        managed = float(statistics.median([v for p in passes["managed"] for v in p]))
        native = float(statistics.median([v for p in passes["native"] for v in p]))
        rounds = [statistics.median(m) / statistics.median(n) for m, n in zip(passes["managed"], passes["native"])]
        out["managedMs"] = managed
        out["nativeMs"] = native
        out["ratio"] = managed / native
        out["spread"] = [min(rounds), max(rounds)]
        out["overBar"] = spec["bar"] is not None and out["ratio"] > spec["bar"]
        if encode:
            out["sizeRatio"] = sum(bytes_out["managed"]) / sum(bytes_out["native"])
    if is_data_row(spec):
        out["pending"] = is_pending(spec)
        out["allocBytesPerOp"] = {side: median_alloc(results[side]) for side in ("managed", "native")}
    if is_ssh_row(spec):
        # The reference is another program: there is nothing in it to count.
        out["allocBytesPerOp"] = {"managed": median_alloc(results["managed"]), "native": None}
        out["cpuSecondsPerPass"] = {side: median_of(results[side], "cpuSecondsPerPass") for side in ("managed", "native")}
        out["mibPerSecond"] = rates(out, median_of(results["native"], "bytesPerPass"))
    if "cpus" in spec:
        out["cpus"] = spec["cpus"]
    if "provider" in spec:
        out.update(data_fields(row))
    return out


def rates(out, size):
    """MiB a second of both sides, or None on a row that moves no data or has failed."""
    if size is None or out["managedMs"] is None:
        return None
    return {side: size / (1 << 20) / (out[key] / 1000) for side, key in (("managed", "managedMs"), ("native", "nativeMs"))}


def add_ratios_without_connect(rows, reported):
    """Gives each SFTP row (managed - c_m) / (native - c_n), where c is what one connect took in this run, and whether the row
    has missed its bar: by its own ratio or by this one, for a fast connect hides a slow transfer."""
    connect = next((out for out in reported if out["id"] == CONNECT_ROW and out["error"] is None), None)
    count = next((row["spec"]["options"]["connections"] for row in rows if row["id"] == CONNECT_ROW), None)
    for row, out in zip(rows, reported):
        if not is_ssh_row(row["spec"]) or not row["spec"]["operation"].startswith("sftp-"):
            continue
        ratio = None
        if connect is not None and out["error"] is None:
            managed, native = (out[key] - connect[key] / count for key in ("managedMs", "nativeMs"))
            if managed > 0 and native > 0:
                ratio = managed / native
        out["ratioWithoutConnect"] = ratio
        out["missed"] = bool(out["overBar"]) or (ratio is not None and out["bar"] is not None and ratio > out["bar"])


def data_fields(row):
    """The report's further keys of a provider's row: how warm its reference was, its rounds and the verdict."""
    spec, results = row["spec"], row["results"]
    cold = spec["operation"] == COLD_START
    floors = [r.get("floorMs") for r in results["native"]]
    judged = verdict(round_ratios(row) if row["judged"] and row["error"] is None else [], spec["bar"])
    judged["rounds"] = len(results["native"])
    reason = row.get("reason")
    if reason is not None:
        judged["verdict"] = "undecided"
    return {
        "floorMs": min(floors) if not cold and floors and all(is_number(v) for v in floors) else None,
        "settled": None if cold else has_settled(results["native"]),
        "roundMedians": round_medians(results),
        **judged,
        "reason": reason,
    }


def median_alloc(results):
    return median_of(results, "allocBytesPerOp")


def median_of(results, key):
    values = [r.get(key) for r in results]
    if not values or not all(is_number(v) for v in values):
        return None
    return statistics.median(values)


def is_allocation(value):
    return is_number(value) and (value == 0 or is_positive(value))


def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)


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


def bar_text(bar):
    """One decimal where that is exact and two where it is not; - for a row without a bar."""
    if bar is None:
        return "-"
    return f"{bar:.1f}" if round(bar, 1) == bar else f"{bar:.2f}"


def summary_lines(report):
    if report["errors"]:
        lines = ["Harness errors: " + "; ".join(report["errors"])]
        if report["host"]:
            lines += ["", host_line(report)]
        return lines
    judged = [row for row in report["rows"] if "verdict" in row]
    lines = []
    if judged:
        lines += data_summary_lines(judged)
    if judged and len(judged) < len(report["rows"]):
        lines.append("")
    if len(judged) < len(report["rows"]) or not judged:
        lines += [
            "| Row | Managed ms | Native ms | Ratio | Spread | Size ratio | Bar | Gated |",
            "|---|---|---|---|---|---|---|---|",
        ]
    for row in report["rows"]:
        if "verdict" in row:
            continue
        gated = "yes" if row["gated"] else "no"
        if row["error"] is not None:
            lines.append(f"| {row['id']} | error: {row['error'].splitlines()[0]} | | | | | {bar_text(row['bar'])} | {gated} |")
            continue
        if row.get("pending"):
            lines.append(f"| {row['id']} | - | {row['nativeMs']:.2f} | pending | - | - | {bar_text(row['bar'])} | {gated} |")
            continue
        ratio = f"{row['ratio']:.2f}"
        if row["overBar"]:
            ratio += f", over {bar_text(row['bar'])}x ({'gated' if row['gated'] else 'not gated'})"
        low, high = row["spread"]
        size = "-" if row["sizeRatio"] is None else f"{row['sizeRatio']:.2f}"
        lines.append(
            f"| {row['id']} | {row['managedMs']:.2f} | {row['nativeMs']:.2f} | {ratio} | {low:.2f}–{high:.2f} | {size} "
            f"| {bar_text(row['bar'])} | {gated} |"
        )
    details = [remote_line(row) for row in report["rows"] if "cpuSecondsPerPass" in row and row["error"] is None]
    if details:
        lines += ["", *details]
    lines += ["", f"Managed build: {report['build']}", "", host_line(report)]
    return lines


def remote_line(row):
    """What the table has no column for: the cost of both sides, and what the ratio of a remote row hides."""

    def both(values, form):
        return " against ".join("unknown" if value is None else format(value, form) for value in values.values())

    cpu = both(row["cpuSecondsPerPass"], ".3f").replace(" against", " s a pass against", 1)
    parts = [f"CPU {cpu}", f"{row['allocBytesPerOp']['managed']:.0f} bytes allocated a unit"]
    if row["mibPerSecond"] is not None:
        parts.append(both(row["mibPerSecond"], ".0f").replace(" against", " MiB/s against", 1))
    if "ratioWithoutConnect" in row:
        ratio, bar = row["ratioWithoutConnect"], row["bar"]
        text = f"no ratio without the connect, which takes a {CONNECT_ROW} that passed" if ratio is None else (
            f"without the connect {ratio:.2f}" + (f", over {bar_text(bar)}x" if bar is not None and ratio > bar else ""))
        parts.append(text + (": missed" if row["missed"] else ""))
    if row["bar"] is not None and row["spread"][0] <= row["bar"] < row["spread"][1]:
        parts.append("the spread straddles the bar: run it once more")
    return f"- {row['id']}: " + "; ".join(parts)


def data_summary_lines(rows):
    lines = [
        "| Row | Managed ms | Native ms | Ratio | Centre and bounds | Rounds | Bar | Verdict | Gated |",
        "|---|---|---|---|---|---|---|---|---|",
    ]
    for row in rows:
        ending = f"| {row['bar']:.2f} | {{}} | {'yes' if row['gated'] else 'no'} |"
        if row["error"] is not None:
            lines.append(f"| {row['id']} | - | - | - | - | {row['rounds']} "
                         + ending.format(f"error: {row['error'].splitlines()[0]}"))
            continue
        said = "pending" if row["pending"] else row["verdict"] or "no verdict"
        if row["reason"] is not None:
            said += f": {row['reason']}"
        if row["settled"] is False:
            said += ", the reference had not settled"
        elif row["settled"] is None and not is_cold(row["id"]):
            said += ", the reference named no warm-up passes"
        if row["floorMs"] is not None and row["floorMs"] < FLOOR_MS:
            said += f", not counted: a floor of {row['floorMs']} ms, under {FLOOR_MS}"
        managed = "-" if row["managedMs"] is None else f"{row['managedMs']:.2f}"
        ratio = "-" if row["ratio"] is None else f"{row['ratio']:.2f}"
        shown = "-" if row["centre"] is None else interval(row)
        lines.append(f"| {row['id']} | {managed} | {row['nativeMs']:.2f} | {ratio} | {shown} | {row['rounds']} "
                     + ending.format(said))
    return lines


def ledger_line(report):
    """The ledger line of a report; raises KeyError, TypeError or AttributeError when the report lacks a key."""
    host, toolchain = report["host"], report["toolchain"]
    line = {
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
        "rows": [ledger_row(row) for row in report["rows"]],
    }
    if "servers" in host:
        line["servers"] = host["servers"]
    return line


def ledger(report_path, results_path):
    try:
        with open(report_path, encoding="utf-8") as f:
            report = parse_json(f.read())
        errors = list(report["errors"])
        has_data = "complete" in report or any(provider_of(row["id"]) is not None for row in report["rows"])
        row_checks = [
            (row["id"], row["error"], [] if row.get("pending") else [k for k in NON_PENDING if row[k] is None])
            for row in report["rows"]
        ]
        line = ledger_line(report)
        build = report.get("build")
    except OSError as e:
        return f"cannot read the report: {e}"
    except ValueError as e:
        return f"cannot read the report: not JSON: {e}"
    except (KeyError, TypeError, AttributeError) as e:
        return f"cannot read the report: missing or malformed {e}"
    if errors:
        return "the report has errors"
    if build != BUILDS[0]:
        return f"build {build!r} is not {BUILDS[0]}"
    if has_data and report.get("complete") is not True:
        return "the report is not complete: the run was cut off, or it is older than the mark"
    for row_id, error, nulls in row_checks:
        if error is not None:
            # The other data rows' verdicts count for their CPU model, so the run is kept with the failed row in it.
            if provider_of(row_id) is not None:
                continue
            return f"row {row_id} has an error"
        if nulls:
            return f"row {row_id} is not pending but has a null {nulls[0]}"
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
                kept = parse_json(text)
            except ValueError:
                kept = None
            if not isinstance(kept, dict):
                return f"{os.path.basename(results_path)} line {number} is corrupt"
            if kept.get("runId") == line["runId"] and (kept.get("runAttempt") or 1) == attempt:
                return f"run {line['runId']} attempt {attempt} is already in the ledger"
    with open(results_path, "a", encoding="utf-8") as f:
        f.write(json.dumps(line, separators=(",", ":")) + "\n")
    return None


def ledger_row(row):
    out = {key: row[key] for key in ("id", "managedMs", "nativeMs", "ratio", "spread", "sizeRatio", "nativeSettings")}
    for key in ("pending", "allocBytesPerOp", "cpus", "cpuSecondsPerPass", "mibPerSecond", "ratioWithoutConnect", *DATA_ROW_KEYS):
        if key in row:
            out[key] = row[key]
    if row["error"] is not None:
        out.update(error=row["error"].splitlines()[0], roundMedians=None)
    return out


def write_report(path, report):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)
        f.write("\n")


def new_report(args, system, cpuinfo):
    return {
        "schemaVersion": 1,
        "build": args.build,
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


def prepare(args, report, system, cpuinfo):
    """(table, the selected rows' specs, servers by id), or None with the reasons in the report's errors; a ruled
    row's spec carries its ruling as its bar."""
    errors = report["errors"]
    if system != "Linux":
        errors.append(f"host system {system} is not Linux: the harness pins a CPU with taskset and reads /proc")
        return None
    try:
        table = load_table(args.table)
    except (OSError, ValueError) as e:
        errors.append(f"cannot read the table: {e}")
        return None
    table_ids = [row["id"] for row in table["rows"]]
    selected = select_rows(table_ids, args.rows)
    missing = missing_v3_flags(cpuinfo)
    if missing:
        errors.append(f"host lacks x86-64-v3 CPU flags: {', '.join(missing)}")
        return None
    if args.mode == "measure":
        listing = check_listing(args, table, table_ids)
        if isinstance(listing, str):
            errors.append(listing)
            return None
        errors += listing
    try:
        rulings = read_rulings(args.rulings, table)
    except (OSError, ValueError) as e:
        errors.append(f"cannot read the rulings: {e}")
        return None
    specs = [dict(spec, bar=rulings.get(spec["id"], spec["bar"])) for spec in table["rows"] if spec["id"] in selected]
    if args.mode == "settle":
        specs = [spec for spec in specs if "provider" in spec and spec["operation"] != COLD_START]
    elif args.mode == "compare":
        specs = [spec for spec in specs if is_judged(spec)]
    if not specs and args.mode != "measure":
        raise BadArguments(f"--mode {args.mode} has no data row to run among the selected ones")
    servers = {}
    server_rows = [spec["id"] for spec in specs if is_server_row(spec)]
    if server_rows and not args.servers:
        errors += [f"no --servers for server row {row_id}" for row_id in server_rows]
    elif server_rows:
        try:
            servers = read_servers(args.servers)
        except (OSError, ValueError) as e:
            errors.append(f"cannot read the servers file: {e}")
        else:
            for spec in specs:
                service = table["servers"].get(spec.get("provider"))
                if is_server_row(spec) and service not in servers:
                    errors.append(f"the servers file has no server {service} for row {spec['id']}")
    return None if errors else (table, specs, servers)


def check_listing(args, table, table_ids):
    """The rows on which the table and darkraise-bench's own list disagree, or the message of a failed list."""
    try:
        proc = subprocess.run([args.managed, "list"], capture_output=True, text=True, timeout=args.timeout)
    except (OSError, subprocess.TimeoutExpired) as e:
        return f"darkraise-bench list failed: {e}"
    if proc.returncode != 0:
        return f"darkraise-bench list failed: exit {proc.returncode}"
    problems = []
    listed = [line.strip() for line in proc.stdout.splitlines() if line.strip()]
    for spec in table["rows"]:
        if is_pending(spec):
            if spec["id"] in listed:
                problems.append(f"row {spec['id']} is pending but darkraise-bench lists it")
        elif spec["id"] not in listed:
            problems.append(f"row {spec['id']} is in the table but darkraise-bench does not list it")
    for row_id in listed:
        if row_id not in table_ids:
            problems.append(f"row {row_id} is listed by darkraise-bench but not in the table")
    return problems


def new_row(spec, args):
    return {
        "id": spec["id"],
        "error": None,
        "spec": spec,
        "judged": is_judged(spec) and args.rounds == STEP,
        "results": {"managed": [], "native": []},
        "stderr": {"managed": [], "native": []},
    }


@contextlib.contextmanager
def natives_and_databases(table, rows, servers, args, report):
    """Builds the native tools; yields them with a function that seeds a row's database once per provider, or starts the SSH
    server for an ssh row, names it as the row's input and says whether the row can run. The SQLite file and the server go at
    the end."""
    seeded = {}
    try:
        with tempfile.TemporaryDirectory() as build_dir, SshServer(build_dir, report) as ssh:
            natives = build_natives(table, rows, build_dir)
            if any(is_data_row(row["spec"]) or is_ssh_row(row["spec"]) for row in rows):
                report["host"]["servers"] = []

            def ready(row):
                provider = row["spec"].get("provider")
                if row["error"] is None and provider is not None:
                    if provider not in seeded:
                        seeded[provider] = seed_provider(table, provider, servers, natives[row["spec"]["native"]],
                                                         build_dir, args, report)
                    connection, failure = seeded[provider]
                    if failure is not None:
                        fail_row(row, "seed", f"seed failed for {provider}", failure)
                    else:
                        row["inputs"] = [connection]
                if row["error"] is None and is_ssh_row(row["spec"]):
                    connection, failure = ssh.connection(natives[row["spec"]["native"]])
                    if failure is not None:
                        fail_row(row, "server", *failure)
                    else:
                        row["inputs"] = [connection]
                return row["error"] is None

            yield natives, ready
    finally:
        if os.path.exists(SQLITE_PATH):
            os.remove(SQLITE_PATH)


def run(args):
    deadline = None if args.minutes is None else time.monotonic() + args.minutes * 60
    system = platform.system()
    cpuinfo = cpuinfo_path()
    report = new_report(args, system, cpuinfo)
    try:
        prepared = prepare(args, report, system, cpuinfo)
    except BadArguments as e:
        print(e, file=sys.stderr)
        return 2
    if args.mode == "settle":
        return settle(args, report, prepared)
    if args.mode == "compare":
        return compare(args, report, prepared)
    if prepared is None:
        return finish(args, report)
    table, specs, servers = prepared
    has_data = any("provider" in spec for spec in specs)
    if has_data:
        report["complete"] = False

    rows = []
    for spec in specs:
        row = new_row(spec, args)
        rows.append(row)
        if spec["compare"] not in COMPARE_MODES:
            fail_row(row, "table", f"compare mode {spec['compare']} is not implemented")
            continue
        if "provider" in spec or is_ssh_row(spec):
            continue
        inputs, message = resolve_corpus(args.assets_root, spec["corpus"])
        if message is not None:
            fail_row(row, "inputs", message)
            continue
        row["inputs"] = inputs

    def save(count=len(rows)):
        write_report(args.out, dict(report, rows=[report_row(done) for done in rows[:count]]))

    cpu, toolchain = report["host"]["pinnedCpu"], report["toolchain"]
    with natives_and_databases(table, rows, servers, args, report) as (natives, ready):
        for number, row in enumerate(rows, 1):
            if ready(row):
                measure(row, natives, cpu, args, toolchain)
            save(number)
        add_rounds(rows, natives, cpu, args, toolchain, deadline, save)
    check_encodes(table, rows)
    report["host"]["loadavgAfter"] = loadavg()
    if has_data:
        report["complete"] = True
    else:
        load_warning(report["host"]["loadavgAfter"])
    report["rows"] = [report_row(row) for row in rows]
    add_ratios_without_connect(rows, report["rows"])
    return finish(args, report)


class SshServer:
    """The server of the ssh rows. The reference tool starts it before the first of them that gets so far, once, and stops
    it on the way out, before the build directory goes, which holds the tool and what it knows of the server."""

    def __init__(self, directory, report):
        self.directory, self.report = directory, report
        self.binary = self.answer = self.previous_handler = None

    def __enter__(self):
        # A SIGTERM leaves through __exit__ too, so that neither a build nor the server outlives the script.
        self.previous_handler = signal.signal(signal.SIGTERM, lambda *_: sys.exit(128 + signal.SIGTERM)) or signal.SIG_DFL
        return self

    def connection(self, binary):
        """(connection path, None), or (None, (message, stderr lines)) when the server did not start or has ended since; from
        then on the answer stays that one."""
        if self.answer is None:
            self.binary = binary
            path, failure = self.start()
            self.answer = path, None if failure is None else ("the SSH server did not start", failure)
        elif self.answer[1] is None:
            _, failure = self.call("check")
            if failure is not None:
                self.answer = None, ("the SSH server has ended", failure)
        return self.answer

    def start(self):
        stdout, failure = self.call("serve")
        if failure is not None:
            return None, failure
        try:
            started = parse_json(stdout.strip())
        except ValueError:
            started = None
        keys = ("serverVersion", "address", "cpuset")
        if not isinstance(started, dict) or not all(isinstance(started.get(key), str) for key in keys):
            return None, [f"serve printed no {', '.join(keys)}"]
        path = os.path.join(self.directory, "ssh-connection.json")
        if not os.path.isfile(path):
            return None, ["serve wrote no ssh-connection.json"]
        self.report["host"]["servers"].append(
            {"id": "openssh", "version": started["serverVersion"], "address": started["address"], "cpuset": started["cpuset"]}
        )
        return path, None

    def call(self, verb):
        """(stdout, None), or (None, stderr lines) when the tool failed."""
        try:
            proc = run_session([self.binary, verb, self.directory], SSH_SERVER_TIMEOUT)
        except subprocess.TimeoutExpired as e:
            return None, [f"{verb} timed out after {SSH_SERVER_TIMEOUT} s", *tail(as_text(e.stderr))]
        except OSError as e:
            return None, [f"{verb} could not start: {e}"]
        if proc.returncode != 0:
            return None, tail(proc.stderr) or [f"{verb} exited {proc.returncode}"]
        return proc.stdout, None

    def __exit__(self, *_):
        try:
            if self.binary is not None:
                _, failure = self.call("stop")
                for line in failure or []:
                    print(f"::warning::stopping the SSH server: {line}")
        finally:
            signal.signal(signal.SIGTERM, self.previous_handler)


def settle(args, report, prepared):
    """Traces each selected operation's reference alone, to find how long a floor it needs."""
    report["mode"] = "settle"
    traces = report["rows"]
    if prepared is not None:
        table, specs, servers = prepared
        rows = [new_row(spec, args) for spec in specs]
        with natives_and_databases(table, rows, servers, args, report) as (natives, ready):
            for row in rows:
                found = {}
                if ready(row):
                    found = trace(row, natives, args, report, args.seconds)
                    if found.get("settled") is False and args.seconds < RETRACE_SECONDS:
                        found = trace(row, natives, args, report, RETRACE_SECONDS)
                traces.append({"id": row["id"], "error": row["error"], **found})
                write_report(args.out, report)
    lines = ["| Row | Settled after s | CPU s | Trace s | First ms | Final ms |", "|---|---|---|---|---|---|"]
    for found in traces:
        if found["error"] is not None:
            lines.append(f"| {found['id']} | error: {found['error'].splitlines()[0]} | | | | |")
        else:
            not_yet = "" if found["settled"] else ", not settled"
            lines.append(f"| {found['id']} | {found['seconds']:.1f}{not_yet} | {found['cpuSeconds']:.1f} "
                         f"| {found['traceSeconds']} | {found['firstMs']:.2f} | {found['finalMs']:.2f} |")
    missing = [f"{found['id']} {'failed' if found['error'] is not None else 'did not settle'}"
               for found in traces if found["error"] is not None or not found["settled"]]
    if missing:
        lines += ["", f"No floor follows from this run: {', '.join(missing)}."]
    elif traces:
        longest = max(found["seconds"] for found in traces)
        lines += ["", f"The longest is {longest:.1f} s; 1.5 times that is a floor of {1500 * longest:.0f} ms."]
    return finish_mode(args, report, lines, any(found["error"] is not None for found in traces))


def trace(row, natives, args, report, seconds):
    """One reference process kept warming up for the given seconds: its passes and when it settled; fails the row."""
    once = argparse.Namespace(**dict(vars(args), floor=seconds * 1000, passes=1))
    result, lines, message = run_side(row, "native", natives, report["host"]["pinnedCpu"], once)
    if message is None:
        warmup, cpu = result.get("warmupMs"), result.get("warmupCpuMs")
        if not warmup or not isinstance(cpu, list) or len(cpu) != len(warmup) or not all(is_number(v) for v in cpu):
            message = "native reported no warm-up passes with their CPU times"
    if message is not None:
        fail_row(row, "native", message, lines)
        return {}
    report["toolchain"]["natives"][row["spec"]["native"]] = {
        "runtime": result.get("runtime"), "versions": result.get("versions")}
    return {**settling(warmup, cpu, seconds * 1000), "traceSeconds": seconds, "warmupMs": warmup, "warmupCpuMs": cpu}


def compare(args, report, prepared):
    """Alternates two builds of darkraise-bench; the reference tool only fills the databases."""
    report["mode"] = "compare"
    if prepared is not None:
        table, specs, servers = prepared
        rows = [dict(new_row(spec, args), jitAllowed=True) for spec in specs]
        with natives_and_databases(table, rows, servers, args, report) as (natives, ready):
            for row in rows:
                if ready(row):
                    report["rows"].append(compare_row(row, natives, args, report))
                else:
                    report["rows"].append({"id": row["id"], "error": row["error"]})
                write_report(args.out, report)
    lines = ["| Row | Old ms | New ms | New over old | Old B/op | New B/op | Result |", "|---|---|---|---|---|---|---|"]
    for row in report["rows"]:
        if row["error"] is not None:
            lines.append(f"| {row['id']} | error: {row['error'].splitlines()[0]} | | | | | |")
            continue
        old_ms, new_ms = (("-" if row[key] is None else f"{row[key]:.2f}") for key in ("oldMs", "newMs"))
        old_bytes, new_bytes = ("-" if row["allocBytesPerOp"][name] is None else f"{row['allocBytesPerOp'][name]:.0f}"
                                for name in ("old", "new"))
        shown = "-" if row["centre"] is None else interval(row)
        lines.append(f"| {row['id']} | {old_ms} | {new_ms} | {shown} | {old_bytes} | {new_bytes} | {row['result']} |")
    failed = any(row["error"] is not None or row["result"] == "slower" for row in report["rows"])
    return finish_mode(args, report, lines, failed)


def compare_row(row, natives, args, report):
    """Runs both builds --rounds times, in turn first; the row's result, without times when a build is not NativeAOT."""
    builds = {"old": argparse.Namespace(**dict(vars(args), managed=args.old)), "new": args}
    results = {"old": [], "new": []}
    for number in range(1, args.rounds + 1):
        for name in ("old", "new") if number % 2 == 1 else ("new", "old"):
            result, lines, message = run_side(row, "managed", natives, report["host"]["pinnedCpu"], builds[name])
            if message is None and any(r["checksum"] != result["checksum"] for r in results["old"] + results["new"]):
                message = f"checksum {result['checksum']} differs from an earlier process's"
            if message is not None:
                fail_row(row, name, f"{name}: {message}", lines)
                return {"id": row["id"], "error": row["error"]}
            results[name].append(result)
    medians = {name: [float(statistics.median(r["passesMs"])) for r in kept] for name, kept in results.items()}
    out = {"id": row["id"], "error": None, "oldMs": None, "newMs": None, "centre": None, "low": None, "high": None,
           "allocBytesPerOp": {name: median_alloc(kept) for name, kept in results.items()},
           "result": "bytes only: not two NativeAOT builds"}
    if all(r.get("aot") is True for kept in results.values() for r in kept):
        centre, low, high = bounds([new / old for new, old in zip(medians["new"], medians["old"])])
        out.update(oldMs=statistics.median(medians["old"]), newMs=statistics.median(medians["new"]), centre=centre, low=low,
                   high=high, roundMedians=medians,
                   result="slower" if low > 1 else "faster" if high < 1 else "no difference shown")
    return out


def seed_provider(table, provider, servers, binary, directory, args, report):
    """Writes the provider's connection file and seeds it: (connection path, None), or (None, stderr lines)."""
    server = servers[table["servers"][provider]] if provider != "sqlite" else None
    connection = write_connection(directory, provider, server)
    version, failure = seed(binary, connection, args)
    if server is not None:
        report["host"]["servers"].append(
            {"id": server["id"], "version": version, "address": f"{server['host']}:{server['port']}", "cpuset": None}
        )
    else:
        report["host"]["servers"].append({"id": "sqlite", "version": version, "address": SQLITE_PATH, "cpuset": None})
    if failure is not None:
        return None, failure
    return connection, None


def finish_mode(args, report, lines, failed):
    """Writes a settle or compare report and prints its table; the ledger refuses such a report."""
    for error in report["errors"]:
        print(f"::error::{error}")
    write_report(args.out, report)
    if report["errors"]:
        return 1
    text = "\n".join([*lines, "", host_line(report)]) + "\n"
    print(text, end="")
    if args.summary:
        with open(args.summary, "a", encoding="utf-8") as f:
            f.write(text)
    return 1 if failed else 0


def row_fails(row):
    if row["error"] is not None:
        return True
    if not row["gated"]:
        return False
    if "verdict" not in row:
        return bool(row["overBar"])
    return row["verdict"] != "within" or (row["settled"] is not True and not is_cold(row["id"]))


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
    return 1 if report["errors"] or any(row_fails(row) for row in report["rows"]) else 0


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
    if args.command == "list":
        try:
            print("\n".join(row["id"] for row in load_table(args.table)["rows"]))
        except (OSError, ValueError) as e:
            print(f"cannot read the table: {e}", file=sys.stderr)
            return 1
        return 0
    if args.command == "plan":
        try:
            table = load_table(args.table)
            selected = select_rows([row["id"] for row in table["rows"]], args.rows)
            check_time([row for row in table["rows"] if row["id"] in selected], args)
        except (OSError, ValueError) as e:
            print(f"cannot read the table: {e}", file=sys.stderr)
            return 1
        except BadArguments as e:
            print(e, file=sys.stderr)
            return 2
        print("\n".join(plan_lines(table, selected)))
        return 0
    if args.command == "preflight":
        missing = missing_v3_flags(cpuinfo_path())
        if missing:
            print(f"host lacks x86-64-v3 CPU flags: {', '.join(missing)}")
            return 1
        return 0
    if args.command == "ledger":
        refusal = ledger(args.report, args.results)
        if refusal is not None:
            print(f"ledger refused: {refusal}", file=sys.stderr)
            return 1
        return 0
    if args.command == "met":
        return met(args)
    return run(args)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
