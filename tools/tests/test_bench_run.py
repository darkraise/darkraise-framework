import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import textwrap
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
REAL_TABLE = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")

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


if __name__ == "__main__":
    unittest.main()
