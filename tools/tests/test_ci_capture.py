import json
import os
import re
import shutil
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from capture_values import ACCEPTED, REJECTED  # noqa: E402
from test_ci_wait import BRANCH, CiFixture, dispatches  # noqa: E402  (helpers only)

ROOT = os.path.dirname(os.path.dirname(HERE))
CI_CAPTURE = os.path.join(ROOT, "tools", "ci-capture.sh")
RUN_DIR = os.path.join(ROOT, ".superpowers", "run")
CARD_ROWS = (
    "default\tcomfortable\tdark\t3\tCard\tdefault_comfortable_dark_003_Card.png\tcenter=#101010\r\n"
    "default\tcomfortable\tlight\t3\tCard\tdefault_comfortable_light_003_Card.png\tcenter=#F0F0F0\r\n"
)
CARD_ARTIFACT = {
    "manifest.tsv": CARD_ROWS,
    "default_comfortable_dark_003_Card.png": "png",
    "default_comfortable_light_003_Card.png": "png",
}


def argv_of(captures, captures_args):
    """The wrapper's argv for a values-table pair: the options split on spaces, then the pages split on commas."""
    pages = [captures] if captures in ("--showcase", "--browser") else captures.split(",")
    return (captures_args.split(" ") if captures_args else []) + pages


class CiCaptureTests(unittest.TestCase):
    def fixture(self, conclusion="success", artifact=None, refuse=None):
        f = CiFixture()
        self.addCleanup(f.close)
        f.scenario_with([], [f.run_record(101, "workflow_dispatch", conclusion)])
        with open(f.scenario, encoding="utf-8") as handle:
            scenario = json.load(handle)
        if artifact is not None:
            scenario["artifacts"] = {"101": {"captures": artifact}}
        if refuse is not None:
            scenario["refuse_dispatch"] = refuse
        with open(f.scenario, "w", encoding="utf-8") as handle:
            json.dump(scenario, handle)
        return f

    def capture(self, f, *args, env=None):
        return f.run(CI_CAPTURE, *args, env=env)

    @staticmethod
    def dispatches(f):
        return dispatches(f.gh_calls())

    def test_dispatch_inputs(self):
        f = self.fixture(artifact=CARD_ARTIFACT)
        out_dir = os.path.join(f.dir, "a")
        self.capture(f, "--out", out_dir, "--size", "1400x900", "Card", "Margins & padding")
        call = self.dispatches(f)[-1]
        self.assertEqual([BRANCH, "captures=Card,Margins & padding", "captures_args=--size 1400x900"], call)

        self.capture(f, "--out", os.path.join(f.dir, "b"), "Card")
        self.assertEqual([BRANCH, "captures=Card"], self.dispatches(f)[-1])

        self.capture(f, "--out", os.path.join(f.dir, "c"), "--showcase")
        self.assertEqual([BRANCH, "captures=--showcase"], self.dispatches(f)[-1])

    def test_green_run_prints_local_paths(self):
        for relative in (False, True):
            with self.subTest(relative=relative):
                f = self.fixture(artifact=CARD_ARTIFACT)
                out_dir = os.path.join(f.dir, "out")
                if relative:
                    out_dir = os.path.join(f.work, "out")
                code, out, err = self.capture(f, "--out", "out" if relative else out_dir, "Card")
                self.assertEqual(0, code, out + err)
                self.assertNotIn("\r", out)
                lines = out.splitlines()
                self.assertIn("captured 2 page(s):", lines)
                for mode in ("dark", "light"):
                    row = lines.index(f"  default/comfortable/{mode}  #3  Card")
                    path = lines[row + 1]
                    self.assertTrue(os.path.isabs(path), path)
                    self.assertTrue(os.path.isfile(path), path)
                    self.assertEqual(os.path.realpath(out_dir), os.path.dirname(path))
                self.assertFalse(os.path.exists(os.path.join(out_dir, ".ci-dispatch-run")))

    def test_refusals_call_no_gh(self):
        f = self.fixture(artifact=CARD_ARTIFACT)
        full = os.path.join(f.dir, "full")
        os.makedirs(full)
        with open(os.path.join(full, "old.png"), "w", encoding="utf-8") as handle:
            handle.write("png")
        cases = [argv_of(*pair) for pair in REJECTED]
        cases += [[], ["--showcase", "Card"], ["--browser", "Card"], ["--showcase", "--browser"], ["--bogus", "x", "Card"], ["a,b"], ["--out", full, "Card"]]
        for argv in cases:
            with self.subTest(argv=argv):
                code, out, err = self.capture(f, *argv)
                self.assertEqual(2, code, out + err)
                self.assertTrue(
                    any(line.startswith(("usage:", "ci-capture:")) for line in err.splitlines()), err
                )
                self.assertEqual([], f.gh_calls())

    def test_accepted_values_dispatch(self):
        for pair in ACCEPTED:
            with self.subTest(pair=pair):
                f = self.fixture()
                code, out, err = self.capture(f, "--out", os.path.join(f.dir, "out"), *argv_of(*pair))
                self.assertEqual(1, len(self.dispatches(f)), out + err)

    def test_unpushed_head(self):
        f = self.fixture(artifact=CARD_ARTIFACT)
        f.git(f.work, "commit", "-q", "--allow-empty", "-m", "ahead")
        code, out, err = self.capture(f, "--out", os.path.join(f.dir, "out"), "Card")
        self.assertEqual(2, code, out + err)
        self.assertIn("no run was dispatched", err)
        self.assertEqual([], self.dispatches(f))

    def test_red_and_empty_runs(self):
        rows = [
            ("failure", {**CARD_ARTIFACT, "manifest.tsv": CARD_ROWS + "default\tcomfortable\tdark\t4\tButton\tERROR: boom\r\n"},
             ["capture errors:", "ERROR: boom"]),
            ("failure", None, ["no captures were downloaded from run 101"]),
            ("success", {"a.png": "png", "b.png": "png"}, ["no manifest in the artifact", "a.png", "b.png"]),
            ("success", {"manifest.tsv": "default\tcomfortable\tdark\t3\tCard\tERROR: boom\r\n"},
             ["no page matched: Card"]),
        ]
        for conclusion, artifact, expected in rows:
            with self.subTest(conclusion=conclusion, expected=expected[0]):
                f = self.fixture(conclusion, artifact)
                out_dir = os.path.join(f.dir, "out")
                code, out, err = self.capture(f, "--out", out_dir, "Card")
                self.assertEqual(1, code, out + err)
                for text in expected:
                    self.assertIn(text, out)
                if expected[0] == "no manifest in the artifact":
                    for name in ("a.png", "b.png"):
                        self.assertIn(os.path.join(os.path.realpath(out_dir), name), out.splitlines())

    def test_showcase_and_browser_listing(self):
        for whole in ("--showcase", "--browser"):
            with self.subTest(whole=whole):
                rows = "launcher\tdark\tlauncher_dark.png\tcenter=#141518\r\nlauncher\tlight\tlauncher_light.png\tcenter=#F7F8FA\r\n"
                artifact = {"manifest.tsv": rows, "launcher_dark.png": "png", "launcher_light.png": "png"}
                f = self.fixture(artifact=artifact)
                out_dir = os.path.join(f.dir, "out")
                code, out, err = self.capture(f, "--out", out_dir, whole)
                self.assertEqual(0, code, out + err)
                lines = out.splitlines()
                self.assertIn("captured 2 page(s):", lines)
                for mode in ("dark", "light"):
                    row = lines.index(f"  launcher/{mode}")
                    self.assertEqual(os.path.join(os.path.realpath(out_dir), f"launcher_{mode}.png"), lines[row + 1])

                artifact = {**artifact, "manifest.tsv": rows + "settings\tdark\tERROR: boom\r\n"}
                f = self.fixture("failure", artifact)
                code, out, err = self.capture(f, "--out", os.path.join(f.dir, "out"), whole)
                self.assertEqual(1, code, out + err)
                self.assertIn("capture errors:", out.splitlines())
                self.assertIn("settings\tdark\tERROR: boom", out.splitlines())
                self.assertNotIn("  settings/dark", out.splitlines())

                f = self.fixture(artifact={"manifest.tsv": "launcher\tdark\tERROR: boom\r\n"})
                code, out, err = self.capture(f, "--out", os.path.join(f.dir, "out"), whole)
                self.assertEqual(1, code, out + err)
                self.assertIn(f"the {whole[2:]} captured nothing", out.splitlines())

    def test_a_listed_png_missing_from_the_artifact(self):
        artifact = {k: v for k, v in CARD_ARTIFACT.items() if "light" not in k}
        f = self.fixture(artifact=artifact)
        out_dir = os.path.realpath(os.path.join(f.dir, "out"))
        code, out, err = self.capture(f, "--out", out_dir, "Card")
        self.assertEqual(1, code, out + err)
        lines = out.splitlines()
        self.assertIn("captured 1 page(s):", lines)
        self.assertNotIn("  default/comfortable/light  #3  Card", lines)
        missing = lines.index("missing from the artifact:")
        self.assertEqual(os.path.join(out_dir, "default_comfortable_light_003_Card.png"), lines[missing + 1])

    def test_stale_run_file_and_branch(self):
        f = self.fixture(artifact=CARD_ARTIFACT, refuse="could not create workflow dispatch event: HTTP 422")
        out_dir = os.path.join(f.dir, "out")
        os.makedirs(out_dir)
        with open(os.path.join(out_dir, ".ci-dispatch-run"), "w", encoding="utf-8") as handle:
            handle.write("7\n")
        code, out, err = self.capture(f, "--out", out_dir, "Card")
        self.assertEqual(2, code, out + err)
        self.assertEqual(1, len(self.dispatches(f)))
        self.assertIn(
            "no run was dispatched; if gh refused the dispatch, the branch's ci.yml may predate the captures input",
            err.splitlines(),
        )
        self.assertFalse([call for call in f.gh_calls() if call[:2] == ["run", "download"]])
        self.assertFalse(os.path.exists(os.path.join(out_dir, ".ci-dispatch-run")))

        f = self.fixture(artifact=CARD_ARTIFACT)
        f.git(f.work, "switch", "-q", "-c", "auto/x")
        code, out, err = self.capture(f, "--out", os.path.join(f.dir, "out"), "Card", env={"CI_DISPATCH_BRANCH": BRANCH})
        self.assertEqual(0, code, out + err)
        self.assertEqual(BRANCH, self.dispatches(f)[-1][0])

    def test_default_output_directory(self):
        f = self.fixture(artifact=CARD_ARTIFACT)
        code, out, err = self.capture(f, "Card")
        self.assertEqual(0, code, out + err)
        paths = [line for line in out.splitlines() if line.endswith(".png")]
        self.assertEqual(2, len(paths), out)
        directory = os.path.dirname(paths[0])
        self.addCleanup(shutil.rmtree, directory, True)
        self.assertEqual(os.path.realpath(RUN_DIR), os.path.dirname(directory))
        self.assertRegex(os.path.basename(directory), r"^ci-capture-\d{8}-\d{6}$")
        self.assertTrue(re.match(r"^\d{8}-\d{6}$", os.path.basename(directory)[len("ci-capture-"):]))


@unittest.skipIf(os.name == "nt", "capture.sh runs the demo there")
class CaptureOffWindowsTests(unittest.TestCase):
    def test_refuses_before_building(self):
        import subprocess
        import tempfile

        bin_dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, bin_dir)
        calls = os.path.join(bin_dir, "calls")
        dotnet = os.path.join(bin_dir, "dotnet")
        with open(dotnet, "w", encoding="utf-8") as handle:
            handle.write(f'#!/bin/sh\necho "$@" >> "{calls}"\n')
        os.chmod(dotnet, 0o755)
        env = dict(os.environ, PATH=bin_dir + os.pathsep + os.environ["PATH"])
        script = os.path.join(ROOT, "tools", "capture.sh")
        result = subprocess.run(["bash", script, "Card"], cwd=ROOT, env=env, capture_output=True, text=True, timeout=60)
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertIn(
            "tools/capture.sh runs the demo and needs Windows; from this host use tools/ci-capture.sh on a pushed"
            " feat/** branch",
            (result.stdout + result.stderr).splitlines(),
        )
        self.assertFalse(os.path.exists(calls))
        result = subprocess.run(["bash", script, "--help"], cwd=ROOT, env=env, capture_output=True, text=True, timeout=60)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("tools/capture.sh Card", result.stdout)
        self.assertFalse(os.path.exists(calls))


if __name__ == "__main__":
    unittest.main()
