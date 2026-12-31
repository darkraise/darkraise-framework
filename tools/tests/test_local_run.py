import json
import os
import shutil
import stat
import subprocess
import sys
import tempfile
import textwrap
import unittest

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GATES = os.path.join(ROOT, "tools", "gates")
LOCAL_RUN = os.path.join(GATES, "local_run.py")
PUSH_GREEN = os.path.join(GATES, "push_green.py")
sys.path.insert(0, GATES)

import local_run  # noqa: E402

FIXTURE = """
env:
  DATA_CALL: ${{ inputs.only || 'all' }}${{ inputs.corpus && '-corpus' || '' }}
jobs:
  tools:
    steps:
      - uses: actions/checkout@v4
      - name: Summary
        if: always()
        run: exit 9
      - name: Tool tests
        run: %TOOLS%
      - name: After a failure
        run: touch "%OUT%/after"
      - name: On a failure
        if: failure()
        run: touch "%OUT%/failure"
      - name: Always
        if: always()
        run: touch "%OUT%/always"
  webview:
    strategy:
      matrix:
        include:
          - { leg: a, code: 0 }
          - { leg: b, code: 1 }
    steps:
      - name: Leg
        id: leg
        run: exit ${{ matrix.code }}
      - name: Only when the leg passed
        if: ${{ !cancelled() && steps.leg.outcome == 'success' }}
        run: touch "%OUT%/leg-${{ matrix.leg }}"
  data-jit:
    steps:
      - name: Write
        run: mkdir -p test-results/data && echo jit > test-results/data/x
      - uses: actions/upload-artifact@v4
        with: { name: "data-results-one-${{ env.DATA_CALL }}", path: test-results/data }
  data-aot:
    steps:
      - name: Write
        run: exit 0
  data-agree:
    needs: [data-jit, data-aot]
    if: always()
    steps:
      - name: Download
        id: got
        uses: actions/download-artifact@v4
        with: { pattern: "data-results-*-${{ env.DATA_CALL }}", path: test-results/data }
      - name: Download by name
        id: named
        uses: actions/download-artifact@v4
        with: { name: "data-results-one-${{ env.DATA_CALL }}", path: test-results/named }
      - name: Compare
        if: ${{ needs.data-jit.result == 'success' && steps.got.outcome == 'success' && steps.named.outcome == 'success' }}
        run: grep -q jit test-results/data/data-results-one-all/x && grep -q jit test-results/named/x && touch "%OUT%/agreed"
"""

GH_STUB = """#!/usr/bin/env python3
import json, sys
data = json.load(open({data!r}))
args = sys.argv[1:]
if args[:2] == ["run", "list"]:
    print(json.dumps([{{"databaseId": n, "event": "push", "url": f"https://example.test/runs/{{n}}"}} for n in data]))
elif args[:2] == ["run", "view"]:
    print(json.dumps({{"jobs": data[args[2]]}}))
else:
    sys.exit(7)
"""


def git(cwd, *args):
    return subprocess.run(
        ["git", "-c", "user.name=t", "-c", "user.email=t@example.com", *args],
        cwd=cwd, check=True, capture_output=True, text=True, timeout=60,
    ).stdout.strip()


class Fixture(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="local-run-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.repo = os.path.join(self.dir, "repo")
        self.out = os.path.join(self.dir, "out")
        self.work = os.path.join(self.dir, "work")
        os.makedirs(self.out)
        os.makedirs(os.path.join(self.repo, "tools"))
        os.makedirs(os.path.join(self.repo, ".github", "workflows"))
        git(self.repo, "init", "-q", "-b", "feat/x")
        self.write("tools/lfs-include.py", "")

    def write(self, path, text):
        with open(os.path.join(self.repo, path), "w", encoding="utf-8") as handle:
            handle.write(text)

    def commit(self, tools="exit 0"):
        self.write(".github/workflows/portable-tests.yml", FIXTURE.replace("%OUT%", self.out).replace("%TOOLS%", tools))
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "--allow-empty", "-m", "work")
        return git(self.repo, "rev-parse", "HEAD")

    def run_tool(self, *args):
        # CI=true leaves the systemd scope out, which a runner has no user manager for.
        env = dict(os.environ, CI="true")
        command = [sys.executable, LOCAL_RUN, *args]
        if args[0] == "run":
            command += ["--work", self.work]
        return subprocess.run(command, cwd=self.repo, env=env, capture_output=True, text=True, timeout=120)

    def record(self, sha):
        with open(os.path.join(self.repo, ".git", "darkraise-local-runs", f"{sha}.json"), encoding="utf-8") as handle:
            return json.load(handle)

    def made(self):
        return sorted(os.listdir(self.out))


class LocalRunTests(Fixture):
    def test_a_green_job_is_recorded_and_leaves_no_worktree(self):
        sha = self.commit()
        result = self.run_tool("run", "--job", "tools")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertTrue(self.record(sha)["jobs"]["tools"]["instances"]["tools"]["ok"])
        self.assertEqual(["after", "always"], self.made())
        self.assertEqual(1, len(git(self.repo, "worktree", "list").splitlines()))

    def test_a_folder_given_for_the_work_keeps_what_it_holds(self):
        self.commit()
        kept = os.path.join(self.work, "artifacts", "kept")
        os.makedirs(kept)
        self.assertEqual(0, self.run_tool("run", "--job", "tools").returncode)
        self.assertTrue(os.path.isdir(kept))

    def test_a_lane_deleted_by_hand_does_not_stop_the_next_run(self):
        self.commit()
        lane = os.path.join(self.work, "darkraise-local-run", "lane-1", "tree")
        git(self.repo, "worktree", "add", "-q", "--detach", lane)
        shutil.rmtree(lane)
        self.assertEqual(0, self.run_tool("run", "--job", "tools").returncode)

    def test_jobs_of_two_sets_are_refused(self):
        self.commit()
        self.assertEqual(2, self.run_tool("run", "--job", "tools", "--job", "corpus").returncode)

    def test_a_failed_step_is_red_and_only_the_steps_for_a_failure_follow(self):
        sha = self.commit("exit 3")
        result = self.run_tool("run", "--job", "tools")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["Tool tests"], self.record(sha)["jobs"]["tools"]["instances"]["tools"]["failed"])
        self.assertEqual(["always", "failure"], self.made())

    def test_a_command_that_would_change_the_machine_fails(self):
        for command in ("sudo true", "apt-get --version"):
            with self.subTest(command):
                self.commit(command)
                self.assertEqual(1, self.run_tool("run", "--job", "tools").returncode)

    def test_an_uncommitted_change_does_not_reach_the_run(self):
        self.commit("test ! -e stray")
        self.write("stray", "x")
        self.assertEqual(0, self.run_tool("run", "--job", "tools").returncode)

    def test_every_leg_of_a_matrix_must_be_green_and_failed_runs_only_the_red_one(self):
        sha = self.commit()
        self.assertEqual(1, self.run_tool("run", "--job", "webview").returncode)
        legs = self.record(sha)["jobs"]["webview"]["instances"]
        self.assertEqual({"webview (a)": True, "webview (b)": False}, {name: leg["ok"] for name, leg in legs.items()})
        self.assertEqual(["leg-a"], self.made())
        os.remove(os.path.join(self.out, "leg-a"))
        self.assertEqual(1, self.run_tool("run", "--job", "webview", "--failed").returncode)
        self.assertEqual([], self.made())

    def test_a_job_that_compares_reads_what_the_others_left(self):
        self.commit()
        jobs = ("--job", "data-agree", "--job", "data-jit", "--job", "data-aot")
        result = self.run_tool("run", *jobs)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["agreed"], self.made())
        self.assertEqual(2, self.run_tool("run", "--job", "data-agree").returncode)

    def test_an_unknown_job_in_the_workflow_stops_the_run(self):
        self.commit()
        path = ".github/workflows/portable-tests.yml"
        with open(os.path.join(self.repo, path), "a", encoding="utf-8") as handle:
            handle.write("  brand-new:\n    steps: []\n")
        git(self.repo, "commit", "-q", "-am", "job")
        result = self.run_tool("run", "--job", "tools")
        self.assertEqual(2, result.returncode)
        self.assertIn("brand-new", result.stderr)

    def test_show_names_what_is_missing(self):
        self.commit()
        self.run_tool("run", "--job", "tools")
        shown = self.run_tool("show").stdout
        self.assertIn("push: not green: test, ", shown)
        self.assertNotIn("tools", shown)
        self.assertIn("sweep: not green: corpus, serving-memory, fuzz-floor", shown)


class WorkflowTests(unittest.TestCase):
    """The repository's own workflow stays inside what local_run.py can read."""

    def test_every_job_step_and_expression_is_known(self):
        with open(os.path.join(ROOT, local_run.WORKFLOW), encoding="utf-8") as handle:
            workflow = yaml.safe_load(handle)
        known = {job: name for name, jobs in local_run.SETS.items() for job in jobs}
        self.assertEqual(set(workflow["jobs"]), (set(known) - set(local_run.OWN_JOBS)) | set(local_run.ELSEWHERE))
        workflow["jobs"].update(local_run.OWN_JOBS)
        for job, name in known.items():
            body = workflow["jobs"][job]
            needs = body.get("needs") or []
            for key, matrix in local_run.instances(job, body).items():
                context = local_run.Context(name, matrix, "/temp", {need: True for need in needs})
                for variable, value in workflow["env"].items():
                    context.values[f"env.{variable}"] = context.fill(value)
                ran = 0
                for step in body["steps"]:
                    if step.get("name") in local_run.SKIPPED or step.get("uses", "").startswith(local_run.SKIPPED_ACTIONS):
                        continue
                    with self.subTest(job=key, step=step.get("name") or step.get("uses")):
                        self.assertIn(step.get("shell", "bash"), ("bash",))
                        self.assertNotIn("working-directory", step)
                        context.runs(step.get("if"))
                        for text in [step.get("run", ""), *(step.get("env") or {}).values(), *(step.get("with") or {}).values()]:
                            context.fill(text)
                        if "run" not in step:
                            self.assertRegex(step["uses"], r"^actions/(upload|download)-artifact@")
                        ran += "run" in step
                        if step.get("id"):
                            context.steps[step["id"]] = "success"
                self.assertGreater(ran, 0, key)

    def test_a_skipped_step_runs_no_test(self):
        with open(os.path.join(ROOT, local_run.WORKFLOW), encoding="utf-8") as handle:
            workflow = yaml.safe_load(handle)
        for job, body in workflow["jobs"].items():
            for step in body["steps"]:
                if step.get("name") in local_run.SKIPPED:
                    self.assertNotRegex(step.get("run", ""), r"dotnet (test|publish|build) |\.Tests\.dll|darkraise-aot\"|tool-tests", job)

    def test_expressions(self):
        context = local_run.Context("push", {"servers": "a,b", "minimum": 5}, "/temp", {"x": False})
        context.steps["one"] = "success"
        for text, value in (
            ("!cancelled() && steps.one.outcome == 'success'", True),
            ("steps.none.outcome == 'success'", False),
            ("matrix.servers != '' && format('{0}/s.json', runner.temp) || ''", "/temp/s.json"),
            ("inputs.only || 'all'", "all"),
            ("(inputs.corpus || inputs.database) && 'it''s' || ''", "it's"),
            ("needs.x.result", "failure"),
            ("matrix.minimum == 5", True),
        ):
            with self.subTest(text):
                self.assertEqual(value, context.evaluate(text))
        for text in ("matrix.other", "hashFiles('x')", "a b", "'open", "inputs.only ||"):
            with self.subTest(text), self.assertRaises(local_run.HarnessError):
                context.evaluate(text)


class PushGreenTests(Fixture):
    def setUp(self):
        super().setUp()
        self.bin = os.path.join(self.dir, "bin")
        self.data = os.path.join(self.dir, "gh.json")
        os.makedirs(self.bin)
        path = os.path.join(self.bin, "gh")
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(GH_STUB.format(data=self.data))
        os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR)

    def keep(self, sha, leave_out=()):
        folder = os.path.join(self.repo, ".git", "darkraise-local-runs")
        os.makedirs(folder, exist_ok=True)
        jobs = {
            job: {"expected": [job], "instances": {job: {"ok": job not in leave_out}}} for job in local_run.SETS["push"]
        }
        with open(os.path.join(folder, f"{sha}.json"), "w", encoding="utf-8") as handle:
            json.dump({"commit": sha, "jobs": jobs}, handle)

    def gate(self, runs):
        with open(self.data, "w", encoding="utf-8") as handle:
            json.dump(runs, handle)
        env = dict(os.environ, PATH=self.bin + os.pathsep + os.environ["PATH"])
        return subprocess.run([sys.executable, PUSH_GREEN], cwd=self.repo, env=env, capture_output=True, text=True, timeout=60)

    @staticmethod
    def scenes(conclusion="success", budgets="success"):
        return {"name": "scenes", "conclusion": conclusion, "steps": [{"name": "Scene budgets", "conclusion": budgets}]}

    def test_a_local_run_and_the_scenes_are_green(self):
        self.keep(self.commit())
        result = self.gate({"4": [{"name": "portable / tools", "conclusion": None}, self.scenes()]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("https://example.test/runs/4", result.stdout)

    def test_without_the_scenes_it_is_red(self):
        self.keep(self.commit())
        for job in (self.scenes("failure"), self.scenes("skipped"), self.scenes(None), self.scenes(budgets="skipped")):
            with self.subTest(job):
                result = self.gate({"4": [job]})
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)

    def test_a_failed_job_of_the_push_run_is_red(self):
        self.keep(self.commit())
        result = self.gate({"4": [self.scenes(), {"name": "portable / test (3/6)", "conclusion": "failure"}]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("test (3/6)", result.stdout)

    def test_a_partial_or_older_local_run_falls_back_to_the_push_run(self):
        old = self.commit()
        self.keep(old)
        self.commit()
        # The stub answers no "gh repo view", so reaching ci-wait.sh shows as its exit code 2.
        green = {"4": [self.scenes()]}
        self.assertEqual(2, self.gate(green).returncode)
        self.keep(git(self.repo, "rev-parse", "HEAD"), leave_out=("webview",))
        self.assertEqual(2, self.gate(green).returncode)


if __name__ == "__main__":
    unittest.main()
