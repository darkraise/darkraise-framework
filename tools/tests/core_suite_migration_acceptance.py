"""Acceptance QA tests for the core suite migration (spec 2026-12-02-core-suite-migration-design.md).

Kept out of `tools/tests/test_*.py` on purpose: CI's "Tool tests" step discovers `test_*.py`, and a host-driven test here
needs the Release builds and the memory cap. Run: python3 -m unittest tools/tests/core_suite_migration_acceptance.py -v
Host-driven tests (A1, A2, A3, A6, A8, A11) need the Release builds of tests/Darkraise.Core.Tests and
tests/Darkraise.Tests and skip when ACCEPT_HOSTS is not set to 1.
"""

import difflib
import json
import os
import re
import shutil
import subprocess
import tempfile
import time
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BASE = "4fd027d7d"
# The migration's last commit: a moved file edited after it (a later fix) is not the migration's edit.
MIGRATED = "2a6771a2501706051766ba2fc1e2c90769d390db"
HOST = "tests/Darkraise.Core.Tests"
ORIGIN = "tests/Darkraise.Tests"
HOSTS = os.environ.get("ACCEPT_HOSTS") == "1"
CAP = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--"]
CORE_BIN = f"{ROOT}/{HOST}/bin/Release/net10.0/darkraise-core-tests"
XUNIT_BIN = f"{ROOT}/{ORIGIN}/bin/Release/net10.0/Darkraise.Tests"


def git(*args):
    return subprocess.run(
        ["git", *args], cwd=ROOT, capture_output=True, encoding="utf-8", errors="replace", timeout=120, check=True
    ).stdout


def read(path):
    with open(os.path.join(ROOT, path), encoding="utf-8") as handle:
        return handle.read()


def ls_files(prefix):
    return [name for name in git("ls-files", "-z", "--", prefix).split("\0") if name]


# The migration's own snapshot: later epics add and remove files in both projects, which are not the migration's.
def ls_migrated(prefix):
    return [name for name in git("ls-tree", "-r", "-z", "--name-only", MIGRATED, "--", prefix).split("\0") if name]


def read_migrated(path):
    return git("show", f"{MIGRATED}:{path}")


# The suppressions the migration's NoWarn clause rules out: trim, AOT, reliability analysis and obsolete-platform ids. A
# pragma or a SuppressMessage of another rule (CS0618 on an API obsolete by design) is not one. A pragma with no id
# disables every warning, these included.
FAMILIES = r"\b(?:IL\d{4}|AOT\d+|CA2\d{3}|SYSLIB\d+)\b"
SUPPRESSION = re.compile(
    rf"#pragma warning (?:disable|restore)(?:[ \t]*(?:$|//)|[^\n/]*{FAMILIES})"
    rf"|(?:Unconditional)?SuppressMessage(?:Attribute)?\s*\([^)]*(?:\"(?:Trimming|AOT)\"|{FAMILIES})"
    r"|<NoWarn>[^<]*\b(IL\d{4}|AOT\d+|CA2\d{3}|SYSLIB\d+)|TrimmerSingleWarn|<ILLinkTreatWarningsAsErrors>\s*false"
    r"|TrimmerRootAssembly|IlcTrimMetadata|NoWarn=.*IL\d{4}",
    re.MULTILINE,
)


def mem_available_kb():
    with open("/proc/meminfo") as handle:
        for line in handle:
            if line.startswith("MemAvailable:"):
                return int(line.split()[1])
    return 0


def other_hosts_running():
    listing = subprocess.run(["ps", "-eo", "args"], capture_output=True, text=True).stdout
    return [
        line
        for line in listing.splitlines()
        if re.search(r"Darkraise\.Tests |darkraise-core-tests |tools/test\.sh", line)
        and "ps -eo" not in line
        and "core_suite_migration_acceptance" not in line
    ]


def wait_for_quiet(limit=900):
    deadline = time.time() + limit
    while time.time() < deadline:
        if not other_hosts_running() and mem_available_kb() >= 7_500_000:
            return
        time.sleep(15)
    raise unittest.SkipTest("host busy or memory below 7.5 GB for the whole wait")


def run_host(args, timeout=900, cwd=None):
    wait_for_quiet()
    return subprocess.run(
        [*CAP, "timeout", str(timeout), *args],
        cwd=cwd or ROOT,
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout + 60,
    )


def listing_ids(output):
    return [line.strip() for line in output.splitlines() if re.match(r"^\s*Darkraise\.", line)]


def baseline():
    return [line for line in read(f"{HOST}/migration-baseline.txt").splitlines() if line.strip()]


def kept():
    """Pairs (baseline id, id where the xUnit host lists it)."""
    pairs = []
    for line in read(f"{HOST}/migration-kept-on-xunit.txt").splitlines():
        if not line.strip():
            continue
        old, _, new = line.partition(" -> ")
        pairs.append((old.strip(), (new or old).strip()))
    return pairs


class A4_TheXunitProjectKeepsOnlyWhatTheSpecNames(unittest.TestCase):
    MOVED_AREAS = [
        "Games/SpaceRanger", "Git", "Jobs", "Net", "Settings", "DependencyInjection", "Mailing", "Crawling", "Mvvm",
        "Telegram", "Configurations", "Extensions", "Logging", "Business", "Serialization",
    ]  # fmt: skip

    def files(self):
        return [name[len(ORIGIN) + 1 :] for name in ls_migrated(ORIGIN)]

    def test_A4_moved_areas_are_gone_from_the_xunit_project(self):
        left = [
            f
            for f in self.files()
            if any(f.startswith(area + "/") for area in self.MOVED_AREAS)
            and f != "Games/SpaceRanger/Quests/QuestModelCopyTests.cs"
        ]
        self.assertEqual([], left)

    def test_A4_questmodelcopy_exception_only_when_the_fallback_was_taken(self):
        stays = "Games/SpaceRanger/Quests/QuestModelCopyTests.cs" in self.files()
        in_host = f"{HOST}/Games/SpaceRanger/Quests/QuestModelCopyTests.cs" in ls_migrated(HOST)
        self.assertNotEqual(stays, in_host, "the file must be on exactly one host")
        ids = [old for old, _ in kept() if "QuestModelCopyTests" in old]
        self.assertEqual(stays, bool(ids), "the kept-on-xunit file lists its ids exactly when the file stays")

    def test_A4_documents_holds_only_the_epub_namespace_test(self):
        self.assertEqual(["Documents/Epub/EpubNamespaceTests.cs"], [f for f in self.files() if f.startswith("Documents/")])

    def test_A4_portability_holds_only_four_files(self):
        self.assertEqual(
            sorted(
                f"Portability/{n}"
                for n in ("CorePortabilityTests.cs", "CoreAotGuardTests.cs", "TimingTraitTests.cs", "ReflectionFallbackTests.cs")
            ),
            sorted(f for f in self.files() if f.startswith("Portability/")),
        )

    def test_A4_root_files_are_the_four_named(self):
        root = [f for f in self.files() if "/" not in f and f.endswith(".cs")]
        self.assertEqual(
            sorted(
                [
                    "ManualClockGuardTests.cs",
                    "register-sweep-2.acceptance.cs",
                    "testing-framework.acceptance.cs",
                    "testing-platform-tooling.acceptance.cs",
                ]
            ),
            sorted(root),
        )

    def test_A4_a_test_that_checks_it_stays_in_the_suite(self):
        names = [f for f in self.files() if f.endswith(".cs")]
        guards = [
            f for f in names if "ManualClockGuardTests.cs" in (text := read_migrated(f"{ORIGIN}/{f}")) and "Serialization" in text
        ]
        self.assertTrue(guards, "no xUnit test names both the root files and the moved folders")


class A7_MovedFilesDifferOnlyByTheNamedEdits(unittest.TestCase):
    XUNIT_USINGS = ("using Xunit;", "using Xunit.Sdk;")

    @classmethod
    def setUpClass(cls):
        cls.moves = []
        for line in git("diff", "-M30%", "--name-status", BASE, MIGRATED, "--", "tests").splitlines():
            parts = line.split("\t")
            if parts[0].startswith("R") and parts[2].startswith(HOST + "/") and parts[1].startswith(ORIGIN + "/"):
                cls.moves.append((parts[1], parts[2]))
        cls.cs_moves = [m for m in cls.moves if m[1].endswith(".cs")]

    @staticmethod
    def diff_lines(old_path, new_path):
        old = git("show", f"{BASE}:{old_path}").splitlines()
        new = git("show", f"{MIGRATED}:{new_path}").splitlines()
        removed, added = [], []
        for line in difflib.unified_diff(old, new, lineterm="", n=0):
            if line.startswith(("---", "+++", "@@")):
                continue
            (removed if line[0] == "-" else added).append(line[1:].strip())
        return [r for r in removed if r not in A7_MovedFilesDifferOnlyByTheNamedEdits.XUNIT_USINGS], added

    def test_A7_every_baseline_file_was_moved_with_history(self):
        self.assertGreater(len({i.split("[")[0].rsplit(".", 1)[0] for i in baseline()}), 200)
        self.assertGreater(len(self.cs_moves), 240)
        by_origin = {old for old, _ in self.moves}
        at_end = set(ls_migrated(ORIGIN))
        gone = [
            f
            for f in git("ls-tree", "-r", "--name-only", BASE, "--", ORIGIN).splitlines()
            if f.endswith(".cs")
            and f not in by_origin
            and f not in at_end
            and not f.endswith("Portability/TimingTraitTests.cs")
        ]
        self.assertEqual([], gone, "a deleted xUnit file was not moved as a rename")

    def test_A7_no_moved_file_contains_the_text_xunit(self):
        offenders = [new for _, new in self.cs_moves if "Xunit" in read_migrated(new)]
        self.assertEqual([], offenders)

    def test_A7_most_moved_files_differ_only_by_the_xunit_usings(self):
        edited = {}
        for old, new in self.cs_moves:
            removed, added = self.diff_lines(old, new)
            if removed or added:
                edited[new] = (removed, added)
        self.assertLessEqual(len(edited), 20, sorted(edited))
        # Everything outside the areas the spec names for JSON, fallback, Quest, exception and clock edits is untouched.
        allowed_areas = ("Settings/", "Configurations/", "Jobs/", "Net/Http/", "Extensions/", "Serialization/", "Games/SpaceRanger/", "ManualClockTests.cs")
        stray = [n for n in edited if not any(a in n for a in allowed_areas)]
        self.assertEqual([], stray)

    def test_A7_no_assertion_is_added_or_changed_in_a_moved_file_except_the_named_ones(self):
        fallback_hosts = git("show", f"{MIGRATED}:{ORIGIN}/Portability/ReflectionFallbackTests.cs") + git(
            "show", f"{MIGRATED}:{ORIGIN}/ManualClockGuardTests.cs"
        )
        problems = []
        for old, new in self.cs_moves:
            removed, added = self.diff_lines(old, new)
            for line in removed:
                if "Assert." in line and line not in fallback_hosts and not new.endswith("QmConversionTests.cs"):
                    problems.append(f"{new}: assertion removed and not in a fallback file: {line}")
            for line in added:
                if re.search(r"Assert\.|\[Fact|\[Theory|\[InlineData", line) and not new.endswith("QmConversionTests.cs"):
                    problems.append(f"{new}: line added: {line}")
        self.assertEqual([], problems)

    # Amendment A10 of Task 10 replaced decision 6's line: writing a .qm header throws, so both documents are written
    # under the QMM v7 header, and the header itself is compared on its own.
    def test_A7_amended_decision_6_is_the_only_change_to_qmconversion(self):
        path = f"{HOST}/Games/SpaceRanger/Quests/QmConversionTests.cs"
        removed, added = self.diff_lines(f"{ORIGIN}/Games/SpaceRanger/Quests/QmConversionTests.cs", path)
        self.assertEqual(["Assert.Equivalent(Load(), qm, strict: true);"], removed)
        self.assertEqual(
            [
                "static byte[] Written(QuestDocument doc)",
                "{",
                "uint header = doc.Header;",
                "doc.Header = QmmHeaders.V7;",
                "try",
                "{",
                "return QuestWriter.Write(doc);",
                "}",
                "finally",
                "{",
                "doc.Header = header;",
                "}",
                "}",
                "Assert.Equal(Load().Header, qm.Header);",
                "Assert.Equal(Written(Load()), Written(qm));",
            ],
            added,
        )

    def test_A7_exception_type_is_the_only_change_in_the_two_spaceranger_files(self):
        for name in ("ScriptSchemaCorpusTests.cs", "Quests/Player/UpstreamPlayer.cs"):
            removed, added = self.diff_lines(f"{ORIGIN}/Games/SpaceRanger/{name}", f"{HOST}/Games/SpaceRanger/{name}")
            self.assertEqual(1, len(removed), name)
            self.assertEqual(1, len(added), name)
            self.assertIn("XunitException", removed[0])
            self.assertIn("AssertionFailedException", added[0])
            self.assertEqual(removed[0].replace("Xunit.Sdk.XunitException", "AssertionFailedException").replace("XunitException", "AssertionFailedException"), added[0])

    def test_A7_json_edits_add_only_resolver_context_or_accessibility_lines(self):
        pattern = re.compile(
            r"Json|TypeInfoResolver|AddSettings\(o =>|o\.FilePath = |^[\s{}()\];,]*$|^using System\.Text\.Json|SettingsStore\(|SettingsOptions|JobsOptions|^internal (sealed )?(class|enum)|"
            r"^var (store|reloaded|prefs)|^\.(Section|Settings)|^(Store|logger|marshal|FilePath|UserFolderName|Marshal|MaxRetries|JobTimeout)\b|"
            r"RestClient\(|NamedBody|^public string Name|^\)|Section<Prefs>|^\.Settings;|Name = "
        )
        problems = []
        for old, new in self.cs_moves:
            if not any(a in new for a in ("Settings/", "Configurations/", "Jobs/", "Net/Http/")):
                continue
            _, added = self.diff_lines(old, new)
            problems += [f"{new}: {line}" for line in added if not pattern.search(line)]
        self.assertEqual([], problems)


class A9_CiFrameworkSteps(unittest.TestCase):
    def host_commands(self):
        commands = []
        for name in ("portable-tests.yml", "ci.yml"):
            text = read(f".github/workflows/{name}")
            for step in re.split(r"\n      - ", text):
                if re.search(r"darkraise-core-tests|Darkraise\.Core\.Tests\.csproj|core-tests-\$\{\{ matrix\.rid", step) and "--minimum-expected-tests" in step:
                    title = step.split("\n", 1)[0]
                    commands.append((name, title, " ".join(step.split())))
        return commands

    def test_A9_every_framework_host_step_excludes_timing_and_shares_one_minimum(self):
        steps = [c for c in self.host_commands() if "--list-tests" not in c[2].split("--minimum-expected-tests")[0][-60:]]
        self.assertGreaterEqual(len(steps), 5, [s[1] for s in steps])  # JIT, native, coverage, macOS JIT, aot legs
        for name, title, command in steps:
            self.assertIn("--not-trait Category=Timing", command, f"{name}: {title}")
        minimums = {m for _, _, c in steps for m in re.findall(r"--minimum-expected-tests (\d+)", c)}
        self.assertEqual(1, len(minimums), minimums)
        self.assertNotIn("959", minimums)

    def test_A9_windows_core_run_still_excludes_timing(self):
        text = read(".github/workflows/ci.yml") + read(".github/workflows/portable-tests.yml")
        self.assertRegex(text, r"tools/test\.sh --project core[^\n]*--exclude-trait Category=Timing")

    def test_A9_no_959_remains_in_a_workflow(self):
        self.assertNotRegex(read(".github/workflows/ci.yml") + read(".github/workflows/portable-tests.yml"), r"\b959\b")

    def test_A9_tool_tests_step_passes(self):
        step = re.search(r"- name: Tool tests\n\s+run: (.+)", read(".github/workflows/portable-tests.yml")).group(1)
        self.assertEqual("python3 -m unittest discover -s tools/tests -v", step)
        # CI runs the step after removing the image's .NET, so the tool tests that need dotnet skip; with dotnet on
        # PATH they build the core and the step overruns its limit.
        # A folder holding dotnet (often /usr/bin) is replaced by a copy of its links without it.
        env = {k: v for k, v in os.environ.items() if k != "DOTNET_ROOT"}
        path = []
        for folder in env.get("PATH", "").split(os.pathsep):
            if not os.access(os.path.join(folder, "dotnet"), os.X_OK):
                path.append(folder)
                continue
            shadow = tempfile.mkdtemp(prefix="qa-a9-path-")
            self.addCleanup(shutil.rmtree, shadow, True)
            for name in os.listdir(folder):
                if name != "dotnet":
                    os.symlink(os.path.join(folder, name), os.path.join(shadow, name))
            path.append(shadow)
        env["PATH"] = os.pathsep.join(path)
        self.assertIsNone(shutil.which("dotnet", path=env["PATH"]))
        done = subprocess.run(
            ["timeout", "900", "python3", "-m", "unittest", "discover", "-s", "tools/tests"],
            cwd=ROOT,
            env=env,
            capture_output=True,
            encoding="utf-8",
            errors="replace",
            timeout=960,
        )
        self.assertEqual(0, done.returncode, done.stderr[-3000:])


class A3_NoSuppressionInTheHost(unittest.TestCase):
    def test_A3_host_has_no_suppression(self):
        offenders = []
        for name in ls_files(HOST):
            if name.endswith((".cs", ".csproj", ".props", ".targets")):
                if SUPPRESSION.search(read(name)):
                    offenders.append(name)
        self.assertEqual([], offenders)

    def test_A3_the_guard_refuses_trim_aot_and_analysis_suppressions(self):
        for text in (
            "#pragma warning disable IL2026",
            '[UnconditionalSuppressMessage("Trimming", "IL2026")]',
            '[SuppressMessage("Reliability", "CA2000")]',
            "#pragma warning disable SYSLIB0011",
        ):
            self.assertRegex(text, SUPPRESSION)
        self.assertNotRegex("#pragma warning disable CS0618", SUPPRESSION)

    @unittest.skipUnless(HOSTS, "set ACCEPT_HOSTS=1")
    def test_A3_publish_linux_x64_has_no_trim_or_aot_warning(self):
        out = tempfile.mkdtemp(prefix="aot-a3-")
        try:
            done = run_host(
                ["dotnet", "publish", f"{HOST}/Darkraise.Core.Tests.csproj", "-c", "Release", "-r", "linux-x64", "-o", out, "-m:2", "--disable-build-servers"],
                timeout=1500,
            )
            text = done.stdout + done.stderr
            self.assertEqual(0, done.returncode, text[-3000:])
            self.assertNotRegex(text, r"warning (IL\d{4}|CS8\d{3}.*AOT|NETSDK.*AOT)")
            self.assertEqual([], re.findall(r"^.*\bwarning\b.*$", text, re.M)[:5])
        finally:
            shutil.rmtree(out, ignore_errors=True)


def row_stripped(test_id):
    return re.sub(r"\[\d+\]$", "", test_id)


def core_uids(extra=()):
    done = run_host([CORE_BIN, *extra, "--list-tests", "json"], timeout=300)
    assert done.returncode == 0, done.stderr[-2000:]
    return [t["uid"] for t in json.loads(done.stdout)["tests"]]


@unittest.skipUnless(HOSTS, "set ACCEPT_HOSTS=1")
class HostListings(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.core = set(core_uids())
        xunit = run_host([XUNIT_BIN, "--no-ansi", "--list-tests"], timeout=600)
        assert xunit.returncode == 0, xunit.stderr[-2000:]
        cls.xunit = {line.strip().split("(")[0] for line in xunit.stdout.splitlines() if line.strip()}

    def test_A1_every_baseline_id_not_kept_is_listed_by_the_framework_host(self):
        kept_old = {old for old, _ in kept()}
        missing = [i for i in baseline() if i not in kept_old and i not in self.core]
        self.assertEqual([], missing[:20], f"{len(missing)} missing")

    def test_A1_every_kept_id_is_listed_by_the_xunit_host(self):
        missing = [new for _, new in kept() if row_stripped(new) not in self.xunit]
        self.assertEqual([], missing[:20], f"{len(missing)} missing")

    def test_A11_no_baseline_id_is_listed_by_neither_host(self):
        kept_map = dict(kept())
        lost = [
            i
            for i in baseline()
            if (i not in self.core if i not in kept_map else row_stripped(kept_map[i]) not in self.xunit)
        ]
        self.assertEqual([], lost[:20], f"{len(lost)} lost")

    def test_A11_the_xunit_host_lists_no_moved_id(self):
        kept_old = {old for old, _ in kept()}
        still = [i for i in baseline() if i not in kept_old and row_stripped(i) in self.xunit]
        self.assertEqual([], still[:20], f"{len(still)} still on xUnit")

    def test_A11_the_framework_host_lists_no_id_the_baseline_does_not_know(self):
        known = set(baseline()) | {n for _, n in kept()} | set(read("tests/Darkraise.Tests/testing-platform-tooling.core-tests-baseline.txt").split())
        extra = sorted(u for u in self.core if u not in known)
        # new framework-only cases (the timing guard, the baseline guard) are allowed; a moved-area id is not.
        stray = [u for u in extra if not u.startswith("Darkraise.Tests.Portability.")]
        self.assertEqual([], stray[:20], f"{len(stray)} unknown ids")

    def test_A6_the_framework_host_marks_the_moved_flakes_as_timing(self):
        timing = set(core_uids(["--trait", "Category=Timing"]))
        source = git("show", f"{BASE}:{ORIGIN}/Portability/TimingTraitTests.cs")
        wanted = re.findall(r"typeof\((\w+)\),\s*nameof\(\s*\w+\.(\w+)", source)
        self.assertEqual(8, len(wanted))
        moved = [(t, m) for t, m in wanted if t != "TileJobsTests"]
        self.assertEqual(7, len(moved))
        for cls, method in moved:
            self.assertTrue([u for u in timing if re.search(rf"\.{cls}\.{method}(\[\d+\])?$", u)], f"{cls}.{method} lacks Category=Timing")


if __name__ == "__main__":
    unittest.main()
