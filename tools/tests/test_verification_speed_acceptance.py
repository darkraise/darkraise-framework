import glob
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_gates_manifest import MANIFEST, parse  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RECORD = os.path.join(ROOT, "docs", "dforge", "records", "2026-12-13-build-server-sharing.md")
PLAN = os.path.join(ROOT, "docs", "dforge", "plans", "2026-12-13-verification-speed.md")
PLANS = os.path.join(ROOT, "docs", "dforge", "plans")
CORE_SUITE = "tools/test.sh --project core --exclude-trait Category=Corpus"
TOOL_TESTS = "python3 tools/tool-tests.py"
SPEC_BUDGETS = {1: 10, 2: 10, 3: 60, 11: 30, 12: 30, 14: 30}
HEADER_FIELDS = ("Goal", "Spec", "Execution", "Integration check", "CI")
GH_STUB = """#!/usr/bin/env bash
case "${1-} ${2-}" in
  'run list') ;;
  *) exit 0 ;;
esac
wf='' sha=''
while [ $# -gt 0 ]; do
  case $1 in
    --workflow) wf=$2; shift 2 ;;
    --commit) sha=$2; shift 2 ;;
    *) shift ;;
  esac
done
head=$(git -C "$STUB_REPO" rev-parse HEAD)
if [ "$wf" = ci.yml ] && [ "$sha" = "$head" ]; then
  printf '[{"databaseId": 1, "headSha": "%s"}]\\n' "$sha"
else
  printf '[]\\n'
fi
"""


def gates():
    with open(MANIFEST, encoding="utf-8") as handle:
        return {number: (title, fields) for number, title, fields in parse(handle.read())}


def seconds(budget):
    match = re.fullmatch(r"(\d+)s", budget)
    if not match:
        raise AssertionError(f"budget {budget!r} is not <seconds>s")
    return int(match.group(1))


def recorded_timings():
    with open(RECORD, encoding="utf-8") as handle:
        return {int(m.group(1)): float(m.group(2)) for m in re.finditer(r"^gate (\d+): ([\d.]+)s$", handle.read(), re.M)}


def dforge_root():
    root = os.environ.get("DFORGE_PLUGIN_ROOT")
    if root:
        return root if os.path.isdir(root) else None
    candidates = glob.glob(os.path.expanduser("~/.claude*/plugins/cache/darkraise/dforge/*/scripts/ci-run"))

    def version(path):
        name = os.path.basename(os.path.dirname(os.path.dirname(path)))
        return tuple(int(part) for part in re.findall(r"\d+", name))

    return os.path.dirname(os.path.dirname(max(candidates, key=version))) if candidates else None


class VerificationSpeedAcceptanceTests(unittest.TestCase):
    def test_a1_tiers_and_budgets(self):
        manifest = gates()
        for number, (title, fields) in manifest.items():
            with self.subTest(gate=number):
                self.assertIn(fields.get("Tier"), {"task", "branch", "sweep"}, title)
                seconds(fields.get("Budget", ""))
        for number in (4, 6, 10):
            self.assertEqual("sweep", manifest[number][1]["Tier"], number)
            self.assertEqual("nightly.yml", manifest[number][1].get("CI"), number)
        for number in (7, 8, 9):
            self.assertEqual("review", manifest[number][1].get("Evidence"), number)
        for number in (5, 15, 16):
            self.assertEqual("ci.yml", manifest[number][1].get("CI"), number)
        push_group = {5, 13, 15, 16}
        branch = {n: seconds(f["Budget"]) for n, (_, f) in manifest.items() if f["Tier"] == "branch"}
        # Gate 20 is no part of any other branch's path; its own dispatch is held to the same 1800 s.
        self.assertEqual("a branch whose name starts with `feat/remote`", manifest[20][1]["Applies"])
        self.assertLessEqual(branch.pop(20), 1800)
        total = sum(b for n, b in branch.items() if n not in push_group) + 900
        self.assertLessEqual(total, 1800)
        timings = recorded_timings()
        self.assertEqual(set(SPEC_BUDGETS), set(timings))
        for number, measured in timings.items():
            with self.subTest(timed_gate=number):
                expected = min(SPEC_BUDGETS[number], max(1, math.ceil(2 * measured)))
                self.assertEqual(f"{expected}s", manifest[number][1]["Budget"])
        with open(MANIFEST, encoding="utf-8") as handle:
            text = handle.read()
        self.assertNotIn("re-fuzz", text[: text.index("\n## 1.")])

    def test_a2_ci_run_covers_the_suite_gates(self):
        root = dforge_root()
        if root is None:
            self.skipTest("no dforge plugin: DFORGE_PLUGIN_ROOT unset and none under ~/.claude*/plugins/cache/darkraise/dforge/")
        for tool in ("git", "jq"):
            if shutil.which(tool) is None:
                self.skipTest(f"{tool} is not installed")
        with open(PLAN, encoding="utf-8") as handle:
            header = [
                line.rstrip("\n") for line in handle if any(line.startswith(f"**{field}:**") for field in HEADER_FIELDS)
            ]
        self.assertEqual(len(HEADER_FIELDS), len(header))
        gates_only = [re.sub(r" — local: .* — uncovered:", " — local: `echo local` — uncovered:", line) for line in header]
        self.assertNotEqual(header, gates_only)
        for name, lines in (("2026-12-13-t.md", header), ("2026-12-13-u.md", gates_only)):
            with self.subTest(plan=name):
                output = self.ci_run_push(root, name, lines)
                self.assertIn(f"covered: {CORE_SUITE}", output, "\n".join(output))
                self.assertIn(f"covered: {TOOL_TESTS}", output, "\n".join(output))
                for command in (CORE_SUITE, TOOL_TESTS):
                    self.assertNotIn(f"local: {command}", output, "\n".join(output))

    def ci_run_push(self, root, plan_name, header):
        with tempfile.TemporaryDirectory() as temp:
            home = os.path.join(temp, "home")
            stubs = os.path.join(temp, "stubs")
            origin = os.path.join(temp, "origin.git")
            repo = os.path.join(temp, "repo")
            os.makedirs(home)
            os.makedirs(stubs)
            env = dict(os.environ, HOME=home, STUB_REPO=repo, CI_RUN_FIND_SECONDS="1", MSYS_NO_PATHCONV="1")
            env["PATH"] = stubs + os.pathsep + env["PATH"]
            for name in ("DFORGE_PLUGIN_ROOT", "GIT_DIR", "GIT_WORK_TREE"):
                env.pop(name, None)

            def git(*args, cwd=repo):
                result = subprocess.run(["git", *args], cwd=cwd, env=env, capture_output=True, text=True, timeout=60)
                self.assertEqual(0, result.returncode, result.stderr)

            with open(os.path.join(stubs, "gh"), "w", encoding="utf-8", newline="\n") as handle:
                handle.write(GH_STUB)
            os.chmod(os.path.join(stubs, "gh"), 0o755)
            git("init", "-q", "--bare", "-b", "main", origin, cwd=temp)
            git("clone", "-q", origin, repo, cwd=temp)
            git("checkout", "-q", "-b", "master")
            git("config", "user.name", "Tester")
            git("config", "user.email", "tester@example.com")
            manifest = subprocess.run(
                ["bash", os.path.join(root, "scripts", "dforge-path"), "docs", "gates.md"],
                cwd=repo, env=env, capture_output=True, text=True, timeout=60,
            )
            self.assertEqual(0, manifest.returncode, manifest.stderr)
            manifest_path = manifest.stdout.strip()
            os.makedirs(os.path.dirname(manifest_path), exist_ok=True)
            shutil.copyfile(MANIFEST, manifest_path)
            os.makedirs(os.path.join(repo, ".github", "workflows"))
            shutil.copyfile(
                os.path.join(ROOT, ".github", "workflows", "ci.yml"), os.path.join(repo, ".github", "workflows", "ci.yml")
            )
            plans = os.path.join(repo, "docs", "dforge", "plans")
            os.makedirs(plans)
            with open(os.path.join(plans, plan_name), "w", encoding="utf-8", newline="\n") as handle:
                handle.write("# T\n\n" + "\n\n".join(header) + "\n\n### Task 1: One\n\nbody\n")
            git("add", "-A")
            git("commit", "-q", "-m", "one")
            git("push", "-q", "origin", "master")
            git("checkout", "-q", "-b", "feat/t")
            os.makedirs(os.path.join(repo, "src", "Darkraise"))
            with open(os.path.join(repo, "src", "Darkraise", "x.cs"), "w", encoding="utf-8") as handle:
                handle.write("namespace Darkraise;\n")
            git("add", "-A")
            git("commit", "-q", "-m", "x")
            result = subprocess.run(
                ["bash", os.path.join(root, "scripts", "ci-run"), "push", f"docs/dforge/plans/{plan_name}"],
                cwd=repo, env=env, capture_output=True, text=True, timeout=120, stdin=subprocess.DEVNULL,
            )
            self.assertEqual(0, result.returncode, result.stderr)
            return result.stdout.splitlines()

    def test_a3_no_branch_gate_runs_a_sweep(self):
        for number, (title, fields) in gates().items():
            if fields.get("Tier", "branch") != "branch":
                continue
            for words in ("fuzz=", "fuzz_floor.py", "corpus=true", "aot=true"):
                self.assertNotIn(words, fields["Command"], f"gate {number} ({title})")
        for path in sorted(glob.glob(os.path.join(PLANS, "*.md"))):
            name = os.path.basename(path)
            if not re.match(r"\d{4}-\d{2}-\d{2}-", name) or name[:10] < "2026-12-13":
                continue
            with open(path, encoding="utf-8") as handle:
                checks = [line for line in handle if line.startswith("**Integration check:**")]
            for line in checks:
                scripts = set(re.findall(r"tools/[\w./-]*[\w-]", line)) - {"tools/test.sh", "tools/tool-tests.py"}
                self.assertEqual(set(), scripts, f"{name}: {line.strip()}")


if __name__ == "__main__":
    unittest.main()
