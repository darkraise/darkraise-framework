import copy
import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "tools" / "gates" / "ratchet_held.py"
NATIVE = "tests/Darkraise.Tests/Portability/win32ui-native-references.json"
BUDGETS = "tests/Darkraise.Win32UI.Scenes/budgets.json"
RULINGS = "tools/gates/ratchet-rulings.txt"
RULE_FILE = "tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs"

NATIVE_BASE = {"schemaVersion": 1, "files": {"A.cs": {"pinvoke": 2, "constant": 1}}}
BUDGETS_BASE = {
    "schema": 1,
    "machines": {
        "hosted": {
            "goals": {"s": {"frame": 16.7}},
            "processors": {"P 1": {"lines": [1], "ceilings": {"s": {"frame": 5.0}}}},
            "fallback": {"lines": [1], "ceilings": {"s": {"frame": 9.0}}},
        }
    },
}

ABSENT = object()


def git_env():
    env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
    env["GIT_CONFIG_NOSYSTEM"] = "1"
    env["GIT_CONFIG_GLOBAL"] = os.devnull
    return env


def native(**kinds):
    doc = copy.deepcopy(NATIVE_BASE)
    doc["files"]["A.cs"].update(kinds)
    return doc


def budgets():
    return copy.deepcopy(BUDGETS_BASE)


class Repo:
    def __init__(self, path):
        self.path = path
        self.git("init", "-q", "-b", "master")
        self.git("config", "user.name", "Test")
        self.git("config", "user.email", "test@example.invalid")
        self.git("config", "commit.gpgsign", "false")

    def git(self, *args):
        result = subprocess.run(
            ["git", "-C", str(self.path), *args], capture_output=True, text=True, env=git_env(), timeout=60
        )
        if result.returncode != 0:
            raise AssertionError(f"git {args} failed: {result.stderr}")
        return result.stdout.strip()

    def write(self, rel, text):
        target = self.path / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(text, encoding="utf-8")

    def commit(self, native_doc=None, budgets_doc=None, message="change", files=None):
        for rel, text in (files or {}).items():
            self.write(rel, text)
            self.git("add", rel)
        for rel, doc in ((NATIVE, native_doc), (BUDGETS, budgets_doc)):
            target = self.path / rel
            if doc is ABSENT:
                if target.exists():
                    self.git("rm", "-q", rel)
            elif doc is not None:
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_text(json.dumps(doc, indent=2), encoding="utf-8")
                self.git("add", rel)
        self.git("commit", "-q", "--allow-empty", "-m", message)
        return self.git("rev-parse", "HEAD")


def run(repo, *args, gates_base=None):
    env = {k: v for k, v in os.environ.items() if k != "GATES_BASE"}
    if gates_base is not None:
        env["GATES_BASE"] = gates_base
    return subprocess.run(
        [sys.executable, str(SCRIPT), "--repo", str(repo.path), *args],
        capture_output=True,
        text=True,
        env=env,
        timeout=120,
    )


class RepoCase(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self._count = 0

    def new_repo(self):
        self._count += 1
        path = Path(self._tmp.name) / f"r{self._count}"
        path.mkdir()
        return Repo(path)

    def base_repo(self):
        repo = self.new_repo()
        base = repo.commit(native(), budgets(), "base")
        return repo, base

    def lines(self, result):
        return result.stdout.splitlines()

    def raised(self, result):
        return [line for line in self.lines(result) if line.startswith("raised:")]


class RatchetHeldTests(RepoCase):
    def test_lower_or_equal_is_held(self):
        repo, base = self.base_repo()
        doc = budgets()
        doc["machines"]["hosted"]["processors"]["P 1"]["ceilings"]["s"]["frame"] = 4.0
        repo.commit(native(pinvoke=1), doc)
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.raised(result), [])
        self.assertEqual(self.lines(result)[-1], f"ratchet: held (base {base[:7]})")

    def test_native_total_rise(self):
        repo, base = self.base_repo()
        repo.commit(native(pinvoke=3))
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn("raised: native pinvoke 2 -> 3", self.lines(result))
        self.assertEqual(self.lines(result)[-1], "ratchet: raised 1")

    def test_ceiling_and_goal_rises(self):
        def ceiling(doc):
            doc["machines"]["hosted"]["processors"]["P 1"]["ceilings"]["s"]["frame"] = 6.0

        def goal(doc):
            doc["machines"]["hosted"]["goals"]["s"]["frame"] = 20

        cases = [
            (ceiling, 'raised: ceiling hosted "P 1" s frame 5.0 -> 6.0'),
            (goal, "raised: goal hosted s frame 16.7 -> 20"),
        ]
        for change, expected in cases:
            with self.subTest(expected=expected):
                repo, base = self.base_repo()
                doc = budgets()
                change(doc)
                repo.commit(budgets_doc=doc)
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertEqual(self.raised(result), [expected])
                self.assertEqual(self.lines(result)[-1], "ratchet: raised 1")

    def test_moved_renamed_and_new_kind(self):
        repo, base = self.base_repo()
        doc = {
            "schemaVersion": 1,
            "files": {"B.cs": {"pinvoke": 1}, "C.cs": {"pinvoke": 1, "constant": 1}, "D.cs": {"com": 1}},
        }
        repo.commit(doc)
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("note: new kind com", self.lines(result))
        self.assertEqual(self.raised(result), [])
        self.assertEqual(self.lines(result)[-1], f"ratchet: held (base {base[:7]})")

    def test_removals_raise(self):
        def scene_from_set(doc):
            del doc["machines"]["hosted"]["processors"]["P 1"]["ceilings"]["s"]

        def processor(doc):
            del doc["machines"]["hosted"]["processors"]["P 1"]

        def fallback(doc):
            del doc["machines"]["hosted"]["fallback"]

        def goal(doc):
            del doc["machines"]["hosted"]["goals"]["s"]

        def machine(doc):
            del doc["machines"]["hosted"]

        cases = [
            (scene_from_set, ['raised: ceiling hosted "P 1" s frame 5.0 -> none']),
            (processor, ['raised: ceiling hosted "P 1" s frame 5.0 -> 9.0']),
            (fallback, ['raised: ceiling hosted "fallback" s frame 9.0 -> none']),
            (goal, ["raised: goal hosted s frame 16.7 -> none"]),
            (
                machine,
                [
                    'raised: ceiling hosted "P 1" s frame 5.0 -> none',
                    'raised: ceiling hosted "fallback" s frame 9.0 -> none',
                    "raised: goal hosted s frame 16.7 -> none",
                ],
            ),
        ]
        for change, expected in cases:
            with self.subTest(change=change.__name__):
                repo, base = self.base_repo()
                doc = budgets()
                change(doc)
                repo.commit(budgets_doc=doc)
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertEqual(self.raised(result), expected)
                self.assertEqual(self.lines(result)[-1], f"ratchet: raised {len(expected)}")

    def test_new_processor_set_against_fallback(self):
        for value, code, expected in [
            (10.0, 1, ['raised: ceiling hosted "P 2" s frame 9.0 -> 10.0']),
            (8.0, 0, []),
        ]:
            with self.subTest(value=value):
                repo, base = self.base_repo()
                doc = budgets()
                doc["machines"]["hosted"]["processors"]["P 2"] = {"lines": [1], "ceilings": {"s": {"frame": value}}}
                repo.commit(budgets_doc=doc)
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                self.assertEqual(self.raised(result), expected)

    def test_new_keys_lines_and_schema_held(self):
        repo, base = self.base_repo()
        doc = budgets()
        doc["schema"] = 2
        doc["comment"] = "anything"
        hosted = doc["machines"]["hosted"]
        hosted["processors"]["P 1"]["lines"] = [1, 2]
        hosted["processors"]["P 1"]["ceilings"]["s"]["action"] = 3.0
        hosted["processors"]["P 1"]["ceilings"]["t"] = {"frame": 50.0}
        doc["machines"]["owner"] = {"goals": {"s": {"frame": 99}}}
        native_doc = native()
        native_doc["schemaVersion"] = 2
        repo.commit(native_doc, doc)
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.lines(result)[-1], f"ratchet: held (base {base[:7]})")

    def test_all_compares_each_first_parent_step(self):
        repo = self.new_repo()
        repo.commit(native(), budgets(), "c1")
        repo.commit(native(pinvoke=1), message="c2")
        c3 = repo.commit(native(pinvoke=2), message="c3")
        for args, env in [(("--all",), None), ((), "all")]:
            with self.subTest(args=args, env=env):
                result = run(repo, *args, gates_base=env)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertEqual(self.raised(result), [f"raised: native pinvoke 1 -> 2 at {c3[:7]}"])
                self.assertEqual(self.lines(result)[-1], "ratchet: raised 1")

    def test_all_held_counts_versions(self):
        repo = self.new_repo()
        c1 = repo.commit(native(), budgets(), "c1")
        repo.commit(native(pinvoke=1), message="c2")
        result = run(repo, "--all")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.lines(result)[-1], f"ratchet: held (3 versions since {c1[:7]})")

    def test_default_base(self):
        repo = self.new_repo()
        repo.commit(native(), budgets(), "c1")
        repo.git("checkout", "-q", "-b", "work")
        c2 = repo.commit(native(pinvoke=3), message="c2")
        result = run(repo)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertEqual(self.raised(result), ["raised: native pinvoke 2 -> 3"])
        repo.git("checkout", "-q", "master")
        repo.git("merge", "-q", "--ff-only", "work")
        result = run(repo)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertEqual(self.raised(result), [f"raised: native pinvoke 2 -> 3 at {c2[:7]}"])

    def test_base_flag_equals_env(self):
        repo, base = self.base_repo()
        repo.commit(native(pinvoke=3))
        flag = run(repo, "--base", base)
        env = run(repo, gates_base=base)
        self.assertEqual((flag.returncode, flag.stdout), (env.returncode, env.stdout))
        self.assertEqual(flag.returncode, 1)

    def test_refusals(self):
        def native_deleted(repo):
            repo.commit(native_doc=ABSENT)

        def native_files_list(repo):
            repo.commit({"schemaVersion": 1, "files": []})

        def set_without_ceilings(repo):
            doc = budgets()
            del doc["machines"]["hosted"]["processors"]["P 1"]["ceilings"]
            repo.commit(budgets_doc=doc)

        def ceiling_zero(repo):
            doc = budgets()
            doc["machines"]["hosted"]["processors"]["P 1"]["ceilings"]["s"]["frame"] = 0
            repo.commit(budgets_doc=doc)

        cases = [
            ("native deleted at HEAD", native_deleted, None, None),
            ("native files a list", native_files_list, None, None),
            ("budgets machines a list at the base", None, {"schema": 1, "machines": []}, None),
            ("set without ceilings", set_without_ceilings, None, None),
            ("ceiling zero", ceiling_zero, None, None),
            ("unknown base", lambda repo: repo.commit(native(pinvoke=1)), None, "0000000"),
            ("base is HEAD", lambda repo: repo.commit(native(pinvoke=1)), None, "HEAD"),
        ]
        for name, change, base_budgets, base_arg in cases:
            with self.subTest(case=name):
                repo = self.new_repo()
                base = repo.commit(native(), base_budgets if base_budgets is not None else budgets(), "base")
                if change is not None:
                    change(repo)
                else:
                    repo.commit(budgets_doc=budgets())
                result = run(repo, "--base", base_arg or base)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                err = result.stderr.strip().splitlines()
                self.assertEqual(len(err), 1, result.stderr)
                self.assertTrue(err[0].startswith("ratchet_held: "), err[0])
                self.assertFalse(any(line.startswith("ratchet:") for line in self.lines(result)), result.stdout)

    def test_git_failures_refuse(self):
        repo, base = self.base_repo()
        repo.commit(native(pinvoke=1))
        blob = repo.git("rev-parse", f"{base}:{NATIVE}")
        (repo.path / ".git" / "objects" / blob[:2] / blob[2:]).unlink()
        unreadable = run(repo, "--base", base)
        no_git = subprocess.run(
            [sys.executable, str(SCRIPT), "--repo", str(repo.path), "--base", base],
            capture_output=True,
            text=True,
            env=dict(os.environ, PATH=self._tmp.name),
            timeout=120,
        )
        for name, result in (("unreadable blob at the base", unreadable), ("no git on PATH", no_git)):
            with self.subTest(case=name):
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                err = result.stderr.strip().splitlines()
                self.assertEqual(len(err), 1, result.stderr)
                self.assertTrue(err[0].startswith("ratchet_held: git "), err[0])
                self.assertFalse(any(line.startswith("ratchet:") for line in self.lines(result)), result.stdout)

    def test_file_absent_at_base_is_not_compared(self):
        repo = self.new_repo()
        base = repo.commit(native(), None, "base")
        repo.commit(budgets_doc=budgets())
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.lines(result)[-1], f"ratchet: held (base {base[:7]})")


class RatchetRulingsTests(RepoCase):
    def ruled(self, result):
        return [line for line in self.lines(result) if line.startswith("ruled:")]

    def test_ruling_covers_a_rise(self):
        def ceiling(doc):
            doc["machines"]["hosted"]["processors"]["P 1"]["ceilings"]["s"]["frame"] = 6.0

        def goal(doc):
            del doc["machines"]["hosted"]["goals"]["s"]

        cases = [
            (
                "native\tpinvoke\t3\t2026-12-11\tOwner: allowed\n",
                native(pinvoke=3),
                None,
                "ruled: native pinvoke 2 -> 3 (2026-12-11)",
            ),
            (
                "ceiling\thosted\tP 1\ts\tframe\t6\t2026-12-11\tok\n",
                None,
                ceiling,
                'ruled: ceiling hosted "P 1" s frame 5.0 -> 6.0 (2026-12-11)',
            ),
            (
                "goal\thosted\ts\tframe\tnone\t2026-12-11\tok\n",
                None,
                goal,
                "ruled: goal hosted s frame 16.7 -> none (2026-12-11)",
            ),
        ]
        for ruling, native_doc, change, expected in cases:
            with self.subTest(expected=expected):
                repo, base = self.base_repo()
                doc = None
                if change is not None:
                    doc = budgets()
                    change(doc)
                repo.commit(native_doc, doc, files={RULINGS: ruling})
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(self.ruled(result), [expected])
                self.assertEqual(self.raised(result), [])
                self.assertEqual(self.lines(result)[-1], f"ratchet: held (base {base[:7]})")

    def test_ruling_with_another_value_does_not_cover(self):
        repo, base = self.base_repo()
        repo.commit(native(pinvoke=3), files={RULINGS: "native\tpinvoke\t4\t2026-12-11\tok\n"})
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertEqual(self.raised(result), ["raised: native pinvoke 2 -> 3"])
        self.assertEqual(self.ruled(result), [])

    def test_ruling_under_all(self):
        repo = self.new_repo()
        repo.commit(native(), budgets(), "c1")
        repo.commit(native(pinvoke=1), message="c2")
        c3 = repo.commit(
            native(pinvoke=2), message="c3", files={RULINGS: "native\tpinvoke\t2\t2026-12-11\tOwner: fine\n"}
        )
        result = run(repo, "--all")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.ruled(result), [f"ruled: native pinvoke 1 -> 2 at {c3[:7]} (2026-12-11)"])
        self.assertTrue(self.lines(result)[-1].startswith("ratchet: held ("), result.stdout)

    def test_comments_blank_and_absent_file(self):
        for files in ({RULINGS: "# a comment\n\n#native\tpinvoke\t3\t2026-12-11\tno\n"}, None):
            with self.subTest(files=files):
                repo, base = self.base_repo()
                repo.commit(native(pinvoke=3), files=files)
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertEqual(self.raised(result), ["raised: native pinvoke 2 -> 3"])

    def test_malformed_rulings(self):
        cases = [
            ("three fields", "native\tpinvoke\t3"),
            ("unknown kind", "width\tpinvoke\t3\t2026-12-11\tok"),
            ("day first date", "native\tpinvoke\t3\t11-12-2026\tok"),
            ("basic date", "native\tpinvoke\t3\t20261211\tok"),
            ("value not a number", "native\tpinvoke\tabc\t2026-12-11\tok"),
            ("native value none", "native\tpinvoke\tnone\t2026-12-11\tok"),
            ("empty words", "native\tpinvoke\t3\t2026-12-11\t"),
        ]
        for name, line in cases:
            with self.subTest(case=name):
                repo, base = self.base_repo()
                repo.commit(native(pinvoke=3), files={RULINGS: f"# header\n{line}\n"})
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                err = result.stderr.strip().splitlines()
                self.assertEqual(len(err), 1, result.stderr)
                prefix = f"ratchet_held: {RULINGS} line 2: "
                self.assertTrue(err[0].startswith(prefix) and len(err[0]) > len(prefix), err[0])
                self.assertFalse(any(line.startswith("ratchet:") for line in self.lines(result)), result.stdout)

    def test_counting_rules_note(self):
        note = f"note: counting rules changed: {RULE_FILE}"
        for native_doc, code in ((None, 0), (native(pinvoke=3), 1)):
            with self.subTest(code=code):
                repo = self.new_repo()
                base = repo.commit(native(), budgets(), "base", files={RULE_FILE: "class A {}\n"})
                repo.commit(native_doc, files={RULE_FILE: "class A { int b; }\n"})
                result = run(repo, "--base", base)
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                self.assertIn(note, self.lines(result))
                self.assertLess(self.lines(result).index(note), len(self.lines(result)) - 1)
                every = run(repo, "--all")
                self.assertEqual(every.returncode, code, every.stdout + every.stderr)
                self.assertFalse(any(line.startswith("note: counting rules changed") for line in self.lines(every)))

    def test_uncommitted_ruling_does_not_cover(self):
        repo, base = self.base_repo()
        repo.commit(native(pinvoke=3))
        repo.write(RULINGS, "native\tpinvoke\t3\t2026-12-11\tOwner: allowed\n")
        result = run(repo, "--base", base)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertEqual(self.raised(result), ["raised: native pinvoke 2 -> 3"])


if __name__ == "__main__":
    unittest.main()
