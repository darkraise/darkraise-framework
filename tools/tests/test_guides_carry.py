"""tools/guides-carry.py on repositories where a branch took the small CLAUDE.md from master and has lines of its own."""

import os
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_guides import discard  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TOOL = os.path.join(ROOT, "tools", "guides-carry.py")
GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "guides",
    "GIT_AUTHOR_EMAIL": "guides@example.invalid",
    "GIT_COMMITTER_NAME": "guides",
    "GIT_COMMITTER_EMAIL": "guides@example.invalid",
}
OLD = """# CLAUDE.md

## Rules

- Never push.
- Ask first.

## Module A

- `Reader` reads 3 formats.
- `Writer` writes.
- `Old` is slow.

### Samples

```bash
# Not a heading
run a
```
"""
SMALL = "# CLAUDE.md\n\n- `src/A/CLAUDE.md` - before you work on A\n\n## Rules\n\n- Never push.\n- Ask first.\n"
GUIDE_A = "# A\n\n- `Reader` reads 3 formats.\n- `Writer` writes.\n- `Old` is slow.\n"
SAMPLES = "# Samples\n\n```bash\n# Not a heading\nrun a\n```\n"
TABLE = """# Where the text went

| Old section | Now in |
|---|---|
| Rules | `CLAUDE.md` |
| Module A | `src/A/CLAUDE.md` |
| Samples | `docs/guides/samples.md` |
"""


class CarryTests(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="guides-carry-")
        self.addCleanup(discard, self.root)
        os.makedirs(os.path.join(self.root, "tools"))
        shutil.copy(TOOL, os.path.join(self.root, "tools"))
        self.git("init", "-q", "-b", "master")
        self.write("CLAUDE.md", OLD)
        self.commit("old")
        self.base = self.git("rev-parse", "HEAD")

    def git(self, *args):
        run = subprocess.run(
            ["git", *args], cwd=self.root, env={**os.environ, **GIT_ENV}, capture_output=True, text=True, encoding="utf-8", timeout=60
        )
        self.assertEqual(0, run.returncode, run.stderr)
        return run.stdout.strip()

    def write(self, path, text):
        full = os.path.join(self.root, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8", newline="\n") as file:
            file.write(text)

    def commit(self, subject):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", subject)

    def small(self, guide=GUIDE_A):
        """The files of a master with the small file, in the working tree."""
        self.write("CLAUDE.md", SMALL)
        self.write("src/A/CLAUDE.md", guide)
        self.write("docs/guides/samples.md", SAMPLES)
        self.write("docs/guides/README.md", TABLE)
        self.git("add", "-A")

    def merged(self, theirs, guide=GUIDE_A):
        """A side that changed the old file to `theirs`, and what its merge leaves: the files of a master with the small one."""
        self.write("CLAUDE.md", theirs)
        self.commit("side")
        side = self.git("rev-parse", "HEAD")
        self.small(guide)
        return side

    def carry(self, side, code):
        run = subprocess.run(
            [sys.executable, "tools/guides-carry.py", self.base, side],
            cwd=self.root,
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=60,
        )
        self.assertEqual(code, run.returncode, run.stdout + run.stderr)
        return run.stdout

    def test_a_clean_merge_by_the_recipe(self):
        self.git("switch", "-q", "-c", "side")
        self.write("other.txt", "side\n")
        self.commit("side")
        side = self.git("rev-parse", "HEAD")
        self.git("switch", "-q", "master")
        self.small()
        self.git("commit", "-q", "-m", "small")
        self.git("switch", "-q", "side")
        self.git("merge", "-q", "--no-commit", "master")
        self.git("checkout", "master", "--", "CLAUDE.md")
        self.assertIn("nothing left", self.carry(side, 0))

    def test_a_lost_line_is_named_with_the_guide_of_its_section_until_it_is_there(self):
        for after, line, place in (
            ("- `Writer` writes.\n", "- `Seeker` seeks.", "`src/A/CLAUDE.md`"),
            ("- Never push.\n", "- Never `reset`.", "`CLAUDE.md`"),
            ("run a\n", "run b", "`docs/guides/samples.md`"),
        ):
            with self.subTest(line):
                self.setUp()
                side = self.merged(OLD.replace(after, after + line + "\n"))
                output = self.carry(side, 1)
                self.assertIn(f"add to {place}", output)
                self.assertIn(f"  + {line}\n", output)
                self.assertIn("1 left", output)
                path = place.strip("`")
                with open(os.path.join(self.root, path), encoding="utf-8") as file:
                    self.write(path, file.read() + line + "\n")
                self.carry(side, 0)

    def test_a_new_guide_counts_before_git_knows_it(self):
        side = self.merged(OLD + "\n## Module B\n\n- `Pipe` is new.\n")
        self.assertIn("2 left", self.carry(side, 1))
        self.write("src/B/CLAUDE.md", "## Module B\n\n- `Pipe` is new.\n")
        self.assertIn("nothing left", self.carry(side, 0))

    def test_a_section_the_table_does_not_know_goes_by_the_one_before_it(self):
        output = self.carry(self.merged(OLD.replace("### Samples", "### New\n\nText of it.\n\n### Samples")), 1)
        self.assertIn("add to `src/A/CLAUDE.md`, was under \"New\"", output)
        self.assertIn("  + ### New\n", output)
        self.assertIn("  + Text of it.\n", output)

    def test_a_line_only_that_side_changed_replaces_the_old_one(self):
        side = self.merged(OLD.replace("reads 3 formats", "reads 4 formats"))
        output = self.carry(side, 1)
        self.assertIn("in src/A/CLAUDE.md:3, put the second line for the first", output)
        self.assertIn("  - - `Reader` reads 3 formats.\n  + - `Reader` reads 4 formats.\n", output)
        self.assertIn("1 left", output)
        self.write("src/A/CLAUDE.md", GUIDE_A.replace("reads 3 formats", "reads 4 formats"))
        self.carry(side, 0)

    def test_a_line_both_sides_changed_is_held_by_its_names_and_numbers_in_one_guide(self):
        side = self.merged(
            OLD.replace("reads 3 formats", "reads 4 formats and `Tar`"), GUIDE_A.replace("reads 3 formats", "knows formats")
        )
        self.assertIn("missing in src/A/CLAUDE.md: `Tar`, 4", self.carry(side, 1))
        # The 4 in another guide does not count.
        self.write("src/A/CLAUDE.md", GUIDE_A.replace("reads 3 formats", "knows formats, `Tar` too"))
        self.write("docs/guides/samples.md", SAMPLES + "4\n")
        self.assertIn("missing in src/A/CLAUDE.md: 4", self.carry(side, 1))
        self.write("src/A/CLAUDE.md", GUIDE_A.replace("reads 3 formats", "knows 4 formats, `Tar` too"))
        output = self.carry(side, 0)
        self.assertIn("held by its names alone", output, "the words are for a person to compare")
        self.assertIn("reads 4 formats and `Tar`", output)

    def test_a_new_line_whose_names_a_guide_has_is_still_lost(self):
        side = self.merged(OLD.replace("- `Writer` writes.\n", "- `Writer` writes.\n- Never start `Reader` twice.\n"))
        self.assertIn("  + - Never start `Reader` twice.\n", self.carry(side, 1))

    def test_a_removed_line_a_guide_still_has(self):
        side = self.merged(OLD.replace("- `Old` is slow.\n", ""))
        output = self.carry(side, 1)
        self.assertIn("remove from src/A/CLAUDE.md:5", output)
        self.assertIn("  - - `Old` is slow.\n", output)
        self.write("src/A/CLAUDE.md", GUIDE_A.replace("- `Old` is slow.\n", ""))
        self.carry(side, 0)

    def test_a_moved_line_is_neither_added_nor_removed(self):
        moved = OLD.replace("- `Old` is slow.\n", "").replace("- `Reader`", "- `Old` is slow.\n- `Reader`")
        self.assertIn("nothing left", self.carry(self.merged(moved), 0))

    def test_a_commit_git_does_not_know(self):
        self.carry("no-such-branch", 2)


if __name__ == "__main__":
    unittest.main()
