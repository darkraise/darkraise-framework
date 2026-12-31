"""tools/conformance/jxl_encode_build.py and jxl_encode_generate.py: what makes the JPEG XL encoder's references the same
on every machine."""

import json
import os
import re
import sys
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import generate  # noqa: E402
import jxl_encode_build as build  # noqa: E402
import jxl_encode_generate as g  # noqa: E402


class BuildTests(unittest.TestCase):
    def setUp(self):
        self.pins = build.load_pins()

    def test_one_vector_target_runs_and_no_multiply_is_fused_with_an_add(self):
        flags = self.pins["flags"].split()
        for flag in ("-DHWY_COMPILE_ONLY_STATIC", "-march=haswell", "-mno-fma", "-DHWY_DISABLE_BMI2_FMA",
                     "-ffp-contract=off"):
            self.assertIn(flag, flags)

    def test_the_pinned_patches_are_the_committed_ones(self):
        folder = os.path.join(build.HERE, "jxl_encode_patches")
        self.assertEqual({patch["file"]: patch["sha256"] for patch in self.pins["patches"]},
                         {f"tools/conformance/jxl_encode_patches/{name}": generate.file_sha256(os.path.join(folder, name))
                          for name in os.listdir(folder)})

    def test_no_approximate_reciprocal_is_left_in_the_vector_code(self):
        with open(os.path.join(build.HERE, "jxl_encode_patches", "0002-exact-reciprocal.patch"), encoding="utf-8") as f:
            lines = f.read().splitlines()
        removed = "\n".join(line for line in lines if line.startswith("-"))
        self.assertEqual(["_mm_rcp_ps", "_mm_rcp_ss", "_mm256_rcp_ps"], re.findall(r"_mm\w*_rcp_\w+", removed))
        self.assertNotIn("_rcp_", "\n".join(line for line in lines if not line.startswith("-")))

    def test_a_program_whose_results_depend_on_the_machine_is_refused(self):
        assembly = ("  401000:\tvrcpps (%rax),%ymm0\n  401004:\trsqrtss %xmm1,%xmm0\n"
                    "  401008:\tvdivps %ymm1,%ymm2,%ymm3\n  40100c:\tvrcpps %ymm1,%ymm2\n")
        imports = ("                 U log1pf@GLIBC_2.2.5\n                 U powf@GLIBC_2.27\n                 U cbrtf\n"
                   "                 U log1p@GLIBC_2.2.5\n                 U pow@GLIBC_2.29\n"
                   "                 U sqrtf@GLIBC_2.2.5\n                 U lroundf@GLIBC_2.2.5\n"
                   "                 U vsnprintf@GLIBC_2.2.5\n                 U strtof@GLIBC_2.2.5\n")
        self.assertEqual(["cbrtf", "log1pf", "powf", "rsqrtss", "vrcpps"], build.machine_dependent(assembly, imports))

    def test_exact_operations_and_double_precision_pass(self):
        imports = "                 U log1p@GLIBC_2.2.5\n                 U modff@GLIBC_2.2.5\n"
        self.assertEqual([], build.machine_dependent("  401008:\tvdivps %ymm1,%ymm2,%ymm3\n", imports))


class ScoreTests(unittest.TestCase):
    def test_a_score_is_of_the_pixels_the_fixed_build_decodes(self):
        with mock.patch.object(g, "tool", return_value="75.80651234\n") as tool:
            self.assertEqual(75.807, g.score("bin", "source.png", "file.jxl", "work"))

        decoded = os.path.join("work", "decoded.ppm")
        self.assertEqual([mock.call("bin", "jxl_trace", "--decode", "file.jxl", decoded),
                          mock.call("bin", "ssimulacra2", "source.png", decoded)], tool.call_args_list)


class CorpusTests(unittest.TestCase):
    def test_the_corpus_names_the_pinned_reference(self):
        with open(os.path.join(g.CORPUS, "encode.json"), encoding="utf-8") as f:
            reference = json.load(f)["reference"]
        self.assertEqual(g.reference(build.load_pins()), reference)

    def test_the_corpus_documentation_names_every_patch_and_what_decodes_for_a_score(self):
        with open(os.path.join(g.ASSETS, "conformance", "README.md"), encoding="utf-8") as f:
            section = f.read().split("\n## JPEG XL encode corpus\n")[1].split("\n## ")[0]
        for patch in build.load_pins()["patches"]:
            self.assertIn(os.path.basename(patch["file"]), section)
        self.assertIn("jxl_trace --decode", section)


if __name__ == "__main__":
    unittest.main()
