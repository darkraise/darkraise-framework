import contextlib
import hashlib
import importlib.util
import io
import json
import math
import os
import platform
import re
import shutil
import signal
import socket
import statistics
import subprocess
import sys
import tempfile
import textwrap
import time
import unittest
import xml.etree.ElementTree as ET
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
REAL_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
DATA_PROVIDERS = ("postgres", "mysql", "sqlserver", "sqlite")
DATA_OPTIONS = {
    "orm.coldstart": {},
    "orm.bykey": {"lookups": 1000},
    "orm.list": {"rows": 1000, "queries": 20},
    "orm.list-tracked": {"rows": 1000, "queries": 20},
    "orm.page": {"pageSize": 50, "pages": 100},
    "orm.projection": {"rows": 1000, "queries": 20},
    "orm.insert": {"batch": 100, "batches": 10},
    "orm.update": {"batch": 100, "batches": 10},
    "orm.projection-wide": {"rows": 1000, "queries": 20},
    "orm.blob": {"rows": 16, "queries": 20},
    "driver.bykey": {"lookups": 1000},
    "driver.list": {"rows": 1000, "queries": 20},
    "driver.insert": {"batch": 100, "batches": 10},
}
JPEG_ROWS = ["jpeg.decode", "jpeg.decode.progressive", "jpeg.decode.scaled8", "jpeg.encode", "jpeg.encode.progressive"]
BENCH_PROJECT = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "Darkraise.Benchmarks.csproj")

SPEC_TABLE = {
    "schemaVersion": 1,
    "natives": {
        "png": {
            "source": "tools/benchmarks/png_bench.c",
            "build": "cc -O2 -o {out} {source} $(pkg-config --cflags --libs libpng zlib)",
            "tools": ["cc=gcc", "pkg-config=pkg-config", "pkg:libpng=libpng-dev"],
        }
    },
    "rows": [
        {"id": "png.decode", "corpus": "benchmark.png", "native": "png", "operation": "decode", "compare": "exact",
         "options": {}, "bar": 2.0, "gated": False},
        {"id": "png.encode", "corpus": "benchmark.png", "native": "png", "operation": "encode", "compare": "exact",
         "options": {}, "bar": 2.0, "gated": False},
    ],
}

# One script for both sides. A behaviour is looked up as config[side][<row id or operation>] over
# config[side]["default"]; "passesMs" and "checksum" may be a list indexed by this side's call number for that row.
# The "old" stub is a second managed build with a behaviour of its own.
STUB = textwrap.dedent(
    '''\
    #!/usr/bin/env python3
    import json, os, sys, time
    BUILD = "%s"
    SIDE = "native" if BUILD == "native" else "managed"
    stub = os.environ["BENCH_STUB"]
    with open(os.path.join(stub, "config.json")) as f:
        config = json.load(f)
    args = sys.argv[1:]
    if SIDE == "managed" and args == ["list"]:
        for line in config.get("list", []):
            print(line)
        sys.exit(config.get("listExit", 0))
    if SIDE == "native" and args[:1] == ["seed"]:
        with open(args[1]) as f:
            connection = json.load(f)
        provider = connection["provider"]
        with open(os.path.join(stub, "calls.log"), "a") as f:
            f.write(f"native seed {provider}\\n")
        behaviour = dict(config.get("seed", {}).get("default", {}))
        behaviour.update(config.get("seed", {}).get(provider, {}))
        if "path" in connection:
            with open(connection["path"], "w") as f:
                f.write("db")
            with open(os.path.join(stub, "seeded-paths.log"), "a") as f:
                f.write(f"{connection['path']} {os.path.exists(connection['path'])}\\n")
        for line in behaviour.get("stderr", []):
            print(line, file=sys.stderr)
        if behaviour.get("exit", 0):
            sys.exit(behaviour["exit"])
        print(json.dumps({"serverVersion": behaviour.get("serverVersion", "1.0 " + provider)}))
        sys.exit(0)
    if SIDE == "native" and args[:1] in (["serve"], ["check"], ["stop"]):
        verb, directory = args
        with open(os.path.join(stub, "calls.log"), "a") as f:
            f.write(f"native {verb} {os.path.isdir(directory)}\\n")
        behaviour = config.get(verb, {})
        if verb == "serve" and not behaviour.get("noConnection"):
            path = os.path.join(directory, "ssh-connection.json")
            with open(os.open(path, os.O_WRONLY | os.O_CREAT, 0o600), "w") as f:
                json.dump({"host": "127.0.0.1"}, f)
        for line in behaviour.get("stderr", []):
            print(line, file=sys.stderr, flush=True)
        time.sleep(behaviour.get("sleep", 0))
        started = {"serverVersion": "OpenSSH_10.6p2", "address": "127.0.0.1:40022", "cpuset": "0-1"}
        if verb == "serve":
            print(behaviour.get("raw", json.dumps(started)))
        sys.exit(behaviour.get("exit", 0))
    if SIDE == "managed":
        row, rest = args[1], args[2:]
    else:
        row, rest = args[0], args[1:]
    options = {}
    while rest and rest[0].startswith("--"):
        options[rest[0]], rest = rest[1], rest[2:]
    files = rest
    passes = int(options["--passes"])
    log = os.path.join(stub, "calls.log")
    previous = []
    if os.path.exists(log):
        with open(log) as f:
            previous = [line.split()[:2] for line in f]
    call = previous.count([BUILD, row])
    with open(log, "a") as f:
        cpus = ",".join(str(c) for c in sorted(os.sched_getaffinity(0)))
        names = ",".join(os.path.basename(p) for p in files)
        f.write(f"{BUILD} {row} cpus={cpus} passes={passes} files={names}\\n")
    behaviour = dict(config.get(BUILD, {}).get("default", {}))
    behaviour.update(config.get(BUILD, {}).get(row, {}))
    if behaviour.get("stderrFirst"):
        for line in behaviour.get("stderr", []):
            print(line, file=sys.stderr, flush=True)
    if behaviour.get("recordInputs"):
        record = []
        for path in files:
            with open(path) as f:
                record.append({"name": os.path.basename(path), "mode": os.stat(path).st_mode & 0o777, "content": json.load(f)})
        with open(os.path.join(stub, "inputs.jsonl"), "a") as f:
            f.write(json.dumps(record) + "\\n")
    if "copyFile" in behaviour:
        import shutil
        shutil.copyfile(*behaviour["copyFile"])
    time.sleep(behaviour.get("sleep", 0))
    if not behaviour.get("stderrFirst"):
        for line in behaviour.get("stderr", []):
            print(line, file=sys.stderr)
    if behaviour.get("exit", 0):
        sys.exit(behaviour["exit"])
    if "raw" in behaviour:
        sys.stdout.write(behaviour["raw"])
        sys.exit(0)
    def pick(value):
        if isinstance(value, list) and value and isinstance(value[0], (list, str)):
            return value[call %% len(value)]
        return value
    encode = row.endswith("encode")
    named = row if SIDE == "managed" else "png." + row
    for path in files:
        if SIDE == "native" and os.path.basename(path).startswith("connection-"):
            with open(path) as f:
                named = "data." + json.load(f)["provider"] + "." + row
        if SIDE == "native" and os.path.basename(path) == "ssh-connection.json":
            named = "openssh." + row
    result = {
        "row": behaviour.get("row", named),
        "side": behaviour.get("side", SIDE),
        "passesMs": pick(behaviour.get("passesMs", [1.0] * passes)),
        "checksum": pick(behaviour.get("checksum", "1111111111111111")),
        "bytesOut": pick(behaviour.get("bytesOut", [10] * len(files) if encode else None)),
    }
    if SIDE == "managed":
        result["runtime"] = ".NET 10.0.0"
        result["aot"] = behaviour.get("aot", True)
        result["simd"] = {"vector128": True, "vector256": False}
    else:
        result["library"] = "libpng 1.6.0"
        result["zlib"] = "1.0"
        if "settings" in behaviour:
            result["settings"] = behaviour["settings"]
    if SIDE == "native":
        result["allocBytesPerOp"] = 64
    if "--floor" in options:
        result["floorMs"] = int(options["--floor"])
        result["warmupMs"] = pick(behaviour.get("warmupMs", [result["passesMs"][-1]] * 7))
        result["warmupCpuMs"] = [100.0 * (i + 1) for i in range(len(result["warmupMs"]))]
    if "alloc" in behaviour:
        result["allocBytesPerOp"] = behaviour["alloc"][call %% len(behaviour["alloc"])]
    if behaviour.get("noAlloc"):
        del result["allocBytesPerOp"]
    result.update(behaviour.get("extra", {}))
    print(json.dumps(result))
    '''
)


V3_FLAGS = ("avx2", "bmi1", "bmi2", "fma", "abm", "movbe")
FIXTURE_CPU = "Fixture CPU"
X86_HOST = platform.machine() in ("x86_64", "AMD64")


def cpuinfo_text(flags):
    return f"processor\t: 0\nmodel name\t: {FIXTURE_CPU}\nflags\t\t: fpu sse2 {' '.join(flags)}\n"


def environment(stub, overrides=None):
    # CI sets GITHUB_RUN_ATTEMPT in every job; a test that needs it passes it as an override.
    env = {k: v for k, v in os.environ.items() if k not in ("GITHUB_RUN_ID", "GITHUB_SHA", "GITHUB_RUN_ATTEMPT")}
    env["BENCH_STUB"] = stub
    # The run reads the fixture's CPU file, never the host's, so a host without x86-64-v3 runs the tests too.
    env["BENCH_CPUINFO"] = os.path.join(stub, "cpuinfo")
    env.update(overrides or {})
    return env


class Fixture:
    """A temporary assets root, row table, stubs and stub configuration."""

    def __init__(self, test):
        self.dir = tempfile.mkdtemp()
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.assets = os.path.join(self.dir, "assets")
        self.images = os.path.join(self.assets, "benchmark", "png", "images")
        os.makedirs(self.images)
        register = {"schemaVersion": 1, "assets": [{"id": "benchmark.png", "kind": "corpus", "pathGlob": "benchmark/png/**",
                                                    "storage": "lfs", "gate": "milestone"}]}
        self.write_json(os.path.join(self.assets, "register.json"), register)
        self.files = {"a.png": b"aaaa-png", "b.png": b"bbbbbb-png"}
        for name, data in self.files.items():
            with open(os.path.join(self.images, name), "wb") as f:
                f.write(data)
        self.pin()
        self.managed = self.stub("managed")
        native = self.stub("native")
        self.table = json.loads(json.dumps(SPEC_TABLE))
        self.table["natives"]["png"] = {"source": native, "build": "cp {source} {out}", "tools": ["cc=gcc"]}
        self.table_path = os.path.join(self.dir, "rows.json")
        self.config = {"list": [row["id"] for row in self.table["rows"]]}
        self.out = os.path.join(self.dir, "report.json")
        self.calls = os.path.join(self.dir, "calls.log")
        self.cpuinfo = os.path.join(self.dir, "cpuinfo")
        with open(self.cpuinfo, "w") as f:
            f.write(cpuinfo_text(V3_FLAGS))

    def pins(self):
        return [{"name": n, "size": len(d), "sha256": hashlib.sha256(d).hexdigest()} for n, d in sorted(self.files.items())]

    def pin(self, files=None):
        files = files if files is not None else self.pins()
        self.write_json(os.path.join(self.assets, "benchmark", "png", "source.json"), {"schemaVersion": 1, "files": files})

    def stub(self, side):
        path = os.path.join(self.dir, f"{side}_stub.py")
        with open(path, "w") as f:
            f.write(STUB % side)
        os.chmod(path, 0o755)
        return path

    @staticmethod
    def write_json(path, value):
        with open(path, "w") as f:
            json.dump(value, f)

    def run(self, *extra, managed=True, table=True, raw_table=None, timeout=120, env=None):
        if raw_table is None:
            self.write_json(self.table_path, self.table)
        else:
            with open(self.table_path, "w") as f:
                f.write(raw_table)
        self.write_json(os.path.join(self.dir, "config.json"), self.config)
        args = [sys.executable, RUN]
        if managed:
            args += ["--managed", self.managed, "--out", self.out, "--assets-root", self.assets]
        if table:
            args += ["--table", self.table_path]
        args += list(extra)
        return subprocess.run(args, capture_output=True, text=True, timeout=timeout, env=environment(self.dir, env))

    def run_here(self, *extra, module=None):
        """run.py's run() in this process: (exit code, stdout); patch the module before passing it."""
        self.write_json(self.table_path, self.table)
        self.write_json(os.path.join(self.dir, "config.json"), self.config)
        module = module or load_run_module()
        args = module.parse(["--managed", self.managed, "--out", self.out, "--assets-root", self.assets,
                             "--table", self.table_path, *extra])
        out = io.StringIO()
        with mock.patch.dict(os.environ, environment(self.dir), clear=True), contextlib.redirect_stdout(out):
            code = module.run(args)
        return code, out.getvalue()

    def report(self):
        with open(self.out) as f:
            return json.load(f)

    def row(self, report, row_id):
        return next(row for row in report["rows"] if row["id"] == row_id)

    def call_lines(self):
        if not os.path.exists(self.calls):
            return []
        with open(self.calls) as f:
            return f.read().splitlines()


class RowTableTests(unittest.TestCase):
    def test_real_table_holds_the_png_and_data_rows(self):
        with open(REAL_TABLE, encoding="utf-8") as f:
            table = json.load(f)
        self.assertEqual(table["natives"]["png"], SPEC_TABLE["natives"]["png"])
        self.assertEqual(table["rows"][:2], SPEC_TABLE["rows"])
        self.assertEqual(table["servers"], {"postgres": "postgres-18", "mysql": "mysql-8.4", "sqlserver": "sqlserver-2022"})
        with open(os.path.join(ROOT, "tools", "data", "compose.yml"), encoding="utf-8") as f:
            services = json.load(f)["services"]
        for service in table["servers"].values():
            self.assertIn(service, services)
        self.assertEqual(table["natives"]["efcore"]["source"], "tools/benchmarks/efcore/EfCoreBench.csproj")
        self.assertEqual(table["natives"]["efcore"]["tools"], [])
        self.assertEqual([row["id"] for row in table["rows"] if row["native"] == "jpeg"], JPEG_ROWS)
        self.assertEqual([row["id"] for row in table["rows"][2:7]], JPEG_ROWS)
        data = [row for row in table["rows"] if row["id"].startswith("data.")]
        self.assertEqual([row["id"] for row in data], [f"data.{p}.{op}" for p in DATA_PROVIDERS for op in DATA_OPTIONS])
        for row in data:
            provider, operation = row["id"].split(".", 2)[1:]
            self.assertEqual(row, {"id": row["id"], "corpus": None, "native": "efcore", "operation": operation,
                                   "compare": "exact", "options": DATA_OPTIONS[operation],
                                   "bar": 0.5 if operation == "orm.coldstart" else 1.2, "gated": False,
                                   "provider": provider,
                                   **({} if row["id"].startswith(("data.postgres.driver.", "data.postgres.orm.", "data.mysql.driver.",
                                                                    "data.mysql.orm.", "data.sqlserver."))
                                      else {"managed": "pending"})})
        bench = os.path.join(ROOT, "tests", "Darkraise.Benchmarks")
        with open(os.path.join(bench, "Rows", "SqlServerDriverRows.cs"), encoding="utf-8") as f:
            rows_source = f.read()
        with open(os.path.join(bench, "BenchCommand.cs"), encoding="utf-8") as f:
            command_source = f.read()
        for name, operation in (("ByKey", "bykey"), ("List", "list"), ("Insert", "insert")):
            self.assertIn(f'public const string {name}Id = "data.sqlserver.driver.{operation}";', rows_source)
            self.assertIn(f"new(SqlServerDriverRows.{name}Id, SqlServerDriverRows.{name}Async, TakesOptions: true)",
                          command_source)

    def test_table_rejects_bad_data_rows(self):
        module = load_run_module()
        good = {"id": "data.sqlite.orm.bykey", "corpus": None, "native": "png", "operation": "orm.bykey",
                "compare": "exact", "options": {}, "bar": 1.2, "gated": False, "provider": "sqlite", "managed": "pending"}
        bad_rows = [
            {k: v for k, v in good.items() if k != "provider"},
            {**good, "provider": "oracle"},
            {**good, "managed": "ready"},
            {**good, "id": "data.postgres.orm.bykey", "provider": "postgres"},
        ]
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, True)
        path = os.path.join(directory, "rows.json")
        for bad in [None, *bad_rows]:
            table = json.loads(json.dumps(SPEC_TABLE))
            table["rows"].append(good if bad is None else bad)
            with open(path, "w") as f:
                json.dump(table, f)
            if bad is None:
                module.load_table(path)
            else:
                with self.assertRaises(ValueError, msg=json.dumps(bad)):
                    module.load_table(path)


class SelectionTests(unittest.TestCase):
    def plan(self, *extra):
        return subprocess.run([sys.executable, RUN, "--plan", *extra], capture_output=True, text=True, timeout=120)

    def test_prefix_selection(self):
        module = load_run_module()
        with open(REAL_TABLE, encoding="utf-8") as f:
            ids = [row["id"] for row in json.load(f)["rows"]]
        self.assertEqual(module.select_rows(ids, "data.postgres.*"), [f"data.postgres.{op}" for op in DATA_OPTIONS])
        self.assertEqual(len(module.select_rows(ids, "png.decode,data.sqlite.orm.*")), 11)
        self.assertEqual(module.select_rows(ids, ""), ids)
        self.assertEqual(module.select_rows(ids, None), ids)
        for spec in ("data.nope.*", "nope"):
            with self.assertRaises(module.BadArguments):
                module.select_rows(ids, spec)
            fixture = Fixture(self)
            proc = fixture.run("--rows", spec)
            self.assertEqual(proc.returncode, 2, proc.stderr)
            self.assertFalse(os.path.exists(fixture.out))
        fixture = Fixture(self)
        self.assertEqual(fixture.run().returncode, 0)
        absent = [row["id"] for row in fixture.report()["rows"]]
        self.assertEqual(fixture.run("--rows", "").returncode, 0)
        self.assertEqual([row["id"] for row in fixture.report()["rows"]], absent)
        self.assertEqual(self.plan("--rows", "").stdout, self.plan().stdout)

    def test_plan_prints_corpora_and_services(self):
        proc = self.plan("--rows", "data.postgres.*,data.sqlite.*")
        self.assertEqual((proc.returncode, proc.stdout), (0, "corpora: \nservices: postgres-18\n"), proc.stderr)
        proc = self.plan("--rows", "png.decode")
        self.assertEqual((proc.returncode, proc.stdout), (0, "corpora: benchmark.png\nservices: \n"), proc.stderr)
        proc = self.plan()
        self.assertEqual(
            (proc.returncode, proc.stdout),
            (0, "corpora: benchmark.colour benchmark.gif benchmark.jbig2 benchmark.jpeg benchmark.png benchmark.raw "
                "benchmark.raw-vendor benchmark.resample benchmark.serve benchmark.simple benchmark.webp\n"
                "services: mysql-8.4 postgres-18 sqlserver-2022\n"),
            proc.stderr,
        )

    def test_plan_refuses_what_the_run_would(self):
        for extra, message in (
            (["--mode", "nonsense"], "unknown mode nonsense"),
            (["--mode", "compare"], "--mode compare needs --old"),
            (["--minutes", "nan"], "--floor and --minutes must be at least 0"),
        ):
            with self.subTest(extra):
                proc = self.plan("--rows", "data.sqlite.*", *extra)
                self.assertEqual((proc.returncode, proc.stdout), (2, ""), proc.stderr)
                self.assertIn(message, proc.stderr)
        with self.subTest("the words the workflow may pass"):
            for mode in ("", "settle"):
                self.assertEqual(self.plan("--rows", "data.sqlite.*", "--mode", mode, "--minutes", "240").returncode, 0)

    def test_plan_refuses_first_rounds_longer_than_the_time_limit(self):
        # Five rounds of the twelve steady rows of one provider at a floor of a minute take an hour of warm-up.
        hour = ["--rows", "data.sqlite.*", "--floor", "60000", "--minutes"]
        proc = self.plan(*hour, "60")
        self.assertEqual((proc.returncode, proc.stdout), (2, ""), proc.stderr)
        self.assertIn("5 rounds of 12 data rows warm their reference up for 60 minutes", proc.stderr)
        self.assertIn("one provider at a time", proc.stderr)
        self.assertEqual(self.plan(*hour, "61").returncode, 0)
        self.assertEqual(self.plan(*hour, "60", "--mode", "settle").returncode, 0)
        self.assertEqual(self.plan("--rows", "png.decode", "--minutes", "0").returncode, 0)

    def test_the_workflows_time_limit_takes_the_rows_of_one_provider(self):
        for provider in ("postgres", "mysql", "sqlserver", "sqlite"):
            with self.subTest(provider):
                self.assertEqual(self.plan("--rows", f"data.{provider}.*", "--minutes", "240").returncode, 0)
        proc = self.plan("--minutes", "240")
        self.assertEqual((proc.returncode, proc.stdout), (2, ""), proc.stderr)
        self.assertIn("one provider at a time", proc.stderr)

    def test_tools_line(self):
        proc = subprocess.run([sys.executable, RUN, "--tools"], capture_output=True, text=True, timeout=120)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual(
            proc.stdout.strip(),
            "cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev cmake nasm c++=g++ make perl pkg:libcrypto=libssl-dev clang "
            "pkg:zlib=zlib1g-dev python3 git-lfs taskset=util-linux",
        )
        fixture = Fixture(self)
        fixture.table["natives"]["other"] = {"source": "x.c", "build": "true", "tools": ["cc=gcc", "make"]}
        proc = fixture.run("--tools", managed=False)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual(proc.stdout.split().count("cc=gcc"), 1, proc.stdout)
        self.assertIn("make", proc.stdout.split())


WEBP_ROWS = ["webp.decode.lossy", "webp.decode.lossless", "webp.decode.alpha", "webp.decode.anim", "webp.encode.lossy",
             "webp.encode.lossless"]
WEBP_ENCODE_SOURCE = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "webp-encode", "source.json")
BENCH_README = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "README.md")


class WebPBenchTests(unittest.TestCase):
    @staticmethod
    def load():
        with open(REAL_TABLE, encoding="utf-8") as f:
            table = json.load(f)
        with open(WEBP_ENCODE_SOURCE, encoding="utf-8") as f:
            source = json.load(f)
        return table, source

    @staticmethod
    def encode_native(source):
        return "webp" if source["simdOnMatches"] else "webp-simd-off"

    def test_webp_native_build(self):
        table, source = self.load()
        native = table["natives"]["webp"]
        self.assertEqual(native["source"], "tools/benchmarks/webp_bench.c")
        build = native["build"]
        libraries = {entry["name"]: entry for entry in source["sources"] if entry["kind"] == "library"}
        for name in ("libwebp", "optimized-routines"):
            with self.subTest(name):
                self.assertIn(libraries[name]["url"], build)
                self.assertRegex(build, re.escape(libraries[name]["sha256"]) + r'  [^|]*\| sha256sum -c')
        for flag in source["notes"]["simdOffFlags"]:
            self.assertNotIn(flag, build)
        self.assertNotIn("-march", build)
        maths = [part for part in re.split(r"&&|;", build) if '"$m/$f"' in part]
        self.assertEqual(len(maths), 1, build)
        self.assertIn("-ffp-contract=off", maths[0])
        self.assertIn("{source}", build)
        self.assertIn("{out}", build)
        with open(BENCH_README, encoding="utf-8") as f:
            readme = f.read()
        self.assertIn("simdOnMatches", readme)
        encodes = [row for row in table["rows"] if row["id"].startswith("webp.encode.")]
        self.assertEqual({row["native"] for row in encodes}, {self.encode_native(source)})
        if not source["simdOnMatches"]:
            off = table["natives"]["webp-simd-off"]["build"]
            for flag in source["notes"]["simdOffFlags"]:
                self.assertIn(flag, off)
            self.assertIn("webp-simd-off", readme)

    def test_webp_rows_plan(self):
        table, source = self.load()
        module = load_run_module()
        ids = [row["id"] for row in table["rows"]]
        self.assertEqual(module.select_rows(ids, "webp.*"), WEBP_ROWS)
        for row in table["rows"]:
            if row["id"] in WEBP_ROWS:
                encode = row["id"].startswith("webp.encode.")
                self.assertEqual(row["native"], self.encode_native(source) if encode else "webp")
        proc = subprocess.run([sys.executable, RUN, "--plan", "--rows", "webp.*"], capture_output=True, text=True,
                              timeout=120)
        self.assertEqual((proc.returncode, proc.stdout), (0, "corpora: benchmark.webp\nservices: \n"), proc.stderr)


SIMPLE_ROWS = ["bmp.decode", "bmp.encode", "tga.decode", "tga.encode", "pnm.decode", "pnm.encode", "qoi.decode",
               "qoi.encode"]
CONFORMANCE = os.path.join(ROOT, "tests", "assets", "verification", "conformance")


class SimpleBenchTests(unittest.TestCase):
    @staticmethod
    def load():
        with open(REAL_TABLE, encoding="utf-8") as f:
            return json.load(f)

    def test_simple_native_build(self):
        native = self.load()["natives"]["simple"]
        self.assertEqual(native["source"], "tools/benchmarks/simple_bench.c")
        self.assertEqual(native["tools"], ["cc=gcc"])
        self.assertNotIn("lossy", native)
        build = native["build"]
        pinned = []
        for corpus in ("bmp", "tga", "pnm", "qoi"):
            with open(os.path.join(CONFORMANCE, corpus, "source.json"), encoding="utf-8") as f:
                sources = json.load(f)["sources"]
            self.assertTrue(sources, corpus)
            for entry in sources:
                with self.subTest(entry["name"]):
                    self.assertIn(entry["url"], build)
                    self.assertRegex(build, re.escape(entry["sha256"]) + r'  [^|]*\| sha256sum -c')
                    pinned.append(entry["name"])
        self.assertEqual(sorted(pinned), ["libnsbmp", "netpbm", "qoi.h", "stb_image.h", "stb_image_write.h"])
        self.assertNotIn("-march", build)
        self.assertIn("{source}", build)
        self.assertIn("{out}", build)

    def test_simple_rows_plan(self):
        table = self.load()
        module = load_run_module()
        ids = [row["id"] for row in table["rows"]]
        self.assertEqual(module.select_rows(ids, "bmp.*,tga.*,pnm.*,qoi.*"), SIMPLE_ROWS)
        for row in table["rows"]:
            if row["id"] in SIMPLE_ROWS:
                with self.subTest(row["id"]):
                    self.assertEqual((row["native"], row["corpus"]), ("simple", "benchmark.simple"))
        proc = subprocess.run([sys.executable, RUN, "--plan", "--rows", "bmp.*,tga.*,pnm.*,qoi.*"], capture_output=True,
                              text=True, timeout=120)
        self.assertEqual((proc.returncode, proc.stdout), (0, "corpora: benchmark.simple\nservices: \n"), proc.stderr)

    def test_byte_checksum_rows_skip_the_pixel_check(self):
        module = load_run_module()
        table = {"natives": {"n": {"source": "n.c", "build": "true"}}}

        def rows(options):
            def row(row_id, operation, checksum, row_options):
                spec = {"id": row_id, "corpus": "c", "native": "n", "operation": operation, "options": row_options}
                return {"id": row_id, "spec": spec, "error": None, "results": {"managed": [{"checksum": checksum}]}}
            return [row("x.decode", "decode", "a", {}), row("x.encode", "encode", "b", options)]

        with contextlib.redirect_stdout(io.StringIO()):
            pixels = rows({})
            module.check_encodes(table, pixels)
            bytes_checked = rows({"checksum": "bytes"})
            module.check_encodes(table, bytes_checked)
            other = rows({"checksum": "pixels"})
            module.check_encodes(table, other)
        self.assertEqual(pixels[1]["error"], "encode checksum b differs from the decode checksum a")
        self.assertIsNone(pixels[0]["error"])
        self.assertIsNone(bytes_checked[1]["error"])
        self.assertEqual(other[1]["error"], "encode checksum b differs from the decode checksum a")


class PreflightTests(unittest.TestCase):
    def run_with_a_row_not_listed(self):
        fixture = Fixture(self)
        fixture.config["list"] = ["png.decode"]
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stderr)
        report = fixture.report()
        self.assertEqual(report["errors"], ["row png.encode is in the table but darkraise-bench does not list it"])
        self.assertEqual(report["rows"], [])
        self.assertEqual(fixture.call_lines(), [])
        return fixture

    def test_listed_row_not_in_table(self):
        fixture = Fixture(self)
        fixture.config["list"] = ["png.decode", "png.encode", "png.extra"]
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stderr)
        report = fixture.report()
        self.assertIn("row png.extra is listed by darkraise-bench but not in the table", report["errors"])
        self.assertEqual(report["rows"], [])
        self.assertEqual(fixture.call_lines(), [])

    def test_errors_tied_to_no_row(self):
        with self.subTest("unreadable table"):
            fixture = Fixture(self)
            proc = fixture.run(raw_table="{")
            self.assertEqual(proc.returncode, 1, proc.stderr)
            report = fixture.report()
            self.assertEqual(len(report["errors"]), 1, report["errors"])
            self.assertTrue(report["errors"][0].startswith("cannot read the table: "), report["errors"])
            self.assertEqual(report["rows"], [])
            self.assertEqual(fixture.call_lines(), [])
        with self.subTest("list fails"):
            fixture = Fixture(self)
            fixture.config["listExit"] = 5
            proc = fixture.run()
            self.assertEqual(proc.returncode, 1, proc.stderr)
            report = fixture.report()
            self.assertEqual(report["errors"], ["darkraise-bench list failed: exit 5"])
            self.assertEqual(report["rows"], [])
            self.assertEqual(fixture.call_lines(), [])

    def test_compare_mode_not_implemented(self):
        fixture = Fixture(self)
        fixture.table["rows"][1]["compare"] = "tolerance:x"
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stderr)
        report = fixture.report()
        self.assertEqual(fixture.row(report, "png.encode")["error"], "compare mode tolerance:x is not implemented")
        self.assertIsNone(fixture.row(report, "png.decode")["error"])

    def test_input_checks(self):
        cases = [
            ("missing", "input missing: c.png"),
            ("short", "input not fetched (LFS pointer or wrong size): b.png"),
            ("unpinned", "input not pinned in source.json: d.png"),
        ]
        for case, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                pins = fixture.pins()
                if case == "missing":
                    pins.append({"name": "c.png", "size": 3, "sha256": "0" * 64})
                elif case == "short":
                    pins[1]["size"] += 3
                else:
                    with open(os.path.join(fixture.images, "d.png"), "wb") as f:
                        f.write(b"d")
                fixture.pin(pins)
                proc = fixture.run()
                self.assertEqual(proc.returncode, 1, proc.stderr)
                report = fixture.report()
                for row_id in ("png.decode", "png.encode"):
                    error = fixture.row(report, row_id)["error"]
                    self.assertIsNotNone(error)
                    self.assertTrue(error.startswith(message), error)
                self.assertEqual(fixture.call_lines(), [])

    def test_corpus_sha256_mismatch_is_refused(self):
        cases = [
            ("same size, other bytes", None, "input does not match its sha256 pin: a.png"),
            ("no hash", "sizes only", "input not pinned by hash: a.png"),
        ]
        for case, pins, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                if pins == "sizes only":
                    fixture.pin([{"name": n, "size": len(d)} for n, d in sorted(fixture.files.items())])
                else:
                    fixture.pin(pins)
                if pins is None:
                    with open(os.path.join(fixture.images, "a.png"), "wb") as f:
                        f.write(b"zzzz-png")
                proc = fixture.run()
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                report = fixture.report()
                for row_id in ("png.decode", "png.encode"):
                    self.assertEqual(fixture.row(report, row_id)["error"], message)
                self.assertEqual(fixture.call_lines(), [])

    def test_build_paths_are_quoted(self):
        fixture = Fixture(self)
        spaced = os.path.join(fixture.dir, "with space $x")
        os.makedirs(spaced)
        source = os.path.join(spaced, "native_stub.py")
        shutil.copy(fixture.table["natives"]["png"]["source"], source)
        fixture.table["natives"]["png"]["source"] = source
        proc = fixture.run("--rows", "png.decode")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertIsNone(fixture.row(fixture.report(), "png.decode")["error"])
        self.assertTrue(any(line.startswith("native decode ") for line in fixture.call_lines()), fixture.call_lines())

    def test_native_build_failure_keeps_stderr(self):
        fixture = Fixture(self)
        fixture.table["natives"]["png"]["build"] = 'for i in $(seq 1 25); do echo "line $i" >&2; done; exit 4'
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stderr)
        report = fixture.report()
        for row_id in ("png.decode", "png.encode"):
            error = fixture.row(report, row_id)["error"]
            self.assertTrue(error.startswith("native png failed to build: exit 4"), error)
            lines = error.splitlines()
            self.assertIn("line 25", lines)
            self.assertIn("line 6", lines)
            self.assertNotIn("line 5", lines)
        stdout = proc.stdout.splitlines()
        self.assertIn("::error::png.decode build: native png failed to build: exit 4", stdout)
        self.assertIn("::error::line 25", stdout)

    def test_bad_arguments(self):
        fixture = Fixture(self)
        proc = fixture.run("--rows", "png.nope")
        self.assertEqual(proc.returncode, 2)
        self.assertIn("unknown row png.nope", proc.stderr)
        proc = fixture.run(managed=False)
        self.assertEqual(proc.returncode, 2)

    def test_report_written_on_failure(self):
        fixture = self.run_with_a_row_not_listed()
        report = fixture.report()
        self.assertEqual(report["schemaVersion"], 1)
        self.assertEqual(report["runId"], "local")
        self.assertRegex(report["commit"], r"^[0-9a-f]{40}$")
        self.assertTrue(report["startedUtc"].endswith("Z"), report["startedUtc"])
        self.assertTrue(re.match(r"^\d{4}-\d\d-\d\dT", report["startedUtc"]), report["startedUtc"])


def set_row(key, value):
    return lambda table: table["rows"][0].__setitem__(key, value)


def set_native(key, value):
    return lambda table: table["natives"]["png"].__setitem__(key, value)


def rename_native(table):
    table["natives"]["../x"] = table["natives"].pop("png")
    for row in table["rows"]:
        row["native"] = "../x"


class TableTypeTests(unittest.TestCase):
    CASES = [
        ("list id", set_row("id", ["png.decode"]), "id"),
        ("non-string corpus", set_row("corpus", 5), "corpus"),
        ("string bar", set_row("bar", "2.0"), "bar"),
        ("boolean bar", set_row("bar", True), "bar"),
        ("zero bar", set_row("bar", 0), "bar"),
        ("infinite bar", set_row("bar", float("inf")), "bar"),
        ("huge integer bar", set_row("bar", 10**400), "bar"),
        ("list native", set_row("native", ["png"]), "native"),
        ("non-string operation", set_row("operation", 1), "operation"),
        ("non-string compare", set_row("compare", None), "compare"),
        ("string tools", set_native("tools", "cc=gcc"), "tools"),
        ("non-boolean gated", set_row("gated", "no"), "gated"),
        ("non-object options", set_row("options", []), "options"),
        ("non-string source", set_native("source", 1), "source"),
        ("non-string build", set_native("build", ["cp"]), "build"),
        ("natives key ../x", rename_native, "../x"),
    ] + [(f"tool spec {spec}", set_native("tools", ["cc=gcc", spec]), spec)
         for spec in ("-x", "a=-x", "pkg:-x=y", "pkg:x=-y", "pkg:x*=y")]

    def test_bad_types_are_harness_errors(self):
        for case, change, key in self.CASES:
            with self.subTest(case):
                fixture = Fixture(self)
                change(fixture.table)
                proc = fixture.run()
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                self.assertNotIn("Traceback", proc.stderr)
                report = fixture.report()
                self.assertEqual(len(report["errors"]), 1, report["errors"])
                self.assertTrue(report["errors"][0].startswith("cannot read the table: "), report["errors"])
                self.assertIn(key, report["errors"][0])
                self.assertEqual(report["rows"], [])
                self.assertEqual(fixture.call_lines(), [])

    def test_tools_refuses_a_bad_tool_spec(self):
        fixture = Fixture(self)
        fixture.table["natives"]["png"]["tools"] = ["-x"]
        proc = fixture.run("--tools", managed=False)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertNotIn("Traceback", proc.stderr)
        self.assertIn("-x", proc.stderr)
        self.assertEqual(proc.stdout, "")


HOST_KEYS = {"hostname", "system", "cpu", "cpuinfoPath", "logicalCpus", "memTotalKb", "kernel", "os", "virtualization",
             "pinnedCpu", "loadavgBefore", "loadavgAfter"}
LINUX_ONLY = {"cpu", "cpuinfoPath", "memTotalKb", "os", "virtualization", "pinnedCpu", "loadavgBefore", "loadavgAfter"}
SETTINGS = {"deflate": {"level": -1, "strategy": 0, "windowBits": 15, "memLevel": 8, "bufferSize": 1048576}}


class MeasurementTests(unittest.TestCase):
    def test_medians_ratio_spread(self):
        fixture = Fixture(self)
        # The outliers 200 and 40 move the means (58.3, 12.5) but not the medians.
        fixture.config["managed"] = {"png.decode": {"passesMs": [[10, 20, 30], [40, 50, 200]]}}
        fixture.config["native"] = {"decode": {"passesMs": [[5, 5, 5], [10, 10, 40]]}}
        proc = fixture.run("--rounds", "2", "--passes", "3")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        row = fixture.row(fixture.report(), "png.decode")
        self.assertIsNone(row["error"])
        self.assertEqual(row["managedMs"], 35.0)
        self.assertEqual(row["nativeMs"], 7.5)
        self.assertAlmostEqual(row["ratio"], 35 / 7.5, delta=1e-9)
        self.assertEqual(row["spread"], [4.0, 5.0])
        self.assertEqual(row["passesMs"], {"managed": [[10, 20, 30], [40, 50, 200]], "native": [[5, 5, 5], [10, 10, 40]]})

    def test_size_ratio(self):
        fixture = Fixture(self)
        fixture.config["managed"] = {"png.encode": {"bytesOut": [150, 350]}}
        fixture.config["native"] = {"encode": {"bytesOut": [200, 200]}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        report = fixture.report()
        encode = fixture.row(report, "png.encode")
        self.assertEqual(encode["sizeRatio"], 1.25)
        self.assertEqual(encode["bytesOut"], {"managed": [150, 350], "native": [200, 200]})
        decode = fixture.row(report, "png.decode")
        self.assertIsNone(decode["sizeRatio"])
        self.assertIsNone(decode["bytesOut"])

    def test_round_order_and_pinning(self):
        fixture = Fixture(self)
        proc = fixture.run("--rounds", "3", "--passes", "3", "--rows", "png.decode")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        lines = fixture.call_lines()
        self.assertEqual([line.split()[0] for line in lines], ["managed", "native", "native", "managed", "managed", "native"])
        cpu = max(os.sched_getaffinity(0))
        for line in lines:
            self.assertIn(f"cpus={cpu}", line.split(), line)
            self.assertIn("passes=3", line.split(), line)
        self.assertEqual(fixture.report()["host"]["pinnedCpu"], cpu)


class ChecksTests(unittest.TestCase):
    def test_checksum_mismatch(self):
        fixture = Fixture(self)
        fixture.config["native"] = {"decode": {"checksum": "2222222222222222"}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        row = fixture.row(fixture.report(), "png.decode")
        self.assertEqual(row["error"], "checksum mismatch: managed 1111111111111111, native 2222222222222222")
        self.assertIsNone(row["ratio"])

    def test_exact_rows_compare_timed_checksums(self):
        # Each side reports the checksum of its last timed pass's own output; an exact row needs the two to agree.
        for native, error in (("ab", "checksum mismatch: managed aa, native ab"), ("aa", None)):
            with self.subTest(native=native):
                fixture = Fixture(self)
                fixture.config["managed"] = {"png.decode": {"checksum": "aa"}}
                fixture.config["native"] = {"decode": {"checksum": native}}
                proc = fixture.run("--rows", "png.decode")
                self.assertEqual(proc.returncode, 1 if error else 0, proc.stdout + proc.stderr)
                row = fixture.row(fixture.report(), "png.decode")
                self.assertEqual(row["error"], error)
                if error is None:
                    self.assertEqual(row["checksum"], "aa")

    def test_encode_checksum_differs_from_decode(self):
        fixture = Fixture(self)
        fixture.config["managed"] = {"png.encode": {"checksum": "3333333333333333"}}
        fixture.config["native"] = {"encode": {"checksum": "3333333333333333"}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        report = fixture.report()
        encode = fixture.row(report, "png.encode")
        self.assertEqual(encode["error"], "encode checksum 3333333333333333 differs from the decode checksum 1111111111111111")
        self.assertIsNone(encode["ratio"])
        self.assertIsNone(fixture.row(report, "png.decode")["error"])

    def test_lossy_native_skips_the_round_trip_check(self):
        fixture = Fixture(self)
        fixture.table["natives"]["png"]["lossy"] = True
        fixture.config["managed"] = {"png.encode": {"checksum": "3333333333333333"}}
        fixture.config["native"] = {"encode": {"checksum": "3333333333333333"}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertIsNone(fixture.row(fixture.report(), "png.encode")["error"])
        fixture = Fixture(self)
        fixture.table["natives"]["png"]["lossy"] = "yes"
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertEqual(fixture.report()["errors"], ["cannot read the table: native png lossy must be true or false"])

    def test_a_dotted_encode_operation_is_an_encode_row(self):
        def fixture_with_row(sizes):
            fixture = Fixture(self)
            fixture.table["rows"].append(dict(fixture.table["rows"][1], id="png.encode.progressive",
                                              operation="encode.progressive"))
            fixture.config["list"].append("png.encode.progressive")
            if sizes:
                fixture.config["managed"] = {"png.encode.progressive": {"bytesOut": [30, 30]}}
                fixture.config["native"] = {"encode.progressive": {"bytesOut": [20, 40]}}
            proc = fixture.run("--rows", "png.encode.progressive")
            return proc, fixture.row(fixture.report(), "png.encode.progressive")

        proc, row = fixture_with_row(sizes=False)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertTrue(row["error"].startswith("managed returned an invalid bytesOut"), row["error"])
        proc, row = fixture_with_row(sizes=True)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual(row["sizeRatio"], 1.0)
        self.assertEqual(row["bytesOut"], {"managed": [30, 30], "native": [20, 40]})

    def test_malformed_results_and_corpus_fail_the_row_and_keep_the_report(self):
        with self.subTest("no checksum"):
            fixture = Fixture(self)
            fixture.config["managed"] = {"png.decode": {"raw": '{"passesMs": [1, 1, 1, 1, 1], "aot": true}'}}
            proc = fixture.run()
            self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
            report = fixture.report()
            self.assertEqual(fixture.row(report, "png.decode")["error"], "managed returned no checksum")
            self.assertIsNone(fixture.row(report, "png.encode")["error"])
        with self.subTest("source.json not JSON"):
            fixture = Fixture(self)
            with open(os.path.join(fixture.assets, "benchmark", "png", "source.json"), "w") as f:
                f.write("{")
            proc = fixture.run()
            self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
            for row_id in ("png.decode", "png.encode"):
                error = fixture.row(fixture.report(), row_id)["error"]
                self.assertTrue(error.startswith("cannot read the corpus benchmark.png: "), error)
        with self.subTest("duplicate row id"):
            fixture = Fixture(self)
            fixture.table["rows"].append(dict(fixture.table["rows"][0]))
            proc = fixture.run()
            self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
            self.assertEqual(fixture.report()["errors"], ["cannot read the table: duplicate row id png.decode"])

    def test_checksum_differs_between_rounds(self):
        fixture = Fixture(self)
        fixture.config["managed"] = {"png.decode": {"checksum": ["1111111111111111", "2222222222222222"]}}
        proc = fixture.run("--rounds", "2", "--rows", "png.decode")
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        row = fixture.row(fixture.report(), "png.decode")
        self.assertEqual(row["error"],
                         "managed checksums differ between rounds 1 and 2: 1111111111111111, 2222222222222222")
        self.assertIsNone(row["ratio"])

    def test_not_aot(self):
        fixture = Fixture(self)
        fixture.config["managed"] = {"default": {"aot": False}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        for row_id in ("png.decode", "png.encode"):
            self.assertEqual(fixture.row(fixture.report(), row_id)["error"], "not a NativeAOT build")

    def test_process_failures_keep_stderr_and_continue(self):
        cases = [
            ("exit", {"exit": 3, "stderr": [f"line {i}" for i in range(1, 26)]}, (), "managed process exited 3"),
            ("timeout", {"sleep": 5}, ("--timeout", "1"), "managed process timed out after 1 s"),
            ("raw text", {"raw": "hello"}, (), "managed printed no single JSON object"),
            ("two objects", {"raw": '{"a": 1}\n{"b": 2}\n'}, (), "managed printed no single JSON object"),
            ("too few passes", {"passesMs": [1.0, 2.0]}, ("--passes", "3"),
             "managed returned an invalid passesMs: expected 3 positive values"),
            ("zero pass", {"passesMs": [1.0, 0.0, 1.0]}, ("--passes", "3"),
             "managed returned an invalid passesMs: expected 3 positive values"),
        ]
        for case, behaviour, extra, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                fixture.config["managed"] = {"png.decode": behaviour}
                proc = fixture.run(*extra)
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                report = fixture.report()
                error = fixture.row(report, "png.decode")["error"]
                self.assertIsNotNone(error)
                self.assertTrue(error.startswith(message), error)
                encode = fixture.row(report, "png.encode")
                self.assertIsInstance(encode["ratio"], float, encode)
                self.assertTrue(any(line.split()[1] == "png.encode" for line in fixture.call_lines()))
                if case == "exit":
                    lines = error.splitlines()
                    self.assertIn("line 25", lines)
                    self.assertIn("line 6", lines)
                    self.assertNotIn("line 5", lines)
                    stdout = proc.stdout.splitlines()
                    self.assertIn("::error::png.decode managed: managed process exited 3", stdout)
                    self.assertIn("::error::line 25", stdout)


class CompareModeTests(unittest.TestCase):
    def run_row(self, compare, managed, native):
        fixture = Fixture(self)
        fixture.table["rows"][0]["compare"] = compare
        fixture.config["managed"] = {"png.decode": {"checksum": managed}}
        fixture.config["native"] = {"decode": {"checksum": native}}
        proc = fixture.run("--rounds", "3", "--rows", "png.decode")
        return proc, fixture.row(fixture.report(), "png.decode")

    def test_self_mode(self):
        proc, row = self.run_row("self", ["aa", "aa", "aa"], ["bb", "bb", "bb"])
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertIsNone(row["error"])
        self.assertEqual(row["compare"], "self")
        self.assertIsNotNone(row["ratio"])

        proc, row = self.run_row("self", ["aa", "aa", "cc"], ["bb", "bb", "bb"])
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertEqual(row["error"], "managed checksums differ between rounds 1 and 3: aa, cc")
        self.assertIsNone(row["ratio"])

        proc, row = self.run_row("exact", ["aa", "aa", "aa"], ["bb", "bb", "bb"])
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertEqual(row["error"], "checksum mismatch: managed aa, native bb")

        proc, row = self.run_row("tolerance", ["aa", "aa", "aa"], ["aa", "aa", "aa"])
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertEqual(row["error"], "compare mode tolerance is not implemented")


class GatingTests(unittest.TestCase):
    def run_over_bar(self, gated, managed=3.0):
        fixture = Fixture(self)
        fixture.table["rows"][0]["gated"] = gated
        fixture.table["rows"][0]["bar"] = 2.0
        fixture.config["managed"] = {"png.decode": {"passesMs": [managed] * 5}}
        fixture.config["native"] = {"decode": {"passesMs": [1.0] * 5}}
        proc = fixture.run()
        row = fixture.row(fixture.report(), "png.decode")
        self.assertEqual(row["ratio"], managed)
        self.assertEqual(row["overBar"], managed > 2.0)
        self.assertIsNone(row["error"])
        return proc

    def test_gated_row_at_or_under_bar_passes(self):
        for managed in (1.0, 2.0):
            with self.subTest(managed):
                proc = self.run_over_bar(True, managed)
                self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)

    def test_gated_row_over_bar_fails(self):
        proc = self.run_over_bar(True)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)

    def test_ungated_row_over_bar_passes(self):
        proc = self.run_over_bar(False)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)


class ReportTests(unittest.TestCase):
    def test_report_fields(self):
        fixture = Fixture(self)
        fixture.config["native"] = {"encode": {"settings": SETTINGS}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        report = fixture.report()
        self.assertEqual(
            set(report),
            {"schemaVersion", "build", "commit", "runId", "runAttempt", "startedUtc", "host", "toolchain", "protocol", "errors",
             "rows"},
        )
        self.assertEqual(
            set(report["host"]),
            HOST_KEYS,
        )
        self.assertEqual(report["host"]["system"], "Linux")
        self.assertEqual(report["host"]["cpuinfoPath"], fixture.cpuinfo)
        self.assertEqual(report["host"]["cpu"], FIXTURE_CPU)
        self.assertEqual(set(report["toolchain"]), {"cc", "runtime", "aot", "simd", "natives"})
        self.assertEqual(set(report["toolchain"]["natives"]), {"png"})
        self.assertEqual(set(report["toolchain"]["natives"]["png"]), {"library", "zlib"})
        self.assertEqual(report["protocol"], {"rounds": 5, "passes": 5, "warmup": 1})
        self.assertIs(report["toolchain"]["aot"], True)
        self.assertRegex(report["host"]["loadavgBefore"], r"^\d+\.\d+ \d+\.\d+ \d+\.\d+$")
        row_keys = {"id", "compare", "managedMs", "nativeMs", "ratio", "spread", "bar", "gated", "overBar", "sizeRatio",
                    "nativeSettings", "bytesOut", "checksum", "passesMs", "stderr", "error"}
        for row in report["rows"]:
            self.assertEqual(set(row), row_keys, row["id"])
        self.assertEqual(fixture.row(report, "png.encode")["nativeSettings"], SETTINGS)
        self.assertIsNone(fixture.row(report, "png.decode")["nativeSettings"])

    def test_png_only_report_unchanged(self):
        fixture = data_fixture(self, [("postgres", "orm.bykey"), ("sqlite", "orm.bykey")])
        summary = os.path.join(fixture.dir, "summary.md")
        proc = fixture.run("--summary", summary, "--rows", "png.decode,png.encode")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        report = fixture.report()
        self.assertEqual(
            set(report["host"]),
            {"hostname", "system", "cpu", "cpuinfoPath", "logicalCpus", "memTotalKb", "kernel", "os", "virtualization",
             "pinnedCpu", "loadavgBefore", "loadavgAfter"},
        )
        self.assertEqual(report["toolchain"]["natives"], {"png": {"library": "libpng 1.6.0", "zlib": "1.0"}})
        for row in report["rows"]:
            self.assertEqual(set(row), {"id", "compare", "managedMs", "nativeMs", "ratio", "spread", "bar", "gated",
                                        "overBar", "sizeRatio", "nativeSettings", "bytesOut", "checksum", "passesMs",
                                        "stderr", "error"})
        text = read_lines(summary)
        self.assertEqual(text[:2], SummaryTests.HEADER)
        self.assertFalse([line for line in text if "pending" in line])
        fixture.write_json(fixture.out, dict(with_host_facts(report), runId="4242"))
        ledger = os.path.join(fixture.dir, "results.jsonl")
        self.assertEqual(LedgerTests.ledger(fixture.out, ledger).returncode, 0)
        line = json.loads(read_lines(ledger)[0])
        self.assertEqual(list(line), LEDGER_KEYS)
        for row in line["rows"]:
            self.assertEqual(list(row), LEDGER_ROW_KEYS)
        for key in ("servers", "allocBytesPerOp", "pending", "versions"):
            self.assertNotIn(f'"{key}"', json.dumps(report) + json.dumps(line))


PENDING_ROW = {"id": "data.fake.pending", "corpus": "benchmark.png", "native": "png", "operation": "orm.bykey",
               "compare": "exact", "options": {}, "bar": 1.2, "gated": False, "managed": "pending"}


def pending_fixture(test):
    """One PNG-style row and one pending row whose native operation no PNG row shares."""
    fixture = Fixture(test)
    fixture.table["rows"] = [fixture.table["rows"][0], dict(PENDING_ROW)]
    fixture.config["list"] = ["png.decode"]
    return fixture


class PendingTests(unittest.TestCase):
    def test_pending_row_runs_native_only(self):
        fixture = pending_fixture(self)
        fixture.config["native"] = {"orm.bykey": {"passesMs": [[2, 4, 6], [4, 4, 4], [8, 8, 8]]}}
        proc = fixture.run("--rounds", "3", "--passes", "3")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        calls = [line.split()[:2] for line in fixture.call_lines()]
        self.assertNotIn(["managed", PENDING_ROW["id"]], calls)
        self.assertEqual(calls.count(["native", "orm.bykey"]), 3)
        self.assertEqual(calls.count(["managed", "png.decode"]), 3)
        report = fixture.report()
        row = fixture.row(report, PENDING_ROW["id"])
        self.assertIs(row["pending"], True)
        self.assertIsNone(row["managedMs"])
        self.assertIsNone(row["ratio"])
        self.assertIsNone(row["spread"])
        self.assertIsNone(row["error"])
        self.assertEqual(row["nativeMs"], 4.0)
        self.assertEqual(row["passesMs"]["managed"], [])
        self.assertNotIn("pending", fixture.row(report, "png.decode"))

    def test_pending_row_listed_is_a_harness_error(self):
        fixture = pending_fixture(self)
        fixture.config["list"] = ["png.decode", PENDING_ROW["id"]]
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        report = fixture.report()
        self.assertEqual(report["errors"], [f"row {PENDING_ROW['id']} is pending but darkraise-bench lists it"])
        self.assertEqual(report["rows"], [])
        self.assertEqual(fixture.call_lines(), [])

    def test_summary_shows_pending(self):
        fixture = pending_fixture(self)
        fixture.config["native"] = {"orm.bykey": {"passesMs": [[3, 3, 3], [5, 5, 5]]}}
        path = os.path.join(fixture.dir, "summary.md")
        proc = fixture.run("--rounds", "2", "--passes", "3", "--summary", path)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        with open(path, encoding="utf-8") as f:
            line = next(text for text in f.read().splitlines() if text.startswith(f"| {PENDING_ROW['id']} |"))
        self.assertEqual(line, f"| {PENDING_ROW['id']} | - | 4.00 | pending | - | - | 1.2 | no |")


SERVERS = [{"id": "postgres-18", "provider": "postgres", "version": "18", "host": "127.0.0.1", "port": 55432,
            "user": "bench", "password": "secret", "database": "darkraise_test"}]


def data_row(provider, operation):
    return {"id": f"data.{provider}.{operation}", "corpus": None, "native": "efcore", "operation": operation,
            "compare": "exact", "options": {}, "bar": 1.2, "gated": False, "provider": provider, "managed": "pending"}


def data_fixture(test, rows):
    """The PNG fixture plus an efcore native, the servers map, a servers file and the given data rows."""
    fixture = Fixture(test)
    fixture.table["natives"]["efcore"] = dict(fixture.table["natives"]["png"], tools=[])
    fixture.table["servers"] = {"postgres": "postgres-18", "mysql": "mysql-8.4", "sqlserver": "sqlserver-2022"}
    fixture.table["rows"] += [data_row(*row) for row in rows]
    fixture.servers = os.path.join(fixture.dir, "servers.json")
    fixture.write_json(fixture.servers, SERVERS)
    return fixture


def read_lines(path):
    if not os.path.exists(path):
        return []
    with open(path, encoding="utf-8") as f:
        return f.read().splitlines()


class DataRunTests(unittest.TestCase):
    def test_connection_files(self):
        fixture = data_fixture(self, [("postgres", "orm.bykey"), ("sqlite", "orm.bykey")])
        fixture.config["native"] = {"default": {"recordInputs": True}}
        proc = fixture.run("--rows", "data.*", "--rounds", "1", "--servers", fixture.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        records = [json.loads(line) for line in read_lines(os.path.join(fixture.dir, "inputs.jsonl"))]
        self.assertEqual(len(records), 2)
        for record in records:
            self.assertEqual(len(record), 1, record)
            self.assertEqual(record[0]["mode"], 0o600)
        postgres, sqlite = (record[0]["content"] for record in records)
        self.assertEqual(postgres, {"id": "postgres-18", "provider": "postgres", "host": "127.0.0.1", "port": 55432,
                                    "user": "bench", "password": "secret", "database": "darkraise_test", "tls": "off"})
        self.assertEqual(list(postgres), ["id", "provider", "host", "port", "user", "password", "database", "tls"])
        self.assertEqual(set(sqlite), {"provider", "path"})
        self.assertEqual(sqlite["provider"], "sqlite")
        self.assertTrue(sqlite["path"].startswith("/dev/shm/"), sqlite["path"])
        servers = fixture.report()["host"]["servers"]
        self.assertEqual([server["id"] for server in servers], ["postgres-18", "sqlite"])
        self.assertEqual(servers[1], {"id": "sqlite", "version": "1.0 sqlite", "address": sqlite["path"], "cpuset": None})

    def test_missing_servers_is_a_harness_error(self):
        fixture = data_fixture(self, [("postgres", "orm.bykey"), ("sqlite", "orm.bykey")])
        proc = fixture.run("--rows", "data.*")
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        report = fixture.report()
        self.assertEqual(report["errors"], ["no --servers for server row data.postgres.orm.bykey"])
        self.assertEqual(report["rows"], [])
        self.assertEqual(fixture.call_lines(), [])

    def test_seed_once_per_provider_and_failure_scoped(self):
        rows = [("postgres", "orm.bykey"), ("postgres", "orm.list"), ("sqlite", "orm.bykey")]
        fixture = data_fixture(self, rows)
        proc = fixture.run("--rows", "data.*", "--rounds", "2", "--servers", fixture.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        calls = [line.split() for line in fixture.call_lines()]
        seeds = [call[2] for call in calls if call[1] == "seed"]
        self.assertEqual(seeds, ["postgres", "sqlite"])
        files = [call[-1] for call in calls]
        first_postgres = next(i for i, call in enumerate(calls) if call[1] != "seed" and "postgres" in call[-1])
        first_sqlite = next(i for i, call in enumerate(calls) if call[1] != "seed" and "sqlite" in call[-1])
        self.assertLess(calls.index(["native", "seed", "postgres"]), first_postgres, files)
        self.assertLess(calls.index(["native", "seed", "sqlite"]), first_sqlite, files)
        self.assertLess(first_postgres, calls.index(["native", "seed", "sqlite"]), files)

        fixture = data_fixture(self, rows)
        fixture.config["seed"] = {"postgres": {"exit": 1, "stderr": ["connection refused"]}}
        proc = fixture.run("--rows", "data.*", "--rounds", "2", "--servers", fixture.servers)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        report = fixture.report()
        for row_id in ("data.postgres.orm.bykey", "data.postgres.orm.list"):
            self.assertEqual(fixture.row(report, row_id)["error"], "seed failed for postgres\nconnection refused")
        sqlite = fixture.row(report, "data.sqlite.orm.bykey")
        self.assertIsNone(sqlite["error"])
        self.assertIsNotNone(sqlite["nativeMs"])
        calls = [line.split() for line in fixture.call_lines()]
        self.assertEqual([call[2] for call in calls if call[1] == "seed"], ["postgres", "sqlite"])
        self.assertFalse([call for call in calls if call[1] != "seed" and "postgres" in call[-1]])

    def test_data_report_fields(self):
        fixture = data_fixture(self, [("postgres", "orm.bykey")])
        versions = {"packages": {"Microsoft.EntityFrameworkCore": "10.0.15"}, "build": {"tiered": True}, "warmupFloorMs": 3000}
        fixture.config["native"] = {"orm.bykey": {"alloc": [100, 300, 200],
                                                  "extra": {"runtime": ".NET 10.0.1", "versions": versions, "aot": False}}}
        fixture.config["seed"] = {"postgres": {"serverVersion": "PostgreSQL 18.1"}}
        proc = fixture.run("--rows", "data.*", "--rounds", "3", "--servers", fixture.servers)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        report = fixture.report()
        row = fixture.row(report, "data.postgres.orm.bykey")
        self.assertEqual(row["allocBytesPerOp"], {"managed": None, "native": 200})
        fixture.write_json(fixture.out, dict(with_host_facts(report), runId="4242"))
        self.assertEqual(report["toolchain"]["natives"]["efcore"], {"runtime": ".NET 10.0.1", "versions": versions})
        self.assertEqual(report["host"]["servers"],
                         [{"id": "postgres-18", "version": "PostgreSQL 18.1", "address": "127.0.0.1:55432", "cpuset": None}])
        ledger = os.path.join(fixture.dir, "results.jsonl")
        proc = LedgerTests.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        line = json.loads(read_lines(ledger)[0])
        self.assertEqual(list(line), LEDGER_KEYS + ["servers"])
        self.assertEqual(line["servers"], report["host"]["servers"])
        self.assertEqual(line["rows"][0]["pending"], True)
        self.assertEqual(line["rows"][0]["allocBytesPerOp"], {"managed": None, "native": 200})

    def test_steady_row_requires_allocations(self):
        for case, extra in (("missing", {"noAlloc": True}), ("null", {"extra": {"allocBytesPerOp": None}}), ("text", {"extra": {"allocBytesPerOp": "1"}}),
                            ("negative", {"extra": {"allocBytesPerOp": -1}}), ("bool", {"extra": {"allocBytesPerOp": True}}),
                            ("nan", {"extra": {"allocBytesPerOp": float("nan")}}),
                            ("too large for a float", {"extra": {"allocBytesPerOp": 10**400}})):
            with self.subTest(case):
                fixture = data_fixture(self, [("sqlite", "orm.bykey")])
                fixture.config["native"] = {"orm.bykey": extra}
                proc = fixture.run("--rows", "data.*", "--rounds", "1")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                row = fixture.row(fixture.report(), "data.sqlite.orm.bykey")
                self.assertEqual(row["error"], "native returned an invalid allocBytesPerOp: expected a number of bytes")

    def test_report_written_after_each_row(self):
        fixture = Fixture(self)
        side = os.path.join(fixture.dir, "partial.json")
        fixture.config["native"] = {"encode": {"copyFile": [fixture.out, side]}}
        proc = fixture.run("--rounds", "1")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        with open(side) as f:
            partial = json.load(f)
        self.assertEqual([row["id"] for row in partial["rows"]], ["png.decode"])
        self.assertIsNotNone(partial["rows"][0]["nativeMs"])
        self.assertEqual(partial["errors"], [])

    def test_sqlite_file_removed(self):
        for case, native in (("row succeeds", {}), ("native fails", {"orm.bykey": {"exit": 1}})):
            with self.subTest(case):
                fixture = data_fixture(self, [("sqlite", "orm.bykey")])
                fixture.config["native"] = native
                proc = fixture.run("--rows", "data.*", "--rounds", "1")
                self.assertEqual(proc.returncode, 1 if native else 0, proc.stdout + proc.stderr)
                seeded = [line.split() for line in read_lines(os.path.join(fixture.dir, "seeded-paths.log"))]
                self.assertEqual(len(seeded), 1)
                path, existed = seeded[0]
                self.assertTrue(path.startswith("/dev/shm/"), path)
                self.assertEqual(existed, "True")
                self.assertFalse(os.path.exists(path))


def ssh_row(row_id, **changes):
    return {"id": row_id, "corpus": None, "native": "openssh", "operation": "connect", "compare": "exact", "options": {},
            "bar": 1.25, "gated": False, "ssh": True, **changes}


def ssh_fixture(test, *rows):
    """The PNG fixture plus an openssh native, the given ssh rows and a managed side that reports allocations."""
    fixture = Fixture(test)
    fixture.table["natives"]["openssh"] = dict(fixture.table["natives"]["png"], tools=[])
    fixture.table["rows"] += rows
    fixture.config["list"] += [row["id"] for row in rows]
    fixture.config["managed"] = {"default": {"alloc": [1024]}}
    return fixture


def is_running(pid):
    try:
        with open(f"/proc/{pid}/stat") as f:
            return f.read().rsplit(")", 1)[1].split()[0] != "Z"
    except FileNotFoundError:
        return False


class SshRowTests(unittest.TestCase):
    @staticmethod
    def server_calls(fixture):
        return [line for line in fixture.call_lines() if line.split()[1] in ("serve", "stop")]

    def test_real_table_holds_the_remote_rows(self):
        with open(REAL_TABLE, encoding="utf-8") as f:
            table = json.load(f)
        self.assertEqual(table["natives"]["openssh"], {
            "source": "tools/benchmarks/openssh_bench.py",
            "build": "python3 {source} build {out}",
            "tools": ["cc=gcc", "make", "pkg:libcrypto=libssl-dev"],
        })
        rows = [row for row in table["rows"] if row.get("ssh")]
        sftp = [
            ssh_row(f"remote.sftp-{way}-{name}", operation=f"sftp-{way}", options={"cipher": cipher}, bar=1.1111, cpus=2)
            for name, cipher in (("aes256gcm", "aes256-gcm@openssh.com"), ("chacha20", "chacha20-poly1305@openssh.com"))
            for way in ("download", "upload")
        ]
        turns = {"turns": 128, "turnBytes": 1048576}
        self.assertEqual(rows, [
            ssh_row("remote.connect-ed25519", options={"kex": "curve25519-sha256", "connections": 10}),
            ssh_row("remote.connect-mlkem", options={"kex": "mlkem768x25519-sha256", "connections": 10}, bar=None),
            *sftp,
            ssh_row("remote.keystroke", operation="keystroke", options={"roundTrips": 1000}, bar=None),
            ssh_row("remote.channels", operation="channels", options={"channels": 32, "bytes": 4194304}, bar=None),
            ssh_row("remote.rekey-curve25519", operation="rekey", options={"kex": "curve25519-sha256", **turns}, bar=None),
            ssh_row("remote.rekey-mlkem", operation="rekey", options={"kex": "mlkem768x25519-sha256", **turns}, bar=None),
            ssh_row("remote.rekey-nistp256", operation="rekey", options={"kex": "ecdh-sha2-nistp256", **turns}, bar=None),
        ])

    def test_table_keys(self):
        module = load_run_module()
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, True)
        path = os.path.join(directory, "rows.json")
        plain = SPEC_TABLE["rows"][0]
        good = [
            ssh_row("a"),
            ssh_row("a", bar=None),
            ssh_row("a", cpus=1),
            ssh_row("a", cpus=2),
        ]
        bad = [
            ssh_row("a", ssh=False),
            ssh_row("a", ssh=1),
            ssh_row("a", corpus="benchmark.png"),
            ssh_row("a", provider="sqlite"),
            ssh_row("a", managed="pending"),
            ssh_row("a", bar=None, gated=True),
            ssh_row("a", bar=0),
            *(ssh_row("a", cpus=value) for value in (0, 3, True, 2.0, "2", None)),
            {**plain, "id": "a", "bar": None},
            {**plain, "id": "a", "corpus": None},
            {**plain, "id": "a", "cpus": 2},
        ]
        for rows, valid in ((good, True), (bad, False)):
            for row in rows:
                with self.subTest(row):
                    table = json.loads(json.dumps(SPEC_TABLE))
                    table["natives"]["openssh"] = dict(table["natives"]["png"], tools=[])
                    table["rows"].append(row)
                    Fixture.write_json(path, table)
                    if valid:
                        module.load_table(path)
                    else:
                        with self.assertRaises(ValueError):
                            module.load_table(path)

    def test_bar_text(self):
        module = load_run_module()
        texts = {None: "-", 2.0: "2.0", 1.2: "1.2", 0.5: "0.5", 1.25: "1.25", 1.1111: "1.11"}
        for bar, text in texts.items():
            with self.subTest(bar):
                self.assertEqual(module.bar_text(bar), text)

    def test_one_server_for_all_rows_and_the_report(self):
        fixture = ssh_fixture(self, ssh_row("remote.one"), ssh_row("remote.two", operation="move", bar=None, cpus=2))
        fixture.config["managed"] = {"default": {"alloc": [1024, 4096, 2048], "passesMs": [3.0]}}
        fixture.config["native"] = {"default": {"recordInputs": True, "settings": "-F none"}, "decode": {"recordInputs": False}}
        summary = os.path.join(fixture.dir, "summary.md")
        proc = fixture.run("--rows", "png.decode,remote.*", "--rounds", "3", "--passes", "1", "--summary", summary,
                           env={"GITHUB_RUN_ID": "4242"})
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)

        # The build directory still stands when the server is stopped: it holds what the tool knows of the server.
        self.assertEqual(self.server_calls(fixture), ["native serve True", "native stop True"])
        calls = [line.split() for line in fixture.call_lines()]
        self.assertEqual(calls[-1][1], "stop")
        first = next(i for i, call in enumerate(calls) if call[-1] == "files=ssh-connection.json")
        self.assertEqual(calls[first - 1][1], "serve")

        cpus = sorted(os.sched_getaffinity(0))
        for operation, expected in (("remote.one", cpus[-1:]), ("connect", cpus[-1:]), ("remote.two", cpus[-2:]),
                                    ("move", cpus[-2:])):
            sides = [call for call in calls if call[1] == operation]
            self.assertEqual(len(sides), 3)
            for call in sides:
                self.assertEqual(call[2], f"cpus={','.join(str(cpu) for cpu in expected)}")
                self.assertEqual(call[-1], "files=ssh-connection.json")
        for line in read_lines(os.path.join(fixture.dir, "inputs.jsonl")):
            self.assertEqual(json.loads(line)[0]["mode"], 0o600)

        report = fixture.report()
        self.assertEqual(report["host"]["servers"], [
            {"id": "openssh", "version": "OpenSSH_10.6p2", "address": "127.0.0.1:40022", "cpuset": "0-1"}])
        one, two = fixture.row(report, "remote.one"), fixture.row(report, "remote.two")
        for row in (one, two):
            self.assertIsNone(row["error"])
            # The stub's native side reports a number, which counts for nothing here.
            self.assertEqual(row["allocBytesPerOp"], {"managed": 2048, "native": None})
        self.assertEqual((one["bar"], one["overBar"]), (1.25, True))
        self.assertEqual((two["bar"], two["overBar"]), (None, False))
        self.assertNotIn("cpus", one)
        self.assertEqual(two["cpus"], 2)
        for key in ("cpus", "allocBytesPerOp"):
            self.assertNotIn(key, fixture.row(report, "png.decode"))

        lines = {line.split(" | ")[0]: line for line in read_lines(summary) if line.startswith("| remote.")}
        self.assertIn("| 3.00, over 1.25x (not gated) |", lines["| remote.one"])
        self.assertTrue(lines["| remote.one"].endswith("| 1.25 | no |"), lines)
        self.assertIn("| 3.00 |", lines["| remote.two"])
        self.assertTrue(lines["| remote.two"].endswith("| - | no |"), lines)

        fixture.write_json(fixture.out, with_host_facts(report))
        ledger = os.path.join(fixture.dir, "results.jsonl")
        proc = LedgerTests.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        line = json.loads(read_lines(ledger)[0])
        self.assertEqual(line["servers"], report["host"]["servers"])
        rows = {row["id"]: row for row in line["rows"]}
        self.assertEqual(list(rows["png.decode"]), LEDGER_ROW_KEYS)
        measured = ["cpuSecondsPerPass", "mibPerSecond"]
        self.assertEqual(list(rows["remote.one"]), LEDGER_ROW_KEYS + ["allocBytesPerOp", *measured])
        self.assertEqual(list(rows["remote.two"]), LEDGER_ROW_KEYS + ["allocBytesPerOp", "cpus", *measured])

    def test_a_selection_without_ssh_rows_starts_no_server(self):
        fixture = ssh_fixture(self, ssh_row("remote.one"))
        proc = fixture.run("--rows", "png.decode", "--rounds", "1")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual(self.server_calls(fixture), [])
        self.assertNotIn("servers", fixture.report()["host"])

    def test_a_server_that_does_not_start_fails_the_ssh_rows_alone(self):
        cases = [
            ("exit", {"exit": 1, "stderr": ["log line", "openssh_bench: sshd exited 255"]},
             "log line\nopenssh_bench: sshd exited 255"),
            ("no JSON", {"raw": "ready"}, "serve printed no serverVersion, address, cpuset"),
            ("a key is missing", {"raw": '{"serverVersion": "x"}'}, "serve printed no serverVersion, address, cpuset"),
            ("no connection file", {"noConnection": True}, "serve wrote no ssh-connection.json"),
        ]
        for case, behaviour, lines in cases:
            with self.subTest(case):
                fixture = ssh_fixture(self, ssh_row("remote.one"), ssh_row("remote.two"))
                fixture.config["serve"] = behaviour
                proc = fixture.run("--rows", "png.decode,remote.*", "--rounds", "1")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                report = fixture.report()
                for row_id in ("remote.one", "remote.two"):
                    self.assertEqual(fixture.row(report, row_id)["error"], f"the SSH server did not start\n{lines}")
                self.assertIsNone(fixture.row(report, "png.decode")["error"])
                self.assertEqual(report["host"]["servers"], [])
                self.assertEqual(self.server_calls(fixture), ["native serve True", "native stop True"])
                self.assertFalse([line for line in fixture.call_lines() if "ssh-connection.json" in line])

    def test_a_server_that_hangs_is_ended_and_stopped(self):
        fixture = ssh_fixture(self, ssh_row("remote.one"))
        fixture.config["serve"] = {"sleep": 20, "stderr": ["starting"]}
        module = load_run_module()
        with mock.patch.object(module, "SSH_SERVER_TIMEOUT", 2):
            code, stdout = fixture.run_here("--rows", "remote.*", "--rounds", "1", module=module)
        self.assertEqual(code, 1, stdout)
        self.assertEqual(fixture.row(fixture.report(), "remote.one")["error"],
                         "the SSH server did not start\nserve timed out after 2 s\nstarting")
        self.assertEqual(self.server_calls(fixture), ["native serve True", "native stop True"])

    def test_a_failed_side_fails_its_row_and_the_server_is_stopped(self):
        cases = [
            ("exit", {"native": {"connect": {"exit": 1, "stderr": ["no route"]}}}, "native process exited 1\nno route"),
            ("hang", {"native": {"connect": {"sleep": 20}}}, "native process timed out after 1 s"),
            ("other algorithms", {"native": {"connect": {"checksum": "2222222222222222"}}},
             "checksum mismatch: managed 1111111111111111, native 2222222222222222"),
            ("no allocations", {"managed": {}}, "managed returned an invalid allocBytesPerOp: expected a number of bytes"),
        ]
        for case, config, message in cases:
            with self.subTest(case):
                fixture = ssh_fixture(self, ssh_row("remote.one"))
                fixture.config.update(config)
                extra = ("--timeout", "1") if case == "hang" else ()
                proc = fixture.run("--rows", "remote.*", "--rounds", "1", *extra)
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                self.assertEqual(fixture.row(fixture.report(), "remote.one")["error"], message)
                self.assertEqual(self.server_calls(fixture), ["native serve True", "native stop True"])

    def test_a_stop_that_fails_is_a_warning(self):
        fixture = ssh_fixture(self, ssh_row("remote.one"))
        fixture.config["stop"] = {"exit": 1, "stderr": ["it does not end"]}
        proc = fixture.run("--rows", "remote.*", "--rounds", "1")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertIn("::warning::stopping the SSH server: it does not end", proc.stdout.splitlines())

    def test_an_interrupted_run_stops_the_server(self):
        fixture = ssh_fixture(self, ssh_row("remote.one"))
        fixture.config["native"] = {"connect": {"sleep": 20}}
        fixture.write_json(fixture.table_path, fixture.table)
        fixture.write_json(os.path.join(fixture.dir, "config.json"), fixture.config)
        command = [sys.executable, RUN, "--managed", fixture.managed, "--out", fixture.out, "--assets-root", fixture.assets,
                   "--table", fixture.table_path, "--rows", "remote.*", "--rounds", "1"]
        with subprocess.Popen(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                              env=environment(fixture.dir)) as proc:
            try:
                for _ in range(150):
                    if any(line.startswith("native connect ") for line in fixture.call_lines()):
                        break
                    time.sleep(0.1)
                proc.send_signal(signal.SIGTERM)
                self.assertEqual(proc.wait(30), 128 + signal.SIGTERM)
            finally:
                proc.kill()
        self.assertEqual([line.split()[1] for line in fixture.call_lines()], ["serve", "remote.one", "connect", "stop"])

    def test_a_session_ends_with_all_it_started(self):
        module = load_run_module()
        proc = module.run_session([sys.executable, "-c", "import sys; print('out'); print('err', file=sys.stderr); sys.exit(3)"], 20)
        self.assertEqual((proc.returncode, proc.stdout, proc.stderr), (3, "out\n", "err\n"))

        # The parent has a last word on SIGTERM; its child, which it leaves running, goes with the group.
        parent = textwrap.dedent(
            """\
            import signal, subprocess, sys, time
            child = subprocess.Popen(["sleep", "20"])
            def asked(*_):
                print(f"{child.pid} asked", file=sys.stderr, flush=True)
                sys.exit(0)
            signal.signal(signal.SIGTERM, asked)
            time.sleep(20)
            """
        )
        with self.assertRaises(subprocess.TimeoutExpired) as raised:
            module.run_session([sys.executable, "-c", parent], 2)
        pid, word = raised.exception.stderr.split()
        self.assertEqual(word, "asked")
        for _ in range(50):
            if not is_running(pid):
                break
            time.sleep(0.1)
        else:
            self.fail(f"the child {pid} still runs")


COLD_CHILD = textwrap.dedent(
    """\
    #!/usr/bin/env python3
    import json, os, sys, time
    stub = os.environ["BENCH_STUB"]
    with open(os.path.join(stub, "config.json")) as f:
        mode = json.load(f).get("cold", "ok")
    args = sys.argv[1:]
    if args[0] == "seed":
        print(json.dumps({"serverVersion": "3.46"}))
        sys.exit(0)
    with open(os.path.join(stub, "calls.log"), "a") as f:
        f.write(" ".join(args[:7]) + "\\n")
    with open(os.path.join(stub, "pgid"), "w") as f:
        f.write(str(os.getpgid(0)))
    print(f"{mode} stderr", file=sys.stderr, flush=True)
    if mode == "hang":
        time.sleep(30)
    time.sleep(0.05)
    with open(args[-1]) as f:
        provider = json.load(f)["provider"]
    result = {"row": f"data.{provider}.{args[0]}", "side": "native", "passesMs": [], "checksum": "1111111111111111", "bytesOut": None,
              "runtime": ".NET 10.0.1", "aot": False, "simd": {}, "allocBytesPerOp": None, "versions": {}}
    if mode == "orphan":
        import subprocess
        grandchild = subprocess.Popen(["sleep", "30"])
        with open(os.path.join(stub, "grandchild"), "w") as f:
            f.write(str(grandchild.pid))
        print("first-row", flush=True)
        sys.exit(0)
    if mode == "badjson":
        print("first-row", flush=True)
        print("badjson detail", file=sys.stderr, flush=True)
        print("not json")
        sys.exit(0)
    if mode == "coldalloc":
        result["allocBytesPerOp"] = 5
    if mode == "drift":
        with open(os.path.join(stub, "calls.log")) as f:
            result["checksum"] = "%016x" % len(f.read().splitlines())
    if mode == "together":
        sys.stdout.write("first-row\\n" + json.dumps(result) + "\\n")
        sys.stdout.flush()
        sys.exit(0)
    print("hello" if mode == "hello" else "first-row", flush=True)
    if mode == "exit3":
        sys.exit(3)
    time.sleep(1.0)
    print(json.dumps(result))
    """
)


def cold_fixture(test, mode):
    fixture = data_fixture(test, [("sqlite", "orm.coldstart")])
    child = os.path.join(fixture.dir, "cold_child.py")
    with open(child, "w") as f:
        f.write(COLD_CHILD)
    os.chmod(child, 0o755)
    fixture.table["natives"]["efcore"]["source"] = child
    fixture.config["cold"] = mode
    return fixture


class ColdStartTests(unittest.TestCase):
    def test_launch_timing(self):
        fixture = cold_fixture(self, "ok")
        proc = fixture.run("--rows", "data.*", "--rounds", "1", "--warmup", "1", "--passes", "3")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual(fixture.call_lines(), ["orm.coldstart --warmup 0 --floor 0 --passes 1"] * 4)
        row = fixture.row(fixture.report(), "data.sqlite.orm.coldstart")
        self.assertIsNone(row["error"])
        self.assertEqual(len(row["passesMs"]["native"]), 1)
        times = row["passesMs"]["native"][0]
        self.assertEqual(len(times), 3)
        for value in times:
            self.assertGreaterEqual(value, 50)
            self.assertLess(value, 1000)
        self.assertIsNone(row["allocBytesPerOp"]["native"])

    def test_result_written_with_first_row(self):
        fixture = cold_fixture(self, "together")
        proc = fixture.run("--rows", "data.*", "--rounds", "2", "--warmup", "1", "--passes", "3")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        row = fixture.row(fixture.report(), "data.sqlite.orm.coldstart")
        self.assertIsNone(row["error"])
        self.assertEqual([len(passes) for passes in row["passesMs"]["native"]], [3, 3])

    def test_launch_problems_keep_stderr(self):
        cases = [
            ("no JSON", "badjson", "native printed no single JSON object\nbadjson stderr\nbadjson detail"),
            ("allocations on a cold start", "coldalloc",
             "native returned an allocBytesPerOp for a cold start, which has none\ncoldalloc stderr"),
            ("launches differ", "drift", "native checksums differ between launches: 0000000000000001, 0000000000000002\ndrift stderr"),
        ]
        for case, mode, message in cases:
            with self.subTest(case):
                fixture = cold_fixture(self, mode)
                proc = fixture.run("--rows", "data.*", "--rounds", "1", "--warmup", "0", "--passes", "2")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                self.assertEqual(fixture.row(fixture.report(), "data.sqlite.orm.coldstart")["error"], message)

    def test_descendant_holding_stdout_is_killed(self):
        fixture = cold_fixture(self, "orphan")
        proc = fixture.run("--rows", "data.*", "--rounds", "1", "--timeout", "1")
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        self.assertTrue(fixture.row(fixture.report(), "data.sqlite.orm.coldstart")["error"].startswith(
            "native process timed out after 1 s"))
        with open(os.path.join(fixture.dir, "grandchild")) as f:
            pid = int(f.read())
        for _ in range(50):
            try:
                with open(f"/proc/{pid}/stat") as f:
                    state = f.read().rsplit(")", 1)[1].split()[0]
            except FileNotFoundError:
                break
            if state == "Z":
                break
            time.sleep(0.1)
        else:
            self.fail(f"grandchild {pid} still running")

    def test_launch_failures(self):
        cases = [
            ("first line", "hello", "native printed hello before first-row"),
            ("exit after first-row", "exit3", "native process exited 3"),
            ("hung", "hang", "native process timed out after 1 s"),
        ]
        for case, mode, message in cases:
            with self.subTest(case):
                fixture = cold_fixture(self, mode)
                proc = fixture.run("--rows", "data.*", "--rounds", "1", "--timeout", "1")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                row = fixture.row(fixture.report(), "data.sqlite.orm.coldstart")
                self.assertEqual(row["error"], f"{message}\n{mode} stderr")
                with open(os.path.join(fixture.dir, "pgid")) as f:
                    pgid = int(f.read())
                with self.assertRaises(ProcessLookupError):
                    os.killpg(pgid, 0)


class SummaryTests(unittest.TestCase):
    HEADER = [
        "| Row | Managed ms | Native ms | Ratio | Spread | Size ratio | Bar | Gated |",
        "|---|---|---|---|---|---|---|---|",
    ]

    def summary_file(self, fixture):
        path = os.path.join(fixture.dir, "summary.md")
        with open(path, "w", encoding="utf-8") as f:
            f.write("existing\n")
        return path

    @staticmethod
    def read(path):
        with open(path, encoding="utf-8") as f:
            return f.read()

    def test_summary_table(self):
        fixture = Fixture(self)
        fixture.config["managed"] = {"png.decode": {"passesMs": [[10, 20, 30], [40, 50, 60]]}}
        fixture.config["native"] = {"decode": {"passesMs": [[5, 5, 5], [10, 10, 10]]}}
        path = self.summary_file(fixture)
        proc = fixture.run("--rounds", "2", "--passes", "3", "--summary", path)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        lines = self.read(path).splitlines()
        self.assertEqual(lines[0], "existing")
        self.assertEqual(lines[1:3], self.HEADER)
        self.assertEqual(lines[3], "| png.decode | 35.00 | 7.50 | 4.67, over 2.0x (not gated) | 4.00–5.00 | - | 2.0 | no |")
        self.assertTrue(lines[4].startswith("| png.encode | "), lines[4])
        self.assertEqual(lines[5], "")
        self.assertTrue(lines[-1].startswith("Host "), lines[-1])
        self.assertIn(f"pinned CPU {max(os.sched_getaffinity(0))}", lines[-1])
        self.assertIn("vector128 true", lines[-1])

    def test_summary_errors(self):
        fixture = Fixture(self)
        fixture.config["list"] = ["png.decode"]
        path = self.summary_file(fixture)
        proc = fixture.run("--summary", path)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        text = self.read(path)
        self.assertIn("Harness errors: row png.encode is in the table but darkraise-bench does not list it", text.splitlines())
        self.assertNotIn(self.HEADER[0], text)

        fixture = Fixture(self)
        fixture.config["native"] = {"decode": {"checksum": "2222222222222222"}}
        path = self.summary_file(fixture)
        proc = fixture.run("--summary", path)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        decode = next(line for line in self.read(path).splitlines() if line.startswith("| png.decode |"))
        self.assertTrue(
            decode.startswith("| png.decode | error: checksum mismatch: managed 1111111111111111, native 2222222222222222 |"),
            decode,
        )


LEDGER_KEYS = ["commit", "runId", "runAttempt", "startedUtc", "hostname", "cpu", "pinnedCpu", "virtualization", "natives",
               "runtime", "simd", "protocol", "rows"]
LEDGER_ROW_KEYS = ["id", "managedMs", "nativeMs", "ratio", "spread", "sizeRatio", "nativeSettings"]
HOST_FACTS = {"hostname": "pool-host", "cpu": "Test CPU", "pinnedCpu": 3, "virtualization": "kvm"}


def with_host_facts(report):
    report["host"].update(HOST_FACTS)
    return report


class LedgerTests(unittest.TestCase):
    def clean_report(self, env=None):
        fixture = Fixture(self)
        proc = fixture.run(env={"GITHUB_RUN_ID": "4242", **(env or {})})
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        fixture.write_json(fixture.out, with_host_facts(fixture.report()))
        return fixture

    @staticmethod
    def ledger(report_path, ledger_path):
        return subprocess.run([sys.executable, RUN, "ledger", report_path, ledger_path], capture_output=True, text=True,
                              timeout=120)

    @staticmethod
    def lines(path):
        with open(path, encoding="utf-8") as f:
            return [json.loads(line) for line in f.read().splitlines()]

    def test_appends_one_line(self):
        fixture = self.clean_report()
        ledger = os.path.join(fixture.dir, "results.jsonl")
        proc = self.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        lines = self.lines(ledger)
        self.assertEqual(len(lines), 1)
        line = lines[0]
        self.assertEqual(list(line), LEDGER_KEYS)
        report = fixture.report()
        self.assertEqual(line["runId"], "4242")
        self.assertIsNone(line["runAttempt"])
        for key, value in HOST_FACTS.items():
            self.assertEqual(line[key], value, key)
        self.assertEqual(line["natives"], report["toolchain"]["natives"])
        self.assertEqual(line["protocol"], report["protocol"])
        self.assertEqual(len(line["rows"]), 2)
        for row in line["rows"]:
            self.assertEqual(list(row), LEDGER_ROW_KEYS)
            source = fixture.row(report, row["id"])
            self.assertEqual(row, {key: source[key] for key in LEDGER_ROW_KEYS})

    def test_refusals_leave_the_file_unchanged(self):
        fixture = self.clean_report()
        ledger = os.path.join(fixture.dir, "results.jsonl")
        self.assertEqual(self.ledger(fixture.out, ledger).returncode, 0)

        def changed(change):
            report = fixture.report()
            change(report)
            return report

        cases = [
            ("duplicate run", fixture.report(), "ledger refused: run 4242 attempt 1 is already in the ledger"),
            ("report errors", changed(lambda r: r.__setitem__("errors", ["x"])), "ledger refused: the report has errors"),
            ("row error", changed(lambda r: r["rows"][0].__setitem__("error", "boom")),
             "ledger refused: row png.decode has an error"),
            ("missing report", None, "ledger refused: cannot read the report: "),
            ("not JSON", "{", "ledger refused: cannot read the report: "),
            ("no rows", changed(lambda r: r.pop("rows")), "ledger refused: cannot read the report: "),
            ("no host", changed(lambda r: r.__setitem__("host", None)), "ledger refused: cannot read the report: "),
            ("empty commit", changed(lambda r: r.__setitem__("commit", "")), "ledger refused: commit '' is not 40 hex digits"),
            ("null commit", changed(lambda r: r.__setitem__("commit", None)),
             "ledger refused: commit None is not 40 hex digits"),
            ("local run id", changed(lambda r: r.__setitem__("runId", "local")),
             "ledger refused: run id 'local' is not a CI run id"),
            ("empty run id", changed(lambda r: r.__setitem__("runId", "")), "ledger refused: run id '' is not a CI run id"),
            ("bad run attempt", changed(lambda r: r.__setitem__("runAttempt", 0)),
             "ledger refused: run attempt 0 is not a positive integer"),
        ] + [
            (f"null {key}", changed(lambda r, key=key: r["host"].__setitem__(key, None)), f"ledger refused: host {key} is null")
            for key in HOST_FACTS
        ]
        for case, report, message in cases:
            with self.subTest(case):
                path = os.path.join(fixture.dir, "changed.json")
                if os.path.exists(path):
                    os.remove(path)
                if isinstance(report, dict):
                    fixture.write_json(path, report)
                elif isinstance(report, str):
                    with open(path, "w", encoding="utf-8") as f:
                        f.write(report)
                with open(ledger, "rb") as f:
                    before = f.read()
                proc = self.ledger(path, ledger)
                self.assertEqual(proc.returncode, 1, proc.stderr)
                self.assertIn(message, proc.stderr)
                self.assertNotIn("Traceback", proc.stderr)
                with open(ledger, "rb") as f:
                    self.assertEqual(f.read(), before)

    def test_corrupt_ledger_line_is_refused(self):
        fixture = self.clean_report()
        ledger = os.path.join(fixture.dir, "results.jsonl")
        cases = (("not JSON", '{"runId": "1"}\n{\n'), ("not an object", '[1]\n'), ("nested too deeply", "[" * 100000 + "\n"))
        for case, text in cases:
            with self.subTest(case):
                with open(ledger, "w", encoding="utf-8") as f:
                    f.write(text)
                proc = self.ledger(fixture.out, ledger)
                self.assertEqual(proc.returncode, 1, proc.stderr)
                self.assertIn("ledger refused: results.jsonl line ", proc.stderr)
                self.assertIn(" is corrupt", proc.stderr)
                self.assertNotIn("Traceback", proc.stderr)
                with open(ledger, encoding="utf-8") as f:
                    self.assertEqual(f.read(), text)

    def test_unreadable_ledger_is_refused(self):
        fixture = self.clean_report()
        ledger = os.path.join(fixture.dir, "results.jsonl")
        with open(ledger, "wb") as f:
            f.write(b'{"runId": "1"}\n\xff\n')
        proc = self.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 1, proc.stderr)
        self.assertIn("ledger refused: cannot read results.jsonl: ", proc.stderr)
        self.assertNotIn("Traceback", proc.stderr)
        with open(ledger, "rb") as f:
            self.assertEqual(f.read(), b'{"runId": "1"}\n\xff\n')

    def test_run_attempts(self):
        fixture = self.clean_report()
        ledger = os.path.join(fixture.dir, "results.jsonl")
        report = fixture.report()

        def attempt(value):
            path = os.path.join(fixture.dir, f"attempt-{value}.json")
            fixture.write_json(path, dict(report, runAttempt=value))
            return self.ledger(path, ledger)

        with open(ledger, "w", encoding="utf-8") as f:
            f.write(json.dumps({"runId": "4242"}) + "\n")
        for value in (None, 1):
            with self.subTest(f"a line without runAttempt is attempt 1, against {value}"):
                proc = attempt(value)
                self.assertEqual(proc.returncode, 1, proc.stderr)
                self.assertIn("ledger refused: run 4242 attempt 1 is already in the ledger", proc.stderr)
        with self.subTest("a second attempt is a new measurement"):
            proc = attempt(2)
            self.assertEqual(proc.returncode, 0, proc.stderr)
            self.assertEqual([line.get("runAttempt") for line in self.lines(ledger)], [None, 2])
        with self.subTest("the same attempt twice"):
            proc = attempt(2)
            self.assertEqual(proc.returncode, 1, proc.stderr)
            self.assertIn("ledger refused: run 4242 attempt 2 is already in the ledger", proc.stderr)
            self.assertEqual(len(self.lines(ledger)), 2)

    def test_run_attempt_recorded(self):
        cases = [("2", 2), ("0", None), ("x", None), (None, None)]
        for value, expected in cases:
            with self.subTest(value):
                fixture = self.clean_report(env={} if value is None else {"GITHUB_RUN_ATTEMPT": value})
                self.assertEqual(fixture.report()["runAttempt"], expected)
                if expected is not None:
                    ledger = os.path.join(fixture.dir, "results.jsonl")
                    proc = self.ledger(fixture.out, ledger)
                    self.assertEqual(proc.returncode, 0, proc.stderr)
                    self.assertEqual(self.lines(ledger)[0]["runAttempt"], expected)

    def test_commit_is_none_when_git_fails(self):
        module = load_run_module()

        def timeout(command, *args, **kwargs):
            raise subprocess.TimeoutExpired(command, 60)

        cases = [
            ("git fails", lambda command, *a, **k: subprocess.CompletedProcess(command, 128, "", "fatal: not a git repository")),
            ("git prints nothing", lambda command, *a, **k: subprocess.CompletedProcess(command, 0, "", "")),
            ("git times out", timeout),
            ("git missing", mock.Mock(side_effect=FileNotFoundError("git"))),
        ]
        for case, fake in cases:
            with self.subTest(case):
                with mock.patch.dict(os.environ), mock.patch.object(module.subprocess, "run", side_effect=fake):
                    os.environ.pop("GITHUB_SHA", None)
                    self.assertIsNone(module.commit())

    def test_virtualization_unknown_is_none(self):
        module = load_run_module()

        def timeout(command, *args, **kwargs):
            raise subprocess.TimeoutExpired(command, 30)

        cases = [
            ("missing", mock.Mock(side_effect=FileNotFoundError("systemd-detect-virt")), None),
            ("times out", timeout, None),
            ("prints nothing", lambda command, *a, **k: subprocess.CompletedProcess(command, 1, "", ""), None),
            ("prints a value", lambda command, *a, **k: subprocess.CompletedProcess(command, 0, "kvm\n", ""), "kvm"),
        ]
        for case, fake, expected in cases:
            with self.subTest(case):
                with mock.patch.object(module.subprocess, "run", side_effect=fake):
                    self.assertEqual(module.virtualization(), expected)

    def test_ledger_null_checks(self):
        fixture = pending_fixture(self)
        proc = fixture.run("--rounds", "2", "--passes", "2", env={"GITHUB_RUN_ID": "4242"})
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        fixture.write_json(fixture.out, with_host_facts(fixture.report()))
        ledger = os.path.join(fixture.dir, "results.jsonl")
        proc = self.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        with open(ledger, encoding="utf-8") as f:
            line = json.loads(f.read())
        rows = {row["id"]: row for row in line["rows"]}
        self.assertEqual(list(rows["png.decode"]), LEDGER_ROW_KEYS)
        self.assertEqual(list(rows[PENDING_ROW["id"]]), LEDGER_ROW_KEYS + ["pending", "allocBytesPerOp"])
        self.assertIs(rows[PENDING_ROW["id"]]["pending"], True)
        self.assertIsNone(rows[PENDING_ROW["id"]]["ratio"])

        not_pending = fixture.report()
        fixture.row(not_pending, PENDING_ROW["id"])["pending"] = False
        null_ratio = fixture.report()
        fixture.row(null_ratio, "png.decode")["ratio"] = None
        cases = [
            ("pending false", not_pending, f"ledger refused: row {PENDING_ROW['id']} is not pending but has a null managedMs"),
            ("png row", null_ratio, "ledger refused: row png.decode is not pending but has a null ratio"),
        ]
        for case, report, message in cases:
            with self.subTest(case):
                report["runId"] = "other"
                path = os.path.join(fixture.dir, "changed.json")
                fixture.write_json(path, report)
                with open(ledger, "rb") as f:
                    before = f.read()
                proc = self.ledger(path, ledger)
                self.assertEqual(proc.returncode, 1, proc.stderr)
                self.assertIn(message, proc.stderr)
                with open(ledger, "rb") as f:
                    self.assertEqual(f.read(), before)



def load_run_module():
    spec = importlib.util.spec_from_file_location("bench_run_under_test", RUN)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def run_in_process(test, machine, cpuinfo_text, system=None, linux_calls=None):
    """run() with the managed list failing; linux_calls, when given, collects every Linux-only read."""
    fixture = Fixture(test)
    fixture.write_json(fixture.table_path, fixture.table)
    module = load_run_module()
    with open(fixture.cpuinfo, "w") as f:
        f.write(cpuinfo_text)
    started = []
    calls = linux_calls if linux_calls is not None else []
    real_run = subprocess.run
    real_open = open
    real_affinity = os.sched_getaffinity

    def fake_run(command, *args, **kwargs):
        if list(command) == [fixture.managed, "list"]:
            started.append(command)
            return subprocess.CompletedProcess(command, 1, "", "")
        if command[0] == "systemd-detect-virt":
            calls.append(command[0])
        return real_run(command, *args, **kwargs)

    def recording_open(path, *args, **kwargs):
        if str(path).startswith("/proc/") or path == fixture.cpuinfo:
            calls.append(path)
        return real_open(path, *args, **kwargs)

    def recording_affinity(pid):
        calls.append("sched_getaffinity")
        return real_affinity(pid)

    args = module.parse(["--managed", fixture.managed, "--out", fixture.out, "--assets-root", fixture.assets,
                         "--table", fixture.table_path])
    with contextlib.ExitStack() as stack:
        stack.enter_context(contextlib.redirect_stdout(io.StringIO()))
        stack.enter_context(mock.patch.dict(os.environ, {"BENCH_CPUINFO": fixture.cpuinfo}))
        stack.enter_context(mock.patch.object(module.platform, "machine", return_value=machine))
        stack.enter_context(mock.patch.object(module.subprocess, "run", side_effect=fake_run))
        stack.enter_context(mock.patch.object(module, "open", recording_open, create=True))
        stack.enter_context(mock.patch.object(module.os, "sched_getaffinity", recording_affinity))
        if system is not None:
            stack.enter_context(mock.patch.object(module.platform, "system", return_value=system))
        module.run(args)
    return fixture.report(), started


class InstructionSetTests(unittest.TestCase):
    def test_v3_preflight_names_each_missing_flag(self):
        flags = "fpu sse2 ssse3 sse4_1 sse4_2 popcnt avx avx2 bmi1 fma abm f16c xsave"
        report, started = run_in_process(self, "x86_64", f"processor\t: 0\nflags\t\t: {flags}\n\nprocessor\t: 1\nflags\t\t: {flags} bmi2 movbe\n")
        self.assertEqual(started, [])
        self.assertEqual(len(report["errors"]), 1, report["errors"])
        error = report["errors"][0]
        self.assertIn("bmi2", error)
        self.assertIn("movbe", error)
        for name in ("avx2", "bmi1", "fma", "abm"):
            self.assertNotIn(name, error)

    def test_v3_preflight_refuses_x86_64_flags_it_cannot_read(self):
        report, started = run_in_process(self, "x86_64", "processor\t: 0\nmodel name\t: unknown\n")
        self.assertEqual(started, [])
        self.assertEqual(len(report["errors"]), 1, report["errors"])
        self.assertIn("x86-64-v3", report["errors"][0])
        self.assertIn("none readable", report["errors"][0])

    def test_preflight_mode(self):
        module = load_run_module()
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, True)
        cpuinfo = os.path.join(directory, "cpuinfo")
        lacking = " ".join(flag for flag in V3_FLAGS if flag != "avx2")
        for flags, expected_exit, expected_out in ((lacking, 1, "host lacks x86-64-v3 CPU flags: avx2\n"),
                                                   (" ".join(V3_FLAGS), 0, "")):
            with open(cpuinfo, "w") as f:
                f.write(f"processor\t: 0\nflags\t\t: {flags}\n")
            out = io.StringIO()
            with mock.patch.object(module.platform, "machine", return_value="x86_64"), \
                    mock.patch.object(module, "CPUINFO", cpuinfo, create=True), \
                    mock.patch.object(module.subprocess, "run", side_effect=AssertionError("started a process")), \
                    contextlib.redirect_stdout(out):
                self.assertEqual(module.main(["--preflight"]), expected_exit)
            self.assertEqual(out.getvalue(), expected_out)

    def test_v3_preflight_skips_arm64(self):
        report, started = run_in_process(self, "aarch64", "processor\t: 0\nFeatures\t: fp asimd evtstrm aes crc32\n")
        self.assertEqual(len(started), 1)
        self.assertFalse(any(name in error for error in report["errors"] for name in V3_FLAGS), report["errors"])
        self.assertFalse(any("x86-64-v3" in error for error in report["errors"]), report["errors"])

    def test_bench_project_targets_v3_on_x64_only(self):
        project = ET.parse(BENCH_PROJECT).getroot()
        found = []
        for group in project.iter("PropertyGroup"):
            for element in group.iter("IlcInstructionSet"):
                found.append((element, (group.get("Condition") or "") + " " + (element.get("Condition") or "")))
        self.assertEqual(len(found), 1, found)
        element, condition = found[0]
        self.assertEqual((element.text or "").strip(), "x86-64-v3")
        runtime_ids = {value for value in re.findall(r"'([^']*)'", condition) if not value.startswith("$(")}
        self.assertEqual(runtime_ids, {"linux-x64", "win-x64"}, condition)
        self.assertIn("$(RuntimeIdentifier)", condition)


class HostTests(unittest.TestCase):
    def test_fixture_runs_never_read_the_host_cpuinfo(self):
        fixture = Fixture(self)
        real_run = subprocess.run
        envs = []

        def recording(*args, **kwargs):
            envs.append(kwargs.get("env"))
            return real_run(*args, **kwargs)

        with mock.patch.dict(os.environ, {"GITHUB_RUN_ATTEMPT": "7"}), mock.patch.object(subprocess, "run", recording):
            fixture.run("--rows", "png.decode")
            fixture.run("--rows", "png.decode", env={"GITHUB_RUN_ATTEMPT": "2"})
        self.assertEqual(len(envs), 2)
        for env in envs:
            self.assertEqual(env["BENCH_CPUINFO"], fixture.cpuinfo)
        self.assertNotIn("GITHUB_RUN_ATTEMPT", envs[0])
        self.assertEqual(envs[1]["GITHUB_RUN_ATTEMPT"], "2")
        self.assertEqual(fixture.report()["host"]["cpuinfoPath"], fixture.cpuinfo)

        without_avx2 = os.path.join(fixture.dir, "cpuinfo-no-avx2")
        with open(without_avx2, "w") as f:
            f.write(cpuinfo_text([flag for flag in V3_FLAGS if flag != "avx2"]))
        missing = os.path.join(fixture.dir, "no-such-cpuinfo")
        for case, path, message in (
            ("no avx2", without_avx2, "host lacks x86-64-v3 CPU flags: avx2"),
            ("unreadable", missing, f"host lacks x86-64-v3 CPU flags: none readable from {missing}"),
        ):
            with self.subTest(case):
                if not X86_HOST:
                    self.skipTest("run.py checks the x86-64-v3 flags only on an x86-64 host")
                proc = fixture.run(env={"BENCH_CPUINFO": path})
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                report = fixture.report()
                self.assertEqual(report["errors"], [message])
                self.assertEqual(report["host"]["cpuinfoPath"], path)

    @unittest.skipUnless(X86_HOST, "run.py checks the x86-64-v3 flags only on an x86-64 host")
    def test_stopped_report_names_its_host(self):
        fixture = Fixture(self)
        with open(fixture.cpuinfo, "w") as f:
            f.write(cpuinfo_text(["avx", "bmi1"]))
        summary = os.path.join(fixture.dir, "summary.md")
        proc = fixture.run("--summary", summary)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        report = fixture.report()
        self.assertEqual(len(report["errors"]), 1, report["errors"])
        self.assertIn("x86-64-v3", report["errors"][0])
        host = report["host"]
        self.assertEqual(set(host), HOST_KEYS)
        self.assertEqual(host["system"], "Linux")
        self.assertEqual(host["cpu"], FIXTURE_CPU)
        toolchain = report["toolchain"]
        self.assertIn("cc", toolchain)
        self.assertEqual({key: toolchain[key] for key in ("runtime", "aot", "simd", "natives")},
                         {"runtime": None, "aot": None, "simd": None, "natives": {}})
        with open(summary, encoding="utf-8") as f:
            lines = f.read().splitlines()
        self.assertTrue(lines[0].startswith("Harness errors: host lacks x86-64-v3"), lines)
        self.assertTrue(lines[-1].startswith(f"Host {host['hostname']}: {FIXTURE_CPU}, pinned CPU "), lines)

        calls = []
        darwin, started = run_in_process(self, "x86_64", cpuinfo_text(V3_FLAGS), "Darwin", calls)
        self.assertEqual(started, [])
        self.assertEqual(calls, [])
        self.assertEqual(len(darwin["errors"]), 1, darwin["errors"])
        self.assertIn("Darwin", darwin["errors"][0])
        self.assertEqual(set(darwin["host"]), HOST_KEYS)
        self.assertEqual(darwin["host"]["system"], "Darwin")
        self.assertEqual(darwin["host"]["hostname"], socket.gethostname())
        for key in LINUX_ONLY:
            self.assertIsNone(darwin["host"][key], key)
        module = load_run_module()
        self.assertTrue(module.summary_lines(darwin)[-1].startswith("Host "), module.summary_lines(darwin))

    def test_load_warning_and_unreadable_loadavg(self):
        for case, value, warned in (("busy", "2.50 1.00 0.50", True), ("quiet", "0.50 2.50 2.50", False),
                                    ("unreadable", None, False)):
            with self.subTest(case):
                fixture = Fixture(self)
                module = load_run_module()
                with mock.patch.object(module, "loadavg", return_value=value):
                    code, stdout = fixture.run_here(module=module)
                self.assertEqual(code, 0, stdout)
                self.assertEqual(fixture.report()["host"]["loadavgAfter"], value)
                warnings = [line for line in stdout.splitlines() if line.startswith("::warning::")]
                self.assertEqual(len(warnings), 1 if warned else 0, stdout)
        module = load_run_module()
        with mock.patch.object(module, "open", side_effect=OSError("no /proc"), create=True):
            self.assertIsNone(module.loadavg())


class SummaryOutputTests(unittest.TestCase):
    def test_summary_lines_also_on_stdout(self):
        fixture = Fixture(self)
        path = os.path.join(fixture.dir, "summary.md")
        with open(path, "w", encoding="utf-8") as f:
            f.write("existing\n")
        proc = fixture.run("--summary", path)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        with open(path, encoding="utf-8") as f:
            written = f.read().splitlines()[1:]
        self.assertTrue(written[0].startswith("| Row |"), written)
        self.assertIn("\n".join(written) + "\n", proc.stdout)

    def test_summary_gated_text(self):
        fixture = Fixture(self)
        fixture.table["rows"][0]["gated"] = True
        fixture.config["managed"] = {"default": {"passesMs": [3.0] * 5}}
        fixture.config["native"] = {"default": {"passesMs": [1.0] * 5}}
        path = os.path.join(fixture.dir, "summary.md")
        proc = fixture.run("--summary", path)
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        with open(path, encoding="utf-8") as f:
            lines = f.read().splitlines()
        decode = next(line for line in lines if line.startswith("| png.decode |"))
        encode = next(line for line in lines if line.startswith("| png.encode |"))
        self.assertIn("| 3.00, over 2.0x (gated) |", decode)
        self.assertIn("| 3.00, over 2.0x (not gated) |", encode)


class ResultCheckTests(unittest.TestCase):
    def test_row_keeps_stderr_tails(self):
        with self.subTest("success keeps the last 20 lines per side"):
            fixture = Fixture(self)
            fixture.config["managed"] = {"default": {"stderr": [f"managed {i}" for i in range(1, 26)]}}
            fixture.config["native"] = {"default": {"stderr": [f"native {i}" for i in range(1, 26)]}}
            proc = fixture.run("--rows", "png.decode")
            self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
            row = fixture.row(fixture.report(), "png.decode")
            self.assertEqual(row["stderr"], {"managed": [f"managed {i}" for i in range(6, 26)],
                                             "native": [f"native {i}" for i in range(6, 26)]})
        with self.subTest("a timed-out process keeps its partial stderr"):
            fixture = Fixture(self)
            fixture.config["managed"] = {"png.decode": {"stderr": ["before the sleep"], "stderrFirst": True, "sleep": 5}}
            proc = fixture.run("--rows", "png.decode", "--timeout", "1")
            self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
            row = fixture.row(fixture.report(), "png.decode")
            self.assertTrue(row["error"].startswith("managed process timed out after 1 s"), row["error"])
            self.assertEqual(row["stderr"], {"managed": ["before the sleep"], "native": []})
        with self.subTest("no output gives empty lists"):
            fixture = Fixture(self)
            proc = fixture.run("--rows", "png.decode")
            self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
            self.assertEqual(fixture.row(fixture.report(), "png.decode")["stderr"], {"managed": [], "native": []})

    def test_result_identity_and_stable_sizes(self):
        cases = [
            ("managed row", "png.decode", {"managed": {"png.decode": {"row": "png.encode"}}}, (),
             "managed result names row 'png.encode', not png.decode"),
            ("native row", "png.decode", {"native": {"decode": {"row": "decode"}}}, (),
             "native result names row 'decode', not png.decode"),
            ("side", "png.decode", {"managed": {"png.decode": {"side": "native"}}}, (),
             "managed result names side 'native'"),
            ("sizes between rounds", "png.encode", {"native": {"encode": {"bytesOut": [[10, 10], [10, 12]]}}},
             ("--rounds", "2"), "native bytesOut differs between rounds for input 1: 10, 12"),
            ("size counts between rounds", "png.encode", {"native": {"encode": {"bytesOut": [[10, 10], [10]]}}},
             ("--rounds", "2"), "native bytesOut counts differ between rounds: 2, 1"),
        ]
        for case, row_id, config, extra, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                fixture.config.update(config)
                proc = fixture.run("--rows", row_id, *extra)
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                row = fixture.row(fixture.report(), row_id)
                self.assertEqual(row["error"], message)
                self.assertIsNone(row["ratio"])

    def test_bytes_out_validation(self):
        for case, sizes, error in (
            ("two sizes against the native's three", [10, 10], "bytesOut counts differ: managed 2, native 3"),
            ("four sizes for three inputs", [10, 10, 10, 10], "managed returned an invalid bytesOut: expected 1 to 3 positive sizes"),
            ("no size", [], "managed returned an invalid bytesOut: expected 1 to 3 positive sizes"),
            ("a zero size", [10, 0, 10], "managed returned an invalid bytesOut: expected 1 to 3 positive sizes"),
        ):
            with self.subTest(case):
                fixture = Fixture(self)
                fixture.files["c.png"] = b"cc-png"
                with open(os.path.join(fixture.images, "c.png"), "wb") as f:
                    f.write(fixture.files["c.png"])
                fixture.pin()
                fixture.config["managed"] = {"png.encode": {"bytesOut": sizes}}
                proc = fixture.run("--rows", "png.encode")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                self.assertEqual(fixture.row(fixture.report(), "png.encode")["error"], error)

    def test_bytes_out_may_cover_a_subset_of_the_inputs(self):
        # The JPEG encode rows encode only the sequential files of their corpus, on both sides.
        fixture = Fixture(self)
        fixture.files["c.png"] = b"cc-png"
        with open(os.path.join(fixture.images, "c.png"), "wb") as f:
            f.write(fixture.files["c.png"])
        fixture.pin()
        fixture.config["managed"] = {"png.encode": {"bytesOut": [10, 30]}}
        fixture.config["native"] = {"encode": {"bytesOut": [20, 20]}}
        proc = fixture.run("--rows", "png.encode")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        row = fixture.row(fixture.report(), "png.encode")
        self.assertIsNone(row["error"])
        self.assertEqual(row["bytesOut"], {"managed": [10, 30], "native": [20, 20]})
        self.assertEqual(row["sizeRatio"], 1.0)

    def test_encode_row_alone_skips_cross_check(self):
        fixture = Fixture(self)
        fixture.config["managed"] = {"png.encode": {"checksum": "3333333333333333"}}
        fixture.config["native"] = {"encode": {"checksum": "3333333333333333"}}
        proc = fixture.run("--rows", "png.encode")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        report = fixture.report()
        self.assertEqual(report["errors"], [])
        self.assertEqual([row["id"] for row in report["rows"]], ["png.encode"])
        self.assertIsNone(report["rows"][0]["error"])

    def test_native_process_failures(self):
        cases = [
            ("exit", {"exit": 3, "stderr": ["native broke"]}, "native process exited 3"),
            ("not json", {"raw": "not json"}, "native printed no single JSON object"),
        ]
        for case, behaviour, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                fixture.config["native"] = {"decode": behaviour}
                proc = fixture.run("--rows", "png.decode")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                row = fixture.row(fixture.report(), "png.decode")
                self.assertEqual(row["error"].splitlines()[0], message)
                if case == "exit":
                    self.assertEqual(row["error"].splitlines()[1:], ["native broke"])
                    self.assertEqual(row["stderr"]["native"], ["native broke"])

    def test_os_error_paths(self):
        with self.subTest("the pinned process cannot start"):
            fixture = Fixture(self)
            module = load_run_module()
            real_run = subprocess.run

            def no_taskset(command, *args, **kwargs):
                if command[0] == "taskset":
                    raise FileNotFoundError(2, "No such file or directory", "taskset")
                return real_run(command, *args, **kwargs)

            with mock.patch.object(module.subprocess, "run", side_effect=no_taskset):
                code, stdout = fixture.run_here("--rows", "png.decode", module=module)
            self.assertEqual(code, 1, stdout)
            error = fixture.row(fixture.report(), "png.decode")["error"]
            self.assertTrue(error.startswith("managed process could not start:"), error)
        with self.subTest("the native build times out"):
            fixture = Fixture(self)
            fixture.table["natives"]["png"]["build"] = "exec sleep 5"
            module = load_run_module()
            with mock.patch.object(module, "BUILD_TIMEOUT", 0.1):
                code, stdout = fixture.run_here("--rows", "png.decode", module=module)
            self.assertEqual(code, 1, stdout)
            error = fixture.row(fixture.report(), "png.decode")["error"]
            self.assertTrue(error.startswith("native png failed to build: timed out after"), error)


class ArgumentAndTableTests(unittest.TestCase):
    def test_zero_and_negative_counts_refused(self):
        for extra in (("--rounds", "0"), ("--passes", "0"), ("--warmup", "-1")):
            with self.subTest(extra):
                fixture = Fixture(self)
                proc = fixture.run(*extra)
                self.assertEqual(proc.returncode, 2, proc.stdout + proc.stderr)
                self.assertIn("--rounds and --passes must be at least 1, --warmup at least 0", proc.stderr)
                self.assertFalse(os.path.exists(fixture.out))

    def test_resolve_corpus_branches(self):
        def other_glob(fixture):
            register = os.path.join(fixture.assets, "register.json")
            with open(register) as f:
                value = json.load(f)
            value["assets"][0]["pathGlob"] = "benchmark/png/*.png"
            fixture.write_json(register, value)

        cases = [
            ("unknown corpus", lambda fixture: fixture.table["rows"][0].__setitem__("corpus", "nope"),
             "unknown corpus nope"),
            ("path glob", other_glob, "corpus benchmark.png has pathGlob benchmark/png/*.png, not <dir>/**"),
        ]
        for case, change, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                change(fixture)
                proc = fixture.run("--rows", "png.decode")
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                self.assertEqual(fixture.row(fixture.report(), "png.decode")["error"], message)
                self.assertEqual(fixture.call_lines(), [])

    def test_malformed_tables(self):
        def no_gated(table):
            del table["rows"][0]["gated"]

        def no_build(table):
            del table["natives"]["png"]["build"]

        cases = [
            ("missing key", no_gated, "every row needs id, corpus, native, operation, compare, options, bar, gated"),
            ("unknown native", set_row("native", "nope"), "row png.decode names an unknown native nope"),
            ("native without build", no_build, "native png needs a source and a build"),
        ]
        for case, change, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
                change(fixture.table)
                proc = fixture.run()
                self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
                self.assertEqual(fixture.report()["errors"], [f"cannot read the table: {message}"])
                self.assertEqual(fixture.call_lines(), [])


def judged_fixture(test, rows, bar=1.2, gated=True):
    """Provider rows that both stubs run."""
    fixture = data_fixture(test, rows)
    fixture.table["rows"] = fixture.table["rows"][2:]
    for row in fixture.table["rows"]:
        del row["managed"]
        row.update(bar=bar, gated=gated)
    fixture.config["list"] = [row["id"] for row in fixture.table["rows"]]
    fixture.config["managed"] = {"default": {"alloc": [100]}}
    return fixture


def passes(*rounds):
    return {"alloc": [100], "passesMs": [[value] * 5 for value in rounds]}


SQLITE_BYKEY = "data.sqlite.orm.bykey"
SQLITE_LIST = "data.sqlite.orm.list"


class VerdictTests(unittest.TestCase):
    def test_bounds_follow_students_t_on_logarithms(self):
        module = load_run_module()
        for rounds, t in ((5, 2.776), (10, 2.262), (15, 2.145)):
            with self.subTest(rounds):
                ratios = [math.exp(0.1 * i) for i in range(rounds)]
                mean, deviation = 0.1 * (rounds - 1) / 2, statistics.stdev(0.1 * i for i in range(rounds))
                found = module.verdict(ratios, 100)
                self.assertEqual((found["rounds"], found["verdict"]), (rounds, "within"))
                self.assertAlmostEqual(found["centre"], math.exp(mean))
                self.assertAlmostEqual(found["low"], math.exp(mean - t * deviation / math.sqrt(rounds)))
                self.assertAlmostEqual(found["high"], math.exp(mean + t * deviation / math.sqrt(rounds)))

    def test_verdict(self):
        module = load_run_module()
        cases = [
            ("at the bar", [1.2] * 5, 1.2, "within"),
            ("above it", [1.21] * 5, 1.2, "over"),
            ("wide after five", [1.1, 1.3, 1.1, 1.3, 1.2], 1.2, None),
            ("above it, but too wide to say so", [1.2, 1.3, 1.1, 1.4, 1.25], 1.2, None),
            ("wide after ten", [1.1, 1.3] * 5, 1.2, None),
            ("wide after fifteen", [1.1, 1.3, 1.2] * 5, 1.2, "undecided"),
            ("wide but a higher bar", [1.1, 1.3, 1.1, 1.3, 1.2], 1.5, "within"),
        ]
        for case, ratios, bar, expected in cases:
            with self.subTest(case):
                self.assertEqual(module.verdict(ratios, bar)["verdict"], expected)
        for rounds in (0, 1, 3, 7):
            with self.subTest(f"{rounds} rounds have no bounds"):
                self.assertEqual(module.verdict([1.0] * rounds, 1.2),
                                 {"centre": None, "low": None, "high": None, "rounds": rounds, "verdict": None})

    def test_settled_reads_the_last_timed_pass_over_the_warm_up_before_it(self):
        module = load_run_module()

        def result(last, *warmup):
            return {"passesMs": [50.0, last], "warmupMs": list(warmup)}

        cases = [
            ("flat", [result(100, *[100] * 7)], True),
            ("at the limit", [result(85, *[100] * 7)], True),
            ("still falling", [result(84, *[100] * 7)], False),
            ("the slow first passes are left out", [result(100, 900, 900, 900, 900, 900, 900, 900, 900, *[100] * 7)], True),
            ("the median round decides", [result(50, 100), result(100, 100), result(100, 100)], True),
            ("no warm-up passes named", [{"passesMs": [1.0]}], None),
            ("no warm-up", [result(100)], None),
            ("no round", [], None),
        ]
        for case, results, expected in cases:
            with self.subTest(case):
                self.assertIs(module.has_settled(results), expected)

    def test_rulings_file(self):
        module = load_run_module()
        table = {"rows": [{"id": SQLITE_BYKEY, "provider": "sqlite"}, {"id": "png.decode"}]}
        self.assertIsInstance(module.read_rulings(module.DEFAULT_RULINGS, module.load_table(REAL_TABLE)), dict)
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, True)
        path = os.path.join(directory, "rulings.txt")
        good = f"{SQLITE_BYKEY}\t1.5\t2027-01-10\tOwner choice, reported on 2027-01-10\n"
        with open(path, "w") as f:
            f.write("# heading\n\n" + good)
        self.assertEqual(module.read_rulings(path, table), {SQLITE_BYKEY: 1.5})
        for case, text, message in (
            ("a field missing", f"{SQLITE_BYKEY}\t1.5\t2027-01-10\n", "line 1: expected <row>"),
            ("no words", f"{SQLITE_BYKEY}\t1.5\t2027-01-10\t \n", "line 1: expected <row>"),
            ("no data row", good.replace(SQLITE_BYKEY, "png.decode"), "png.decode is not a data row of the table"),
            ("a row the table lacks", good.replace("bykey", "bykye"), "line 1: data.sqlite.orm.bykye is not a data row of the table"),
            ("twice", good + good, f"line 2: a second ruling for {SQLITE_BYKEY}"),
            ("a bar that is no number", good.replace("1.5", "x"), "line 1: "),
            ("a bar of nan", good.replace("1.5", "nan"), "the bar must be a number above zero"),
            ("a bad date", good.replace("2027-01-10\tO", "2027-13-10\tO"), "line 1: "),
            ("a date without hyphens", good.replace("2027-01-10\tO", "20270110\tO"), "line 1: 20270110 is not YYYY-MM-DD"),
        ):
            with self.subTest(case):
                with open(path, "w") as f:
                    f.write(text)
                with self.assertRaisesRegex(ValueError, re.escape(message)):
                    module.read_rulings(path, table)


    def test_another_table_has_no_rulings_of_the_repository(self):
        module = load_run_module()
        for argv in (["--managed", "m", "--out", "o"], ["met", "results.jsonl"]):
            with self.subTest(argv[0]):
                self.assertEqual(module.parse(argv).rulings, module.DEFAULT_RULINGS)
                self.assertEqual(module.parse([*argv, "--table", os.path.relpath(REAL_TABLE)]).rulings, module.DEFAULT_RULINGS)
                self.assertIsNone(module.parse([*argv, "--table", "other.json"]).rulings)
                self.assertEqual(module.parse([*argv, "--table", "other.json", "--rulings", "r"]).rulings, "r")
        self.assertEqual(module.read_rulings(None, {"rows": []}), {})


class DataVerdictRunTests(unittest.TestCase):
    """Whole runs of stub pairs; the measured processes are the stubs' own."""

    def run_pair(self, managed, *extra, bar=1.2, native=None):
        fixture = judged_fixture(self, [("sqlite", "orm.bykey")], bar)
        fixture.config["managed"] = {SQLITE_BYKEY: managed}
        fixture.config["native"] = {"orm.bykey": native or {}}
        summary = os.path.join(fixture.dir, "summary.md")
        proc = fixture.run("--summary", summary, *extra)
        return fixture, proc, fixture.row(fixture.report(), SQLITE_BYKEY), "\n".join(read_lines(summary))

    def test_over_undecided_and_ruled(self):
        with self.subTest("1.3 is over after five rounds"):
            _, proc, row, summary = self.run_pair(passes(1.3, 1.31))
            self.assertEqual((proc.returncode, row["verdict"], row["rounds"]), (1, "over", 5), proc.stderr)
            self.assertIn("| 1.20 | over | yes |", summary)
        with self.subTest("near the bar it stays undecided after fifteen"):
            fixture, proc, row, summary = self.run_pair(passes(1.1, 1.3))
            self.assertEqual((proc.returncode, row["verdict"], row["rounds"], row["reason"]), (1, "undecided", 15, "15 rounds"))
            self.assertEqual([len(row["roundMedians"][side]) for side in ("managed", "native")], [15, 15])
            self.assertEqual(len([line for line in fixture.call_lines() if "seed" not in line]), 30)
            self.assertIn("undecided: 15 rounds", summary)
        with self.subTest("a ruling is the row's bar"):
            directory = tempfile.mkdtemp()
            self.addCleanup(shutil.rmtree, directory, True)
            rulings = os.path.join(directory, "rulings.txt")
            with open(rulings, "w") as f:
                f.write(f"{SQLITE_BYKEY}\t1.5\t2027-01-10\tAccept it\n")
            _, proc, row, _ = self.run_pair(passes(1.3, 1.31), "--rulings", rulings)
            self.assertEqual((proc.returncode, row["verdict"], row["bar"]), (0, "within", 1.5), proc.stdout + proc.stderr)
            with open(rulings, "w") as f:
                f.write("nonsense\n")
            fixture = judged_fixture(self, [("sqlite", "orm.bykey")])
            self.assertEqual(fixture.run("--rulings", rulings).returncode, 1)
            self.assertIn("cannot read the rulings: ", fixture.report()["errors"][0])

    def test_within_but_unsettled_fails_a_gated_row(self):
        fixture, proc, row, summary = self.run_pair(passes(0.5), "--floor", "7000", native={"warmupMs": [2.0] * 7})
        self.assertEqual((proc.returncode, row["verdict"], row["settled"], row["floorMs"]), (1, "within", False, 7000))
        self.assertIn("within, the reference had not settled", summary)
        with self.subTest("a tool that names no warm-up is not taken as settled"):
            _, proc, row, summary = self.run_pair(passes(0.5), native={"extra": {"warmupMs": None}})
            self.assertEqual((proc.returncode, row["settled"]), (1, None))
            self.assertIn("| within, the reference named no warm-up passes | yes |", summary)
        with self.subTest("a settled one passes"):
            _, proc, row, _ = self.run_pair(passes(0.5))
            self.assertEqual((proc.returncode, row["settled"], row["floorMs"]), (0, True, load_run_module().FLOOR_MS))

    def test_a_low_floor_is_named_and_one_not_kept_is_refused(self):
        _, proc, row, summary = self.run_pair(passes(0.5), "--floor", "7")
        self.assertEqual((proc.returncode, row["floorMs"]), (0, 7))
        self.assertIn(f"| within, not counted: a floor of 7 ms, under {load_run_module().FLOOR_MS} | yes |", summary)
        _, proc, row, _ = self.run_pair(passes(0.5), "--floor", "7", native={"extra": {"floorMs": 6}})
        self.assertEqual((proc.returncode, row["error"]), (1, "native warmed up for a floor of 6 ms, not 7"))

    def test_ledger_keeps_the_rounds_and_refuses_a_cut_off_report(self):
        fixture, proc, row, _ = self.run_pair(passes(0.5, 0.52))
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        report = dict(with_host_facts(fixture.report()), runId="4242")
        self.assertIs(report["complete"], True)
        self.assertEqual(report["protocol"], {"rounds": 5, "passes": 5, "warmup": 1})
        ledger = os.path.join(fixture.dir, "results.jsonl")
        for case, changed in (("cut off", dict(report, complete=False)),
                              ("no mark", {k: v for k, v in report.items() if k != "complete"})):
            with self.subTest(case):
                fixture.write_json(fixture.out, changed)
                proc = LedgerTests.ledger(fixture.out, ledger)
                self.assertEqual(proc.returncode, 1, proc.stderr)
                self.assertIn("ledger refused: the report is not complete", proc.stderr)
                self.assertFalse(os.path.exists(ledger))
        fixture.write_json(fixture.out, report)
        self.assertEqual(LedgerTests.ledger(fixture.out, ledger).returncode, 0)
        kept = json.loads(read_lines(ledger)[0])["rows"][0]
        new = ["floorMs", "settled", "roundMedians", "centre", "low", "high", "rounds", "verdict"]
        self.assertEqual(list(kept), LEDGER_ROW_KEYS + ["pending", "allocBytesPerOp", *new])
        self.assertEqual({key: kept[key] for key in new}, {key: row[key] for key in new})
        self.assertEqual(kept["roundMedians"], {"managed": [0.5, 0.52, 0.5, 0.52, 0.5], "native": [1.0] * 5})

    def test_ledger_keeps_the_verdicts_beside_a_failed_data_row(self):
        fixture = judged_fixture(self, [("sqlite", "orm.bykey"), ("sqlite", "orm.list")])
        fixture.table["rows"].insert(0, SPEC_TABLE["rows"][0])
        fixture.config["list"].append(SPEC_TABLE["rows"][0]["id"])
        fixture.config["managed"] = {"default": passes(1.0), SQLITE_BYKEY: passes(1.4)}
        fixture.config["native"] = {"orm.list": {"exit": 3, "stderr": ["it broke"]}}
        proc = fixture.run()
        self.assertEqual(proc.returncode, 1, proc.stdout + proc.stderr)
        report = dict(with_host_facts(fixture.report()), runId="4242")
        fixture.write_json(fixture.out, report)
        ledger = os.path.join(fixture.dir, "results.jsonl")
        proc = LedgerTests.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        kept = {row["id"]: row for row in json.loads(read_lines(ledger)[0])["rows"]}
        self.assertEqual(kept[SQLITE_BYKEY]["verdict"], "over")
        self.assertNotIn("error", kept[SQLITE_BYKEY])
        self.assertEqual({key: kept[SQLITE_LIST][key] for key in ("error", "managedMs", "roundMedians", "verdict")},
                         {"error": "native process exited 3", "managedMs": None, "roundMedians": None, "verdict": None})
        proc = subprocess.run([sys.executable, RUN, "met", ledger, "--table", fixture.table_path], capture_output=True, text=True,
                              timeout=120)
        self.assertEqual(proc.returncode, 1, proc.stderr)
        self.assertRegex(proc.stdout, rf"missed: {SQLITE_BYKEY} at \w+: over on ")
        self.assertRegex(proc.stdout, rf"open: {SQLITE_LIST} at \w+: no run counts: .*, 1 of 4 dispatches")
        with self.subTest("a failed row without a provider still refuses the report"):
            fixture.row(report, "png.decode")["error"] = "boom"
            fixture.write_json(fixture.out, dict(report, runId="4243"))
            proc = LedgerTests.ledger(fixture.out, ledger)
            self.assertEqual(proc.returncode, 1)
            self.assertIn("ledger refused: row png.decode has an error", proc.stderr)


def fake_sides(module, ratios, fail=None):
    """Replaces the measured processes: ratios[row id] is a list, one per round; returns the (row, side) calls."""
    calls = []

    def run_side(row, side, natives, cpu, args):
        number = calls.count((row["id"], side))
        calls.append((row["id"], side))
        if fail == (row["id"], side, number + 1):
            return None, [], "broke"
        value = ratios[row["id"]][number % len(ratios[row["id"]])] if side == "managed" else 1.0
        return {"passesMs": [value] * 5, "checksum": "1", "allocBytesPerOp": 1, "floorMs": args.floor, "warmupMs": [1.0] * 7,
                "aot": True}, [], None

    module.run_side = run_side
    return calls


class RoundsTests(unittest.TestCase):
    ROWS = [("sqlite", "orm.bykey"), ("sqlite", "orm.list")]
    WIDE = [1.1, 1.3]

    def run_rows(self, ratios, *extra, fail=None, clock=None):
        fixture = judged_fixture(self, self.ROWS, gated=False)
        module = load_run_module()
        calls = fake_sides(module, ratios, fail)
        if clock is not None:
            module.time = mock.Mock(monotonic=clock(calls))
        code, _ = fixture.run_here(*extra, module=module)
        report = fixture.report()
        return code, calls, fixture.row(report, SQLITE_BYKEY), fixture.row(report, SQLITE_LIST), report

    def test_every_row_gets_its_first_rounds_before_any_gets_more(self):
        code, calls, first, second, _ = self.run_rows({SQLITE_BYKEY: self.WIDE, SQLITE_LIST: [0.9]})
        self.assertEqual((code, first["rounds"], first["verdict"]), (0, 15, "undecided"))
        self.assertEqual((second["rounds"], second["verdict"]), (5, "within"))
        self.assertEqual([row for row, _ in calls], [SQLITE_BYKEY] * 10 + [SQLITE_LIST] * 10 + [SQLITE_BYKEY] * 20)

    def test_max_rounds(self):
        _, _, first, _, _ = self.run_rows({SQLITE_BYKEY: self.WIDE, SQLITE_LIST: [0.9]}, "--max-rounds", "10")
        self.assertEqual((first["rounds"], first["verdict"], first["reason"]), (10, "undecided", "10 rounds"))

    def test_another_number_of_rounds_has_no_verdict(self):
        for rounds in (3, 10):
            with self.subTest(rounds):
                _, calls, first, _, report = self.run_rows({SQLITE_BYKEY: self.WIDE, SQLITE_LIST: [0.9]}, "--rounds", str(rounds))
                self.assertEqual(len(calls), 4 * rounds)
                self.assertEqual({key: first[key] for key in ("centre", "verdict", "rounds", "reason")},
                                 {"centre": None, "verdict": None, "rounds": rounds, "reason": None})
                self.assertIs(report["complete"], True)

    def test_no_round_starts_after_the_time_limit(self):
        with self.subTest("no time left: the first five are still run"):
            _, calls, first, second, report = self.run_rows({SQLITE_BYKEY: self.WIDE, SQLITE_LIST: self.WIDE}, "--minutes", "0")
            self.assertEqual(len(calls), 20)
            for row in (first, second):
                self.assertEqual((row["rounds"], row["verdict"], row["reason"]),
                                 (5, "undecided", "no round starts after 0 minutes"))
                self.assertIsNotNone(row["high"])
            self.assertIs(report["complete"], True)
        with self.subTest("time runs out in the middle of a step: its rounds are dropped"):
            _, calls, first, second, _ = self.run_rows(
                {SQLITE_BYKEY: self.WIDE, SQLITE_LIST: self.WIDE}, "--minutes", "1",
                clock=lambda calls: lambda: 61.0 if len(calls) >= 24 else 0.0)
            self.assertEqual(len(calls), 24)
            self.assertEqual((first["rounds"], len(first["roundMedians"]["managed"]), second["rounds"]), (5, 5, 5))

    def test_a_failure_in_a_later_round_fails_the_row(self):
        code, _, first, second, _ = self.run_rows({SQLITE_BYKEY: self.WIDE, SQLITE_LIST: [0.9]}, fail=(SQLITE_BYKEY, "native", 7))
        self.assertEqual((code, first["error"], first["verdict"], first["ratio"]), (1, "broke", None, None))
        self.assertIsNone(second["error"])

    def test_the_load_warning_is_not_for_data_rows(self):
        for rows, warned in (("png.decode", True), (SQLITE_BYKEY, False)):
            with self.subTest(rows):
                fixture = data_fixture(self, [("sqlite", "orm.bykey")])
                module = load_run_module()
                with mock.patch.object(module, "loadavg", return_value="9.00 1.00 1.00"):
                    code, out = fixture.run_here("--rows", rows, "--rounds", "1", module=module)
                self.assertEqual((code, "::warning::one-minute load" in out), (0, warned), out)

    def test_the_reference_gets_the_floor_and_its_time(self):
        module = load_run_module()
        args = module.parse(["--managed", "bench", "--out", "x", "--floor", "36000"])
        for operation, floor, timeout in (("orm.bykey", "36000", 336), ("orm.coldstart", "0", None)):
            row = {"spec": data_row("sqlite", operation), "inputs": ["c.json"]}
            command = module.side_command(row, "native", {"efcore": "efcore-bench"}, args)
            self.assertEqual(command, ["efcore-bench", operation, "--warmup", "1", "--floor", floor, "--passes", "5",
                                       "--options", "{}", "c.json"])
            self.assertEqual(module.side_command(row, "managed", {}, args),
                             ["bench", "run", f"data.sqlite.{operation}", "--warmup", "1", "--passes", "5", "--options", "{}", "c.json"])
            if timeout is not None:
                with mock.patch.object(module.subprocess, "run", side_effect=OSError("x")) as run:
                    module.run_side(row, "native", {"efcore": "efcore-bench"}, 0, args)
                    module.run_side(row, "managed", {}, 0, args)
                self.assertEqual([call.kwargs["timeout"] for call in run.call_args_list], [timeout, 300])


class ModeTests(unittest.TestCase):
    def test_mode_words(self):
        module = load_run_module()
        base = ["--managed", "m", "--out", "o"]
        self.assertEqual(module.parse([*base, "--mode", ""]).mode, "measure")
        self.assertEqual(module.parse(["--mode", "settle", "--out", "o"]).mode, "settle")
        for extra, message in (
            (["--mode", "nonsense"], "unknown mode nonsense"),
            (["--mode", "compare"], "--mode compare needs --old"),
            (["--mode", "compare", "--old", "x", "--rounds", "7"], "--mode compare takes --rounds 5, 10, 15"),
            (["--max-rounds", "12"], "--max-rounds must be one of 5, 10, 15"),
            (["--floor", "-1"], "--floor and --minutes must be at least 0"),
            (["--minutes", "nan"], "--floor and --minutes must be at least 0"),
        ):
            with self.subTest(extra):
                with self.assertRaisesRegex(module.BadArguments, re.escape(message)):
                    module.parse([*base, *extra])
        for mode, code in (("", 0), ("nonsense", 2)):
            with self.subTest(f"--mode {mode!r}"):
                fixture = Fixture(self)
                proc = fixture.run("--mode", mode, "--rounds", "1")
                self.assertEqual((proc.returncode, os.path.exists(fixture.out)), (code, code == 0), proc.stdout + proc.stderr)

    def test_settling(self):
        module = load_run_module()
        falling = [400.0] * 10 + [100.0] * 90
        cpu = [500.0 * (i + 1) for i in range(100)]
        found = module.settling(falling, cpu, 26_000)
        self.assertEqual((found["settled"], found["firstMs"], found["finalMs"]), (True, 400.0, 100.0))
        # The eighth pass opens the first window of seven that holds four fast ones; the trace, set-up included, took
        # twice as long as its passes.
        self.assertAlmostEqual(found["seconds"], 8 * 0.4 * 2)
        self.assertAlmostEqual(found["cpuSeconds"], 4.0)
        late = module.settling([400.0] * 80 + [100.0] * 20, cpu, 34_000)
        self.assertIs(late["settled"], False)

    def test_settle_traces_an_operation_again_that_settles_late(self):
        fixture = judged_fixture(self, [("sqlite", "orm.coldstart"), ("sqlite", "orm.bykey"), ("sqlite", "orm.list")])
        module = load_run_module()
        floors = []

        def run_side(row, side, natives, cpu, args):
            floors.append((row["id"], side, args.floor, args.passes))
            late = row["id"] == SQLITE_LIST and args.floor == 60_000
            warmup = [400.0] * (80 if late else 10) + [100.0] * (20 if late else 90)
            return {"passesMs": [1.0], "warmupMs": warmup, "warmupCpuMs": [1.0] * 100, "runtime": ".NET", "versions": {}}, [], None

        module.run_side = run_side
        code, out = fixture.run_here("--mode", "settle", module=module)
        self.assertEqual(code, 0, out)
        self.assertEqual(floors, [(SQLITE_BYKEY, "native", 60_000, 1), (SQLITE_LIST, "native", 60_000, 1),
                                  (SQLITE_LIST, "native", 300_000, 1)])
        report = fixture.report()
        self.assertEqual((report["mode"], [row["traceSeconds"] for row in report["rows"]]), ("settle", [60, 300]))
        self.assertEqual(len(report["rows"][0]["warmupMs"]), 100)
        longest = max(row["seconds"] for row in report["rows"])
        self.assertIn(f"The longest is {longest:.1f} s; 1.5 times that is a floor of {1500 * longest:.0f} ms.", out)
        self.assertEqual(LedgerTests.ledger(fixture.out, os.path.join(fixture.dir, "results.jsonl")).returncode, 1)

    def test_settle_advises_no_floor_while_a_row_is_missing(self):
        fixture = judged_fixture(self, [("sqlite", "orm.bykey"), ("sqlite", "orm.list"), ("sqlite", "orm.insert")])
        module = load_run_module()

        def run_side(row, side, natives, cpu, args):
            if row["id"] == "data.sqlite.orm.insert":
                return None, [], "broke"
            slow = 80 if row["id"] == SQLITE_LIST else 10
            return {"passesMs": [1.0], "warmupMs": [400.0] * slow + [100.0] * (100 - slow), "warmupCpuMs": [1.0] * 100}, [], None

        module.run_side = run_side
        code, out = fixture.run_here("--mode", "settle", module=module)
        self.assertEqual(code, 1, out)
        self.assertIn(f"No floor follows from this run: {SQLITE_LIST} did not settle, data.sqlite.orm.insert failed.", out)
        self.assertNotIn("a floor of", out)

    def test_settle_runs_the_reference_alone(self):
        fixture = data_fixture(self, [("sqlite", "orm.bykey")])
        fixture.config["native"] = {"orm.bykey": {"warmupMs": [9.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0]}}
        proc = fixture.run("--mode", "settle", "--seconds", "300", managed=True)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        self.assertEqual([line.split()[:2] for line in fixture.call_lines()], [["native", "seed"], ["native", "orm.bykey"]])
        self.assertIn(f"| {SQLITE_BYKEY} | ", proc.stdout)
        with self.subTest("a tool without warm-up passes fails the row"):
            fixture.config["native"] = {"orm.bykey": {"extra": {"warmupMs": None}}}
            proc = fixture.run("--mode", "settle")
            self.assertEqual(proc.returncode, 1)
            self.assertIn("native reported no warm-up passes", fixture.report()["rows"][0]["error"])
        with self.subTest("no data row"):
            proc = fixture.run("--mode", "settle", "--rows", "png.decode")
            self.assertEqual(proc.returncode, 2, proc.stdout)
            self.assertIn("--mode settle has no data row to run", proc.stderr)

    def compare(self, old, new, *extra):
        fixture = judged_fixture(self, [("sqlite", "orm.bykey")])
        fixture.config["old"] = {SQLITE_BYKEY: old}
        fixture.config["managed"] = {SQLITE_BYKEY: new}
        proc = fixture.run("--mode", "compare", "--old", fixture.stub("old"), *extra)
        return fixture, proc, fixture.report()["rows"][0]

    def test_compare(self):
        noisy = passes(1.0, 1.02)
        for case, old, new, code, result in (
            ("slower", noisy, passes(1.2), 1, "slower"),
            ("faster", noisy, passes(0.8), 0, "faster"),
            ("the same", noisy, passes(1.02, 1.0), 0, "no difference shown"),
        ):
            with self.subTest(case):
                fixture, proc, row = self.compare(old, dict(new, alloc=[80]))
                self.assertEqual((proc.returncode, row["result"]), (code, result), proc.stdout + proc.stderr)
                self.assertEqual(row["allocBytesPerOp"], {"old": 100, "new": 80})
                self.assertIn(f"| 100 | 80 | {result} |", proc.stdout)
                calls = [line.split()[0] for line in fixture.call_lines()]
                self.assertEqual(calls, ["native", "old", "managed", "managed", "old", "old", "managed", "managed", "old", "old", "managed"])

    def test_compare_of_a_jit_build_prints_bytes_alone(self):
        for name in ("old", "new"):
            with self.subTest(name):
                sides = {"old": passes(1.0), "new": passes(5.0)}
                sides[name]["aot"] = False
                _, proc, row = self.compare(sides["old"], sides["new"])
                self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
                self.assertEqual({row[key] for key in ("oldMs", "newMs", "centre", "low", "high")}, {None})
                self.assertIn("| - | - | - | 100 | 100 | bytes only: not two NativeAOT builds |", proc.stdout)

    def test_compare_refuses_different_work(self):
        _, proc, row = self.compare(passes(1.0), dict(passes(1.0), checksum="2222222222222222"))
        self.assertEqual(proc.returncode, 1)
        self.assertEqual(row["error"], "new: checksum 2222222222222222 differs from an earlier process's")


class MetTests(unittest.TestCase):
    ROW = SQLITE_BYKEY
    COLD = "data.sqlite.orm.coldstart"

    @staticmethod
    def table(*ids, bar=1.2):
        return {"rows": [{"id": row_id, "provider": row_id.split(".")[1], "bar": bar} for row_id in ids]}

    @staticmethod
    def kept(row_id, ratios, **extra):
        rounds = [ratios[i % len(ratios)] for i in range(5)]
        return {"id": row_id, "settled": True, "floorMs": load_run_module().FLOOR_MS,
                "roundMedians": {"managed": rounds, "native": [1.0] * 5}, **extra}

    def judge(self, lines, *ids, rulings=None, provider="sqlite", asked=5):
        """lines are (CPU model, commit, its rows), oldest first; the judgement of the first id."""
        module = load_run_module()
        kept = [{"commit": commit, "startedUtc": f"2027-01-{number:02}T00:00:00Z", "cpu": cpu, "protocol": {"rounds": asked},
                 "rows": rows}
                for number, (cpu, commit, rows) in enumerate(lines, 1)]
        judged = module.judge_ledger(kept, self.table(*(ids or (self.ROW,))), rulings or {}, provider)
        return judged if len(ids) > 1 else judged[0][1:]

    def one(self, *runs, **options):
        """The judgement of one row whose runs at one commit are (CPU model, ratios) or (CPU model, ratios, extra)."""
        return self.judge([(cpu, "a", [self.kept(self.ROW, ratios, **(extra[0] if extra else {}))])
                           for cpu, ratios, *extra in runs], **options)

    def test_one_model_is_enough_below_four_fifths_of_the_bar(self):
        self.assertEqual(self.one(("X", [0.9]))[:2], ("a", "met"))

    def test_a_missing_row(self):
        judged = self.judge([("X", "a", [self.kept(SQLITE_LIST, [0.5])])], self.ROW, SQLITE_LIST)
        self.assertEqual([(row_id, status) for row_id, _, status, _ in judged], [(self.ROW, "missing"), (SQLITE_LIST, "met")])
        self.assertEqual(self.judge([])[:2], (None, "missing"))

    def test_a_row_near_its_bar_needs_a_second_model(self):
        self.assertEqual(self.one(("X", [1.0]))[1], "open")
        self.assertEqual(self.one(("X", [1.0]), ("Y", [1.0]))[1], "met")
        with self.subTest("the first counted run says whether it is near"):
            self.assertEqual(self.one(("X", [0.9]), ("X", [1.0]))[1], "met")
        with self.subTest("four dispatches that met one model are enough"):
            self.assertEqual(self.one(*[("X", [1.0])] * 3)[1], "open")
            _, status, why = self.one(*[("X", [1.0])] * 4)
            self.assertEqual(status, "met")
            self.assertIn("the only CPU model in 4 dispatches", why)
        with self.subTest("a second model that decided nothing is no second model, but it was met"):
            self.assertEqual(self.one(("X", [1.0]), ("Y", [1.0, 1.4]), ("X", [1.0]), ("X", [1.0]))[1], "missed")

    def test_over_on_any_model_is_a_miss(self):
        self.assertEqual(self.one(("X", [0.9]), ("Y", [1.3]))[1], "missed")
        with self.subTest("the first run that decides counts for its model"):
            self.assertEqual(self.one(("X", [0.9]), ("X", [1.3]))[1], "met")
            self.assertEqual(self.one(("X", [1.3]), ("X", [0.9]))[1], "missed")
            self.assertEqual(self.one(("X", [1.0, 1.4]), ("X", [1.3]), ("X", [0.9]))[1], "missed")

    def test_undecided_says_nothing(self):
        self.assertEqual(self.one(("X", [1.0, 1.4]))[1], "open")
        self.assertEqual(self.one(*[("X", [1.0, 1.4])] * 4)[1], "missed")

    def test_unsettled_and_a_low_floor_only_use_up_a_dispatch(self):
        floor = load_run_module().FLOOR_MS
        for case, extra in (("unsettled", {"settled": False}), ("no floor", {"floorMs": None}), ("a low floor", {"floorMs": floor - 1}),
                            ("a line older than the rounds", {"roundMedians": None}),
                            ("no verdict", {"roundMedians": {"managed": [0.9], "native": [1.0]}})):
            with self.subTest(case):
                self.assertEqual(self.one(("X", [1.3], extra))[1], "open")
                self.assertEqual(self.one(("X", [1.3], extra), ("X", [0.9]))[1], "met")
                self.assertEqual(self.one(*[("X", [0.9], extra)] * 4)[1], "missed")
        self.assertEqual(self.one(("X", [0.9], {"floorMs": floor}))[1], "met")

    def test_another_number_of_rounds_has_no_verdict(self):
        ten = {"roundMedians": {"managed": [0.9] * 10, "native": [1.0] * 10}}
        self.assertEqual(self.one(("X", [0.9], ten))[1], "met")
        self.assertEqual(self.one(("X", [0.9], ten), asked=10)[1:],
                         ("open", "no run counts: unsettled, failed, no verdict, or a floor too low, 1 of 4 dispatches"))

    def test_a_cold_start_has_no_floor(self):
        kept = self.kept(self.COLD, [0.06], settled=None, floorMs=None)
        self.assertEqual(self.judge([("X", "a", [kept])], self.COLD)[1], "met")

    def test_a_ruled_row_needs_one_model(self):
        self.assertEqual(self.one(("X", [1.4]))[1], "missed")
        self.assertEqual(self.one(("X", [1.4]), rulings={self.ROW: 1.5})[1], "met")
        self.assertEqual(self.one(("X", [1.4]), ("Y", [1.6]), rulings={self.ROW: 1.5})[1], "missed")

    def test_only_the_newest_commit_counts(self):
        older = ("X", "a", [self.kept(self.ROW, [1.3])])
        newer = ("X", "b", [self.kept(self.ROW, [0.9])])
        self.assertEqual(self.judge([older, newer])[:2], ("b", "met"))
        self.assertEqual(self.judge([newer, older])[:2], ("a", "missed"))

    def test_each_provider_has_its_own_newest_commit(self):
        mysql = "data.mysql.orm.bykey"
        judged = self.judge([("X", "a", [self.kept(mysql, [0.9])]), ("X", "b", [self.kept(self.ROW, [0.9])])], mysql, self.ROW,
                            provider=None)
        self.assertEqual([entry[:3] for entry in judged], [(mysql, "a", "met"), (self.ROW, "b", "met")])

    def test_command(self):
        fixture = judged_fixture(self, [("sqlite", "orm.bykey"), ("postgres", "orm.bykey")])
        fixture.write_json(fixture.table_path, fixture.table)
        results = os.path.join(fixture.dir, "results.jsonl")
        # Written newest first: the file's order is not the order of the runs.
        lines = [{"commit": commit * 40, "startedUtc": f"2027-01-0{day}T00:00:00Z", "cpu": "X", "protocol": {"rounds": 5},
                  "rows": [self.kept(self.ROW, [ratio])]}
                 for commit, day, ratio in (("b", 2, 0.9), ("a", 1, 1.3))]
        with open(results, "w") as f:
            f.write("\n".join(json.dumps(line) for line in lines) + "\n")

        def met(*extra):
            return subprocess.run([sys.executable, RUN, "met", results, "--table", fixture.table_path, *extra], capture_output=True,
                                  text=True, timeout=120)

        proc = met("--provider", "sqlite")
        self.assertEqual((proc.returncode, proc.stdout), (0, f"met: {self.ROW} at bbbbbbbbb: within on X, 0.90 (0.90 to 0.90)\n"),
                         proc.stderr)
        proc = met()
        self.assertEqual(proc.returncode, 1, proc.stderr)
        self.assertIn("missing: data.postgres.orm.bykey at no commit: no kept line", proc.stdout)
        zero = json.dumps(dict(lines[0], rows=[self.kept(self.ROW, [0.9], roundMedians={"managed": [1.0] * 5, "native": [0] * 5})]))
        for case, text in (("not JSON", "{"), ("a median of zero", zero)):
            with self.subTest(case):
                with open(results, "w") as f:
                    f.write(text + "\n")
                proc = met()
                self.assertEqual(proc.returncode, 2, proc.stderr)
                self.assertNotIn("Traceback", proc.stderr)


if __name__ == "__main__":
    unittest.main()
