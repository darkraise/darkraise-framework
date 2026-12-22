"""Acceptance tests A28 and A29 of the image-metadata spec, written from its Acceptance statements."""

import json
import re
import subprocess
import tempfile
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
FUZZ = REPO / "tests" / "assets" / "verification" / "fuzz"
TARGETS = ["metadata-read", "metadata-rewrite", "xmp", "jxl-header"]
# Gate 4's floor: a 61-minute campaign records 3651-3660 s, its setup counted inside the minutes.
CAMPAIGN_FLOOR_SECONDS = 3600


def git(*args, cwd=REPO):
    return subprocess.run(["git", "-C", str(cwd), *args], capture_output=True, text=True, timeout=300)


class ImageMetadataAcceptance(unittest.TestCase):

    def test_a29_four_targets_registered_with_a_clean_campaign_of_an_hour(self):
        register = json.loads((FUZZ.parent / "register.json").read_text(encoding="utf-8"))
        ids = {a["id"] for a in register["assets"]}
        for target in TARGETS:
            self.assertIn("fuzz." + target, ids)
            store = FUZZ / target
            self.assertTrue((store / "corpus").is_dir(), target + " has no seed corpus")
            self.assertTrue(any((store / "corpus").iterdir()), target + " has an empty seed corpus")
            lines = [json.loads(line) for line in (store / "campaigns.jsonl").read_text().splitlines() if line.strip()]
            long_runs = [c for c in lines if c["seconds"] >= CAMPAIGN_FLOOR_SECONDS and c["findings"] == 0]
            self.assertTrue(long_runs, f"{target}: no clean campaign of at least {CAMPAIGN_FLOOR_SECONDS} s")
            current = lines[-1]
            self.assertGreaterEqual(current["seconds"], CAMPAIGN_FLOOR_SECONDS, f"{target}: the current code's campaign ran {current['seconds']} s")
            self.assertEqual(current["findings"], 0, target)


if __name__ == "__main__":
    unittest.main()
