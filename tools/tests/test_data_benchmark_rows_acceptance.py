"""Acceptance tests for the data benchmark rows spec, written from the spec's `test` statements.

Spec: docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md. Each test name starts with the statement it checks.
Everything but the `Real*` classes drives tools/benchmarks/run.py through stub sides. The real tests run the built
reference tool against SQLite and need DARKRAISE_EFCORE_BENCH, the path of a published `efcore-bench` (they skip without it).
Run: python3 -m unittest tools/tests/test_data_benchmark_rows_acceptance.py
"""

import copy
import glob
import hashlib
import json
import os
import re
import shutil
import sqlite3
import stat
import subprocess
import sys
import tempfile
import textwrap
import time
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
REAL_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
# The last run.py without data rows; it already holds register sweep 2's PNG changes.
BASE_COMMIT = "a610755c9"
PROVIDERS = ("postgres", "mysql", "sqlserver", "sqlite")
ORM_ROWS = ("coldstart", "bykey", "list", "list-tracked", "page", "projection", "insert", "update", "projection-wide",
            "blob")
# Rows whose Darkraise side darkraise-bench runs; every other data row is pending.
MANAGED_ROWS = (
    "data.postgres.driver.bykey",
    "data.postgres.driver.list",
    "data.postgres.driver.insert",
    *(f"data.postgres.orm.{op}" for op in ORM_ROWS),
    "data.mysql.driver.bykey",
    "data.mysql.driver.list",
    "data.mysql.driver.insert",
    *(f"data.mysql.orm.{op}" for op in ORM_ROWS),
    *(f"data.sqlserver.orm.{op}" for op in ORM_ROWS),
    "data.sqlserver.driver.bykey",
    "data.sqlserver.driver.list",
    "data.sqlserver.driver.insert",
)
JPEG_ROWS = ("jpeg.decode", "jpeg.decode.progressive", "jpeg.decode.scaled8", "jpeg.encode", "jpeg.encode.progressive")
WEBP_ROWS = ("webp.decode.lossy", "webp.decode.lossless", "webp.decode.alpha", "webp.decode.anim", "webp.encode.lossy",
             "webp.encode.lossless")
SIMPLE_ROWS = ("bmp.decode", "bmp.encode", "tga.decode", "tga.encode", "pnm.decode", "pnm.encode", "qoi.decode",
               "qoi.encode")
RESAMPLE_COLOUR_ROWS = ("resample.lanczos3.down", "resample.bicubic.down.linear", "resample.mitchell.up",
                        "colour.rgb.matrix", "colour.cmyk.table", "colour.rgb.table16")
SERVE_AVIF_ROWS = ("serve.jpeg.tiers", "avif.encode.s6", "avif.encode.s9", "avif.decode")
JBIG2_ROWS = ("jbig2.generic", "jbig2.symbol", "jbig2.mmr")
RAW_ROWS = ("raw.dng-ahd", "raw.cr3", "raw.raf", "raw.nef")
HEIC_ROWS = ("heic.encode.slow", "heic.encode.fast")
JPEG2000_ROWS = ("jpeg2000.decode.lossless", "jpeg2000.decode.lossy", "jpeg2000.encode.lossless")
JXL_ROWS = ("jxl.encode.lossless.e3", "jxl.encode.lossless.e7", "jxl.recompress", "jxl.encode.d1.e3", "jxl.encode.d1.e5",
            "jxl.encode.d1.e7", "jxl.decode.lossless", "jxl.decode.d1")
TIFF_ROWS = ("tiff.decode.lzw", "tiff.decode.onebit")
REMOTE_ROWS = (
    "remote.connect-ed25519",
    "remote.connect-mlkem",
    *(f"remote.sftp-{way}-{cipher}" for cipher in ("aes256gcm", "chacha20") for way in ("download", "upload")),
    "remote.keystroke",
    "remote.channels",
    *(f"remote.rekey-{kex}" for kex in ("curve25519", "mlkem", "nistp256")),
)
SERVER_PROVIDERS = ("postgres", "mysql", "sqlserver")
SERVICES = {"postgres": "postgres-18", "mysql": "mysql-8.4", "sqlserver": "sqlserver-2022"}
OPERATIONS = [
    ("orm.coldstart", {}, 0.5),
    ("orm.bykey", {"lookups": 1000}, 1.2),
    ("orm.list", {"rows": 1000, "queries": 20}, 1.2),
    ("orm.list-tracked", {"rows": 1000, "queries": 20}, 1.2),
    ("orm.page", {"pageSize": 50, "pages": 100}, 1.2),
    ("orm.projection", {"rows": 1000, "queries": 20}, 1.2),
    ("orm.insert", {"batch": 100, "batches": 10}, 1.2),
    ("orm.update", {"batch": 100, "batches": 10}, 1.2),
    ("orm.projection-wide", {"rows": 1000, "queries": 20}, 1.2),
    ("orm.blob", {"rows": 16, "queries": 20}, 1.2),
    ("driver.bykey", {"lookups": 1000}, 1.2),
    ("driver.list", {"rows": 1000, "queries": 20}, 1.2),
    ("driver.insert", {"batch": 100, "batches": 10}, 1.2),
]
PNG_ROWS = [
    {"id": "png.decode", "corpus": "benchmark.png", "native": "png", "operation": "decode", "compare": "exact",
     "options": {}, "bar": 2.0, "gated": False},
    {"id": "png.encode", "corpus": "benchmark.png", "native": "png", "operation": "encode", "compare": "exact",
     "options": {}, "bar": 2.0, "gated": False},
]
FORBIDDEN_PNG_KEYS = ("servers", "allocBytesPerOp", "pending", "versions")

STUB = textwrap.dedent(
    '''\
    #!/usr/bin/env python3
    import json, os, subprocess, sys, time
    SIDE = "__SIDE__"
    stub = os.environ["QA_STUB"]
    with open(os.path.join(stub, "config.json")) as f:
        config = json.load(f)
    args = sys.argv[1:]

    def log(text):
        with open(os.path.join(stub, "calls.log"), "a") as f:
            f.write(text + "\\n")

    if SIDE == "managed" and args == ["list"]:
        print("\\n".join(config["list"]))
        sys.exit(0)

    def connection_of(path):
        with open(path) as f:
            content = json.load(f)
        with open(os.path.join(stub, "connections.jsonl"), "a") as f:
            f.write(json.dumps({"mode": os.stat(path).st_mode & 0o777, "content": content}) + "\\n")
        return content

    if SIDE == "native" and args[:1] == ["seed"]:
        connection = connection_of(args[1])
        provider = connection["provider"]
        log(f"seed {provider}")
        behaviour = config.get("seed", {}).get(provider, {})
        for line in behaviour.get("stderr", []):
            print(line, file=sys.stderr)
        if behaviour.get("exit", 0):
            sys.exit(behaviour["exit"])
        print(json.dumps({"serverVersion": "v-" + provider}))
        sys.exit(0)

    if SIDE == "managed":
        row, rest = args[1], args[2:]
        key, provider = row, None
    else:
        operation, rest = args[0], args[1:]
    options = {}
    while rest and rest[0].startswith("--"):
        options[rest[0]], rest = rest[1], rest[2:]
    files = rest
    passes, warmup = int(options["--passes"]), int(options["--warmup"])
    if SIDE == "native" and operation in ("decode", "encode"):
        key, provider = "png." + operation, None
    elif SIDE == "native":
        provider = connection_of(files[0])["provider"]
        key = f"{provider}/{operation}"
    previous = []
    if os.path.exists(os.path.join(stub, "calls.log")):
        with open(os.path.join(stub, "calls.log")) as f:
            previous = [line.split()[:2] for line in f]
    call = previous.count([SIDE, key])
    log(f"{SIDE} {key} warmup={warmup} passes={passes}")
    behaviours = config.get(SIDE, {})
    behaviour = dict(behaviours.get("default", {}))
    behaviour.update(behaviours.get(key, {}))

    def pick(value):
        return value[call % len(value)] if isinstance(value, list) else value

    for line in behaviour.get("stderr", []):
        print(line, file=sys.stderr)
    cold = (SIDE == "native" and operation == "orm.coldstart") or (SIDE == "managed" and key.endswith(".orm.coldstart"))
    if cold:
        if "firstRowSleeps" in behaviour:
            time.sleep(pick(behaviour["firstRowSleeps"]))
        if behaviour.get("hang"):
            child = subprocess.Popen(["sleep", "60"])
            with open(os.path.join(stub, "child.pid"), "w") as f:
                f.write(str(child.pid))
            time.sleep(60)
        print(behaviour.get("first", "first-row"), flush=True)
        if "exitAfterFirst" in behaviour:
            sys.exit(behaviour["exitAfterFirst"])
        time.sleep(behaviour.get("tailSleep", 0))
    if behaviour.get("exit", 0):
        sys.exit(behaviour["exit"])
    operation_is_encode = key.endswith("encode") and provider is None
    passes_ms = behaviour.get("passesMs", [1.0] * passes)
    if passes_ms and isinstance(passes_ms[0], list):
        passes_ms = passes_ms[call % len(passes_ms)]
    result = {
        # The real reference tool names a provider row data.<provider>.<operation>.
        "row": key if provider is None else f"data.{provider}.{operation}",
        "side": SIDE,
        "passesMs": [] if cold else passes_ms,
        "checksum": pick(behaviour.get("checksum", "1111111111111111")),
        "bytesOut": [10] * len(files) if operation_is_encode else None,
        "runtime": ".NET 10.0.0",
        "aot": SIDE == "managed",
        "simd": {"vector128": True, "vector256": False},
    }
    if SIDE == "managed" and key.startswith("data.") and not cold:
        result["allocBytesPerOp"] = pick(behaviour.get("alloc", [1000.0]))
    if SIDE == "native" and provider is not None:
        result["allocBytesPerOp"] = None if cold else pick(behaviour.get("alloc", [1000.0]))
        result["versions"] = {"packages": {"stub": "1"}}
    elif SIDE == "native":
        result["library"] = "libpng 1.6.0"
        result["zlib"] = "1.0"
    print(json.dumps(result))
    '''
)


def pid_alive(pid):
    try:
        with open(f"/proc/{pid}/stat") as f:
            return f.read().rsplit(")", 1)[1].split()[0] != "Z"
    except OSError:
        return False


def shape(value):
    if isinstance(value, dict):
        return {k: shape(v) for k, v in value.items()}
    if isinstance(value, list):
        return [shape(v) for v in value]
    return type(value).__name__


def all_keys(value):
    if isinstance(value, dict):
        for k, v in value.items():
            yield k
            yield from all_keys(v)
    elif isinstance(value, list):
        for v in value:
            yield from all_keys(v)


def data_row(provider, operation, **extra):
    options, bar = next((o, b) for name, o, b in OPERATIONS if name == operation)
    row = {"id": f"data.{provider}.{operation}", "corpus": None, "native": "efcore", "operation": operation,
           "compare": "exact", "options": options, "bar": bar, "gated": False, "provider": provider,
           "managed": "pending"}
    row.update(extra)
    return row


class Sandbox:
    """A temporary assets root, row table, stub sides, stub configuration and servers file."""

    def __init__(self, test, script=RUN):
        self.dir = tempfile.mkdtemp()
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.script = script
        self.assets = os.path.join(self.dir, "assets")
        images = os.path.join(self.assets, "benchmark", "png", "images")
        os.makedirs(images)
        files = {"a.png": b"aaaa-png", "b.png": b"bbbbbb-png"}
        for name, data in files.items():
            with open(os.path.join(images, name), "wb") as f:
                f.write(data)
        self.write(os.path.join(self.assets, "register.json"), {"schemaVersion": 1, "assets": [
            {"id": "benchmark.png", "kind": "corpus", "pathGlob": "benchmark/png/**", "storage": "lfs", "gate": "milestone"}]})
        self.write(os.path.join(self.assets, "benchmark", "png", "source.json"), {
            "schemaVersion": 1,
            "files": [{"name": n, "size": len(d), "sha256": hashlib.sha256(d).hexdigest()} for n, d in sorted(files.items())]})
        self.managed = self.stub("managed")
        self.native = self.stub("native")
        stub = {"source": self.native, "build": "cp {source} {out}", "tools": []}
        self.table = {"schemaVersion": 1, "natives": {"png": dict(stub), "efcore": dict(stub)}, "rows": [], "servers": dict(SERVICES)}
        self.config = {"list": [], "seed": {}, "managed": {}, "native": {}}
        self.table_path = os.path.join(self.dir, "rows.json")
        self.out = os.path.join(self.dir, "report.json")
        self.summary = os.path.join(self.dir, "summary.md")
        self.servers = os.path.join(self.dir, "servers.json")
        self.write(self.servers, [
            {"id": SERVICES[p], "provider": p, "host": "127.0.0.1", "port": 1000 + i, "user": "u" + p, "password": "pw" + p,
             "database": "db" + p} for i, p in enumerate(SERVER_PROVIDERS)])

    @staticmethod
    def write(path, value):
        with open(path, "w") as f:
            json.dump(value, f)

    def stub(self, side):
        path = os.path.join(self.dir, f"{side}_stub.py")
        with open(path, "w") as f:
            f.write(STUB.replace("__SIDE__", side))
        os.chmod(path, 0o755)
        return path

    def use_png_rows(self):
        self.table["rows"] += copy.deepcopy(PNG_ROWS)
        self.config["list"] += [row["id"] for row in PNG_ROWS]

    def use_data_rows(self, *pairs):
        for provider, operation in pairs:
            self.table["rows"].append(data_row(provider, operation))

    def run(self, *extra, timeout=180):
        self.write(self.table_path, self.table)
        self.write(os.path.join(self.dir, "config.json"), self.config)
        env = {k: v for k, v in os.environ.items() if k not in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "GITHUB_SHA")}
        env.update(QA_STUB=self.dir, GITHUB_SHA="0" * 40, GITHUB_RUN_ID="4242")
        args = [sys.executable, self.script, "--managed", self.managed, "--out", self.out, "--summary", self.summary,
                "--assets-root", self.assets, "--table", self.table_path, "--rounds", "1", "--passes", "1", "--warmup", "0"]
        if self.script == RUN:
            args += ["--floor", "0"]
        return subprocess.run(args + list(extra), capture_output=True, text=True, timeout=timeout, env=env)

    def report(self):
        with open(self.out) as f:
            return json.load(f)

    def row(self, row_id):
        return next(row for row in self.report()["rows"] if row["id"] == row_id)

    def calls(self):
        path = os.path.join(self.dir, "calls.log")
        if not os.path.exists(path):
            return []
        with open(path) as f:
            return f.read().splitlines()

    def connections(self):
        path = os.path.join(self.dir, "connections.jsonl")
        if not os.path.exists(path):
            return []
        with open(path) as f:
            return [json.loads(line) for line in f]


def ledger(test, sandbox, results=None):
    results = results or os.path.join(sandbox.dir, "results.jsonl")
    # By the script that wrote the report: today's refuses one that does not name its build.
    command = [sys.executable, sandbox.script, "ledger", sandbox.out, results]
    proc = subprocess.run(command, capture_output=True, text=True, timeout=60)
    return proc, results


def read(path):
    with open(os.path.join(ROOT, path), encoding="utf-8") as f:
        return f.read()


class RowTable(unittest.TestCase):
    def test_A1_rows_json_declares_the_52_data_rows(self):
        with open(REAL_TABLE, encoding="utf-8") as f:
            table = json.load(f)
        data = [row for row in table["rows"] if row["id"].startswith("data.")]
        self.assertEqual(len(data), 52)
        expected = [
            {"id": f"data.{provider}.{operation}", "corpus": None, "native": "efcore", "operation": operation,
             "compare": "exact", "options": options, "bar": bar, "gated": False, "provider": provider,
             **({} if f"data.{provider}.{operation}" in MANAGED_ROWS else {"managed": "pending"})}
            for provider in PROVIDERS for operation, options, bar in OPERATIONS
        ]
        self.assertEqual(data, expected)
        for provider in PROVIDERS:
            self.assertEqual(sum(row["provider"] == provider for row in data), 13)
        self.assertEqual([row["id"] for row in table["rows"] if not row["id"].startswith("data.")],
                         ["png.decode", "png.encode", *JPEG_ROWS, "png.encode.auto", "gif.decode", "gif.encode",
                          *WEBP_ROWS, *SIMPLE_ROWS, *RESAMPLE_COLOUR_ROWS, *SERVE_AVIF_ROWS, *JBIG2_ROWS, *RAW_ROWS, *HEIC_ROWS,
                          *JPEG2000_ROWS, *JXL_ROWS, *TIFF_ROWS, *REMOTE_ROWS])
        self.assertEqual(set(table["servers"]), set(SERVER_PROVIDERS))
        compose = json.loads(read("tools/data/compose.yml"))["services"]
        for provider, service in table["servers"].items():
            self.assertIn(service, compose)
            self.assertEqual(compose[service]["labels"]["darkraise.provider"], provider)
        self.assertEqual(table["servers"], SERVICES)

    def test_A34_every_managed_data_row_has_a_runner_in_bench_command(self):
        ids = {}
        rows_dir = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "Rows")
        for name in os.listdir(rows_dir):
            text = read(os.path.join("tests", "Darkraise.Benchmarks", "Rows", name))
            owner = re.search(r"^internal static class (\w+)", text, re.M)
            for const, value in re.findall(r'public const string (\w+) = "(data\.[^"]+)";', text):
                ids[f"{owner.group(1)}.{const}"] = value
        command = read("tests/Darkraise.Benchmarks/BenchCommand.cs")
        registered = {ids[ref] for ref in re.findall(r"new\((\w+\.\w+), \w+\.\w+Async, TakesOptions: true\)", command)
                      if ref in ids}
        self.assertEqual(registered, set(MANAGED_ROWS))


class Selection(unittest.TestCase):
    def plan(self, *extra):
        return subprocess.run([sys.executable, RUN, "--plan", *extra], capture_output=True, text=True, timeout=60)

    def stub_table_with_real_rows(self, box):
        with open(REAL_TABLE, encoding="utf-8") as f:
            real = json.load(f)
        box.table["rows"] = real["rows"]
        box.table["servers"] = real["servers"]
        box.table["natives"]["jpeg"] = dict(box.table["natives"]["png"])
        box.table["natives"]["gif"] = dict(box.table["natives"]["png"])
        box.table["natives"]["webp"] = dict(box.table["natives"]["png"])
        box.table["natives"]["simple"] = dict(box.table["natives"]["png"])
        box.table["natives"]["stb-resize"] = dict(box.table["natives"]["png"])
        box.table["natives"]["lcms2"] = dict(box.table["natives"]["png"])
        box.table["natives"]["serve"] = dict(box.table["natives"]["png"])
        box.table["natives"]["avif"] = dict(box.table["natives"]["png"])
        box.table["natives"]["pdfium"] = dict(box.table["natives"]["png"])
        box.table["natives"]["libraw"] = dict(box.table["natives"]["png"])
        box.table["natives"]["heic"] = dict(box.table["natives"]["png"])
        box.table["natives"]["jpeg2000"] = dict(box.table["natives"]["png"])
        box.table["natives"]["tiff"] = dict(box.table["natives"]["png"])
        box.table["natives"]["jxl"] = dict(box.table["natives"]["png"])
        box.table["natives"]["openssh"] = dict(box.table["natives"]["png"])
        box.config["list"] = ["png.decode", "png.encode", *JPEG_ROWS, "png.encode.auto", "gif.decode", "gif.encode",
                              *WEBP_ROWS, *SIMPLE_ROWS, *RESAMPLE_COLOUR_ROWS, *SERVE_AVIF_ROWS, *HEIC_ROWS, *JXL_ROWS,
                              *JBIG2_ROWS, *RAW_ROWS, *JPEG2000_ROWS, *TIFF_ROWS, *MANAGED_ROWS, *REMOTE_ROWS]

    def test_A10_prefix_selects_exactly_the_ten_postgres_rows(self):
        box = Sandbox(self)
        self.stub_table_with_real_rows(box)
        proc = box.run("--rows", "data.postgres.*", "--servers", box.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual([row["id"] for row in box.report()["rows"]], [f"data.postgres.{op}" for op, _, _ in OPERATIONS])

    def test_A10_ids_and_prefixes_mix(self):
        box = Sandbox(self)
        self.stub_table_with_real_rows(box)
        proc = box.run("--rows", "png.decode,data.sqlite.orm.*,data.mysql.driver.bykey", "--servers", box.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        ids = [row["id"] for row in box.report()["rows"]]
        wanted = ["png.decode", "data.mysql.driver.bykey"] + [f"data.sqlite.{op}" for op, _, _ in OPERATIONS if op.startswith("orm.")]
        self.assertEqual(sorted(ids), sorted(wanted))

    def test_A10_a_selection_matching_nothing_exits_2(self):
        for spec in ("data.nope.*", "data.postgres.orm.nothing", "nope", "png.decode,data.zzz*"):
            box = Sandbox(self)
            self.stub_table_with_real_rows(box)
            proc = box.run("--rows", spec)
            self.assertEqual(proc.returncode, 2, f"{spec}: {proc.stdout}{proc.stderr}")
            self.assertEqual(box.calls(), [], spec)
            self.assertEqual(self.plan("--rows", spec).returncode, 2, spec)

    def test_A10_plan_prints_the_corpora_and_services(self):
        cases = {
            "png.decode": "corpora: benchmark.png\nservices: \n",
            "data.sqlite.*": "corpora: \nservices: \n",
            "data.postgres.*,data.sqlite.*": "corpora: \nservices: postgres-18\n",
            "data.mysql.orm.bykey,png.encode": "corpora: benchmark.png\nservices: mysql-8.4\n",
            "data.*": "corpora: \nservices: mysql-8.4 postgres-18 sqlserver-2022\n",
        }
        for spec, text in cases.items():
            proc = self.plan("--rows", spec)
            self.assertEqual((proc.returncode, proc.stdout), (0, text), spec + proc.stderr)
        everything = self.plan()
        self.assertEqual(
            (everything.returncode, everything.stdout),
            (0, "corpora: benchmark.colour benchmark.gif benchmark.jbig2 benchmark.jpeg benchmark.png benchmark.raw "
                "benchmark.raw-vendor benchmark.resample benchmark.serve benchmark.simple benchmark.webp\n"
                "services: mysql-8.4 postgres-18 sqlserver-2022\n"))


class PngRowsUnchanged(unittest.TestCase):
    @staticmethod
    def base_script(test):
        proc = subprocess.run(["git", "show", f"{BASE_COMMIT}:tools/benchmarks/run.py"], cwd=ROOT, capture_output=True,
                              text=True, timeout=60)
        if proc.returncode != 0:
            # CI clones full history, so a missing base commit there means the checkout changed, not a shallow clone.
            if os.environ.get("GITHUB_ACTIONS"):
                test.fail(f"{BASE_COMMIT} is not in this checkout: {proc.stderr.strip()}")
            test.skipTest(f"{BASE_COMMIT} is not in this checkout")
        directory = tempfile.mkdtemp()
        test.addCleanup(shutil.rmtree, directory, True)
        path = os.path.join(directory, "tools", "benchmarks", "run.py")
        os.makedirs(os.path.dirname(path))
        with open(path, "w") as f:
            f.write(proc.stdout)
        return path

    def png_run(self, script):
        box = Sandbox(self, script)
        box.use_png_rows()
        proc = box.run("--rounds", "2", "--passes", "2")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        return box

    def test_A3_png_only_run_writes_exactly_todays_fields(self):
        before = self.png_run(self.base_script(self))
        after = self.png_run(RUN)
        report = after.report()
        # The name of the managed build is the one field that every report has got since.
        self.assertEqual(report["build"], "v3")
        self.assertEqual(shape(report), {**shape(before.report()), "build": "str"})
        self.assertEqual([r["id"] for r in report["rows"]], ["png.decode", "png.encode"])
        for forbidden in FORBIDDEN_PNG_KEYS:
            self.assertNotIn(forbidden, set(all_keys(report)))
        self.assertNotIn("servers", report["host"])
        self.assertEqual(list(after.row("png.decode")), list(before.row("png.decode")))
        with open(before.summary) as f, open(after.summary) as g:
            text = g.read()
            self.assertEqual(text.count("Managed build: v3\n\n"), 1)
            self.assertEqual(text.replace("Managed build: v3\n\n", ""), f.read())
        old_proc, old_results = ledger(self, before)
        new_proc, new_results = ledger(self, after)
        self.assertEqual((old_proc.returncode, new_proc.returncode), (0, 0), old_proc.stderr + new_proc.stderr)
        with open(old_results) as f, open(new_results) as g:
            old_line, new_line = json.loads(f.read()), json.loads(g.read())
        self.assertEqual(shape(new_line), shape(old_line))
        for forbidden in FORBIDDEN_PNG_KEYS:
            self.assertNotIn(forbidden, set(all_keys(new_line)))
        for row in new_line["rows"]:
            self.assertEqual(set(row), {"id", "managedMs", "nativeMs", "ratio", "spread", "sizeRatio", "nativeSettings"})
        self.assertEqual(set(new_line["natives"]["png"]), {"library", "zlib"})


class PendingRows(unittest.TestCase):
    def sqlite_box(self, *operations):
        box = Sandbox(self)
        box.use_png_rows()
        box.use_data_rows(*[("sqlite", op) for op in operations])
        return box

    def test_A4_a_pending_row_runs_only_the_native_side(self):
        box = self.sqlite_box("orm.bykey")
        box.config["native"]["sqlite/orm.bykey"] = {"passesMs": [[4.0, 6.0], [2.0, 8.0], [5.0, 5.0]]}
        proc = box.run("--rows", "data.sqlite.orm.bykey", "--rounds", "3", "--passes", "2")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual([c for c in box.calls() if c.startswith("native sqlite/orm.bykey")].__len__(), 3)
        self.assertEqual([c for c in box.calls() if c.startswith("managed")], [])
        row = box.row("data.sqlite.orm.bykey")
        self.assertIs(row["pending"], True)
        self.assertEqual((row["managedMs"], row["ratio"], row["spread"], row["overBar"], row["error"]), (None, None, None, None, None))
        self.assertEqual(row["nativeMs"], 5.0)
        self.assertEqual([len(p) for p in row["passesMs"]["native"]], [2, 2, 2])
        self.assertEqual(row["passesMs"]["managed"], [])
        with open(box.summary) as f:
            self.assertIn("pending", f.read())

    def test_A4_the_ledger_accepts_a_pending_row_and_refuses_nulls_elsewhere(self):
        box = self.sqlite_box("orm.bykey")
        self.assertEqual(box.run("--rows", "data.sqlite.orm.bykey").returncode, 0)
        proc, results = ledger(self, box)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        with open(results) as f:
            line = json.loads(f.read())
        self.assertEqual([(r["id"], r["pending"]) for r in line["rows"]], [("data.sqlite.orm.bykey", True)])
        self.assertIn("allocBytesPerOp", line["rows"][0])
        report = box.report()
        report["rows"][0]["pending"] = False
        box.write(box.out, report)
        refused, refused_results = ledger(self, box, os.path.join(box.dir, "other.jsonl"))
        self.assertEqual(refused.returncode, 1)
        self.assertIn("ledger refused", refused.stderr)
        self.assertIn("data.sqlite.orm.bykey", refused.stderr)
        self.assertFalse(os.path.exists(refused_results))
        for field in ("managedMs", "ratio", "spread"):
            report = box.report()
            report["rows"][0].update(managedMs=1.0, ratio=1.0, spread=[1.0, 1.0], pending=False)
            report["rows"][0][field] = None
            box.write(box.out, report)
            proc, _ = ledger(self, box, os.path.join(box.dir, f"{field}.jsonl"))
            self.assertEqual(proc.returncode, 1, field)
            self.assertIn(field, proc.stderr)

    def test_A5_a_pending_row_that_the_managed_side_lists_is_a_harness_error(self):
        box = self.sqlite_box("orm.bykey", "orm.list")
        box.config["list"].append("data.sqlite.orm.list")
        proc = box.run("--rows", "png.decode,data.sqlite.orm.bykey,data.sqlite.orm.list")
        self.assertNotEqual(proc.returncode, 0)
        report = box.report()
        self.assertEqual(len(report["errors"]), 1)
        self.assertIn("data.sqlite.orm.list", report["errors"][0])
        self.assertNotIn("data.sqlite.orm.bykey", report["errors"][0])
        self.assertEqual(report["rows"], [])
        self.assertEqual(box.calls(), [])


class SameWorkCheck(unittest.TestCase):
    def test_A7_checksums_that_differ_between_rounds_fail_only_that_row(self):
        box = Sandbox(self)
        box.use_data_rows(("sqlite", "orm.bykey"), ("sqlite", "orm.list"))
        box.config["native"]["sqlite/orm.bykey"] = {"checksum": ["aaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbb"]}
        proc = box.run("--rounds", "2")
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertIn("checksum", box.row("data.sqlite.orm.bykey")["error"])
        self.assertIsNone(box.row("data.sqlite.orm.list")["error"])
        self.assertIn("native sqlite/orm.list warmup=0 passes=1", box.calls())

    def test_A7_checksums_that_differ_between_sides_fail_the_row(self):
        box = Sandbox(self)
        box.use_png_rows()
        box.config["managed"]["png.decode"] = {"checksum": "aaaaaaaaaaaaaaaa"}
        box.config["native"]["png.decode"] = {"checksum": "bbbbbbbbbbbbbbbb"}
        proc = box.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertIn("checksum", box.row("png.decode")["error"])
        self.assertIsNone(box.row("png.encode")["error"])

    def test_A7_a_side_that_exits_non_zero_fails_the_row_and_the_rest_run(self):
        box = Sandbox(self)
        box.use_data_rows(("sqlite", "orm.bykey"), ("sqlite", "orm.list"), ("sqlite", "orm.page"))
        message = "checksum differs from the dataset: expected 1, got 2"
        box.config["native"]["sqlite/orm.list"] = {"exit": 1, "stderr": [message]}
        proc = box.run()
        self.assertEqual(proc.returncode, 1)
        self.assertIsNone(box.row("data.sqlite.orm.bykey")["error"])
        self.assertIn(message, box.row("data.sqlite.orm.list")["error"])
        self.assertIn("exited 1", box.row("data.sqlite.orm.list")["error"])
        self.assertIsNone(box.row("data.sqlite.orm.page")["error"])


class ColdStart(unittest.TestCase):
    def cold_box(self):
        box = Sandbox(self)
        box.use_data_rows(("sqlite", "orm.coldstart"))
        return box

    def test_A8_a_timed_pass_ends_at_the_first_row_line(self):
        box = self.cold_box()
        box.config["native"]["sqlite/orm.coldstart"] = {"firstRowSleeps": [0.4], "tailSleep": 3.0}
        started = time.monotonic()
        proc = box.run("--rows", "data.sqlite.orm.coldstart")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertGreater(time.monotonic() - started, 3.0)
        (pass_ms,) = box.row("data.sqlite.orm.coldstart")["passesMs"]["native"][0]
        self.assertGreaterEqual(pass_ms, 400)
        self.assertLess(pass_ms, 2500)

    def test_A8_warmup_launches_are_untimed_and_every_launch_is_one_pass(self):
        box = self.cold_box()
        box.config["native"]["sqlite/orm.coldstart"] = {"firstRowSleeps": [3.0, 3.0, 0.05, 0.05, 0.05]}
        proc = box.run("--rows", "data.sqlite.orm.coldstart", "--warmup", "2", "--passes", "3")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        launches = [c for c in box.calls() if c.startswith("native sqlite/orm.coldstart")]
        self.assertEqual(launches, ["native sqlite/orm.coldstart warmup=0 passes=1"] * 5)
        times = box.row("data.sqlite.orm.coldstart")["passesMs"]["native"][0]
        self.assertEqual(len(times), 3)
        self.assertTrue(all(t < 2500 for t in times), times)
        self.assertTrue(all(t > 0 for t in times), times)

    def assert_fails(self, behaviour, expected, timeout=None):
        box = self.cold_box()
        box.config["native"]["sqlite/orm.coldstart"] = dict(behaviour, stderr=["child-stderr-marker"])
        extra = ["--timeout", str(timeout)] if timeout else []
        proc = box.run("--rows", "data.sqlite.orm.coldstart", *extra)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        error = box.row("data.sqlite.orm.coldstart")["error"]
        self.assertIn(expected, error)
        self.assertIn("child-stderr-marker", error)
        return box

    def test_A8_another_first_line_fails_the_row(self):
        self.assert_fails({"first": "starting"}, "starting")

    def test_A8_a_non_zero_exit_after_the_first_row_fails_the_row(self):
        self.assert_fails({"exitAfterFirst": 3}, "exited 3")

    def test_A8_a_child_outliving_the_timeout_fails_the_row_and_its_group_is_killed(self):
        started = time.monotonic()
        box = self.assert_fails({"hang": True}, "timed out", timeout=2)
        self.assertLess(time.monotonic() - started, 30)
        with open(os.path.join(box.dir, "child.pid")) as f:
            pid = int(f.read())
        deadline = time.monotonic() + 5
        while pid_alive(pid) and time.monotonic() < deadline:
            time.sleep(0.1)
        self.assertFalse(pid_alive(pid), "the child's process group survived the timeout")

    def test_A8_a_child_that_prints_no_result_object_fails_the_row(self):
        box = self.cold_box()
        box.config["native"]["sqlite/orm.coldstart"] = {"exit": 4, "stderr": ["child-stderr-marker"]}
        proc = box.run("--rows", "data.sqlite.orm.coldstart")
        self.assertEqual(proc.returncode, 1)
        self.assertIn("child-stderr-marker", box.row("data.sqlite.orm.coldstart")["error"])


class AllocationColumn(unittest.TestCase):
    def test_A9_steady_state_reports_a_positive_median_and_cold_start_null(self):
        box = Sandbox(self)
        box.use_data_rows(("sqlite", "orm.bykey"), ("sqlite", "orm.coldstart"))
        box.config["native"]["sqlite/orm.bykey"] = {"alloc": [100.0, 300.0, 200.0]}
        proc = box.run("--rounds", "3")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual(box.row("data.sqlite.orm.bykey")["allocBytesPerOp"]["native"], 200.0)
        self.assertIsNone(box.row("data.sqlite.orm.coldstart")["allocBytesPerOp"]["native"])


class Seeding(unittest.TestCase):
    def test_A13_a_seed_failure_fails_only_that_providers_rows(self):
        box = Sandbox(self)
        box.use_data_rows(("postgres", "orm.bykey"), ("mysql", "orm.bykey"), ("postgres", "orm.list"),
                          ("sqlite", "orm.bykey"), ("sqlserver", "driver.bykey"))
        box.config["seed"]["postgres"] = {"exit": 1, "stderr": ["seed-stderr-marker line 1", "seed-stderr-marker line 2"]}
        proc = box.run("--servers", box.servers)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        for row_id in ("data.postgres.orm.bykey", "data.postgres.orm.list"):
            error = box.row(row_id)["error"]
            self.assertIn("seed-stderr-marker line 1", error)
            self.assertIn("seed-stderr-marker line 2", error)
        for row_id in ("data.mysql.orm.bykey", "data.sqlite.orm.bykey", "data.sqlserver.driver.bykey"):
            self.assertIsNone(box.row(row_id)["error"], row_id)
        calls = box.calls()
        self.assertFalse([c for c in calls if c.startswith("native postgres/")])
        for provider in ("mysql", "sqlite", "sqlserver"):
            self.assertTrue([c for c in calls if c.startswith(f"native {provider}/")], provider)


class ConnectionFile(unittest.TestCase):
    def test_A20_the_connection_file_is_private_and_carries_id_and_tls_off(self):
        box = Sandbox(self)
        box.use_data_rows(*[(p, "orm.bykey") for p in PROVIDERS])
        box.config["native"]["default"] = {}
        proc = box.run("--servers", box.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        seen = {c["content"]["provider"]: c for c in box.connections()}
        self.assertEqual(set(seen), set(PROVIDERS))
        for i, provider in enumerate(SERVER_PROVIDERS):
            connection = seen[provider]
            self.assertEqual(connection["mode"], 0o600, provider)
            self.assertEqual(connection["content"], {
                "id": SERVICES[provider], "provider": provider, "host": "127.0.0.1", "port": 1000 + i, "user": "u" + provider,
                "password": "pw" + provider, "database": "db" + provider, "tls": "off"})
        self.assertEqual(seen["sqlite"]["mode"], 0o600)
        self.assertEqual(set(seen["sqlite"]["content"]), {"provider", "path"})
        self.assertTrue(seen["sqlite"]["content"]["path"].startswith("/dev/shm/"))


class Pinning(unittest.TestCase):
    def test_A11_without_pinning_the_servers_record_no_cpu_set(self):
        # Pinning is built only if the probe asks for it (spec 3.11); run.py has no pinning flag, so the unpinned
        # branch of spec 3.8 applies: host.servers records no CPU set and nothing calls docker.
        source = read("tools/benchmarks/run.py")
        self.assertNotIn("--compose-project", source)
        self.assertNotIn("cpuset-cpus", source)
        box = Sandbox(self)
        box.use_data_rows(("postgres", "orm.bykey"))
        proc = box.run("--servers", box.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        servers = box.report()["host"]["servers"]
        self.assertEqual([s["id"] for s in servers], ["postgres-18"])
        self.assertIsNone(servers[0]["cpuset"])
        refused = box.run("--servers", box.servers, "--compose-project", "x")
        self.assertEqual(refused.returncode, 2)


class BenchJob(unittest.TestCase):
    @staticmethod
    def job():
        text = read(".github/workflows/ci.yml")
        match = re.search(r"^  bench:\n(.*?)(?=^  [a-z][a-z-]*:\n)", text, re.S | re.M)
        assert match, "no bench job"
        return match.group(1), text

    def steps(self):
        job, _ = self.job()
        parts = re.split(r"^      - ", job, flags=re.M)[1:]
        return parts

    def step(self, needle):
        found = [s for s in self.steps() if needle in s]
        self.assertEqual(len(found), 1, f"{needle}: {len(found)} steps")
        return found[0]

    def index(self, needle):
        return next(i for i, s in enumerate(self.steps()) if needle in s)

    def test_A14_order_of_the_bench_steps(self):
        preflight = self.index("run.py --preflight")
        plan = self.index("run.py --plan")
        lfs = self.index("git lfs pull")
        publish = self.index("dotnet publish")
        up = self.index("servers.py up")
        benchmark = self.index("tools/benchmarks/run.py --managed")
        down = self.index("servers.py down")
        self.assertLess(preflight, plan)
        self.assertLess(plan, lfs)
        self.assertLess(preflight, publish)
        self.assertLess(preflight, up)
        self.assertLess(publish, up)
        self.assertLess(up, benchmark)
        self.assertLess(benchmark, down)

    def test_A14_corpora_and_services_come_from_the_plan(self):
        self.assertIn("run.py --plan --rows", self.step("run.py --plan"))
        lfs = self.step("git lfs pull")
        self.assertRegex(lfs, r"if: .*steps\.plan\.outputs\.corpora")
        self.assertIn("steps.plan.outputs.corpora", lfs)
        self.assertNotIn("benchmark.png", lfs)
        up = self.step("servers.py up")
        self.assertRegex(up, r"if: .*steps\.plan\.outputs\.services != ''")
        self.assertIn("steps.plan.outputs.services", up)
        self.assertNotIn("--project", up)
        self.assertNotRegex(up, r"postgres-18|mysql-8|sqlserver-2022")

    def test_A14_servers_come_down_in_an_always_step_with_the_same_out(self):
        up, down = self.step("servers.py up"), self.step("servers.py down")
        self.assertRegex(down, r"if: always\(\)")
        out_up = re.search(r"--out (\S+)", up).group(1)
        out_down = re.search(r"--out (\S+)", down).group(1)
        self.assertEqual(out_up, out_down)
        self.assertNotIn("--project", down)
        self.assertIn(out_up, self.step("tools/benchmarks/run.py --managed"))

    def test_A14_bench_rows_reaches_the_shell_only_through_env_and_is_pattern_checked(self):
        job, text = self.job()
        for number, line in enumerate(job.splitlines()):
            if "inputs.bench_rows" in line:
                self.assertRegex(line, r"^\s+[A-Z_]+: \$\{\{ inputs\.bench_rows \}\}$", line)
        self.assertGreaterEqual(job.count("inputs.bench_rows"), 3)
        check = self.step("^[a-z0-9.*,-]*$")
        self.assertIn("BENCH_ROWS", check)
        self.assertRegex(check, r"\[\[ \"\$BENCH_ROWS\" =~ \^\[a-z0-9\.\*,-\]\*\$ \]\]")
        self.assertIn("exit 1", check)
        self.assertLess(self.index("^[a-z0-9.*,-]*$"), self.index("run.py --plan"))

    def test_A14_bench_rows_is_in_the_concurrency_group(self):
        _, text = self.job()
        group = re.search(r"^concurrency:\n  group: (.*)$", text, re.M).group(1)
        self.assertIn("inputs.bench_rows", group)
        self.assertIn("inputs.bench", group)
        dispatch = re.search(r"^      bench_rows:\n(.*?)(?=^      [a-z_]+:\n|^\S)", text, re.S | re.M)
        self.assertIsNotNone(dispatch)
        self.assertIn("type: string", dispatch.group(1))


class ReferenceProject(unittest.TestCase):
    def test_A15_the_reference_project_is_not_wired_into_anything_else(self):
        efcore = os.path.join(ROOT, "tools", "benchmarks", "efcore")
        self.assertTrue(os.path.isfile(os.path.join(efcore, "EfCoreBench.csproj")))
        self.assertNotRegex(read("Darkraise Framework.slnx"), r"(?i)efcore-?bench|benchmarks/efcore")
        for pattern in ("**/*.csproj", "**/*.slnx", "**/*.sln", "**/*.props", "**/*.targets", "**/*.proj"):
            for path in glob.glob(os.path.join(ROOT, pattern), recursive=True):
                if "/obj/" in path or "/bin/" in path or "/node_modules/" in path or path.startswith(efcore + os.sep):
                    continue
                with open(path, encoding="utf-8", errors="replace") as f:
                    text = f.read()
                self.assertNotRegex(text, r"(?i)EfCoreBench", path)
        for project in ("tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj", "src/Darkraise/Darkraise.csproj"):
            self.assertNotIn("PackageReference", read(project), project)
        for props in glob.glob(os.path.join(ROOT, "Directory.*.props")):
            with open(props, encoding="utf-8") as f:
                self.assertNotIn("GlobalPackageReference", f.read(), props)


class Registers(unittest.TestCase):
    @staticmethod
    def row(path, number):
        for line in read(path).splitlines():
            cells = [c.strip() for c in line.strip().strip("|").split("|")]
            if line.startswith("|") and cells[0] == str(number):
                return cells
        raise AssertionError(f"{path} has no row {number}")

    def test_A18_media_row_6_is_done_and_names_this_epic(self):
        cells = self.row("docs/dforge/registers/2026-11-27-portable-benchmark-harness.md", 6)
        self.assertEqual(cells[4], "done")
        self.assertRegex(cells[5], r"data-benchmark-rows|data epic 9")

    def test_A18_data_programme_row_9_names_this_spec(self):
        cells = self.row("docs/dforge/registers/2026-11-28-data-programme.md", 9)
        self.assertIn("2026-11-29-data-benchmark-rows-design.md", " ".join(cells))
        self.assertTrue(os.path.isfile(os.path.join(ROOT, "docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md")))


class SeedSources(unittest.TestCase):
    def test_A19_the_reference_source_never_names_a_database_statement(self):
        efcore = os.path.join(ROOT, "tools", "benchmarks", "efcore")
        sources = [p for p in glob.glob(os.path.join(efcore, "**", "*.cs"), recursive=True)
                   if "/obj/" not in p and "/bin/" not in p]
        self.assertTrue(sources)
        for path in sources:
            with open(path, encoding="utf-8") as f:
                text = f.read().lower()
            for banned in ("create database", "drop database", "ensurecreated", "ensuredeleted", "database.migrate",
                           "create schema", "drop schema"):
                self.assertNotIn(banned, text, f"{path}: {banned}")
            for line in text.splitlines():
                if "drop table" in line:
                    self.assertTrue(any(n in line for n in ("bench_customer", "bench_insert", "inserttable", "customertable", "blobtable")), line)
            self.assertNotRegex(text, r"drop\s+(?!table)\w+")
        context = read("tools/benchmarks/efcore/BenchContext.cs")
        self.assertRegex(context, r'CustomerTable\s*=\s*"bench_customer"')
        self.assertRegex(context, r'InsertTable\s*=\s*"bench_insert"')
        self.assertRegex(context, r'BlobTable\s*=\s*"bench_blob"')


def reference_binary(test):
    path = os.environ.get("DARKRAISE_EFCORE_BENCH")
    if not path or not os.path.isfile(path):
        test.skipTest("DARKRAISE_EFCORE_BENCH is not set to a published efcore-bench")
    return path


class RealReferenceTool(unittest.TestCase):
    def setUp(self):
        self.tool = reference_binary(self)
        self.dir = tempfile.mkdtemp(dir="/dev/shm" if os.path.isdir("/dev/shm") else None)
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.db = os.path.join(self.dir, "bench.db")
        self.connection = os.path.join(self.dir, "connection.json")
        with open(self.connection, "w") as f:
            json.dump({"provider": "sqlite", "path": self.db}, f)

    def call(self, *args, timeout=300):
        return subprocess.run([self.tool, *args], capture_output=True, text=True, timeout=timeout)

    def seed(self):
        proc = self.call("seed", self.connection)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        return json.loads(proc.stdout)

    def test_A19_seed_replaces_only_its_own_tables_and_file(self):
        neighbour = os.path.join(self.dir, "neighbour.db")
        with sqlite3.connect(neighbour) as other:
            other.execute("create table keep_me (x integer)")
            other.execute("insert into keep_me values (7)")
        with open(neighbour, "rb") as f:
            before = hashlib.sha256(f.read()).hexdigest()
        with sqlite3.connect(self.db) as old:
            old.execute("create table bench_customer (junk text)")
            old.execute("create table unrelated (x integer)")
        self.assertTrue(self.seed()["serverVersion"])
        with open(neighbour, "rb") as f:
            self.assertEqual(hashlib.sha256(f.read()).hexdigest(), before)
        with sqlite3.connect(self.db) as db:
            tables = sorted(r[0] for r in db.execute("select name from sqlite_master where type = 'table' and name not like 'sqlite_%'"))
            self.assertEqual(tables, ["bench_blob", "bench_customer", "bench_insert"])
            self.assertEqual(db.execute("select count(*) from bench_customer").fetchone()[0], 10000)
            self.assertEqual(db.execute("select count(*) from bench_insert").fetchone()[0], 0)
            self.assertEqual(db.execute("select count(*), min(length(content)), max(length(content)) from bench_blob").fetchone(),
                             (16, 65536, 65536))
            columns = [r[1] for r in db.execute("pragma table_info(bench_customer)")]
            self.assertEqual(columns, ["id", "name", "email", "country", "is_active", "visits", "balance", "score",
                                       "created", "external_id", "notes"])
            indexed = [[c[2] for c in db.execute(f"pragma index_info({i[1]})")] for i in db.execute("pragma index_list(bench_customer)")]
            self.assertIn(["country", "created"], indexed)
        self.seed()

    def test_A20_a_tls_value_the_tool_cannot_honour_exits_2(self):
        for tls in ("on", "require", ""):
            with open(self.connection, "w") as f:
                json.dump({"id": "postgres-18", "provider": "postgres", "host": "127.0.0.1", "port": 1, "user": "u",
                           "password": "p", "database": "d", "tls": tls}, f)
            self.assertEqual(self.call("seed", self.connection, timeout=60).returncode, 2, tls)
            proc = self.call("orm.bykey", "--warmup", "0", "--floor", "0", "--passes", "1", "--options", '{"lookups":1000}', self.connection, timeout=60)
            self.assertEqual(proc.returncode, 2, tls + proc.stderr)

    def test_A7_a_pass_differing_from_the_dataset_exits_non_zero(self):
        self.seed()
        with sqlite3.connect(self.db) as db:
            db.execute("update bench_customer set visits = visits + 1 where id = 1")
        proc = self.call("orm.bykey", "--warmup", "0", "--floor", "0", "--passes", "1", "--options", '{"lookups":1000}', self.connection)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("checksum differs from the dataset", proc.stderr)

    def test_A9_steady_state_allocates_a_positive_amount_and_cold_start_reports_null(self):
        self.seed()
        proc = self.call("orm.bykey", "--warmup", "0", "--floor", "0", "--passes", "1", "--options", '{"lookups":1000}', self.connection)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        result = json.loads(proc.stdout)
        self.assertGreater(result["allocBytesPerOp"], 0)
        cold = self.call("orm.coldstart", "--warmup", "0", "--floor", "0", "--passes", "1", "--options", "{}", self.connection)
        self.assertEqual(cold.returncode, 0, cold.stderr)
        lines = cold.stdout.splitlines()
        self.assertEqual(lines[0], "first-row")
        self.assertIsNone(json.loads(lines[1])["allocBytesPerOp"])
        self.assertEqual(json.loads(lines[1])["passesMs"], [])


class RealThroughRunPy(unittest.TestCase):
    def test_A8_A9_cold_start_and_allocation_through_run_py_on_sqlite(self):
        tool = reference_binary(self)
        box = Sandbox(self)
        with open(REAL_TABLE, encoding="utf-8") as f:
            real = json.load(f)
        box.table["rows"] = [r for r in real["rows"] if r["id"] in ("data.sqlite.orm.coldstart", "data.sqlite.orm.bykey")]
        box.table["natives"]["efcore"] = {"source": tool, "build": "ln -sf {source} {out}", "tools": []}
        box.config["list"] = []
        proc = box.run("--rows", "data.sqlite.orm.coldstart,data.sqlite.orm.bykey", timeout=900)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        cold = box.row("data.sqlite.orm.coldstart")
        bykey = box.row("data.sqlite.orm.bykey")
        self.assertEqual(len(cold["passesMs"]["native"][0]), 1)
        self.assertGreater(cold["passesMs"]["native"][0][0], 0)
        self.assertIsNone(cold["allocBytesPerOp"]["native"])
        self.assertGreater(bykey["allocBytesPerOp"]["native"], 0)
        self.assertTrue(cold["pending"] and bykey["pending"])
        self.assertIsNone(bykey["ratio"])
        natives = box.report()["toolchain"]["natives"]["efcore"]
        self.assertTrue(natives["versions"]["packages"])
        self.assertEqual(ledger(self, box)[0].returncode, 0)


if __name__ == "__main__":
    unittest.main()
