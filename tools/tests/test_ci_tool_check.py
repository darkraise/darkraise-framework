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

    def test_present_perl_module_exits_zero(self):
        self.stub("perl", '[ "$1" = -MIO::Uncompress::Brotli ] && [ "$2" = -e ]')
        result = self.run_check("perl:IO::Uncompress::Brotli=libio-compress-brotli-perl")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("present: IO::Uncompress::Brotli", result.stdout.splitlines())

    def test_missing_perl_module_with_sudo_installs_its_package(self):
        log = os.path.join(self.dir, "sudo.log")
        marker = os.path.join(self.dir, "installed")
        self.stub("perl", f'[ -f "{marker}" ]')
        self.stub("sudo", f'echo "$*" >> "{log}"\ncase "$*" in *libio-compress-brotli-perl) touch "{marker}";; esac\nexit 0')
        result = self.run_check("perl:IO::Uncompress::Brotli=libio-compress-brotli-perl")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("installed: IO::Uncompress::Brotli (libio-compress-brotli-perl)", result.stdout.splitlines())
        with open(log, encoding="utf-8") as f:
            self.assertIn("apt-get install -y --no-install-recommends libio-compress-brotli-perl", f.read())

    def test_bad_perl_specs_exit_two(self):
        for spec in ("perl:IO::X", "perl:-x=y", "perl:IO;rm=y", "perl:IO::X=-y", "perl:1X=y"):
            with self.subTest(spec):
                result = self.run_check(spec)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)

    def test_bad_spec_parts_exit_two_before_any_install(self):
        log = os.path.join(self.dir, "sudo.log")
        self.stub("sudo", f'echo "$*" >> "{log}"\nexit 0')
        for spec in ("-x", "a=-x", "pkg:-x=y", "pkg:x=-y", "pkg:x*=y", "a=b=c", "pkg:x", "a b"):
            with self.subTest(spec):
                result = self.run_check("cc=gcc", spec)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                self.assertIn("usage: tools/ci-tool-check.sh", result.stderr)
                self.assertEqual(result.stdout, "")
                self.assertFalse(os.path.exists(log), spec)

    def test_bench_tool_specs_pass_the_usage_check(self):
        self.stub("cc", "exit 0")
        self.stub("pkg-config", 'case "$2" in libpng|zlib) exit 0;; esac\nexit 1')
        result = self.run_check("cc=gcc", "pkg-config", "pkg:libpng=libpng-dev", "pkg:zlib=zlib1g-dev", "taskset=util-linux",
                                "g++=g++", "libfoo1.2_x+y=libfoo")
        self.assertNotEqual(result.returncode, 2, result.stdout + result.stderr)
        self.assertIn("present: pkg-config", result.stdout.splitlines())
        self.assertIn("present: zlib", result.stdout.splitlines())


if __name__ == "__main__":
    unittest.main()
