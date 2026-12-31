"""tools/remote/sample.py beside scripts that stand for the sample app, ssh-agent and ssh-add.

The file starts at most 50 programs, one agent and six others at a time, each of them under a timeout(1) of 20 s or less.
"""

import contextlib
import importlib.util
import io
import json
import os
import re
import shutil
import tempfile
import textwrap
import time
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TOOL = os.path.join(ROOT, "tools", "remote", "sample.py")
SAMPLE = os.path.join(ROOT, "samples", "Darkraise.Remote.Sample")
SCENARIOS = [
    "known-host", "new-host", "refused-host-key", "password", "keyboard-interactive", "agent", "command", "shell", "sftp",
    "forward", "jump", "ssh-config", "reconnect",
]  # fmt: skip
PASSWORD = "Test_password_7731"
PASSED = [f"ok {name}" for name in SCENARIOS]
CONNECTS = ["connect-redirected", "connect-password", "connect-ctrl-c", "connect-mode-end", "connect-mode-signal"]
CONNECTED = [f"ok {name}" for name in CONNECTS]

# The three programs in one script, which goes by the name it is started with. `connect` of the sample is a fourth, whose calls have
# a file of their own.
STUB = textwrap.dedent(
    '''\
    #!/usr/bin/env python3
    import json, os, re, signal, socket, sys, termios, time, tty
    HOME = "%s"
    name, args = os.path.basename(sys.argv[0]), sys.argv[1:]

    def connect():
        with open(args[args.index("--config") + 1]) as f:
            config = f.read()
        fault = json.load(open(os.path.join(HOME, "config.json"))).get(re.search("Port (.*)", config)[1], {}).get("connect")
        is_terminal = os.isatty(0)
        with open(os.path.join(HOME, "connects.jsonl"), "a") as log:
            log.write(json.dumps({"pid": os.getpid(), "args": args, "config": config, "terminal": is_terminal}) + "\\n")
        if not is_terminal:
            print("said-42" if sys.stdin.read() == "echo said-$((40+2))\\nexit 7\\n" else "no script", flush=True)
            sys.exit(7)
        before = termios.tcgetattr(0)

        def put_back():
            if fault != "leaves the mode raw":
                termios.tcsetattr(0, termios.TCSADRAIN, before)

        def stop(*_):
            put_back()
            os._exit(255)

        def read_line(shows):
            line = b""
            while not line.endswith(b"\\r"):
                line += os.read(0, 1)
                if shows:
                    os.write(1, line[-1:])
            return line.decode()

        signal.signal(signal.SIGTERM, stop)
        tty.setraw(0)
        os.write(1, b"Password: ")
        read_line(fault == "echoes the password")
        termios.tcsetattr(0, termios.TCSADRAIN, before)
        os.write(1, b"    login by  password\\r\\n")
        tty.setraw(0)
        while True:
            line = read_line(True)
            if "stty size" in line:
                size = os.get_terminal_size(0)
                os.write(1, b"size=%%d %%d\\r\\n" %% (size.lines, size.columns))
            elif "echo run-" in line:
                os.write(1, b"run-2\\r\\n")
                if os.read(0, 1) != b"\\x03" or fault == "swallows Ctrl+C":
                    time.sleep(20)
            elif "echo after-" in line:
                os.write(1, b"after-2\\r\\n")
            elif "exit 5" in line:
                put_back()
                if fault == "does not end":
                    time.sleep(20)
                sys.exit(5)

    if args[:1] == ["connect"]:
        connect()
    with open(f"/proc/{os.getppid()}/cmdline") as f:
        parent = f.read().split("\\0")
    call = {"name": name, "args": args, "pid": os.getpid(), "parent": parent[:4], "input": os.path.realpath("/proc/self/fd/0")}
    if name != "ssh-agent":
        call["agent"] = os.environ["SSH_AUTH_SOCK"]
        with socket.socket(socket.AF_UNIX) as agent:
            agent.connect(call["agent"])
    behaviours = json.load(open(os.path.join(HOME, "config.json")))
    if name == "darkraise-remote-sample":
        call["password"] = os.environ["DARKRAISE_REMOTE_SAMPLE_PASSWORD"]
        call["knownHosts"] = open(args[args.index("--known-hosts") + 1]).read()
        name = args[args.index("--port") + 1]
    behaviour = behaviours.get(name, {})
    with open(os.path.join(HOME, "calls.jsonl"), "a") as log:
        log.write(json.dumps(call) + "\\n")
    # One that has to wait for another ends without a line when that one does not run beside it.
    for _ in range(100):
        if "after" not in behaviour or os.path.exists(os.path.join(HOME, "done-" + behaviour["after"])):
            break
        time.sleep(0.1)
    else:
        sys.exit(9)
    for line in behaviour.get("lines", []):
        print(line, flush=True)
    if behaviour.get("hang"):
        time.sleep(20)
    if name.isdigit():
        open(os.path.join(HOME, "done-" + name), "w").close()
    if name == "ssh-agent" and "exit" not in behaviour:
        with socket.socket(socket.AF_UNIX) as server:
            server.bind(args[args.index("-a") + 1])
            server.listen()
            server.settimeout(20)
            while True:
                server.accept()[0].close()
    sys.exit(behaviour.get("exit", 0))
    '''
)


def load():
    spec = importlib.util.spec_from_file_location("remote_sample_under_test", TOOL)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def server(name, software, port, **fields):
    """An entry of a servers file, with the fields servers.py writes."""
    return {
        "id": name, "software": software, "version": name.partition("-")[2], "host": "127.0.0.1", "port": port,
        "user": "darkraise", "password": PASSWORD, "keyFile": "/keys/client_ed25519",
        "hostKeys": [f"ssh-ed25519 ED{port}", f"ecdsa-sha2-nistp256 EC{port}", f"ssh-rsa RSA{port}"], **fields,
    }  # fmt: skip


def is_running(pid):
    try:
        with open(f"/proc/{pid}/stat", encoding="utf-8") as f:
            return f.read().rpartition(")")[2].split()[0] != "Z"
    except FileNotFoundError:
        return False


class SampleOutputTests(unittest.TestCase):
    """What a run may print, without a program."""

    def problems(self, lines, status=0, software="openssh"):
        return load().problems(status, "".join(f"{line}\n" for line in lines), software, PASSWORD)

    def changed(self, name, line):
        return [line if passed == f"ok {name}" else passed for passed in PASSED]

    def test_a_run_that_passes(self):
        self.assertEqual(self.problems([*PASSED, "13 scenarios passed"]), [])

    def test_only_what_the_software_cannot_do_may_be_skipped(self):
        line = "skip keyboard-interactive: the server does not offer it"
        lines = self.changed("keyboard-interactive", line)
        self.assertEqual(self.problems(lines, software="dropbear"), [])
        self.assertEqual(self.problems(lines, software="openssh"), [line])
        self.assertEqual(self.problems(lines, software="unheard-of"), [line])
        line = "skip agent: the agent does not hold the key"
        self.assertEqual(self.problems(self.changed("agent", line), software="dropbear"), [line])

    def test_a_skip_of_what_the_option_reaches_is_red_at_an_old_server_too(self):
        # Dropbear 2013.60 is of the same software as today's, and --legacy is there to reach everything else on it.
        for name in SCENARIOS:
            for software in ("openssh", "dropbear"):
                with self.subTest(name, software=software):
                    line = f"skip {name}: not here"
                    allowed = (software, name) == ("dropbear", "keyboard-interactive")
                    self.assertEqual(self.problems(self.changed(name, line), software=software), [] if allowed else [line])

    def test_a_scenario_that_failed(self):
        # The status alone does not decide: a run that says FAIL and exits 0 failed too.
        line = "FAIL shell: expected size=40 120, read size=30 100"
        for status, first in ((0, []), (1, ["it exited 1"])):
            with self.subTest(status=status):
                self.assertEqual(self.problems(self.changed("shell", line), status), [*first, line])

    def test_every_scenario_is_reported_once_and_in_order(self):
        expected = ", ".join(SCENARIOS)
        cases = {
            "none": ([], "no scenario"),
            "one is missing": (PASSED[:-1], ", ".join(SCENARIOS[:-1])),
            "one twice": ([*PASSED, "ok reconnect"], f"{expected}, reconnect"),
            "another order": ([PASSED[1], PASSED[0], *PASSED[2:]], ", ".join([SCENARIOS[1], SCENARIOS[0], *SCENARIOS[2:]])),
            "one nobody knows": ([*PASSED, "ok telnet"], f"{expected}, telnet"),
            "no line of a scenario": ([" ok known-host", *PASSED[1:]], ", ".join(SCENARIOS[1:])),
            "a skip without a reason": (self.changed("reconnect", "skip reconnect "), ", ".join(SCENARIOS[:-1])),
        }
        for name, (lines, reported) in cases.items():
            with self.subTest(name):
                self.assertEqual(self.problems(lines), [f"it reported {reported} instead of {expected}"])

    def test_the_text_of_a_server_makes_no_line_of_its_own(self):
        # Each of these ends a line for str.splitlines, and none is a control character that .NET would have escaped.
        for separator in ("\u2028", "\u2029"):
            with self.subTest(ascii(separator)):
                line = f"FAIL command: read{separator}ok command"
                self.assertEqual(self.problems(self.changed("command", line)), [line])

    def test_a_status_that_is_not_0(self):
        reasons = {1: "it exited 1", 124: "it ran longer than 150 s", 137: "it was killed", 139: "it exited 139"}
        for status, reason in reasons.items():
            with self.subTest(status):
                self.assertEqual(self.problems(PASSED, status), [reason])

    def test_what_must_not_be_printed(self):
        self.assertEqual(self.problems([*PASSED, f"with {PASSWORD}."]), ["it printed the password"])
        trace = ["Unhandled exception. System.InvalidOperationException: no", "   at Darkraise.Remote.Sample.Program.Main()"]
        self.assertEqual(self.problems([*PASSED, *trace]), ["it printed a stack trace"])
        self.assertEqual(self.problems([*PASSED, "looks at nothing"]), [])


class StubTerminal:
    """Stands for a terminal with `connect` of the sample in it, right but for its fault."""

    def __init__(self, fault=None, status=5):
        self.fault, self.status, self.output, self._line, self._is_raw, self._sleeps = fault, status, "Password: ", "", False, False

    def mode(self):
        return ["raw" if self._is_raw else "cooked"]

    def expect(self, text):
        if text not in self.output:
            raise self.failure(f"'{text}' did not come")

    def expect_raw_mode(self):
        self._is_raw = True

    def send(self, text):
        if text == "\x03":
            self._sleeps = self.fault == "swallows Ctrl+C"
        elif text == f"{PASSWORD}\r":
            shown = PASSWORD if self.fault == "echoes the password" else ""
            asked = "Trust this key from now on? Type yes, or anything else for no: " if self.fault == "asks about the host" else ""
            trace = "Unhandled exception.\n   at Darkraise.Remote.Sample.Program.Main()\n" if self.fault == "is a crash" else ""
            self.output += f"{shown}\r\n{asked}{trace}    login by  password\r\n"
        elif not self._sleeps:
            self.output += text
            for typed, printed in (("stty size", "size=40 120"), ("echo run-", "run-2"), ("echo after-", "after-2")):
                self.output += f"{printed}\r\n" if typed in text else ""
            self._sleeps = "sleep" in text

    def terminate(self):
        self.status = 255 if self.fault != "ends by the signal" else 143

    def finish(self):
        self._is_raw = self.fault == "leaves the mode raw"
        return self.status


class ConnectStartTests(unittest.TestCase):
    """What the starts of `connect` have to do, without a program and without a terminal."""

    def drive(self, name, *arguments, **options):
        module = load()
        terminal = StubTerminal(*arguments, **options)
        terminal.failure = module.Failure
        return {name: reason for name, reason in getattr(module, name)(terminal, PASSWORD) if reason}

    def test_a_connect_that_goes_wrong_in_any_way_is_red_with_its_reason(self):
        # On the terminal, in both starts, and with redirected input.
        self.assertEqual(self.drive("drive_shell"), {})
        self.assertEqual(self.drive("drive_signal"), {})
        mode, password = "the terminal has another mode than before", "it printed the password"
        question, trace = "it asked a question that nobody expects", "it printed a stack trace"
        cases = [
            ("echoes the password", {"connect-password": password}, password),
            ("asks about the host", {"connect-password": question}, question),
            ("is a crash", {"connect-password": trace}, trace),
            ("leaves the mode raw", {"connect-mode-end": mode}, mode),
            ("swallows Ctrl+C", {"connect-ctrl-c": "'after-2' did not come", "connect-mode-end": "not reached"}, None),
            ("ends by the signal", {}, "it exited 143 and not 255"),
        ]
        for fault, first, second in cases:
            with self.subTest(fault):
                self.assertEqual(self.drive("drive_shell", fault), first)
                self.assertEqual(self.drive("drive_signal", fault), {"connect-mode-signal": second} if second else {})
        self.assertEqual(self.drive("drive_shell", status=255), {"connect-mode-end": "it exited 255, and the shell 5"})

        check = load().check_redirected
        self.assertEqual(check(7, "said-42\n", PASSWORD), [("connect-redirected", None)])
        unasked = "Password of u@h: (no: the input is not a terminal)\n"
        for status, output, reason in (
            (255, "said-42\n", "it exited 255, and the shell 7"),
            (7, "$ echo said-$((40+2))\n", "the shell did not run its input"),
            (7, f"said-42 {PASSWORD}\n", password),
            (7, f"said-42\n{unasked}", question),
            (7, "said-42\n   at Darkraise.Remote.Sample.Program.Main()\n", trace),
        ):
            with self.subTest(reason):
                self.assertEqual(check(status, output, PASSWORD), [("connect-redirected", reason)])

    def test_the_words_of_a_question_are_those_of_the_code(self):
        code = SampleListTests.read("Questions.cs")
        for words in load().QUESTIONS:
            self.assertEqual(code.count(words), 1, words)
        self.assertIn('login by  ', SampleListTests.read("Connect.cs"))

    def test_the_program_that_ctrl_c_ends_outlasts_the_wait_for_its_end(self):
        module = load()
        self.assertLess(module.ANSWER_LIMIT, module.SLEEP)
        self.assertLess(module.SLEEP, module.CONNECT_LIMIT)


class SampleListTests(unittest.TestCase):
    """The names that the script, the sample's code, its README and the servers' compose file share."""

    @staticmethod
    def read(name):
        with open(os.path.join(SAMPLE, name), encoding="utf-8") as f:
            return f.read()

    def test_the_scenarios_are_those_of_the_code(self):
        self.assertEqual(load().SCENARIOS, SCENARIOS)
        self.assertEqual(re.findall(r'^\s*\("([a-z-]+)", \w+\),?$', self.read("Scenarios.cs"), re.M), SCENARIOS)

    def test_a_run_has_the_time_that_all_its_scenarios_may_take(self):
        # Each at its limit, and one clean-up behind them: only sftp has something to remove on the server.
        limit = int(re.search(r"LimitSeconds = (\d+);", self.read("Check.cs"))[1])
        clean_up = int(re.search(r"CleanUpTime = TimeSpan\.FromSeconds\((\d+)\);", self.read("Scenarios.cs"))[1])
        module = load()
        self.assertLess(len(SCENARIOS) * limit + clean_up, module.RUN_LIMIT)
        self.assertLess(module.RUN_LIMIT, module.AGENT_LIMIT)

    def test_the_scenarios_are_those_of_the_readme(self):
        # The first cell of a row names one scenario or several.
        cells = re.findall(r"^\| ((?:`[a-z][a-z-]*`(?:, )?)+) \|", self.read("README.md"), re.M)
        self.assertEqual([name for cell in cells for name in re.findall(r"`([a-z-]+)`", cell)], SCENARIOS)

    def test_what_may_be_skipped_names_software_of_the_servers_and_scenarios(self):
        with open(os.path.join(ROOT, "tools", "remote", "compose.yml"), encoding="utf-8") as f:
            services = json.load(f)["services"].values()
        may_skip = load().MAY_SKIP
        self.assertEqual(may_skip, {"dropbear": ["keyboard-interactive"]})
        self.assertLessEqual(set(may_skip), {service["labels"]["darkraise.software"] for service in services})


class SampleArgumentTests(unittest.TestCase):
    """What ends the script with 2, before it starts anything."""

    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)
        self.servers = os.path.join(self.dir, "servers.json")

    def refused(self, *arguments):
        module = load()
        module.start = mock.Mock(side_effect=AssertionError("a program was started"))
        error = io.StringIO()
        with contextlib.redirect_stderr(error):
            try:
                code = module.main(list(arguments))
            except SystemExit as raised:
                code = raised.code
        self.assertEqual(code, 2, error.getvalue())
        return error.getvalue()

    def test_arguments(self):
        given = ["--servers", self.servers, "--sample", "app"]
        for arguments in ([], given[:2], given[2:], [*given, "more"]):
            with self.subTest(arguments):
                self.assertIn("usage:", self.refused(*arguments))

    def test_the_servers_file(self):
        self.assertIn(self.servers, self.refused("--servers", self.servers, "--sample", "app"))
        complete = server("dropbear-2013.60", "dropbear", 40001, profile="legacy")
        incomplete = server("openssh-10.6", "openssh", 40002)
        del incomplete["hostKeys"]
        cases = {
            "{": "Expecting",
            "{}": "it is not a list of servers",
            "[]": "it names no server",
            "[3]": "an entry has no id",
            json.dumps([complete, incomplete]): "an entry has no hostKeys",
            json.dumps([server("openssh-10.6", "openssh", 40002, password="")]): "an entry has no password",
        }
        for text, reason in cases.items():
            with self.subTest(text[:40]):
                with open(self.servers, "w", encoding="utf-8") as f:
                    f.write(text)
                self.assertIn(f"sample.py: {self.servers}: {reason}", self.refused("--servers", self.servers, "--sample", "app"))


@unittest.skipUnless(os.path.isdir("/proc/self"), "needs Linux")
class SampleRunTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.summary = os.path.join(self.dir, "summary.md")
        self.binary = os.path.join(self.dir, "app", "darkraise-remote-sample")
        programs = os.path.join(self.dir, "bin")
        for path in (self.binary, os.path.join(programs, "ssh-agent"), os.path.join(programs, "ssh-add")):
            os.makedirs(os.path.dirname(path), exist_ok=True)
            self.write(path, STUB % self.dir)
            os.chmod(path, 0o755)
        # The scripts' folder comes first and timeout(1) is the system's own.
        path = f"{programs}{os.pathsep}{os.environ['PATH']}"
        environment = {"PATH": path, "TMPDIR": self.dir, "SSH_AUTH_SOCK": "/another/agent"}
        for patch in (mock.patch.dict(os.environ, environment), mock.patch.object(tempfile, "tempdir", None)):
            patch.start()
            self.addCleanup(patch.stop)

    @staticmethod
    def write(path, text):
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)

    def main(self, servers, behaviours, run_limit=20):
        """(exit code, printed text, the programs that were started) of a run; nothing of it may be left."""
        file = os.path.join(self.dir, "servers.json")
        self.write(file, json.dumps(servers))
        self.write(os.path.join(self.dir, "config.json"), json.dumps(behaviours))
        self.write(self.summary, "before\n")
        module = load()
        module.AGENT_LIMIT, module.RUN_LIMIT, module.CONNECT_LIMIT, module.ANSWER_LIMIT = 20, run_limit, 20, 3
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            code = module.main(["--servers", file, "--sample", self.binary, "--summary", self.summary])
        with open(os.path.join(self.dir, "calls.jsonl"), encoding="utf-8") as f:
            calls = [json.loads(line) for line in f]
        self.connects = []
        with contextlib.suppress(FileNotFoundError), open(os.path.join(self.dir, "connects.jsonl"), encoding="utf-8") as f:
            self.connects = [json.loads(line) for line in f]
        started = [("connect", call["pid"]) for call in self.connects] + [(call["name"], call["pid"]) for call in calls]
        # A killed program takes a moment to go.
        for _ in range(50):
            if not any(is_running(pid) for _, pid in started):
                break
            time.sleep(0.1)
        else:
            self.fail(f"still running: {[name for name, pid in started if is_running(pid)]}")
        self.assertEqual([name for name in os.listdir(self.dir) if name.startswith("darkraise-remote-sample-")], [])
        self.assertEqual({call["input"] for call in calls}, {"/dev/null"})
        return code, output.getvalue(), calls

    def read_summary(self):
        with open(self.summary, encoding="utf-8") as f:
            return f.read()

    def test_every_server_and_the_option_for_the_old_one(self):
        servers = [
            server("openssh-10.6", "openssh", 40001),
            server("dropbear-2026.94", "dropbear", 40002, profile="modern"),
            server("dropbear-2013.60", "dropbear", 40003, profile="legacy", keyFile="/keys/client_rsa"),
        ]
        skipped = [line if line != "ok keyboard-interactive" else "skip keyboard-interactive: not offered" for line in PASSED]
        code, output, calls = self.main(servers, {
            "40001": {"lines": [*PASSED, "13 scenarios passed"]},
            "40002": {"lines": [*skipped, "12 scenarios passed, 1 skipped"]},
            "40003": {"lines": [*skipped, "12 scenarios passed, 1 skipped"]},
        })  # fmt: skip
        self.assertEqual(code, 0, output)
        first, second, connected = "\n".join(PASSED), "\n".join(skipped), "\n".join(CONNECTED)
        self.assertEqual(
            output,
            f"== openssh-10.6\n{first}\n13 scenarios passed\n{connected}\n"
            f"== dropbear-2026.94\n{second}\n12 scenarios passed, 1 skipped\n{connected}\n"
            f"== dropbear-2013.60\n{second}\n12 scenarios passed, 1 skipped\n{connected}\n",
        )
        self.assertEqual(
            self.read_summary(),
            f"before\n### Remote sample (openssh-10.6)\n\n```\n{first}\n{connected}\n```\n\n"
            f"### Remote sample (dropbear-2026.94)\n\n```\n{second}\n{connected}\n```\n\n"
            f"### Remote sample (dropbear-2013.60)\n\n```\n{second}\n{connected}\n```\n\n",
        )

        agent, add, *samples = calls
        samples.sort(key=lambda call: call["args"][4])  # They run side by side.
        self.assertEqual((agent["name"], agent["args"][:-1]), ("ssh-agent", ["-D", "-a"]))
        self.assertEqual((add["name"], add["args"]), ("ssh-add", ["-q", "/keys/client_ed25519", "/keys/client_rsa"]))
        self.assertEqual([call["agent"] for call in (add, *samples)], [agent["args"][-1]] * 4)
        limits = [["timeout", "-k", "5", limit] for limit in ("20", "10", "20", "20", "20")]
        self.assertEqual([call["parent"] for call in calls], limits)
        self.assertEqual([call["name"] for call in samples], ["darkraise-remote-sample"] * 3)
        runs = [("40001", "ed25519", []), ("40002", "ed25519", []), ("40003", "rsa", ["--legacy"])]
        for call, (port, key, option) in zip(samples, runs, strict=True):
            arguments = ["check", "--host", "127.0.0.1", "--port", port, "--user", "darkraise", "--key", f"/keys/client_{key}"]
            self.assertEqual(call["args"], [*arguments, "--known-hosts", call["args"][10], *option])
            self.assertEqual(call["password"], PASSWORD)
            self.assertEqual(
                call["knownHosts"],
                f"[127.0.0.1]:{port} ssh-ed25519 ED{port}\n[127.0.0.1]:{port} ecdsa-sha2-nistp256 EC{port}\n"
                f"[127.0.0.1]:{port} ssh-rsa RSA{port}\n",
            )

        # Three starts of connect at each, which take nothing from this machine's user: by key, then twice by password.
        self.assertEqual(len(self.connects), 9)
        for port, key, option in runs:
            mine = [call for call in self.connects if f"Port {port}\n" in call["config"]]
            self.assertEqual([call["terminal"] for call in mine], [False, True, True])
            for call in mine:
                self.assertEqual(call["args"][:3] + call["args"][4:5] + call["args"][6:], ["connect", "target", "--config", "--known-hosts", *option])
                self.assertIn("\nIdentityAgent none\n", call["config"])
                self.assertIn(f"\nIdentityFile {'none' if call['terminal'] else f'/keys/client_{key}'}\n", call["config"])

    def test_a_connect_that_goes_wrong_is_red_on_a_real_terminal(self):
        faults = ["echoes the password", "swallows Ctrl+C", "leaves the mode raw", "does not end"]
        servers = [server(f"server-{port}", "openssh", port) for port in (40001, 40002, 40003, 40004)]
        code, output, _ = self.main(
            servers, {str(40001 + index): {"lines": PASSED, "connect": fault} for index, fault in enumerate(faults)}
        )
        self.assertEqual(code, 1, output)
        mode = "the terminal has another mode than before"
        self.assertEqual(
            [line.removeprefix("::error::the Remote sample against ") for line in output.splitlines() if line.startswith("::")],
            [
                "server-40001: connect-password: it printed the password",
                "server-40001: connect-mode-signal: it printed the password",
                "server-40002: connect-ctrl-c: 'after-2' did not come: in 3 s",
                "server-40002: connect-mode-end: not reached",
                f"server-40003: connect-mode-end: {mode}",
                f"server-40003: connect-mode-signal: {mode}",
                "server-40004: connect-mode-end: it did not end: in 3 s",
            ],
        )
        # Only the one that did not end says where it and the server stood, and that it had given the terminal back.
        self.assertEqual(output.count("-- its terminal echoes again\n"), 1, output)
        self.assertRegex(output, r"-- +\d+ .*darkraise-remote-sample")
        self.assertNotIn(PASSWORD, output + self.read_summary())

    def test_a_run_that_fails_and_one_that_hangs_do_not_stop_the_others(self):
        failed = [line if line != "ok password" else f"FAIL password: 100% of {PASSWORD}" for line in PASSED]
        servers = [server(name, "openssh", port) for name, port in (("first", 40001), ("second", 40002), ("third", 40003))]
        code, output, calls = self.main(servers, {
            "40001": {"lines": [*failed, "1 scenarios failed"], "exit": 1},
            "40002": {"lines": PASSED[:2], "hang": True},
            "40003": {"lines": PASSED},
        }, run_limit=3)  # fmt: skip
        self.assertEqual(code, 1, output)
        self.assertEqual(len(calls), 5)
        self.assertEqual(
            [line for line in output.splitlines() if line.startswith("::")],
            [
                "::error::the Remote sample against first: it exited 1",
                "::error::the Remote sample against first: FAIL password: 100%25 of ***",
                "::error::the Remote sample against first: it printed the password",
                "::error::the Remote sample against second: it ran longer than 3 s",
                f"::error::the Remote sample against second: it reported known-host, new-host instead of {', '.join(SCENARIOS)}",
            ],
        )
        summary = self.read_summary()
        self.assertIn("FAIL password: 100% of ***\n", summary)
        self.assertIn(f"### Remote sample (second)\n\n```\nok known-host\nok new-host\n{chr(10).join(CONNECTED)}\n```\n", summary)
        self.assertIn(f"== third\n{chr(10).join([*PASSED, *CONNECTED])}\n", output)
        self.assertNotIn(PASSWORD, output + summary)

    def test_the_servers_are_side_by_side_and_their_output_is_in_the_order_of_the_file(self):
        # The first run writes only after the second has ended.
        servers = [server("slow", "openssh", 40001), server("fast", "openssh", 40002)]
        long = [*PASSED, *[f"line {number}" for number in range(5000)]]
        code, output, calls = self.main(servers, {"40001": {"lines": long, "after": "40002"}, "40002": {"lines": long}})
        self.assertEqual(code, 0, output[-2000:])
        text = "\n".join([*long, *CONNECTED])
        self.assertEqual(output, f"== slow\n{text}\n== fast\n{text}\n")
        self.assertEqual(len(calls), 4)

    def test_an_agent_without_the_key_runs_nothing(self):
        code, output, calls = self.main(
            [server("openssh-10.6", "openssh", 40001)], {"ssh-add": {"lines": ["Error loading key"], "exit": 1}}
        )
        self.assertEqual((code, output), (1, "::error::the Remote sample was not run: ssh-add exited 1: Error loading key\n"))
        self.assertEqual([call["name"] for call in calls], ["ssh-agent", "ssh-add"])
        self.assertEqual(self.read_summary(), "before\n")

    def test_an_agent_that_does_not_start_runs_nothing(self):
        code, output, calls = self.main(
            [server("openssh-10.6", "openssh", 40001)], {"ssh-agent": {"lines": ["bind: no"], "exit": 1}}
        )
        self.assertEqual((code, output), (1, "::error::the Remote sample was not run: ssh-agent exited 1: bind: no\n"))
        self.assertEqual(len(calls), 1)


if __name__ == "__main__":
    unittest.main()
