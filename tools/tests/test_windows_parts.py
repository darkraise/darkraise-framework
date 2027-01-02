"""The Windows suite of ci.yml runs in parts side by side: every step is in the part it belongs to, with its command,
its traits, its floor and its limit, and each part builds what it runs.

What a part runs is worked out here as GitHub does it, from the matrix and the conditions of the steps. The tables below
are the suite: a step that is added, moved or changed is changed here too, on purpose.
"""

import os
import re
import unittest

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORKSPACE = '"$GITHUB_WORKSPACE/test-results/'
RESULTS = '"${{ github.workspace }}/test-results/'
APP = '& "${{ runner.temp }}/data-aot/darkraise-data-tests.exe"'

CORE = (
    "tools/test.sh --project core --program {} --timeout 1200 --no-build -c Release --exclude-trait Category=Timing"
    " --exclude-trait Category=SqliteFaults --exclude-trait Category=EncodeMemory --trx " + WORKSPACE + 'core"'
)
# Its script has two lines before this one, which fetch the reference sqlite3 and announce it.
SQLITE = (
    'DARKRAISE_SQLITE3="$(python tools/data/sqlite_reference.py fetch)"\nexport DARKRAISE_SQLITE3\n'
    'tools/test.sh --project core --no-build -c Release "FullyQualifiedName~Darkraise.Tests.Data.Drivers.Sqlite"'
    " --exclude-trait Category=SqliteFaults --trx " + WORKSPACE + 'sqlite"\n'
)
SOLUTION = '"Darkraise Framework.slnx"'
UNIT_TESTS = '"tests/Darkraise.Tests/Darkraise.Tests.csproj"'
FRAMEWORK_TESTS = '"tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj"'


def build(target):
    return {"Restore": f"dotnet restore {target}", "Build": f"dotnet build {target} --no-restore -c Release"}


# Each part's steps that build or test, in their order, with the whole command.
COMMANDS = {
    "windows (core 1)": {**build(UNIT_TESTS), "SQLite engine tests": SQLITE, "Core tests": CORE.format("tests --part 1/2")},
    "windows (core 2)": {**build(UNIT_TESTS), "Core tests": CORE.format("tests --part 2/2")},
    "windows (framework 1)": {**build(FRAMEWORK_TESTS), "Core tests": CORE.format("framework --part 1/2")},
    "windows (framework 2)": {**build(FRAMEWORK_TESTS), "Core tests": CORE.format("framework --part 2/2")},
    "windows (solution)": {
        **build(SOLUTION),
        "Core tests": CORE.format("acceptance"),
        "Win32UI tests": "tools/test.sh --project win32ui --no-build -c Release --exclude-trait Category=Timing"
        " --exclude-trait Category=SystemFontDependent --trx " + WORKSPACE + 'win32ui"',
        "Imaging editor tests": "tools/test.sh --project editor --no-build -c Release --exclude-trait Category=Timing"
        " --trx " + WORKSPACE + 'editor"',
    },
    "windows-data (jit)": {
        **build(UNIT_TESTS),
        "Data tests": "dotnet tests/Darkraise.Tests/bin/Release/net11.0/Darkraise.Tests.dll --no-ansi"
        ' --filter-trait "Category=Database" --minimum-expected-tests 979 --timeout 1140s --report-trx'
        " --results-directory " + RESULTS + 'data"',
    },
    "windows-data (aot)": {
        "Publish the data test app": "dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
        ' -c Release -r win-x64 -o "${{ runner.temp }}/data-aot"',
        "Publish the data sample": "dotnet publish samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj"
        ' -c Release -r win-x64 -o "${{ runner.temp }}/data-sample"',
        "Data test app (no server)": APP
        + " --results " + RESULTS + 'data-aot-no-server/data-aot-no-server.trx" --minimum-expected-tests 19',
        "Data tests (NativeAOT)": APP + " --results " + RESULTS + 'data-aot/data-aot.trx" --minimum-expected-tests 979',
    },
    "windows-agree": {
        "Data runs agree": "python3 tools/ci-summary.py --same-counts data=test-results/data data-aot=test-results/data-aot",
    },
}
SERVERS = [
    "Installed server state",
    "Start database server",
    "Restore the MySQL zip",
    "Download the MySQL zip",
    "Start MySQL server",
    "Restore the SQL Server Express media",
    "Download the SQL Server Express media",
    "Start SQL Server Express",
]
SERVERS_END = ["Stop database server", "Installed server unchanged"]
END = ["Summary", "Upload test results"]
STEPS = {
    "windows (core 1)": ["Restore", "Build", "SQLite engine tests", "Core tests", *END],
    "windows (core 2)": ["Restore", "Build", "Core tests", *END],
    "windows (framework 1)": ["Restore", "Build", "Core tests", *END],
    "windows (framework 2)": ["Restore", "Build", "Core tests", *END],
    "windows (solution)": ["Restore", "Build", "Core tests", "Win32UI tests", "Imaging editor tests", *END],
    "windows-data (jit)": ["Restore", "Build", *SERVERS, "Data tests", *SERVERS_END, *END],
    "windows-data (aot)": [
        "Publish the data test app",
        "Publish the data sample",
        "Data test app (no server)",
        *SERVERS,
        "Data tests (NativeAOT)",
        "Data sample (win-x64)",
        *SERVERS_END,
        *END,
    ],
    "windows-agree": ["Download the JIT results", "Download the NativeAOT results", "Data runs agree"],
}
LIMITS = {
    "SQLite engine tests": 20,
    "Data test app (no server)": 10,
    "Start database server": 10,
    "Download the MySQL zip": 10,
    "Start MySQL server": 10,
    "Download the SQL Server Express media": 15,
    "Start SQL Server Express": 40,
    "Data tests": 20,
    "Data tests (NativeAOT)": 20,
    "Data sample (win-x64)": 15,
}
ARTIFACTS = {
    "windows (core 1)": "test-results-core 1",
    "windows (core 2)": "test-results-core 2",
    "windows (framework 1)": "test-results-framework 1",
    "windows (framework 2)": "test-results-framework 2",
    "windows (solution)": "test-results-solution",
    "windows-data (jit)": "test-results-data-jit",
    "windows-data (aot)": "test-results-data-aot",
}


def ci():
    with open(os.path.join(ROOT, ".github", "workflows", "ci.yml"), encoding="utf-8") as f:
        return yaml.safe_load(f)["jobs"]


def resolve(text, matrix):
    """The text with the matrix values put in, as the runner sees it."""
    return re.sub(r"\$\{\{ matrix\.([\w-]+) \}\}", lambda m: str(matrix[m.group(1)]), str(text))


def parts():
    """Each Windows job as it appears in a run: its name, the job it is made of and its matrix values."""
    result = {}
    for key, job in ci().items():
        if key.startswith("windows"):
            for matrix in job.get("strategy", {}).get("matrix", {}).get("include", [{}]):
                name = resolve(job.get("name", key), matrix)
                assert name not in result, f"two jobs are named {name}"
                result[name] = (job, matrix)
    return result


def holds(condition, matrix, outcomes, failed):
    """Whether a step runs, in a run that nobody cancels; a step whose condition names no status function needs all before it green."""
    text = re.sub(r"^\$\{\{(.*)\}\}$", r"\1", str(condition).strip())
    if not re.search(r"\b(always|cancelled|failure|success)\(\)", text) and failed:
        return False
    text = text.replace("always()", "True").replace("cancelled()", "False")
    text = text.replace("failure()", str(failed)).replace("success()", str(not failed))
    text = re.sub(r"steps\.([\w-]+)\.outcome", lambda m: repr(outcomes.get(m.group(1), "")), text)
    text = re.sub(r"steps\.[\w-]+\.outputs\.[\w-]+", "''", text)
    text = re.sub(r"matrix\.([\w-]+)", lambda m: repr(matrix.get(m.group(1), "")), text)
    text = re.sub(r"!(?!=)", " not ", text.replace("&&", " and ").replace("||", " or "))
    return bool(eval(text.strip(), {"__builtins__": {}}))  # noqa: S307 - the repository's own workflow


def run(job, matrix, red=()):
    """The named steps that run in this part when the steps in `red` fail and every other passes."""
    outcomes, ran, failed = {}, [], False
    for step in job["steps"]:
        runs = holds(step.get("if", "success()"), matrix, outcomes, failed)
        outcome = "skipped" if not runs else "failure" if step.get("name") in red else "success"
        failed = failed or outcome == "failure" and not step.get("continue-on-error", False)
        if "id" in step:
            outcomes[step["id"]] = outcome
        if runs and "name" in step:
            ran.append(step)
    return ran


def names(ran):
    return [step["name"] for step in ran]


class WindowsPartsTests(unittest.TestCase):
    maxDiff = None

    def setUp(self):
        self.parts = parts()

    def test_each_part_runs_its_steps_and_no_other(self):
        self.assertEqual(STEPS, {name: names(run(*part)) for name, part in self.parts.items()})

    def test_every_step_runs_in_a_part(self):
        """A step that no part reaches would be missing in silence."""
        for key, job in ci().items():
            if key.startswith("windows"):
                named = {step["name"] for step in job["steps"] if "name" in step}
                reached = {name for part in self.parts.values() if part[0]["steps"] == job["steps"] for name in names(run(*part))}
                self.assertEqual(named, reached, key)

    def test_each_part_builds_and_tests_with_these_commands(self):
        for name, (job, matrix) in self.parts.items():
            commands = {
                step["name"]: resolve(step["run"], matrix) for step in run(job, matrix) if step["name"] in COMMANDS[name]
            }
            self.assertEqual(COMMANDS[name], commands, name)

    def test_the_programs_of_the_core_suite_run_whole_once(self):
        with open(os.path.join(ROOT, "tools", "test.sh"), encoding="utf-8") as f:
            script = f.read()
        started = set(re.findall(r"\bwants (\w+)", script))
        self.assertEqual(3, len(re.findall(r"(?m)^\s+run_process (?:core|\"core \()", script)))
        programs = [
            program
            for job, matrix in self.parts.values()
            for step in run(job, matrix)
            for program in re.findall(r"--program (\S+(?: --part \S+)?)", resolve(step.get("run", ""), matrix))
        ]
        halves = [f"{program} --part {part}" for program in ("framework", "tests") for part in ("1/2", "2/2")]
        self.assertEqual(sorted([*(started - {"framework", "tests"}), *halves]), sorted(programs))

    def test_a_red_step_takes_no_other_test_with_it(self):
        for name, red, still in (
            ("windows (solution)", "Core tests", ["Win32UI tests", "Imaging editor tests"]),
            ("windows (solution)", "Win32UI tests", ["Imaging editor tests"]),
            ("windows-data (jit)", "Data tests", SERVERS_END),
            ("windows-data (aot)", "Data test app (no server)", ["Data tests (NativeAOT)", "Data sample (win-x64)", *SERVERS_END]),
            ("windows-data (aot)", "Data tests (NativeAOT)", ["Data sample (win-x64)", *SERVERS_END]),
            ("windows-data (aot)", "Publish the data test app", ["Data sample (win-x64)", *SERVERS_END]),
            ("windows-data (aot)", "Publish the data sample", ["Data test app (no server)", "Data tests (NativeAOT)", *SERVERS_END]),
        ):
            ran = names(run(*self.parts[name], red={red}))
            for step in (*still, *END):
                self.assertIn(step, ran, f"{name}: {red} is red")

    def test_nothing_is_tested_that_was_not_built(self):
        for name in (
            "windows (core 1)",
            "windows (core 2)",
            "windows (framework 1)",
            "windows (framework 2)",
            "windows (solution)",
            "windows-data (jit)",
        ):
            for red in ("Restore", "Build"):
                ran = names(run(*self.parts[name], red={red}))
                self.assertEqual([], [step for step in ran if "tests" in step or step.startswith("Start ")], f"{name}: {red}")

    def test_the_limits_are_these(self):
        for name, (job, matrix) in self.parts.items():
            self.assertEqual(5 if name == "windows-agree" else 30, job.get("timeout-minutes"), name)
            for step in run(job, matrix):
                self.assertEqual(LIMITS.get(step["name"]), step.get("timeout-minutes"), f"{name}: {step['name']}")

    def test_a_red_test_makes_its_part_red_and_no_part_stops_another(self):
        for name, (job, _) in self.parts.items():
            self.assertNotIn("continue-on-error", job, name)
            forgiven = [step["name"] for step in job["steps"] if "continue-on-error" in step]
            self.assertEqual([] if name == "windows-agree" else END, forgiven, name)
            if name != "windows-agree":
                self.assertIs(False, job["strategy"]["fail-fast"], name)
                self.assertNotIn("max-parallel", job["strategy"], name)
                self.assertNotIn("needs", job, name)
                self.assertEqual("windows-latest", job["runs-on"], name)
                self.assertEqual("github.event_name != 'push' && inputs.windows", job["if"], name)

    def test_only_the_data_parts_go_without_lfs(self):
        for name, (job, _) in self.parts.items():
            (checkout,) = [step for step in job["steps"] if str(step.get("uses", "")).startswith("actions/checkout@")]
            self.assertEqual(name.startswith("windows ("), checkout.get("with", {}).get("lfs", False), name)

    def test_each_part_always_keeps_its_results(self):
        for name, artifact in ARTIFACTS.items():
            job, matrix = self.parts[name]
            (upload,) = [step for step in job["steps"] if step.get("name") == "Upload test results"]
            self.assertEqual("always()", upload["if"], name)
            self.assertEqual("actions/upload-artifact@v4", upload["uses"], name)
            self.assertEqual(artifact, resolve(upload["with"]["name"], matrix))
            self.assertEqual("test-results", upload["with"]["path"], name)
            self.assertEqual(7, upload["with"]["retention-days"], name)

    def test_the_two_data_runs_are_compared_once_both_have_passed(self):
        job = ci()["windows-agree"]
        # Two parts of `windows` are red by known tests: waiting for that job would leave the comparison out.
        self.assertEqual("windows-data", job["needs"])
        self.assertNotIn("if", job)
        self.assertEqual("ubuntu-24.04", job["runs-on"])
        downloads = [step for step in job["steps"] if str(step.get("uses", "")).startswith("actions/download-artifact@")]
        self.assertEqual(
            [{"name": ARTIFACTS[f"windows-data ({part})"], "path": "test-results"} for part in ("jit", "aot")],
            [step["with"] for step in downloads],
        )
        for step in job["steps"]:
            self.assertNotIn("if", step)


if __name__ == "__main__":
    unittest.main()
