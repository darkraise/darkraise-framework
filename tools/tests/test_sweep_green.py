import json
import os
import shutil
import subprocess
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "gates", "sweep_green.py")
NOW = 1_800_000_000
HOUR = 3600
LEGS = ["aot (win-x64)", "aot (linux-arm64)", "aot (osx-arm64)"]

GH_STUB = """#!/usr/bin/env python3
import json, sys
with open({log!r}, "a") as log:
    log.write(" ".join(sys.argv[1:]) + "\\n")
args = sys.argv[1:]
if args[:2] == ["run", "view"]:
    print(json.dumps({{"jobs": [{{"name": name, "conclusion": "success"}} for name in {legs!r}]}}))
    sys.exit()
branch = args[args.index("--branch") + 1]
workflow = args[args.index("--workflow") + 1]
event = args[args.index("--event") + 1] if "--event" in args else None
runs = [r for r in json.load(open({runs!r})) if r["branch"] == branch and r["workflow"] == workflow and (event is None or r["event"] == event)]
print(json.dumps(runs))
"""


def stamp(seconds):
    import datetime

    return datetime.datetime.fromtimestamp(seconds, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def git(cwd, *args):
    return subprocess.run(
        ["git", "-c", "user.name=t", "-c", "user.email=t@example.com", *args],
        cwd=cwd, check=True, capture_output=True, text=True, timeout=60,
    ).stdout.strip()


class SweepGreenTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep-green-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.repo = os.path.join(self.dir, "repo")
        os.makedirs(os.path.join(self.repo, ".github", "workflows"))
        self.bin = os.path.join(self.dir, "bin")
        os.makedirs(self.bin)
        self.log = os.path.join(self.dir, "gh.log")
        self.runs = os.path.join(self.dir, "runs.json")
        with open(os.path.join(self.bin, "gh"), "w", encoding="utf-8") as handle:
            handle.write(GH_STUB.format(log=self.log, runs=self.runs, legs=LEGS))
        os.chmod(os.path.join(self.bin, "gh"), 0o755)
        open(self.log, "w").close()

    def make_repo(self, nightly_on_master=True, master=True):
        git(self.repo, "init", "-q", "-b", "master" if master else "main")
        if nightly_on_master:
            with open(os.path.join(self.repo, ".github", "workflows", "nightly.yml"), "w") as handle:
                handle.write("name: Nightly\n")
        with open(os.path.join(self.repo, "README"), "w") as handle:
            handle.write("x\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "init")
        git(self.repo, "switch", "-q", "-c", "feat/x")
        with open(os.path.join(self.repo, "README"), "w") as handle:
            handle.write("y\n")
        git(self.repo, "commit", "-q", "-am", "work")
        return git(self.repo, "rev-parse", "HEAD")

    def run_gate(self, runs):
        with open(self.runs, "w", encoding="utf-8") as handle:
            json.dump(runs, handle)
        env = dict(os.environ, SWEEP_GREEN_NOW=str(NOW), PATH=self.bin + os.pathsep + os.environ["PATH"])
        return subprocess.run(["python3", SCRIPT], cwd=self.repo, env=env, capture_output=True, text=True, timeout=60)

    @staticmethod
    def run_entry(n, branch="master", event="schedule", status="completed", conclusion="success", age=HOUR, sha="abc", workflow="nightly.yml"):
        return {
            "databaseId": n, "branch": branch, "event": event, "status": status, "conclusion": conclusion,
            "createdAt": stamp(NOW - age), "headSha": sha, "workflow": workflow, "url": f"https://example.test/runs/{n}",
        }

    def keep_local_run(self, sha, ok=True, names=("corpus", "serving-memory", "fuzz-floor")):
        folder = os.path.join(self.repo, ".git", "darkraise-local-runs")
        os.makedirs(folder, exist_ok=True)
        jobs = {job: {"expected": [job], "instances": {job: {"ok": ok}}} for job in names}
        with open(os.path.join(folder, f"{sha}.json"), "w", encoding="utf-8") as handle:
            json.dump({"commit": sha, "jobs": jobs}, handle)

    def aot_entry(self, sha, **options):
        return self.run_entry(7, branch="feat/x", event="workflow_dispatch", sha=sha, workflow="ci.yml", **options)

    def test_a_local_run_needs_the_aot_dispatch(self):
        head = self.make_repo()
        self.keep_local_run(head)
        red = self.run_entry(1, conclusion="failure")
        for runs in ([red], [red, self.aot_entry(head, conclusion="failure")], [red, self.aot_entry("0" * 40)]):
            result = self.run_gate(runs)
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertIn("no ci.yml dispatch ran the NativeAOT matrix green", result.stdout)
        result = self.run_gate([red, self.aot_entry(head)])
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: green local runs and https://example.test/runs/7", result.stdout.strip())

    def test_the_fuzz_floor_may_be_checked_after_the_ledger_is_committed(self):
        head = self.make_repo()
        self.keep_local_run(head, names=("corpus", "serving-memory"))
        runs = [self.run_entry(1, conclusion="failure"), self.aot_entry(head)]
        self.assertEqual("sweep: red failed https://example.test/runs/1", self.run_gate(runs).stdout.strip())
        path = os.path.join(self.repo, "tests/assets/verification/fuzz/a")
        os.makedirs(path)
        open(os.path.join(path, "campaigns.jsonl"), "w").close()
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "ledger")
        self.keep_local_run(git(self.repo, "rev-parse", "HEAD"), names=("fuzz-floor",))
        result = self.run_gate(runs)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        with open(os.path.join(path, "campaigns.jsonl"), "w") as handle:
            handle.write("a finding\n")
        git(self.repo, "commit", "-q", "-am", "a finding")
        result = self.run_gate(runs)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)

    def test_a_dispatch_without_every_leg_does_not_count(self):
        head = self.make_repo()
        self.keep_local_run(head)
        path = os.path.join(self.bin, "gh")
        with open(path, encoding="utf-8") as handle:
            stub = handle.read()
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(stub.replace("aot (osx-arm64)", "aot (other)"))
        result = self.run_gate([self.run_entry(1, conclusion="failure"), self.aot_entry(head)])
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)

    def test_a_red_or_outdated_local_run_does_not_count(self):
        head = self.make_repo()
        red = self.run_entry(1, conclusion="failure")
        self.keep_local_run(head, ok=False)
        result = self.run_gate([red, self.aot_entry(head)])
        self.assertEqual("sweep: red failed https://example.test/runs/1", result.stdout.strip())
        self.keep_local_run(head)
        with open(os.path.join(self.repo, "README"), "w") as handle:
            handle.write("z\n")
        git(self.repo, "commit", "-q", "-am", "code")
        result = self.run_gate([red, self.aot_entry(head)])
        self.assertEqual("sweep: red failed https://example.test/runs/1", result.stdout.strip())

    def test_recent_master_success_is_green(self):
        self.make_repo()
        result = self.run_gate([self.run_entry(1, age=35 * HOUR)])
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: green https://example.test/runs/1", result.stdout.strip())

    def test_branch_dispatch_at_head_is_green(self):
        head = self.make_repo()
        runs = [self.run_entry(1, conclusion="failure"), self.run_entry(2, branch="feat/x", event="workflow_dispatch", sha=head)]
        result = self.run_gate(runs)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: green https://example.test/runs/2", result.stdout.strip())

    def test_failed_master_is_red(self):
        self.make_repo()
        result = self.run_gate([self.run_entry(1, conclusion="failure")])
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: red failed https://example.test/runs/1", result.stdout.strip())

    def test_stale_master_is_red(self):
        self.make_repo()
        result = self.run_gate([self.run_entry(1, age=37 * HOUR)])
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: red stale https://example.test/runs/1", result.stdout.strip())

    def test_missing_is_red(self):
        self.make_repo()
        result = self.run_gate([])
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: red missing -", result.stdout.strip())

    def test_bootstrap_without_nightly_on_master_is_green(self):
        self.make_repo(nightly_on_master=False)
        result = self.run_gate([self.run_entry(1, conclusion="failure")])
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: green bootstrap — nightly.yml is not on master", result.stdout.strip())
        with open(self.log, encoding="utf-8") as handle:
            self.assertEqual("", handle.read())

    def test_no_master_ref_exits_2(self):
        self.make_repo(master=False)
        result = self.run_gate([])
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertIn("sweep_green: no master ref", result.stdout + result.stderr)

    def test_in_progress_newest_reads_the_last_completed(self):
        self.make_repo()
        runs = [self.run_entry(2, status="in_progress", conclusion="", age=HOUR), self.run_entry(1, age=2 * HOUR)]
        result = self.run_gate(runs)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: green https://example.test/runs/1", result.stdout.strip())

    def test_branch_dispatch_at_older_commit_does_not_count(self):
        self.make_repo()
        runs = [self.run_entry(1, conclusion="failure"), self.run_entry(2, branch="feat/x", event="workflow_dispatch", sha="0" * 40)]
        result = self.run_gate(runs)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("sweep: red failed https://example.test/runs/1", result.stdout.strip())

    def test_branch_dispatch_counts_until_swept_code_changes(self):
        dispatched = self.make_repo()
        runs = [self.run_entry(1, conclusion="failure"), self.run_entry(2, branch="feat/x", event="workflow_dispatch", sha=dispatched)]
        for path, green in (("tests/assets/verification/fuzz/a/campaigns.jsonl", True), ("docs/a.md", True), ("src/a.cs", False)):
            os.makedirs(os.path.join(self.repo, os.path.dirname(path)), exist_ok=True)
            with open(os.path.join(self.repo, path), "w") as handle:
                handle.write("x\n")
            git(self.repo, "add", "-A")
            git(self.repo, "commit", "-q", "-m", path)
            result = self.run_gate(runs)
            self.assertEqual(0 if green else 1, result.returncode, path + result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main()
