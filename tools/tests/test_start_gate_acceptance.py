"""Acceptance tests of the start gate (docs/dforge/specs/2026-12-10-start-gate-design.md, A1 to A17).

Every test builds throwaway repositories under a temporary directory and runs the gate on them through its command
line only. Times are controlled through GIT_COMMITTER_DATE (it also sets the time of a reflog entry), and the owner's
git configuration is never read.

A test method is named test_a<n>_<words>; the first line of its docstring starts with A<n>:, which `-v` prints.
"""

import datetime
import hashlib
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GATE = os.path.join(ROOT, "tools", "gates", "start_gate.py")
TESTS = os.path.join(ROOT, "tools", "tests")

T0 = 1_700_000_000
ROADMAP = "docs/dforge/roadmaps/framework-improvement.md"
REG1 = "docs/dforge/registers/r1.md"
REG2 = "docs/dforge/registers/r2.md"
FINISHED = "tools/gates/finished-programmes.txt"
HEADER = '# Programmes the owner confirmed finished.\n# Format: <programme> <YYYY-MM-DD> "<words>"\n'
GATE_PATH = "tools/gates/start_gate.py"


def spec(name):
    return f"docs/dforge/specs/{name}.md"


def iso(n):
    return datetime.datetime.fromtimestamp(T0 + n, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")


def roadmap_text(registers):
    rows = "".join(f"| M{i + 1} | Name | Exit | {reg} | open | - |\n" for i, reg in enumerate(registers))
    return "# Roadmap\n\n| M | Name | Exit criteria | Register | State | Note |\n|---|---|---|---|---|---|\n" + rows


def register_text(specs, covers="-"):
    rows = "| 1 | Plan item | docs/dforge/plans/p.md | R1 | doing | - |\n| 2 | Open item | Architecture record | R2 | open | - |\n"
    for i, name in enumerate(specs):
        rows += f"| {i + 3} | Item | {spec(name)} | R1 | doing | - |\n"
    return (
        "# Register\n\n**Source:** roadmap\n"
        f"**Covers:** {covers}\n\n"
        "| # | Item | Assigned | Acceptance | State | Note |\n|---|---|---|---|---|---|\n" + rows
    )


def standard_files(specs, covers="-", finished=HEADER, registers=(REG1,)):
    files = {ROADMAP: roadmap_text(registers), REG1: register_text(specs, covers), "README.md": "readme\n"}
    if finished is not None:
        files[FINISHED] = finished
    return files


class Result:
    def __init__(self, proc):
        self.rc = proc.returncode
        self.out = proc.stdout
        self.err = proc.stderr

    def lines(self):
        return self.out.splitlines()

    def line_with(self, *needles):
        for line in self.lines():
            if all(n in line for n in needles):
                return line
        return None

    def triple(self):
        return (self.rc, self.out, self.err)

    def __repr__(self):
        return f"rc={self.rc}\nstdout:\n{self.out}\nstderr:\n{self.err}"


class Repo:
    def __init__(self, test, scratch=False):
        self.test = test
        base = tempfile.mkdtemp(prefix="sg-acc-")
        test.addCleanup(shutil.rmtree, base, True)
        self.base = base
        self.path = os.path.join(base, "repo")
        os.makedirs(self.path)
        os.makedirs(os.path.join(base, "home"))
        self.env = {
            "PATH": os.environ.get("PATH", ""),
            "HOME": os.path.join(base, "home"),
            "GIT_CONFIG_GLOBAL": "/dev/null",
            "GIT_CONFIG_NOSYSTEM": "1",
            "GIT_AUTHOR_NAME": "QA",
            "GIT_AUTHOR_EMAIL": "qa@example.invalid",
            "GIT_COMMITTER_NAME": "QA",
            "GIT_COMMITTER_EMAIL": "qa@example.invalid",
            "TZ": "UTC",
            "LC_ALL": "C",
        }
        self.git("init", "-q", "-b", "master")
        if scratch:
            self.git("symbolic-ref", "HEAD", "refs/heads/scratch")

    def git(self, *args, when=None):
        env = dict(self.env)
        if when is not None:
            env["GIT_COMMITTER_DATE"] = f"{T0 + when} +0000"
            env["GIT_AUTHOR_DATE"] = f"{T0 + when} +0000"
        proc = subprocess.run(
            ["git", "-C", self.path, *args], env=env, capture_output=True, text=True, timeout=60
        )
        if proc.returncode != 0:
            raise AssertionError(f"git {' '.join(args)} failed: {proc.stderr}")
        return proc.stdout.strip()

    def write(self, rel, text):
        full = os.path.join(self.path, rel)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8") as handle:
            handle.write(text)

    def commit(self, when, message, files=None, delete=()):
        for rel, text in (files or {}).items():
            self.write(rel, text)
        for rel in delete:
            self.git("rm", "-q", "-f", "--", rel)
        self.git("add", "-f", "--all")
        self.git("commit", "-q", "--allow-empty", "-m", message, when=when)
        return self.git("rev-parse", "HEAD")

    def rev(self, name):
        return self.git("rev-parse", name)

    def switch(self, name, create=False, start=None):
        args = ["switch", "-q"]
        if create:
            args += ["-c", name]
            if start:
                args.append(start)
        else:
            args.append(name)
        self.git(*args)

    def advance_master(self, when_commit, when_move, files=None, message="master work"):
        """A new commit on top of master and a move of master's reflog to it, from a branch other than master."""
        current = self.git("symbolic-ref", "--short", "HEAD")
        assert current != "master"
        self.git("switch", "-q", "-c", "side-tmp", "master")
        sha = self.commit(when_commit, message, files or {f"master-{when_commit}.txt": f"{when_commit}\n"})
        self.git("switch", "-q", current)
        self.git("update-ref", "-m", "fast-forward", "refs/heads/master", sha, when=when_move)
        self.git("branch", "-q", "-D", "side-tmp")
        return sha

    def merge(self, other, when, message="merge"):
        self.git("merge", "-q", "--no-ff", "-m", message, other, when=when)
        return self.rev("HEAD")

    def gate(self, *args, env=None):
        env_all = dict(self.env)
        env_all.update(env or {})
        proc = subprocess.run(
            [sys.executable, GATE, "--repo", self.path, *args],
            env=env_all,
            cwd=self.base,
            capture_output=True,
            text=True,
            timeout=120,
        )
        return Result(proc)

    def seed(self, when, specs, **kwargs):
        files = standard_files(specs, **kwargs)
        return self.commit(when, "seed", files)


def owned_repo(test, finished=HEADER, changes=None, moves=(), extra_master=None):
    """A branch at master (which holds the judged-free spec x and some owned files) with one commit of changes."""
    repo = Repo(test)
    files = standard_files(["x"], finished=finished)
    files[spec("x")] = "spec x\n"
    files["src/Darkraise/Imaging/Old.cs"] = "old media\n"
    files["src/Darkraise/Data/Old.cs"] = "old data\n"
    files.update(extra_master or {})
    repo.commit(10, "seed", files)
    repo.switch("epic", create=True)
    for old, new in moves:
        os.makedirs(os.path.dirname(os.path.join(repo.path, new)), exist_ok=True)
        repo.git("mv", old, new)
    repo.commit(20, "epic change", changes or {})
    return repo


def green_repo(test):
    """Two judged specs, each committed after the master commit current at its time; three changed paths."""
    repo = Repo(test)
    repo.seed(10, ["a", "b"])
    repo.switch("epic", create=True)
    repo.advance_master(20, 20)
    repo.merge("master", 30)
    repo.commit(40, "spec a", {spec("a"): "spec a\n"})
    repo.advance_master(50, 50)
    repo.merge("master", 60)
    repo.commit(70, "spec b", {spec("b"): "spec b\n", "docs/notes.md": "notes\n"})
    return repo


def red_repo(test, owned=None):
    """Spec a lacks master commit M1 (master reached it at t=20); returns (repo, spec commit, M1)."""
    repo = Repo(test)
    repo.seed(10, ["a"])
    repo.switch("epic", create=True)
    m1 = repo.advance_master(20, 20)
    files = {spec("a"): "spec a\n"}
    files.update(owned or {})
    sha = repo.commit(40, "spec a", files)
    return repo, sha, m1


def tracked_state(path):
    """Hashes of the working tree and of the index, HEAD, refs and reflogs under .git."""
    state = {}
    git_dir = os.path.join(path, ".git")
    for root, dirs, files in os.walk(path):
        rel_root = os.path.relpath(root, path)
        if rel_root == ".git" or rel_root.startswith(".git" + os.sep):
            keep = (
                rel_root == ".git"
                or rel_root.startswith(os.path.join(".git", "refs"))
                or rel_root.startswith(os.path.join(".git", "logs"))
            )
            if not keep:
                dirs[:] = []
                continue
        for name in files:
            full = os.path.join(root, name)
            rel = os.path.relpath(full, path)
            if rel.startswith(".git" + os.sep) and not (
                rel.startswith(os.path.join(".git", "refs"))
                or rel.startswith(os.path.join(".git", "logs"))
                or rel in (os.path.join(".git", "index"), os.path.join(".git", "HEAD"), os.path.join(".git", "packed-refs"))
            ):
                continue
            with open(full, "rb") as handle:
                state[rel] = hashlib.sha256(handle.read()).hexdigest()
    assert os.path.isdir(git_dir)
    return state


class StartGateAcceptance(unittest.TestCase):
    def assertMet(self, result, **counts):
        self.assertEqual(result.rc, 0, repr(result))
        self.assertIn("start gate: met", result.out)

    def assertStderrPrefixed(self, result):
        self.assertTrue(
            any(line.startswith("start_gate:") for line in result.err.splitlines()),
            repr(result),
        )

    def test_a1_met_with_true_counts(self):
        """A1: judged specs after their master commit, no owned change: met with the true counts, exit 0."""
        repo = green_repo(self)
        result = repo.gate()
        self.assertEqual(result.rc, 0, repr(result))
        self.assertIn("start gate: met (2 specs judged, 0 skipped, 3 changed paths)", result.out, repr(result))
        self.assertIsNone(result.line_with("spec docs/"), repr(result))
        self.assertIsNone(result.line_with("not confirmed finished"), repr(result))

    def test_a2_spec_lacking_master_fails(self):
        """A2: a spec whose first commit lacks the master commit current at its time fails, naming the four facts."""
        repo, sha, m1 = red_repo(self)
        result = repo.gate()
        self.assertEqual(result.rc, 1, repr(result))
        line = result.line_with(spec("a"))
        self.assertIsNotNone(line, repr(result))
        self.assertIn(sha[:7], line)
        self.assertIn(m1[:7], line)
        self.assertIn(iso(20), line)
        self.assertNotIn("start gate: met", result.out)

    def test_a3_reflog_not_commit_dates(self):
        """A3: master fast-forwarded later to commits dated before the spec still leaves the spec passing."""
        repo = Repo(self)
        repo.seed(10, ["a"])
        repo.switch("epic", create=True)
        repo.commit(200, "spec a", {spec("a"): "spec a\n"})
        repo.advance_master(150, 300)
        result = repo.gate()
        self.assertEqual(result.rc, 0, repr(result))
        self.assertIn("start gate: met", result.out)
        self.assertIn("1 spec", result.out)

    def test_a4_gate_commit_tree_cutoff(self):
        """A4: a spec in the gate commit's tree is not judged; a later spec on a branch lacking the gate commit is."""
        repo = Repo(self)
        m0 = repo.seed(10, ["a", "b"])
        repo.switch("epic", create=True)
        repo.advance_master(20, 20)
        repo.commit(30, "spec a", {spec("a"): "spec a\n"})
        repo.commit(40, "gate", {GATE_PATH: "# placeholder\n"})
        repo.switch("late", create=True, start=m0)
        late_sha = repo.commit(50, "spec b", {spec("b"): "spec b\n"})
        repo.switch("epic")
        repo.merge("late", 60)
        result = repo.gate()
        self.assertEqual(result.rc, 1, repr(result))
        line = result.line_with(spec("b"))
        self.assertIsNotNone(line, repr(result))
        self.assertIn(late_sha[:7], line)
        self.assertIsNone(result.line_with(spec("a")), repr(result))

    def test_a4_gate_commit_counts_skipped(self):
        """A4: with the later spec holding master, only the spec in the gate commit's tree is skipped."""
        repo = Repo(self)
        m0 = repo.seed(10, ["a", "b"])
        repo.switch("epic", create=True)
        repo.advance_master(20, 20)
        repo.commit(30, "spec a", {spec("a"): "spec a\n"})
        repo.commit(40, "gate", {GATE_PATH: "# placeholder\n"})
        repo.switch("late", create=True, start=m0)
        repo.merge("master", 45)
        repo.commit(50, "spec b", {spec("b"): "spec b\n"})
        repo.switch("epic")
        repo.merge("late", 60)
        result = repo.gate()
        self.assertEqual(result.rc, 0, repr(result))
        self.assertRegex(result.out, r"start gate: met \(1 specs? judged, 1 skipped, \d+ changed paths\)")

    def test_a5_epic_specs_come_from_named_registers_at_head(self):
        """A5: Covers lines, unnamed registers and the working tree's register copy do not make a spec judged."""
        repo = Repo(self)
        files = standard_files(["real"], covers=spec("covered"))
        files[REG2] = register_text(["unnamed"])
        repo.commit(10, "seed", files)
        repo.switch("epic", create=True)
        repo.advance_master(20, 20)
        repo.commit(
            30,
            "specs lacking master",
            {spec("covered"): "c\n", spec("unnamed"): "u\n", spec("wt"): "w\n"},
        )
        repo.merge("master", 40)
        repo.commit(50, "spec real", {spec("real"): "r\n"})
        repo.write(REG1, register_text(["real", "wt"], covers=spec("covered")))
        result = repo.gate()
        self.assertEqual(result.rc, 0, repr(result))
        self.assertRegex(result.out, r"start gate: met \(1 specs? judged")
        for name in ("covered", "unnamed", "wt"):
            self.assertNotIn(spec(name), result.out)

    def test_a5_working_tree_register_cannot_hide_a_miss(self):
        """A5: a spec named in the committed register is judged though the working tree's copy drops it."""
        repo, sha, m1 = red_repo(self)
        repo.write(REG1, register_text([]))
        result = repo.gate()
        self.assertEqual(result.rc, 1, repr(result))
        self.assertIsNotNone(result.line_with(spec("a")), repr(result))

    def test_a6_spec_in_master_is_not_judged(self):
        """A6: a spec already in master is not judged though master's reflog has no entry at its time."""
        repo = Repo(self, scratch=True)
        repo.seed(50, ["a"])
        sha = repo.commit(100, "spec a", {spec("a"): "spec a\n"})
        repo.git("update-ref", "-m", "created late", "refs/heads/master", sha, when=500)
        repo.switch("master")
        at_master = repo.gate()
        self.assertEqual(at_master.rc, 0, repr(at_master))
        self.assertRegex(at_master.out, r"start gate: met \(0 specs judged")
        repo.switch("epic", create=True)
        repo.commit(600, "epic work", {"work.txt": "w\n"})
        ahead = repo.gate()
        self.assertEqual(ahead.rc, 0, repr(ahead))
        self.assertRegex(ahead.out, r"start gate: met \(0 specs judged")

    def test_a7_same_second_counts_as_after(self):
        """A7: a spec committed in the second master moved is judged against the master before that move."""
        repo = Repo(self)
        repo.seed(10, ["a"])
        repo.switch("epic", create=True)
        repo.advance_master(100, 100)
        repo.commit(100, "spec a", {spec("a"): "spec a\n"})
        result = repo.gate()
        self.assertEqual(result.rc, 0, repr(result))
        self.assertIn("start gate: met", result.out)

    def test_a7_one_second_later_is_a_miss(self):
        """A7: a spec committed one second after the move is judged against the moved master."""
        repo = Repo(self)
        repo.seed(10, ["a"])
        repo.switch("epic", create=True)
        m1 = repo.advance_master(100, 100)
        repo.commit(101, "spec a", {spec("a"): "spec a\n"})
        result = repo.gate()
        self.assertEqual(result.rc, 1, repr(result))
        line = result.line_with(spec("a"))
        self.assertIsNotNone(line, repr(result))
        self.assertIn(m1[:7], line)

    OWNED = [
        ("src/Darkraise/Imaging/New.cs", "media"),
        ("src/Darkraise.Win32UI/Imaging/New.cs", "media"),
        ("src/Darkraise.Imaging.Editor/New.cs", "media"),
        ("src/Darkraise/Data/New.cs", "data"),
        ("src/Darkraise.DataProvider.EFCore/New.cs", "data"),
        ("src/Darkraise.DataProvider.EFCore.Sqlite/New.cs", "data"),
        ("src/Darkraise.DataProvider.EFCore.Postgresql/New.cs", "data"),
        ("src/Darkraise.Jobs.EFCore/New.cs", "data"),
    ]

    def test_a8_owned_change_fails_in_both_modes(self):
        """A8: an unconfirmed change under an owned folder fails both modes, naming the path and the programme."""
        for path, programme in self.OWNED:
            with self.subTest(path=path):
                repo = owned_repo(self, changes={path: "new\n"})
                for args in ((), ("--start",)):
                    result = repo.gate(*args)
                    self.assertEqual(result.rc, 1, f"{args}: {result!r}")
                    line = result.line_with(path)
                    self.assertIsNotNone(line, f"{args}: {result!r}")
                    self.assertIn(programme, line)

    def test_a8_file_moved_out_of_an_owned_folder_fails(self):
        """A8: a file moved out of an owned folder is reported under its old path."""
        for old, programme in (("src/Darkraise/Imaging/Old.cs", "media"), ("src/Darkraise/Data/Old.cs", "data")):
            with self.subTest(old=old):
                repo = owned_repo(self, moves=[(old, "src/Elsewhere/Old.cs")])
                for args in ((), ("--start",)):
                    result = repo.gate(*args)
                    self.assertEqual(result.rc, 1, f"{args}: {result!r}")
                    line = result.line_with(old)
                    self.assertIsNotNone(line, f"{args}: {result!r}")
                    self.assertIn(programme, line)

    def test_a9_confirmed_programme_passes(self):
        """A9: a committed line for the programme lets the same branch pass and the output names the confirmation."""
        words = "owner said media is finished"
        for where in ("master", "branch"):
            with self.subTest(where=where):
                line = f'media 2026-12-01 "{words}"\n'
                if where == "master":
                    repo = owned_repo(self, finished=HEADER + line, changes={"src/Darkraise/Imaging/New.cs": "n\n"})
                else:
                    repo = owned_repo(
                        self, changes={"src/Darkraise/Imaging/New.cs": "n\n", FINISHED: HEADER + line}
                    )
                for args in ((), ("--start",)):
                    result = repo.gate(*args)
                    self.assertEqual(result.rc, 0, f"{args}: {result!r}")
                    confirmation = result.line_with("2026-12-01")
                    self.assertIsNotNone(confirmation, f"{args}: {result!r}")
                    self.assertIn(words, confirmation)

    def test_a9_other_programme_or_working_tree_line_does_not_pass(self):
        """A9: a line for the other programme, or one only in the working tree, leaves the branch failing."""
        change = {"src/Darkraise/Imaging/New.cs": "n\n"}
        other = owned_repo(self, finished=HEADER + 'data 2026-12-01 "data is finished"\n', changes=change)
        wt = owned_repo(self, changes=change)
        wt.write(FINISHED, HEADER + 'media 2026-12-01 "media is finished"\n')
        for name, repo in (("other programme", other), ("working tree only", wt)):
            for args in ((), ("--start",)):
                with self.subTest(case=name, args=args):
                    result = repo.gate(*args)
                    self.assertEqual(result.rc, 1, repr(result))
                    line = result.line_with("src/Darkraise/Imaging/New.cs")
                    self.assertIsNotNone(line, repr(result))
                    self.assertIn("media", line)

    def test_a10_unowned_paths_do_not_fail(self):
        """A10: test folders, DataProvider and Jobs/Storage/Database are not owned."""
        paths = [
            "tests/Darkraise.Tests/Imaging/T.cs",
            "tests/Darkraise.Imaging.Testing/T.cs",
            "tests/Darkraise.Tests/Data/T.cs",
            "src/Darkraise/DataProvider/T.cs",
            "src/Darkraise/Jobs/Storage/Database/T.cs",
        ]
        repo = owned_repo(self, changes={p: "t\n" for p in paths})
        for args in ((), ("--start",)):
            with self.subTest(args=args):
                result = repo.gate(*args)
                self.assertEqual(result.rc, 0, repr(result))
                self.assertIsNone(result.line_with("not confirmed finished"), repr(result))
                for path in paths:
                    self.assertNotIn(path, result.out)

    def test_a11_start_ready(self):
        """A11: --start prints ready and exits 0 when HEAD holds master and no owned folder changed."""
        repo = owned_repo(self, changes={"docs/notes.md": "n\n"})
        result = repo.gate("--start")
        self.assertEqual(result.rc, 0, repr(result))
        self.assertTrue(result.out.startswith("start gate: ready"), repr(result))

    def test_a11_start_requires_master_in_head(self):
        """A11: --start exits 1 naming master's commit when master has a commit HEAD lacks."""
        repo = owned_repo(self, changes={"docs/notes.md": "n\n"})
        m1 = repo.advance_master(30, 30)
        result = repo.gate("--start")
        self.assertEqual(result.rc, 1, repr(result))
        match = re.search(r"master ([0-9a-f]{7,40}) is not in HEAD: merge master first", result.out)
        self.assertIsNotNone(match, repr(result))
        self.assertTrue(m1.startswith(match.group(1)), repr(result))

    def test_a11_start_runs_no_spec_check(self):
        """A11: a branch whose only fault is a spec miss passes --start and fails the default mode."""
        repo = Repo(self)
        repo.seed(10, ["a"])
        repo.switch("epic", create=True)
        repo.advance_master(20, 20)
        repo.commit(40, "spec a", {spec("a"): "spec a\n"})
        repo.merge("master", 50)
        default = repo.gate()
        self.assertEqual(default.rc, 1, repr(default))
        self.assertIsNotNone(default.line_with(spec("a")), repr(default))
        start = repo.gate("--start")
        self.assertEqual(start.rc, 0, repr(start))
        self.assertTrue(start.out.startswith("start gate: ready"), repr(start))

    def both_repo(self):
        """A spec miss for spec a and an unconfirmed media path; master merged at the end so --start is valid."""
        repo = Repo(self)
        repo.seed(10, ["a"])
        repo.switch("epic", create=True)
        repo.advance_master(20, 20)
        repo.commit(40, "spec a", {spec("a"): "spec a\n", "src/Darkraise/Imaging/New.cs": "n\n"})
        repo.merge("master", 50)
        return repo

    def test_a12_gates_base_is_not_read(self):
        """A12: GATES_BASE as a commit or all changes neither mode's output nor exit code."""
        repos = {"red": self.both_repo(), "green": green_repo(self)}
        for name, repo in repos.items():
            shas = [repo.rev("HEAD"), repo.rev("master"), repo.rev("HEAD~1")]
            for args in ((), ("--start",)):
                plain = repo.gate(*args).triple()
                for value in shas + ["all"]:
                    with self.subTest(repo=name, args=args, base=value):
                        self.assertEqual(repo.gate(*args, env={"GATES_BASE": value}).triple(), plain)

    def test_a13_both_findings_printed(self):
        """A13: a spec miss and an unconfirmed owned path print both lines and exit 1."""
        repo = self.both_repo()
        result = repo.gate()
        self.assertEqual(result.rc, 1, repr(result))
        self.assertIsNotNone(result.line_with(spec("a")), repr(result))
        owned = result.line_with("src/Darkraise/Imaging/New.cs")
        self.assertIsNotNone(owned, repr(result))
        self.assertIn("media", owned)

    MALFORMED = {
        "unknown programme": 'video 2026-01-01 "words"\n',
        "bad date": 'media 2026-13-45 "words"\n',
        "impossible day": 'media 2026-02-30 "words"\n',
        "missing quotes": "media 2026-01-01 words\n",
        "duplicate programme": 'media 2026-01-01 "one"\nmedia 2026-01-02 "two"\n',
    }

    def test_a14_no_master_branch(self):
        """A14: no master branch is exit 2 with the cause on stderr, in both modes."""
        repo = owned_repo(self)
        repo.git("branch", "-m", "master", "trunk")
        for args in ((), ("--start",)):
            with self.subTest(args=args):
                result = repo.gate(*args)
                self.assertEqual(result.rc, 2, repr(result))
                self.assertStderrPrefixed(result)

    def test_a14_malformed_confirmations_file(self):
        """A14: a malformed finished-programmes file is exit 2 in both modes."""
        for name, text in self.MALFORMED.items():
            repo = owned_repo(self, finished=HEADER + text)
            for args in ((), ("--start",)):
                with self.subTest(case=name, args=args):
                    result = repo.gate(*args)
                    self.assertEqual(result.rc, 2, repr(result))
                    self.assertStderrPrefixed(result)

    def test_a14_two_valid_lines_are_not_malformed(self):
        """A14: control for the malformed cases: one valid line per programme parses."""
        repo = owned_repo(self, finished=HEADER + 'media 2026-01-01 "m"\n\ndata 2026-01-02 "d"\n')
        for args in ((), ("--start",)):
            with self.subTest(args=args):
                self.assertEqual(repo.gate(*args).rc, 0)

    def test_a14_reflog_gap(self):
        """A14: no reflog entry strictly before a judged spec's first commit is exit 2 (default mode only)."""
        repo = Repo(self, scratch=True)
        m0 = repo.seed(50, ["a"])
        repo.git("update-ref", "-m", "created late", "refs/heads/master", m0, when=500)
        repo.switch("epic", create=True, start="master")
        repo.commit(100, "spec a", {spec("a"): "spec a\n"})
        result = repo.gate()
        self.assertEqual(result.rc, 2, repr(result))
        self.assertStderrPrefixed(result)
        start = repo.gate("--start")
        self.assertEqual(start.rc, 0, repr(start))
        self.assertTrue(start.out.startswith("start gate: ready"), repr(start))

    def test_a14_default_only_inputs(self):
        """A14: unreadable roadmap or register, no epic spec, a spec path outside history: exit 2, --start unaffected."""
        cases = {}
        no_roadmap = standard_files(["x"])
        del no_roadmap[ROADMAP]
        cases["roadmap missing"] = (no_roadmap, ["x"])
        no_register = standard_files(["x"])
        del no_register[REG1]
        cases["register missing"] = (no_register, ["x"])
        cases["no epic spec named"] = (standard_files([]), [])
        cases["spec path not in history"] = (standard_files(["x", "ghost"]), ["x"])
        for name, (files, committed) in cases.items():
            repo = Repo(self)
            for spec_name in committed:
                files[spec(spec_name)] = "s\n"
            repo.commit(10, "seed", files)
            repo.switch("epic", create=True)
            repo.commit(20, "work", {"work.txt": "w\n"})
            with self.subTest(case=name, mode="default"):
                result = repo.gate()
                self.assertEqual(result.rc, 2, repr(result))
                self.assertStderrPrefixed(result)
            with self.subTest(case=name, mode="start"):
                start = repo.gate("--start")
                self.assertEqual(start.rc, 0, repr(start))
                self.assertTrue(start.out.startswith("start gate: ready"), repr(start))

    def test_a14_earlier_findings_still_printed(self):
        """A14: a finding made before the cause is printed with exit 2 (miss for spec a, reflog gap for spec b)."""
        repo = Repo(self, scratch=True)
        m0 = repo.seed(10, ["a-late", "b-gap"])
        repo.git("update-ref", "-m", "created", "refs/heads/master", m0, when=100)
        repo.switch("epic", create=True, start="master")
        repo.advance_master(150, 200)
        repo.commit(300, "spec a", {spec("a-late"): "a\n"})
        repo.commit(50, "spec b", {spec("b-gap"): "b\n"})
        result = repo.gate()
        self.assertEqual(result.rc, 2, repr(result))
        self.assertStderrPrefixed(result)
        self.assertIsNotNone(result.line_with(spec("a-late")), repr(result))

    def test_a15_gate_changes_nothing(self):
        """A15: neither mode changes the working tree, the index, any ref or master's reflog."""
        builders = {
            "green": lambda: green_repo(self),
            "red": lambda: self.both_repo(),
            "exit 2": lambda: self.malformed_repo(),
        }
        for name, build in builders.items():
            repo = build()
            repo.write("README.md", "changed in the working tree\n")
            repo.write("staged.txt", "staged\n")
            repo.git("add", "staged.txt")
            repo.write("untracked.txt", "untracked\n")
            repo.git("status", "--porcelain")
            before = tracked_state(repo.path)
            self.assertIn(os.path.join(".git", "logs", "refs", "heads", "master"), before)
            for args in ((), ("--start",)):
                with self.subTest(repo=name, args=args):
                    repo.gate(*args)
                    after = tracked_state(repo.path)
                    changed = sorted(k for k in set(before) | set(after) if before.get(k) != after.get(k))
                    self.assertEqual(changed, [])

    def malformed_repo(self):
        return owned_repo(self, finished=HEADER + "media nonsense\n")

    def test_a16_gate_11_declared_and_pinned_tests_pass(self):
        """A16: gates.md declares gate 11 and its prefix sentence, and the three pinned tests pass."""
        with open(os.path.join(ROOT, "docs", "dforge", "gates.md"), encoding="utf-8") as handle:
            text = handle.read()
        match = re.search(r"^## 11\. Start gate\n(.*?)(?=^## |\Z)", text, re.M | re.S)
        self.assertIsNotNone(match, "no `## 11. Start gate` section")
        fields = {}
        current = None
        for line in match.group(1).splitlines():
            field = re.match(r"^([A-Z][A-Za-z-]*): ?(.*)$", line)
            if field:
                current = field.group(1)
                fields[current] = field.group(2)
            elif current and line.startswith(" "):
                fields[current] += " " + line.strip()
        self.assertEqual(fields.get("Command"), "`python3 tools/gates/start_gate.py`")
        self.assertEqual(fields.get("Green"), "`start gate: met`")
        self.assertEqual(fields.get("Evidence"), "output")
        self.assertIn("docs/dforge/roadmaps/framework-improvement.md", fields.get("Applies", ""))
        self.assertIn("framework R1", fields.get("Why", ""))
        paragraphs = text.split("\n\n")
        prefix = next((p for p in paragraphs if "Requirement numbers without a prefix" in p), None)
        self.assertIsNotNone(prefix)
        flat = " ".join(prefix.split())
        existing = flat.index("`data R<n>` are the data module spec's")
        defined = flat.index("`framework R<n>` are the framework improvement spec's")
        self.assertGreater(defined, existing)
        for name in ("test_gates_manifest.py", "test_gates_declared_acceptance.py", "test_data_gates_acceptance.py"):
            with self.subTest(test=name):
                proc = subprocess.run(
                    [sys.executable, "-m", "unittest", "discover", "-s", TESTS, "-p", name],
                    cwd=ROOT,
                    capture_output=True,
                    text=True,
                    timeout=300,
                )
                self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
                self.assertRegex(proc.stderr, r"Ran [1-9]\d* test")

    def test_a17_tracked_confirmations_file_parses(self):
        """A17: the tracked finished-programmes.txt parses under the format's rules, and the gate accepts it."""
        tracked = subprocess.run(
            ["git", "-C", ROOT, "ls-files", "--error-unmatch", FINISHED], capture_output=True, text=True, timeout=60
        )
        self.assertEqual(tracked.returncode, 0, tracked.stderr)
        committed = subprocess.run(
            ["git", "-C", ROOT, "show", f"HEAD:{FINISHED}"], capture_output=True, text=True, timeout=60
        )
        self.assertEqual(committed.returncode, 0, committed.stderr)
        seen = set()
        for number, line in enumerate(committed.stdout.splitlines(), 1):
            if not line.strip() or line.startswith("#"):
                continue
            match = re.fullmatch(r'(media|data) (\d{4}-\d{2}-\d{2}) "(.+)"', line)
            self.assertIsNotNone(match, f"line {number} is malformed: {line!r}")
            datetime.datetime.strptime(match.group(2), "%Y-%m-%d")
            self.assertNotIn(match.group(1), seen, f"duplicate programme on line {number}")
            seen.add(match.group(1))
        repo = owned_repo(self, finished=committed.stdout)
        for args in ((), ("--start",)):
            with self.subTest(args=args):
                result = repo.gate(*args)
                self.assertNotEqual(result.rc, 2, repr(result))


if __name__ == "__main__":
    unittest.main()
