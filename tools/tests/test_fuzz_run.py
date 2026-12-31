import contextlib
import hashlib
import importlib.util
import io
import json
import os
import shutil
import signal
import socket
import stat
import subprocess
import sys
import tempfile
import time
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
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
fake = os.environ["FAKE_DIR"]
if sys.argv[1:] == ["list"]:
    sys.stdout.write(open(os.path.join(fake, "list.json"), encoding="utf-8").read())
    sys.exit(0)
if len(sys.argv) == 4 and sys.argv[1] == "replay":
    plans = os.path.join(fake, "replay.json")
    plan = json.load(open(plans, encoding="utf-8")) if os.path.exists(plans) else {}
    plan = plan.get(os.path.basename(sys.argv[3]), {"exit": 0})
    if plan.get("abort"):
        import resource, signal
        resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
        for i in range(50):
            sys.stderr.write(f"frame {i}\\n")
        sys.stderr.flush()
        os.kill(os.getpid(), signal.SIGABRT)
    if plan.get("noVerdict"):
        sys.exit(plan["exit"])
    kind = plan.get("kind", "pass")
    verdict = {"file": sys.argv[3], "kind": kind, "message": kind + " message", "exceptionType": plan.get("exceptionType"),
               "stackTrace": plan.get("stackTrace"), "maxRequestBytes": 0, "identifyBytes": 0, "bufferBytes": 0,
               "heapBytes": 0, "elapsedMs": 1}
    if plan.get("dropKind"):
        del verdict["kind"]
    print(json.dumps(verdict))
    sys.exit(plan["exit"])
sys.exit(2)
""")
        script(os.path.join(self.dir, "driver"), RECORDER + """
import subprocess, time
record("driver")
fake = os.environ["FAKE_DIR"]
argv = sys.argv[1:]
if "-merge=1" in argv:
    corpus = argv[argv.index("-merge=1") + 1]
    report = os.path.join(os.path.dirname(corpus), "fuzz-report.json")
    seen = json.load(open(report, encoding="utf-8")) if os.path.exists(report) else None
    with open(os.path.join(fake, "merge-saw.json"), "w", encoding="utf-8") as handle:
        json.dump({"report": seen is not None, "ledger": seen and seen["ledger"], "corpus": os.listdir(corpus)}, handle)
    for i in range(2):
        with open(os.path.join(corpus, f"merged{i}"), "wb") as handle:
            handle.write(bytes([i]))
    sys.exit(int(os.environ.get("FAKE_MERGE_EXIT", "0")))
prefix = next(a for a in argv if a.startswith("-artifact_prefix="))[len("-artifact_prefix="):]
for name in filter(None, os.environ.get("FAKE_FINDINGS", "").split(",")):
    with open(prefix + name, "wb") as handle:
        handle.write(name.encode())
canned = open(os.path.join(fake, "canned.txt"), encoding="utf-8").read()
if os.environ.get("FAKE_NO_DONE") == "1":
    canned = "".join(line for line in canned.splitlines(True) if not line.startswith("Done"))
sys.stderr.write(canned)
sys.stderr.flush()
if os.environ.get("FAKE_DRIVER_CHILD") == "1":
    subprocess.Popen([sys.executable, "-c", "import time; time.sleep(60)"])
if os.environ.get("FAKE_DRIVER_CHILD") == "1" or os.environ.get("FAKE_DRIVER_SLEEP"):
    with open(os.path.join(fake, "driver-pgid"), "w", encoding="utf-8") as handle:
        handle.write(str(os.getpgid(0)))
if os.environ.get("FAKE_DRIVER_SLEEP"):
    open(os.path.join(fake, "driver-sleeping"), "w").close()
    time.sleep(float(os.environ["FAKE_DRIVER_SLEEP"]))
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

    def campaigns(self):
        return [call for call in self.log("driver") if "-merge=1" not in call["argv"]]

    def merges(self):
        return [call for call in self.log("driver") if "-merge=1" in call["argv"]]

    def forget(self, *names):
        for name in names:
            with contextlib.suppress(FileNotFoundError):
                os.remove(os.path.join(self.dir, name))

    def report(self):
        path = os.path.join(self.out, "fuzz-report.json")
        if not os.path.exists(path):
            return None
        with open(path, encoding="utf-8") as handle:
            return json.load(handle)

    def argv(self, *extra, target="png-decode", minutes="2"):
        return ["--target", target, "--minutes", minutes, "--published", self.published, "--sharpfuzz",
                self.sharpfuzz, "--out", self.out, "--repo", self.repo, *extra]

    def environment(self, env=None):
        environment = {"FAKE_DIR": self.dir, "PATH": self.bin + os.pathsep + os.environ.get("PATH", "")}
        environment.update(env or {})
        return environment

    def run(self, *extra, target="png-decode", minutes="2", env=None, clock=None, patch=None):
        """patch, when given, maps the loaded run module to {attribute: replacement} for this run."""
        run = load_run()
        argv = self.argv(*extra, target=target, minutes=minutes)
        environment = self.environment(env)
        stdout, stderr = io.StringIO(), io.StringIO()
        with contextlib.ExitStack() as stack:
            stack.enter_context(mock.patch.dict(os.environ, environment))
            if "FUZZ_RESOURCE_DIR" not in environment:
                os.environ.pop("FUZZ_RESOURCE_DIR", None)
            # CI sets GITHUB_RUN_ATTEMPT in every job; a test that needs it passes it in env.
            if "GITHUB_RUN_ATTEMPT" not in environment:
                os.environ.pop("GITHUB_RUN_ATTEMPT", None)
            if clock is not None:
                stack.enter_context(mock.patch.object(run, "clock", side_effect=clock))
            for name, replacement in (patch(run) if patch else {}).items():
                stack.enter_context(mock.patch.object(run, name, replacement))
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
        [call] = self.fixture.campaigns()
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

    def test_a_painted_figure_has_more_time(self):
        run = load_run()
        self.assertEqual(30, run.unit_timeout("figure-read"))
        self.assertEqual(10, run.unit_timeout("png-decode"))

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

    def test_icon_seeds_carry_selectors_and_bitmap_seeds_do_not(self):
        run = load_run()
        with tempfile.TemporaryDirectory() as source, tempfile.TemporaryDirectory() as out:
            with open(os.path.join(source, "a.ico"), "wb") as handle:
                handle.write(b"\x00\x00\x01\x00ICON")
            run.write_seeds([source], Path(out), "ico-decode")
            self.assertEqual(["3-a.ico", "4-a.ico", "5-a.ico"], sorted(os.listdir(out)))
            for selector in (3, 4, 5):
                with open(os.path.join(out, f"{selector}-a.ico"), "rb") as handle:
                    self.assertEqual(bytes([selector]) + b"\x00\x00\x01\x00ICON", handle.read())
        with tempfile.TemporaryDirectory() as source, tempfile.TemporaryDirectory() as out:
            with open(os.path.join(source, "a.bmp"), "wb") as handle:
                handle.write(b"BMDATA")
            run.write_seeds([source], Path(out), "bmp-decode")
            self.assertEqual(["a.bmp"], os.listdir(out))
            with open(os.path.join(out, "a.bmp"), "rb") as handle:
                self.assertEqual(b"BMDATA", handle.read())

    def test_seeds_of_a_target_without_a_selector_are_unchanged(self):
        run = load_run()
        with tempfile.TemporaryDirectory() as source, tempfile.TemporaryDirectory() as out:
            with open(os.path.join(source, "a.jpg"), "wb") as handle:
                handle.write(b"\xff\xd8\xffJPEG")
            run.write_seeds([source], Path(out), "jpeg-decode")
            self.assertEqual(["a.jpg"], os.listdir(out))
            with open(os.path.join(out, "a.jpg"), "rb") as handle:
                self.assertEqual(b"\xff\xd8\xffJPEG", handle.read())

    def test_self_test_gets_no_corpus_or_dict(self):
        code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds, target="self-test-crash")
        self.assertEqual(0, code, stderr)
        [call] = self.fixture.campaigns()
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
    FIELDS = ["schemaVersion", "target", "runId", "runAttempt", "commit", "codeHash", "host", "startedAt", "seconds",
              "libFuzzerSeconds", "workers", "execs", "featuresInit", "featuresFinal", "corpusUnits", "corpusIn",
              "corpusOut", "findings", "slowUnits", "versions", "libFuzzerExit", "mergeError", "harnessError",
              "cancelled", "ledger"]
    LEDGER = ["runId", "runAttempt", "commit", "codeHash", "startedAt", "seconds", "workers", "cpuSeconds", "execs", "featuresFinal",
              "findings", "host", "sourcePaths"]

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
        self.assertEqual(SOURCES, ledger["sourcePaths"])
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


    FLAT = CANNED.replace("ft: 70", "ft: 40").replace("ft: 95", "ft: 40")

    def can(self, text):
        with open(os.path.join(self.fixture.dir, "canned.txt"), "w", encoding="utf-8") as handle:
            handle.write(text)

    def take(self):
        store = os.path.join(self.fixture.dir, "store")
        campaigns = os.path.join(store, "png-decode", "campaigns.jsonl")
        os.makedirs(os.path.join(store, "png-decode", "corpus"), exist_ok=True)
        open(campaigns, "w").close()
        stderr = io.StringIO()
        with contextlib.redirect_stderr(stderr), contextlib.redirect_stdout(io.StringIO()):
            code = load_run().main(["take", self.fixture.out, "--store", store])
        with open(campaigns, encoding="utf-8") as handle:
            return code, stderr.getvalue(), [json.loads(line) for line in handle if line.strip()]

    def test_flat_features_get_a_ledger_line_and_a_warning(self):
        self.can(self.FLAT)
        summary = os.path.join(self.fixture.dir, "summary.md")
        code, _, stderr = self.fixture.run("--summary", summary, clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(0, code, stderr)
        self.assertIsNotNone(self.fixture.report()["ledger"])
        self.assertIn("::warning::run.py: no new coverage", stderr)
        with open(summary, encoding="utf-8") as handle:
            self.assertIn("no new coverage", handle.read())

    def test_finding_without_feature_figures_gets_a_ledger_line(self):
        self.can("INFO: Seed: 1\n==1== ERROR: libFuzzer: deadly signal\n")
        code, _, stderr = self.fixture.run(env={"FAKE_FINDINGS": "crash-a"}, clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(1, code, stderr)
        report = self.fixture.report()
        self.assertIsNone(report["featuresFinal"])
        ledger = report["ledger"]
        self.assertIsNotNone(ledger)
        self.assertEqual(1, ledger["findings"])
        self.assertIsNone(ledger["featuresFinal"])
        code, stderr, lines = self.take()
        self.assertEqual(0, code, stderr)
        self.assertEqual([ledger], lines)

    def test_finding_with_flat_features_gets_a_ledger_line(self):
        self.can(self.FLAT)
        code, _, stderr = self.fixture.run(env={"FAKE_FINDINGS": "crash-a"}, clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(1, code, stderr)
        ledger = self.fixture.report()["ledger"]
        self.assertIsNotNone(ledger)
        self.assertEqual(40, ledger["featuresFinal"])
        self.assertNotIn("no new coverage", stderr)
        code, stderr, lines = self.take()
        self.assertEqual(0, code, stderr)
        self.assertEqual([ledger], lines)

    def test_finding_free_campaign_without_executions_gets_no_ledger_line(self):
        cases = (("execs 0", CANNED.replace("Done 500 runs", "Done 0 runs")),
                 ("featuresFinal null", "".join(line for line in CANNED.splitlines(True) if "ft: " not in line)),
                 ("featuresFinal 0", CANNED.replace("ft: 40", "ft: 0").replace("ft: 70", "ft: 0").replace("ft: 95", "ft: 0")))
        for name, text in cases:
            with self.subTest(name):
                self.can(text)
                code, _, stderr = self.fixture.run(clock=[1000.0, 1004.0, 1125.5])
                self.assertEqual(0, code, stderr)
                self.assertIsNone(self.fixture.report()["ledger"])
                self.assertIn("no coverage feedback", stderr)
                self.assertNotIn("no new coverage", stderr)

    def test_an_unexpected_failure_is_a_harness_error(self):
        with open(os.path.join(self.fixture.dir, "list.json"), "w", encoding="utf-8") as handle:
            handle.write("not json")
        code, _, stderr = self.fixture.run(clock=[1000.0, 1004.0, 1125.5])
        self.assertEqual(2, code, stderr)
        self.assertIn("harness error", stderr)


class ClassifyTests(FixtureTest):
    PLANS = {
        "crash-a": {"exit": 1, "kind": "overcap"},
        "timeout-b": {"exit": 1, "kind": "hang", "exceptionType": None},
        "crash-c": {"exit": 0},
        "crash-d": {"abort": True},
        "slow-unit-e": {"exit": 0},
    }

    def test_kinds(self):
        with open(os.path.join(self.fixture.dir, "replay.json"), "w", encoding="utf-8") as handle:
            json.dump(self.PLANS, handle)
        with open(os.path.join(self.fixture.dir, "canned.txt"), "w", encoding="utf-8") as handle:
            handle.write(CANNED.replace("Done ", "Unhandled exception. System.InvalidOperationException: first\n"
                                                 "Unhandled exception. System.InvalidOperationException: second\n"
                                                 "==3123== ERROR: libFuzzer: deadly signal\nDone "))
        code, _, stderr = self.fixture.run(env={"FAKE_FINDINGS": ",".join(self.PLANS)})
        self.assertEqual(1, code, stderr)
        report = self.fixture.report()
        found = {finding["file"]: finding for finding in report["findings"]}
        self.assertEqual(sorted(f"findings/{name}" for name in ("crash-a", "timeout-b", "crash-c", "crash-d")), sorted(found))
        for name, kind, artifact in (("crash-a", "overcap", "crash"), ("timeout-b", "hang", "timeout"),
                                     ("crash-c", "unconfirmed", "crash"), ("crash-d", "crash", "crash")):
            with self.subTest(name):
                finding = found[f"findings/{name}"]
                self.assertEqual(kind, finding["kind"])
                self.assertEqual(artifact, finding["artifactKind"])
                self.assertEqual(hashlib.sha256(name.encode()).hexdigest(), finding["sha256"])
        self.assertEqual("overcap message", found["findings/crash-a"]["message"])
        self.assertEqual("Unhandled exception. System.InvalidOperationException: second",
                         found["findings/crash-c"]["message"])
        self.assertIn("SIGABRT", found["findings/crash-d"]["message"])
        self.assertEqual("\n".join(f"frame {i}" for i in range(10, 50)), found["findings/crash-d"]["stackTrace"])
        self.assertEqual(["findings/slow-unit-e"], [unit["file"] for unit in report["slowUnits"]])

        replays = [call for call in self.fixture.log("darkraise-fuzz") if call["argv"][:1] == ["replay"]]
        findings = os.path.join(self.fixture.out, "findings")
        self.assertEqual(sorted(["replay", "png-decode", os.path.join(findings, name)] for name in self.PLANS),
                         sorted(call["argv"] for call in replays))
        for call in replays:
            self.assertEqual("0x40000000", call["env"].get("DOTNET_GCHeapHardLimit"))

        with self.subTest("a passing slow unit alone"):
            code, _, stderr = self.fixture.run(env={"FAKE_FINDINGS": "slow-unit-e"})
            self.assertEqual(0, code, stderr)
            report = self.fixture.report()
            self.assertEqual([], report["findings"])
            self.assertEqual(["findings/slow-unit-e"], [unit["file"] for unit in report["slowUnits"]])


class LastExceptionLineTests(unittest.TestCase):
    FRAME = "   at SharpFuzz.Fuzzer.LibFuzzer.Run(ReadOnlySpanAction action, Boolean ignoreExceptions)"
    TRAP = "==3123== ERROR: libFuzzer: deadly signal"

    def test_the_cause_and_not_the_trap_that_follows_it(self):
        for line in ("FuzzFindingException: crash: System.OutOfMemoryException: thrown.",
                     "==9== ERROR: libFuzzer: timeout after 25 seconds",
                     "==9== ERROR: libFuzzer: out-of-memory (used: 2100Mb; limit: 2048Mb)"):
            with self.subTest(line):
                log = f"#1 NEW\n{line}\n{self.FRAME}\n{self.TRAP}\n"
                self.assertEqual(line, load_run().last_exception_line(log))

    def test_the_trap_when_the_log_holds_no_cause(self):
        log = f"#1 NEW\n{self.TRAP}\nSUMMARY: libFuzzer: deadly signal\n"
        self.assertEqual(self.TRAP, load_run().last_exception_line(log))

    def test_none_when_the_log_holds_neither(self):
        self.assertIsNone(load_run().last_exception_line("#1 NEW\nDone 1 runs in 1 second(s)\n"))


class MergeTests(FixtureTest):
    def saw(self):
        with open(os.path.join(self.fixture.dir, "merge-saw.json"), encoding="utf-8") as handle:
            return json.load(handle)

    def test_merge_after_report(self):
        with open(os.path.join(self.fixture.seeds, "a.png"), "wb") as handle:
            handle.write(b"PNGDATA")
        out = self.fixture.out
        store = os.path.join(self.fixture.repo, STORE, "png-decode")
        for name, target, env, expected in (
            ("png-decode", "png-decode", {}, [os.path.join(out, "new"), os.path.join(store, "corpus"), os.path.join(out, "seeds")]),
            ("self-test", "self-test-crash", {}, [os.path.join(out, "new")]),
            ("merge fails", "png-decode", {"FAKE_MERGE_EXIT": "1"}, None),
        ):
            with self.subTest(name):
                self.fixture.forget("driver.log", "merge-saw.json")
                code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds, target=target, env=env)
                [campaign] = self.fixture.campaigns()
                [merge] = self.fixture.merges()
                report = self.fixture.report()
                saw = self.saw()
                self.assertTrue(saw["report"])
                self.assertEqual([], saw["corpus"])
                if expected is None:
                    self.assertEqual(2, code)
                    self.assertTrue(report["mergeError"])
                    self.assertIsNone(report["corpusOut"])
                    self.assertIsNotNone(report["ledger"])
                    continue
                self.assertEqual(0, code, stderr)
                self.assertEqual([campaign["argv"][0], f"--target_arg=run={target}", "-timeout=10", "-merge=1",
                                  os.path.join(out, "corpus"), *expected], merge["argv"])
                self.assertIsNone(report["mergeError"])
                self.assertEqual(2, report["corpusOut"])
                if target == "png-decode":
                    self.assertIsNotNone(saw["ledger"])
                    self.assertIsNotNone(report["ledger"])


class ProcessTests(FixtureTest):
    def pgid(self):
        with open(os.path.join(self.fixture.dir, "driver-pgid"), encoding="utf-8") as handle:
            pgid = int(handle.read())
        # Killing the test's own group would end the test run itself.
        self.assertNotEqual(os.getpgrp(), pgid, "the driver runs in the test's process group")
        self.addCleanup(self.kill, pgid)
        return pgid

    @staticmethod
    def kill(pgid):
        with contextlib.suppress(ProcessLookupError, PermissionError):
            os.killpg(pgid, signal.SIGKILL)

    def test_groups_and_cancellation(self):
        with self.subTest("a stray child of the driver"):
            code, _, stderr = self.fixture.run(env={"FAKE_DRIVER_CHILD": "1"})
            self.assertEqual(0, code, stderr)
            with self.assertRaises(ProcessLookupError):
                os.killpg(self.pgid(), 0)

        with self.subTest("SIGTERM during the campaign"):
            self.fixture.forget("driver-pgid", "driver-sleeping")
            environment = dict(os.environ, **self.fixture.environment({"FAKE_DRIVER_SLEEP": "60"}))
            environment.pop("FUZZ_RESOURCE_DIR", None)
            proc = subprocess.Popen([sys.executable, RUN, *self.fixture.argv()], env=environment,
                                    stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
            self.addCleanup(lambda: proc.poll() is None and proc.kill())
            deadline = time.monotonic() + 60
            while not os.path.exists(os.path.join(self.fixture.dir, "driver-sleeping")) and time.monotonic() < deadline:
                self.assertIsNone(proc.poll(), "run.py ended before the campaign slept")
                time.sleep(0.05)
            pgid = self.pgid()
            proc.send_signal(signal.SIGTERM)
            _, stderr = proc.communicate(timeout=30)
            self.assertEqual(2, proc.returncode, stderr)
            report = self.fixture.report()
            self.assertTrue(report["cancelled"])
            self.assertIsNone(report["ledger"])
            self.assertIsNone(report["harnessError"])
            with self.assertRaises(ProcessLookupError):
                os.killpg(pgid, 0)

        with self.subTest("the driver fails with no finding"):
            code, _, stderr = self.fixture.run(env={"FAKE_DRIVER_EXIT": "1", "FAKE_NO_DONE": "1"})
            self.assertEqual(2, code)
            report = self.fixture.report()
            self.assertEqual([], report["findings"])
            self.assertIsNone(report["ledger"])

        with self.subTest("a replay refusal stops every group"):
            self.fixture.forget("driver-pgid", "driver-sleeping")
            with open(os.path.join(self.fixture.dir, "replay.json"), "w", encoding="utf-8") as handle:
                json.dump({"crash-a": {"exit": 2}}, handle)
            code, _, stderr = self.fixture.run(env={"FAKE_DRIVER_CHILD": "1", "FAKE_FINDINGS": "crash-a"})
            self.assertEqual(2, code, stderr)
            self.assertIsNotNone(self.fixture.report()["harnessError"])
            with self.assertRaises(ProcessLookupError):
                os.killpg(self.pgid(), 0)


def jpeg_with_segment(marker, length):
    """A JFIF header, then a segment that declares the length."""
    app0 = b"\xff\xe0\x00\x10JFIF\x00\x01\x01\x00\x00\x01\x00\x01\x00\x00"
    return b"\xff\xd8" + app0 + bytes((0xFF, marker)) + length.to_bytes(2, "big") + bytes(16)


class AntivirusTests(unittest.TestCase):
    def test_the_shape_of_ms04_028(self):
        flags = load_run().antivirus_flags
        for marker in (0xFE, 0xE1, 0xE2, 0xED):
            for length in (0, 1):
                self.assertTrue(flags(jpeg_with_segment(marker, length)), (hex(marker), length))
            self.assertFalse(flags(jpeg_with_segment(marker, 2)), hex(marker))
        self.assertTrue(flags(b"\xff\xd8\xff\xed\x00\x00"))
        self.assertTrue(flags(b"\xff\xd8\xff\xff\xfe\x00\x01"))
        comment = b"\xff\xfe\x00\x00"
        self.assertTrue(flags(b"\xff\xd8" + bytes(16) + comment))
        self.assertTrue(flags(b"\xff\xd8\xff\xe0\x00\x02\xff\x00\x7f" + comment))
        self.assertFalse(flags(b"\xff\xd8" + bytes(17) + comment))
        self.assertFalse(flags(jpeg_with_segment(0xE0, 0)))
        self.assertFalse(flags(b"\xff\xd8\xff\xda\x00\x02\xff\xed\x00\x00"))
        self.assertFalse(flags(b"\x00" + jpeg_with_segment(0xED, 0)))
        self.assertFalse(flags(b""))

    def test_the_shape_of_cve_2017_11226(self):
        flags = load_run().antivirus_flags

        def codestream(width=64, origin=0, tile=64):
            sizes = (width, 64, origin, 0, tile, 64, 0, 0)
            return b"\xff\x4f\xff\x51\x00\x29\x00\x00" + b"".join(n.to_bytes(4, "big") for n in sizes) + bytes(8)

        jp2 = b"\x00\x00\x00\x0cjP  \r\n\x87\n"
        for flagged in (codestream(tile=1 << 31), codestream(origin=64), codestream(width=0)):
            self.assertTrue(flags(flagged))
            self.assertTrue(flags(jp2 + flagged))
        self.assertFalse(flags(codestream(tile=(1 << 31) - 1, origin=63)))
        self.assertFalse(flags(jp2 + codestream()))
        self.assertFalse(flags(jp2))
        self.assertFalse(flags(codestream()[:20]))

    def test_no_committed_asset_has_it(self):
        flags = load_run().antivirus_flags
        listed = subprocess.run(["git", "ls-files", "-z", "--", "tests/assets"], cwd=ROOT, capture_output=True, check=True)
        found, read = [], 0
        for name in filter(None, listed.stdout.decode().split("\0")):
            path = os.path.join(ROOT, name)
            if not os.path.isfile(path):
                continue
            with open(path, "rb") as handle:
                if handle.read(8)[:2] not in (b"\xff\xd8", b"\xff\x4f", b"\x00\x00"):
                    continue
                handle.seek(0)
                read += 1
                if flags(handle.read()):
                    found.append(name)
        self.assertGreater(read, 1000)
        self.assertEqual([], found, "antivirus software deletes these files; build their bytes in a test instead")


class TakeTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="fuzz-take-")
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.store = os.path.join(self.dir, "store")
        self.target = os.path.join(self.store, "png-decode")
        for part in ("corpus", "repros"):
            os.makedirs(os.path.join(self.target, part))
            open(os.path.join(self.target, part, ".gitkeep"), "w").close()
        with open(os.path.join(self.target, "corpus", "old"), "wb") as handle:
            handle.write(b"old")
        open(os.path.join(self.target, "campaigns.jsonl"), "w").close()

    def artifact(self, name, corpus_bytes=None, **changes):
        artifact = os.path.join(self.dir, name)
        os.makedirs(os.path.join(artifact, "findings"))
        with open(os.path.join(artifact, "findings", "crash-x"), "wb") as handle:
            handle.write(b"crash input")
        digest = hashlib.sha256(b"crash input").hexdigest()
        ledger = {"runId": name, "commit": "c" * 40, "codeHash": "d" * 64, "startedAt": "2026-11-28T00:00:00Z",
                  "seconds": 60.0, "workers": 1, "cpuSeconds": 60.0, "execs": 10, "featuresFinal": 5, "findings": 1,
                  "host": "cpu"}
        report = {"schemaVersion": 1, "target": "png-decode", "runId": name, "cancelled": False, "ledger": ledger,
                  "findings": [{"kind": "crash", "artifactKind": "crash", "file": "findings/crash-x", "sha256": digest,
                                "message": "m", "exceptionType": None, "stackTrace": None}]}
        report.update(changes)
        with open(os.path.join(artifact, "fuzz-report.json"), "w", encoding="utf-8") as handle:
            json.dump(report, handle)
        if corpus_bytes is not None:
            os.makedirs(os.path.join(artifact, "corpus"))
            with open(os.path.join(artifact, "corpus", "unit"), "wb") as handle:
                handle.write(b"u" * corpus_bytes)
        return artifact, report

    def take(self, *argv):
        stderr = io.StringIO()
        with contextlib.redirect_stderr(stderr), contextlib.redirect_stdout(io.StringIO()):
            code = load_run().main(["take", *argv, "--store", self.store])
        return code, stderr.getvalue()

    def ledger_text(self):
        with open(os.path.join(self.target, "campaigns.jsonl"), encoding="utf-8") as handle:
            return handle.read()

    def listing(self, part):
        return sorted(os.listdir(os.path.join(self.target, part)))

    def test_take(self):
        digest = hashlib.sha256(b"crash input").hexdigest()
        first, report = self.artifact("run-1", corpus_bytes=1024)
        with self.subTest("a ledger line, no --repros"):
            code, stderr = self.take(first)
            self.assertEqual(0, code, stderr)
            lines = self.ledger_text().splitlines()
            self.assertEqual(1, len(lines))
            self.assertEqual(report["ledger"], json.loads(lines[0]))
            self.assertEqual([".gitkeep"], self.listing("repros"))
            self.assertEqual([".gitkeep", "unit"], self.listing("corpus"))

        with self.subTest("the same runId again"):
            before = self.ledger_text()
            code, stderr = self.take(first)
            self.assertEqual(2, code)
            self.assertIn("run-1", stderr)
            self.assertEqual(before, self.ledger_text())

        for name, changes in (("cancelled", {"cancelled": True}), ("self-test", {"target": "self-test-crash"}),
                              ("no ledger", {"ledger": None})):
            with self.subTest(name):
                artifact, _ = self.artifact(f"refused-{name.replace(' ', '-')}", corpus_bytes=16, **changes)
                before, corpus = self.ledger_text(), self.listing("corpus")
                code, _ = self.take(artifact, "--repros")
                self.assertEqual(2, code)
                self.assertEqual(before, self.ledger_text())
                self.assertEqual([".gitkeep"], self.listing("repros"))
                self.assertEqual(corpus, self.listing("corpus"))

        with self.subTest("--repros, and a corpus over 8 MiB"):
            artifact, _ = self.artifact("run-2", corpus_bytes=8 * 1024 * 1024 + 1)
            code, stderr = self.take(artifact, "--repros")
            self.assertEqual(0, code, stderr)
            self.assertEqual(2, len(self.ledger_text().splitlines()))
            self.assertEqual([".gitkeep", f"crash-{digest[:12]}"], self.listing("repros"))
            with open(os.path.join(self.target, "repros", f"crash-{digest[:12]}"), "rb") as handle:
                self.assertEqual(b"crash input", handle.read())
            self.assertIn("8 MiB", stderr)
            with open(os.path.join(self.target, "corpus", "unit"), "rb") as handle:
                self.assertEqual(1024, len(handle.read()))

    def test_take_leaves_out_what_an_antivirus_deletes(self):
        flagged = jpeg_with_segment(0xED, 0)
        artifact, report = self.artifact("flagged", corpus_bytes=16)
        for part, name in (("corpus", "exploit"), ("findings", "crash-x")):
            with open(os.path.join(artifact, part, name), "wb") as handle:
                handle.write(flagged)
        code, stderr = self.take(artifact, "--repros")
        self.assertEqual(0, code, stderr)
        self.assertEqual([".gitkeep", "unit"], self.listing("corpus"))
        self.assertEqual([".gitkeep"], self.listing("repros"))
        self.assertIn("exploit", stderr)
        self.assertIn("findings/crash-x", stderr)
        self.assertEqual(report["ledger"], json.loads(self.ledger_text()))

    def test_take_refuses_paths_outside_the_artifact_and_store(self):
        outside = os.path.join(self.dir, "outside")
        with open(outside, "wb") as handle:
            handle.write(b"local file")
        cases = (("a target outside the store", {"target": "../store/png-decode"}),
                 ("a kind that is a path", {"findings": [{"kind": "../../x", "file": "findings/crash-x"}]}),
                 ("a file outside findings/", {"findings": [{"kind": "crash", "file": "../outside"}]}))
        for name, changes in cases:
            with self.subTest(name):
                artifact, _ = self.artifact(f"path-{len(name)}", corpus_bytes=16, **changes)
                before, corpus = self.ledger_text(), self.listing("corpus")
                code, stderr = self.take(artifact, "--repros")
                self.assertEqual(2, code, stderr)
                self.assertEqual(before, self.ledger_text())
                self.assertEqual([".gitkeep"], self.listing("repros"))
                self.assertEqual(corpus, self.listing("corpus"))
                self.assertEqual(["png-decode"], os.listdir(self.store))

        with self.subTest("a symlink in corpus/"):
            artifact, _ = self.artifact("linked", corpus_bytes=16)
            os.symlink(outside, os.path.join(artifact, "corpus", "link"))
            before, corpus = self.ledger_text(), self.listing("corpus")
            code, stderr = self.take(artifact)
            self.assertEqual(2, code, stderr)
            self.assertIn("link", stderr)
            self.assertEqual(before, self.ledger_text())
            self.assertEqual(corpus, self.listing("corpus"))



class RunAttemptTests(FixtureTest):
    setUp_take = TakeTests.setUp
    artifact = TakeTests.artifact
    take = TakeTests.take
    ledger_text = TakeTests.ledger_text
    listing = TakeTests.listing

    def setUp(self):
        super().setUp()
        self.setUp_take()

    def attempt_artifact(self, name, run_id, attempt):
        artifact, report = self.artifact(name)
        report["runId"] = report["ledger"]["runId"] = run_id
        report["ledger"]["runAttempt"] = attempt
        with open(os.path.join(artifact, "fuzz-report.json"), "w", encoding="utf-8") as handle:
            json.dump(report, handle)
        return artifact, report

    def test_report_and_ledger_carry_the_attempt(self):
        cases = (("2", {"GITHUB_RUN_ATTEMPT": "2"}, 2), ("unset", {}, None), ("0", {"GITHUB_RUN_ATTEMPT": "0"}, None),
                 ("-1", {"GITHUB_RUN_ATTEMPT": "-1"}, None), ("x", {"GITHUB_RUN_ATTEMPT": "x"}, None))
        for name, env, expected in cases:
            with self.subTest(name):
                code, _, stderr = self.fixture.run(env=env, clock=[1000.0, 1004.0, 1125.5])
                self.assertEqual(0, code, stderr)
                report = self.fixture.report()
                ledger = report["ledger"]
                self.assertIsNotNone(ledger)
                for record in (report, ledger):
                    self.assertEqual(expected, record["runAttempt"])
                    self.assertIs(type(expected), type(record["runAttempt"]))
                    keys = list(record)
                    self.assertEqual(keys.index("runId") + 1, keys.index("runAttempt"))

    def test_take_keys_on_run_id_and_attempt(self):
        campaigns = os.path.join(self.target, "campaigns.jsonl")
        with open(campaigns, "w", encoding="utf-8") as handle:
            handle.write(json.dumps({"runId": "r1", "commit": "c" * 40}) + "\n")

        artifact, report = self.attempt_artifact("r1-attempt-2", "r1", 2)
        code, stderr = self.take(artifact)
        self.assertEqual(0, code, stderr)
        self.assertIn(f"run.py: appended r1 attempt 2 to {campaigns}", stderr)
        self.assertEqual(report["ledger"], json.loads(self.ledger_text().splitlines()[-1]))

        artifact, report = self.attempt_artifact("r2-null", "r2", None)
        code, stderr = self.take(artifact)
        self.assertEqual(0, code, stderr)
        self.assertIn(f"run.py: appended r2 to {campaigns}", stderr)
        self.assertNotIn("attempt", stderr)
        self.assertEqual(report["ledger"], json.loads(self.ledger_text().splitlines()[-1]))

        for name, attempt in (("attempt 1", 1), ("null attempt", None)):
            with self.subTest(name):
                artifact, _ = self.attempt_artifact(f"r1-{name.replace(' ', '-')}", "r1", attempt)
                before = self.ledger_text()
                code, stderr = self.take(artifact)
                self.assertEqual(2, code, stderr)
                self.assertIn(f"runId r1 attempt 1 is already in {campaigns}", stderr)
                self.assertEqual(before, self.ledger_text())

    def test_take_refuses_an_invalid_attempt(self):
        for attempt, shown in ((0, "0"), (-1, "-1"), ("2", "'2'"), (True, "True"), (1.0, "1.0")):
            with self.subTest(shown):
                artifact, _ = self.attempt_artifact(f"invalid-{len(shown)}-{type(attempt).__name__}", "r9", attempt)
                before = self.ledger_text()
                code, stderr = self.take(artifact, "--repros")
                self.assertEqual(2, code, stderr)
                self.assertIn(f"runAttempt {shown} is not a positive integer", stderr)
                self.assertNotIn("Traceback", stderr)
                self.assertEqual(before, self.ledger_text())
                self.assertEqual([".gitkeep"], self.listing("repros"))

    def test_take_refuses_a_store_line_with_an_invalid_attempt(self):
        campaigns = os.path.join(self.target, "campaigns.jsonl")
        artifact, _ = self.attempt_artifact("r1-store", "r1", 1)
        for attempt, shown in (("1", "'1'"), ([1], "[1]"), (0, "0")):
            with self.subTest(shown):
                with open(campaigns, "w", encoding="utf-8") as handle:
                    handle.write(json.dumps({"runId": "r0"}) + "\n\n")
                    handle.write(json.dumps({"runId": "r1", "runAttempt": attempt}) + "\n")
                before = self.ledger_text()
                code, stderr = self.take(artifact)
                self.assertEqual(2, code, stderr)
                self.assertIn(f"{campaigns} line 3: runAttempt {shown} is not a positive integer", stderr)
                self.assertNotIn("Traceback", stderr)
                self.assertEqual(before, self.ledger_text())



class HarnessErrorReportTests(FixtureTest):
    setUp_take = TakeTests.setUp
    artifact = TakeTests.artifact
    take = TakeTests.take
    ledger_text = TakeTests.ledger_text
    listing = TakeTests.listing

    def setUp(self):
        super().setUp()
        self.setUp_take()

    def plan(self, plans):
        with open(os.path.join(self.fixture.dir, "replay.json"), "w", encoding="utf-8") as handle:
            json.dump(plans, handle)

    def test_replay_refusal_leaves_a_report(self):
        for name, second, message in (("refused", {"exit": 2}, "darkraise-fuzz replay refused"),
                                      ("no verdict", {"exit": 1, "noVerdict": True}, "exited 1 with no verdict line")):
            with self.subTest(name):
                self.plan({"crash-a": {"exit": 1, "kind": "overcap"}, "crash-b": second})
                code, _, stderr = self.fixture.run(env={"FAKE_FINDINGS": "crash-a,crash-b"})
                self.assertEqual(2, code, stderr)
                report = self.fixture.report()
                self.assertIsNotNone(report, stderr)
                self.assertIn("darkraise-fuzz replay", report["harnessError"])
                self.assertIn(message, report["harnessError"])
                self.assertIsNone(report["ledger"])
                for key in ("execs", "featuresFinal", "libFuzzerExit"):
                    self.assertIsNotNone(report[key], key)
                self.assertEqual(["findings/crash-a"], [finding["file"] for finding in report["findings"]])

    def test_unexpected_errors_and_early_failures_leave_a_report(self):
        with self.subTest("a verdict line without kind"):
            self.plan({"crash-a": {"exit": 1, "dropKind": True}})
            code, _, stderr = self.fixture.run(env={"FAKE_FINDINGS": "crash-a"})
            self.assertEqual(2, code, stderr)
            report = self.fixture.report()
            self.assertIsNotNone(report, stderr)
            self.assertTrue(report["harnessError"].startswith("KeyError("), report["harnessError"])
            self.assertIsNone(report["ledger"])

        with self.subTest("the driver build fails"):
            code, _, stderr = self.fixture.run(env={"FAKE_CLANG_EXIT": "1"})
            self.assertEqual(2, code, stderr)
            report = self.fixture.report()
            self.assertIsNotNone(report, stderr)
            self.assertIn("driver build failed", report["harnessError"])
            self.assertIsNone(report["runId"])

    def test_a_late_error_keeps_the_ledger_line(self):
        def failing_merge(run):
            return {"merge": mock.Mock(side_effect=run.HarnessError("cannot start the merge"))}

        code, _, stderr = self.fixture.run(clock=[1000.0, 1004.0, 1125.5], patch=failing_merge)
        self.assertEqual(2, code, stderr)
        self.assertIn("cannot start the merge", stderr)
        report = self.fixture.report()
        self.assertEqual("cannot start the merge", report["harnessError"])
        self.assertIsNotNone(report["ledger"])
        os.makedirs(os.path.join(self.fixture.out, "findings"), exist_ok=True)
        code, stderr = self.take(self.fixture.out)
        self.assertEqual(0, code, stderr)
        self.assertEqual(report["ledger"], json.loads(self.ledger_text().splitlines()[-1]))

    def test_take_refuses_a_harness_error_report(self):
        for name, changes, message in (
            ("harnessError set", {"ledger": None, "harnessError": "boom"},
             "the report has no ledger line (harness error: boom)"),
            ("no harnessError key", {"ledger": None}, "the report has no ledger line"),
        ):
            with self.subTest(name):
                artifact, _ = self.artifact(f"harness-{len(changes)}", corpus_bytes=16, **changes)
                before = self.ledger_text()
                code, stderr = self.take(artifact, "--repros")
                self.assertEqual(2, code, stderr)
                self.assertIn(message, stderr)
                if "harnessError" not in changes:
                    self.assertNotIn("harness error", stderr)
                self.assertEqual(before, self.ledger_text())
                self.assertEqual([".gitkeep"], self.listing("repros"))

    def test_handler_write_failure_keeps_the_original_error(self):
        def failing(run):
            return {"build_driver": mock.Mock(side_effect=run.HarnessError("first")),
                    "write_report": mock.Mock(side_effect=OSError("disk full"))}

        code, _, stderr = self.fixture.run(patch=failing)
        self.assertEqual(2, code, stderr)
        self.assertIn("run.py: cannot write the report: disk full", stderr)
        self.assertIn("run.py: first", stderr)

    def test_handler_stops_a_group_still_running(self):
        # main does not stop groups on a HarnessError, so only the campaign handler can stop this one.
        started = []

        def leaves_a_group(run):
            def build_driver(work):
                started.append(run.start(["sleep", "60"]))
                raise run.HarnessError("left running")

            return {"build_driver": build_driver}

        code, _, stderr = self.fixture.run(patch=leaves_a_group)
        self.assertEqual(2, code, stderr)
        self.addCleanup(ProcessTests.kill, started[0].pid)
        self.assertEqual("left running", self.fixture.report()["harnessError"])
        with self.assertRaises(ProcessLookupError):
            os.killpg(started[0].pid, 0)


if __name__ == "__main__":
    unittest.main()
