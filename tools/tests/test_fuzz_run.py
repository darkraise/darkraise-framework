import contextlib
import hashlib
import importlib.util
import io
import json
import os
import shutil
import socket
import stat
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FUZZ_PROJECT = "tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj"
DRIVER = os.path.join(ROOT, "tools", "fuzz", "libfuzzer-dotnet.cc")
NOTICES = os.path.join(ROOT, "THIRD-PARTY-NOTICES.md")
RUN = os.path.join(ROOT, "tools", "fuzz", "run.py")
STORE = os.path.join("tests", "assets", "verification", "fuzz")
PREFIXES = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"]
SOURCES = ["src/a.cs", "src/b.cs"]
CANNED = """INFO: Seed: 1
#2\tINITED cov: 10 ft: 40 corp: 3/1Kb exec/s: 0 rss: 30Mb
#100\tNEW    cov: 12 ft: 70 corp: 4/2Kb lim: 4 exec/s: 0 rss: 31Mb
#500\tDONE   cov: 14 ft: 95 corp: 6/3Kb lim: 4 exec/s: 4 rss: 40Mb
Done 500 runs in 120 second(s)
stat::number_of_executed_units: 500
"""


def projects():
    found = {}
    for base in ("src", "tests"):
        for dirpath, dirnames, filenames in os.walk(os.path.join(ROOT, base)):
            dirnames[:] = [d for d in dirnames if d not in ("bin", "obj")]
            for name in filenames:
                if name.endswith(".csproj"):
                    path = os.path.join(dirpath, name)
                    found[os.path.relpath(path, ROOT).replace(os.sep, "/")] = ET.parse(path).getroot()
    return found


def package_references(project):
    return [element for element in project.iter() if element.tag.endswith("PackageReference")]


class DependencyTests(unittest.TestCase):
    def test_sharpfuzz_only_in_the_fuzz_project(self):
        found = projects()
        for clean in ("src/Darkraise/Darkraise.csproj", "tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj"):
            self.assertIn(clean, found)
            self.assertEqual([], [r.get("Include") for r in package_references(found[clean])], clean)

        holders = {
            path: [r for r in package_references(project) if (r.get("Include") or "").lower().startswith("sharpfuzz")]
            for path, project in found.items()
        }
        holders = {path: refs for path, refs in holders.items() if refs}
        self.assertEqual([FUZZ_PROJECT], sorted(holders))
        self.assertEqual(["2.3.0"], [r.get("Version") for r in holders[FUZZ_PROJECT]])

        with open(NOTICES, encoding="utf-8") as handle:
            notices = handle.read()
        self.assertIn("SharpFuzz", notices)
        self.assertIn("libfuzzer-dotnet", notices)

        with open(DRIVER, encoding="utf-8") as handle:
            head = "".join(handle.readlines()[:15])
        self.assertIn("github.com/Metalnem/libfuzzer-dotnet", head)
        self.assertRegex(head, r"\b[0-9a-f]{40}\b")


def load_run():
    spec = importlib.util.spec_from_file_location("fuzz_run", RUN)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def listing():
    budgets = {"maxRequest": 1, "identifyBudget": 1, "bufferBudget": 1, "heapCeiling": 1}
    return [
        {"id": "png-decode", "instrumentPrefixes": PREFIXES, "sourcePaths": SOURCES, "budgets": budgets,
         "dictionary": "png-decode.dict", "selfTest": False},
        {"id": "self-test-crash", "instrumentPrefixes": PREFIXES, "sourcePaths": ["src/a.cs"], "budgets": budgets,
         "dictionary": None, "selfTest": True},
    ]


def script(path, body):
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(f"#!{sys.executable}\n" + body)
    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)


def git(repo, *args):
    subprocess.run(["git", "-C", repo, "-c", "user.email=fuzz@example.invalid", "-c", "user.name=fuzz", *args],
                   check=True, capture_output=True, timeout=60)


# Fakes record each invocation as one JSON line {argv, env} in <dir>/<name>.log.
RECORDER = """import json, os, sys
def record(name):
    with open(os.path.join(os.environ["FAKE_DIR"], name + ".log"), "a", encoding="utf-8") as log:
        log.write(json.dumps({"argv": sys.argv[1:], "env": {k: v for k, v in os.environ.items() if k.startswith(("DOTNET_", "FUZZ_"))}}) + "\\n")
"""


class Fixture:
    def __init__(self):
        self.dir = tempfile.mkdtemp(prefix="fuzz-run-")
        self.bin = os.path.join(self.dir, "bin")
        self.published = os.path.join(self.dir, "published")
        self.repo = os.path.join(self.dir, "repo")
        self.out = os.path.join(self.dir, "out")
        self.seeds = os.path.join(self.dir, "seeds")
        for path in (self.bin, self.published, self.repo, self.seeds):
            os.makedirs(path)
        with open(os.path.join(self.dir, "list.json"), "w", encoding="utf-8") as handle:
            json.dump(listing(), handle)
        with open(os.path.join(self.dir, "canned.txt"), "w", encoding="utf-8") as handle:
            handle.write(CANNED)
        with open(os.path.join(self.published, "Darkraise.dll"), "wb") as handle:
            handle.write(b"MZ original")
        script(os.path.join(self.published, "darkraise-fuzz"), RECORDER + """
record("darkraise-fuzz")
if sys.argv[1:] == ["list"]:
    sys.stdout.write(open(os.path.join(os.environ["FAKE_DIR"], "list.json"), encoding="utf-8").read())
    sys.exit(0)
sys.exit(2)
""")
        script(os.path.join(self.dir, "driver"), RECORDER + """
record("driver")
sys.stderr.write(open(os.path.join(os.environ["FAKE_DIR"], "canned.txt"), encoding="utf-8").read())
sys.exit(int(os.environ.get("FAKE_DRIVER_EXIT", "0")))
""")
        script(os.path.join(self.bin, "clang"), RECORDER + """
import shutil
record("clang")
if "--version" in sys.argv:
    print("clang version 99.0.0")
    sys.exit(0)
if os.environ.get("FAKE_CLANG_EXIT", "0") != "0":
    sys.stderr.write("ld: cannot find libclang_rt.fuzzer\\n")
    sys.exit(int(os.environ["FAKE_CLANG_EXIT"]))
out = sys.argv[sys.argv.index("-o") + 1]
shutil.copy(os.path.join(os.environ["FAKE_DIR"], "driver"), out)
os.chmod(out, 0o755)
""")
        self.sharpfuzz = os.path.join(self.bin, "sharpfuzz")
        script(self.sharpfuzz, RECORDER + """
record("sharpfuzz")
if os.environ.get("FAKE_SHARPFUZZ_TOUCH", "1") == "1":
    with open(sys.argv[1], "ab") as dll:
        dll.write(b" instrumented")
sys.exit(int(os.environ.get("FAKE_SHARPFUZZ_EXIT", "0")))
""")
        store = os.path.join(self.repo, STORE, "png-decode")
        os.makedirs(os.path.join(store, "corpus"))
        os.makedirs(os.path.join(self.repo, "src"))
        for name in SOURCES:
            with open(os.path.join(self.repo, name), "w", encoding="utf-8") as handle:
                handle.write(f"// {name}\n")
        with open(os.path.join(store, "corpus", "unit1"), "wb") as handle:
            handle.write(b"\x03unit")
        with open(os.path.join(store, "png-decode.dict"), "w", encoding="utf-8") as handle:
            handle.write('"IHDR"\n')
        git(self.repo, "init", "-q")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-q", "-m", "fixture")

    def close(self):
        shutil.rmtree(self.dir, ignore_errors=True)

    def log(self, name):
        path = os.path.join(self.dir, name + ".log")
        if not os.path.exists(path):
            return []
        with open(path, encoding="utf-8") as handle:
            return [json.loads(line) for line in handle if line.strip()]

    def builds(self):
        return [call["argv"] for call in self.log("clang") if "-o" in call["argv"]]

    def report(self):
        path = os.path.join(self.out, "fuzz-report.json")
        if not os.path.exists(path):
            return None
        with open(path, encoding="utf-8") as handle:
            return json.load(handle)

    def run(self, *extra, target="png-decode", minutes="2", env=None, clock=None):
        run = load_run()
        argv = ["--target", target, "--minutes", minutes, "--published", self.published, "--sharpfuzz",
                self.sharpfuzz, "--out", self.out, "--repo", self.repo, *extra]
        environment = {"FAKE_DIR": self.dir, "PATH": self.bin + os.pathsep + os.environ.get("PATH", "")}
        environment.update(env or {})
        stdout, stderr = io.StringIO(), io.StringIO()
        with contextlib.ExitStack() as stack:
            stack.enter_context(mock.patch.dict(os.environ, environment))
            if "FUZZ_RESOURCE_DIR" not in environment:
                os.environ.pop("FUZZ_RESOURCE_DIR", None)
            if clock is not None:
                stack.enter_context(mock.patch.object(run, "clock", side_effect=clock))
            stack.enter_context(contextlib.redirect_stdout(stdout))
            stack.enter_context(contextlib.redirect_stderr(stderr))
            code = run.main(argv)
        return code, stdout.getvalue(), stderr.getvalue()


class FixtureTest(unittest.TestCase):
    def setUp(self):
        self.fixture = Fixture()
        self.addCleanup(self.fixture.close)


class CampaignCommandTests(FixtureTest):
    def test_driver_build_resource_dir(self):
        source = os.path.join(ROOT, "tools", "fuzz", "libfuzzer-dotnet.cc")
        work = os.path.join(self.fixture.out, "libfuzzer-dotnet")
        plain = ["-O2", "-fsanitize=fuzzer", source, "-o", work]
        resource = tempfile.mkdtemp(prefix="fuzz-resource-")
        self.addCleanup(shutil.rmtree, resource, True)
        for name, env, expected in (
            ("unset", {}, plain),
            ("empty", {"FUZZ_RESOURCE_DIR": ""}, plain),
            ("set", {"FUZZ_RESOURCE_DIR": resource}, ["-O2", "-fsanitize=fuzzer", "-resource-dir", resource, source, "-o", work]),
        ):
            with self.subTest(name):
                with contextlib.suppress(FileNotFoundError):
                    os.remove(os.path.join(self.fixture.dir, "clang.log"))
                code, _, stderr = self.fixture.run(env=env)
                self.assertEqual(0, code, stderr)
                self.assertEqual([expected], self.fixture.builds())

    def test_libfuzzer_arguments(self):
        code, _, stderr = self.fixture.run()
        self.assertEqual(0, code, stderr)
        [call] = self.fixture.log("driver")
        argv = call["argv"]
        out = self.fixture.out
        store = os.path.join(self.fixture.repo, STORE, "png-decode")
        self.assertEqual(1, sum(a.startswith("--target_arg") for a in argv))
        self.assertTrue(argv[0].startswith("--target_path=") and argv[0].endswith("darkraise-fuzz"), argv[0])
        self.assertEqual(
            ["--target_arg=run=png-decode", "-timeout=10", "-max_len=1048576", "-max_total_time=120",
             "-print_final_stats=1", f"-artifact_prefix={os.path.join(out, 'findings')}/",
             f"-dict={os.path.join(store, 'png-decode.dict')}",
             os.path.join(out, "new"), os.path.join(store, "corpus"), os.path.join(out, "seeds")],
            argv[1:],
        )
        self.assertEqual("0x40000000", call["env"].get("DOTNET_GCHeapHardLimit"))

    def test_seeds_carry_selectors(self):
        with open(os.path.join(self.fixture.seeds, "a.png"), "wb") as handle:
            handle.write(b"PNGDATA")
        code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds)
        self.assertEqual(0, code, stderr)
        seeds = os.path.join(self.fixture.out, "seeds")
        contents = []
        for name in sorted(os.listdir(seeds)):
            with open(os.path.join(seeds, name), "rb") as handle:
                contents.append(handle.read())
        self.assertEqual(sorted([b"\x03PNGDATA", b"\x04PNGDATA", b"\x05PNGDATA"]), sorted(contents))

    def test_self_test_gets_no_corpus_or_dict(self):
        code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds, target="self-test-crash")
        self.assertEqual(0, code, stderr)
        [call] = self.fixture.log("driver")
        self.assertEqual(os.path.join(self.fixture.out, "new"), call["argv"][-1])
        self.assertFalse(any(a.startswith("-dict=") for a in call["argv"]))
        self.assertFalse(any(a == os.path.join(self.fixture.out, "seeds") for a in call["argv"]))
        self.assertTrue(call["argv"][-2].startswith("-artifact_prefix="))

    def test_instrumentation_checks(self):
        for name, env, word in (
            ("sharpfuzz fails", {"FAKE_SHARPFUZZ_EXIT": "1"}, "sharpfuzz"),
            ("sharpfuzz leaves the dll", {"FAKE_SHARPFUZZ_TOUCH": "0"}, "sharpfuzz"),
            ("driver build fails", {"FAKE_CLANG_EXIT": "1"}, "driver build"),
        ):
            with self.subTest(name):
                for log in ("driver", "sharpfuzz"):
                    with contextlib.suppress(FileNotFoundError):
                        os.remove(os.path.join(self.fixture.dir, log + ".log"))
                code, _, stderr = self.fixture.run(env=env)
                self.assertEqual(2, code)
                self.assertIn(word, stderr)
                self.assertEqual([], self.fixture.log("driver"))
                report = self.fixture.report()
                if report is not None:
                    self.assertEqual([], report["findings"])
                    self.assertIsNone(report["ledger"])
                if word == "sharpfuzz":
                    [call] = self.fixture.log("sharpfuzz")
                    self.assertTrue(call["argv"][0].endswith("Darkraise.dll"), call["argv"])
                    self.assertEqual(PREFIXES, call["argv"][1:])

    def test_validation(self):
        for name, minutes, target in (("zero", "0", "png-decode"), ("over", "301", "png-decode"),
                                      ("fraction", "1.5", "png-decode"), ("unknown", "2", "nope")):
            with self.subTest(name):
                code, _, _ = self.fixture.run(minutes=minutes, target=target)
                self.assertEqual(2, code)
                self.assertEqual([], self.fixture.builds())


class ReportTests(FixtureTest):
    FIELDS = ["schemaVersion", "target", "runId", "commit", "codeHash", "host", "startedAt", "seconds",
              "libFuzzerSeconds", "workers", "execs", "featuresInit", "featuresFinal", "corpusUnits", "corpusIn",
              "corpusOut", "findings", "slowUnits", "versions", "libFuzzerExit", "mergeError", "cancelled", "ledger"]
    LEDGER = ["runId", "commit", "codeHash", "startedAt", "seconds", "workers", "cpuSeconds", "execs", "featuresFinal",
              "findings", "host"]

    def code_hash(self):
        ids = [subprocess.run(["git", "-C", self.fixture.repo, "rev-parse", f"HEAD:{path}"], check=True,
                              capture_output=True, text=True, timeout=60).stdout.strip() for path in SOURCES]
        return hashlib.sha256("\n".join(ids).encode("utf-8")).hexdigest()

    def test_report_fields(self):
        code, _, stderr = self.fixture.run(clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(0, code, stderr)
        report = self.fixture.report()
        for field in self.FIELDS:
            self.assertIn(field, report)
        self.assertEqual(1, report["schemaVersion"])
        self.assertEqual(40, report["featuresInit"])
        self.assertEqual(95, report["featuresFinal"])
        self.assertEqual(120, report["libFuzzerSeconds"])
        self.assertEqual(121.5, report["seconds"])
        self.assertEqual(500, report["execs"])
        self.assertEqual(6, report["corpusUnits"])
        self.assertEqual(1, report["workers"])
        self.assertEqual(self.code_hash(), report["codeHash"])
        ledger = report["ledger"]
        self.assertEqual(sorted(self.LEDGER), sorted(ledger))
        self.assertEqual(report["seconds"], ledger["cpuSeconds"])
        self.assertEqual(report["host"]["cpuModel"], ledger["host"])
        self.assertNotIn(socket.gethostname(), json.dumps(ledger))

        with open(os.path.join(self.fixture.repo, SOURCES[0]), "a", encoding="utf-8") as handle:
            handle.write("// changed\n")
        code, _, stderr = self.fixture.run(clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(0, code, stderr)
        self.assertIsNone(self.fixture.report()["ledger"])

    def test_summary(self):
        summary = os.path.join(self.fixture.dir, "summary.md")
        code, _, stderr = self.fixture.run("--summary", summary, clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(0, code, stderr)
        with open(summary, encoding="utf-8") as handle:
            text = handle.read()
        self.assertIn("| target | seconds | execs | features init | features final | findings |", text)
        self.assertIn("| png-decode | 121.5 | 500 | 40 | 95 | 0 |", text)


if __name__ == "__main__":
    unittest.main()
