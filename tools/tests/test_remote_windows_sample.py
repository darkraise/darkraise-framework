"""tools/remote/windows_sample.py beside a stand-in for the native program, which each test changes in one thing."""
import contextlib
import importlib.util
import io
import os
import sys
import tempfile
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TOOL = os.path.join(ROOT, "tools", "remote", "windows_sample.py")


def load():
    spec = importlib.util.spec_from_file_location("windows_sample", TOOL)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def program(sample, *arguments):
    """What the program does with each of the command lines of the script."""
    match arguments:
        case ["serial"]:
            return 0, "COM1\nCOM12\n", ""
        case ["serial", _]:
            return 255, "", "The input is not a terminal, so nobody could end a session on a serial port.\n"
        case ["connect", "closed", "--port", port, *_]:
            return 255, "", f"Could not connect to 127.0.0.1:{port}.\n"
        case _:
            return 2, "", "darkraise-remote-windows-sample: why\nusage: x connect <host>\n       x serial [<port>]\n"


class WindowsSampleTests(unittest.TestCase):
    def setUp(self):
        self.tool = load()

    def run_tool(self, stand_in):
        output = io.StringIO()
        arguments = ["windows_sample.py", "--sample", TOOL]
        with mock.patch.object(self.tool, "start", stand_in), mock.patch.object(sys, "argv", arguments):
            with contextlib.redirect_stdout(output):
                return self.tool.main(), output.getvalue()

    def test_a_program_that_does_all_of_it_passes(self):
        code, output = self.run_tool(program)
        self.assertEqual(0, code, output)
        self.assertEqual([f"ok {name}" for name in self.tool.CHECKS], [line for line in output.splitlines() if line.startswith("ok ")])
        self.assertIn("serial ports: COM1, COM12", output)

    def test_a_computer_without_a_port_passes_when_the_program_says_so(self):
        for said, expected in (("This computer has no serial port.\n", 0), ("", 1)):
            with self.subTest(said=said):
                none = lambda sample, *line: (0, "", said) if line == ("serial",) else program(sample, *line)  # noqa: E731
                self.assertEqual(expected, self.run_tool(none)[0])

    def test_each_thing_that_is_not_as_it_has_to_be_is_red(self):
        faults = {
            "usage": [(0, "", "usage: serial [<port>]"), (2, "", "usage: serial [<port>] secret-x"), (2, "", "")],
            "serial-list": [(1, "COM1\n", ""), (0, "COM 1\n", ""), (0, "COM1\n", "no serial port")],
            "serial-redirected": [(0, "", "nobody could end a session"), (255, "", ""), (None, "", "it did not end within 30 s")],
            "connect-refused": [(255, "", "elsewhere"), (0, "", "127.0.0.1:{port}"), (255, "", "127.0.0.1:{port}\n   at Main()")],
        }
        self.assertEqual(set(self.tool.CHECKS), set(faults))
        commands = {"usage": ("secret-x",), "serial-list": ("serial",), "serial-redirected": ("serial", self.tool.NO_PORT)}
        for name, answers in faults.items():
            for code, output, error in answers:

                def wrong(sample, *line):
                    if line == commands.get(name, line) and (name in commands or line[0] == "connect"):
                        return code, output, error.replace("{port}", line[3] if line[0] == "connect" else "")
                    return program(sample, *line)

                with self.subTest(check=name, code=code, output=output, error=error):
                    ended, said = self.run_tool(wrong)
                    self.assertEqual(1, ended)
                    self.assertEqual([f"FAIL {name}"], [line for line in said.splitlines() if line.startswith("FAIL")])

    def test_a_program_that_hangs_is_ended(self):
        with mock.patch.object(self.tool, "LIMIT", 0.5):
            code, output, error = self.tool.start(sys.executable, "-c", "import time; time.sleep(20)")
        self.assertEqual((None, ""), (code, output))
        self.assertIn("did not end", error)

    def test_a_program_that_is_not_there_is_a_wrong_argument(self):
        with tempfile.TemporaryDirectory() as folder, contextlib.redirect_stderr(io.StringIO()):
            with mock.patch.object(sys, "argv", ["windows_sample.py", "--sample", os.path.join(folder, "none.exe")]):
                self.assertEqual(2, self.tool.main())


if __name__ == "__main__":
    unittest.main()
