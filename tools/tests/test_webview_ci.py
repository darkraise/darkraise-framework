import os
import re
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_workflows import ROOT, jobs, read, step_script, steps  # noqa: E402

CORE_TESTS = os.path.join(ROOT, "tests", "Darkraise.Core.Tests")
GUARD = os.path.join(CORE_TESTS, "Web", "WebviewTraitTests.cs")
FOLDERS = ("Css", "Layout", "Scripting", "Web")
JIT = "dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build"


def named(body):
    return {re.sub(r"^\s*- (name|uses): ", "", step[0]).strip(): (i, step) for i, step in enumerate(steps(body))}


def flat(step):
    return " ".join(line.strip().rstrip("\\").strip() for line in step)


def facts():
    """The [Fact] methods under the renderer's test folders that are not skipped: each runs exactly once."""
    count = 0
    for folder in FOLDERS:
        for directory, _, files in os.walk(os.path.join(CORE_TESTS, folder)):
            for name in files:
                if name.endswith(".cs"):
                    with open(os.path.join(directory, name), encoding="utf-8") as handle:
                        count += len(re.findall(r"\[Fact(?!\s*\(\s*Skip)", handle.read()))
    return count


class WebviewJobTests(unittest.TestCase):
    def setUp(self):
        self.portable = jobs(read("portable-tests.yml"))

    def test_the_job_builds_and_runs_the_webview_tests_under_the_jit_only(self):
        body = self.portable["webview"]
        text = "\n".join(body)
        self.assertIn("    runs-on: ubuntu-24.04", body)
        self.assertIn("    timeout-minutes: 12", body)
        self.assertIn("    if: ${{ inputs.only == '' }}", body)
        by_name = named(body)
        order = ["Build the Webview tests", "Webview tests (JIT)", "Rebuild the Webview report from its journal", "Summary"]
        self.assertEqual([by_name[name][0] for name in order], sorted(by_name[name][0] for name in order))
        self.assertLess(by_name["./.github/actions/setup-dotnet"][0], by_name["Build the Webview tests"][0])

        build = "\n".join(by_name["Build the Webview tests"][1])
        self.assertIn("        id: webview", build)
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2", build)

        run = flat(by_name["Webview tests (JIT)"][1])
        self.assertIn("if: ${{ !cancelled() && steps.webview.outcome == 'success' }}", run)
        self.assertIn(f"{JIT} --trait Category=Webview --not-trait Category=Timing --minimum-expected-tests ", run)
        self.assertIn('--results-directory "$GITHUB_WORKSPACE/test-results/webview"', run)
        self.assertIn("--report-trx --report-trx-filename webview.trx", run)
        self.assertIn('--journal "$RUNNER_TEMP/webview.journal"', run)
        self.assertRegex(run, r"timeout-minutes: (\d|1[01]) ")

        # D17: NativeAOT is proven by the AOT check app, not by a second run of these tests.
        for absent in ("dotnet publish", "-r linux-x64", "core-tests-aot", "ci-list-uids", "--same-counts", "--coverage"):
            self.assertNotIn(absent, text)

        rebuild = step_script(by_name["Rebuild the Webview report from its journal"][1])
        self.assertIn('[ -f "$journal" ] && ! grep -qs \'<UnitTestResult \' "$report"', rebuild)
        self.assertIn('--report-from "$journal" --results "$report" || true', rebuild)
        summary = step_script(by_name["Summary"][1])
        self.assertIn("suites+=(--suite webview=test-results/webview)", summary)

    def test_the_minimum_counts_every_webview_fact(self):
        run = flat(named(self.portable["webview"])["Webview tests (JIT)"][1])
        minimum = int(re.search(r"--minimum-expected-tests (\d+)", run).group(1))
        self.assertGreaterEqual(minimum, 1)
        self.assertGreaterEqual(minimum, facts(), "raise the webview job's --minimum-expected-tests")

    def test_the_pool_and_the_shards_leave_the_webview_tests_out(self):
        pool = named(self.portable["aot-framework"])
        for name in ("Framework tests (JIT)", "Framework tests (linux-x64)", "Framework coverage"):
            with self.subTest(step=name):
                self.assertIn("--not-trait Category=Timing --not-trait Category=Webview ", flat(pool[name][1]))
        shard = "\n".join(next(step for step in steps(self.portable["test"]) if step[0].startswith("      - name: Test (")))
        self.assertEqual(2, shard.count('--filter-not-trait "Category=Webview"'))

    def test_only_the_webview_job_selects_the_trait(self):
        for workflow in ("portable-tests.yml", "ci.yml", "publish.yml"):
            for job, body in jobs(read(workflow)).items():
                if (workflow, job) != ("portable-tests.yml", "webview"):
                    self.assertNotRegex("\n".join(body), r"--(filter-)?trait \"?Category=Webview", f"{workflow} {job}")


class WebviewTraitTests(unittest.TestCase):
    def test_the_guard_names_the_renderer_namespaces_and_carries_the_trait(self):
        with open(GUARD, encoding="utf-8") as handle:
            text = handle.read()
        self.assertIn("namespace Darkraise.Tests.Web;", text)
        self.assertIn('[Trait("Category", "Webview")]\npublic sealed class WebviewTraitTests', text)
        listed = re.findall(r'"(Darkraise\.Tests\.\w+\.)"', text.split("Namespaces =", 1)[1].split("];", 1)[0])
        self.assertEqual([f"Darkraise.Tests.{folder}." for folder in FOLDERS], listed)
        self.assertGreaterEqual(facts(), 2)


if __name__ == "__main__":
    unittest.main()
