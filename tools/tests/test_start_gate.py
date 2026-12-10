import contextlib
import datetime
import importlib.util
import io
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "gates", "start_gate.py")
CONFIRMATIONS = os.path.join("tools", "gates", "finished-programmes.txt")
GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "gates",
    "GIT_AUTHOR_EMAIL": "gates@example.invalid",
    "GIT_COMMITTER_NAME": "gates",
    "GIT_COMMITTER_EMAIL": "gates@example.invalid",
}
START = datetime.datetime(2026, 1, 1, 10, 0, tzinfo=datetime.timezone.utc)
T = START + datetime.timedelta(days=1)
ROADMAP = "docs/dforge/roadmaps/framework-improvement.md"


def load_gate():
    spec = importlib.util.spec_from_file_location("start_gate", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class Repo:
    """A throwaway repository whose commits and ref updates carry exact, increasing times (C9)."""

    def __init__(self, branch="master"):
        self.dir = tempfile.mkdtemp(prefix="start-gate-")
        self.clock = START
        self.git("init", "-q", "-b", branch)
        self.git("config", "core.logAllRefUpdates", "true")

    def close(self):
        shutil.rmtree(self.dir, ignore_errors=True)

    def tick(self, when=None):
        self.clock = when if when is not None else self.clock + datetime.timedelta(minutes=1)
        return self.clock

    def git(self, *args, when=None):
        stamp = f"{int(self.tick(when).timestamp())} +0000"
        env = {**os.environ, **GIT_ENV, "GIT_AUTHOR_DATE": stamp, "GIT_COMMITTER_DATE": stamp}
        return subprocess.run(["git", "-C", self.dir, *args], check=True, capture_output=True, text=True, timeout=60,
                              env=env).stdout

    def write(self, relative, text="x\n"):
        path = os.path.join(self.dir, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)

    def commit(self, message="change", when=None):
        self.git("add", "-A")
        self.git("commit", "-q", "--allow-empty", "-m", message, when=when)
        return self.sha("HEAD")

    def sha(self, rev):
        return self.git("rev-parse", rev).strip()

    def run(self, *args, gates_base=None):
        env = {key: value for key, value in os.environ.items() if key != "GATES_BASE"}
        if gates_base is not None:
            env["GATES_BASE"] = gates_base
        return subprocess.run([sys.executable, SCRIPT, "--repo", self.dir, *args], capture_output=True, text=True,
                              timeout=60, env={**env, **GIT_ENV})


def at(minutes):
    return T + datetime.timedelta(minutes=minutes)


def stamp(when):
    return when.strftime("%Y-%m-%dT%H:%M:%SZ")


def register_path(name):
    return f"docs/dforge/registers/{name}.md"


def spec_path(name):
    return f"docs/dforge/specs/{name}.md"


class ProgrammeRepo(Repo):
    """A repository holding the roadmap and its registers; spec rows are kept in memory and written on save."""

    def __init__(self, registers):
        super().__init__()
        self.rows = {name: [] for name in registers}
        self.covers = {name: [] for name in registers}
        rows = "".join(f"| M{i} | m | e | {register_path(name)} | open | - |\n" for i, name in enumerate(registers))
        self.write(ROADMAP, "# Roadmap\n\n| M | Name | Exit criteria | Register | State | Note |\n"
                            "|---|---|---|---|---|---|\n" + rows + "\nAfter the table.\n")
        self.save_registers()

    def save_registers(self):
        for name, rows in self.rows.items():
            covers = "".join(f"**Covers:** {path}\n" for path in self.covers[name])
            table = "".join(f"| {i} | item | {path} | A1 | planned | - |\n" for i, path in enumerate(rows, 1))
            header = "| # | Item | Assigned | Acceptance | State | Note |\n|---|---|---|---|---|---|\n"
            self.write(register_path(name), f"# {name}\n\n{covers}\n{header}{table}")

    def spec(self, name, register="r1"):
        path = spec_path(name)
        self.write(path, f"# {name}\n")
        if register is not None:
            self.rows[register].append(path)
            self.save_registers()
        return path

    def gate(self, when=None):
        self.write("tools/gates/start_gate.py", "# the gate\n")
        return self.commit("gate", when=when)

    def move_master(self, when, parent="refs/heads/master"):
        tree = self.git("rev-parse", f"{parent}^{{tree}}").strip()
        commit = self.git("commit-tree", tree, "-p", parent, "-m", "master moves", when=when).strip()
        self.git("update-ref", "-m", "master moves", "refs/heads/master", commit, when=when)
        return commit


def programme(test, registers=("r1",), master_specs=(), gate=True):
    """master holds the roadmap, its registers, the given specs (in r1) and, unless told not to, the gate commit;
    HEAD is feat/x at master. Every commit here is dated before T."""
    repo = ProgrammeRepo(registers)
    test.addCleanup(repo.close)
    for name in master_specs:
        repo.spec(name)
    repo.commit("programme")
    if gate:
        repo.gate()
    repo.git("switch", "-q", "-c", "feat/x")
    return repo


class StartModeTests(unittest.TestCase):
    def repo(self, branch="master"):
        repo = Repo(branch)
        self.addCleanup(repo.close)
        return repo

    def branched(self):
        repo = self.repo()
        repo.write("README.md", "base\n")
        repo.commit("base")
        repo.git("switch", "-q", "-c", "feat/x")
        return repo

    def test_ready_when_head_holds_master(self):
        repo = self.branched()
        repo.write("README.md", "changed\n")
        repo.commit()
        result = repo.run("--start")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("start gate: ready (1 changed paths)\n", result.stdout)

    def test_refuses_when_master_is_ahead(self):
        repo = self.branched()
        repo.git("switch", "-q", "master")
        repo.write("other.md")
        master = repo.commit("ahead")
        repo.git("switch", "-q", "feat/x")
        result = repo.run("--start")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(f"master {master} is not in HEAD: merge master first", result.stdout.splitlines()[0])
        self.assertNotIn("start gate: ready", result.stdout)

    def test_owned_path_fails(self):
        rows = [
            ("src/Darkraise/Imaging/A.cs", "media"),
            ("src/Darkraise.Win32UI/Imaging/A.cs", "media"),
            ("src/Darkraise.Imaging.Editor/A.cs", "media"),
            ("src/Darkraise/Data/A.cs", "data"),
            ("src/Darkraise.DataProvider.EFCore.Sqlite/A.cs", "data"),
            ("src/Darkraise.Jobs.EFCore/A.cs", "data"),
        ]
        for path, programme in rows:
            with self.subTest(path=path):
                repo = self.branched()
                repo.write(path)
                repo.commit()
                result = repo.run("--start")
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                self.assertEqual(f"owned: {path} ({programme}, not confirmed finished)\n", result.stdout)

    def test_moved_out_of_owned_folder_fails(self):
        repo = self.repo()
        repo.write("src/Darkraise/Data/X.cs", "class X {}\n")
        repo.commit("base")
        repo.git("switch", "-q", "-c", "feat/x")
        os.makedirs(os.path.join(repo.dir, "src", "Darkraise", "Other"))
        repo.git("mv", "src/Darkraise/Data/X.cs", "src/Darkraise/Other/X.cs")
        repo.commit("move")
        result = repo.run("--start")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("owned: src/Darkraise/Data/X.cs (data, not confirmed finished)\n", result.stdout)

    def test_unowned_paths_pass(self):
        for path in ["tests/Darkraise.Tests/Imaging/A.cs", "tests/Darkraise.Imaging.Testing/A.cs",
                     "tests/Darkraise.Tests/Data/A.cs", "src/Darkraise/DataProvider/A.cs",
                     "src/Darkraise/Jobs/Storage/Database/A.cs"]:
            with self.subTest(path=path):
                repo = self.branched()
                repo.write(path)
                repo.commit()
                result = repo.run("--start")
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertEqual("start gate: ready (1 changed paths)\n", result.stdout)

    def test_confirmation_passes_and_is_printed(self):
        repo = self.branched()
        repo.write("src/Darkraise/Data/X.cs")
        repo.write(CONFIRMATIONS, '# header\ndata 2026-12-10 "data is done"\n')
        repo.commit()
        result = repo.run("--start")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(['owned: 1 paths under data, confirmed 2026-12-10 "data is done"',
                          "start gate: ready (2 changed paths)"], result.stdout.splitlines())

    def test_confirmation_must_match_and_be_committed(self):
        with self.subTest("other programme confirmed"):
            repo = self.branched()
            repo.write("src/Darkraise/Data/X.cs")
            repo.write(CONFIRMATIONS, 'media 2026-12-10 "x"\n')
            repo.commit()
            result = repo.run("--start")
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertIn("owned: src/Darkraise/Data/X.cs (data, not confirmed finished)", result.stdout.splitlines())
        with self.subTest("confirmation not committed"):
            repo = self.branched()
            repo.write("src/Darkraise/Data/X.cs")
            repo.commit()
            repo.write(CONFIRMATIONS, 'data 2026-12-10 "x"\n')
            result = repo.run("--start")
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertEqual("owned: src/Darkraise/Data/X.cs (data, not confirmed finished)\n", result.stdout)

    def test_malformed_confirmations_exit_2(self):
        gate = load_gate()
        rows = [
            ('video 2026-12-10 "x"\n', 1, "unknown programme"),
            ('# header\ndata 2026-13-40 "x"\n', 2, "bad date"),
            ("data 2026-12-10 x\n", 1, "missing quotes"),
            ('data 2026-12-10 "x"\n\ndata 2026-12-11 "y"\n', 3, "duplicate programme data"),
        ]
        for text, number, reason in rows:
            with self.subTest(reason=reason):
                with self.assertRaises(gate.GateError) as caught:
                    gate.parse_confirmations(text)
                self.assertTrue(str(caught.exception).startswith(f"line {number}"), str(caught.exception))
                self.assertIn(reason, str(caught.exception))
        with self.subTest("committed file"):
            repo = self.branched()
            repo.write(CONFIRMATIONS, 'video 2026-12-10 "x"\n')
            repo.commit()
            result = repo.run("--start")
            self.assertEqual(2, result.returncode, result.stdout + result.stderr)
            self.assertEqual("start_gate: tools/gates/finished-programmes.txt line 1: unknown programme\n",
                             result.stderr)

    def test_no_master_exit_2(self):
        repo = self.repo("main")
        repo.write("README.md")
        repo.commit()
        result = repo.run("--start")
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertEqual("start_gate: no master branch\n", result.stderr)

    def test_tracked_file_parses(self):
        with open(os.path.join(ROOT, CONFIRMATIONS), encoding="utf-8") as handle:
            self.assertEqual({}, load_gate().parse_confirmations(handle.read()))

    def test_start_writes_nothing(self):
        def state(repo):
            return [repo.git("status", "--porcelain"), repo.git("for-each-ref"), repo.git("reflog", "show", "master")]

        for owned in (True, False):
            for args in (("--start",), ()):
                with self.subTest(owned=owned, args=args):
                    repo = programme(self)
                    repo.spec("b")
                    repo.write("src/Darkraise/Data/X.cs" if owned else "README.md", "changed\n")
                    repo.commit(when=at(10))
                    before = state(repo)
                    result = repo.run(*args)
                    self.assertEqual(1 if owned else 0, result.returncode, result.stdout + result.stderr)
                    self.assertEqual(before, state(repo))



def miss_line(spec, first, when, master, since):
    return (f"spec {spec_path(spec)}: first commit {first} at {stamp(when)} lacks master {master}, "
            f"there since {stamp(since)}")


class MergeModeTests(unittest.TestCase):
    def met(self, judged, skipped, changed):
        return f"start gate: met ({judged} specs judged, {skipped} skipped, {changed} changed paths)\n"

    def spec_miss(self):
        repo = programme(self)
        master = repo.move_master(at(5))
        repo.spec("b")
        first = repo.commit("b", when=at(10))
        return repo, first, master

    def test_met_with_counts(self):
        repo = programme(self, registers=("r1", "r2"), master_specs=("a",))
        repo.spec("b", "r2")
        repo.commit("b", when=at(10))
        result = repo.run()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(self.met(1, 1, 2), result.stdout)

    def test_spec_miss(self):
        repo, first, master = self.spec_miss()
        result = repo.run()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(miss_line("b", first, at(10), master, at(5)) + "\n", result.stdout)

    def test_fast_forward_after_the_spec_does_not_fail(self):
        repo = programme(self)
        tree = repo.git("rev-parse", "HEAD^{tree}").strip()
        side = repo.git("commit-tree", tree, "-p", "HEAD", "-m", "side 1", when=at(1)).strip()
        side = repo.git("commit-tree", tree, "-p", side, "-m", "side 2", when=at(2)).strip()
        repo.spec("b")
        repo.commit("b", when=at(10))
        repo.git("update-ref", "-m", "fast-forward", "refs/heads/master", side, when=at(20))
        result = repo.run()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(self.met(1, 0, 2), result.stdout)

    def test_cutoff_by_the_gate_tree(self):
        with self.subTest("spec in the gate commit's tree"):
            repo = programme(self, gate=False)
            repo.move_master(at(2))
            repo.spec("c")
            repo.commit("c", when=at(3))
            repo.gate(when=at(4))
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(0, 1, 3), result.stdout)
        with self.subTest("spec merged from a side branch cut before the gate"):
            repo = programme(self, gate=False)
            repo.git("branch", "side")
            repo.gate(when=at(4))
            master = repo.move_master(at(11))
            repo.git("switch", "-q", "side")
            repo.spec("d")
            first = repo.commit("d", when=at(12))
            repo.git("switch", "-q", "feat/x")
            repo.git("merge", "-q", "--no-edit", "side", when=at(13))
            result = repo.run()
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertEqual(miss_line("d", first, at(12), master, at(11)) + "\n", result.stdout)

    def test_cutoff_uses_the_oldest_gate_add(self):
        repo = programme(self)
        master = repo.move_master(at(5))
        repo.git("rm", "-q", "tools/gates/start_gate.py")
        repo.commit("gate removed", when=at(6))
        repo.spec("b")
        first = repo.commit("b", when=at(10))
        repo.gate(when=at(11))
        result = repo.run()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(miss_line("b", first, at(10), master, at(5)) + "\n", result.stdout)

    def test_first_commit_is_the_earliest_add(self):
        def two_adds(earliest_holds):
            """b is added on a side branch at at(10) and on feat/x at at(20), then the side is merged."""
            repo = programme(self)
            repo.rows["r1"].append(spec_path("b"))
            repo.save_registers()
            repo.commit("row", when=at(1))
            early = repo.move_master(at(5))
            if earliest_holds:
                repo.git("merge", "-q", "--no-edit", early, when=at(6))
            repo.git("switch", "-q", "-c", "side")
            repo.write(spec_path("b"), "# b\n")
            side = repo.commit("b on the side", when=at(10))
            repo.git("switch", "-q", "feat/x")
            late = repo.move_master(at(15)) if earliest_holds else early
            if not earliest_holds:
                repo.git("merge", "-q", "--no-edit", early, when=at(16))
            repo.write(spec_path("b"), "# b\n")
            repo.commit("b on feat/x", when=at(20))
            repo.git("merge", "-q", "--no-edit", "side", when=at(21))
            return repo, side, early, late

        with self.subTest("the earliest add holds master, a later one does not"):
            repo, _, _, _ = two_adds(earliest_holds=True)
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(1, 0, 2), result.stdout)
        with self.subTest("the earliest add lacks master, a later one holds it"):
            repo, side, early, _ = two_adds(earliest_holds=False)
            result = repo.run()
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertEqual(miss_line("b", side, at(10), early, at(5)) + "\n", result.stdout)

    def test_epic_spec_set(self):
        def baseline():
            repo = programme(self)
            repo.spec("b")
            repo.commit("b", when=at(1))
            repo.move_master(at(5))
            return repo

        with self.subTest("named only by a Covers line"):
            repo = baseline()
            repo.spec("e", register=None)
            repo.covers["r1"].append(spec_path("e"))
            repo.save_registers()
            repo.commit("e", when=at(10))
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(1, 0, 3), result.stdout)
        with self.subTest("named by a register the roadmap does not name"):
            repo = baseline()
            repo.spec("e", register=None)
            repo.write(register_path("other"), "| # | Item | Assigned | Acceptance | State | Note |\n"
                                               "|---|---|---|---|---|---|\n"
                                               "| 1 | i | docs/dforge/specs/e.md | - | - | - |\n")
            repo.commit("e", when=at(10))
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(1, 0, 4), result.stdout)
        with self.subTest("named by an uncommitted register row"):
            repo = baseline()
            repo.spec("e", register=None)
            repo.commit("e", when=at(10))
            repo.rows["r1"].append(spec_path("e"))
            repo.save_registers()
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(1, 0, 3), result.stdout)

    def test_merged_spec_and_head_at_master(self):
        with self.subTest("spec in master, reflog empty"):
            repo = programme(self, master_specs=("a",))
            repo.write("README.md")
            repo.commit(when=at(10))
            repo.git("reflog", "expire", "--expire=all", "refs/heads/master")
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(0, 1, 1), result.stdout)
        with self.subTest("HEAD at master"):
            repo = programme(self, master_specs=("a",))
            result = repo.run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual(self.met(0, 1, 0), result.stdout)

    def test_same_second_move_counts_after(self):
        repo = programme(self)
        repo.spec("b")
        repo.commit("b", when=at(10))
        repo.move_master(at(10))
        result = repo.run()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(self.met(1, 0, 2), result.stdout)

    def test_renamed_spec_counts_from_the_rename(self):
        for holds in (True, False):
            with self.subTest(holds_master=holds):
                repo = programme(self)
                repo.git("switch", "-q", "master")
                repo.write(spec_path("old"))
                old = repo.commit("old", when=at(1))
                repo.git("switch", "-q", "feat/x")
                master = repo.move_master(at(5))
                repo.git("merge", "-q", "--ff-only", master if holds else old)
                repo.git("mv", spec_path("old"), spec_path("b"))
                repo.rows["r1"].append(spec_path("b"))
                repo.save_registers()
                first = repo.commit("rename", when=at(10))
                result = repo.run()
                if holds:
                    self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                    self.assertEqual(self.met(1, 0, 3), result.stdout)
                else:
                    self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                    self.assertEqual(miss_line("b", first, at(10), master, at(5)) + "\n", result.stdout)

    def owned_branch(self, confirmation=None):
        repo = programme(self)
        repo.spec("b")
        repo.write("src/Darkraise/Imaging/A.cs")
        if confirmation is not None:
            repo.write(CONFIRMATIONS, confirmation)
        repo.commit("b", when=at(10))
        return repo

    def test_owned_in_default_mode(self):
        result = self.owned_branch().run()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("owned: src/Darkraise/Imaging/A.cs (media, not confirmed finished)\n", result.stdout)

    def test_confirmation_in_default_mode(self):
        with self.subTest("media confirmed"):
            result = self.owned_branch('media 2026-12-10 "media is done"\n').run()
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual('owned: 1 paths under media, confirmed 2026-12-10 "media is done"\n' + self.met(1, 0, 4),
                             result.stdout)
        with self.subTest("only data confirmed"):
            result = self.owned_branch('data 2026-12-10 "x"\n').run()
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertEqual("owned: src/Darkraise/Imaging/A.cs (media, not confirmed finished)\n", result.stdout)
        with self.subTest("malformed"):
            result = self.owned_branch('video 2026-12-10 "x"\n').run()
            self.assertEqual(2, result.returncode, result.stdout + result.stderr)
            self.assertEqual("start_gate: tools/gates/finished-programmes.txt line 1: unknown programme\n",
                             result.stderr)

    def test_default_mode_no_master_exit_2(self):
        repo = Repo("main")
        self.addCleanup(repo.close)
        repo.write("README.md")
        repo.commit()
        result = repo.run()
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertEqual("start_gate: no master branch\n", result.stderr)

    def test_gates_base_is_ignored(self):
        green = programme(self)
        green.spec("b")
        green.commit("b", when=at(10))
        red = self.spec_miss()[0]
        for name, repo, codes in (("green", green, (0, 0)), ("red", red, (1, 1))):
            for args, code in ((("--start",), codes[0]), ((), codes[1])):
                with self.subTest(repo=name, args=args):
                    runs = [repo.run(*args, gates_base=base) for base in (None, repo.sha("HEAD~1"), "all")]
                    self.assertEqual(code, runs[0].returncode, runs[0].stdout + runs[0].stderr)
                    self.assertEqual({(r.returncode, r.stdout) for r in runs}, {(runs[0].returncode, runs[0].stdout)})

    def test_start_runs_no_spec_check(self):
        repo, first, master = self.spec_miss()
        repo.git("merge", "-q", "--no-edit", "master", when=at(20))
        result = repo.run("--start")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("start gate: ready (2 changed paths)\n", result.stdout)
        result = repo.run()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(miss_line("b", first, at(10), master, at(5)) + "\n", result.stdout)

    def test_both_findings(self):
        repo = programme(self)
        master = repo.move_master(at(5))
        repo.spec("b")
        repo.write("src/Darkraise/Imaging/A.cs")
        first = repo.commit("b", when=at(10))
        result = repo.run()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["owned: src/Darkraise/Imaging/A.cs (media, not confirmed finished)",
                          miss_line("b", first, at(10), master, at(5))], result.stdout.splitlines())

    def test_default_exit_2(self):
        def judged(owned=False):
            repo = programme(self, registers=("r1", "r2"))
            repo.spec("b")
            if owned:
                repo.write("src/Darkraise/Imaging/A.cs")
            repo.commit("b", when=at(10))
            return repo

        def expired(owned=False):
            repo = judged(owned)
            repo.git("reflog", "expire", "--expire=all", "refs/heads/master")
            return repo

        def removed(path):
            repo = judged()
            repo.git("rm", "-q", path)
            repo.commit("remove", when=at(11))
            return repo

        def no_spec():
            repo = programme(self)
            repo.write("README.md")
            repo.commit(when=at(10))
            return repo

        def assigned(row):
            repo = programme(self)
            repo.spec("b", register=None)
            repo.write(register_path("r1"), row)
            repo.commit("b", when=at(10))
            return repo

        def never_committed():
            repo = programme(self)
            repo.rows["r1"].append(spec_path("x"))
            repo.save_registers()
            repo.commit("row", when=at(10))
            return repo

        reflog = f"master's reflog has no entry before {stamp(at(10))} (docs/dforge/specs/b.md)"
        rows = [
            ("reflog expired", expired, reflog, ""),
            ("register missing", lambda: removed(register_path("r2")),
             f"cannot read {register_path('r2')} at HEAD", ""),
            ("roadmap missing", lambda: removed(ROADMAP), f"cannot read {ROADMAP} at HEAD", ""),
            ("no epic spec", no_spec, "no epic spec named in the programme's registers", ""),
            ("spec never committed", never_committed, "docs/dforge/specs/x.md is not in HEAD's history", ""),
            ("Assigned cell not a bare path",
             lambda: assigned("| # | Item | Assigned |\n|---|---|---|\n| 1 | i | `docs/dforge/specs/b.md` |\n"),
             f"{register_path('r1')}: Assigned cell `docs/dforge/specs/b.md` is not a bare spec path", ""),
            ("register without an Assigned column", lambda: assigned("| # | Item | Owner |\n|---|---|---|\n| 1 | i | x |\n"),
             f"{register_path('r1')} has no Assigned column", ""),
            ("owned and reflog expired", lambda: expired(owned=True), reflog,
             "owned: src/Darkraise/Imaging/A.cs (media, not confirmed finished)\n"),
        ]
        for name, build, cause, stdout in rows:
            with self.subTest(name):
                result = build().run()
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertEqual(f"start_gate: {cause}\n", result.stderr)
                self.assertEqual(stdout, result.stdout)

    def test_git_errors_exit_2(self):
        gate = load_gate()
        repo, _, _ = self.spec_miss()
        real = gate.run_git

        def broken_ancestry(repo_dir, *args):
            if args[:2] == ("merge-base", "--is-ancestor"):
                return subprocess.CompletedProcess(["git", *args], 128, "", "fatal: bad object\n")
            return real(repo_dir, *args)

        for mode in ([], ["--start"]):
            with self.subTest(f"an ancestry check git cannot answer is not 'not an ancestor' ({mode or 'default'})"):
                stdout, stderr = io.StringIO(), io.StringIO()
                with mock.patch.object(gate, "run_git", broken_ancestry), \
                        contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
                    code = gate.main([*mode, "--repo", repo.dir])
                self.assertEqual(2, code, stdout.getvalue())
                self.assertEqual("", stdout.getvalue())
                self.assertRegex(stderr.getvalue(), r"^start_gate: git merge-base --is-ancestor \S+ \S+ failed: fatal: bad object")
        for name, error in (("timeout", subprocess.TimeoutExpired("git", 120)), ("no git", FileNotFoundError("git"))):
            with self.subTest(name):
                stdout, stderr = io.StringIO(), io.StringIO()
                with mock.patch.object(gate.subprocess, "run", side_effect=error), \
                        contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
                    code = gate.main(["--repo", repo.dir])
                self.assertEqual(2, code)
                self.assertEqual("", stdout.getvalue())
                self.assertTrue(stderr.getvalue().startswith("start_gate: git rev-parse --verify --quiet"),
                                stderr.getvalue())


if __name__ == "__main__":
    unittest.main()
