import datetime
import json
import os
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
import generate  # noqa: E402

CORPUS = os.path.join(generate.DEFAULT_ROOT, "webp-encode")
CLOSED_LIST = os.path.join(generate.HERE, "webp_encode_files.json")


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


class WebPEncodeCorpusTests(unittest.TestCase):
    def test_maths_log_deduplicated(self):
        texts = [
            "pow src/enc/quant_enc.c:338 3fe0000000000000 3fd0000000000000 3fe6a09e667f3bcd\n"
            "log src/dsp/lossless_enc.c:312 40f0000000000000 40263da9fb3335f8\n",
            "log src/dsp/lossless_enc.c:312 40f0000000000000 40263da9fb3335f8\n"
            "pow src/enc/picture_csp_enc.c:113 3f50101010101010 4003333333333333 3e5c8f5c28f5c28f\n"
            "pow src/enc/quant_enc.c:338 3fe0000000000000 3fd0000000000000 3fe6a09e667f3bcd\n",
            "",
        ]

        collected = generate.collect_maths_log(texts)

        lines = collected.splitlines()
        self.assertEqual(lines, sorted(set(lines)))
        self.assertEqual(3, len(lines))
        self.assertEqual({"src/dsp/lossless_enc.c:312", "src/enc/picture_csp_enc.c:113", "src/enc/quant_enc.c:338"},
                         {line.split(" ")[1] for line in lines})
        self.assertTrue(collected.endswith("\n"))
        self.assertEqual("", generate.collect_maths_log(["", "\n"]))

    def test_every_maths_site_logged(self):
        with open(os.path.join(CORPUS, "maths.log"), encoding="utf-8") as f:
            logged = {line.split(" ")[1] for line in f.read().splitlines() if line}
        for entry in load(CLOSED_LIST)["maths"]:
            if entry["port"] == "exact" or entry.get("unreachable") or entry.get("unused"):
                continue
            self.assertIn(entry["site"], logged, f"no case reaches {entry['site']} ({entry['fn']})")

    def test_simd_check_recorded(self):
        source = load(os.path.join(CORPUS, "source.json"))
        self.assertIsInstance(source.get("simdOnMatches"), bool)
        datetime.date.fromisoformat(source["simdOnChecked"])

    @unittest.skipUnless(os.environ.get("WEBP_ENCODE_REFERENCE"), "WEBP_ENCODE_REFERENCE names no reference build")
    def test_generation_deterministic(self):
        tool = os.environ["WEBP_ENCODE_REFERENCE"]
        tmp = os.environ.get("TMPDIR")
        with tempfile.TemporaryDirectory(dir=tmp) as work:
            outs = [os.path.join(work, name) for name in ("first", "second")]
            for out in outs:
                command = [sys.executable, os.path.join(generate.HERE, "generate.py"), "webp-encode", out,
                           "--reference-tool", tool]
                result = subprocess.run(command, capture_output=True, text=True, timeout=3600)
                self.assertEqual(0, result.returncode, result.stderr)
            first, second = outs
            for name in ("encode.json", "maths.log"):
                with open(os.path.join(first, name), "rb") as a, open(os.path.join(second, name), "rb") as b:
                    self.assertEqual(a.read(), b.read(), name)
            for sub in ("sources", "references"):
                self.assertEqual(generate.list_files(first, sub), generate.list_files(second, sub), sub)


if __name__ == "__main__":
    unittest.main()
