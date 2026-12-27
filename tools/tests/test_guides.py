"""CLAUDE.md stays small: what loads at every session's start, the guides its map names, and what no guide says.

A rule of one module goes into the CLAUDE.md of that module's folder, one of a kind of work into docs/guides/; the root names
each of them in one line of its map. docs/guides/README.md says which section went where.
"""

import importlib.util
import os
import re
import shutil
import stat
import subprocess
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
START_LIMIT = 25_000
GUIDE_LIMIT = 20_000
WHERE = (
    "Put what one folder needs into the CLAUDE.md of that folder, and what one kind of work needs into a page of docs/guides/, "
    "and name a new one in the root's map (docs/guides/README.md)."
)
MAP_LINE = re.compile(r"^- `([^`]+)` - \S")
IMPORT = re.compile(r"(?:^|(?<=[\s(]))@[\w~./\\][^\s)]*", re.MULTILINE)
NO_KIND = "a|an|and|as|by|for|from|if|in|no|of|on|or|run|runs|that|the|to|unless|until|when|which|while|with|without"
COUNTS = (
    re.compile(r"--minimum-expected-tests[^\w\n]{0,6}\d[\d,.]*"),
    re.compile(r"\d[\d,.]*[^\w]{1,6}(?:tests\b(?!/)|xUnit results\b|on xUnit\b)"),
    # One word between, from two digits on, that can describe tests: "exit 75 when tests wait" is no size.
    re.compile(rf"\d[\d,.]*\d[^\w/]{{1,6}}(?!(?i:{NO_KIND})(?![\w-]))[A-Za-z][\w-]*\s+tests\b(?!/)"),
)
# The input of a benchmark, not the size of a suite.
NO_COUNT = "20,000 empty tests"


def discard(folder):
    """Deletes a test's repository; Git's object files are read-only, which stops a plain delete on Windows."""
    for current, _, files in os.walk(folder):
        for name in files:
            os.chmod(os.path.join(current, name), stat.S_IWRITE | stat.S_IREAD)
    shutil.rmtree(folder)


def tracked(root):
    """The Markdown files Git knows, with / on every system."""
    listed = subprocess.run(["git", "ls-files", "-z", "--", "*.md"], cwd=root, capture_output=True, check=True, timeout=60)
    return [path for path in listed.stdout.decode("utf-8").split("\0") if path and os.path.isfile(os.path.join(root, path))]


def text_of(root, path):
    with open(os.path.join(root, path), encoding="utf-8") as file:
        return file.read()


def size_of(root, path):
    return len(text_of(root, path).encode("utf-8"))


def needs_a_path(text):
    """Whether a rule file has `paths:` in its front matter, so that it does not load at the start."""
    front = re.match(r"---\n(.*?)\n---(?:\n|$)", text, re.DOTALL)
    return bool(front and re.search(r"^paths:", front.group(1), re.MULTILINE))


def without_code(text):
    text = re.sub(r"^\s*(```|~~~).*?^\s*\1\s*$", "", text, flags=re.MULTILINE | re.DOTALL)
    return re.sub(r"`[^`\n]+`", "", text)


def problems(root):
    files = tracked(root)
    rules = [path for path in files if path.startswith(".claude/rules/") and not needs_a_path(text_of(root, path))]
    start = [path for path in ("CLAUDE.md", ".claude/CLAUDE.md") if path in files] + rules
    nested = [path for path in files if path.endswith("/CLAUDE.md") and path not in start]
    guides = nested + [path for path in files if path.startswith("docs/guides/")]
    found = []

    if "CLAUDE.md" not in files:
        return ["CLAUDE.md is missing"]
    size = sum(size_of(root, path) for path in start)
    if size > START_LIMIT:
        found.append(f"{' + '.join(start)}: {size} bytes load at every session's start, the limit is {START_LIMIT}. {WHERE}")
    for path in start:
        for match in IMPORT.finditer(without_code(text_of(root, path))):
            found.append(f"{path}: the import {match.group(0)} loads at every session's start. {WHERE}")
    for path in nested:
        if size_of(root, path) > GUIDE_LIMIT:
            found.append(f"{path}: {size_of(root, path)} bytes, the limit of a guide is {GUIDE_LIMIT}. Split it by folder.")

    named = [match.group(1) for line in text_of(root, "CLAUDE.md").split("\n") if (match := MAP_LINE.match(line))]
    named = [path for path in named if path.endswith("CLAUDE.md") or path.startswith("docs/guides/")]
    found += [f"CLAUDE.md: its map names {path}, which is not a tracked file" for path in named if path not in files]
    found += [f"{path}: the map of CLAUDE.md has no line '- `{path}` - <when to read it>'" for path in guides if path not in named]

    for path in start + guides:
        text = text_of(root, path)
        for match in (match for pattern in COUNTS for match in pattern.finditer(text)):
            if not text.startswith(NO_COUNT, match.start()):
                line = text.count("\n", 0, match.start()) + 1
                said = " ".join(match.group(0).split())
                found.append(f"{path}:{line}: '{said}' states a suite's size; the workflows and a run's summary hold it")
    return found


class GuidesTests(unittest.TestCase):
    def test_the_guides_of_this_repository(self):
        self.assertEqual([], problems(ROOT))

    def test_every_push_run_runs_this_file(self):
        spec = importlib.util.spec_from_file_location("tool_tests", os.path.join(ROOT, "tools", "tool-tests.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        self.assertIn(os.path.basename(__file__), module.files_of("remote"))


class Repository(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="guides-")
        self.addCleanup(discard, self.root)
        subprocess.run(["git", "init", "-q", self.root], check=True, timeout=60)

    def write(self, path, text):
        full = os.path.join(self.root, path)
        new = not os.path.exists(full)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8", newline="\n") as file:
            file.write(text)
        if new:
            subprocess.run(["git", "add", "-f", "--", path], cwd=self.root, check=True, capture_output=True, timeout=60)


class RuleTests(Repository):
    """Each way back to a big file, on a repository of two guides that is right as it stands."""

    ROOT_TEXT = "# CLAUDE.md\n\n- `src/A/CLAUDE.md` - before you work on A\n- `docs/guides/b.md` - before you do B\n"

    def setUp(self):
        super().setUp()
        self.write("CLAUDE.md", self.ROOT_TEXT)
        self.write("src/A/CLAUDE.md", "# A\n")
        self.write("docs/guides/b.md", "# B\n")

    def only_problem(self):
        found = problems(self.root)
        self.assertEqual(1, len(found), found)
        return found[0]

    def filled(self, size, text=""):
        return text + "é" * ((size - len(text.encode())) // 2) + "x" * ((size - len(text.encode())) % 2)

    def test_the_repository_itself_is_right(self):
        self.assertEqual([], problems(self.root))

    def test_a_root_at_the_limit_and_one_byte_over_it(self):
        self.write("CLAUDE.md", self.filled(START_LIMIT, self.ROOT_TEXT))
        self.assertEqual([], problems(self.root))
        self.write("CLAUDE.md", self.filled(START_LIMIT + 1, self.ROOT_TEXT))
        self.assertIn(f"CLAUDE.md: {START_LIMIT + 1} bytes load at every session's start", self.only_problem())
        self.assertIn("docs/guides/", self.only_problem())

    def test_the_other_files_that_load_at_the_start_count_too(self):
        for path, text in ((".claude/CLAUDE.md", ""), (".claude/rules/a.md", "---\nname: a\n---\n")):
            with self.subTest(path):
                self.write(path, self.filled(START_LIMIT, text))
                self.assertIn(f"CLAUDE.md + {path}: ", self.only_problem())
                self.write(path, "")

    def test_a_rule_that_loads_for_its_paths_alone_does_not_count(self):
        self.write(".claude/rules/a.md", self.filled(START_LIMIT, '---\npaths:\n  - "src/**"\n---\n'))
        self.assertEqual([], problems(self.root))

    def test_an_import(self):
        for text in ("@docs/guides/b.md", "See @~/notes.md", "- (@./b.md)"):
            with self.subTest(text):
                self.write("CLAUDE.md", self.ROOT_TEXT + text + "\n")
                self.assertIn("CLAUDE.md: the import @", self.only_problem())

    def test_an_at_sign_that_imports_nothing(self):
        self.write("CLAUDE.md", self.ROOT_TEXT + "`'@{u}'`, `@docs/b.md`, a@example.invalid\n\n```bash\ngit log @docs\n```\n")
        self.assertEqual([], problems(self.root))

    def test_a_guide_at_the_limit_and_one_byte_over_it(self):
        self.write("src/A/CLAUDE.md", self.filled(GUIDE_LIMIT))
        self.assertEqual([], problems(self.root))
        self.write("src/A/CLAUDE.md", self.filled(GUIDE_LIMIT + 1))
        self.assertIn(f"src/A/CLAUDE.md: {GUIDE_LIMIT + 1} bytes", self.only_problem())

    def test_a_guide_the_map_names_and_nobody_has(self):
        for path in ("src/C/CLAUDE.md", "docs/guides/c.md"):
            with self.subTest(path):
                self.write("CLAUDE.md", self.ROOT_TEXT + f"- `{path}` - before you do C\n")
                self.assertIn(f"names {path}, which is not a tracked file", self.only_problem())

    def test_a_guide_the_map_does_not_name(self):
        for path in ("src/C/CLAUDE.md", "docs/guides/c.md"):
            with self.subTest(path):
                self.write(path, "# C\n")
                self.assertIn(f"{path}: the map of CLAUDE.md has no line", self.only_problem())
                self.write("CLAUDE.md", self.ROOT_TEXT + f"- `{path}` -\n")
                self.assertIn(f"{path}: the map of CLAUDE.md has no line", self.only_problem(), "a line that does not say when")
                subprocess.run(["git", "rm", "-qf", "--", path], cwd=self.root, check=True, timeout=60)
                self.write("CLAUDE.md", self.ROOT_TEXT)

    def test_the_size_of_a_suite(self):
        # The first four stood in the old file.
        for text in (
            "a floor (`--minimum-expected-tests`: 8150 for the whole suite",
            "four hosts (core 69,533 on xUnit, the four",
            "the data behaviour suite is 698 xUnit results against",
            "NativeAOT-publishable, 12,680 tests): `IO`",
            "`--minimum-expected-tests 222`",
            "about **100,000** tests",
            "the suite has 4636\ntests",
            "the host runs 12,680 portable tests",
            "core runs 69,533 xUnit tests",
            "13 server-less tests",
            "1,200 in-process tests",
        ):
            for path in ("src/A/CLAUDE.md", "docs/guides/b.md"):
                with self.subTest(text, path=path):
                    self.write(path, f"# X\n\n{text}\n")
                    self.assertIn(f"{path}:3: ", self.only_problem())
                    self.write(path, "# X\n")

    def test_what_is_no_size_of_a_suite(self):
        self.write(
            "docs/guides/b.md",
            "[--minimum-expected-tests N], 20,000 empty tests, runs on xUnit, xUnit v3, `tests/A`, gate 15 runs the tests, "
            "exit 75 when tests wait, gates 15 and 16 run tests, exit 75: no tests ran, on .NET 10 the tests, "
            "in .NET 10. The tests, net10.0/core-tests.dll\n",
        )
        self.assertEqual([], problems(self.root))


class SessionStartTests(Repository):
    """tools/session-start.sh says at the desk what the push run would say later."""

    def line_of(self, size):
        for name in ("session-start.sh", "lib.sh"):
            with open(os.path.join(ROOT, "tools", name), encoding="utf-8") as file:
                self.write(f"tools/{name}", file.read())
        self.write("CLAUDE.md", "x" * size)
        # Not plain "bash": from Python on Windows that is the launcher of WSL.
        run = subprocess.run(
            [shutil.which("bash"), "tools/session-start.sh"],
            cwd=self.root,
            env={**os.environ, "HOME": self.root},
            stdin=subprocess.DEVNULL,
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=30,
        )
        self.assertEqual(0, run.returncode, run.stderr)
        self.assertIn("session facts:", run.stdout)
        return [line for line in run.stdout.splitlines() if "CLAUDE.md" in line]

    def test_a_root_over_the_limit_gets_one_line(self):
        lines = self.line_of(START_LIMIT + 1)
        self.assertEqual(1, len(lines), lines)
        self.assertIn(f"{START_LIMIT + 1} bytes", lines[0])
        self.assertIn("docs/guides/README.md", lines[0])

    def test_a_root_at_the_limit_gets_none(self):
        self.assertEqual([], self.line_of(START_LIMIT))


if __name__ == "__main__":
    unittest.main()
