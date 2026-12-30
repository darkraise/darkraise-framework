"""The AVIF encoder's round trip: avif-encode-host encodes every case of avif_roundtrip_cases.json and writes its own
reconstruction, and dav1d and libaom (through avif_reference) must decode each file to that reconstruction byte for
byte, colour and alpha. Skipped where the references are not built (python3 tools/conformance/avif_build.py), and
failed there instead when DARKRAISE_AVIF_REFERENCES_REQUIRED is set (the references=avif-encode dispatch)."""

import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CONFORMANCE = os.path.join(ROOT, "tools", "conformance")
CASES = os.path.join(HERE, "avif_roundtrip_cases.json")
HOST_PROJECT = os.path.join(CONFORMANCE, "avif-encode-host", "avif-encode-host.csproj")
HOST_BUILD_TIMEOUT_SECONDS = 900
sys.path.insert(0, CONFORMANCE)

import avif_build  # noqa: E402


def capped(command):
    """command under the dev host's memory cap where systemd-run exists and no caller already holds a cap or CI."""
    if os.environ.get("CI") or os.environ.get("DARKRAISE_TEST_CAPPED") or not shutil.which("systemd-run"):
        return command
    return ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--", *command]


def build_host(out_dir):
    """Builds avif-encode-host into out_dir and returns the command that runs it."""
    result = subprocess.run(
        capped(["timeout", str(HOST_BUILD_TIMEOUT_SECONDS), "dotnet", "build", HOST_PROJECT, "-c", "Release", "-o",
                out_dir, "-m:2", "--disable-build-servers", "-p:RunAnalyzers=false", "-nologo", "-v:q"]),
        capture_output=True, text=True, timeout=HOST_BUILD_TIMEOUT_SECONDS + 60, cwd=ROOT)
    if result.returncode != 0:
        raise AssertionError(f"avif-encode-host did not build:\n{result.stdout}\n{result.stderr}")
    return ["dotnet", os.path.join(out_dir, "avif-encode-host.dll")]


class AvifRoundTripTests(unittest.TestCase):
    def test_roundtrip(self):
        with open(CASES, encoding="utf-8") as f:
            cases = json.load(f)
        if avif_build.check(avif_build.load_pins()):
            if os.environ.get("DARKRAISE_AVIF_REFERENCES_REQUIRED"):
                self.fail("the AV1 references are not built and DARKRAISE_AVIF_REFERENCES_REQUIRED is set")
            self.skipTest("the AV1 references are not built (python3 tools/conformance/avif_build.py)")
        if not cases:
            return
        tool = avif_build.reference_path()
        with tempfile.TemporaryDirectory() as work:
            host = build_host(os.path.join(work, "host"))
            out = os.path.join(work, "out")
            result = subprocess.run(host + ["--cases", CASES, "--out", out], capture_output=True, text=True,
                                    timeout=3600)
            self.assertEqual(0, result.returncode, result.stderr)
            statuses = {row["id"]: row["status"] for row in map(json.loads, result.stdout.splitlines())}
            for case in cases:
                with self.subTest(case=case["id"]):
                    self.assertEqual("Written", statuses.get(case["id"]))
                    encoded = os.path.join(out, f"{case['id']}.avif")
                    alpha = os.path.join(out, f"{case['id']}.alpha.y4m")
                    for decoder in ("dav1d", "aom"):
                        decoded = os.path.join(work, f"{case['id']}-{decoder}.y4m")
                        command = [tool, "decode", encoded, "--decoder", decoder, "--out", decoded]
                        if os.path.exists(alpha):
                            command += ["--alpha", decoded + ".alpha"]
                        run = subprocess.run(command, capture_output=True, text=True, timeout=600)
                        self.assertEqual(0, run.returncode, f"{decoder}: {run.stderr}")
                        self.assertTrue(same_file(decoded, os.path.join(out, f"{case['id']}.y4m")),
                                        f"{decoder} decodes colour other than the encoder's reconstruction")
                        if os.path.exists(alpha):
                            self.assertTrue(same_file(decoded + ".alpha", alpha),
                                            f"{decoder} decodes alpha other than the encoder's reconstruction")


def same_file(a, b):
    with open(a, "rb") as fa, open(b, "rb") as fb:
        return fa.read() == fb.read()


if __name__ == "__main__":
    unittest.main()
