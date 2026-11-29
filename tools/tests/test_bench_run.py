import hashlib
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import textwrap
import unittest
import xml.etree.ElementTree as ET
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
REAL_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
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
        f.write(f"{SIDE} {row} cpus={cpus} passes={passes}\\n")
    behaviour = dict(config.get(SIDE, {}).get("default", {}))
    behaviour.update(config.get(SIDE, {}).get(row, {}))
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
    print(json.dumps(result))
    '''
)


def environment(stub, overrides=None):
    # CI sets GITHUB_RUN_ATTEMPT in every job; a test that needs it passes it as an override.
    env = {k: v for k, v in os.environ.items() if k not in ("GITHUB_RUN_ID", "GITHUB_SHA", "GITHUB_RUN_ATTEMPT")}
    env["BENCH_STUB"] = stub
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
    def test_real_table_holds_the_two_png_rows(self):
        with open(REAL_TABLE, encoding="utf-8") as f:
            self.assertEqual(json.load(f), SPEC_TABLE)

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
            ("no hash", [{"name": n, "size": len(d)} for n, d in sorted({"a.png": b"aaaa-png", "b.png": b"bbbbbb-png"}.items())],
             "input not pinned by hash: a.png"),
        ]
        for case, pins, message in cases:
            with self.subTest(case):
                fixture = Fixture(self)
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
            {"schemaVersion", "commit", "runId", "runAttempt", "startedUtc", "host", "toolchain", "protocol", "errors", "rows"},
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
        for case, text in (("not JSON", '{"runId": "1"}\n{\n'), ("not an object", '[1]\n')):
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
