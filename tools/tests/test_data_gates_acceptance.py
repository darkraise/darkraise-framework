"""Acceptance tests for the data gates spec (A1, A2, A8), written from the spec's statements.

The C# statements (A6, A7, A12) are in tests/Darkraise.Acceptance.Tests/Data/Guards/data-gates.acceptance.cs.
Run: python3 -m unittest tools/tests/test_data_gates_acceptance.py
"""

import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GATES_MD = os.path.join(ROOT, "docs", "dforge", "gates.md")

MEDIA_TITLES = [
    "Branch contains master",
    "No new project",
    "Conformance pending marks",
    "Fuzz floor",
    "Push run green",
    "Full corpus",
    "Untrusted-input contract",
    "Documentation",
]

PREFIX_LINE = (
    "Requirement numbers without a prefix are the portable media stack spec's "
    "(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`); `data R<n>` are the data module spec's "
    "(`docs/dforge/specs/2026-11-28-data-module-design.md`)."
)


def squash(text):
    return re.sub(r"\s+", " ", text).strip()


def read_gates():
    with open(GATES_MD, encoding="utf-8") as f:
        text = f.read()
    head, *sections = re.split(r"(?m)^## ", text)
    gates = []
    for section in sections:
        title_line, _, body = section.partition("\n")
        match = re.match(r"(\d+)\. (.*)$", title_line.strip())
        assert match, f"gate heading {title_line!r}"
        fields = {}
        key = None
        for line in body.split("\n"):
            m = re.match(r"^(Command|Green|Evidence|Tier|Budget|Paths|CI|Applies|Why):\s*(.*)$", line)
            if m:
                key = m.group(1)
                fields[key] = m.group(2)
            elif key is not None:
                fields[key] += "\n" + line
        gates.append({"number": int(match.group(1)), "title": match.group(2).strip(), **{k: v.strip() for k, v in fields.items()}})
    return text, head, gates


def run_unittest_file(path, root=ROOT):
    return subprocess.run(
        [sys.executable, "-m", "unittest", path],
        cwd=root,
        capture_output=True,
        text=True,
        timeout=900,
    )


class GatesManifestAcceptance(unittest.TestCase):
    def test_a1_manifest_declares_nine_gates_with_the_prefix_line_and_its_tool_tests_pass(self):
        text, head, gates = read_gates()

        self.assertTrue(text.startswith("# Gates\n"), "the manifest opens with its H1")
        self.assertIn(PREFIX_LINE, squash(head))
        first_paragraph_end = squash(head).index("A milestone close")
        self.assertGreater(squash(head).index(PREFIX_LINE), first_paragraph_end, "the prefix line follows the existing paragraph")

        self.assertEqual(list(range(1, 21)), [g["number"] for g in gates])
        self.assertEqual(
            MEDIA_TITLES
            + ["Data review", "NativeAOT matrix", "Start gate", "Ratchet held", "Scene budgets"]
            + ["Last sweep green", "Core suite", "Tool tests", "Asset sweep", "Visual capture", "Remote review"]
            + ["Rest of the suite"],
            [g["title"] for g in gates],
        )

        nine = gates[8]
        self.assertEqual("`true`", nine["Command"])
        self.assertEqual("review", nine["Evidence"])
        self.assertIn("src/Darkraise/Data/", nine["Applies"])

        for name in ("tools/tests/test_gates_manifest.py", "tools/tests/test_gates_declared_acceptance.py"):
            result = run_unittest_file(name)
            self.assertEqual(0, result.returncode, f"{name}\n{result.stdout}\n{result.stderr}")

    def test_a2_each_data_requirement_and_each_bare_requirement_is_named_in_a_why(self):
        _, _, gates = read_gates()
        whys = [squash(g["Why"]) for g in gates]
        self.assertEqual(20, len(whys))

        for n in range(1, 8):
            pattern = re.compile(rf"\bdata R{n}\b")
            self.assertTrue(any(pattern.search(why) for why in whys), f"data R{n} is named in no gate's Why")

        for n in (1, 2, 3, 5, 6, 7):
            pattern = re.compile(rf"(?<!data )(?<!framework )(?<!remote )\bR{n}\b")
            self.assertTrue(any(pattern.search(why) for why in whys), f"bare R{n} is named in no gate's Why")


class PublishWorkflowAcceptance(unittest.TestCase):
    @staticmethod
    def job_block(name, job):
        with open(os.path.join(ROOT, ".github", "workflows", name), encoding="utf-8") as f:
            lines = f.read().splitlines()
        block, inside = [], False
        for line in lines:
            if re.match(rf"^  {re.escape(job)}:\s*$", line):
                inside = True
                continue
            if inside and re.match(r"^  \S", line):
                break
            if inside:
                block.append(line)
        return block

    def test_a8_both_portable_jobs_pass_database_true(self):
        for name in ("publish.yml", "ci.yml"):
            block = self.job_block(name, "portable")
            self.assertIn("      database: true", block, f"{name}: portable job passes database: true")
            with_at = block.index("    with:")
            self.assertGreater(block.index("      database: true"), with_at)

    def test_a8_test_workflows_passes(self):
        result = run_unittest_file("tools/tests/test_workflows.py")
        self.assertEqual(0, result.returncode, f"{result.stdout}\n{result.stderr}")

    def test_a8_test_workflows_asserts_both_workflows(self):
        with tempfile.TemporaryDirectory() as tmp:
            shutil.copytree(os.path.join(ROOT, "tools"), os.path.join(tmp, "tools"), ignore=shutil.ignore_patterns("__pycache__"))
            shutil.copytree(os.path.join(ROOT, ".github"), os.path.join(tmp, ".github"))
            # The files outside these two folders that test_workflows.py reads.
            for project in ("AotTests", "Core.Tests"):
                project = os.path.join("tests", f"Darkraise.{project}", f"Darkraise.{project}.csproj")
                os.makedirs(os.path.dirname(os.path.join(tmp, project)))
                shutil.copy(os.path.join(ROOT, project), os.path.join(tmp, project))
            control = run_unittest_file("tools/tests/test_workflows.py", tmp)
            self.assertEqual(0, control.returncode, f"control copy\n{control.stdout}\n{control.stderr}")

            for name in ("publish.yml", "ci.yml"):
                path = os.path.join(tmp, ".github", "workflows", name)
                with open(path, encoding="utf-8") as f:
                    original = f.read()
                self.assertEqual(1, original.count("      database: true\n"), name)
                try:
                    with open(path, "w", encoding="utf-8", newline="") as f:
                        f.write(original.replace("      database: true\n", ""))
                    result = run_unittest_file("tools/tests/test_workflows.py", tmp)
                finally:
                    with open(path, "w", encoding="utf-8", newline="") as f:
                        f.write(original)
                self.assertNotEqual(0, result.returncode, f"test_workflows.py still passes without database: true in {name}")


if __name__ == "__main__":
    unittest.main()
