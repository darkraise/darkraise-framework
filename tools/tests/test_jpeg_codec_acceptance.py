"""Acceptance tests for the JPEG codec spec (docs/dforge/specs/2026-12-01-jpeg-codec-design.md), written from its
statements: A20, A21 (the part a dev host can reach), A23 and A31 (the generation step). The statements that need the
engine run in tests/Darkraise.Tests/Imaging/jpeg-codec.acceptance.cs."""

import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GENERATE = ROOT / "tools" / "conformance" / "generate.py"
LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"
LFS_SKIP = 'LFS objects not fetched: git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"'


def is_lfs_pointer(path):
    with open(path, "rb") as handle:
        return handle.readline().rstrip(b"\r\n") == LFS_POINTER


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def run(command, **kwargs):
    return subprocess.run(command, cwd=ROOT, capture_output=True, text=True, **kwargs)


class JpegCodecAcceptance(unittest.TestCase):
    def test_a1_every_corpus_file_present_matches_its_manifest_hash(self):
        root = ROOT / "tests/assets/verification/conformance"
        checked, mismatched, pointers = 0, [], 0
        for directory in ("jpeg", "jpeg-full"):
            manifest = json.loads((root / directory / "manifest.json").read_text(encoding="utf-8"))
            for case in manifest["cases"]:
                for rel, digest in ((case["input"], case["sha256"]), (case.get("reference"), case.get("referenceSha256"))):
                    path = root / directory / rel if rel else None
                    if path is None or not path.is_file():
                        continue
                    # An unfetched LFS object counts as absent; a corpus missing outright still fails below.
                    if is_lfs_pointer(path):
                        pointers += 1
                        continue
                    checked += 1
                    if sha256(path.read_bytes()) != digest:
                        mismatched.append(f"{directory}/{rel}")
        self.assertEqual([], mismatched)
        if checked <= 100 and pointers:
            self.skipTest(LFS_SKIP)
        self.assertGreater(checked, 100)

    def test_a20_fuzz_target_is_registered_with_seeds_and_the_floor_is_met(self):
        register = json.loads((ROOT / "tests/assets/verification/register.json").read_text(encoding="utf-8"))
        asset = next((a for a in register["assets"] if a["id"] == "fuzz.jpeg-decode"), None)
        self.assertIsNotNone(asset, "no asset fuzz.jpeg-decode")
        self.assertEqual("fuzz/jpeg-decode/**", asset["pathGlob"])
        corpus = ROOT / "tests/assets/verification/fuzz/jpeg-decode/corpus"
        self.assertGreater(len(list(corpus.iterdir())), 0, "the target has no corpus seeds")

        result = run([sys.executable, "tools/gates/fuzz_floor.py"], timeout=300)

        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("fuzz floor: met", result.stdout)
        line = next((l for l in result.stdout.splitlines() if l.startswith("jpeg-decode:")), None)
        self.assertIsNotNone(line, "fuzz_floor.py reports no jpeg-decode line:\n" + result.stdout)
        seconds = float(line.split(":")[1].split("s")[0])
        self.assertGreaterEqual(seconds, 61 * 60 - 60, line)

    def test_a21_the_bench_rows_are_declared_exact_against_libjpeg_turbo(self):
        # Only the declaration is reachable here: the rows run in a bench=true dispatch on the pool, against a
        # libjpeg-turbo built from source with nasm.
        table = json.loads((ROOT / "tests/Darkraise.Benchmarks/rows.json").read_text(encoding="utf-8"))
        rows = {r["id"]: r for r in table["rows"]}
        for row_id in ("jpeg.decode", "jpeg.decode.progressive", "jpeg.decode.scaled8", "jpeg.encode", "jpeg.encode.progressive"):
            row = rows.get(row_id)
            self.assertIsNotNone(row, f"no row {row_id}")
            self.assertEqual("exact", row["compare"], row_id)
            self.assertEqual("jpeg", row["native"], row_id)
            self.assertEqual("benchmark.jpeg", row["corpus"], row_id)
        native = table["natives"]["jpeg"]
        self.assertEqual("tools/benchmarks/jpeg_bench.c", native["source"])
        self.assertIn("3.1.4.1", native["build"])
        self.assertIn("-DWITH_SIMD=1", native["build"])
        self.assertTrue((ROOT / native["source"]).is_file())

    def test_a23_the_change_adds_no_project(self):
        listed = run(["git", "ls-files", "src/*.csproj"], timeout=60).stdout.split("\n")
        expected = (ROOT / "tools/gates/src-projects.txt").read_text(encoding="utf-8").split("\n")
        self.assertEqual(sorted(l for l in expected if l), sorted(l for l in listed if l))


    def test_a23_the_core_builds_with_zero_warnings(self):
        if not shutil.which("dotnet"):
            # CI's Tool tests step runs before setup-dotnet; its Build step builds the core with warnings as errors.
            self.skipTest("dotnet is needed")
        command = [
            "dotnet", "build", "src/Darkraise/Darkraise.csproj", "-c", "Debug", "--no-incremental", "-m:2",
            "-nologo", "-clp:Summary", "-p:TreatWarningsAsErrors=true",
        ]
        if shutil.which("systemd-run"):
            command = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--", "timeout", "900", *command]
        try:
            result = run(command, timeout=1000)
        finally:
            run(["dotnet", "build-server", "shutdown"], timeout=120)
        output = result.stdout + result.stderr
        self.assertEqual(0, result.returncode, output[-3000:])
        self.assertRegex(output, r"\b0 Warning\(s\)")
        self.assertRegex(output, r"\b0 Error\(s\)")

    def test_a31_a_generated_file_with_a_different_hash_stops_the_generation_step(self):
        with tempfile.TemporaryDirectory() as tmp:
            tmp = Path(tmp)
            root = tmp / "root"
            (root / "jpeg-full").mkdir(parents=True)
            case, reference = b"case bytes", b"reference bytes"
            manifest = {
                "schemaVersion": 1,
                "format": "jpeg",
                "toleranceId": "conformance/jpeg",
                "reference": {"library": "libjpeg-turbo", "version": "x", "compiler": "x", "os": "x", "canonical": "rgba16"},
                "cases": [
                    {
                        "id": "a",
                        "input": "cases/a.jpg",
                        "sha256": sha256(case),
                        "outcome": "decode",
                        "reference": "references/a.pam",
                        "referenceSha256": sha256(reference),
                    }
                ],
            }
            manifest_path = root / "jpeg-full" / "manifest.json"
            manifest_path.write_text(json.dumps(manifest), encoding="utf-8")
            cache = tmp / "cache"
            entry = cache / "jpeg-full" / sha256(manifest_path.read_bytes())
            (entry / "cases").mkdir(parents=True)
            (entry / "references").mkdir(parents=True)
            (entry / "cases" / "a.jpg").write_bytes(case)
            (entry / "references" / "a.pam").write_bytes(reference)
            env = {**os.environ, "DARKRAISE_CORPUS_CACHE": str(cache)}
            target = tmp / "target"

            def materialize():
                return subprocess.run(
                    [sys.executable, str(GENERATE), "jpeg-full", "--materialize", str(target), "--root", str(root)],
                    capture_output=True, text=True, env=env, timeout=120,
                )

            good = materialize()
            self.assertEqual(0, good.returncode, good.stdout + good.stderr)
            self.assertEqual(case, (target / "cases" / "a.jpg").read_bytes())
            self.assertEqual(reference, (target / "references" / "a.pam").read_bytes())

            shutil.rmtree(target)
            (entry / "cases" / "a.jpg").write_bytes(b"case bytez")
            bad = materialize()
            self.assertNotEqual(0, bad.returncode, "a file with a different hash was accepted")
            self.assertIn("sha256", bad.stderr)
            self.assertFalse((target / "cases" / "a.jpg").exists(), "a file was copied before the refusal")

            (entry / "cases" / "a.jpg").write_bytes(case)
            (entry / "references" / "a.pam").unlink()
            missing = materialize()
            self.assertNotEqual(0, missing.returncode, "a missing file was accepted")
            self.assertFalse((target / "cases" / "a.jpg").exists())


if __name__ == "__main__":
    unittest.main()
