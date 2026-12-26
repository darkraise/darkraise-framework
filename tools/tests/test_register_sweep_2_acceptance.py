"""Acceptance tests for the register sweep 2 spec (A3-A5, A8-A12, A15-A21, A25-A29), written from its statements.

The C# statements (A1, A2, A6, A7, A12 managed half, A13, A14) are in
tests/Darkraise.Acceptance.Tests/register-sweep-2.acceptance.cs.
"""
import contextlib
import hashlib
import importlib.util
import io
import json
import os
import platform
import re
import shlex
import shutil
import socket
import stat
import struct
import subprocess
import sys
import tarfile
import tempfile
import textwrap
import unittest
import xml.etree.ElementTree as ET
import zlib
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
BENCH_RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
FUZZ_RUN = os.path.join(ROOT, "tools", "fuzz", "run.py")
PNG_BENCH = os.path.join(ROOT, "tools", "benchmarks", "png_bench.c")
ROWS_JSON = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
TOOL_CHECK = os.path.join(ROOT, "tools", "ci-tool-check.sh")
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
V3_FLAGS = "avx2 bmi1 bmi2 fma abm movbe"
SHA = "0123456789abcdef0123456789abcdef01234567"
IS_X86 = platform.machine() in ("x86_64", "AMD64")


def load_module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def executable(path, text):
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)
    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)


def write_json(path, value):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(value, f)


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


# ---------------------------------------------------------------------------------------------------------------------
# tools/fuzz/run.py: A3, A4, A5
# ---------------------------------------------------------------------------------------------------------------------

FUZZ_LOG = """INFO: Seed: 1
#2\tINITED cov: 10 ft: 40 corp: 3/1Kb exec/s: 0 rss: 30Mb
#100\tNEW    cov: 12 ft: 70 corp: 4/2Kb lim: 4 exec/s: 0 rss: 31Mb
#500\tDONE   cov: 14 ft: 95 corp: 6/3Kb lim: 4 exec/s: 4 rss: 40Mb
Done 500 runs in 120 second(s)
stat::number_of_executed_units: 500
"""
FUZZ_FLAT_LOG = FUZZ_LOG.replace("ft: 70", "ft: 40").replace("ft: 95", "ft: 40")
FUZZ_NO_FIGURES_LOG = "INFO: Seed: 1\n==1== ERROR: libFuzzer: deadly signal\n"

FUZZ_PUBLISHED_TOOL = """#!{py}
import json, os, sys
fake = os.environ["FAKE_DIR"]
if sys.argv[1:] == ["list"]:
    sys.stdout.write(open(os.path.join(fake, "list.json"), encoding="utf-8").read())
    sys.exit(0)
if sys.argv[1] == "replay":
    print(json.dumps({{"file": sys.argv[3], "kind": "crash", "message": "boom", "exceptionType": "T", "stackTrace": "s"}}))
    sys.exit(1)
sys.exit(2)
"""
FUZZ_DRIVER = """#!{py}
import os, sys
fake = os.environ["FAKE_DIR"]
argv = sys.argv[1:]
if "-merge=1" in argv:
    corpus = argv[argv.index("-merge=1") + 1]
    with open(os.path.join(corpus, "merged0"), "wb") as handle:
        handle.write(b"\\x00")
    sys.exit(0)
prefix = next(a for a in argv if a.startswith("-artifact_prefix="))[len("-artifact_prefix="):]
for name in filter(None, os.environ.get("FAKE_FINDINGS", "").split(",")):
    with open(prefix + name, "wb") as handle:
        handle.write(name.encode())
sys.stderr.write(open(os.path.join(fake, "canned.txt"), encoding="utf-8").read())
sys.exit(0)
"""
FUZZ_CLANG = """#!{py}
import os, shutil, sys
if "--version" in sys.argv:
    print("clang version 99.0.0")
    sys.exit(0)
out = sys.argv[sys.argv.index("-o") + 1]
shutil.copy(os.path.join(os.environ["FAKE_DIR"], "driver"), out)
os.chmod(out, 0o755)
"""
FUZZ_SHARPFUZZ = """#!{py}
import sys
with open(sys.argv[1], "ab") as dll:
    dll.write(b" instrumented")
"""


def git(repo, *args):
    subprocess.run(
        ["git", "-C", repo, "-c", "user.email=qa@example.invalid", "-c", "user.name=qa", *args],
        check=True,
        capture_output=True,
        timeout=60,
    )


class FuzzCampaign:
    """A published dir, fake clang, driver and sharpfuzz, and a one-commit repository, driven through run.py's CLI."""

    def __init__(self, test, log):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep2-fuzz-"))
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.bin = os.path.join(self.dir, "bin")
        self.published = os.path.join(self.dir, "published")
        self.repo = os.path.join(self.dir, "repo")
        self.out = os.path.join(self.dir, "out")
        self.summary = os.path.join(self.dir, "summary.md")
        for path in (self.bin, self.published, self.repo):
            os.makedirs(path)
        prefixes = ["Darkraise.Imaging.Codecs"]
        budgets = {"maxRequest": 1, "identifyBudget": 1, "bufferBudget": 1, "heapCeiling": 1}
        write_json(
            os.path.join(self.dir, "list.json"),
            [
                {"id": "png-decode", "instrumentPrefixes": prefixes, "sourcePaths": ["src/a.cs"], "budgets": budgets,
                 "dictionary": None, "selfTest": False},
                {"id": "self-test-crash", "instrumentPrefixes": prefixes, "sourcePaths": ["src/a.cs"], "budgets": budgets,
                 "dictionary": None, "selfTest": True},
            ],
        )
        with open(os.path.join(self.dir, "canned.txt"), "w", encoding="utf-8") as f:
            f.write(log)
        with open(os.path.join(self.published, "Darkraise.dll"), "wb") as f:
            f.write(b"MZ original")
        py = sys.executable
        executable(os.path.join(self.published, "darkraise-fuzz"), FUZZ_PUBLISHED_TOOL.format(py=py))
        executable(os.path.join(self.dir, "driver"), FUZZ_DRIVER.format(py=py))
        executable(os.path.join(self.bin, "clang"), FUZZ_CLANG.format(py=py))
        self.sharpfuzz = os.path.join(self.bin, "sharpfuzz")
        executable(self.sharpfuzz, FUZZ_SHARPFUZZ.format(py=py))
        os.makedirs(os.path.join(self.repo, "src"))
        with open(os.path.join(self.repo, "src", "a.cs"), "w", encoding="utf-8") as f:
            f.write("// a\n")
        git(self.repo, "init", "-q")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-q", "-m", "fixture")
        os.makedirs(os.path.join(self.repo, "tests", "assets", "verification", "fuzz", "png-decode", "corpus"))

    def run(self, target="png-decode", findings=""):
        env = dict(os.environ, FAKE_DIR=self.dir, FAKE_FINDINGS=findings, PATH=self.bin + os.pathsep + os.environ["PATH"])
        for name in ("GITHUB_RUN_ID", "FUZZ_RESOURCE_DIR"):
            env.pop(name, None)
        argv = [sys.executable, FUZZ_RUN, "--target", target, "--minutes", "2", "--published", self.published,
                "--sharpfuzz", self.sharpfuzz, "--out", self.out, "--repo", self.repo, "--summary", self.summary]
        return subprocess.run(argv, capture_output=True, text=True, timeout=300, env=env)

    def report(self):
        return read_json(os.path.join(self.out, "fuzz-report.json"))

    def take(self):
        store = os.path.join(self.dir, "store")
        os.makedirs(os.path.join(store, "png-decode", "corpus"), exist_ok=True)
        campaigns = os.path.join(store, "png-decode", "campaigns.jsonl")
        open(campaigns, "w").close()
        proc = subprocess.run([sys.executable, FUZZ_RUN, "take", self.out, "--store", store], capture_output=True,
                              text=True, timeout=120)
        with open(campaigns, encoding="utf-8") as f:
            return proc, [json.loads(line) for line in f if line.strip()]


class FuzzLedgerTests(unittest.TestCase):
    def test_A3_flat_features_still_get_a_ledger_line_and_the_no_new_coverage_warning(self):
        campaign = FuzzCampaign(self, FUZZ_FLAT_LOG)
        proc = campaign.run()
        self.assertEqual(0, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertEqual(500, report["execs"])
        self.assertEqual(40, report["featuresInit"])
        self.assertEqual(40, report["featuresFinal"])
        self.assertEqual([], report["findings"])
        ledger = report["ledger"]
        self.assertIsNotNone(ledger)
        self.assertEqual(report["runId"], ledger["runId"])
        self.assertEqual(500, ledger["execs"])
        self.assertEqual(40, ledger["featuresFinal"])
        self.assertEqual(0, ledger["findings"])
        self.assertIn("no new coverage", proc.stderr)

    def test_A3_a_campaign_that_grew_has_a_line_and_no_warning(self):
        campaign = FuzzCampaign(self, FUZZ_LOG)
        proc = campaign.run()
        self.assertEqual(0, proc.returncode, proc.stderr)
        self.assertIsNotNone(campaign.report()["ledger"])
        self.assertNotIn("no new coverage", proc.stderr)

    def test_A4_a_finding_with_flat_features_gets_a_line_and_take_accepts_it(self):
        campaign = FuzzCampaign(self, FUZZ_FLAT_LOG)
        proc = campaign.run(findings="crash-a")
        self.assertEqual(1, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertEqual(1, len(report["findings"]))
        ledger = report["ledger"]
        self.assertIsNotNone(ledger)
        self.assertEqual(1, ledger["findings"])
        taken, lines = campaign.take()
        self.assertEqual(0, taken.returncode, taken.stderr)
        self.assertEqual([ledger], lines)

    def test_A4_a_finding_with_no_inited_or_ft_line_gets_a_line_and_take_accepts_it(self):
        campaign = FuzzCampaign(self, FUZZ_NO_FIGURES_LOG)
        proc = campaign.run(findings="crash-a")
        self.assertEqual(1, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertIsNone(report["featuresInit"])
        self.assertIsNone(report["featuresFinal"])
        ledger = report["ledger"]
        self.assertIsNotNone(ledger)
        self.assertEqual(1, ledger["findings"])
        taken, lines = campaign.take()
        self.assertEqual(0, taken.returncode, taken.stderr)
        self.assertEqual([ledger], lines)

    def test_A5_a_finding_free_campaign_without_executions_or_features_gets_no_line(self):
        cases = {
            "zero executions": FUZZ_LOG.replace("Done 500 runs", "Done 0 runs").replace("number_of_executed_units: 500",
                                                                                     "number_of_executed_units: 0"),
            "null featuresFinal": "".join(line for line in FUZZ_LOG.splitlines(True) if "ft: " not in line),
            "zero featuresFinal": re.sub(r"ft: \d+", "ft: 0", FUZZ_LOG),
        }
        for name, log in cases.items():
            with self.subTest(name):
                campaign = FuzzCampaign(self, log)
                proc = campaign.run()
                self.assertEqual(0, proc.returncode, proc.stderr)
                report = campaign.report()
                self.assertEqual([], report["findings"])
                self.assertIsNone(report["ledger"])


# ---------------------------------------------------------------------------------------------------------------------
# A26 and the tool tests that guard it
# ---------------------------------------------------------------------------------------------------------------------


class FuzzingProjectGuardTests(unittest.TestCase):
    CSPROJ = "tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj"

    def project(self):
        return ET.parse(os.path.join(ROOT, self.CSPROJ)).getroot()

    def test_A26_the_project_pins_both_properties_to_false(self):
        for name in ("PublishTrimmed", "PublishReadyToRun"):
            values = [e.text for e in self.project().iter() if e.tag.endswith(name)]
            self.assertEqual(["false"], values, name)

    def run_guard(self, mutate):
        import test_fuzz_harness_acceptance as guard

        root = self.project()
        mutate(root)
        guard_test = guard.DependencyAcceptance("test_fuzzing_project_pins_no_trim_and_no_ready_to_run")
        result = unittest.TestResult()
        with mock.patch.object(guard, "projects", return_value={self.CSPROJ: root}):
            guard_test.run(result)
        return result

    def test_A26_the_tool_test_passes_on_the_real_project_and_fails_when_a_pin_goes(self):
        def element(root, name):
            return next(e for e in root.iter() if e.tag.endswith(name))

        def remove(name):
            def mutate(root):
                target = element(root, name)
                next(p for p in root.iter() if target in list(p)).remove(target)

            return mutate

        def flip(name):
            def mutate(root):
                element(root, name).text = "true"

            return mutate

        unchanged = self.run_guard(lambda root: None)
        self.assertTrue(unchanged.wasSuccessful(), unchanged.failures + unchanged.errors)
        for label, mutate in (
            ("PublishTrimmed removed", remove("PublishTrimmed")),
            ("PublishReadyToRun removed", remove("PublishReadyToRun")),
            ("PublishTrimmed true", flip("PublishTrimmed")),
            ("PublishReadyToRun true", flip("PublishReadyToRun")),
        ):
            with self.subTest(label):
                result = self.run_guard(mutate)
                self.assertFalse(result.wasSuccessful(), label)


# ---------------------------------------------------------------------------------------------------------------------
# A8: conformance generate
# ---------------------------------------------------------------------------------------------------------------------

CONFORMANCE_STUB = """#!{py}
import os, sys
if sys.argv[1:] == ["--version"]:
    print("9.9.9")
    sys.exit(0)
src, out = sys.argv[1], sys.argv[2]
case = os.path.splitext(os.path.basename(src))[0]
if case == os.environ.get("STUB_CRASH"):
    sys.stderr.write("stub says: kaboom\\n")
    sys.exit(139)
with open(src, "rb") as f:
    value = f.read()[0]
with open(out, "wb") as f:
    f.write(b"P7\\nWIDTH 1\\nHEIGHT 1\\nDEPTH 4\\nMAXVAL 65535\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n" + bytes([0, value] * 4))
"""


class ConformanceGenerateTests(unittest.TestCase):
    CASES = {"a.png": b"A-bytes", "b.png": b"B-bytes", "c.png": b"C-bytes"}

    def setUp(self):
        sys.path.insert(0, os.path.join(ROOT, "tools", "conformance"))
        self.addCleanup(sys.path.remove, os.path.join(ROOT, "tools", "conformance"))
        import generate

        self.generate = generate
        generate.FORMATS["qa"] = {"source": "unused.c", "pkg_config": "none", "apt": "none"}
        self.addCleanup(generate.FORMATS.pop, "qa")
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep2-conformance-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")})
        patcher.start()
        self.addCleanup(patcher.stop)
        os.environ.pop("STUB_CRASH", None)
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "qa"))
        archive = os.path.join(self.dir, "qa.tgz")
        with tarfile.open(archive, "w:gz") as tar:
            for name, data in self.CASES.items():
                info = tarfile.TarInfo(name)
                info.size = len(data)
                tar.addfile(info, io.BytesIO(data))
        with open(archive, "rb") as f:
            data = f.read()
        write_json(
            os.path.join(self.root, "qa", "source.json"),
            {"url": "file://" + archive, "sha256": hashlib.sha256(data).hexdigest(), "size": len(data), "version": "1",
             "origin": "test", "licence": "test", "member": "*.png"},
        )
        self.tool = os.path.join(self.dir, "stub-reference")
        executable(self.tool, CONFORMANCE_STUB.format(py=sys.executable))

    def main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = self.generate.main(list(argv))
        return code, out.getvalue() + err.getvalue()

    def make(self, name):
        directory = os.path.join(self.dir, name)
        code, output = self.main("qa", directory, "--root", self.root, "--reference-tool", self.tool)
        self.assertEqual(0, code, output)
        return directory

    def test_A8_the_manifest_reference_block_holds_exactly_the_five_keys_and_library_none(self):
        manifest = read_json(os.path.join(self.make("out"), "manifest.json"))
        self.assertEqual(["canonical", "compiler", "library", "os", "version"], sorted(manifest["reference"]))
        self.assertEqual("none", manifest["reference"]["library"])
        self.assertEqual("9.9.9", manifest["reference"]["version"])

    def test_A8_an_abort_carries_the_stubs_stderr(self):
        with mock.patch.dict(os.environ, {"STUB_CRASH": "b"}):
            directory = os.path.join(self.dir, "aborted")
            code, output = self.main("qa", directory, "--root", self.root, "--reference-tool", self.tool)
        self.assertEqual(1, code, output)
        self.assertIn("stub says: kaboom", output)
        self.assertIn("139", output)
        self.assertFalse(os.path.exists(directory))

    def test_A8_verify_lists_both_of_two_strict_differences(self):
        first = self.make("first")
        second = os.path.join(self.dir, "second")
        shutil.copytree(first, second)
        for name in ("a.pam", "b.pam"):
            path = os.path.join(second, "references", name)
            with open(path, "rb") as f:
                data = bytearray(f.read())
            data[-1] ^= 0xFF
            with open(path, "wb") as f:
                f.write(data)
        code, output = self.main("qa", "--verify", first, second)
        self.assertEqual(1, code, output)
        self.assertIn("references/a.pam", output)
        self.assertIn("references/b.pam", output)
        self.assertNotIn("references/c.pam", output)

    def test_A8_verify_of_identical_corpora_passes(self):
        first = self.make("first")
        second = os.path.join(self.dir, "second")
        shutil.copytree(first, second)
        code, output = self.main("qa", "--verify", first, second)
        self.assertEqual(0, code, output)


# ---------------------------------------------------------------------------------------------------------------------
# A9: ci.yml's references validation step
# ---------------------------------------------------------------------------------------------------------------------


def step_script(workflow, name):
    lines = workflow.splitlines()
    start = next(i for i, line in enumerate(lines) if re.match(rf"\s*- name: {re.escape(name)}\s*$", line))
    run = next(i for i in range(start + 1, len(lines)) if re.match(r"\s*run: \|\s*$", lines[i]))
    indent = len(lines[run + 1]) - len(lines[run + 1].lstrip())
    body = []
    for line in lines[run + 1:]:
        if line.strip() and len(line) - len(line.lstrip()) < indent:
            break
        body.append(line[indent:] if line.strip() else "")
    return "\n".join(body) + "\n"


class ReferencesStepTests(unittest.TestCase):
    def setUp(self):
        with open(os.path.join(WORKFLOWS, "ci.yml"), encoding="utf-8") as f:
            self.script = step_script(f.read(), "Validate the references value")
        self.work = os.path.realpath(tempfile.mkdtemp(prefix="sweep2-references-"))
        self.addCleanup(shutil.rmtree, self.work, True)
        os.makedirs(os.path.join(self.work, "tests", "assets", "verification", "conformance", "png"))
        with open(os.path.join(self.work, "tests", "assets", "verification", "conformance", "png", "source.json"), "w") as f:
            f.write("{}")

    def run_step(self, references):
        output = os.path.join(self.work, "github-output")
        open(output, "w").close()
        env = dict(os.environ, REFERENCES=references, GITHUB_OUTPUT=output)
        proc = subprocess.run(["bash", "-e", "-c", self.script], cwd=self.work, env=env, capture_output=True, text=True,
                              timeout=60)
        with open(output, encoding="utf-8") as f:
            return proc, f.read()

    def test_A9_accepted_values(self):
        for value in ("png", "png:verify"):
            with self.subTest(value):
                proc, written = self.run_step(value)
                self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
                self.assertEqual("format=png\n", written)

    def test_A9_refused_values(self):
        for value in ("PNG", "png;x", "png:verify:verify", "../png"):
            with self.subTest(value):
                proc, written = self.run_step(value)
                self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
                self.assertIn("bad references value", proc.stdout + proc.stderr)
                self.assertEqual("", written)

    def test_A9_a_format_without_a_source_json_is_refused_naming_the_file(self):
        proc, written = self.run_step("jpeg")
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        self.assertIn("source.json", proc.stdout + proc.stderr)
        self.assertIn("jpeg", proc.stdout + proc.stderr)
        self.assertEqual("", written)


# ---------------------------------------------------------------------------------------------------------------------
# A10: the native-reference scan
# ---------------------------------------------------------------------------------------------------------------------


class NativeReferenceScanTests(unittest.TestCase):
    def setUp(self):
        self.scan = load_module("sweep2_native_references", os.path.join(HERE, "test_native_references.py"))

    def test_A10_an_import_whose_png_argument_is_on_the_next_line_is_flagged(self):
        for attribute in ("DllImport", "LibraryImport"):
            with self.subTest(attribute):
                text = f'using System;\n\n[{attribute}(\n    "libpng16",\n    EntryPoint = "x")]\nstatic extern void F();\n'
                self.assertEqual(["src/A.cs:3"], self.scan.offenders("src/A.cs", text))
        text = '[DllImport(\n    "user32")]\nstatic extern void F();\n'
        self.assertEqual([], self.scan.offenders("src/B.cs", text))

    def test_A10_a_libpng_literal_is_flagged_outside_tests_or_in_a_file_holding_an_import(self):
        literal = 'class C {\n    var n = "libpng";\n}\n'
        self.assertEqual(["src/C.cs:2"], self.scan.offenders("src/C.cs", literal))
        self.assertEqual([], self.scan.offenders("tests/C.cs", literal))
        with_import = '[DllImport("kernel32")]\nstatic extern void G();\nclass D {\n    var n = "libpng";\n}\n'
        self.assertEqual(["tests/D.cs:4"], self.scan.offenders("tests/D.cs", with_import))

    def test_A10_the_current_tree_is_clean(self):
        listing = subprocess.run(["git", "ls-files", "-z", "--", "*.cs", "*.csproj", "*.props", "*.targets"], cwd=ROOT,
                                 capture_output=True, timeout=60, check=True).stdout.decode("utf-8")
        paths = [p for p in listing.split("\0") if p]
        found = []
        for path in paths:
            with open(os.path.join(ROOT, path), encoding="utf-8", errors="replace") as f:
                text = f.read()
            if path.endswith(".cs"):
                found += self.scan.offenders(path, text)
            elif "libpng" in text.lower():
                found.append(path)
        self.assertGreater(len(paths), 100)
        self.assertEqual([], found)


# ---------------------------------------------------------------------------------------------------------------------
# png_bench: A11, A12 (native half)
# ---------------------------------------------------------------------------------------------------------------------


def chunk(kind, data, crc=None):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) if crc is None else crc)


def png(width, height, depth, colour, rows, extra=()):
    header = struct.pack(">IIBBBBB", width, height, depth, colour, 0, 0, 0)
    raw = b"".join(b"\x00" + row for row in rows)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + b"".join(extra) + chunk(b"IDAT", zlib.compress(raw))
            + chunk(b"IEND", b""))


def have_c_toolchain():
    if not (shutil.which("cc") and shutil.which("pkg-config")):
        return False
    return subprocess.run(["pkg-config", "--exists", "libpng", "zlib"], timeout=60).returncode == 0


class PngBenchSourceTests(unittest.TestCase):
    def test_A12_the_corrupt_define_occurs_in_no_row_table_runner_or_workflow(self):
        paths = [ROWS_JSON, BENCH_RUN] + [os.path.join(WORKFLOWS, n) for n in sorted(os.listdir(WORKFLOWS))]
        self.assertGreater(len(paths), 3)
        for path in paths:
            with self.subTest(os.path.relpath(path, ROOT)):
                with open(path, encoding="utf-8") as f:
                    self.assertNotIn("PNG_BENCH_CORRUPT_ENCODE", f.read())
        with open(PNG_BENCH, encoding="utf-8") as f:
            self.assertIn("PNG_BENCH_CORRUPT_ENCODE", f.read())


@unittest.skipUnless(have_c_toolchain(), "needs cc, pkg-config and the libpng and zlib development files")
class PngBenchBinaryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.dir = tempfile.mkdtemp(prefix="sweep2-pngbench-")
        build = read_json(ROWS_JSON)["natives"]["png"]["build"]
        cls.normal = cls.build(build, "png_bench")
        cls.corrupt = cls.build(build + " -DPNG_BENCH_CORRUPT_ENCODE", "png_bench_corrupt")
        pairs = [bytes(range(8)), bytes(range(8, 16))]
        files = {
            "palette": png(2, 2, 8, 3, [b"\x00\x01", b"\x01\x00"], [chunk(b"PLTE", b"\xff\x00\x00\x00\x00\xff")]),
            "grey1": png(8, 2, 1, 0, [b"\xa5", b"\x5a"]),
            "grey2": png(4, 2, 2, 0, [b"\x1b", b"\xe4"]),
            "grey4": png(2, 2, 4, 0, [b"\x12", b"\x34"]),
            "rgb-trns": png(2, 2, 8, 2, [bytes(range(6)), bytes(range(6, 12))], [chunk(b"tRNS", b"\x00\x00\x00\x01\x00\x02")]),
            "grey": png(2, 2, 8, 0, [b"\x10\x20", b"\x30\x40"]),
            "rgb": png(2, 2, 8, 2, [bytes(range(6)), bytes(range(6, 12))]),
            "rgba": png(2, 2, 8, 6, pairs),
            "bad-crc": png(2, 2, 8, 6, pairs, [chunk(b"tEXt", b"Comment\x00hi", crc=0)]),
        }
        cls.inputs = {}
        for name, data in files.items():
            cls.inputs[name] = os.path.join(cls.dir, name + ".png")
            with open(cls.inputs[name], "wb") as f:
                f.write(data)

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.dir, ignore_errors=True)

    @classmethod
    def build(cls, template, name):
        out = os.path.join(cls.dir, name)
        command = template.replace("{out}", shlex.quote(out)).replace("{source}", shlex.quote(PNG_BENCH))
        proc = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True, timeout=300)
        if proc.returncode != 0:
            raise AssertionError(f"{command} exited {proc.returncode}: {proc.stderr}")
        return out

    def run_bench(self, binary, operation, *tail, passes="1"):
        argv = [binary, operation, "--warmup", "0", "--passes", passes, "--options", "{}", *tail]
        return subprocess.run(argv, capture_output=True, text=True, timeout=120)

    def result(self, binary, operation, name):
        proc = self.run_bench(binary, operation, self.inputs[name])
        self.assertEqual(0, proc.returncode, proc.stderr)
        return json.loads(proc.stdout)

    def test_A11_decode_refuses_a_palette_a_sub_8_bit_and_an_8_bit_rgb_trns_input(self):
        for name in ("palette", "grey1", "grey2", "grey4", "rgb-trns"):
            with self.subTest(name):
                proc = self.run_bench(self.normal, "decode", self.inputs[name])
                self.assertNotEqual(0, proc.returncode, proc.stdout)
                self.assertNotEqual("", proc.stderr.strip())

    def test_A11_decode_accepts_8_bit_grey_rgb_and_rgba(self):
        for name in ("grey", "rgb", "rgba"):
            with self.subTest(name):
                result = self.result(self.normal, "decode", name)
                self.assertRegex(result["checksum"], "^[0-9a-f]{16}$")

    def test_A11_a_huge_passes_count_and_a_repeated_option_are_refused_with_a_message(self):
        proc = self.run_bench(self.normal, "decode", self.inputs["rgba"], passes=str(2**62))
        self.assertNotEqual(0, proc.returncode)
        self.assertNotEqual("", proc.stderr.strip())
        argv = [self.normal, "decode", "--warmup", "0", "--passes", "1", "--passes", "2", "--options", "{}",
                self.inputs["rgba"]]
        proc = subprocess.run(argv, capture_output=True, text=True, timeout=120)
        self.assertNotEqual(0, proc.returncode)
        self.assertNotEqual("", proc.stderr.strip())

    def test_A11_a_bad_crc_ancillary_chunk_puts_a_libpng_warning_on_stderr(self):
        proc = self.run_bench(self.normal, "decode", self.inputs["bad-crc"])
        self.assertEqual(0, proc.returncode, proc.stderr)
        self.assertIn("warning", proc.stderr.lower())

    def test_A11_the_encode_result_reports_the_pinned_deflate_settings(self):
        deflate = self.result(self.normal, "encode", "rgba")["settings"]["deflate"]
        self.assertEqual({-1, 0, 15, 8, 1048576}, set(deflate.values()))
        self.assertEqual(5, len(deflate))

    def test_A12_the_corrupted_build_changes_the_encode_checksum_only(self):
        decoded = self.result(self.normal, "decode", "rgba")["checksum"]
        encoded = self.result(self.normal, "encode", "rgba")["checksum"]
        self.assertEqual(decoded, encoded)
        self.assertNotEqual(encoded, self.result(self.corrupt, "encode", "rgba")["checksum"])
        self.assertEqual(decoded, self.result(self.corrupt, "decode", "rgba")["checksum"])


# ---------------------------------------------------------------------------------------------------------------------
# tools/benchmarks/run.py: A15-A21, A25, A27-A29
# ---------------------------------------------------------------------------------------------------------------------

BENCH_STUB = textwrap.dedent(
    '''\
    #!{py}
    import json, os, sys, time
    SIDE = "{side}"
    stub = os.environ["BENCH_STUB"]
    config = json.load(open(os.path.join(stub, "config.json")))
    args = sys.argv[1:]
    if SIDE == "managed" and args == ["list"]:
        print("\\n".join(config["list"]))
        sys.exit(0)
    if SIDE == "managed":
        row, rest = args[1], args[2:]
    else:
        row, rest = args[0], args[1:]
    operation = row.split(".")[-1]
    options = dict(zip(rest[0:6:2], rest[1:6:2]))
    files = rest[6:]
    passes = int(options["--passes"])
    counter = os.path.join(stub, "count-" + SIDE + "-" + operation)
    call = int(open(counter).read()) if os.path.exists(counter) else 0
    open(counter, "w").write(str(call + 1))
    behaviour = {{}}
    for key in ("all", SIDE, SIDE + "/" + operation):
        behaviour.update(config.get(key, {{}}))
    for line in behaviour.get("stderr", []):
        print(line, file=sys.stderr)
    sys.stderr.flush()
    time.sleep(behaviour.get("sleep", 0))
    if behaviour.get("exit"):
        sys.exit(behaviour["exit"])
    encode = operation == "encode"
    sizes = behaviour.get("bytesOut")
    if sizes is None:
        sizes = [10] * len(files) if encode else None
    else:
        sizes = sizes[call % len(sizes)]
    result = {{
        "row": behaviour.get("row", row if SIDE == "managed" else "png." + operation),
        "side": behaviour.get("side", SIDE),
        "passesMs": [1.0] * passes,
        "checksum": "1111111111111111",
        "bytesOut": sizes,
    }}
    if SIDE == "managed":
        result.update(runtime=".NET 10.0.0", aot=True, simd={{"vector128": True, "vector256": False}})
    else:
        result.update(library="libpng 1.6.0", zlib="1.0")
    print(json.dumps(result))
    '''
)


def cpuinfo_text(flags=V3_FLAGS):
    return f"processor\t: 0\nmodel name\t: Fixture CPU\nflags\t\t: fpu sse2 {flags}\n"


def spec_table(native_source):
    row = {"corpus": "benchmark.png", "native": "png", "compare": "exact", "options": {}, "bar": 2.0, "gated": False}
    return {
        "schemaVersion": 1,
        "natives": {"png": {"source": native_source, "build": "cp {source} {out}", "tools": ["cc=gcc"]}},
        "rows": [dict(row, id="png.decode", operation="decode"), dict(row, id="png.encode", operation="encode")],
    }


class Bench:
    """Assets root, stubs, row table and CPU file in a temporary directory; run.py is always driven as a subprocess."""

    def __init__(self, test):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep2-bench-"))
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.assets = os.path.join(self.dir, "assets")
        images = os.path.join(self.assets, "benchmark", "png", "images")
        os.makedirs(images)
        write_json(
            os.path.join(self.assets, "register.json"),
            {"schemaVersion": 1, "assets": [{"id": "benchmark.png", "kind": "corpus", "pathGlob": "benchmark/png/**",
                                             "storage": "lfs", "gate": "milestone"}]},
        )
        self.files = {"a.png": b"aaaa-png", "b.png": b"bbbbbb-png"}
        for name, data in self.files.items():
            with open(os.path.join(images, name), "wb") as f:
                f.write(data)
        self.pin()
        self.managed = self.stub("managed")
        self.native = self.stub("native")
        self.table = spec_table(self.native)
        self.table_path = os.path.join(self.dir, "rows.json")
        self.out = os.path.join(self.dir, "report.json")
        self.cpuinfo = os.path.join(self.dir, "cpuinfo")
        with open(self.cpuinfo, "w", encoding="utf-8") as f:
            f.write(cpuinfo_text())
        self.config = {"list": ["png.decode", "png.encode"]}
        self.images = images

    def pin(self, entries=None):
        if entries is None:
            entries = [{"name": n, "size": len(d), "sha256": hashlib.sha256(d).hexdigest()}
                       for n, d in sorted(self.files.items())]
        write_json(os.path.join(self.assets, "benchmark", "png", "source.json"), {"schemaVersion": 1, "files": entries})

    def stub(self, side, directory=None):
        directory = directory or self.dir
        os.makedirs(directory, exist_ok=True)
        path = os.path.join(directory, f"{side}_stub.py")
        executable(path, BENCH_STUB.format(py=sys.executable, side=side))
        return path

    def environment(self, overrides=None, drop=()):
        env = {k: v for k, v in os.environ.items()
               if k not in ("GITHUB_RUN_ID", "GITHUB_SHA", "GITHUB_RUN_ATTEMPT", "BENCH_CPUINFO") and k not in drop}
        env.update(BENCH_STUB=self.dir, BENCH_CPUINFO=self.cpuinfo, GITHUB_SHA=SHA)
        env.update(overrides or {})
        return {k: v for k, v in env.items() if v is not None}

    def run(self, *extra, env=None, raw_table=None, timeout=240, rounds=("--rounds", "2", "--passes", "2", "--warmup", "0")):
        if raw_table is None:
            write_json(self.table_path, self.table)
        else:
            with open(self.table_path, "w", encoding="utf-8") as f:
                f.write(raw_table)
        write_json(os.path.join(self.dir, "config.json"), self.config)
        argv = [sys.executable, BENCH_RUN, "--managed", self.managed, "--out", self.out, "--assets-root", self.assets,
                "--table", self.table_path, *rounds, *extra]
        return subprocess.run(argv, capture_output=True, text=True, timeout=timeout, env=self.environment(env))

    def report(self):
        return read_json(self.out)

    def row(self, report, row_id):
        return next(row for row in report["rows"] if row["id"] == row_id)


def bench_module():
    return load_module("sweep2_bench_run", BENCH_RUN)


class ShellSafetyTests(unittest.TestCase):
    def assertHarnessError(self, proc, bench):
        self.assertNotIn("Traceback", proc.stdout + proc.stderr)
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertTrue(report["errors"], report)
        self.assertEqual([], report["rows"])

    def mutated(self, mutate):
        bench = Bench(self)
        mutate(bench.table)
        return bench

    def test_A15_a_wrong_value_type_for_any_key_is_a_harness_error_not_a_traceback(self):
        wrong = {
            "id": [5, None, ["x"]],
            "corpus": [5, None],
            "native": [5, None],
            "operation": [5, None],
            "compare": [5, None],
            "bar": ["2", True, 0, -1, None],
            "gated": ["no", 1, None],
            "options": [[], "x", None],
        }
        for key, values in wrong.items():
            for value in values:
                with self.subTest(key=key, value=value):
                    bench = self.mutated(lambda table: table["rows"][0].__setitem__(key, value))
                    self.assertHarnessError(bench.run(), bench)

    def test_A15_a_wrong_natives_value_type_is_a_harness_error(self):
        cases = {
            "source": [5, None, ["x"]],
            "build": [5, None, ["x"]],
            "tools": ["cc", 5, {"a": 1}, [5], [None]],
        }
        for key, values in cases.items():
            for value in values:
                with self.subTest(key=key, value=value):
                    bench = self.mutated(lambda table: table["natives"]["png"].__setitem__(key, value))
                    self.assertHarnessError(bench.run(), bench)

    def test_A15_a_table_of_the_wrong_shape_is_a_harness_error(self):
        for name, raw in (("list", "[]"), ("rows not a list", '{"rows": 5, "natives": {}}'),
                          ("natives not an object", '{"rows": [], "natives": []}'), ("row not an object", '{"rows": [5], "natives": {}}'),
                          ("not json", "{")):
            with self.subTest(name):
                bench = Bench(self)
                self.assertHarnessError(bench.run(raw_table=raw), bench)

    def test_A15_a_natives_key_outside_its_pattern_is_a_harness_error(self):
        for key in ("-bad", "a b", "a/b", "$x", "", ".dot", "a;b", "a$(b)"):
            with self.subTest(key=key):
                def mutate(table, key=key):
                    table["natives"] = {key: table["natives"]["png"]}
                    for row in table["rows"]:
                        row["native"] = key

                bench = self.mutated(mutate)
                self.assertHarnessError(bench.run(), bench)

    def test_A15_a_tool_spec_outside_the_pattern_is_a_harness_error(self):
        for spec in ("-x", "a=-x", "pkg:-x=y", "pkg:x=-y", "pkg:x*=y", "a b", "a;b", "$(id)", "x*", "=x", ""):
            with self.subTest(spec=spec):
                bench = self.mutated(lambda table, spec=spec: table["natives"]["png"].__setitem__("tools", [spec]))
                self.assertHarnessError(bench.run(), bench)

    def test_A15_a_valid_tool_spec_still_passes(self):
        bench = Bench(self)
        bench.table["natives"]["png"]["tools"] = ["cc=gcc", "pkg-config=pkg-config", "pkg:libpng=libpng-dev", "g++", "a.b+c_d-e"]
        proc = bench.run()
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        self.assertEqual([], bench.report()["errors"])

    def test_A15_a_source_or_out_path_with_spaces_dollars_and_command_substitution_builds_with_the_quoted_path(self):
        bench = Bench(self)
        marker = os.path.join(bench.dir, "PWNED")
        directory = os.path.join(bench.dir, f"native dir $HOME $(touch {marker}) `touch {marker}` x")
        bench.native = bench.stub("native", directory)
        bench.table["natives"]["png"]["source"] = bench.native
        tmp = os.path.join(bench.dir, f"tmp dir $HOME $(touch {marker}) y")
        os.makedirs(tmp)
        proc = bench.run(env={"TMPDIR": tmp})
        self.assertFalse(os.path.exists(marker), "a path was expanded by the shell")
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertEqual([], report["errors"])
        self.assertTrue(all(row["error"] is None for row in report["rows"]), report["rows"])


class CorpusPinTests(unittest.TestCase):
    def test_A16_read_corpus_refuses_a_same_size_file_whose_sha256_differs(self):
        bench = Bench(self)
        module = bench_module()
        paths, message = module.read_corpus(bench.assets, "benchmark.png")
        self.assertIsNone(message)
        self.assertEqual(["a.png", "b.png"], [os.path.basename(p) for p in paths])
        with open(os.path.join(bench.images, "a.png"), "wb") as f:
            f.write(b"zzzz-png")
        self.assertEqual(len(b"aaaa-png"), os.path.getsize(os.path.join(bench.images, "a.png")))
        paths, message = module.read_corpus(bench.assets, "benchmark.png")
        self.assertIsNone(paths)
        self.assertIn("a.png", message)
        self.assertIn("sha256", message)

    def test_A16_read_corpus_refuses_a_pin_without_sha256(self):
        bench = Bench(self)
        bench.pin([{"name": n, "size": len(d)} for n, d in sorted(bench.files.items())])
        paths, message = bench_module().read_corpus(bench.assets, "benchmark.png")
        self.assertIsNone(paths)
        self.assertEqual("input not pinned by hash: a.png", message)

    def test_A16_a_run_with_a_changed_corpus_file_fails_the_rows_without_running_a_side(self):
        bench = Bench(self)
        with open(os.path.join(bench.images, "b.png"), "wb") as f:
            f.write(b"xxxxxx-png")
        proc = bench.run()
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        for row_id in ("png.decode", "png.encode"):
            self.assertIn("b.png", bench.row(bench.report(), row_id)["error"])
        self.assertFalse(any(name.startswith("count-") for name in os.listdir(bench.dir)))


def good_report(**overrides):
    report = {
        "schemaVersion": 1,
        "build": "v3",
        "commit": SHA,
        "runId": "9001",
        "runAttempt": 1,
        "startedUtc": "2026-11-29T12:00:00Z",
        "host": {"hostname": "host-1", "system": "Linux", "cpu": "Some CPU", "cpuinfoPath": "/proc/cpuinfo",
                 "logicalCpus": 8, "memTotalKb": 1000, "kernel": "6.1", "os": "Debian", "virtualization": "kvm",
                 "pinnedCpu": 3, "loadavgBefore": "0.10 0.10 0.10", "loadavgAfter": "0.20 0.10 0.10"},
        "toolchain": {"cc": "gcc", "runtime": ".NET 10", "aot": True, "simd": {"vector128": True, "vector256": True},
                      "natives": {"png": {"library": "libpng 1.6", "zlib": "1.3"}}},
        "protocol": {"rounds": 5, "passes": 5, "warmup": 1},
        "errors": [],
        "rows": [{"id": "png.decode", "compare": "exact", "managedMs": 2.0, "nativeMs": 1.0, "ratio": 2.0,
                  "spread": [1.9, 2.1], "bar": 2.0, "gated": False, "overBar": False, "sizeRatio": None,
                  "nativeSettings": None, "bytesOut": None, "checksum": "1" * 16, "passesMs": {}, "stderr": {},
                  "error": None}],
    }
    for key, value in overrides.items():
        target = report
        *path, last = key.split(".")
        for part in path:
            target = target[part]
        if value is DELETE:
            del target[last]
        else:
            target[last] = value
    return report


DELETE = object()


class LedgerTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep2-ledger-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.results = os.path.join(self.dir, "results.jsonl")

    def ledger(self, report=None, raw=None, report_path=None):
        path = report_path or os.path.join(self.dir, "report.json")
        if report_path is None:
            if raw is not None:
                with open(path, "w", encoding="utf-8") as f:
                    f.write(raw)
            else:
                write_json(path, report)
        return subprocess.run([sys.executable, BENCH_RUN, "ledger", path, self.results], capture_output=True, text=True,
                              timeout=60)

    def lines(self):
        if not os.path.exists(self.results):
            return []
        with open(self.results, encoding="utf-8") as f:
            return [json.loads(line) for line in f if line.strip()]

    def assertRefused(self, proc, before=None):
        self.assertNotIn("Traceback", proc.stdout + proc.stderr)
        self.assertNotEqual(0, proc.returncode, proc.stdout)
        self.assertNotEqual("", proc.stderr.strip())
        self.assertEqual(before if before is not None else [], self.lines())

    def test_A17_a_good_report_appends_one_line(self):
        proc = self.ledger(good_report())
        self.assertEqual(0, proc.returncode, proc.stderr)
        [line] = self.lines()
        self.assertEqual(SHA, line["commit"])
        self.assertEqual("9001", line["runId"])
        self.assertEqual("host-1", line["hostname"])
        self.assertEqual("kvm", line["virtualization"])

    def test_A17_a_missing_non_json_or_incomplete_report_is_refused(self):
        self.assertRefused(self.ledger(report_path=os.path.join(self.dir, "absent.json")))
        self.assertRefused(self.ledger(raw="{ not json"))
        self.assertRefused(self.ledger(raw=""))
        self.assertRefused(self.ledger(raw="[]"))
        for key in ("host", "toolchain", "rows", "errors", "commit", "runId", "startedUtc", "protocol", "host.hostname",
                    "host.cpu", "toolchain.natives"):
            with self.subTest(missing=key):
                self.assertRefused(self.ledger(good_report(**{key: DELETE})))

    def test_A17_a_commit_that_is_not_40_hex_digits_is_refused(self):
        for commit in (None, "", "abc", SHA[:39], SHA + "0", "g" * 40, 5, ["x"]):
            with self.subTest(commit=commit):
                self.assertRefused(self.ledger(good_report(commit=commit)))

    def test_A17_a_run_id_that_is_local_or_empty_is_refused(self):
        for run_id in ("local", "", None):
            with self.subTest(run_id=run_id):
                self.assertRefused(self.ledger(good_report(runId=run_id)))

    def test_A17_a_null_host_fact_is_refused(self):
        for key in ("hostname", "cpu", "pinnedCpu", "virtualization"):
            with self.subTest(key=key):
                self.assertRefused(self.ledger(good_report(**{f"host.{key}": None})))

    def test_A17_a_report_with_errors_or_a_row_error_is_refused(self):
        self.assertRefused(self.ledger(good_report(errors=["boom"])))
        report = good_report()
        report["rows"][0]["error"] = "bad"
        self.assertRefused(self.ledger(report))

    def test_A17_a_corrupt_results_line_is_refused_and_leaves_the_file_unchanged(self):
        for corrupt in ("{ not json\n", "[1, 2]\n", "42\n", "nonsense\n"):
            with self.subTest(corrupt=corrupt):
                with open(self.results, "w", encoding="utf-8") as f:
                    f.write(json.dumps({"runId": "1", "commit": SHA}) + "\n" + corrupt)
                with open(self.results, encoding="utf-8") as f:
                    before = f.read()
                proc = self.ledger(good_report())
                self.assertNotIn("Traceback", proc.stdout + proc.stderr)
                self.assertNotEqual(0, proc.returncode)
                with open(self.results, encoding="utf-8") as f:
                    self.assertEqual(before, f.read())

    def test_A17_commit_returns_none_when_git_fails_times_out_or_is_missing(self):
        module = bench_module()
        failures = [
            subprocess.CompletedProcess(["git"], 128, stdout="", stderr="fatal"),
            subprocess.TimeoutExpired(["git"], 60),
            FileNotFoundError("git"),
            subprocess.CompletedProcess(["git"], 0, stdout="\n", stderr=""),
        ]
        for outcome in failures:
            with self.subTest(outcome=type(outcome).__name__):
                with mock.patch.dict(os.environ, {}, clear=False):
                    os.environ.pop("GITHUB_SHA", None)
                    effect = outcome if isinstance(outcome, BaseException) else None
                    with mock.patch.object(module.subprocess, "run", side_effect=effect,
                                           return_value=None if effect else outcome):
                        self.assertIsNone(module.commit())
        with mock.patch.dict(os.environ, {"GITHUB_SHA": SHA}):
            self.assertEqual(SHA, module.commit())

    def test_A17_a_report_whose_commit_is_none_is_refused_by_ledger(self):
        report = good_report(commit=None)
        self.assertRefused(self.ledger(report))

    def test_A17_virtualization_is_none_when_systemd_detect_virt_is_missing_and_the_ledger_refuses_that_report(self):
        module = bench_module()
        for outcome in (FileNotFoundError("systemd-detect-virt"), subprocess.TimeoutExpired(["x"], 30)):
            with self.subTest(type(outcome).__name__):
                with mock.patch.object(module.subprocess, "run", side_effect=outcome):
                    self.assertIsNone(module.virtualization())
        with mock.patch.object(module.subprocess, "run",
                               return_value=subprocess.CompletedProcess(["x"], 0, stdout="", stderr="")):
            self.assertIsNone(module.virtualization())

        bench = Bench(self)
        tools = os.path.join(bench.dir, "tools-bin")
        os.makedirs(tools)
        for name in ("taskset", "cp", "bash", "cc", "env"):
            found = shutil.which(name)
            if found:
                os.symlink(found, os.path.join(tools, name))
        self.assertIsNone(shutil.which("systemd-detect-virt", path=tools))
        proc = bench.run(env={"PATH": tools, "GITHUB_RUN_ID": "777"})
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertIsNone(report["host"]["virtualization"])
        refused = subprocess.run([sys.executable, BENCH_RUN, "ledger", bench.out, self.results], capture_output=True,
                                 text=True, timeout=60)
        self.assertRefused(refused)
        self.assertIn("virtualization", refused.stderr)

    def test_A25_a_second_attempt_of_a_run_is_accepted_and_the_same_attempt_twice_is_refused(self):
        self.assertEqual(0, self.ledger(good_report(runAttempt=1)).returncode)
        self.assertEqual(0, self.ledger(good_report(runAttempt=2)).returncode)
        again = self.ledger(good_report(runAttempt=2))
        self.assertNotEqual(0, again.returncode)
        self.assertNotIn("Traceback", again.stderr)
        self.assertEqual([1, 2], [line["runAttempt"] for line in self.lines()])
        self.assertEqual(0, self.ledger(good_report(runAttempt=3, runId="9002")).returncode)

    def test_A25_a_missing_or_null_attempt_counts_as_attempt_1(self):
        self.assertEqual(0, self.ledger(good_report(runAttempt=DELETE)).returncode)
        self.assertNotEqual(0, self.ledger(good_report(runAttempt=1)).returncode)
        self.assertNotEqual(0, self.ledger(good_report(runAttempt=None)).returncode)
        self.assertNotEqual(0, self.ledger(good_report(runAttempt=DELETE)).returncode)
        self.assertEqual(0, self.ledger(good_report(runAttempt=2)).returncode)
        self.assertEqual(2, len(self.lines()))

    def test_A25_a_kept_line_without_the_field_counts_as_attempt_1(self):
        with open(self.results, "w", encoding="utf-8") as f:
            f.write(json.dumps({"runId": "9001", "commit": SHA}) + "\n")
        self.assertNotEqual(0, self.ledger(good_report(runAttempt=1)).returncode)
        self.assertNotEqual(0, self.ledger(good_report(runAttempt=None)).returncode)
        self.assertEqual(0, self.ledger(good_report(runAttempt=2)).returncode)

    def test_A25_the_line_carries_run_attempt_and_a_run_records_it_from_the_environment(self):
        self.assertEqual(0, self.ledger(good_report(runAttempt=4)).returncode)
        self.assertEqual(4, self.lines()[0]["runAttempt"])
        for value, expected in (("3", 3), ("1", 1), ("0", None), ("abc", None), ("", None), ("-2", None), ("2.5", None)):
            with self.subTest(value=value):
                bench = Bench(self)
                proc = bench.run(env={"GITHUB_RUN_ATTEMPT": value})
                self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
                self.assertEqual(expected, bench.report()["runAttempt"])
        bench = Bench(self)
        self.assertEqual(0, bench.run().returncode)
        self.assertIsNone(bench.report()["runAttempt"])


class HostBlockTests(unittest.TestCase):
    def test_A18_a_report_stopped_by_the_x86_64_v3_refusal_names_its_host_and_cc(self):
        if not IS_X86:
            self.skipTest("the x86-64-v3 refusal applies on x86-64 hosts only")
        bench = Bench(self)
        with open(bench.cpuinfo, "w", encoding="utf-8") as f:
            f.write(cpuinfo_text("sse2"))
        summary = os.path.join(bench.dir, "summary.md")
        proc = bench.run("--summary", summary)
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertTrue(any("x86-64-v3" in e for e in report["errors"]), report["errors"])
        self.assertEqual([], report["rows"])
        self.assertEqual(socket.gethostname(), report["host"]["hostname"])
        self.assertEqual("Fixture CPU", report["host"]["cpu"])
        self.assertEqual("Linux", report["host"]["system"])
        self.assertIsNotNone(report["host"]["pinnedCpu"])
        self.assertIsNotNone(report["toolchain"]["cc"])
        self.assertIsNone(report["toolchain"]["runtime"])
        self.assertIsNone(report["toolchain"]["simd"])
        self.assertFalse(report["toolchain"]["natives"])
        with open(summary, encoding="utf-8") as f:
            text = f.read()
        lines = text.splitlines()
        self.assertTrue(lines[0].startswith("Harness errors:"), lines)
        host = [line for line in lines if line.startswith("Host ")]
        self.assertEqual(1, len(host), lines)
        self.assertIn(socket.gethostname(), host[0])
        self.assertIn("Fixture CPU", host[0])

    def test_A18_a_report_stopped_by_a_failed_list_or_unreadable_table_still_names_its_host(self):
        bench = Bench(self)
        bench.config["listExit"] = 3
        bench.config["list"] = []
        proc = bench.run(raw_table="{")
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertEqual(socket.gethostname(), report["host"]["hostname"])
        self.assertIsNotNone(report["toolchain"]["cc"])

    def test_A18_a_non_linux_host_has_the_same_host_keys_with_the_linux_only_ones_null(self):
        module = bench_module()
        bench = Bench(self)
        write_json(bench.table_path, bench.table)
        out = os.path.join(bench.dir, "report-linux.json")
        args = module.parse(["--managed", bench.managed, "--out", out, "--assets-root", bench.assets, "--table", bench.table_path,
                             "--rounds", "1", "--passes", "1", "--warmup", "0"])
        write_json(os.path.join(bench.dir, "config.json"), bench.config)
        with mock.patch.dict(os.environ, bench.environment(), clear=True), contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(0, module.run(args))
        linux = read_json(out)

        darwin_out = os.path.join(bench.dir, "report-darwin.json")
        args = module.parse(["--managed", bench.managed, "--out", darwin_out, "--assets-root", bench.assets,
                             "--table", bench.table_path])
        real_run = subprocess.run
        called = []

        def spy(command, *a, **k):
            called.append(command[0] if isinstance(command, list) else command)
            return real_run(command, *a, **k)

        stdout = io.StringIO()
        with mock.patch.dict(os.environ, bench.environment(), clear=True), mock.patch.object(
            module.platform, "system", return_value="Darwin"
        ), mock.patch.object(module.subprocess, "run", side_effect=spy), contextlib.redirect_stdout(stdout):
            code = module.run(args)
        self.assertEqual(1, code)
        report = read_json(darwin_out)
        self.assertTrue(report["errors"])
        self.assertEqual([], report["rows"])
        self.assertEqual(set(linux["host"]), set(report["host"]))
        host = report["host"]
        self.assertEqual(socket.gethostname(), host["hostname"])
        self.assertEqual("Darwin", host["system"])
        for key in ("cpu", "pinnedCpu", "loadavgBefore", "memTotalKb", "virtualization"):
            self.assertIsNone(host[key], key)
        self.assertNotIn("systemd-detect-virt", called)
        self.assertNotIn("taskset", called)
        self.assertEqual("Linux", linux["host"]["system"])

    def test_A18_summary_lines_print_null_host_facts_without_failing(self):
        module = bench_module()
        report = good_report(errors=["boom"])
        for key in ("hostname", "cpu", "pinnedCpu", "virtualization"):
            report["host"][key] = None
        lines = module.summary_lines(report)
        self.assertTrue(lines[0].startswith("Harness errors: boom"))
        self.assertTrue(any(line.startswith("Host ") for line in lines))


class CpuinfoTests(unittest.TestCase):
    def test_A21_every_subprocess_the_sweeps_fixture_starts_has_bench_cpuinfo_set(self):
        import test_bench_run as sweep_tests

        seen = []

        def capture(argv, *args, **kwargs):
            seen.append(kwargs.get("env"))
            return subprocess.CompletedProcess(argv, 0, stdout="", stderr="")

        fixture = sweep_tests.Fixture(self)
        with mock.patch.object(sweep_tests.subprocess, "run", side_effect=capture):
            fixture.run()
            fixture.run("--tools", managed=False)
            fixture.run(env={"UNRELATED": "1"})
        self.assertEqual(3, len(seen))
        for env in seen:
            self.assertIsNotNone(env)
            self.assertTrue(env.get("BENCH_CPUINFO"))
            self.assertTrue(os.path.isfile(env["BENCH_CPUINFO"]))
            self.assertNotEqual("/proc/cpuinfo", env["BENCH_CPUINFO"])
            with open(env["BENCH_CPUINFO"], encoding="utf-8") as f:
                words = f.read().split()
            for flag in V3_FLAGS.split():
                self.assertIn(flag, words)

    def test_A21_a_cpuinfo_file_without_the_v3_flags_ends_with_the_v3_harness_error(self):
        if not IS_X86:
            self.skipTest("the x86-64-v3 refusal applies on x86-64 hosts only")
        bench = Bench(self)
        with open(bench.cpuinfo, "w", encoding="utf-8") as f:
            f.write(cpuinfo_text("sse2 avx"))
        proc = bench.run()
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertEqual(1, len(report["errors"]), report["errors"])
        self.assertIn("x86-64-v3", report["errors"][0])
        for flag in ("avx2", "bmi1", "bmi2", "fma", "abm", "movbe"):
            self.assertIn(flag, report["errors"][0])
        self.assertEqual([], report["rows"])
        self.assertFalse(any(name.startswith("count-") for name in os.listdir(bench.dir)))

    def test_A21_an_unreadable_cpuinfo_is_refused(self):
        if not IS_X86:
            self.skipTest("the x86-64-v3 refusal applies on x86-64 hosts only")
        bench = Bench(self)
        absent = os.path.join(bench.dir, "no-such-cpuinfo")
        proc = bench.run(env={"BENCH_CPUINFO": absent})
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        self.assertEqual(1, len(report["errors"]), report["errors"])
        self.assertIn(absent, report["errors"][0])
        self.assertEqual([], report["rows"])

    def test_A21_the_report_records_the_path_read_as_cpuinfo_path(self):
        bench = Bench(self)
        proc = bench.run()
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        host = bench.report()["host"]
        self.assertEqual(bench.cpuinfo, host["cpuinfoPath"])
        self.assertEqual("Fixture CPU", host["cpu"])
        other = os.path.join(bench.dir, "other-cpuinfo")
        with open(other, "w", encoding="utf-8") as f:
            f.write(cpuinfo_text().replace("Fixture CPU", "Other CPU"))
        proc = bench.run(env={"BENCH_CPUINFO": other})
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        host = bench.report()["host"]
        self.assertEqual(other, host["cpuinfoPath"])
        self.assertEqual("Other CPU", host["cpu"])


class ResultCheckTests(unittest.TestCase):
    def failing_row(self, config, row_id, rounds="1"):
        bench = Bench(self)
        bench.config.update(config)
        proc = bench.run(rounds=("--rounds", rounds, "--passes", "2", "--warmup", "0"))
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        self.assertNotIn("Traceback", proc.stdout + proc.stderr)
        report = bench.report()
        return bench, report, bench.row(report, row_id)

    def test_A19_a_result_whose_side_differs_is_refused_on_both_sides(self):
        for side, wrong in (("managed", "native"), ("native", "managed")):
            with self.subTest(side):
                _, report, row = self.failing_row({side + "/decode": {"side": wrong}}, "png.decode")
                self.assertIn(side, row["error"])
                self.assertIn(wrong, row["error"])
                self.assertIsNone(_.row(report, "png.encode")["error"])

    def test_A19_a_managed_row_that_is_not_the_row_id_is_refused(self):
        _, _, row = self.failing_row({"managed/decode": {"row": "png.encode"}}, "png.decode")
        self.assertIn("managed", row["error"])
        self.assertIn("png.encode", row["error"])
        self.assertIn("png.decode", row["error"])

    def test_A19_a_native_row_that_is_not_the_native_key_and_operation_is_refused(self):
        for wrong in ("png.encode", "decode", "other.decode"):
            with self.subTest(wrong):
                _, _, row = self.failing_row({"native/decode": {"row": wrong}}, "png.decode")
                self.assertIn("native", row["error"])
                self.assertIn(wrong, row["error"])
                self.assertIn("png.decode", row["error"])

    def test_A19_encode_sizes_that_differ_between_rounds_name_the_side_input_and_both_sizes(self):
        for side in ("managed", "native"):
            with self.subTest(side):
                sizes = [[1234, 5678], [1234, 8765]]
                _, report, row = self.failing_row({side + "/encode": {"bytesOut": sizes}}, "png.encode", rounds="2")
                self.assertIn(side, row["error"])
                self.assertIn("5678", row["error"])
                self.assertIn("8765", row["error"])
                self.assertRegex(row["error"], r"(b\.png|input[ #]*1|\[1\])")
                self.assertNotIn("1234", row["error"])
                self.assertIsNone(_.row(report, "png.decode")["error"])

    def test_A19_equal_sizes_across_rounds_pass_and_report_round_ones_sizes(self):
        bench = Bench(self)
        bench.config["managed/encode"] = {"bytesOut": [[11, 12]]}
        bench.config["native/encode"] = {"bytesOut": [[21, 22]]}
        proc = bench.run(rounds=("--rounds", "3", "--passes", "2", "--warmup", "0"))
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        row = bench.row(bench.report(), "png.encode")
        self.assertEqual({"managed": [11, 12], "native": [21, 22]}, row["bytesOut"])
        self.assertAlmostEqual(23 / 43, row["sizeRatio"])


class StderrAndLoadTests(unittest.TestCase):
    def test_A27_a_successful_row_keeps_each_sides_stderr_tail_of_at_most_20_non_empty_lines(self):
        bench = Bench(self)
        noisy = [f"line {i}" if i % 3 else "" for i in range(1, 61)]
        bench.config["managed/decode"] = {"stderr": noisy}
        bench.config["native/decode"] = {"stderr": ["only", "", "two"]}
        proc = bench.run(rounds=("--rounds", "2", "--passes", "2", "--warmup", "0"))
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        report = bench.report()
        decode = bench.row(report, "png.decode")
        kept = [line for line in noisy if line.strip()]
        self.assertEqual(20, len(kept[-20:]))
        self.assertEqual(kept[-20:], decode["stderr"]["managed"])
        self.assertEqual(["only", "two"], decode["stderr"]["native"])
        encode = bench.row(report, "png.encode")
        self.assertEqual({"managed": [], "native": []}, encode["stderr"])
        self.assertIsNone(decode["error"])

    def test_A27_a_timed_out_processes_partial_stderr_is_kept(self):
        bench = Bench(self)
        bench.config["managed/decode"] = {"stderr": ["partial output before the hang"], "sleep": 30}
        proc = bench.run("--timeout", "2", rounds=("--rounds", "1", "--passes", "1", "--warmup", "0"))
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        decode = bench.row(bench.report(), "png.decode")
        self.assertIn("timed out", decode["error"])
        self.assertIn("partial output before the hang", decode["stderr"]["managed"])

    def run_here(self, bench, loadavg, extra=()):
        module = bench_module()
        write_json(bench.table_path, bench.table)
        write_json(os.path.join(bench.dir, "config.json"), bench.config)
        args = module.parse(["--managed", bench.managed, "--out", bench.out, "--assets-root", bench.assets, "--table",
                             bench.table_path, "--rounds", "1", "--passes", "1", "--warmup", "0", *extra])
        stdout = io.StringIO()
        with mock.patch.dict(os.environ, bench.environment(), clear=True), contextlib.redirect_stdout(stdout):
            with loadavg(module):
                try:
                    code = module.run(args)
                except BaseException as error:
                    self.fail(f"the run raised {error!r}")
        return code, stdout.getvalue()

    @staticmethod
    def returning(value):
        def patch(module):
            return mock.patch.object(module, "loadavg", return_value=value)

        return patch

    @staticmethod
    def unreadable(module):
        real_open = open

        def fake(path, *args, **kwargs):
            if str(path) == "/proc/loadavg":
                raise PermissionError(13, "denied", str(path))
            return real_open(path, *args, **kwargs)

        return mock.patch("builtins.open", side_effect=fake)

    def test_A28_an_unreadable_proc_loadavg_does_not_fail_the_run(self):
        bench = Bench(self)
        code, stdout = self.run_here(bench, self.unreadable)
        self.assertEqual(0, code, stdout)
        host = bench.report()["host"]
        self.assertIsNone(host["loadavgBefore"])
        self.assertIsNone(host["loadavgAfter"])
        self.assertNotIn("::warning::", stdout)

    def test_A28_a_one_minute_load_above_2_warns_without_changing_the_exit_code(self):
        bench = Bench(self)
        code, stdout = self.run_here(bench, self.returning("3.50 1.00 0.50"))
        self.assertEqual(0, code, stdout)
        warnings = [line for line in stdout.splitlines() if line.startswith("::warning::")]
        self.assertEqual(1, len(warnings), stdout)
        self.assertIn("3.5", warnings[0])
        self.assertEqual("3.50 1.00 0.50", bench.report()["host"]["loadavgAfter"])

    def test_A28_a_load_at_or_below_2_does_not_warn(self):
        for load in ("2.00 9.00 9.00", "0.10 9.00 9.00"):
            with self.subTest(load):
                bench = Bench(self)
                code, stdout = self.run_here(bench, self.returning(load))
                self.assertEqual(0, code, stdout)
                self.assertNotIn("::warning::", stdout)

    def test_A28_a_failing_run_keeps_its_exit_code_under_a_high_load(self):
        bench = Bench(self)
        bench.config["managed/decode"] = {"exit": 7}
        code, stdout = self.run_here(bench, self.returning("5.00 1.00 1.00"))
        self.assertEqual(1, code, stdout)
        self.assertIn("::warning::", stdout)

    def test_A29_summary_prints_to_stdout_the_lines_it_appends_to_the_summary_file(self):
        bench = Bench(self)
        summary = os.path.join(bench.dir, "summary.md")
        with open(summary, "w", encoding="utf-8") as f:
            f.write("earlier job step\n")
        proc = bench.run("--summary", summary)
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        with open(summary, encoding="utf-8") as f:
            content = f.read()
        appended = content[len("earlier job step\n"):]
        self.assertTrue(appended.startswith("| Row | Managed ms |"), appended)
        self.assertTrue(appended.strip().splitlines()[-1].startswith("Host "), appended)
        self.assertIn(appended, proc.stdout)
        for line in appended.splitlines():
            if line.strip():
                self.assertIn(line, proc.stdout.splitlines())

    def test_A29_summary_of_a_harness_error_is_printed_too(self):
        bench = Bench(self)
        summary = os.path.join(bench.dir, "summary.md")
        proc = bench.run("--summary", summary, raw_table="{")
        self.assertEqual(1, proc.returncode, proc.stdout + proc.stderr)
        with open(summary, encoding="utf-8") as f:
            appended = f.read()
        self.assertTrue(appended.startswith("Harness errors: cannot read the table"), appended)
        self.assertIn(appended, proc.stdout)

    def test_A29_a_run_without_summary_prints_no_table(self):
        bench = Bench(self)
        proc = bench.run()
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        self.assertNotIn("| Row |", proc.stdout)


class ToolSpecTests(unittest.TestCase):
    BAD = ("-x", "a=-x", "pkg:-x=y", "pkg:x=-y", "pkg:x*=y")

    def test_A20_the_tool_check_exits_2_for_each_bad_spec_and_installs_nothing(self):
        for spec in self.BAD:
            with self.subTest(spec):
                proc = subprocess.run(["bash", TOOL_CHECK, spec], capture_output=True, text=True, timeout=60)
                self.assertEqual(2, proc.returncode, proc.stdout + proc.stderr)
                self.assertNotIn("present", proc.stdout)
                self.assertNotIn("installed", proc.stdout)

    def test_A20_a_bad_spec_among_good_ones_still_exits_2_before_checking_any(self):
        proc = subprocess.run(["bash", TOOL_CHECK, "bash", "pkg:x*=y"], capture_output=True, text=True, timeout=60)
        self.assertEqual(2, proc.returncode, proc.stdout + proc.stderr)
        self.assertNotIn("present", proc.stdout)

    def test_A20_good_specs_are_still_accepted(self):
        proc = subprocess.run(["bash", TOOL_CHECK, "bash", "sh=dash"], capture_output=True, text=True, timeout=60)
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)

    def test_A20_load_table_refuses_the_same_specs(self):
        module = bench_module()
        bench = Bench(self)
        for spec in self.BAD:
            with self.subTest(spec):
                table = json.loads(json.dumps(bench.table))
                table["natives"]["png"]["tools"] = [spec]
                write_json(bench.table_path, table)
                with self.assertRaises(ValueError):
                    module.load_table(bench.table_path)
                proc = subprocess.run([sys.executable, BENCH_RUN, "--tools", "--table", bench.table_path],
                                      capture_output=True, text=True, timeout=60)
                self.assertNotEqual(0, proc.returncode)
                self.assertNotIn("Traceback", proc.stderr)
        write_json(bench.table_path, bench.table)
        module.load_table(bench.table_path)


if __name__ == "__main__":
    unittest.main()
