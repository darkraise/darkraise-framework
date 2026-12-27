import json
import os
import re
import shutil
import subprocess
import tempfile
import unittest
from datetime import datetime, timedelta, timezone

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FAKE_GH = os.path.join(ROOT, "tools", "tests", "fixtures", "fake-gh")
CI_WAIT = os.path.join(ROOT, "tools", "ci-wait.sh")
CI_DISPATCH = os.path.join(ROOT, "tools", "ci-dispatch.sh")
BRANCH = "feat/x"
GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "gates",
    "GIT_AUTHOR_EMAIL": "gates@example.invalid",
    "GIT_COMMITTER_NAME": "gates",
    "GIT_COMMITTER_EMAIL": "gates@example.invalid",
}


def job(name, conclusion="success", steps=None):
    return {"id": hash(name) & 0xFFFF, "name": name, "status": "completed", "conclusion": conclusion,
            "runner_name": "GitHub Actions 1", "labels": ["ubuntu-24.04"], "steps": steps or []}


def ago(minutes):
    return (datetime.now(timezone.utc) - timedelta(minutes=minutes)).strftime("%Y-%m-%dT%H:%M:%SZ")


def timed(name, made, started, ended, conclusion="success"):
    """A job by the minutes ago at which it was made, got its runner and ended; None for what has not happened."""
    done = ended is not None
    return {**job(name, conclusion if done else None), "status": "completed" if done else "in_progress" if started else "queued",
            "runner_name": "GitHub Actions 1" if started else "", "created_at": ago(made),
            "started_at": ago(started if started else made), "completed_at": ago(ended) if done else None}


def dispatches(calls):
    """The dispatches of ci.yml among gh's calls, each as its branch and its inputs."""
    found = []
    for call in calls:
        if call[0] == "api" and call[1].endswith("/actions/workflows/ci.yml/dispatches"):
            fields = [call[i + 1] for i, word in enumerate(call) if word == "-f"]
            found.append([dispatch_field(field) for field in fields])
    return found


def dispatch_field(field):
    """A field of the dispatch call as its branch or its input; one that GitHub would not take for an input says so."""
    if field.startswith("ref="):
        return field.removeprefix("ref=")
    named = re.fullmatch(r"inputs\[(\w+)\]=(.*)", field, re.DOTALL)
    return f"{named[1]}={named[2]}" if named else f"not an input: {field}"


class CiFixture:
    def __init__(self):
        self.dir = tempfile.mkdtemp(prefix="ci-wait-")
        self.origin = os.path.join(self.dir, "origin.git")
        self.work = os.path.join(self.dir, "work")
        self.scenario = os.path.join(self.dir, "scenario.json")
        self.log = os.path.join(self.dir, "gh.log")
        self.git(self.dir, "init", "-q", "--bare", self.origin)
        self.git(self.dir, "init", "-q", "-b", BRANCH, self.work)
        with open(os.path.join(self.work, "a.txt"), "w", encoding="utf-8") as handle:
            handle.write("a\n")
        self.git(self.work, "add", "-A")
        self.git(self.work, "commit", "-q", "-m", "a")
        self.git(self.work, "remote", "add", "origin", self.origin)
        self.git(self.work, "push", "-q", "origin", BRANCH)
        self.head = self.git(self.work, "rev-parse", "HEAD").strip()

    def close(self):
        shutil.rmtree(self.dir, ignore_errors=True)

    def git(self, cwd, *args):
        return subprocess.run(["git", *args], cwd=cwd, check=True, capture_output=True, text=True, timeout=60,
                              env={**os.environ, **GIT_ENV}).stdout

    def run_record(self, run_id, event, conclusion="success", jobs=None, status="completed", log=""):
        return {"databaseId": run_id, "event": event, "headSha": self.head, "workflow": "ci.yml", "status": status,
                "conclusion": conclusion, "jobs": jobs if jobs is not None else [job(f"job-{run_id}", conclusion)],
                "log": log}

    def scenario_with(self, runs, dispatch=(), foreign=()):
        with open(self.scenario, "w", encoding="utf-8") as handle:
            json.dump({"repo": "owner/repo", "runs": list(runs), "dispatch": list(dispatch), "foreign": list(foreign)}, handle)

    def run(self, script, *args, env=None):
        env = {**os.environ, **GIT_ENV, "PATH": FAKE_GH + os.pathsep + os.environ["PATH"],
               "FAKE_GH_SCENARIO": self.scenario, "FAKE_GH_LOG": self.log, **(env or {})}
        result = subprocess.run(["bash", script, *args], cwd=self.work, capture_output=True, text=True, timeout=120,
                                env=env)
        return result.returncode, result.stdout, result.stderr

    def gh_calls(self):
        if not os.path.exists(self.log):
            return []
        with open(self.log, encoding="utf-8") as handle:
            return [json.loads(line) for line in handle]


class CiWaitTests(unittest.TestCase):
    def fixture(self):
        fixture = CiFixture()
        self.addCleanup(fixture.close)
        return fixture

    def test_event_filter_reads_the_push_run(self):
        f = self.fixture()
        f.scenario_with([f.run_record(11, "push"), f.run_record(12, "workflow_dispatch", "failure")])
        code, out, err = f.run(CI_WAIT, "--event", "push")
        self.assertEqual(0, code, out + err)
        self.assertIn("https://github.com/owner/repo/actions/runs/11", out)
        self.assertNotIn("job-12", out)

    def test_red_run_prints_failed_log(self):
        f = self.fixture()
        f.scenario_with([f.run_record(11, "push", "failure", log="boom\n")])
        code, out, err = f.run(CI_WAIT)
        self.assertEqual(1, code, out + err)
        self.assertIn("job-11 | failure", out)
        self.assertIn("boom", out)

    def test_red_run_without_failed_log_prints_the_failed_steps_job_log(self):
        f = self.fixture()
        corpus = job("corpus", "failure", steps=[
            {"name": "Build", "conclusion": "success", "started_at": "2026-11-29T04:00:00Z",
             "completed_at": "2026-11-29T04:00:59Z"},
            {"name": "Corpus tests", "conclusion": "failure", "started_at": "2026-11-29T04:01:00Z",
             "completed_at": "2026-11-29T04:02:05Z"},
        ])
        corpus["log"] = ("2026-11-29T04:00:30.1234567Z building\r\n"
                         "2026-11-29T04:01:10.0000000Z failed row DownloadStream\r\n"
                         "2026-11-29T04:02:05.9000000Z end of step\r\n"
                         "2026-11-29T04:02:06.0000000Z post step\r\n")
        f.scenario_with([f.run_record(11, "push", "failure", jobs=[corpus])])
        code, out, err = f.run(CI_WAIT)
        self.assertEqual(1, code, out + err)
        self.assertIn("--- failed step: Corpus tests", out)
        self.assertIn("failed row DownloadStream", out)
        self.assertIn("end of step", out)
        self.assertNotIn("building", out)
        self.assertNotIn("post step", out)
        self.assertNotIn("\r", out)

    def test_dispatch_waits_for_its_own_run(self):
        f = self.fixture()
        f.scenario_with(
            [f.run_record(20, "workflow_dispatch"), f.run_record(21, "workflow_dispatch", None, status="in_progress")],
            [f.run_record(22, "workflow_dispatch", "failure")],
        )
        code, out, err = f.run(CI_DISPATCH, "corpus=true")
        self.assertEqual(1, code, out + err)
        self.assertIn("job-22 | failure", out)
        self.assertNotIn("job-20", out)
        self.assertEqual([[BRANCH, "corpus=true"]], dispatches(f.gh_calls()))

    def test_dispatch_branch_override(self):
        f = self.fixture()
        f.git(f.work, "switch", "-q", "-c", "auto/x")
        f.scenario_with([], [f.run_record(22, "workflow_dispatch")])
        code, out, err = f.run(CI_DISPATCH, "corpus=true")
        self.assertEqual(2, code, out + err)
        self.assertEqual([], dispatches(f.gh_calls()))

        code, out, err = f.run(CI_DISPATCH, "corpus=true", env={"CI_DISPATCH_BRANCH": BRANCH})
        self.assertEqual(0, code, out + err)
        self.assertEqual([[BRANCH, "corpus=true"]], dispatches(f.gh_calls()))

        with open(os.path.join(f.work, "b.txt"), "w", encoding="utf-8") as handle:
            handle.write("b\n")
        f.git(f.work, "add", "-A")
        f.git(f.work, "commit", "-q", "-m", "b")
        calls = len(f.gh_calls())
        code, out, err = f.run(CI_DISPATCH, "corpus=true", env={"CI_DISPATCH_BRANCH": BRANCH})
        self.assertEqual(2, code, out + err)
        self.assertEqual([], dispatches(f.gh_calls()[calls:]))

    def test_expect_step(self):
        for step, expected in (("skipped", 1), ("success", 0)):
            with self.subTest(step):
                f = self.fixture()
                corpus = job("corpus", steps=[{"name": "Build", "conclusion": "success"},
                                              {"name": "Corpus tests", "conclusion": step}])
                f.scenario_with([], [f.run_record(22, "workflow_dispatch", jobs=[corpus])])
                code, out, err = f.run(CI_DISPATCH, "--expect-step", "Corpus tests", "corpus=true")
                self.assertEqual(expected, code, out + err)

    def test_expect_step_repeats(self):
        for step, expected in (("success", 0), ("skipped", 1)):
            with self.subTest(step):
                f = self.fixture()
                linux = job("linux", steps=[{"name": "AOT tests (linux-x64)", "conclusion": "success"}])
                osx = job("osx", steps=[{"name": "AOT tests (osx-arm64)", "conclusion": step}])
                f.scenario_with([], [f.run_record(22, "workflow_dispatch", jobs=[linux, osx])])
                code, out, err = f.run(CI_DISPATCH, "--expect-step", "AOT tests (linux-x64)",
                                       "--expect-step", "AOT tests (osx-arm64)", "aot=true")
                self.assertEqual(expected, code, out + err)
                if expected:
                    self.assertIn("AOT tests (osx-arm64)", err)
                    self.assertNotIn("AOT tests (linux-x64)", err)
        f = self.fixture()
        f.scenario_with([], [f.run_record(22, "workflow_dispatch")])
        code, out, err = f.run(CI_DISPATCH, "--expect-step")
        self.assertEqual(2, code, out + err)
        self.assertEqual([], dispatches(f.gh_calls()))

    def test_each_of_two_dispatches_started_together_waits_for_its_own_run(self):
        for own, foreign in ((22, 23), (23, 22)):
            with self.subTest(own=own):
                f = self.fixture()
                f.scenario_with([], [f.run_record(own, "workflow_dispatch")],
                                [f.run_record(foreign, "workflow_dispatch", "failure")])
                code, out, err = f.run(CI_DISPATCH, "corpus=true")
                self.assertEqual(0, code, out + err)
                self.assertIn(f"job-{own}", out)
                self.assertNotIn(f"job-{foreign}", out)

    def test_a_dispatch_that_is_not_answered_with_a_run_id_exits_2(self):
        for refusal in (None, "gh: Unexpected inputs provided (HTTP 422)"):
            with self.subTest(refusal=refusal):
                f = self.fixture()
                f.scenario_with([f.run_record(20, "workflow_dispatch")], [], [f.run_record(23, "workflow_dispatch")])
                if refusal:
                    with open(f.scenario, encoding="utf-8") as handle:
                        scenario = json.load(handle)
                    with open(f.scenario, "w", encoding="utf-8") as handle:
                        json.dump({**scenario, "refuse_dispatch": refusal}, handle)
                run_file = os.path.join(f.dir, "run-file")
                code, out, err = f.run(CI_DISPATCH, "corpus=true", env={"CI_DISPATCH_RUN_FILE": run_file})
                self.assertEqual(2, code, out + err)
                self.assertIn(refusal or "a run may have started", err)
                self.assertEqual(1, len(dispatches(f.gh_calls())))
                self.assertEqual("", out)
                self.assertFalse(os.path.exists(run_file))

    def test_run_file_holds_the_run_id(self):
        f = self.fixture()
        f.scenario_with([], [f.run_record(101, "workflow_dispatch")])
        plain = f.run(CI_DISPATCH, "corpus=true")
        run_file = os.path.join(f.dir, "run-file")
        f.scenario_with([], [f.run_record(101, "workflow_dispatch")])
        recorded = f.run(CI_DISPATCH, "corpus=true", env={"CI_DISPATCH_RUN_FILE": run_file})
        self.assertEqual(plain[:2], recorded[:2])
        self.assertEqual(0, recorded[0], recorded[1] + recorded[2])
        with open(run_file, encoding="utf-8") as handle:
            self.assertEqual("101\n", handle.read())

        os.remove(run_file)
        skipped = job("corpus", steps=[{"name": "Corpus tests", "conclusion": "skipped"}])
        f.scenario_with([], [f.run_record(101, "workflow_dispatch", jobs=[skipped])])
        code, out, err = f.run(CI_DISPATCH, "--expect-step", "Corpus tests", "corpus=true",
                               env={"CI_DISPATCH_RUN_FILE": run_file})
        self.assertEqual(1, code, out + err)
        with open(run_file, encoding="utf-8") as handle:
            self.assertEqual("101\n", handle.read())

    def test_dispatch_refuses_unpushed_head(self):
        def detached(f):
            f.git(f.work, "switch", "-q", "--detach")

        def ahead(f):
            f.git(f.work, "commit", "-q", "--allow-empty", "-m", "ahead")

        for arrange in (detached, ahead):
            with self.subTest(arrange.__name__):
                f = self.fixture()
                f.scenario_with([], [f.run_record(22, "workflow_dispatch")])
                arrange(f)
                code, out, err = f.run(CI_DISPATCH, "corpus=true")
                self.assertEqual(2, code, out + err)
                self.assertEqual([], dispatches(f.gh_calls()))


class PushRunLimitTests(unittest.TestCase):
    """--event push gives the push run of a feat/remote* branch 30 minutes from the push and names what made it slow."""

    def wait(self, *args, branch="feat/remote-x", age, jobs, **record):
        f = CiFixture()
        self.addCleanup(f.close)
        f.scenario_with([{**f.run_record(11, "push", jobs=jobs), "head_branch": branch, "run_started_at": ago(age), **record}])
        code, out, err = f.run(CI_WAIT, *args)
        cancelled = [call for call in f.gh_calls() if call[:2] == ["run", "cancel"]]
        self.assertIn(cancelled, ([], [["run", "cancel", "11"]]))
        return code, out, err, bool(cancelled)

    def test_a_run_in_time_prints_each_jobs_wait_and_run_time(self):
        code, out, err, cancelled = self.wait("--event", "push", age=20, jobs=[
            timed("tools", 20, 18, 6), timed("agree", 6, 5.5, 5), job("scenes", "skipped")])
        self.assertEqual((0, False), (code, cancelled), out + err)
        self.assertIn("tools | success | GitHub Actions 1 | ubuntu-24.04 | waited 2.0 min | ran 12.0 min\n", out)
        self.assertIn("agree | success | GitHub Actions 1 | ubuntu-24.04 | waited 0.5 min | ran 0.5 min\n", out)
        self.assertRegex(out, r"(?m)^scenes \| skipped \| .* \| ubuntu-24\.04$")
        self.assertNotIn("slow part", out + err)

    def test_a_run_that_ends_while_it_is_watched_is_left_alone(self):
        code, out, err, cancelled = self.wait("--event", "push", age=10, jobs=[timed("tools", 10, 9, None)],
                                              status="in_progress", conclusion=None, finishes=True)
        self.assertEqual((0, False), (code, cancelled), out + err)

    def test_a_queue_that_is_too_long_cancels_the_run_and_is_named(self):
        code, out, err, cancelled = self.wait("--event", "push", age=31, status="in_progress", conclusion=None, jobs=[
            timed("tools", 31, 26, 14), timed("framework-jit", 31, 5, None), timed("remote", 31, None, None)])
        self.assertEqual((1, True), (code, cancelled), out + err)
        self.assertRegex(out, r"remote \| cancelled \| - \| ubuntu-24\.04 \| waited 31\.\d min \| ran 0\.0 min")
        self.assertRegex(err, r"cancelled after 3\d\.\d minutes, the limit is 30")
        self.assertRegex(err, r"slow part: the queue, remote waited 31\.\d min")

    def test_a_job_that_is_too_long_cancels_the_run_at_the_limit_and_is_named(self):
        # Two seconds before the limit the run still goes on, so the script waits for the limit itself.
        age = 30 - 2 / 60
        code, out, err, cancelled = self.wait("--event", "push", age=age, status="in_progress", conclusion=None, jobs=[
            timed("tools", age, 29, 17), timed("framework-aot", age, 28, None)])
        self.assertEqual((1, True), (code, cancelled), out + err)
        self.assertRegex(err, r"slow part: framework-aot ran 28\.\d min")

    def test_a_run_that_ended_late_is_red_without_a_cancel(self):
        code, out, err, cancelled = self.wait("--event", "push", age=90, jobs=[timed("tools", 90, 89, 50)])
        self.assertEqual((1, False), (code, cancelled), out + err)
        self.assertRegex(err, r"took 40\.0 minutes, the limit is 30")
        self.assertIn("slow part: tools ran 39.0 min", err)

    def test_no_other_run_has_the_limit(self):
        for args, record in (
            (("--event", "push"), {"branch": "feat/x"}),
            ((), {}),
            (("--run", "11"), {"event": "workflow_dispatch"}),
            (("--event", "push", "--run", "11"), {"event": "workflow_dispatch"}),
        ):
            with self.subTest(args=args, **record):
                code, out, err, cancelled = self.wait(*args, age=90, jobs=[timed("corpus", 90, 89, None)],
                                                      status="in_progress", conclusion=None, finishes=True, **record)
                self.assertEqual((0, False), (code, cancelled), out + err)


if __name__ == "__main__":
    unittest.main()
