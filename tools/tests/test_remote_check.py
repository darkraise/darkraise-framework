"""tools/remote-check.sh, tools/net-check.sh and tools/web-check.sh, by their common body: when it builds the libraries first, and that no half of the check can fail unseen. A stand-in for dotnet writes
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
    "Darkraise": "src/Darkraise/bin/without-{module}/net11.0/Darkraise.dll",
    "Darkraise.Testing": "src/Darkraise.Testing/bin/Release/net11.0/Darkraise.Testing.dll",
    "Darkraise.Testing.Generators": "src/Darkraise.Testing.Generators/bin/Release/netstandard2.0/Darkraise.Testing.Generators.dll",
}
SOURCES = ["Directory.Build.props", "global.json", ".editorconfig", "src/Darkraise/Logging/Logger.cs", "src/Darkraise/Logging/Old.cs",
           "src/Darkraise/README.md", "src/Darkraise/Remote/Ssh/Shell.cs", "src/Darkraise/Net/Http/RestClient.cs",
           "src/Darkraise/Telegram/Bot.cs", "src/Darkraise/Crawling/Crawler.cs",
           "src/Darkraise/Web/WebPage.cs", "src/Darkraise/Layout/LayoutBox.cs", "src/Darkraise/Scripting/ScriptEngine.cs", "src/Darkraise.Testing/Assert.cs", "src/Darkraise.Testing.Generators/Generator.cs",
           "tests/Darkraise.Remote.Dev/Darkraise.Remote.Dev.csproj", "tests/Darkraise.Net.Dev/Darkraise.Net.Dev.csproj",
           "tests/Darkraise.Web.Dev/Darkraise.Web.Dev.csproj", "tests/Darkraise.Remote.Testing/Peer.cs",
           "tests/Darkraise.Core.Tests/ManualClock.cs", "tests/Darkraise.Core.Tests/Remote/ShellTests.cs",
           "tests/Darkraise.Win32UI.Remote.Dev/Darkraise.Win32UI.Remote.Dev.csproj", "samples/Darkraise.Remote.Sample/Connect.cs"]
HALF = "Darkraise.Win32UI.Remote.Dev"
# FAIL names the step that goes wrong; KEEP makes a build leave its library as it is, as MSBuild does when nothing has changed.
DOTNET = r"""#!/usr/bin/env bash
echo "$*" >> calls.txt
case "$*" in
  *Win32UI.Remote.Dev.csproj*RemoteCheckPart=analyzers*)
    [ "$FAIL" != windows-analyzers ] || { echo "d.cs(1,2): error CS0122: Not yours [/x/y.csproj]"; exit 1; } ;;
  *Win32UI.Remote.Dev.csproj*RemoteCheckPart=program*)
    [ -f tests/Darkraise.Remote.Dev/bin/Release/net11.0/darkraise-core-tests.dll ] || { echo "error CS0006: no module"; exit 1; }
    [ "$FAIL" != windows-program ] || { echo "e.cs(3,4): error CS0103: No such port [/x/y.csproj]"; exit 1; } ;;
  *Win32UI.Remote.Dev.dll*--list*) echo "Half.Test" ;;
  *Win32UI.Remote.Dev.dll*)
    echo "skip N.VaultTests.Writes: only where DARKRAISE_CREDENTIAL_TESTS is 1."; echo "skip N.PortTests.Opens: no port"
    [ "$FAIL" != windows-tests ] || { echo "FAIL Half.Test 0.1 s"; exit 1; }; echo "result: 3 passed, 0 failed" ;;
  *CheckPart=analyzers*) [ "$FAIL" != analyzers ] || { echo "a.cs(1,2): error CA1822: Mark it [/x/y.csproj]"; exit 1; } ;;
  *CheckPart=program*) [ "$FAIL" != program ] || { echo "b.cs(3,4): error CS0103: No such name [/x/y.csproj]"; exit 1; }
    d=$(dirname "$2")/bin/Release/net11.0; mkdir -p "$d"; echo new > "$d/darkraise-core-tests.dll" ;;
  "build src/"*)
    [ "$FAIL" != libraries ] || { echo "c.cs(5,6): error CS1002: ; expected [/x/y.csproj]"; exit 1; }
    p=${2#src/}; p=${p%%/*}; f=Release/net11.0; [ "$p" != Darkraise.Testing.Generators ] || f=Release/netstandard2.0
    case "$p $*" in "Darkraise "*-p:WithoutRemote=true*) f=without-remote/net11.0 ;; "Darkraise "*-p:WithoutNet=true*) f=without-net/net11.0 ;;
      "Darkraise "*-p:WithoutWeb=true*) f=without-web/net11.0 ;; esac
    [ -n "$KEEP" ] || { mkdir -p "src/$p/bin/$f"; echo new > "src/$p/bin/$f/$p.dll"; } ;;
  restore*) mkdir -p "$(dirname "$2")/obj"; echo '{}' > "$(dirname "$2")/obj/project.assets.json" ;;
  *darkraise-core-tests.dll*) [ "$FAIL" != tests ] || { echo "FAIL Some.Test 0.1 s"; exit 1; }; echo "result: 5 passed, 0 failed" ;;
esac
"""


class ModuleCheck:
    """The cases of every module, over a copy of the script in a small tree. MODULE and NAME: how the script and the project are called."""

    MODULE = NAME = ""
    FOLDERS = ()  # the module's own sources, one of each folder
    USERS = ()  # folders outside the module that use it, in neither the library nor the program
    OUTSIDE = ""  # a source of the other module, which belongs to the library here

    def library(self, name):
        return LIBRARIES[name].format(module=self.MODULE)

    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="remote-check-")
        self.addCleanup(shutil.rmtree, self.root, ignore_errors=True)
        for path in SOURCES:
            self.write(path, "source", age=1000)
        # The folders count as sources, so their times are set last.
        for name in LIBRARIES:
            self.write(self.library(name), "old", age=500)
        for project in ("Darkraise.Remote.Dev", "Darkraise.Net.Dev", "Darkraise.Web.Dev", HALF):
            self.write(f"tests/{project}/obj/project.assets.json", "{}", age=500)
        for top in ("src", "tests", "samples"):
            for folder, _, _ in os.walk(os.path.join(self.root, top)):
                self.age(folder, 1000)
        for script in (f"{self.MODULE}-check.sh", "module-check.sh"):
            self.write(f"tools/{script}", read(os.path.join(ROOT, "tools", script)))
        self.write("bin/dotnet", DOTNET)
        os.chmod(self.path("bin/dotnet"), 0o755)
        os.makedirs(self.path(f"artifacts/{self.MODULE}-check"))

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

    def run_check(self, *arguments, gated=True, windows=False, **environment):
        """The exit code, the output and what dotnet was asked. Gated: behind dq or the memory cap, which are not what is tested.
        Bash takes OSTYPE from its environment, so both systems are played on either."""
        if os.path.exists(self.path("calls.txt")):
            os.remove(self.path("calls.txt"))
        env = {**os.environ, "FAIL": "", "KEEP": "", "OSTYPE": "msys" if windows else "linux-gnu", **environment}
        env["PATH"] = self.path("bin") + os.pathsep + env["PATH"]
        done = subprocess.run(["bash", f"tools/{self.MODULE}-check.sh", *(["--gated"] if gated else []), *arguments], cwd=self.root, env=env,
                              capture_output=True, text=True, timeout=60)
        calls = read(self.path("calls.txt")).splitlines() if os.path.exists(self.path("calls.txt")) else []
        return done.returncode, done.stdout + done.stderr, calls

    def built(self, calls):
        return [name for name in LIBRARIES if any(call.startswith(f"build src/{name}/{name}.csproj ") for call in calls)]

    def test_a_change_in_the_module_builds_the_small_program_twice_and_runs_it(self):
        for path in self.FOLDERS:
            self.write(path, "changed")

        code, output, calls = self.run_check("--not-trait", "Category=Timing", "--filter", "Sftp")

        self.assertEqual(code, 0, output)
        self.assertEqual(self.built(calls), [])
        project = f"build tests/Darkraise.{self.NAME}.Dev/Darkraise.{self.NAME}.Dev.csproj "
        self.assertEqual(sorted(call.split(f" -p:{self.NAME}CheckPart=")[1] for call in calls if call.startswith(project)), ["analyzers", "program"])
        self.assertIn("--not-trait Category=Timing --filter Sftp", calls[-1])
        self.assertIn("passed after", output)

    def test_a_library_is_built_first_when_a_source_of_it_is_newer_or_gone(self):
        changes = {
            "a file": (["Darkraise"], lambda: self.write("src/Darkraise/Logging/Logger.cs", "changed")),
            "a file that is gone": (["Darkraise"], lambda: os.remove(self.path("src/Darkraise/Logging/Old.cs"))),
            "the library itself": (["Darkraise.Testing"], lambda: os.remove(self.path(self.library("Darkraise.Testing")))),
            "the generator": (["Darkraise.Testing.Generators"], lambda: self.write("src/Darkraise.Testing.Generators/Generator.cs", "x")),
            "the other module": (["Darkraise"], lambda: self.write(self.OUTSIDE, "changed")),
            "what all are built with": (list(LIBRARIES), lambda: self.write("Directory.Build.props", "changed")),
        }
        for name, (expected, change) in changes.items():
            with self.subTest(name):
                change()
                code, output, calls = self.run_check()
                self.assertEqual((code, self.built(calls)), (0, expected), output)
                self.assertIn("this run is a long one", output)
                self.assertEqual(self.built(self.run_check()[2]), [], "the next run builds it again")

    def test_a_guide_that_is_newer_builds_no_library(self):
        # Written in place: a new file or a renamed one also changes the time of its folder.
        self.write("src/Darkraise/README.md", "changed")

        code, output, calls = self.run_check()

        self.assertEqual((code, self.built(calls)), (0, []), output)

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

    def steps(self, calls):
        """What was built and run of the two programs, in no order: half or module, then the part."""
        found = []
        for call in calls:
            whose = "half" if HALF in call else "module"
            if "CheckPart=" in call:
                found.append(f"{whose} {call.split('CheckPart=')[1]}")
            elif not call.startswith(("build ", "restore ")):
                found.append(f"{whose} run")
        return sorted(found)

    def test_a_type_that_left_the_module_is_not_found_in_the_library(self):
        # The library of the check holds no copy of the module, and the compiler would say so if it did (CS0436).
        library = read(os.path.join(ROOT, "src", "Darkraise", "Darkraise.csproj"))
        without = re.findall(rf"(?s)<(PropertyGroup|ItemGroup) Condition=\"'\$\(Without{self.NAME}\)' == 'true'\">(.*?)</\1>", library)
        self.assertEqual(["PropertyGroup", "ItemGroup"], [name for name, _ in without])
        self.assertIn(f"<OutputPath>bin/without-{self.MODULE}/</OutputPath>", without[0][1])
        self.assertIn(f"<IntermediateOutputPath>obj/without-{self.MODULE}/</IntermediateOutputPath>", without[0][1])
        folders = [path.split("/")[2] for path in self.FOLDERS]
        self.assertEqual([";".join(f"{folder}/**" for folder in (*folders, *self.USERS))], re.findall(r'<Compile Remove="(.*)" />', without[1][1]))
        program = read(os.path.join(ROOT, "tests", f"Darkraise.{self.NAME}.Dev", f"Darkraise.{self.NAME}.Dev.csproj"))
        self.assertEqual([f"../../src/Darkraise/bin/without-{self.MODULE}/net11.0/Darkraise.dll"],
                         re.findall(r"<HintPath>(.*/Darkraise\.dll)</HintPath>", program))
        for folder in folders:
            self.assertIn(f'<Compile Include="../../src/Darkraise/{folder}/**/*.cs"', program)
        self.assertNotIn("CS0436", re.search(r"<NoWarn>(.*)</NoWarn>", program).group(1))
        self.assertIn("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", program)


class NetCheckTests(ModuleCheck, unittest.TestCase):
    MODULE, NAME = "net", "Net"
    FOLDERS = ("src/Darkraise/Net/Http/RestClient.cs", "src/Darkraise/Telegram/Bot.cs", "src/Darkraise/Crawling/Crawler.cs")
    OUTSIDE = "src/Darkraise/Remote/Ssh/Shell.cs"

    def test_on_windows_too_there_is_no_half(self):
        for windows in (False, True):
            for arguments, expected in (([], ["module analyzers", "module program", "module run"]), (["--list"], ["module program", "module run"])):
                with self.subTest(arguments, windows=windows):
                    code, output, calls = self.run_check(*arguments, windows=windows)
                    self.assertEqual((code, self.steps(calls)), (0, expected), output)

    def test_an_unknown_option_starts_nothing(self):
        for arguments in (["--windows"], ["--filter", "Rest"], [""], ["--list", "Rest"], ["Rest", "--list"]):
            with self.subTest(arguments):
                code, output, calls = self.run_check(*arguments, gated=False, windows=True)
                self.assertEqual((code, calls), (2, []), output)

    def test_the_tests_that_start_a_second_process_are_left_out(self):
        program = read(os.path.join(ROOT, "tests", "Darkraise.Net.Dev", "Darkraise.Net.Dev.csproj"))
        self.assertIn('Exclude="../Darkraise.Core.Tests/**/ChildPeer.cs;../Darkraise.Core.Tests/**/*ProcessTests.cs"', program)


class WebCheckTests(ModuleCheck, unittest.TestCase):
    MODULE, NAME = "web", "Web"
    FOLDERS = ("src/Darkraise/Web/WebPage.cs", "src/Darkraise/Layout/LayoutBox.cs", "src/Darkraise/Scripting/ScriptEngine.cs")
    USERS = ("Documents/Rendering", "Documents/Conversion")
    OUTSIDE = "src/Darkraise/Net/Http/RestClient.cs"

    def test_what_decides_in_the_browser_is_compiled_with_its_tests_here_and_in_the_real_suite(self):
        model = '<Compile Include="../../samples/Darkraise.Browser/Model/**/*.cs"'
        program = read(os.path.join(ROOT, "tests", "Darkraise.Web.Dev", "Darkraise.Web.Dev.csproj"))
        self.assertIn(model, program)
        self.assertIn('<Compile Include="../Darkraise.Core.Tests/Browser/**/*.cs"', program)
        suite = read(os.path.join(ROOT, "tests", "Darkraise.Core.Tests", "Darkraise.Core.Tests.csproj"))
        self.assertIn(model, suite)
        # A build of the suite without the renderer's tests has nothing of the browser either.
        self.assertIn('<Compile Remove="Browser/**;', suite)
        self.assertRegex(suite, r"<ItemGroup Condition=\"'\$\(WebviewTests\)' != 'false'[^>]*>\s*(?:<(?!/ItemGroup)[^>]*>\s*)*" + re.escape(model))


class RemoteCheckTests(ModuleCheck, unittest.TestCase):
    MODULE, NAME = "remote", "Remote"
    FOLDERS = ("src/Darkraise/Remote/Ssh/Shell.cs",)
    OUTSIDE = "src/Darkraise/Net/Http/RestClient.cs"

    def test_on_windows_the_half_is_built_after_the_module_and_run_beside_it(self):
        code, output, calls = self.run_check("--not-trait", "Category=Timing", windows=True)

        self.assertEqual(code, 0, output)
        self.assertEqual(self.steps(calls), ["half analyzers", "half program", "half run", "module analyzers", "module program", "module run"])
        self.assertIn("result: 5 passed", output)
        self.assertIn("result: 3 passed", output)
        half = next(call for call in calls if f"{HALF}.dll" in call)
        self.assertIn("--not-trait Category=Timing", half)
        # What waits for the switch is named, and nothing else that skipped.
        self.assertGreater(output.index("N.VaultTests.Writes"), output.index("result: 3 passed"))
        self.assertNotIn("N.PortTests.Opens", output)

    def test_elsewhere_and_with_a_text_the_module_is_checked_alone(self):
        for windows, arguments in ((False, []), (True, ["--filter", "Sftp"])):
            with self.subTest(windows):
                code, output, calls = self.run_check(*arguments, windows=windows)
                self.assertEqual((code, self.steps(calls)), (0, ["module analyzers", "module program", "module run"]), output)

    def test_the_half_alone_builds_the_module_only_when_a_source_of_it_is_newer(self):
        alone = ["half analyzers", "half program", "half run"]

        def run():
            code, output, calls = self.run_check("--windows", "--filter", "Serial", windows=True)
            self.assertEqual(code, 0, output)
            self.assertIn("--filter Serial", next(call for call in calls if f"{HALF}.dll" in call))
            return self.steps(calls)

        self.assertEqual(run(), [*alone, "module program"], "there is no program of the module yet")
        self.assertEqual(run(), alone)
        for path in ("src/Darkraise/Remote/Ssh/Shell.cs", "tests/Darkraise.Remote.Testing/Peer.cs", "tests/Darkraise.Core.Tests/ManualClock.cs",
                     "tests/Darkraise.Core.Tests/Remote/ShellTests.cs", "tests/Darkraise.Remote.Dev/Darkraise.Remote.Dev.csproj",
                     self.library("Darkraise.Testing")):
            with self.subTest(path):
                self.write(path, "changed")
                self.assertEqual(run(), [*alone, "module program"])
                self.assertEqual(run(), alone)
        self.run_check(windows=True)
        self.assertEqual(run(), alone, "the whole check has just built it")
        self.write("src/Darkraise/Remote/Ssh/Shell.cs", "broken")
        self.assertEqual(self.run_check(windows=True, FAIL="program")[0], 1)
        self.assertEqual(run(), [*alone, "module program"], "the last build of it failed")

    def test_each_part_of_the_half_that_fails_fails_the_check_and_says_why(self):
        expected = {
            "windows-program": ("e.cs(3,4): error CS0103: No such port", False),
            "windows-analyzers": ("d.cs(1,2): error CS0122: Not yours", True),
            "windows-tests": ("FAIL Half.Test", True),
        }
        for part, (reason, tests_ran) in expected.items():
            for alone in ([], ["--windows"]):
                with self.subTest(part, alone=alone):
                    code, output, calls = self.run_check(*alone, windows=True, FAIL=part)
                    self.assertEqual(code, 1, output)
                    self.assertIn(reason, output)
                    self.assertIn("FAILED", output)
                    self.assertNotIn("passed after", output)
                    self.assertEqual("half run" in self.steps(calls), tests_ran)
        code, output, calls = self.run_check("--windows", windows=True, FAIL="program")
        self.assertEqual((code, "b.cs(3,4): error CS0103" in output), (0, False), "the module is fresh, so nothing of it is built")
        self.write("src/Darkraise/Remote/Ssh/Shell.cs", "changed")
        code, output, calls = self.run_check("--windows", windows=True, FAIL="program")
        self.assertEqual((code, self.steps(calls)), (1, ["module program"]), output)
        self.assertIn("b.cs(3,4): error CS0103: No such name", output)

    def test_a_list_names_the_tests_of_what_is_asked_and_runs_no_analyzers(self):
        both = ["half program", "half run", "module program", "module run"]
        for arguments, windows, expected in ((["--list"], True, both), (["--list"], False, both[2:]), (["--windows", "--list"], True, both[:2])):
            with self.subTest(arguments, windows=windows):
                code, output, calls = self.run_check(*arguments, windows=windows)
                self.assertEqual((code, self.steps(calls)), (0, expected), output)
                self.assertEqual("Half.Test" in output, windows)

    def test_an_unknown_option_starts_nothing(self):
        for arguments in (["--filter", "Sftp"], [""], ["--list", "Sftp"], ["--windows", "--filter"], ["--windows", "--list", "Serial"],
                          ["Serial", "--windows"]):
            with self.subTest(arguments):
                code, output, calls = self.run_check(*arguments, gated=False, windows=True)
                self.assertEqual((code, calls), (2, []), output)
        for arguments in (["--windows"], ["--windows", "Serial"]):
            with self.subTest(arguments, windows=False):
                code, output, calls = self.run_check(*arguments, gated=False)
                self.assertEqual((code, calls), (2, []), output)


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


if __name__ == "__main__":
    unittest.main()
