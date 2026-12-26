import datetime
import importlib.util
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("fuzz_pick", ROOT / "tools" / "fuzz" / "pick.py")
pick = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pick)


class PickTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(prefix="fuzz-pick-")
        self.addCleanup(folder.cleanup)
        self.repo = Path(folder.name)
        self.git("init", "-q", "-b", "master")
        self.old = self.commit(a="1", b="1")
        self.head = self.commit(a="2", b="1")

    def git(self, *args):
        env = dict(os.environ, GIT_AUTHOR_NAME="t", GIT_AUTHOR_EMAIL="t@example.test", GIT_COMMITTER_NAME="t", GIT_COMMITTER_EMAIL="t@example.test")
        return subprocess.run(["git", "-C", str(self.repo), *args], env=env, capture_output=True, text=True, timeout=60, check=True).stdout.strip()

    def commit(self, **files):
        for name, text in files.items():
            (self.repo / name).write_text(text)
        self.git("add", "-A")
        self.git("commit", "-q", "-m", "x")
        return self.git("rev-parse", "HEAD")

    def line(self, path, commit, findings=0, seconds=3700, at="2026-12-01T00:00:00Z"):
        return {
            "sourcePaths": [path], "commit": commit, "codeHash": pick.code_at(self.repo, commit, [path]), "findings": findings,
            "cpuSeconds": seconds, "startedAt": at,
        }

    def chosen(self, ledgers, results=(), day=None):
        return pick.choose(self.repo, list(ledgers), ledgers, results, day)

    def test_only_a_target_without_a_clean_hour_at_its_code_is_chosen(self):
        self.assertEqual(["a"], self.chosen({"a": [self.line("a", self.old)], "b": [self.line("b", self.old)]}))
        self.assertEqual(["new"], self.chosen({"new": [], "b": [self.line("b", self.old)]}))
        self.assertEqual(["b"], self.chosen({"b": [self.line("b", self.old, seconds=600)]}))
        self.assertEqual(["b"], self.chosen({"b": [self.line("b", self.old, findings=1)]}))

    def test_the_newest_result_at_the_code_decides(self):
        ledgers = {"a": [self.line("a", self.old)], "b": [self.line("b", self.old)]}
        clean, red = ("a", self.head, "2026-12-02T00:00:00Z", True), ("b", self.old, "2026-12-02T00:00:00Z", False)
        self.assertEqual([], self.chosen(ledgers, [clean]))
        self.assertEqual(["b"], self.chosen(ledgers, [clean, red]))
        self.assertEqual([], self.chosen(ledgers, [clean, red, ("b", self.head, "2026-12-03T00:00:00Z", True)]))
        self.assertEqual(["a"], self.chosen(ledgers, [("a", "0" * 40, "2026-12-02T00:00:00Z", True)]))

    def test_seven_days_choose_every_target_once(self):
        ledgers = {f"t{n:02}": [self.line("b", self.old)] for n in range(20)}
        first = datetime.date(2026, 12, 28)
        days = [self.chosen(ledgers, day=first + datetime.timedelta(days=n)) for n in range(7)]
        self.assertEqual(sorted(ledgers), sorted(target for day in days for target in day))
        self.assertLessEqual(max(map(len, days)), 3)

    def test_without_github_the_ledgers_decide(self):
        with mock.patch.object(pick, "gh", side_effect=OSError("no token")), mock.patch.object(pick.fuzz_floor, "targets", return_value=["b"]), \
                mock.patch.object(pick.fuzz_floor, "ledger_lines", return_value=[self.line("b", self.old)]), mock.patch("builtins.print") as printed:
            self.assertEqual(0, pick.main(["--repo", str(self.repo)]))
        self.assertEqual("[]", printed.call_args.args[0])


if __name__ == "__main__":
    unittest.main()
