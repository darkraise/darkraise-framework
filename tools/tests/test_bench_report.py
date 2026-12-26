"""What tools/benchmarks/run.py says of the remote rows and which report its ledger keeps, on any system.

test_bench_run.py starts the whole harness and needs Linux. Here the two sides, the host and the server's tool are stand-ins in
this process; the only programs that start are git, for the commit, and run.py's ledger.
"""
import contextlib
import importlib.util
import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUN = os.path.join(ROOT, "tools", "benchmarks", "run.py")
REFERENCE = os.path.join(ROOT, "tools", "benchmarks", "openssh_bench.py")
MIB = 1 << 20

REPORT = {
    "schemaVersion": 1, "build": "v3", "commit": "0" * 40, "runId": "4242", "runAttempt": 1, "startedUtc": "2026-12-26T00:00:00Z",
    "host": {"hostname": "runner", "cpu": "Test CPU", "pinnedCpu": 3, "virtualization": "kvm"},
    "toolchain": {"natives": {}, "runtime": ".NET 10", "aot": True, "simd": {}},
    "protocol": {"rounds": 5, "passes": 5, "warmup": 1}, "errors": [], "rows": [],
}


def load_run_module(path=RUN):
    spec = importlib.util.spec_from_file_location("bench_run_report_tests", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def ssh_row(row_id, operation, bar, **options):
    return {"id": row_id, "corpus": None, "native": "openssh", "operation": operation, "compare": "exact", "options": options,
            "bar": bar, "gated": False, "ssh": True}


CONNECT = ssh_row("remote.connect-ed25519", "connect", 1.25, connections=10)
DOWNLOAD = ssh_row("remote.sftp-download-aes256gcm", "sftp-download", 1.1111)
KEYSTROKE = ssh_row("remote.keystroke", "keystroke", None)
PLAIN = {"id": "png.decode", "corpus": "benchmark.png", "native": "png", "operation": "decode", "compare": "exact", "options": {},
         "bar": 2.0, "gated": False}


class Harness:
    """run.py from its arguments to its report, with stand-ins for what needs Linux. `times` has the milliseconds of each side by
    row, one number or one for each round; `failing` the rows whose native side fails; `ends_before` the row that the server does
    not live to see."""

    def __init__(self, test, rows, times, failing=(), ends_before=None):
        self.test, self.rows, self.times, self.failing, self.ends_before = test, rows, times, failing, ends_before
        self.module, self.verbs, self.ran = load_run_module(), [], []

    def side(self, row, side, natives, cpu, args):
        row_id = row["id"]
        self.ran.append(row_id)
        if side == "native" and row_id in self.failing:
            return None, ["no route"], "native process exited 1"
        ms = self.times[row_id][side == "native"]
        number = len(row["results"][side])
        result = {"passesMs": [ms[number] if isinstance(ms, list) else ms] * args.passes, "checksum": "11", "library": "x"}
        if side == "managed":
            result.update(allocBytesPerOp=2048, runtime=".NET 10", aot=True, simd={}, cpuSecondsPerPass=0.5)
        else:
            result.update(settings="-F none", cpuSecondsPerPass=0.75)
            if row["spec"]["operation"].startswith("sftp-"):
                result["bytesPerPass"] = 1024 * MIB
        return result, [], None

    def call(self, server, verb):
        self.verbs.append(verb)
        if verb == "serve":
            with open(os.path.join(server.directory, "ssh-connection.json"), "w", encoding="utf-8") as f:
                f.write("{}")
            return json.dumps({"serverVersion": "OpenSSH_10.6p2", "address": "127.0.0.1:1", "cpuset": "0"}), None
        started = [row_id for row_id in dict.fromkeys(self.ran) if row_id.startswith("remote.")]
        remote = [row["id"] for row in self.rows if row.get("ssh")]
        if verb == "check" and self.ends_before in remote and len(started) >= remote.index(self.ends_before):
            return None, ["fatal: out of memory", "openssh_bench: sshd has ended"]
        return "", None

    def run(self, *extra):
        with tempfile.TemporaryDirectory() as directory:
            table = {"natives": {key: {"source": "s", "build": "b"} for key in ("openssh", "png")}, "rows": self.rows}
            table_path, out, summary = (os.path.join(directory, name) for name in ("rows.json", "report.json", "summary.md"))
            with open(table_path, "w", encoding="utf-8") as f:
                json.dump(table, f)
            listed = subprocess.CompletedProcess([], 0, "\n".join(row["id"] for row in self.rows), "")
            module, harness = self.module, self
            stands_in = {
                "commit": lambda: "0" * 40,
                "first_line": lambda command: "cc",
                "host_block": lambda system, cpuinfo: dict(REPORT["host"]),
                "missing_v3_flags": lambda cpuinfo: [],
                "loadavg": lambda: None,
                "load_warning": lambda load: None,
                "build_natives": lambda *_: {"openssh": "openssh", "png": "png"},
                "resolve_corpus": lambda *_: ([], None),
                "run_side": self.side,
            }
            with contextlib.ExitStack() as stack:
                for name, value in stands_in.items():
                    stack.enter_context(mock.patch.object(module, name, value))
                stack.enter_context(mock.patch.object(module.platform, "system", lambda: "Linux"))
                stack.enter_context(mock.patch.object(module.subprocess, "run", lambda *_, **__: listed))
                stack.enter_context(mock.patch.object(module.SshServer, "call", lambda server, verb: harness.call(server, verb)))
                output = stack.enter_context(contextlib.redirect_stdout(io.StringIO()))
                code = module.main(["--managed", "bench", "--out", out, "--summary", summary, "--table", table_path, "--rounds", "2",
                                    "--passes", "1", *extra])
            self.test.assertTrue(os.path.exists(out), output.getvalue())
            with open(out, encoding="utf-8") as f:
                report = json.load(f)
            with open(summary, encoding="utf-8") as f:
                lines = f.read().splitlines()
        return code, report, {row["id"]: row for row in report["rows"]}, lines


class BuildTests(unittest.TestCase):
    def ledger(self, report):
        """(exit code, stderr, whether the kept file is as it was)."""
        with tempfile.TemporaryDirectory() as directory:
            path, kept = os.path.join(directory, "report.json"), os.path.join(directory, "results.jsonl")
            with open(path, "w", encoding="utf-8") as f:
                json.dump(report, f)
            with open(kept, "w", encoding="utf-8", newline="\n") as f:
                f.write('{"runId":"1"}\n')
            proc = subprocess.run([sys.executable, RUN, "ledger", path, kept], capture_output=True, text=True, timeout=60)
            with open(kept, encoding="utf-8") as f:
                return proc.returncode, proc.stderr, f.read() == '{"runId":"1"}\n'

    def test_the_ledger_takes_the_v3_build_alone(self):
        self.assertEqual(self.ledger(REPORT), (0, "", False))
        nameless = {key: value for key, value in REPORT.items() if key != "build"}
        for report, name in (({**REPORT, "build": "default"}, "'default'"), (nameless, "None"), ({**REPORT, "build": "V3"}, "'V3'")):
            with self.subTest(name):
                self.assertEqual(self.ledger(report), (1, f"ledger refused: build {name} is not v3\n", True))

    def test_the_report_and_the_summary_name_the_build(self):
        for extra, build in (((), "v3"), (("--build", "v3"), "v3"), (("--build", "default"), "default")):
            with self.subTest(build, extra=extra):
                code, report, _, lines = Harness(self, [KEYSTROKE], {KEYSTROKE["id"]: (1.0, 2.0)}).run(*extra)
                self.assertEqual((code, report["build"]), (0, build))
                self.assertIn(f"Managed build: {build}", lines)

    def test_another_build_is_refused(self):
        with contextlib.redirect_stderr(io.StringIO()) as err:
            self.assertEqual(load_run_module().main(["--managed", "x", "--out", "y", "--build", "v4"]), 2)
        self.assertIn("--build", err.getvalue())


class RemoteRowReportTests(unittest.TestCase):
    ROWS = [CONNECT, DOWNLOAD, KEYSTROKE]

    def detail(self, lines, row):
        found = [line for line in lines if line.startswith(f"- {row['id']}: ")]
        self.assertEqual(len(found), 1, lines)
        return found[0].partition(": ")[2]

    def test_the_ratio_without_the_connect(self):
        # A connect is 40 ms here and 120 there: (1840 - 40) / (2120 - 120) = 0.9.
        times = {CONNECT["id"]: (400, 1200), DOWNLOAD["id"]: (1840, 2120), KEYSTROKE["id"]: (1, 2)}
        code, _, rows, lines = Harness(self, self.ROWS, times).run()
        self.assertEqual(code, 0)
        self.assertAlmostEqual(rows[DOWNLOAD["id"]]["ratioWithoutConnect"], 0.9)
        self.assertIs(rows[DOWNLOAD["id"]]["missed"], False)
        self.assertIn("without the connect 0.90", self.detail(lines, DOWNLOAD))
        self.assertNotIn("missed", self.detail(lines, DOWNLOAD))
        for row in (CONNECT, KEYSTROKE):
            self.assertNotIn("ratioWithoutConnect", rows[row["id"]])
            self.assertNotIn("without the connect", self.detail(lines, row))

    def test_a_row_that_holds_by_its_connect_alone_has_missed(self):
        # 2240 / 2120 = 1.06 holds, (2240 - 0) / (2120 - 120) = 1.12 does not.
        times = {CONNECT["id"]: (0.001, 1200), DOWNLOAD["id"]: (2240, 2120), KEYSTROKE["id"]: (1, 2)}
        code, _, rows, lines = Harness(self, self.ROWS, times).run()
        row = rows[DOWNLOAD["id"]]
        self.assertEqual((code, row["overBar"], row["missed"]), (0, False, True))
        self.assertIn("without the connect 1.12, over 1.11x: missed", self.detail(lines, DOWNLOAD))

        # Over the bar by its own ratio it has missed too, whatever the connect took.
        times[CONNECT["id"]], times[DOWNLOAD["id"]] = (12000, 1200), (2400, 2120)
        code, _, rows, lines = Harness(self, self.ROWS, times).run()
        row = rows[DOWNLOAD["id"]]
        self.assertLess(row["ratioWithoutConnect"], 1.1111)
        self.assertEqual((code, row["overBar"], row["missed"]), (0, True, True))
        self.assertIn(": missed", self.detail(lines, DOWNLOAD))

    def test_without_a_connect_row_there_is_no_such_ratio(self):
        times = {CONNECT["id"]: (400, 1200), DOWNLOAD["id"]: (1840, 2120)}
        cases = (("not selected", [DOWNLOAD], (), 0), ("failed", [CONNECT, DOWNLOAD], (CONNECT["id"],), 1),
                 ("a transfer shorter than its connect", [CONNECT, DOWNLOAD], (), 0))
        for case, table, failing, expected in cases:
            with self.subTest(case):
                changed = {**times, DOWNLOAD["id"]: (90, 100)} if case.startswith("a transfer") else times
                code, _, rows, lines = Harness(self, table, changed, failing).run()
                self.assertEqual(code, expected)
                row = rows[DOWNLOAD["id"]]
                self.assertEqual((row["error"], row["ratioWithoutConnect"], row["missed"]), (None, None, False))
                self.assertIn("no ratio without the connect", self.detail(lines, DOWNLOAD))

    def test_cpu_allocation_and_rate(self):
        times = {CONNECT["id"]: (400, 1200), DOWNLOAD["id"]: (2000, 4000), KEYSTROKE["id"]: (1, 2)}
        _, report, rows, lines = Harness(self, self.ROWS, times).run()
        row = rows[DOWNLOAD["id"]]
        self.assertEqual(row["cpuSecondsPerPass"], {"managed": 0.5, "native": 0.75})
        self.assertEqual(row["mibPerSecond"], {"managed": 512.0, "native": 256.0})
        self.assertTrue(self.detail(lines, DOWNLOAD).startswith(
            "CPU 0.500 s a pass against 0.750; 2048 bytes allocated a unit; 512 MiB/s against 256; "), lines)
        self.assertIsNone(rows[KEYSTROKE["id"]]["mibPerSecond"])
        self.assertEqual(self.detail(lines, KEYSTROKE), "CPU 0.500 s a pass against 0.750; 2048 bytes allocated a unit")

        kept = load_run_module().ledger_line(report)["rows"][1]
        self.assertEqual([kept[key] for key in ("cpuSecondsPerPass", "mibPerSecond", "ratioWithoutConnect")],
                         [row[key] for key in ("cpuSecondsPerPass", "mibPerSecond", "ratioWithoutConnect")])

    def test_a_spread_over_the_bar_is_said(self):
        for managed, said in (([100, 120], True), ([100, 105], False), ([120, 130], False)):
            with self.subTest(managed):
                harness = Harness(self, [DOWNLOAD], {DOWNLOAD["id"]: (managed, 100)})
                code, _, _, lines = harness.run()
                self.assertEqual(code, 0)
                self.assertEqual("the spread straddles the bar: run it once more" in self.detail(lines, DOWNLOAD), said)

    def test_a_row_without_a_server_gets_no_such_line(self):
        code, _, rows, lines = Harness(self, [PLAIN], {PLAIN["id"]: (1, 2)}).run()
        self.assertEqual(code, 0)
        self.assertFalse([line for line in lines if line.startswith("- ")])
        for key in ("cpuSecondsPerPass", "mibPerSecond", "ratioWithoutConnect", "missed"):
            self.assertNotIn(key, rows[PLAIN["id"]])


class ServerBetweenRowsTests(unittest.TestCase):
    def test_a_server_that_dies_between_two_rows_fails_every_later_row_and_no_other(self):
        rows = [CONNECT, DOWNLOAD, KEYSTROKE, PLAIN]
        times = {row["id"]: (1.0, 2.0) for row in rows}
        harness = Harness(self, rows, times, ends_before=DOWNLOAD["id"])
        code, _, done, _ = harness.run()
        self.assertEqual(code, 1)
        ended = "the SSH server has ended\nfatal: out of memory\nopenssh_bench: sshd has ended"
        self.assertEqual({row_id: row["error"] for row_id, row in done.items()},
                         {CONNECT["id"]: None, DOWNLOAD["id"]: ended, KEYSTROKE["id"]: ended, PLAIN["id"]: None})
        self.assertEqual(set(harness.ran), {CONNECT["id"], PLAIN["id"]})
        self.assertEqual(harness.verbs, ["serve", "check", "stop"])

        # The twin: the same rows at a server that lives.
        harness = Harness(self, rows, times)
        code, _, done, _ = harness.run()
        self.assertEqual((code, [row["error"] for row in done.values()]), (0, [None] * 4))
        self.assertEqual(harness.verbs, ["serve", "check", "check", "stop"])


class RemoteLedgerTests(unittest.TestCase):
    """The numbers of the Remote module's README (Performance) are kept as lines of the ledger, all of one commit."""

    # The rows of the README's table of the wide build. A new row of rows.json has no line before it was measured, and is none of them
    # until the README shows it.
    SHOWN = {
        "remote.connect-ed25519", "remote.connect-mlkem", "remote.keystroke", "remote.channels",
        "remote.rekey-curve25519", "remote.rekey-mlkem", "remote.rekey-nistp256",
        "remote.sftp-download-aes256gcm", "remote.sftp-upload-aes256gcm",
        "remote.sftp-download-chacha20", "remote.sftp-upload-chacha20",
    }

    def test_the_ledger_keeps_a_run_of_every_row_that_the_readme_shows(self):
        expected = self.SHOWN
        kept = {}
        with open(os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "results.jsonl"), encoding="utf-8") as ledger:
            for line in map(json.loads, filter(str.strip, ledger)):
                for row in line["rows"]:
                    if row["id"].startswith("remote."):
                        kept.setdefault(line["commit"], {})[row["id"]] = row
        self.assertGreater(len(expected), 10)
        self.assertTrue(any(expected <= set(rows) for rows in kept.values()), "no commit has a kept number of every row shown")
        for rows in kept.values():
            for name in (name for name in rows if ".sftp-" in name):
                self.assertIn("ratioWithoutConnect", rows[name], name)


class RekeyReferenceTests(unittest.TestCase):
    """The reference's side of a rekey row, over an ssh that is played here: it tells of new keys as ssh -v does."""

    def rekey(self, turns, told):
        """What a row with two timed passes gives, and the commands of its connections."""
        commands = []

        class Played:
            def __init__(self, command):
                commands.append(command)

            def __enter__(self):
                return self

            def __exit__(self, *_):
                pass

            def send(self, data):
                pass

            def read(self, view):
                view[:] = b"x" * len(view)

            def close(self):
                return "debug1: expecting SSH2_MSG_NEWKEYS\r\n" + "debug1: SSH2_MSG_NEWKEYS received\r\n" * told

        module = load_run_module(REFERENCE)
        connection = {"host": "h", "port": 1, "user": "u", "keyFile": "k", "knownHosts": "n", "payload": "p"}
        with mock.patch.object(module, "Dialogue", Played), mock.patch.object(module, "children_seconds", lambda: 0.0):
            try:
                return module.rekey(connection, {"turns": turns, "turnBytes": 10}, 1, 2), commands
            except module.Failure as failure:
                return str(failure), commands

    def test_a_pass_with_fewer_exchanges_than_turns_fails(self):
        # The first exchange of a connection is no rekey.
        result, commands = self.rekey(turns=4, told=5)
        self.assertEqual((len(result["passesMs"]), result["bytesPerPass"]), (2, 40))
        self.assertEqual(["-v" in command for command in commands], [False, True])
        self.assertEqual(self.rekey(turns=4, told=4)[0], "3 key exchanges in a pass of 4 turns")
        self.assertEqual(self.rekey(turns=4, told=1)[0], "0 key exchanges in a pass of 4 turns")


if __name__ == "__main__":
    unittest.main()
