import os
import re
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_workflows import jobs, read, steps, top_level_block  # noqa: E402

# The steps the single `linux` job of portable-tests.yml ran on a push at 09179e1b4 (corpus false, database true).
PUSH_STEPS_AT_09179E1B4 = [
    "actions/checkout@v4",
    "Remove the image's .NET",
    "Host check",
    "LFS objects",
    "Bench tools",
    "Tool tests",
    "./.github/actions/setup-dotnet",
    "Build",
    "Test",
    "Upload encode differences",
    "Publish the AOT test app",
    "AOT tests (linux-x64)",
    "Publish the AOT test app (x86-64-v3)",
    "AOT tests (linux-x64, x86-64-v3)",
    "Build the framework tests",
    "Framework tests (JIT)",
    "Publish the framework tests",
    "Framework tests (linux-x64)",
    "Framework runs agree",
    "Framework coverage",
    "Rebuild reports from journals",
    "Publish the data test app",
    "Publish the data test app with PostgreSQL only",
    "Publish the data test app with MySQL only",
    "Data driver selection",
    "Publish the data sample",
    "Start database servers",
    "Data tests",
    "Data tests (NativeAOT)",
    "Data runs agree",
    "Data sample (linux-x64)",
    "Stop database servers",
    "Summary",
    "Shut down the build server",
]
PER_JOB = {
    "actions/checkout@v4",
    "Remove the image's .NET",
    "Host check",
    "LFS objects",
    "Bench tools",
    "./.github/actions/setup-dotnet",
    "Build",
    "Start database servers",
    "Stop database servers",
    "Summary",
    "Upload data-results",
    "Upload data-aot-results",
    "Download data-results",
    "Download data-aot-results",
    "Shut down the build server",
}
TEST_STEP = re.compile(r"^Test \(\$\{\{ matrix\.shard \}\}/(\d+)\)$")


def step_name(step):
    return re.sub(r"^\s*- (name|uses): ", "", step[0]).strip()


def linux_jobs():
    return {job: body for job, body in jobs(read("portable-tests.yml")).items() if "runs-on: ubuntu-24.04" in "\n".join(body)}


def shard_job():
    for job, body in linux_jobs().items():
        for step in steps(body):
            match = TEST_STEP.match(step_name(step))
            if match:
                return body, step, int(match.group(1))
    raise AssertionError("no Test (${{ matrix.shard }}/<n>) step in any Linux job")


def matrix_entries(body):
    """The `include` entries of a job's strategy matrix, each a dict of its scalar fields."""
    entries, current, inside = [], None, False
    for line in body:
        if re.match(r"^\s+include:\s*$", line):
            inside = True
            continue
        if not inside:
            continue
        if re.match(r"^ {0,7}\S", line) or re.match(r"^\s+steps:", line):
            break
        match = re.match(r"^\s+(- )?([\w-]+):\s*(.*)$", line)
        if not match:
            continue
        if match.group(1):
            current = {}
            entries.append(current)
        current[match.group(2)] = match.group(3).strip().strip('"')
    return entries


class PushRunSplitTests(unittest.TestCase):
    def test_every_push_step_runs_in_exactly_one_job(self):
        layout = linux_jobs()
        self.assertGreaterEqual(len(layout), 5, sorted(layout))
        named = {job: [step_name(step) for step in steps(body)] for job, body in layout.items()}
        for name in PUSH_STEPS_AT_09179E1B4:
            with self.subTest(step=name):
                if name == "Test":
                    shard_job()
                    continue
                holders = [job for job, names in named.items() if name in names]
                self.assertTrue(holders, f"no job runs {name}")
                if name not in PER_JOB:
                    self.assertEqual(1, len(holders), f"{name} runs in {holders}")

    def test_test_shards_partition_the_suite(self):
        body, step, n = shard_job()
        self.assertIn(n, range(3, 7))
        entries = matrix_entries(body)
        self.assertEqual([str(k) for k in range(1, n + 1)], [entry.get("shard") for entry in entries])
        included = [entry for entry in entries if entry["option"] == "filter-namespace"]
        self.assertEqual(n - 1, len(included))
        self.assertEqual("filter-not-namespace", entries[-1]["option"])
        seen = []
        for entry in included:
            names = entry["namespaces"].split()
            self.assertTrue(names, entry)
            for name in names:
                for other in seen:
                    self.assertFalse(name == other or name.startswith(other + ".") or other.startswith(name + "."), (name, other))
            seen.extend(names)
        self.assertEqual(sorted(seen), sorted(entries[-1]["namespaces"].split()))
        text = "\n".join(step)
        self.assertIn('--$option "$name" --$option "$name.*"', text.replace("${{ matrix.option }}", "$option"))
        for entry in entries:
            for key in ("core-minimum", "acceptance-minimum"):
                self.assertRegex(entry.get(key, ""), r"^\d+$", entry)
            self.assertGreaterEqual(int(entry["core-minimum"]), 1, entry)
        for assembly, key in (("Darkraise.Tests", "core-minimum"), ("Darkraise.Acceptance.Tests", "acceptance-minimum")):
            with self.subTest(assembly=assembly):
                run = re.search(rf"dotnet tests/{re.escape(assembly)}/bin/Release/net11\.0/{re.escape(assembly)}\.dll(?:[^\n]*\\\n)*[^\n]*", text)
                self.assertIsNotNone(run, text)
                self.assertIn(f"--minimum-expected-tests ${{{{ matrix.{key} }}}}", run.group(0))
        self.assertRegex(text, r'if \[ "\$\{\{ matrix\.acceptance-minimum \}\}" != 0 \]')

    def test_inner_bounds_fire_before_the_job_bound(self):
        # A hang should end in the test host's or the step's own timeout report, not in a job cancel.
        for job, body in linux_jobs().items():
            text = "\n".join(body)
            bound = re.search(r"(?m)^    timeout-minutes: (\d+)$", text)
            with self.subTest(job=job):
                self.assertIsNotNone(bound, text)
                limit = int(bound.group(1))
                for minutes in re.findall(r"(?m)^        timeout-minutes: (\d+)$", text):
                    self.assertLess(int(minutes), limit)
                for seconds in re.findall(r"--timeout (\d+)s\b", text):
                    self.assertLess(int(seconds), limit * 60)

    def test_ci_runs_on_auto_branches(self):
        push = top_level_block(read("ci.yml"), "on")
        text = "\n".join(push)
        match = re.search(r"\n  push:\n    branches:\n((?:      - .*\n?)+)", text + "\n")
        self.assertIsNotNone(match, text)
        branches = [line.strip()[2:].strip('"') for line in match.group(1).splitlines()]
        self.assertEqual(["feat/**", "auto/**"], branches)


if __name__ == "__main__":
    unittest.main()
