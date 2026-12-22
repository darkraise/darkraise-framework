import os
import shutil
import subprocess
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
COPIED = ("tools/test.sh", "tools/lib.sh")

DOTNET_STUB = """#!/bin/sh
echo "$*" >> "{log}"
if [ "$1" = build ]; then
  root=${{2%/tests/*}}
  for exe in "$root/tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests" \\
             "$root/tests/Darkraise.Core.Tests/bin/Debug/net10.0/darkraise-core-tests"; do
    mkdir -p "$(dirname "$exe")"
    printf '#!/bin/sh\\necho "  total: 1"\\necho "  failed: 0"\\necho "  succeeded: 1"\\necho "  skipped: 0"\\n' > "$exe"
    chmod +x "$exe"
  done
fi
exit 0
"""


def git(*args, cwd):
    subprocess.run(
        ["git", "-c", "user.name=t", "-c", "user.email=t@example.com", *args],
        cwd=cwd,
        check=True,
        capture_output=True,
        timeout=60,
    )


class BuildReuseTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="build-reuse-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.primary = os.path.join(self.dir, "primary")
        for relative in COPIED:
            target = os.path.join(self.primary, relative)
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(os.path.join(ROOT, relative), target)
        git("init", "-q", "-b", "main", cwd=self.primary)
        git("add", "-A", cwd=self.primary)
        git("commit", "-q", "-m", "init", cwd=self.primary)
        self.linked = os.path.join(self.dir, "linked")
        git("worktree", "add", "-q", self.linked, "-b", "feature", cwd=self.primary)
        self.bin = os.path.join(self.dir, "stub-bin")
        os.makedirs(self.bin)
        self.log = os.path.join(self.dir, "dotnet.log")
        stub = os.path.join(self.bin, "dotnet")
        with open(stub, "w", encoding="utf-8") as handle:
            handle.write(DOTNET_STUB.format(log=self.log))
        os.chmod(stub, 0o755)

    def run_focused(self, checkout):
        env = dict(os.environ, CI="1", PATH=self.bin + os.pathsep + os.environ.get("PATH", ""))
        env.pop("DARKRAISE_TEST_CAPPED", None)
        result = subprocess.run(
            ["bash", "tools/test.sh", "--project", "core", "Foo"],
            cwd=checkout,
            env=env,
            capture_output=True,
            text=True,
            timeout=120,
        )
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        with open(self.log, encoding="utf-8") as handle:
            return [line.rstrip("\n") for line in handle]

    def test_linked_worktree_build_flags(self):
        calls = self.run_focused(self.linked)
        builds = [call for call in calls if call.startswith("build ")]
        self.assertEqual(2, len(builds), calls)
        for call in builds:
            self.assertIn("-nodeReuse:false", call.split())
            self.assertNotIn("--disable-build-servers", call.split())
        self.assertNotIn("build-server shutdown", calls)

    def test_primary_checkout_does_not_shut_down(self):
        calls = self.run_focused(self.primary)
        builds = [call for call in calls if call.startswith("build ")]
        self.assertEqual(2, len(builds), calls)
        self.assertNotIn("build-server shutdown", calls)


if __name__ == "__main__":
    unittest.main()
