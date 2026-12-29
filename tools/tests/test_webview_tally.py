import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(TOOLS)
SCRIPT = os.path.join(TOOLS, "webview", "feature_tally.py")
BLIND = os.path.join(ROOT, "tests", "assets", "verification", "webview", "blind")
ACORN = os.path.join(ROOT, "artifacts", "tools", "acorn", "node_modules", "acorn", "dist", "acorn.mjs")

PAGE = """<!doctype html>
<html><head>
<style>
/* a comment { with: braces } */
:root { --accent: oklch(70% 0.1 200); color-scheme: dark; }
.card { display: grid; grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); filter: blur(2px); offset-path: path("M0 0h9");
  & > .title:hover { color: var(--accent, red); }
}
a[href^="http"]::after, li:nth-child(2n+1) + li ~ p { content: "\\2192"; position: sticky; display: subgrid; }
@media (prefers-color-scheme: dark) { body { background: color-mix(in oklab, red, blue); } }
@keyframes spin { from { transform: rotate(0deg); } to { transform: rotate(1turn); } }
@layer base { main p { margin: 0 } }
@position-try --a { main p { margin: 0 } }
input::-webkit-slider-thumb { -webkit-appearance: none; -webkit-font-smoothing: antialiased; }
</style>
</head><body>
<div class="card" style="width: calc(100% - 2rem); text-wrap: balance" onclick="go()"><canvas></canvas></div>
<input type="range"><input><video></video>
<link rel="stylesheet" href="https://fonts.example.com/css">
<script src="https://cdn.example.com/lib.js"></script>
<script>
function* gen() { yield 1; }
const big = 10n;
let total = 0; total ??= 5;
const box = document.querySelector('.card');
box.srcset = 'a.png 2x';
const item = { caption: 'x' };
console.log(item.caption, box.getContext('2d'), Worker);
box.addEventListener('beforeprint', () => {});
box.style.borderRadius = '4px';
</script>
</body></html>
"""


class WebviewTallyTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)
        self.page = os.path.join(self.dir, "page.html")
        with open(self.page, "w", encoding="utf-8") as handle:
            handle.write(PAGE)

    def run_tally(self, *args):
        out = os.path.join(self.dir, "tally.json")
        result = subprocess.run(
            [sys.executable, SCRIPT, "--out", out, *args], capture_output=True, text=True, timeout=300
        )
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        with open(out, encoding="utf-8") as handle:
            return json.load(handle), result.stdout

    def test_css_and_html_used_and_beyond_the_floor(self):
        tally, report = self.run_tally("--no-js", self.page)
        used, beyond = tally["used"], tally["beyondFloor"]

        self.assertIn("--*", used["css.properties"])
        self.assertIn("grid-template-columns", used["css.properties"])
        self.assertIn("width", used["css.properties"])
        for function in ("oklch", "repeat", "minmax", "var", "calc", "color-mix", "rotate", "blur"):
            self.assertIn(function, used["css.functions"])
        self.assertEqual({"keyframes", "layer", "media", "position-try"}, set(used["css.atRules"]))
        self.assertEqual({"hover", "nth-child", "root"}, set(used["css.pseudoClasses"]))
        self.assertEqual({"after", "-webkit-slider-thumb"}, set(used["css.pseudoElements"]))
        self.assertEqual({"^="}, set(used["css.attributeOperators"]))
        self.assertEqual({">", "+", "~", "descendant"}, set(used["css.combinators"]))
        self.assertIn("nesting", used["css.nesting"])
        self.assertIn("input:range", used["html.elements"])
        self.assertIn("input:text", used["html.elements"])
        self.assertIn("click", used["js.events"])
        self.assertEqual(["page.html"], used["network.scripts"]["https://cdn.example.com/lib.js"])

        self.assertEqual({"offset-path"}, set(beyond["css.properties"]))
        self.assertIn("color-scheme", used["css.properties"])
        self.assertEqual({"path"}, set(beyond["css.functions"]))
        self.assertEqual({"position-try"}, set(beyond["css.atRules"]))
        self.assertEqual({"-webkit-slider-thumb"}, set(beyond["css.pseudoElements"]))
        self.assertEqual({"display: subgrid"}, set(beyond["css.keywords"]))
        self.assertEqual({"canvas", "video"}, set(beyond["html.elements"]))
        self.assertIn("https://fonts.example.com/css", beyond["network.stylesheets"])
        self.assertNotIn("js.syntax", used)
        self.assertIn("offset-path  (1: page.html)", report)

    def test_committed_blind_tally_is_current_for_css_and_html(self):
        with open(os.path.join(BLIND, "tally.json"), encoding="utf-8") as handle:
            committed = json.load(handle)
        fresh, _ = self.run_tally("--no-js", BLIND)
        self.assertEqual(committed["pages"], fresh["pages"])
        self.assertEqual(6, len(fresh["pages"]))
        for category, values in fresh["used"].items():
            self.assertEqual(values, committed["used"].get(category), category)

    @unittest.skipUnless(os.path.isfile(ACORN) and shutil.which("node"), "acorn not installed (run feature_tally.py once)")
    def test_javascript_syntax_globals_and_members(self):
        tally, _ = self.run_tally(self.page)
        used, beyond = tally["used"], tally["beyondFloor"]

        self.assertIn("bigint", beyond["js.syntax"])
        self.assertIn("generator", used["js.syntax"])
        self.assertNotIn("generator", beyond["js.syntax"])
        self.assertIn("logical assignment", used["js.syntax"])
        self.assertNotIn("logical assignment", beyond["js.syntax"])
        self.assertNotIn("const", beyond["js.syntax"])
        self.assertEqual({"Worker", "go"}, set(beyond["js.globals"]))
        self.assertIn("document", used["js.globals"])
        self.assertIn("getContext", beyond["js.members"])
        self.assertIn("srcset", beyond["js.members"])
        self.assertIn("beforeprint", beyond["js.events"])
        classes = tally["memberClasses"]
        self.assertIn("querySelector", classes["dom"])
        self.assertIn("log", classes["dom"])
        self.assertIn("borderRadius", classes["style"])
        self.assertIn("caption", classes["page-defined"])

        with open(os.path.join(BLIND, "tally.json"), encoding="utf-8") as handle:
            committed = json.load(handle)
        fresh, _ = self.run_tally(BLIND)
        self.assertEqual(committed, fresh)


if __name__ == "__main__":
    unittest.main()
