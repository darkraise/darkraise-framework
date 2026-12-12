"""Acceptance QA tests for the resampling and colour spec, written from its Acceptance statements alone.

Spec: docs/dforge/specs/2026-12-08-resampling-colour-design.md. Each test name starts with the statement it checks.
Run: python3 -m unittest tools/tests/test_resampling_colour_qa_acceptance.py
"""

import contextlib
import importlib.util
import io
import json
import os
import subprocess
import sys
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FLOOR = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")
STORE = os.path.join(ROOT, "tests", "assets", "verification", "fuzz")
ROWS = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
RESULTS = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "results.jsonl")
SIX_ROWS = (
    "resample.lanczos3.down",
    "resample.bicubic.down.linear",
    "resample.mitchell.up",
    "colour.rgb.matrix",
    "colour.cmyk.table",
    "colour.rgb.table16",
)


def load_floor():
    spec = importlib.util.spec_from_file_location("fuzz_floor_under_qa", FLOOR)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def run_main(floor):
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        code = floor.main(["--repo", ROOT])
    return code, out.getvalue(), err.getvalue()


class A26FloorBeforeTheCampaign(unittest.TestCase):
    def test_a26_without_the_icc_profile_campaign_only_icc_profile_is_below_its_floor(self):
        floor = load_floor()
        original = floor.ledger_lines

        def without_the_campaign(repo, run, target):
            return [] if target == "icc-profile" else original(repo, run, target)

        floor.ledger_lines = without_the_campaign
        code, out, err = run_main(floor)
        self.assertEqual(err, "")
        self.assertEqual(code, 1, out)
        below = [line for line in out.splitlines() if "below floor" in line]
        self.assertEqual(len(below), 1, out)
        self.assertTrue(below[0].startswith("icc-profile:"), below[0])
        others = [line for line in out.splitlines() if line.strip() and "below floor" not in line]
        self.assertGreaterEqual(len(others), 20, out)
        self.assertNotIn("fuzz floor: met", out)

    def test_a26_the_epic_changed_no_file_an_existing_fuzz_target_lists(self):
        changed = subprocess.run(
            ["git", "-C", ROOT, "diff", "--name-only", BASE, EPIC_HEAD], capture_output=True, text=True, timeout=120, check=True
        ).stdout.split()
        self.assertGreater(len(changed), 100)
        # The targets and ledgers as they stood at the epic's head: a later epic's target is no existing one.
        store = os.path.relpath(STORE, ROOT).replace(os.sep, "/")
        ledgers = subprocess.run(
            ["git", "-C", ROOT, "ls-tree", "-r", "--name-only", EPIC_HEAD, "--", store],
            capture_output=True, text=True, timeout=120, check=True,
        ).stdout.split()
        for ledger in sorted(p for p in ledgers if p.endswith("/campaigns.jsonl")):
            target = ledger.split("/")[-2]
            if target == "icc-profile":
                continue
            text = subprocess.run(
                ["git", "-C", ROOT, "show", f"{EPIC_HEAD}:{ledger}"], capture_output=True, text=True, timeout=120, check=True
            ).stdout
            lines = [json.loads(line) for line in text.splitlines() if line.strip()]
            for path in {p for line in lines for p in line.get("sourcePaths", [])}:
                touched = [c for c in changed if c == path or c.startswith(path.rstrip("/") + "/")]
                self.assertEqual(touched, [], f"{target} lists {path}, which the epic changed")


class A27TheIccProfileTarget(unittest.TestCase):
    def test_a27_the_target_is_registered_and_the_ledger_holds_a_clean_campaign_of_3660_seconds(self):
        with open(os.path.join(ROOT, "tests", "assets", "verification", "register.json"), encoding="utf-8") as handle:
            register = json.load(handle)
        ids = [asset["id"] for asset in register["assets"]]
        self.assertIn("fuzz.icc-profile", ids)
        store = os.path.join(STORE, "icc-profile")
        self.assertTrue(os.path.isdir(store))
        with open(os.path.join(store, "campaigns.jsonl"), encoding="utf-8") as handle:
            lines = [json.loads(text) for text in handle if text.strip()]
        long_clean = [line for line in lines if line["cpuSeconds"] >= 3660 and line["findings"] == 0]
        self.assertTrue(long_clean, "no campaign of 3,660 seconds without a finding")

    def test_a27_the_floor_script_prints_met(self):
        result = subprocess.run(
            [sys.executable, FLOOR, "--repo", ROOT], capture_output=True, text=True, timeout=300, check=False
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("fuzz floor: met", result.stdout)
        self.assertTrue(any(line.startswith("icc-profile:") and "below floor" not in line for line in result.stdout.splitlines()))


class A28BenchmarkRows(unittest.TestCase):
    def test_a28_the_six_rows_are_registered_with_bar_2_not_gated_and_in_the_self_compare_mode(self):
        with open(ROWS, encoding="utf-8") as handle:
            rows = {row["id"]: row for row in json.load(handle)["rows"]}
        for row_id in SIX_ROWS:
            self.assertIn(row_id, rows)
            row = rows[row_id]
            self.assertEqual(row["bar"], 2.0, row_id)
            self.assertIs(row["gated"], False, row_id)
            self.assertEqual(row["compare"], "self", row_id)
        self.assertEqual(rows["resample.lanczos3.down"]["options"]["source"], "4000x3000")
        self.assertEqual(rows["resample.lanczos3.down"]["options"]["target"], "800x600")
        self.assertIs(rows["resample.bicubic.down.linear"]["options"]["linearLight"], True)
        self.assertEqual(rows["resample.mitchell.up"]["options"]["target"], "2000x1500")
        self.assertEqual(rows["colour.cmyk.table"]["options"]["source"], "Cmyk8")

    def test_a28_a_bench_dispatch_recorded_all_six_rows(self):
        with open(RESULTS, encoding="utf-8") as handle:
            runs = [json.loads(text) for text in handle if text.strip()]
        recorded = [{row["id"] for row in run["rows"]} for run in runs]
        self.assertTrue(any(set(SIX_ROWS) <= ids for ids in recorded), "no recorded run holds the six rows")
        run = next(run for run in runs if set(SIX_ROWS) <= {row["id"] for row in run["rows"]})
        for row in run["rows"]:
            if row["id"] in SIX_ROWS:
                self.assertGreater(row["managedMs"], 0, row["id"])
                self.assertGreater(row["nativeMs"], 0, row["id"])


BASE = "af84cd6f81b632ea129db41e673e3b6fd95cecaf"
# The epic's head: the diffs check this epic's range, so a later change to master cannot fail them.
EPIC_HEAD = "c0475e2101425027a7491e59b6679b517c17af19"
ENGINE_TEST_DIRS = (
    "tests/Darkraise.Tests/Imaging/Color",
    "tests/Darkraise.Tests/Imaging/Transforms",
    "tests/Darkraise.Tests/Imaging/Compositing",
    "tests/Darkraise.Tests/Imaging/Develop",
    "tests/Darkraise.Tests/Imaging/Formats",
    "tests/Darkraise.Imaging.Editor.Tests",
    "tests/Darkraise.Win32UI.Tests/Imaging",
)
# The type renames of the epic, applied to the removed side of a diff.
RENAMES = (
    ("PixelLayout.Bgra8Straight", "PixelFormat.Bgra8"),
    ("PixelLayout.Bgra16Straight", "PixelFormat.Bgra16"),
    ("Resampler.Resample(", "TileResampler.Resample("),
    ("IccProfileReader.Read(", "ColorProfile.Parse("),
    ("no call into Resampler,", "no call into TileResampler,"),
)


def git(*args):
    return subprocess.run(["git", "-C", ROOT, *args], capture_output=True, text=True, timeout=120, check=True).stdout


def squeeze(text):
    return "".join(text.split())


class A21ExistingTestsKeepTheirAssertions(unittest.TestCase):
    def test_a21_modified_engine_tests_changed_only_by_renames_and_the_two_stated_changes(self):
        files = git("diff", "--name-only", "--diff-filter=M", BASE, EPIC_HEAD, "--", *ENGINE_TEST_DIRS).split()
        self.assertGreater(len(files), 20)
        unexplained = {}
        for path in files:
            if path.endswith(".json"):
                continue
            diff = git("diff", "-U0", BASE, EPIC_HEAD, "--", path).splitlines()
            removed = [l[1:] for l in diff if l.startswith("-") and not l.startswith("---")]
            added = [l[1:] for l in diff if l.startswith("+") and not l.startswith("+++")]
            removed_text = "\n".join(removed)
            for old, new in RENAMES:
                removed_text = removed_text.replace(old, new)
            if squeeze(removed_text) in squeeze("\n".join(added)):
                continue
            unexplained[path] = removed
        # IccProfileReaderTests is the one file whose assertions change, in the two ways section 4 states.
        reader = "tests/Darkraise.Tests/Imaging/Color/IccProfileReaderTests.cs"
        self.assertIn(reader, unexplained)
        statement_a9 = unexplained.pop(reader)
        for line in statement_a9:
            self.assertTrue(
                any(key in line for key in ("Gray_UsesTheSrgbPlaceholders", "profile.Trc.Red", "profile.RgbToXyz", "bad-too-many-tags", "IccProfileReader.Read", "Matrix3.SRgbToXyz")),
                line,
            )
        self.assertEqual(unexplained, {})

    def test_a21_the_only_golden_that_moved_is_a_non_srgb_export(self):
        path = "tests/Darkraise.Win32UI.Tests/Imaging/Formats/ExportGoldens.json"
        diff = git("diff", "-U0", BASE, EPIC_HEAD, "--", path).splitlines()
        changed = [l for l in diff if l[:1] in "+-" and not l.startswith(("+++", "---"))]
        self.assertEqual(len(changed), 2, changed)
        self.assertTrue(all("png8-adobe-kept" in l for l in changed), changed)


if __name__ == "__main__":
    unittest.main()
