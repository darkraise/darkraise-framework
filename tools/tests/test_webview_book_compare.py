import json
import os
import shutil
import subprocess
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "webview", "book_compare.mjs")
NODE = shutil.which("node")


def compare(ours, theirs, tolerance=1):
    script = (
        "import { compareElements, readLines } from " + json.dumps("file://" + SCRIPT) + ";"
        "const [ours, theirs, tolerance] = JSON.parse(process.argv[1]);"
        "console.log(JSON.stringify(compareElements(readLines(ours), theirs, tolerance)));"
    )
    result = subprocess.run([NODE, "--input-type=module", "-e", script, json.dumps([ours, theirs, tolerance])],
                            capture_output=True, text=True, timeout=60)
    if result.returncode != 0:
        raise AssertionError(result.stderr)
    return json.loads(result.stdout)


def block(path, box, lines):
    return [path, box, lines, None, False, "text"]


def link(path, parts):
    return [path, parts[0], 1, parts, True, "link"]


@unittest.skipUnless(NODE, "Node is not installed")
class BookCompareTests(unittest.TestCase):
    def test_equal_elements(self):
        found = compare("/p\t0 0 100 20\t1\t\n/b\t-\t0\t\n", [block("/p", [0.4, 0, 99.7, 20], 1), block("/b", None, 0)])
        self.assertEqual((2, 2, 0, []), (found["blocks"], found["equal"], found["moved"], found["differences"]))

    def test_a_line_more_moves_what_follows(self):
        found = compare(
            "/p\t0 0 100 40\t2\t\n/q\t0 40 100 20\t1\t\n/r\t0 65 100 20\t1\t\n",
            [block("/p", [0, 0, 100, 20], 1), block("/q", [0, 20, 100, 20], 1), block("/r", [0, 40, 100, 20], 1)])
        self.assertEqual(["/p", "/r"], [d["path"] for d in found["differences"]])
        found = compare(
            "/p\t0 0 100 40\t2\t\n/q\t0 40 100 20\t1\t\n/r\t0 60 100 20\t1\t\n",
            [block("/p", [0, 0, 100, 20], 1), block("/q", [0, 20, 100, 20], 1), block("/r", [0, 40, 100, 20], 1)])
        self.assertEqual((["/p"], 2), ([d["path"] for d in found["differences"]], found["moved"]))
        self.assertIn("2 lines, Chrome 1", found["differences"][0]["what"])

    def test_a_vertical_page_moves_to_the_left(self):
        found = compare(
            "/p\t60 0 40 100\t2\t\n/q\t40 0 20 100\t1\t\n",
            [block("/p", [80, 0, 20, 100], 1) + ["vertical-rl"], block("/q", [60, 0, 20, 100], 1) + ["vertical-rl"]])
        self.assertEqual((["/p"], 1), ([d["path"] for d in found["differences"]], found["moved"]))
        found = compare("/p\t0 0 20 100\t1\t\n", [block("/p", [0, 9, 20, 100], 1) + ["vertical-lr"]])
        self.assertEqual(["/p"], [d["path"] for d in found["differences"]])

    def test_parts_of_a_link_that_touch_are_one(self):
        found = compare("/a\t10 0 30 20\t1\t10 0 30 20\n", [link("/a", [[30, 0, 10, 20], [10, 0, 20, 20]])])
        self.assertEqual((1, 1, []), (found["links"], found["equalLinks"], found["differences"]))
        found = compare("/a\t10 0 30 20\t1\t10 0 30 20\n", [link("/a", [[32, 0, 10, 20], [10, 0, 20, 20]])])
        self.assertEqual(["/a"], [d["path"] for d in found["differences"]])

    def test_another_element_ends_the_comparison(self):
        found = compare("/p\t0 0 1 1\t0\t\n", [block("/q", [0, 0, 1, 1], 0)])
        self.assertEqual("our element is /p", found["differences"][0]["what"])


if __name__ == "__main__":
    unittest.main()
