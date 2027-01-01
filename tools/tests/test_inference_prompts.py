import json
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "inference"))

import prompts  # noqa: E402


class PromptsTests(unittest.TestCase):
    """What needs Jinja and the fetched templates is checked by `prompts.py check`."""

    def setUp(self):
        with open(prompts.OUT, encoding="utf-8") as file:
            self.written = json.load(file)

    def test_the_file_has_the_inputs_of_the_script(self):
        outputs = {"length", "sha256", "isRefused"}

        cases = [{name: value for name, value in case.items() if name not in outputs} for case in self.written["cases"]]

        self.assertEqual(cases, prompts.inputs())
        self.assertEqual(self.written["tools"], prompts.TOOLS)

    def test_each_case_has_the_length_and_the_hash_of_a_prompt_or_none(self):
        names = [case["name"] for case in self.written["cases"]]

        self.assertEqual(len(set(names)), len(names))
        for case in self.written["cases"]:
            with self.subTest(case["name"]):
                self.assertTrue(case.get("isRefused") or (case["length"] > 0 and len(case["sha256"]) == 64))

    def test_a_prompt_is_counted_in_utf_8(self):
        self.assertEqual(prompts.describe("é")["length"], 2)
        self.assertEqual(prompts.describe(None), {"isRefused": True})


if __name__ == "__main__":
    unittest.main()
