import os
import re
import subprocess
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
MANIFEST = os.path.join(ROOT, "docs", "dforge", "gates.md")
SRC_PROJECTS = os.path.join(ROOT, "tools", "gates", "src-projects.txt")
TITLES = [
    "Branch contains master",
    "No new project",
    "Conformance pending marks",
    "Fuzz floor",
    "Push run green",
    "Full corpus",
    "Untrusted-input contract",
    "Documentation",
    "Data review",
    "NativeAOT matrix",
    "Start gate",
    "Ratchet held",
    "Scene budgets",
    "Last sweep green",
    "Core suite",
    "Tool tests",
    "Asset sweep",
    "Visual capture",
    "Remote review",
    "Rest of the suite",
]
FRAMEWORK_PREFIX = (
    "`framework R<n>` are the framework improvement spec's "
    "(`docs/dforge/specs/2026-12-06-framework-improvement-design.md`)."
)
AOT_COMMAND = (
    'tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)"'
    ' --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)"'
    ' --expect-step "AOT tests (osx-arm64)" aot=true'
)
SCENE_PATHS = [
    "src/Darkraise.Win32UI/",
    "src/Darkraise/",
    "src/Darkraise/Data/",
    "src/Darkraise.Win32UI.Generators/",
    "tests/Darkraise.Win32UI.Scenes/",
    "tools/scenes/",
    "tools/scenes.sh",
    ".github/workflows/ci.yml",
    "Directory.Build.props",
    "tests/Directory.Build.props",
    "global.json",
]
FIELDS = {
    "Command", "Green", "Applies", "Evidence", "Repo", "Setup", "Teardown", "Known-flaky", "Why", "Tier", "Budget", "Paths",
    "CI",
}


def parse(text):
    """Gates as (number, title, {field: value}) in file order, per the running-gates manifest format."""
    gates, field, fenced = [], None, False
    for line in text.splitlines():
        if line.startswith("```"):
            fenced = not fenced
            continue
        if fenced:
            continue
        heading = re.match(r"^## (\d+)\. (.+)$", line)
        if heading:
            gates.append((int(heading.group(1)), heading.group(2).strip(), {}))
            field = None
            continue
        if not gates:
            continue
        entry = re.match(r"^([A-Z][A-Za-z-]*): ?(.*)$", line)
        if entry and entry.group(1) in FIELDS:
            field = entry.group(1)
            value = entry.group(2)
            if len(value) >= 2 and value.startswith("`") and value.endswith("`"):
                value = value[1:-1]
            gates[-1][2][field] = value
        elif field and line.startswith("  ") and line.strip():
            gates[-1][2][field] += " " + line.strip()
        elif not line.strip():
            field = None
    return gates


def names_unprefixed(requirement, whys):
    """Whether a Why names the media stack's requirement, which carries no programme's prefix."""
    return any(re.search(rf"(?<!data )(?<!framework )(?<!remote )\b{requirement}\b", why) for why in whys)


def git(*args):
    return subprocess.run(["git", "-C", ROOT, *args], capture_output=True, text=True, timeout=60)


class GatesManifestTests(unittest.TestCase):
    def test_manifest_shape(self):
        with open(MANIFEST, encoding="utf-8") as handle:
            text = handle.read()
        self.assertTrue(text.startswith("# Gates\n"))
        gates = parse(text)
        self.assertEqual(list(range(1, len(TITLES) + 1)), [number for number, _, _ in gates])
        self.assertEqual(TITLES, [title for _, title, _ in gates])
        whys = []
        for number, title, fields in gates:
            with self.subTest(gate=number):
                self.assertTrue(fields.get("Command"), title)
                self.assertTrue(fields.get("Green"), title)
                self.assertIn(fields.get("Evidence", "output"), {"output", "exit", "image", "judgment", "review"})
                self.assertIn(fields.get("Tier", "branch"), {"task", "branch", "sweep"})
                for path in re.findall(r"tools/[\w./-]*[\w-]", fields["Command"]):
                    self.assertTrue(os.path.exists(os.path.join(ROOT, path)), path)
                whys.append(fields.get("Why", ""))
        for requirement in ("R1", "R2", "R3", "R5", "R6", "R7"):
            self.assertTrue(names_unprefixed(requirement, whys), requirement)
        for prefixed in ("data R1", "framework R1", "remote R1"):
            self.assertFalse(names_unprefixed("R1", [prefixed]), prefixed)
        self.assertTrue(names_unprefixed("R1", ["R1"]))

    def test_each_data_requirement_is_named_with_its_prefix(self):
        with open(MANIFEST, encoding="utf-8") as handle:
            text = handle.read()
        self.assertIn(
            "Requirement numbers without a prefix are the portable media stack spec's", text[len("# Gates\n") :]
        )
        whys = [fields.get("Why", "") for _, _, fields in parse(text)]
        for n in range(1, 8):
            pattern = rf"(?<![A-Za-z0-9-])data R{n}(?![0-9])"
            self.assertTrue(any(re.search(pattern, why) for why in whys), f"data R{n}")

    def test_gate_10_runs_every_aot_leg_at_a_close(self):
        with open(MANIFEST, encoding="utf-8") as handle:
            gates = {number: (title, fields) for number, title, fields in parse(handle.read())}
        self.assertIn(10, gates)
        title, fields = gates[10]
        self.assertEqual("NativeAOT matrix", title)
        self.assertEqual(AOT_COMMAND, fields["Command"])
        self.assertEqual("exit 0", fields["Green"])
        self.assertEqual("exit", fields["Evidence"])
        self.assertIn("milestone close", fields["Applies"])
        self.assertIn("GATES_BASE=all", fields["Applies"])
        self.assertRegex(fields["Why"], r"\bR58\b")

    def test_the_asset_viewer_gates_run_the_sweep_and_look_at_a_capture(self):
        with open(MANIFEST, encoding="utf-8") as handle:
            text = handle.read()
        head = " ".join(text.split("\n## ", 1)[0].split())
        self.assertIn(
            "`assets R<n>` are the asset viewer spec's (`docs/dforge/specs/2026-12-08-asset-viewer-design.md`).", head
        )
        gates = {title: fields for _, title, fields in parse(text)}

        sweep = gates["Asset sweep"]
        self.assertEqual("tools/assets-sweep.sh sweep", sweep["Command"])
        self.assertEqual("exit 0", sweep["Green"])
        self.assertEqual("exit", sweep["Evidence"])
        for path in re.findall(r"`((?:src|tests)/[^`]+)`", sweep["Applies"]):
            self.assertTrue(path.endswith("/"), path)
        for path in ("src/Darkraise/Assets/", "tests/Darkraise.Assets.Sweep/"):
            self.assertIn(f"`{path}`", sweep["Applies"])
            self.assertTrue(os.path.isdir(os.path.join(ROOT, path)), path)
        self.assertRegex(sweep["Why"], r"\bassets R6\b")

        capture = gates["Visual capture"]
        self.assertEqual("image", capture["Evidence"])
        self.assertIn('tools/capture.sh --mode dark,light "<Page>"', capture["Green"])
        self.assertIn("`src/Darkraise.Win32UI/`", capture["Applies"])
        self.assertRegex(capture["Why"], r"\bassets R8\b")

    def test_gate_11_runs_the_start_gate(self):
        with open(MANIFEST, encoding="utf-8") as handle:
            text = handle.read()
        gates = {number: (title, fields) for number, title, fields in parse(text)}
        self.assertIn(11, gates)
        title, fields = gates[11]
        self.assertEqual("Start gate", title)
        self.assertEqual("python3 tools/gates/start_gate.py", fields["Command"])
        self.assertEqual("start gate: met", fields["Green"])
        self.assertEqual("output", fields["Evidence"])
        self.assertIn("docs/dforge/roadmaps/framework-improvement.md", fields["Applies"])
        self.assertRegex(fields["Why"], r"\bframework R1\b")
        head = re.sub(r"\s+", " ", text[: text.index("\n## 1.")])
        self.assertIn("(`docs/dforge/specs/2026-11-28-data-module-design.md`). " + FRAMEWORK_PREFIX, head)

    def gates(self):
        with open(MANIFEST, encoding="utf-8") as handle:
            text = handle.read()
        return text, {number: (title, fields) for number, title, fields in parse(text)}

    def test_gate_12_holds_the_ratchet(self):
        _, gates = self.gates()
        self.assertIn(12, gates)
        title, fields = gates[12]
        self.assertEqual("Ratchet held", title)
        self.assertEqual("python3 tools/gates/ratchet_held.py", fields["Command"])
        self.assertEqual("always", fields["Applies"])
        self.assertEqual("output", fields["Evidence"])
        self.assertIn("ratchet: held", fields["Green"])
        self.assertIn("tools/gates/ratchet-rulings.txt", fields["Green"])
        self.assertIn("framework R5", fields["Why"])
        self.assertIn("framework R6", fields["Why"])

    def test_gate_13_dispatches_the_scene_budgets(self):
        _, gates = self.gates()
        self.assertIn(13, gates)
        title, fields = gates[13]
        self.assertEqual("Scene budgets", title)
        self.assertEqual("python3 tools/gates/scene_budgets.py", fields["Command"])
        self.assertEqual("output", fields["Evidence"])
        self.assertNotIn("Known-flaky", fields)
        self.assertIn("scene budgets: within", fields["Green"])
        self.assertIn("scene budgets: within on the rerun (first run over)", fields["Green"])
        self.assertEqual(SCENE_PATHS, re.findall(r"`([^`]*)`", fields["Applies"]))
        for words in ("over twice", "framework R6", "framework R7"):
            self.assertIn(words, fields["Why"])

    def test_gate_5_covers_win32ui(self):
        text, gates = self.gates()
        head = re.sub(r"\s+", " ", text[: text.index("\n## 1.")])
        self.assertIn("Gates 5, 6 and 13 are evaluated on a pushed", head)
        _, fields = gates[5]
        self.assertIn("src/Darkraise.Win32UI/", fields["Applies"])
        self.assertIn("src/Darkraise.Win32UI.Generators/", fields["Applies"])
        for words in ("framework R5", "framework R7", "gate 13"):
            self.assertIn(words, fields["Why"])

    def test_gate_20_dispatches_the_rest_on_a_remote_branch(self):
        text, gates = self.gates()
        _, fields = gates[20]
        self.assertEqual(
            'tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true',
            fields["Command"],
        )
        self.assertEqual("exit 0", fields["Green"])
        self.assertEqual("exit", fields["Evidence"])
        self.assertEqual("a branch whose name starts with `feat/remote`", fields["Applies"])
        with open(os.path.join(ROOT, ".github", "workflows", "portable-tests.yml"), encoding="utf-8") as handle:
            workflow = handle.read()
        for step in re.findall(r'--expect-step "([^"]+)"', fields["Command"]):
            self.assertIn(f"      - name: {step}\n", workflow)
        # The gates that the short push run proves only in part say where the other part is.
        for number in (5, 15, 16):
            self.assertRegex(gates[number][1]["Why"], r"`feat/remote`.*gate 20", number)
        self.assertIn("gate 20 dispatches the rest", re.sub(r"\s+", " ", text[: text.index("\n## 1.")]))

    def test_gate_6_covers_every_corpus_test(self):
        _, gates = self.gates()
        _, fields = gates[6]
        prefixes = tuple(path.removesuffix("*") for path in fields["Paths"].split())
        applies = tuple(re.findall(r"`([^`]+/)`", fields["Applies"]))
        # The Data guard's fixture carries the trait as data; the portable assemblies hold the corpus tests.
        files = []
        for project in ("Darkraise.Tests", "Darkraise.Acceptance.Tests"):
            for directory, dirs, names in os.walk(os.path.join(ROOT, "tests", project)):
                dirs[:] = sorted(d for d in dirs if d not in ("bin", "obj"))
                for name in sorted(n for n in names if n.endswith(".cs")):
                    path = os.path.join(directory, name)
                    with open(path, encoding="utf-8", errors="replace") as handle:
                        if '[Trait("Category", "Corpus")]' in handle.read():
                            files.append(os.path.relpath(path, ROOT).replace(os.sep, "/"))
        files = [f for f in files if not f.startswith("tests/Darkraise.Tests/Data/")]
        self.assertTrue(files)
        self.assertEqual([], [f for f in files if not f.startswith(prefixes)], "outside gate 6's Paths")
        self.assertEqual([], [f for f in files if not f.startswith(applies)], "outside gate 6's Applies")

    def test_manifest_is_tracked(self):
        result = git("ls-files", "--error-unmatch", "docs/dforge/gates.md")
        self.assertEqual(0, result.returncode, result.stderr)

    def test_src_projects_list_is_current(self):
        listed = git("ls-files", "src/*.csproj").stdout.splitlines()
        expected = "".join(f"{path}\n" for path in sorted(listed, key=lambda p: p.encode()))
        with open(SRC_PROJECTS, encoding="utf-8", newline="") as handle:
            self.assertEqual(expected, handle.read())


if __name__ == "__main__":
    unittest.main()
