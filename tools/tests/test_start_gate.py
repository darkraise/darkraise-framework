import datetime
import importlib.util
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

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

    def run(self, *args):
        env = {key: value for key, value in os.environ.items() if key != "GATES_BASE"}
        return subprocess.run([sys.executable, SCRIPT, "--repo", self.dir, *args], capture_output=True, text=True,
                              timeout=60, env={**env, **GIT_ENV})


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
            with self.subTest(owned=owned):
                repo = self.branched()
                repo.write("src/Darkraise/Data/X.cs" if owned else "README.md", "changed\n")
                repo.commit()
                before = state(repo)
                result = repo.run("--start")
                self.assertEqual(1 if owned else 0, result.returncode, result.stdout + result.stderr)
                self.assertEqual(before, state(repo))


if __name__ == "__main__":
    unittest.main()
