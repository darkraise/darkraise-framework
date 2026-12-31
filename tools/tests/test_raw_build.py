"""tools/conformance/raw_build.py: the flags that make the references the same on every machine."""

import os
import sys
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import raw_build  # noqa: E402

FLAG_SETS = ("LIBRAW_FLAGS", "SDK_FLAGS", "JXL_FLAGS")


class FlagTests(unittest.TestCase):
    def test_no_reference_fuses_a_multiply_and_an_add(self):
        for name in FLAG_SETS:
            self.assertIn("-ffp-contract=off", getattr(raw_build, name), name)

    def test_libjxl_runs_no_vector_code_picked_by_the_cpu(self):
        for flag in ("-DHWY_COMPILE_ONLY_EMU128", "-DSKCMS_PORTABLE"):
            self.assertIn(flag, raw_build.JXL_FLAGS)

    def test_every_flag_set_names_the_tool_directory(self):
        committed = raw_build.tool_dir()
        for name in FLAG_SETS:
            with mock.patch.object(raw_build, name, (*getattr(raw_build, name), "-DOTHER")):
                self.assertNotEqual(committed, raw_build.tool_dir(), name)


if __name__ == "__main__":
    unittest.main()
