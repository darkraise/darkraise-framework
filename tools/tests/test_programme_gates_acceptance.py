"""Acceptance tests A1 to A17 and A19 of the programme-gates spec, written from the spec's statements.

A18 is a demo statement and is not tested here. Expected outcomes are literals, or are computed from the test's own
input; the scripts are driven only through their command lines, with temporary git repositories (gate 12) and a
temporary repository holding a fake tools/ci-dispatch.sh (gate 13). The real gh, the real dispatch script, dotnet and
the network are never called.

A1, A2, A10 and A19 read the real repository at the epic's last commit, EPIC_HEAD; they skip when it is absent.
Run: python3 -m unittest discover -s tools/tests -p 'test_programme_gates_acceptance.py' -v
"""

import copy
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
RATCHET = os.path.join(ROOT, "tools", "gates", "ratchet_held.py")
SCENE_BUDGETS = os.path.join(ROOT, "tools", "gates", "scene_budgets.py")

# The merge of the CI-for-scenes epic that this epic's branch is cut from, and the epic's last commit.
EPIC_BASE = "5bc2c8263"
EPIC_HEAD = "b0cbcf375f9926743431899c60da923a04a5643e"

NATIVE_PATH = "tests/Darkraise.Tests/Portability/win32ui-native-references.json"
BUDGETS_PATH = "tests/Darkraise.Win32UI.Scenes/budgets.json"
RULINGS_PATH = "tools/gates/ratchet-rulings.txt"
RULES_DIR = "tests/Darkraise.Tests/Portability"
COUNTING_FILES = (
    f"{RULES_DIR}/Win32UINativeReferences.cs",
    f"{RULES_DIR}/Win32UINativeReferenceTests.cs",
    f"{RULES_DIR}/NativeReferenceBaseline.cs",
)
RULINGS_HEADER = "# owner rulings\n"
TIMEOUT = 120

GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "qa",
    "GIT_AUTHOR_EMAIL": "qa@example.invalid",
    "GIT_COMMITTER_NAME": "qa",
    "GIT_COMMITTER_EMAIL": "qa@example.invalid",
}


def clean_env(**extra):
    env = {k: v for k, v in os.environ.items() if k not in ("GATES_BASE", "CI_DISPATCH_BRANCH")}
    env.update(GIT_ENV)
    env.update(extra)
    return env


def git(cwd, *args, check=True):
    result = subprocess.run(
        ["git", *args], cwd=cwd, capture_output=True, text=True, env=clean_env(), timeout=TIMEOUT
    )
    if check and result.returncode != 0:
        raise AssertionError(f"git {' '.join(args)} failed: {result.stderr}")
    return result


def epic_commits_present():
    return all(
        subprocess.run(
            ["git", "cat-file", "-e", f"{commit}^{{commit}}"], cwd=ROOT, capture_output=True, timeout=TIMEOUT
        ).returncode
        == 0
        for commit in (EPIC_BASE, EPIC_HEAD)
    )


def git_show(revision, path):
    result = subprocess.run(
        ["git", "show", f"{revision}:{path}"], cwd=ROOT, capture_output=True, text=True, timeout=TIMEOUT
    )
    return result.stdout if result.returncode == 0 else None


# ---------------------------------------------------------------- gates.md reading


def normalise(text):
    return re.sub(r"\s+", " ", text).strip()


def parse_gates(text):
    """Returns (header text, list of (number, title, fields)) for a gates.md."""
    parts = re.split(r"(?m)^## (\d+)\. (.*)$", text)
    header = parts[0]
    gates = []
    for i in range(1, len(parts), 3):
        number, title, body = int(parts[i]), parts[i + 1].strip(), parts[i + 2]
        fields = {}
        key = None
        for line in body.splitlines():
            m = re.match(r"^([A-Za-z-]+): ?(.*)$", line)
            if m:
                key = m.group(1)
                fields.setdefault(key, [])
                fields[key].append(m.group(2))
            elif key is not None and line.startswith("  "):
                fields[key].append(line.strip())
            elif not line.strip():
                key = None
        gates.append((number, title, {k: normalise(" ".join(v)) for k, v in fields.items()}))
    return header, gates


GATE_TITLES = [
    "Branch contains master",
    "No new project",
    "Conformance pending marks",
    "Fuzz floor",
    "Push run green",
    "Full corpus",
    "Untrusted-input contract",
    "Documentation",
    "Data review",
    "NativeAOT matrix",
    "Start gate",
    "Ratchet held",
    "Scene budgets",
]

GATE13_APPLIES = (
    "changes under `src/Darkraise.Win32UI/` outside `src/Darkraise.Win32UI/Imaging/`, under `src/Darkraise/` "
    "outside `src/Darkraise/Imaging/` and `src/Darkraise/Data/`, under `src/Darkraise.Win32UI.Generators/`, "
    "`tests/Darkraise.Win32UI.Scenes/` or `tools/scenes/`, and to `tools/scenes.sh`, `.github/workflows/ci.yml`, "
    "`Directory.Build.props`, `tests/Directory.Build.props` or `global.json`"
)


@unittest.skipUnless(epic_commits_present(), "the epic's commits are not in this repository")
class GatesManifestAcceptance(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        text = git_show(EPIC_HEAD, "docs/dforge/gates.md")
        assert text is not None, "docs/dforge/gates.md is not tracked at the epic's last commit"
        cls.header, cls.gates = parse_gates(text)
        cls.by_number = {n: (t, f) for n, t, f in cls.gates}
        before = git_show(EPIC_BASE, "docs/dforge/gates.md")
        assert before is not None, "docs/dforge/gates.md is not tracked at the epic's base"
        cls.before_gates = {n: (t, f) for n, t, f in parse_gates(before)[1]}

    def test_a1_gates_1_to_13_in_order_with_the_two_new_gates_declared(self):
        self.assertEqual([n for n, _, _ in self.gates], list(range(1, 14)))
        self.assertEqual([t for _, t, _ in self.gates], GATE_TITLES)
        for number in range(1, 12):
            title, fields = self.by_number[number]
            before_title, before_fields = self.before_gates[number]
            self.assertEqual(title, before_title, f"gate {number} title")
            self.assertEqual(fields["Command"], before_fields["Command"], f"gate {number} Command")
        title, fields = self.by_number[12]
        self.assertEqual(fields["Command"], "`python3 tools/gates/ratchet_held.py`")
        self.assertEqual(fields["Applies"], "always")
        self.assertEqual(fields["Evidence"], "output")
        title, fields = self.by_number[13]
        self.assertEqual(fields["Command"], "`python3 tools/gates/scene_budgets.py`")
        self.assertEqual(fields["Evidence"], "output")
        self.assertEqual(fields["Applies"], GATE13_APPLIES)
        self.assertNotIn("Known-flaky", fields)

    def test_a1_gate_13_section_has_no_known_flaky_line(self):
        text = git_show(EPIC_HEAD, "docs/dforge/gates.md")
        section = re.split(r"(?m)^## 13\. ", text)[1]
        self.assertIsNone(re.search(r"(?m)^\s*Known-flaky:", section))

    def test_a2_header_and_gate_5_name_the_new_gates_and_paths(self):
        header = normalise(self.header)
        self.assertIn("Gates 5, 6 and 13 are evaluated on a pushed `feat/**` branch", header)
        applies = self.by_number[5][1]["Applies"]
        self.assertIn("`src/Darkraise.Win32UI/`", applies)
        self.assertIn("`src/Darkraise.Win32UI.Generators/`", applies)
        why = self.by_number[5][1]["Why"]
        self.assertIn("native-reference ratchet test", why)
        self.assertIn("(framework R5)", why)
        self.assertIn("scenes job", why)
        self.assertIn("(framework R7)", why)


# ---------------------------------------------------------------- gate 12 fixtures

ABSENT = object()
KEEP = object()


def native_doc(files, **extra):
    doc = {"schemaVersion": 1, "files": files}
    doc.update(extra)
    return doc


def budget_doc(machines, **extra):
    doc = {"schema": 1, "machines": machines}
    doc.update(extra)
    return doc


BASE_FILES = {"a.cs": {"pinvoke": 3, "constant": 2}, "b.cs": {"pinvoke": 1}}  # pinvoke 4, constant 2
BASE_MACHINE = {
    "goals": {"s1": {"frame": 16.7}},
    "processors": {"P": {"lines": [1], "ceilings": {"s1": {"frame": 10}}}},
    "fallback": {"ceilings": {"s1": {"frame": 12}}},
}


def base_files():
    return copy.deepcopy(BASE_FILES)


def base_machines():
    return {"m": copy.deepcopy(BASE_MACHINE)}


def ceiling_line(machine, set_name, scene, counter, older, newer):
    return f'raised: ceiling {machine} "{set_name}" {scene} {counter} {older} -> {newer}'


class Repo:
    def __init__(self, root, branch="master"):
        self.path = root
        git(root, "init", "-q", "-b", branch)
        git(root, "config", "commit.gpgsign", "false")
        self.shas = []

    def write(self, relative, content):
        full = os.path.join(self.path, relative)
        if content is ABSENT:
            if os.path.exists(full):
                os.remove(full)
            return
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8") as f:
            f.write(content if isinstance(content, str) else json.dumps(content, indent=2))

    def commit(self, native=KEEP, budgets=KEEP, rulings=KEEP, extra=None, message="step"):
        for path, value in ((NATIVE_PATH, native), (BUDGETS_PATH, budgets), (RULINGS_PATH, rulings)):
            if value is not KEEP:
                self.write(path, value)
        for path, value in (extra or {}).items():
            self.write(path, value)
        git(self.path, "add", "-A")
        git(self.path, "commit", "-q", "--allow-empty", "-m", message)
        sha = git(self.path, "rev-parse", "HEAD").stdout.strip()
        self.shas.append(sha)
        return sha

    def initial(self, files=None, machines=None, extra=None):
        return self.commit(
            native=native_doc(files if files is not None else base_files()),
            budgets=budget_doc(machines if machines is not None else base_machines()),
            rulings=RULINGS_HEADER,
            extra=extra,
            message="initial",
        )


class RatchetCase(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)

    def repo(self, branch="master"):
        root = tempfile.mkdtemp(dir=self._tmp.name)
        return Repo(root, branch)

    def run_ratchet(self, repo, *args, env=None):
        result = subprocess.run(
            [sys.executable, RATCHET, "--repo", repo.path, *args],
            cwd=ROOT,
            capture_output=True,
            text=True,
            env=clean_env(**(env or {})),
            timeout=TIMEOUT,
        )
        return result.returncode, result.stdout.splitlines(), result.stderr

    def two_commits(self, base_files_=None, head_files=None, base_machines_=None, head_machines=None, **head_extra):
        repo = self.repo()
        base = repo.initial(files=base_files_, machines=base_machines_)
        head = repo.commit(
            native=native_doc(head_files) if head_files is not None else KEEP,
            budgets=budget_doc(head_machines) if head_machines is not None else KEEP,
            **head_extra,
        )
        return repo, base, head

    def assert_held(self, repo, base, lines, rc):
        self.assertEqual(rc, 0, lines)
        self.assertEqual([l for l in lines if l.startswith("raised:")], [])
        self.assertIn(f"ratchet: held (base {base[:7]})", lines)

    def assert_raised(self, lines, rc, *expected):
        self.assertEqual(rc, 1, lines)
        raised = [l for l in lines if l.startswith("raised:")]
        for line in expected:
            self.assertIn(line, raised)
        self.assertEqual(len(raised), len(expected), raised)
        self.assertIn(f"ratchet: raised {len(expected)}", lines)
        self.assertEqual([l for l in lines if l.startswith("ratchet: held")], [])

    def mutated(self, mutate):
        machines = base_machines()
        mutate(machines["m"], machines)
        return machines


class RatchetHeldAcceptance(RatchetCase):
    # ------------------------------------------------------------ A3
    def test_a3_equal_or_lower_everywhere_is_held(self):
        files = {"a.cs": {"pinvoke": 2, "constant": 2}, "b.cs": {"pinvoke": 1}}  # pinvoke 3: lowered
        machines = self.mutated(
            lambda m, _: (
                m["processors"]["P"]["ceilings"]["s1"].update(frame=9),
                m["goals"]["s1"].update(frame=15),
            )
        )
        repo, base, _ = self.two_commits(head_files=files, head_machines=machines)
        rc, lines, err = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)

    def test_a3_identical_documents_are_held(self):
        repo, base, _ = self.two_commits()
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)

    def test_a3_the_base_can_come_from_gates_base(self):
        repo, base, _ = self.two_commits()
        rc, lines, _ = self.run_ratchet(repo, env={"GATES_BASE": base})
        self.assert_held(repo, base, lines, rc)

    # ------------------------------------------------------------ A4
    def test_a4_a_raised_native_total_is_raised(self):
        files = {"a.cs": {"pinvoke": 4, "constant": 2}, "b.cs": {"pinvoke": 1}}
        repo, base, _ = self.two_commits(head_files=files)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, "raised: native pinvoke 4 -> 5")

    def test_a4_a_raised_ceiling_is_raised(self):
        machines = self.mutated(lambda m, _: m["processors"]["P"]["ceilings"]["s1"].update(frame=11))
        repo, base, _ = self.two_commits(head_machines=machines)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, ceiling_line("m", "P", "s1", "frame", 10, 11))

    def test_a4_a_raised_goal_is_raised(self):
        machines = self.mutated(lambda m, _: m["goals"]["s1"].update(frame=20))
        repo, base, _ = self.two_commits(head_machines=machines)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, "raised: goal m s1 frame 16.7 -> 20")

    # ------------------------------------------------------------ A5
    def test_a5_a_reference_moved_between_file_entries_is_held(self):
        files = {"a.cs": {"pinvoke": 2, "constant": 2}, "b.cs": {"pinvoke": 2}}
        repo, base, _ = self.two_commits(head_files=files)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)

    def test_a5_a_renamed_file_entry_is_held(self):
        files = {"c.cs": {"pinvoke": 3, "constant": 2}, "b.cs": {"pinvoke": 1}}
        repo, base, _ = self.two_commits(head_files=files)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)

    def test_a5_a_new_kind_is_noted_and_held(self):
        files = {"a.cs": {"pinvoke": 3, "constant": 2, "zzkind": 5}, "b.cs": {"pinvoke": 1}}
        repo, base, _ = self.two_commits(head_files=files)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)
        self.assertIn("note: new kind zzkind", lines)

    # ------------------------------------------------------------ A6
    def test_a6_a_removed_ceiling_counter_is_raised_to_none(self):
        base_m = self.mutated(lambda m, _: m["processors"]["P"]["ceilings"]["s1"].update(action=20))
        head_m = base_machines()
        repo, base, _ = self.two_commits(base_machines_=base_m, head_machines=head_m)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, ceiling_line("m", "P", "s1", "action", 20, "none"))

    def test_a6_a_removed_processor_set_below_the_fallback_is_raised(self):
        machines = self.mutated(lambda m, _: m["processors"].pop("P"))
        repo, base, _ = self.two_commits(head_machines=machines)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, ceiling_line("m", "P", "s1", "frame", 10, 12))

    def test_a6_a_removed_fallback_is_raised_to_none(self):
        machines = self.mutated(lambda m, _: m.pop("fallback"))
        repo, base, _ = self.two_commits(head_machines=machines)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, ceiling_line("m", "fallback", "s1", "frame", 12, "none"))

    def test_a6_a_removed_goal_is_raised_to_none(self):
        machines = self.mutated(lambda m, _: m.pop("goals"))
        repo, base, _ = self.two_commits(head_machines=machines)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, "raised: goal m s1 frame 16.7 -> none")

    def test_a6_a_removed_machine_is_raised_to_none(self):
        repo, base, _ = self.two_commits(head_machines={"other": {"goals": {"s1": {"frame": 1}}}})
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(
            lines,
            rc,
            "raised: goal m s1 frame 16.7 -> none",
            ceiling_line("m", "P", "s1", "frame", 10, "none"),
            ceiling_line("m", "fallback", "s1", "frame", 12, "none"),
        )

    # ------------------------------------------------------------ A7
    def fallback_only(self):
        return {"m": {"fallback": {"ceilings": {"s1": {"frame": 12}}}}}

    def with_processor(self, ceilings, **extra):
        machines = self.fallback_only()
        machines["m"]["processors"] = {"P": {"lines": [1], "ceilings": ceilings}}
        machines["m"].update(extra)
        return machines

    def test_a7_a_new_processor_set_above_the_fallback_is_raised(self):
        repo, base, _ = self.two_commits(
            base_machines_=self.fallback_only(), head_machines=self.with_processor({"s1": {"frame": 13}})
        )
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, ceiling_line("m", "P", "s1", "frame", 12, 13))

    def test_a7_a_new_processor_set_at_or_below_the_fallback_is_held(self):
        for frame in (12, 5):
            with self.subTest(frame=frame):
                repo, base, _ = self.two_commits(
                    base_machines_=self.fallback_only(), head_machines=self.with_processor({"s1": {"frame": frame}})
                )
                rc, lines, _ = self.run_ratchet(repo, "--base", base)
                self.assert_held(repo, base, lines, rc)

    def test_a7_a_new_machine_scene_or_counter_is_held(self):
        cases = {
            "machine": lambda m, ms: ms.update(
                n={"goals": {"s1": {"frame": 999}}, "fallback": {"ceilings": {"s1": {"frame": 999}}}}
            ),
            "scene": lambda m, _: (
                m["processors"]["P"]["ceilings"].update(s2={"frame": 999}),
                m["goals"].update(s2={"frame": 999}),
                m["fallback"]["ceilings"].update(s2={"frame": 999}),
            ),
            "counter": lambda m, _: (
                m["processors"]["P"]["ceilings"]["s1"].update(action=999),
                m["goals"]["s1"].update(action=999),
                m["fallback"]["ceilings"]["s1"].update(action=999),
            ),
        }
        for name, mutate in cases.items():
            with self.subTest(name):
                repo, base, _ = self.two_commits(head_machines=self.mutated(mutate))
                rc, lines, _ = self.run_ratchet(repo, "--base", base)
                self.assert_held(repo, base, lines, rc)

    def test_a7_a_change_to_lines_alone_is_held(self):
        machines = self.mutated(lambda m, _: m["processors"]["P"].update(lines=[1, 2, 3]))
        repo, base, _ = self.two_commits(head_machines=machines)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)

    def test_a7_other_schema_versions_and_extra_keys_are_still_compared(self):
        head_machines = self.mutated(lambda m, _: m.update(label="x"))
        head_machines["m"]["fallback"]["note"] = "y"
        for raise_it in (False, True):
            with self.subTest(raise_it=raise_it):
                files = {"a.cs": {"pinvoke": 4 if raise_it else 3, "constant": 2}, "b.cs": {"pinvoke": 1}}
                machines = copy.deepcopy(head_machines)
                if raise_it:
                    machines["m"]["processors"]["P"]["ceilings"]["s1"]["frame"] = 11
                repo = self.repo()
                base = repo.initial()
                repo.commit(
                    native=native_doc(files, schemaVersion=7, extra=[1, 2]),
                    budgets=budget_doc(machines, schema=3, notes="n"),
                )
                rc, lines, _ = self.run_ratchet(repo, "--base", base)
                if raise_it:
                    self.assert_raised(
                        lines, rc, "raised: native pinvoke 4 -> 5", ceiling_line("m", "P", "s1", "frame", 10, 11)
                    )
                else:
                    self.assert_held(repo, base, lines, rc)

    # ------------------------------------------------------------ A8
    def ruling(self, *fields):
        return RULINGS_HEADER + "\t".join(fields) + "\n"

    def test_a8_a_native_rise_with_a_matching_ruling_is_ruled(self):
        files = {"a.cs": {"pinvoke": 4, "constant": 2}, "b.cs": {"pinvoke": 1}}
        repo, base, _ = self.two_commits(
            head_files=files, rulings=self.ruling("native", "pinvoke", "5", "2026-12-11", "the owner's words")
        )
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)
        ruled = [l for l in lines if l.startswith("ruled:")]
        self.assertEqual(len(ruled), 1, lines)
        self.assertIn("native pinvoke 4 -> 5", ruled[0])
        self.assertTrue(ruled[0].endswith("(2026-12-11)"), ruled[0])

    def test_a8_ceiling_and_goal_rises_with_matching_rulings_are_ruled(self):
        machines = self.mutated(
            lambda m, _: (
                m["processors"]["P"]["ceilings"]["s1"].update(frame=11),
                m["goals"]["s1"].update(frame=20),
            )
        )
        rulings = (
            RULINGS_HEADER
            + "\n"
            + "ceiling\tm\tP\ts1\tframe\t11\t2026-12-10\tw1\n"
            + "goal\tm\ts1\tframe\t20.0\t2026-12-09\tw2\n"
        )
        repo, base, _ = self.two_commits(head_machines=machines, rulings=rulings)
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)
        ruled = [l for l in lines if l.startswith("ruled:")]
        self.assertEqual(len(ruled), 2, lines)
        self.assertTrue(any("goal m s1 frame 16.7 -> 20" in l and l.endswith("(2026-12-09)") for l in ruled), ruled)
        self.assertTrue(any('ceiling m "P" s1 frame 10 -> 11' in l and l.endswith("(2026-12-10)") for l in ruled), ruled)

    def test_a8_a_ruling_for_a_removal_says_none(self):
        machines = self.mutated(lambda m, _: m.pop("goals"))
        repo, base, _ = self.two_commits(
            head_machines=machines, rulings=self.ruling("goal", "m", "s1", "frame", "none", "2026-12-11", "words")
        )
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)
        self.assertEqual(len([l for l in lines if l.startswith("ruled:")]), 1, lines)

    def test_a8_a_ruling_with_another_value_leaves_the_rise_raised(self):
        files = {"a.cs": {"pinvoke": 4, "constant": 2}, "b.cs": {"pinvoke": 1}}
        repo, base, _ = self.two_commits(
            head_files=files, rulings=self.ruling("native", "pinvoke", "6", "2026-12-11", "words")
        )
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, "raised: native pinvoke 4 -> 5")
        self.assertEqual([l for l in lines if l.startswith("ruled:")], [])

    def test_a8_a_ruling_for_another_subject_leaves_the_rise_raised(self):
        files = {"a.cs": {"pinvoke": 4, "constant": 2}, "b.cs": {"pinvoke": 1}}
        repo, base, _ = self.two_commits(
            head_files=files, rulings=self.ruling("native", "constant", "5", "2026-12-11", "words")
        )
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, "raised: native pinvoke 4 -> 5")

    def test_a8_one_covered_rise_does_not_cover_another(self):
        files = {"a.cs": {"pinvoke": 4, "constant": 2}, "b.cs": {"pinvoke": 1}}
        machines = self.mutated(lambda m, _: m["goals"]["s1"].update(frame=20))
        repo, base, _ = self.two_commits(
            head_files=files,
            head_machines=machines,
            rulings=self.ruling("native", "pinvoke", "5", "2026-12-11", "words"),
        )
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_raised(lines, rc, "raised: goal m s1 frame 16.7 -> 20")
        self.assertEqual(len([l for l in lines if l.startswith("ruled:")]), 1, lines)

    # ------------------------------------------------------------ A9
    def history(self):
        repo = self.repo()
        c1 = repo.initial(files={"a.cs": {"pinvoke": 5}})
        c2 = repo.commit(native=native_doc({"a.cs": {"pinvoke": 3}}))
        c3 = repo.commit(native=native_doc({"a.cs": {"pinvoke": 4}}))
        return repo, c1, c2, c3

    def test_a9_all_compares_every_step_of_the_history(self):
        repo, c1, _, c3 = self.history()
        for label, args, env in (("--all", ("--all",), None), ("GATES_BASE=all", (), {"GATES_BASE": "all"})):
            with self.subTest(label):
                rc, lines, _ = self.run_ratchet(repo, *args, env=env)
                self.assert_raised(lines, rc, f"raised: native pinvoke 3 -> 4 at {c3[:7]}")

    def test_a9_a_single_pair_does_not_see_the_intermediate_fall(self):
        repo, c1, _, _ = self.history()
        rc, lines, _ = self.run_ratchet(repo, "--base", c1)
        self.assert_held(repo, c1, lines, rc)

    def test_a9_an_all_held_history_prints_the_version_count_and_oldest_commit(self):
        repo = self.repo()
        c1 = repo.initial(files={"a.cs": {"pinvoke": 5}})
        repo.commit(native=native_doc({"a.cs": {"pinvoke": 4}}))
        machines = base_machines()
        machines["m"]["processors"]["P"]["ceilings"]["s1"]["frame"] = 9
        repo.commit(budgets=budget_doc(machines))
        for label, args, env in (("--all", ("--all",), None), ("GATES_BASE=all", (), {"GATES_BASE": "all"})):
            with self.subTest(label):
                rc, lines, _ = self.run_ratchet(repo, *args, env=env)
                self.assertEqual(rc, 0, lines)
                verdicts = [l for l in lines if l.startswith("ratchet:")]
                self.assertEqual(len(verdicts), 1, lines)
                m = re.fullmatch(rf"ratchet: held \((\d+) versions since {c1[:7]}\)", verdicts[0])
                self.assertIsNotNone(m, verdicts)
                # native changed in 2 commits and the budgets in 2, each paired with its first parent
                self.assertEqual(int(m.group(1)), 4, verdicts)

    def test_a9_without_a_base_and_master_at_head_every_step_is_compared(self):
        repo, _, _, c3 = self.history()
        rc, lines, _ = self.run_ratchet(repo)
        self.assert_raised(lines, rc, f"raised: native pinvoke 3 -> 4 at {c3[:7]}")

    def test_a9_without_a_base_a_branch_compares_one_pair_at_the_merge_base(self):
        repo = self.repo()
        repo.initial(files={"a.cs": {"pinvoke": 5}})
        m2 = repo.commit(native=native_doc({"a.cs": {"pinvoke": 3}}))
        git(repo.path, "switch", "-q", "-c", "feat/x")
        repo.commit(native=native_doc({"a.cs": {"pinvoke": 6}}))
        repo.commit(native=native_doc({"a.cs": {"pinvoke": 3}}))
        rc, lines, _ = self.run_ratchet(repo)
        self.assert_held(repo, m2, lines, rc)
        rc, lines, _ = self.run_ratchet(repo, "--all")
        self.assertEqual(rc, 1, lines)

    # ------------------------------------------------------------ A11
    def test_a11_a_changed_counting_file_is_noted_and_the_exit_follows_the_rises(self):
        for path in COUNTING_FILES:
            for raise_it in (False, True):
                with self.subTest(path=path, raise_it=raise_it):
                    repo = self.repo()
                    extra = {p: "v1\n" for p in COUNTING_FILES}
                    base = repo.initial(extra=extra)
                    files = base_files()
                    if raise_it:
                        files["a.cs"]["pinvoke"] += 1
                    repo.commit(native=native_doc(files), extra={path: "v2\n"})
                    rc, lines, _ = self.run_ratchet(repo, "--base", base)
                    self.assertIn(f"note: counting rules changed: {path}", lines)
                    self.assertEqual([l for l in lines if l.startswith("note: counting")], [f"note: counting rules changed: {path}"])
                    if raise_it:
                        self.assert_raised(lines, rc, "raised: native pinvoke 4 -> 5")
                    else:
                        self.assert_held(repo, base, lines, rc)

    def test_a11_unchanged_counting_files_print_no_note(self):
        repo = self.repo()
        base = repo.initial(extra={p: "v1\n" for p in COUNTING_FILES})
        repo.commit(extra={"other.txt": "x\n"})
        rc, lines, _ = self.run_ratchet(repo, "--base", base)
        self.assert_held(repo, base, lines, rc)
        self.assertEqual([l for l in lines if l.startswith("note:")], [])

    # ------------------------------------------------------------ A12
    def assert_refused(self, repo, *args, env=None, mention=None):
        rc, lines, err = self.run_ratchet(repo, *args, env=env)
        self.assertEqual(rc, 2, (lines, err))
        self.assertIn("ratchet_held:", err)
        self.assertEqual([l for l in lines if l.startswith("ratchet:")], [], lines)
        if mention is not None:
            self.assertIn(mention, err)

    def test_a12_a_file_absent_at_head_exits_2(self):
        for path in (NATIVE_PATH, BUDGETS_PATH):
            with self.subTest(path=path):
                repo = self.repo()
                base = repo.initial()
                repo.commit(extra={path: ABSENT})
                self.assert_refused(repo, "--base", base)

    def test_a12_a_document_without_the_minimal_shape_exits_2(self):
        bad_native = [
            {"schemaVersion": 1},
            {"schemaVersion": 1, "files": []},
            {"schemaVersion": 1, "files": {"a.cs": {"pinvoke": "3"}}},
            {"schemaVersion": 1, "files": {"a.cs": {"pinvoke": -1}}},
            {"schemaVersion": 1, "files": {"a.cs": 3}},
            [],
        ]
        bad_budgets = [
            {"schema": 1},
            {"schema": 1, "machines": []},
            {"schema": 1, "machines": {"m": []}},
            {"schema": 1, "machines": {"m": {"goals": {"s1": {"frame": "fast"}}}}},
            {"schema": 1, "machines": {"m": {"goals": {"s1": {"frame": 0}}}}},
            {"schema": 1, "machines": {"m": {"fallback": {"ceilings": []}}}},
            {"schema": 1, "machines": {"m": {"processors": []}}},
        ]
        for side in ("head", "base"):
            for path, docs in ((NATIVE_PATH, bad_native), (BUDGETS_PATH, bad_budgets)):
                for index, doc in enumerate(docs):
                    with self.subTest(side=side, path=path, index=index):
                        repo = self.repo()
                        if side == "head":
                            base = repo.initial()
                            repo.commit(extra={path: doc})
                        else:
                            base = repo.initial(extra={path: doc})
                            repo.commit(extra={"other.txt": "x\n"})
                        self.assert_refused(repo, "--base", base)

    def test_a12_an_unreadable_json_document_exits_2(self):
        repo = self.repo()
        base = repo.initial()
        repo.commit(extra={NATIVE_PATH: "{not json"})
        self.assert_refused(repo, "--base", base)

    def test_a12_an_unresolvable_base_exits_2(self):
        repo = self.repo()
        repo.initial()
        repo.commit(extra={"other.txt": "x\n"})
        self.assert_refused(repo, "--base", "0123456789abcdef0123456789abcdef01234567")
        self.assert_refused(repo, "--base", "no-such-ref")
        self.assert_refused(repo, env={"GATES_BASE": "no-such-ref"})

    def test_a12_a_base_equal_to_head_exits_2(self):
        repo = self.repo()
        repo.initial()
        head = repo.commit(extra={"other.txt": "x\n"})
        self.assert_refused(repo, "--base", head)
        self.assert_refused(repo, "--base", "HEAD")

    def test_a12_a_malformed_rulings_line_exits_2_naming_the_line(self):
        bad_lines = [
            "native\tpinvoke\tnotanumber\t2026-12-11\twords",
            "native\tpinvoke",
            "frobnicate\tx\ty",
            "goal\tm\ts1\tframe\t20\tnot-a-date\twords",
        ]
        for bad in bad_lines:
            with self.subTest(bad=bad):
                repo = self.repo()
                base = repo.initial()
                repo.commit(rulings="# first\n\n" + bad + "\n")
                self.assert_refused(repo, "--base", base, mention="3")

    def test_a12_a_file_absent_from_the_older_version_is_compared_with_nothing(self):
        for missing in (NATIVE_PATH, BUDGETS_PATH):
            with self.subTest(missing=missing):
                repo = self.repo()
                base = repo.initial(extra={missing: ABSENT})
                if missing == NATIVE_PATH:
                    repo.commit(native=native_doc({"a.cs": {"pinvoke": 99}}))
                else:
                    repo.commit(
                        budgets=budget_doc(
                            {"m": {"goals": {"s1": {"frame": 99}}, "fallback": {"ceilings": {"s1": {"frame": 99}}}}}
                        )
                    )
                rc, lines, err = self.run_ratchet(repo, "--base", base)
                self.assert_held(repo, base, lines, rc)

    def test_a12_a_file_absent_from_the_oldest_commit_is_compared_with_nothing_under_all(self):
        repo = self.repo()
        repo.commit(native=native_doc({"a.cs": {"pinvoke": 1}}), budgets=budget_doc(base_machines()), rulings=RULINGS_HEADER)
        repo.commit(native=native_doc({"a.cs": {"pinvoke": 1}}))
        rc, lines, err = self.run_ratchet(repo, "--all")
        self.assertEqual(rc, 0, (lines, err))
        self.assertTrue(any(l.startswith("ratchet: held") for l in lines), lines)


@unittest.skipUnless(epic_commits_present(), "the epic's commits are not in this repository")
class RatchetAtEpicHeadAcceptance(unittest.TestCase):
    def test_a10_all_versions_of_the_real_repository_are_held_at_the_epics_last_commit(self):
        with tempfile.TemporaryDirectory() as tmp:
            clone = os.path.join(tmp, "clone")
            scripts = os.path.join(tmp, "scripts")
            os.makedirs(scripts)
            git(tmp, "clone", "-q", "--no-checkout", "--shared", ROOT, clone)
            git(clone, "update-ref", "--no-deref", "HEAD", EPIC_HEAD)
            archive = subprocess.run(
                ["git", "archive", EPIC_HEAD, "tools/gates"], cwd=ROOT, capture_output=True, timeout=TIMEOUT
            )
            self.assertEqual(archive.returncode, 0, archive.stderr)
            subprocess.run(["tar", "-x", "-C", scripts], input=archive.stdout, check=True, timeout=TIMEOUT)
            result = subprocess.run(
                [sys.executable, os.path.join(scripts, "tools", "gates", "ratchet_held.py"), "--repo", clone],
                cwd=tmp,
                capture_output=True,
                text=True,
                env=clean_env(GATES_BASE="all"),
                timeout=TIMEOUT,
            )
            self.assertEqual(result.returncode, 0, (result.stdout, result.stderr))
            self.assertRegex(result.stdout, r"(?m)^ratchet: held \(.*\)$")

    def test_a19_the_epic_changed_none_of_the_frozen_paths_and_adds_no_ruling(self):
        diff = subprocess.run(
            [
                "git",
                "diff",
                EPIC_BASE,
                EPIC_HEAD,
                "--",
                ".github",
                "src",
                "tools/scenes",
                "tests/Darkraise.Tests/Portability",
                "tests/Darkraise.Win32UI.Scenes/budgets.json",
                "tests/Darkraise.Win32UI.Scenes/Scenes",
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=TIMEOUT,
        )
        self.assertEqual(diff.returncode, 0, diff.stderr)
        self.assertEqual(diff.stdout, "")
        rulings = git_show(EPIC_HEAD, RULINGS_PATH)
        self.assertIsNotNone(rulings, "the rulings file is absent at the epic's last commit")
        ruling_lines = [l for l in rulings.splitlines() if l.strip() and not l.startswith("#")]
        self.assertEqual(ruling_lines, [])


# ---------------------------------------------------------------- gate 13 fixtures

DISPATCH_ARGS = ["--expect-step", "Fixed scenes", "--expect-step", "Scene budgets", "scenes=true"]

FAKE_DISPATCH = """#!/usr/bin/env bash
dir="$(cd "$(dirname "$0")/.." && pwd)"
state="$dir/fake-state"
n=$(( $(cat "$state/count" 2>/dev/null || echo 0) + 1 ))
echo "$n" > "$state/count"
{ echo "call $n"; printf 'arg:%s\\n' "$@"; } >> "$state/calls.log"
cat "$state/$n.out" 2>/dev/null
cat "$state/$n.err" >&2 2>/dev/null
exit "$(cat "$state/$n.rc" 2>/dev/null || echo 0)"
"""


class SceneBudgetsCase(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.root = self._tmp.name
        git(self.root, "init", "-q", "-b", "master")
        os.makedirs(os.path.join(self.root, "tools"))
        self.state = os.path.join(self.root, "fake-state")
        os.makedirs(self.state)
        script = os.path.join(self.root, "tools", "ci-dispatch.sh")
        with open(script, "w", encoding="utf-8") as f:
            f.write(FAKE_DISPATCH)
        os.chmod(script, os.stat(script).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)

    def script_call(self, n, rc, out="", err=""):
        for suffix, value in (("rc", str(rc)), ("out", out), ("err", err)):
            with open(os.path.join(self.state, f"{n}.{suffix}"), "w", encoding="utf-8") as f:
                f.write(value)

    def run_gate(self):
        result = subprocess.run(
            [sys.executable, SCENE_BUDGETS, "--repo", self.root],
            cwd=ROOT,
            capture_output=True,
            text=True,
            env=clean_env(),
            timeout=TIMEOUT,
        )
        return result.returncode, result.stdout.splitlines(), result.stderr

    def calls(self):
        path = os.path.join(self.state, "calls.log")
        if not os.path.exists(path):
            return []
        calls, current = [], None
        with open(path, encoding="utf-8") as f:
            for line in f.read().splitlines():
                if line.startswith("call "):
                    current = []
                    calls.append(current)
                elif line.startswith("arg:"):
                    current.append(line[4:])
        return calls


OVER_LINE = "Scene budgets\t2026-12-11T10:00:01.123Z budget: over 2 (cards-50 frame 300.1 > 211.9)\n"


class SceneBudgetsAcceptance(SceneBudgetsCase):
    def test_a13_a_green_dispatch_runs_once_and_is_within(self):
        self.script_call(1, 0, out="alpha line\nbeta line\n", err="warn on stderr\n")
        rc, lines, err = self.run_gate()
        self.assertEqual(rc, 0, (lines, err))
        self.assertEqual(self.calls(), [DISPATCH_ARGS])
        self.assertIn("alpha line", lines)
        self.assertIn("beta line", lines)
        self.assertIn("scene budgets: within", lines)
        self.assertEqual(lines[-1], "scene budgets: within")
        self.assertIn("warn on stderr", err)

    def test_a14_one_over_report_then_green_dispatches_twice_and_is_within_on_the_rerun(self):
        self.script_call(1, 1, out="first run noise\n" + OVER_LINE)
        self.script_call(2, 0, out="second run output\n")
        rc, lines, err = self.run_gate()
        self.assertEqual(rc, 0, (lines, err))
        self.assertEqual(self.calls(), [DISPATCH_ARGS, DISPATCH_ARGS])
        first = lines.index("scene budgets: over on the first run, dispatching once more")
        within = lines.index("scene budgets: within on the rerun (first run over)")
        self.assertLess(first, within)
        self.assertIn("first run noise", lines[:first])
        self.assertIn("second run output", lines[first:within])
        self.assertEqual([l for l in lines if l == "scene budgets: within"], [])

    def test_a15_two_over_reports_are_over_twice_and_never_a_third_dispatch(self):
        self.script_call(1, 1, out=OVER_LINE)
        self.script_call(2, 1, out=OVER_LINE)
        self.script_call(3, 0, out="a third dispatch must not happen\n")
        rc, lines, err = self.run_gate()
        self.assertEqual(rc, 1, (lines, err))
        self.assertEqual(self.calls(), [DISPATCH_ARGS, DISPATCH_ARGS])
        self.assertIn("scene budgets: over twice", lines)
        self.assertNotIn("a third dispatch must not happen", lines)
        self.assertEqual([l for l in lines if l.startswith("scene budgets: within")], [])

    def test_a16_a_failure_without_an_over_line_is_not_rerun(self):
        for rc_code in (1, 2):
            with self.subTest(rc=rc_code):
                for entry in os.listdir(self.state):
                    os.remove(os.path.join(self.state, entry))
                self.script_call(1, rc_code, out="publish failed\nno verdict here\n")
                self.script_call(2, 0, out="a second dispatch must not happen\n")
                rc, lines, err = self.run_gate()
                self.assertEqual(rc, rc_code, (lines, err))
                self.assertEqual(self.calls(), [DISPATCH_ARGS])
                self.assertIn(f"scene budgets: dispatch failed (exit {rc_code})", lines)
                self.assertEqual([l for l in lines if l.startswith("scene budgets: within")], [])

    def test_a16_an_over_line_only_on_stderr_is_not_an_over_report(self):
        self.script_call(1, 1, out="stdout without a verdict\n", err="budget: over 4\n")
        self.script_call(2, 0, out="a second dispatch must not happen\n")
        rc, lines, err = self.run_gate()
        self.assertEqual(rc, 1, (lines, err))
        self.assertEqual(self.calls(), [DISPATCH_ARGS])
        self.assertIn("scene budgets: dispatch failed (exit 1)", lines)
        self.assertNotIn("scene budgets: over on the first run, dispatching once more", lines)


# ---------------------------------------------------------------- A17

IMAGING_ROOTS = ("Darkraise.Imaging", "Darkraise.Data", "Darkraise.Win32UI.Imaging")
NAMESPACE_DECLARATION = re.compile(r"(?m)^\s*namespace\s+([A-Za-z_][\w.]*)\s*[;{]")
QUALIFIED_NAME = re.compile(r"\bDarkraise(?:\.[A-Za-z_]\w*)+")


def read_text(path):
    with open(path, encoding="utf-8-sig", errors="replace") as f:
        return f.read()


def cs_files(folder, skip=()):
    for directory, subdirs, names in os.walk(folder):
        subdirs[:] = [d for d in subdirs if os.path.join(directory, d) not in skip and d not in ("bin", "obj")]
        for name in names:
            if name.endswith(".cs"):
                yield os.path.join(directory, name)


def in_roots(name, roots):
    return any(name == root or name.startswith(root + ".") for root in roots)


def names_a_root(text, roots):
    return any(in_roots(token, roots) for token in QUALIFIED_NAME.findall(text))


class NamespaceGuardAcceptance(unittest.TestCase):
    def test_a17_no_win32ui_or_scene_file_names_a_namespace_that_reaches_the_excluded_code(self):
        core = os.path.join(ROOT, "src", "Darkraise")
        skip = {os.path.join(core, "Imaging"), os.path.join(core, "Data")}
        candidates = [(path, read_text(path)) for path in cs_files(core, skip)]
        roots = set(IMAGING_ROOTS)
        grew = True
        while grew:
            grew = False
            for _, text in candidates:
                if not names_a_root(text, roots):
                    continue
                for namespace in NAMESPACE_DECLARATION.findall(text):
                    if not in_roots(namespace, roots):
                        roots.add(namespace)
                        grew = True
        self.assertTrue(roots > set(IMAGING_ROOTS), "the fixed point added no namespace: the scan found nothing")
        self.assertIn("Darkraise.IO", roots)

        win32 = os.path.join(ROOT, "src", "Darkraise.Win32UI")
        scenes = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes")
        scanned = list(cs_files(win32, {os.path.join(win32, "Imaging")})) + list(cs_files(scenes))
        self.assertGreater(len(scanned), 100)
        self.assertTrue(any(p.startswith(scenes) for p in scanned))
        offenders = []
        for path in scanned:
            text = read_text(path)
            hits = sorted({t for t in QUALIFIED_NAME.findall(text) if in_roots(t, roots)})
            if hits:
                offenders.append(f"{os.path.relpath(path, ROOT)}: {', '.join(hits)}")
        self.assertEqual(offenders, [])


if __name__ == "__main__":
    unittest.main()
