import os
import shutil
import subprocess
import tempfile
import unittest

SCRIPT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "ci-tool-check.sh")
CANNOT_SUDO = "::error::zz-missing is not installed on the runner host and the job cannot sudo; install it there once."


class CiToolCheckTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)

    def stub(self, name, body):
        path = os.path.join(self.dir, name)
        with open(path, "w", encoding="utf-8") as f:
            f.write("#!/bin/sh\n" + body + "\n")
        os.chmod(path, 0o755)

    def run_check(self, *specs):
        env = dict(os.environ, PATH=f"{self.dir}:/usr/bin:/bin")
        return subprocess.run([SCRIPT, *specs], capture_output=True, text=True, env=env, timeout=60)

    def test_present_tools_exit_zero(self):
        self.stub("cc", "exit 0")
        self.stub("pkg-config", '[ "$1" = --exists ] && [ "$2" = libpng ]')
        result = self.run_check("cc=gcc", "pkg:libpng=libpng-dev")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertNotIn("::error::", result.stdout)

    def test_missing_tool_without_sudo_errors(self):
        self.stub("sudo", "exit 1")
        result = self.run_check("zz-missing=zz-pkg")
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn(CANNOT_SUDO, result.stdout.splitlines())

    def test_missing_tool_with_sudo_installs(self):
        log = os.path.join(self.dir, "sudo.log")
        tool = os.path.join(self.dir, "zz-missing")
        self.stub(
            "sudo",
            f'echo "$*" >> "{log}"\n'
            f'case "$*" in *zz-pkg) printf "#!/bin/sh\\nexit 0\\n" > "{tool}"; chmod +x "{tool}";; esac\n'
            "exit 0",
        )
        result = self.run_check("zz-missing=zz-pkg")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        with open(log, encoding="utf-8") as f:
            self.assertIn("apt-get install -y --no-install-recommends zz-pkg", f.read())


if __name__ == "__main__":
    unittest.main()
