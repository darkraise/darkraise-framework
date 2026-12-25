"""tools/remote-check.sh: when it builds the libraries first, and that no half of the check can fail unseen. A stand-in for dotnet writes
down what it is asked and leaves the files a build would."""
import os
import re
import shutil
import subprocess
import tempfile
import time
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
LIBRARIES = {
    "Darkraise": "src/Darkraise/bin/without-remote/net10.0/Darkraise.dll",
    "Darkraise.Testing": "src/Darkraise.Testing/bin/Release/net10.0/Darkraise.Testing.dll",
    "Darkraise.Testing.Generators": "src/Darkraise.Testing.Generators/bin/Release/netstandard2.0/Darkraise.Testing.Generators.dll",
}
SOURCES = ["Directory.Build.props", "global.json", ".editorconfig", "src/Darkraise/Logging/Logger.cs", "src/Darkraise/Logging/Old.cs",
           "src/Darkraise/Remote/Ssh/Shell.cs", "src/Darkraise.Testing/Assert.cs", "src/Darkraise.Testing.Generators/Generator.cs",
           "tests/Darkraise.Remote.Dev/Darkraise.Remote.Dev.csproj"]
# FAIL names the step that goes wrong; KEEP makes a build leave its library as it is, as MSBuild does when nothing has changed.
DOTNET = r"""#!/usr/bin/env bash
echo "$*" >> calls.txt
case "$*" in
  *RemoteCheckPart=analyzers*) [ "$FAIL" != analyzers ] || { echo "a.cs(1,2): error CA1822: Mark it [/x/y.csproj]"; exit 1; } ;;
  *RemoteCheckPart=program*) [ "$FAIL" != program ] || { echo "b.cs(3,4): error CS0103: No such name [/x/y.csproj]"; exit 1; } ;;
  "build src/"*)
    [ "$FAIL" != libraries ] || { echo "c.cs(5,6): error CS1002: ; expected [/x/y.csproj]"; exit 1; }
    p=${2#src/}; p=${p%%/*}; f=Release/net10.0; [ "$p" != Darkraise.Testing.Generators ] || f=Release/netstandard2.0
    case "$p $*" in "Darkraise "*-p:WithoutRemote=true*) f=without-remote/net10.0 ;; esac
    [ -n "$KEEP" ] || { mkdir -p "src/$p/bin/$f"; echo new > "src/$p/bin/$f/$p.dll"; } ;;
  restore*) echo '{}' > tests/Darkraise.Remote.Dev/obj/project.assets.json ;;
  *darkraise-core-tests.dll*) [ "$FAIL" != tests ] || { echo "FAIL Some.Test 0.1 s"; exit 1; }; echo "result: 5 passed, 0 failed" ;;
esac
"""


class RemoteCheckTests(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="remote-check-")
        self.addCleanup(shutil.rmtree, self.root, ignore_errors=True)
        for path in SOURCES:
            self.write(path, "source", age=1000)
        # The folders count as sources, so their times are set last.
        for library in LIBRARIES.values():
            self.write(library, "old", age=500)
        self.write("tests/Darkraise.Remote.Dev/obj/project.assets.json", "{}", age=500)
        for folder, _, _ in os.walk(os.path.join(self.root, "src")):
            self.age(folder, 1000)
        self.write("tools/remote-check.sh", read(os.path.join(ROOT, "tools", "remote-check.sh")))
        self.write("bin/dotnet", DOTNET)
        os.chmod(self.path("bin/dotnet"), 0o755)
        os.makedirs(self.path("artifacts/remote-check"))

    def path(self, relative):
        return os.path.join(self.root, *relative.split("/"))

    def age(self, path, seconds):
        then = time.time() - seconds
        os.utime(path, (then, then))

    def write(self, relative, text, age=None):
        path = self.path(relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        if age is not None:
            self.age(path, age)

    def run_check(self, *arguments, gated=True, **environment):
        """The exit code, the output and what dotnet was asked. Gated: behind dq or the memory cap, which are not what is tested."""
        if os.path.exists(self.path("calls.txt")):
            os.remove(self.path("calls.txt"))
        env = {**os.environ, "FAIL": "", "KEEP": "", **environment}
        env["PATH"] = self.path("bin") + os.pathsep + env["PATH"]
        done = subprocess.run(["bash", "tools/remote-check.sh", *(["--gated"] if gated else []), *arguments], cwd=self.root, env=env,
                              capture_output=True, text=True, timeout=60)
        calls = read(self.path("calls.txt")).splitlines() if os.path.exists(self.path("calls.txt")) else []
        return done.returncode, done.stdout + done.stderr, calls

    def built(self, calls):
        return [name for name in LIBRARIES if any(call.startswith(f"build src/{name}/{name}.csproj ") for call in calls)]

    def test_a_change_in_the_module_builds_the_small_program_twice_and_runs_it(self):
        self.write("src/Darkraise/Remote/Ssh/Shell.cs", "changed")

        code, output, calls = self.run_check("--not-trait", "Category=Timing", "--filter", "Sftp")

        self.assertEqual(code, 0, output)
        self.assertEqual(self.built(calls), [])
        self.assertEqual(sorted(call.split("RemoteCheckPart=")[1] for call in calls if "RemoteCheckPart=" in call), ["analyzers", "program"])
        self.assertIn("--not-trait Category=Timing --filter Sftp", calls[-1])
        self.assertIn("passed after", output)

    def test_a_library_is_built_first_when_a_source_of_it_is_newer_or_gone(self):
        changes = {
            "a file": (["Darkraise"], lambda: self.write("src/Darkraise/Logging/Logger.cs", "changed")),
            "a file that is gone": (["Darkraise"], lambda: os.remove(self.path("src/Darkraise/Logging/Old.cs"))),
            "the library itself": (["Darkraise.Testing"], lambda: os.remove(self.path(LIBRARIES["Darkraise.Testing"]))),
            "the generator": (["Darkraise.Testing.Generators"], lambda: self.write("src/Darkraise.Testing.Generators/Generator.cs", "x")),
            "what all are built with": (list(LIBRARIES), lambda: self.write("Directory.Build.props", "changed")),
        }
        for name, (expected, change) in changes.items():
            with self.subTest(name):
                change()
                code, output, calls = self.run_check()
                self.assertEqual((code, self.built(calls)), (0, expected), output)
                self.assertIn("this run is a long one", output)
                self.assertEqual(self.built(self.run_check()[2]), [], "the next run builds it again")

    def test_a_source_that_was_only_touched_costs_one_build(self):
        self.write("src/Darkraise/Logging/Logger.cs", "source")

        self.assertEqual(self.built(self.run_check(KEEP="1")[2]), ["Darkraise"])
        self.assertEqual(self.built(self.run_check(KEEP="1")[2]), [])

    def test_each_part_that_fails_fails_the_check_and_says_why(self):
        self.write("src/Darkraise/Logging/Logger.cs", "changed")
        expected = {
            "libraries": ("c.cs(5,6): error CS1002: ; expected", False),
            "program": ("b.cs(3,4): error CS0103: No such name", False),
            "analyzers": ("a.cs(1,2): error CA1822: Mark it", True),
            "tests": ("FAIL Some.Test", True),
        }
        for part, (reason, tests_ran) in expected.items():
            with self.subTest(part):
                code, output, calls = self.run_check(FAIL=part)
                self.assertEqual(code, 1, output)
                self.assertIn(reason, output)
                self.assertIn("FAILED", output)
                self.assertNotIn("passed after", output)
                self.assertEqual(any("darkraise-core-tests.dll" in call for call in calls), tests_ran)

    def test_a_type_that_left_the_module_is_not_found_in_the_library(self):
        # The library of the check holds no copy of the module, and the compiler would say so if it did (CS0436).
        library = read(os.path.join(ROOT, "src", "Darkraise", "Darkraise.csproj"))
        without = re.findall(r"(?s)<(PropertyGroup|ItemGroup) Condition=\"'\$\(WithoutRemote\)' == 'true'\">(.*?)</\1>", library)
        self.assertEqual(["PropertyGroup", "ItemGroup"], [name for name, _ in without])
        self.assertIn("<OutputPath>bin/without-remote/</OutputPath>", without[0][1])
        self.assertIn("<IntermediateOutputPath>obj/without-remote/</IntermediateOutputPath>", without[0][1])
        self.assertIn('<Compile Remove="Remote/**" />', without[1][1])
        program = read(os.path.join(ROOT, "tests", "Darkraise.Remote.Dev", "Darkraise.Remote.Dev.csproj"))
        self.assertEqual(["../../src/Darkraise/bin/without-remote/net10.0/Darkraise.dll"],
                         re.findall(r"<HintPath>(.*/Darkraise\.dll)</HintPath>", program))
        self.assertNotIn("CS0436", re.search(r"<NoWarn>(.*)</NoWarn>", program).group(1))
        self.assertIn("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", program)

    def test_an_unknown_option_starts_nothing(self):
        for arguments in (["--filter", "Sftp"], [""], ["--list", "Sftp"]):
            with self.subTest(arguments):
                code, output, calls = self.run_check(*arguments, gated=False)
                self.assertEqual((code, calls), (2, []), output)


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


if __name__ == "__main__":
    unittest.main()
