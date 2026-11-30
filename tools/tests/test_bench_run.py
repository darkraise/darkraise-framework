import contextlib
import importlib.util
import io
import json
import os
import re
import shutil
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
    "driver.bykey": {"lookups": 1000},
    "driver.list": {"rows": 1000, "queries": 20},
    "driver.insert": {"batch": 100, "batches": 10},
}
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
STUB = textwrap.dedent(
    '''\
    #!/usr/bin/env python3
    import json, os, sys, time
    SIDE = "%s"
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
    if SIDE == "managed":
        row, rest = args[1], args[2:]
    else:
        row, rest = args[0], args[1:]
    options = dict(zip(rest[0:6:2], rest[1:6:2]))
    files = rest[6:]
    passes = int(options["--passes"])
    log = os.path.join(stub, "calls.log")
    previous = []
    if os.path.exists(log):
        with open(log) as f:
            previous = [line.split()[:2] for line in f]
    call = previous.count([SIDE, row])
    with open(log, "a") as f:
        cpus = ",".join(str(c) for c in sorted(os.sched_getaffinity(0)))
        names = ",".join(os.path.basename(p) for p in files)
        f.write(f"{SIDE} {row} cpus={cpus} passes={passes} files={names}\\n")
    behaviour = dict(config.get(SIDE, {}).get("default", {}))
    behaviour.update(config.get(SIDE, {}).get(row, {}))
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
    result = {
        "row": row if SIDE == "managed" else "png." + row,
        "side": SIDE,
        "passesMs": pick(behaviour.get("passesMs", [1.0] * passes)),
        "checksum": pick(behaviour.get("checksum", "1111111111111111")),
        "bytesOut": behaviour.get("bytesOut", [10] * len(files) if encode else None),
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
    if "alloc" in behaviour:
        result["allocBytesPerOp"] = behaviour["alloc"][call %% len(behaviour["alloc"])]
    if behaviour.get("noAlloc"):
        del result["allocBytesPerOp"]
    result.update(behaviour.get("extra", {}))
    print(json.dumps(result))
    '''
)


def environment(stub):
    env = {k: v for k, v in os.environ.items() if k not in ("GITHUB_RUN_ID", "GITHUB_SHA")}
    env["BENCH_STUB"] = stub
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

    def pin(self, files=None):
        files = files if files is not None else [{"name": n, "size": len(d)} for n, d in sorted(self.files.items())]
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

    def run(self, *extra, managed=True, table=True, raw_table=None, timeout=120):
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
        return subprocess.run(args, capture_output=True, text=True, timeout=timeout, env=environment(self.dir))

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
        data = table["rows"][2:]
        self.assertEqual([row["id"] for row in data], [f"data.{p}.{op}" for p in DATA_PROVIDERS for op in DATA_OPTIONS])
        for row in data:
            provider, operation = row["id"].split(".", 2)[1:]
            self.assertEqual(row, {"id": row["id"], "corpus": None, "native": "efcore", "operation": operation,
                                   "compare": "exact", "options": DATA_OPTIONS[operation],
                                   "bar": 0.5 if operation == "orm.coldstart" else 1.2, "gated": False,
                                   "provider": provider,
                                   **({} if row["id"] in ("data.postgres.driver.bykey", "data.postgres.driver.list",
                                                    "data.postgres.driver.insert")
                                      else {"managed": "pending"})})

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
        self.assertEqual(len(module.select_rows(ids, "png.decode,data.sqlite.orm.*")), 8)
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
            (0, "corpora: benchmark.png\nservices: mysql-8.4 postgres-18 sqlserver-2022\n"),
            proc.stderr,
        )

    def test_tools_line(self):
        proc = subprocess.run([sys.executable, RUN, "--tools"], capture_output=True, text=True, timeout=120)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual(
            proc.stdout.strip(),
            "cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev clang pkg:zlib=zlib1g-dev python3 git-lfs taskset=util-linux",
        )
        fixture = Fixture(self)
        fixture.table["natives"]["other"] = {"source": "x.c", "build": "true", "tools": ["cc=gcc", "make"]}
        proc = fixture.run("--tools", managed=False)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual(proc.stdout.split().count("cc=gcc"), 1, proc.stdout)
        self.assertIn("make", proc.stdout.split())


class PreflightTests(unittest.TestCase):
    def test_table_row_not_listed(self):
        self.run_with_a_row_not_listed()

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
                pins = [{"name": n, "size": len(d)} for n, d in sorted(fixture.files.items())]
                if case == "missing":
                    pins.append({"name": "c.png", "size": 3})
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
        self.assertEqual(row["error"], "checksum differs: managed 1111111111111111, native 2222222222222222")
        self.assertIsNone(row["ratio"])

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
        self.assertEqual(row["error"], "managed checksums differ between rounds: 1111111111111111, 2222222222222222")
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
            {"schemaVersion", "commit", "runId", "startedUtc", "host", "toolchain", "protocol", "errors", "rows"},
        )
        self.assertEqual(
            set(report["host"]),
            {"hostname", "cpu", "logicalCpus", "memTotalKb", "kernel", "os", "virtualization", "pinnedCpu",
             "loadavgBefore", "loadavgAfter"},
        )
        self.assertEqual(set(report["toolchain"]), {"cc", "runtime", "aot", "simd", "natives"})
        self.assertEqual(set(report["toolchain"]["natives"]), {"png"})
        self.assertEqual(set(report["toolchain"]["natives"]["png"]), {"library", "zlib"})
        self.assertEqual(report["protocol"], {"rounds": 5, "passes": 5, "warmup": 1})
        self.assertIs(report["toolchain"]["aot"], True)
        self.assertRegex(report["host"]["loadavgBefore"], r"^\d+\.\d+ \d+\.\d+ \d+\.\d+$")
        row_keys = {"id", "compare", "managedMs", "nativeMs", "ratio", "spread", "bar", "gated", "overBar", "sizeRatio",
                    "nativeSettings", "bytesOut", "checksum", "passesMs", "error"}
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
            {"hostname", "cpu", "logicalCpus", "memTotalKb", "kernel", "os", "virtualization", "pinnedCpu",
             "loadavgBefore", "loadavgAfter"},
        )
        self.assertEqual(report["toolchain"]["natives"], {"png": {"library": "libpng 1.6.0", "zlib": "1.0"}})
        for row in report["rows"]:
            self.assertEqual(set(row), {"id", "compare", "managedMs", "nativeMs", "ratio", "spread", "bar", "gated",
                                        "overBar", "sizeRatio", "nativeSettings", "bytesOut", "checksum", "passesMs",
                                        "error"})
        text = read_lines(summary)
        self.assertEqual(text[:2], SummaryTests.HEADER)
        self.assertFalse([line for line in text if "pending" in line])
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
                            ("nan", {"extra": {"allocBytesPerOp": float("nan")}})):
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
        f.write(" ".join(args[:5]) + "\\n")
    with open(os.path.join(stub, "pgid"), "w") as f:
        f.write(str(os.getpgid(0)))
    print(f"{mode} stderr", file=sys.stderr, flush=True)
    if mode == "hang":
        time.sleep(30)
    time.sleep(0.05)
    result = {"row": args[0], "side": "native", "passesMs": [], "checksum": "1111111111111111", "bytesOut": None,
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
        self.assertEqual(fixture.call_lines(), ["orm.coldstart --warmup 0 --passes 1"] * 4)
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
            decode.startswith("| png.decode | error: checksum differs: managed 1111111111111111, native 2222222222222222 |"),
            decode,
        )


LEDGER_KEYS = ["commit", "runId", "startedUtc", "hostname", "cpu", "pinnedCpu", "virtualization", "natives", "runtime", "simd",
               "protocol", "rows"]
LEDGER_ROW_KEYS = ["id", "managedMs", "nativeMs", "ratio", "spread", "sizeRatio", "nativeSettings"]


class LedgerTests(unittest.TestCase):
    def clean_report(self):
        fixture = Fixture(self)
        proc = fixture.run()
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        return fixture

    @staticmethod
    def ledger(report_path, ledger_path):
        return subprocess.run([sys.executable, RUN, "ledger", report_path, ledger_path], capture_output=True, text=True,
                              timeout=120)

    def test_appends_one_line(self):
        fixture = self.clean_report()
        ledger = os.path.join(fixture.dir, "results.jsonl")
        proc = self.ledger(fixture.out, ledger)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        with open(ledger, encoding="utf-8") as f:
            lines = f.read().splitlines()
        self.assertEqual(len(lines), 1)
        line = json.loads(lines[0])
        self.assertEqual(list(line), LEDGER_KEYS)
        report = fixture.report()
        self.assertEqual(line["runId"], report["runId"])
        self.assertEqual(line["pinnedCpu"], report["host"]["pinnedCpu"])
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
        with_errors = fixture.report()
        with_errors["errors"] = ["x"]
        with_row_error = fixture.report()
        fixture.row(with_row_error, "png.decode")["error"] = "boom"
        cases = [
            ("duplicate run", None, "ledger refused: run local is already in the ledger"),
            ("report errors", with_errors, "ledger refused: the report has errors"),
            ("row error", with_row_error, "ledger refused: row png.decode has an error"),
        ]
        for case, report, message in cases:
            with self.subTest(case):
                path = fixture.out
                if report is not None:
                    path = os.path.join(fixture.dir, "changed.json")
                    fixture.write_json(path, report)
                with open(ledger, "rb") as f:
                    before = f.read()
                proc = self.ledger(path, ledger)
                self.assertEqual(proc.returncode, 1, proc.stderr)
                self.assertIn(message, proc.stderr)
                with open(ledger, "rb") as f:
                    self.assertEqual(f.read(), before)


    def test_ledger_null_checks(self):
        fixture = pending_fixture(self)
        proc = fixture.run("--rounds", "2", "--passes", "2")
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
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


V3_FLAGS = ("avx2", "bmi1", "bmi2", "fma", "abm", "movbe")


def load_run_module():
    spec = importlib.util.spec_from_file_location("bench_run_under_test", RUN)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class InstructionSetTests(unittest.TestCase):
    def run_in_process(self, machine, cpuinfo_text):
        fixture = Fixture(self)
        fixture.write_json(fixture.table_path, fixture.table)
        module = load_run_module()
        cpuinfo = os.path.join(fixture.dir, "cpuinfo")
        with open(cpuinfo, "w") as f:
            f.write(cpuinfo_text)
        started = []
        real_run = subprocess.run

        def fake_run(command, *args, **kwargs):
            if list(command) == [fixture.managed, "list"]:
                started.append(command)
                return subprocess.CompletedProcess(command, 1, "", "")
            return real_run(command, *args, **kwargs)

        args = module.parse(["--managed", fixture.managed, "--out", fixture.out, "--assets-root", fixture.assets,
                             "--table", fixture.table_path])
        with mock.patch.object(module.platform, "machine", return_value=machine), \
                mock.patch.object(module, "CPUINFO", cpuinfo, create=True), \
                mock.patch.object(module.subprocess, "run", side_effect=fake_run):
            module.run(args)
        return fixture.report(), started

    def test_v3_preflight_names_each_missing_flag(self):
        flags = "fpu sse2 ssse3 sse4_1 sse4_2 popcnt avx avx2 bmi1 fma abm f16c xsave"
        report, started = self.run_in_process("x86_64", f"processor\t: 0\nflags\t\t: {flags}\n\nprocessor\t: 1\nflags\t\t: {flags} bmi2 movbe\n")
        self.assertEqual(started, [])
        self.assertEqual(len(report["errors"]), 1, report["errors"])
        error = report["errors"][0]
        self.assertIn("bmi2", error)
        self.assertIn("movbe", error)
        for name in ("avx2", "bmi1", "fma", "abm"):
            self.assertNotIn(name, error)

    def test_v3_preflight_refuses_x86_64_flags_it_cannot_read(self):
        report, started = self.run_in_process("x86_64", "processor\t: 0\nmodel name\t: unknown\n")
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
        report, started = self.run_in_process("aarch64", "processor\t: 0\nFeatures\t: fp asimd evtstrm aes crc32\n")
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


if __name__ == "__main__":
    unittest.main()
