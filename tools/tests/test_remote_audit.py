import contextlib
import hashlib
import importlib.util
import io
import json
import os
import shutil
import socket
import subprocess
import tarfile
import tempfile
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "remote", "audit.py")
FIXTURES = os.path.join(TOOLS, "tests", "fixtures", "remote")
SERVERS = ["openssh-10.6", "dropbear-2026.94"]
PORTS = {"openssh-10.6": 49180, "dropbear-2026.94": 49182}


def load_script():
    spec = importlib.util.spec_from_file_location("remote_audit", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def fixture(name):
    with open(os.path.join(FIXTURES, name), encoding="utf-8") as f:
        return f.read()


def archive_bytes():
    data = b"print('# ssh-audit.py v9.9.9, test')\n"
    buffer = io.BytesIO()
    with tarfile.open(fileobj=buffer, mode="w:gz") as archive:
        info = tarfile.TarInfo("pkg-9.9.9/entry.py")
        info.size = len(data)
        archive.addfile(info, io.BytesIO(data))
    return buffer.getvalue()


BINARY = b"\x7fELF terrapin stand-in"
ARCHIVE = archive_bytes()


class AuditTest(unittest.TestCase):
    def setUp(self):
        self.audit = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)
        self.tools_dir = os.path.join(self.directory, "tools")
        self.calls = []
        self.downloads = []
        self.outputs = {}
        self.audit.run = self.fake_run
        self.audit.pause = lambda seconds: None

    def fake_run(self, command, seconds, **options):
        self.calls.append(list(command))
        for marker, answer in self.outputs.items():
            if marker in command:
                return subprocess.CompletedProcess(command, answer[0], answer[1], "")
        raise AssertionError(f"unexpected command {command}")

    def main(self, *arguments):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = self.audit.main(list(arguments))
        return code, output.getvalue()


class ToolsTests(AuditTest):
    def setUp(self):
        super().setUp()
        self.pins = [
            {
                "name": "ssh-audit",
                "version": "9.9.9",
                "kind": "archive",
                "url": "https://example.test/ssh-audit.tar.gz",
                "sha256": hashlib.sha256(ARCHIVE).hexdigest(),
                "file": "ssh-audit-9.9.9.tar.gz",
                "entry": "pkg-9.9.9/entry.py",
            },
            {
                "name": "terrapin-scanner",
                "version": "8.8.8",
                "kind": "binary",
                "url": "https://example.test/terrapin",
                "sha256": hashlib.sha256(BINARY).hexdigest(),
                "file": "terrapin",
            },
        ]
        self.audit.load_tools = lambda: self.pins
        self.payloads = {"https://example.test/ssh-audit.tar.gz": ARCHIVE, "https://example.test/terrapin": BINARY}
        self.audit.download = self.download
        self.outputs = {
            "-h": (0, "usage: entry.py [-h]\n\n# ssh-audit.py v9.9.9, test\n"),
            "-version": (0, "Terrapin Vulnerability Scanner v8.8.8\n"),
        }

    def download(self, url, seconds):
        self.downloads.append(url)
        payload = self.payloads[url]
        if isinstance(payload, Exception):
            raise payload
        return payload

    def test_a_wrong_hash_runs_nothing(self):
        self.payloads["https://example.test/terrapin"] = b"something else"
        code, output = self.main("tools", "--dir", self.tools_dir)
        self.assertEqual(1, code)
        self.assertIn("terrapin-scanner", output)
        self.assertIn("SHA-256", output)
        self.assertEqual([], self.calls)
        self.assertFalse(os.path.exists(os.path.join(self.tools_dir, "terrapin")))

    def test_a_present_tool_is_not_downloaded(self):
        os.makedirs(self.tools_dir)
        with open(os.path.join(self.tools_dir, "terrapin"), "wb") as f:
            f.write(BINARY)
        code, output = self.main("tools", "--dir", self.tools_dir)
        self.assertEqual(0, code, output)
        self.assertEqual(["https://example.test/ssh-audit.tar.gz"], self.downloads)
        self.assertEqual(1, len([c for c in self.calls if "-h" in c]))
        self.assertEqual(1, len([c for c in self.calls if "-version" in c]))
        self.assertIn("# ssh-audit.py v9.9.9, test", output.splitlines())
        self.assertIn("Terrapin Vulnerability Scanner v8.8.8", output.splitlines())
        entry = os.path.join(self.tools_dir, "ssh-audit", "pkg-9.9.9", "entry.py")
        self.assertTrue(os.path.isfile(entry))
        archive_run = next(c for c in self.calls if "-h" in c)
        self.assertEqual(entry, archive_run[1])
        self.assertEqual([os.path.join(self.tools_dir, "terrapin"), "-version"], next(c for c in self.calls if "-version" in c))

    def test_a_failing_download_is_tried_three_times(self):
        self.payloads["https://example.test/ssh-audit.tar.gz"] = OSError("connection reset")
        code, output = self.main("tools", "--dir", self.tools_dir)
        self.assertEqual(1, code)
        self.assertEqual(3, self.downloads.count("https://example.test/ssh-audit.tar.gz"))
        self.assertIn("ssh-audit", output)
        self.assertIn("connection reset", output)
        self.assertEqual([], self.calls)


class OffersTests(AuditTest):
    def setUp(self):
        super().setUp()
        self.servers_file = os.path.join(self.directory, "servers.json")
        with open(self.servers_file, "w", encoding="utf-8") as f:
            json.dump([{"id": server_id, "host": "127.0.0.1", "port": PORTS[server_id]} for server_id in SERVERS], f)
        self.record = os.path.join(self.directory, "offers.json")
        self.audit.RECORD = self.record
        self.scanned = os.path.join(self.directory, "scanned.json")
        self.answers = {
            (server_id, tool): fixture(f"{tool}-{server_id}.json")
            for server_id in SERVERS
            for tool in ("ssh-audit", "terrapin-scanner")
        }

    def fake_run(self, command, seconds, **options):
        self.calls.append(list(command))
        if "-j" in command:
            port = int(command[command.index("-p") + 1])
            tool = "ssh-audit"
        else:
            port = int(command[command.index("-connect") + 1].rsplit(":", 1)[1])
            tool = "terrapin-scanner"
        server_id = next(s for s, p in PORTS.items() if p == port)
        return subprocess.CompletedProcess(command, 3 if tool == "ssh-audit" else 0, self.answers[(server_id, tool)], "")

    def offers(self, *extra):
        return self.main("offers", "--servers", self.servers_file, "--tools", self.directory, "--scanned", self.scanned, *extra)

    def expected(self):
        expected = {}
        for server_id in SERVERS:
            audit = json.loads(fixture(f"ssh-audit-{server_id}.json"))
            terrapin = json.loads(fixture(f"terrapin-scanner-{server_id}.json"))
            expected[server_id] = {
                "identification": audit["banner"]["raw"],
                "kex": [a["algorithm"] for a in audit["kex"]],
                "hostKeys": [a["algorithm"] for a in audit["key"]],
                "ciphers": [a["algorithm"] for a in audit["enc"]],
                "macs": [a["algorithm"] for a in audit["mac"]],
                "strictKex": terrapin["SupportsStrictKex"],
            }
        return expected

    def read(self, path):
        with open(path, encoding="utf-8") as f:
            return f.read()

    def assert_scanned(self):
        scanned = json.loads(self.read(self.scanned))
        self.assertEqual(self.expected(), scanned)
        self.assertEqual(list(SERVERS), list(scanned))
        for server_id in SERVERS:
            for tool in ("ssh-audit", "terrapin-scanner"):
                self.assertEqual(self.answers[(server_id, tool)], self.read(f"{self.scanned}.{server_id}.{tool}.txt"))

    def test_offers_compare_with_the_record(self):
        expected = self.expected()
        self.assertEqual("chacha20-poly1305@openssh.com", expected["openssh-10.6"]["ciphers"][0])

        with self.subTest("equal record"):
            with open(self.record, "w", encoding="utf-8") as f:
                json.dump(expected, f)
            before = self.read(self.record)
            code, output = self.offers()
            self.assertEqual(0, code, output)
            self.assert_scanned()
            self.assertEqual(before, self.read(self.record))
            audit_run = next(c for c in self.calls if "-j" in c)
            self.assertIn("--skip-rate-test", audit_run)
            self.assertEqual(["127.0.0.1"], audit_run[-1:])

        with self.subTest("one cipher missing from the record"):
            changed = json.loads(json.dumps(expected))
            changed["dropbear-2026.94"]["ciphers"].remove("aes128-ctr")
            with open(self.record, "w", encoding="utf-8") as f:
                json.dump(changed, f)
            before = self.read(self.record)
            code, output = self.offers()
            self.assertEqual(1, code)
            self.assertIn("dropbear-2026.94: ciphers", output)
            self.assertNotIn("openssh-10.6:", output)
            self.assert_scanned()
            self.assertEqual(before, self.read(self.record))

        with self.subTest("no record"):
            os.remove(self.record)
            code, output = self.offers()
            self.assertEqual(1, code)
            self.assertIn("missing", output)
            self.assert_scanned()
            self.assertFalse(os.path.exists(self.record))

        with self.subTest("--write replaces the record"):
            code, output = self.offers("--write")
            self.assertEqual(0, code, output)
            self.assertEqual(self.read(self.scanned), self.read(self.record))

    def test_unparsable_output_keeps_the_raw_file(self):
        self.answers[("dropbear-2026.94", "terrapin-scanner")] = "panic: runtime error\n"
        code, output = self.offers()
        self.assertEqual(1, code)
        self.assertIn("dropbear-2026.94", output)
        self.assertIn("terrapin-scanner", output)
        self.assertEqual("panic: runtime error\n", self.read(f"{self.scanned}.dropbear-2026.94.terrapin-scanner.txt"))

    def test_standard_error_and_a_timeout_reach_the_raw_file(self):
        answer = self.fake_run

        def failing(command, seconds, **options):
            if "-connect" in command and command[command.index("-connect") + 1].endswith(f":{PORTS['dropbear-2026.94']}"):
                return subprocess.CompletedProcess(command, 1, "", "dial tcp: connection refused\n")
            if "-j" in command and int(command[command.index("-p") + 1]) == PORTS["openssh-10.6"]:
                raise subprocess.TimeoutExpired(command, seconds, output="partial report", stderr="still waiting")
            return answer(command, seconds, **options)

        self.audit.run = failing
        code, output = self.offers()
        self.assertEqual(1, code)
        self.assertIn("connection refused", self.read(f"{self.scanned}.dropbear-2026.94.terrapin-scanner.txt"))
        raw = self.read(f"{self.scanned}.openssh-10.6.ssh-audit.txt")
        self.assertIn("partial report", raw)
        self.assertIn("still waiting", raw)

    def test_scanned_never_names_the_record(self):
        with open(self.record, "w", encoding="utf-8") as f:
            f.write("{}")
        code, output = self.main("offers", "--servers", self.servers_file, "--tools", self.directory, "--scanned", self.record)
        self.assertEqual(2, code)
        self.assertIn("--write", output)
        self.assertEqual("{}", self.read(self.record))
        self.assertEqual([], self.calls)


def client_offer():
    audit = json.loads(fixture("ssh-audit-client.json"))
    lists = {
        "kex": [a["algorithm"] for a in audit["kex"]],
        "hostKeys": [a["algorithm"] for a in audit["key"]],
        "ciphers": [a["algorithm"] for a in audit["enc"]],
        "macs": [a["algorithm"] for a in audit["mac"]],
    }
    return audit["banner"]["raw"], lists


class NeverOfferedTests(unittest.TestCase):
    def setUp(self):
        self.audit = load_script()

    def test_the_stand_in_offer_is_clean(self):
        identification, lists = client_offer()
        self.assertEqual([], self.audit.never_offered(identification, lists))

    def test_each_forbidden_name_is_reported(self):
        cases = [
            ("ciphers", "none"),
            ("macs", "none"),
            ("ciphers", "aes128-cbc"),
            ("ciphers", "arcfour256"),
            ("ciphers", "3des-cbc"),
            ("hostKeys", "ssh-dss"),
            ("hostKeys", "ssh-dss-cert-v01@openssh.com"),
            ("hostKeys", "ssh-dss-cert-v00@openssh.com"),
            ("ciphers", "rijndael-cbc@lysator.liu.se"),
            ("ciphers", "des-cbc@ssh.com"),
            ("macs", "hmac-md5"),
            ("macs", "hmac-md5-etm@openssh.com"),
            ("kex", "gss-group14-sha256-toWM5Slw5Ew8Mqkay+al2g=="),
        ]
        for list_name, name in cases:
            with self.subTest(name=name):
                identification, lists = client_offer()
                lists[list_name].append(name)
                found = self.audit.never_offered(identification, lists)
                self.assertEqual(1, len(found), found)
                self.assertIn(list_name, found[0])
                self.assertIn(name, found[0])
        with self.subTest(name="SSH-1.99-old"):
            _, lists = client_offer()
            found = self.audit.never_offered("SSH-1.99-old", lists)
            self.assertEqual(1, len(found), found)
            self.assertIn("1.99", found[0])

    def test_names_that_only_look_alike_are_not_reported(self):
        identification, lists = client_offer()
        lists["ciphers"].append("aes128-ctr")
        lists["macs"].append("hmac-sha2-256")
        lists["kex"].append("mlkem768x25519-sha256")
        self.assertEqual([], self.audit.never_offered(identification, lists))


class TerrapinTests(unittest.TestCase):
    def test_a_vulnerable_report_is_bad(self):
        audit = load_script()
        report = json.loads(fixture("terrapin-scanner-client.json"))
        self.assertTrue(audit.terrapin_good(report))
        vulnerable = dict(report, SupportsStrictKex=False, Vulnerable=True)
        self.assertFalse(audit.terrapin_good(vulnerable))
        self.assertFalse(audit.terrapin_good({}))


class FakeListener:
    """A started tool: it listens on the port its command names until wait or stop, then answers its output."""

    def __init__(self, test, tool, port, behaviour):
        self.test, self.tool, self.port, self.behaviour = test, tool, port, behaviour
        self.stopped = False
        self.socket = None
        if behaviour != "exits":
            self.socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            self.socket.bind(("127.0.0.1", port))
            self.socket.listen()
            test.addCleanup(self.close)

    def close(self):
        if self.socket is not None:
            self.socket.close()
            self.socket = None

    def alive(self):
        return self.behaviour != "exits" and not self.stopped

    def wait(self, seconds):
        self.test.waits.append((self.tool, seconds))
        if self.behaviour == "silent":
            raise TimeoutError(f"{self.tool} still running after {seconds} s")
        self.close()
        return 0, self.test.reports[self.tool], ""

    def stop(self):
        self.stopped = True
        self.close()


class ClientTests(AuditTest):
    def setUp(self):
        super().setUp()
        self.reports = {
            "ssh-audit": fixture("ssh-audit-client.json"),
            "terrapin-scanner": fixture("terrapin-scanner-client.json"),
        }
        self.behaviours = {"ssh-audit": "answers", "terrapin-scanner": "answers"}
        self.handles = []
        self.waits = []
        self.ports = {}
        self.report = os.path.join(self.directory, "client-audit.json")
        self.audit.start = self.fake_start

    def fake_start(self, command):
        if "-c" in command:
            tool, port = "ssh-audit", int(command[command.index("-p") + 1])
            self.assertIn("-j", command)
        else:
            tool, port = "terrapin-scanner", int(command[command.index("-listen") + 1].rsplit(":", 1)[1])
            self.assertIn("-json", command)
        self.ports[tool] = port
        handle = FakeListener(self, tool, port, self.behaviours[tool])
        self.handles.append(handle)
        return handle

    def fake_run(self, command, seconds, **options):
        self.calls.append(list(command))
        return subprocess.CompletedProcess(command, 255, "", "Connection closed by 127.0.0.1")

    def client(self):
        return self.main("client", "--tools", self.directory, "--report", self.report, "--", "ssh", "-p", "{port}", "127.0.0.1")

    def test_both_tools_are_run_and_the_client_exit_is_ignored(self):
        code, output = self.client()

        self.assertEqual(0, code, output)
        self.assertEqual(["ssh-audit", "terrapin-scanner"], [handle.tool for handle in self.handles])
        self.assertEqual(
            [["ssh", "-p", str(self.ports[tool]), "127.0.0.1"] for tool in ("ssh-audit", "terrapin-scanner")],
            self.calls,
        )
        self.assertNotEqual(self.ports["ssh-audit"], 0)
        with open(self.report, encoding="utf-8") as f:
            self.assertEqual(self.reports, json.load(f))

    def test_plumbing_failures_name_the_tool(self):
        with self.subTest("no client reaches the listener"):
            self.audit.REPORT_SECONDS = 0.5
            self.behaviours["terrapin-scanner"] = "silent"
            code, output = self.client()
            self.assertEqual(1, code)
            self.assertIn("terrapin-scanner", output)
            self.assertIn("no client", output)
            self.assertIn(("terrapin-scanner", 0.5), self.waits)
            self.assertTrue(self.handles[-1].stopped)

        with self.subTest("a tool that exits before it listens"):
            self.behaviours = {"ssh-audit": "exits", "terrapin-scanner": "answers"}
            self.calls.clear()
            code, output = self.client()
            self.assertEqual(1, code)
            self.assertIn("ssh-audit", output)
            self.assertIn("before it listened", output)
            self.assertNotIn(["ssh", "-p", str(self.ports["ssh-audit"]), "127.0.0.1"], self.calls)

        with self.subTest("output that is not the expected JSON"):
            self.behaviours = {"ssh-audit": "answers", "terrapin-scanner": "answers"}
            self.reports["ssh-audit"] = "Traceback (most recent call last):\n"
            code, output = self.client()
            self.assertEqual(1, code)
            self.assertIn("ssh-audit", output)
            self.assertIn("JSON", output)

        with self.subTest("a report with an empty algorithm list"):
            audit = json.loads(fixture("ssh-audit-client.json"))
            audit["enc"] = []
            self.reports["ssh-audit"] = json.dumps(audit)
            code, output = self.client()
            self.assertEqual(1, code)
            self.assertIn("ssh-audit", output)
            self.assertIn("enc", output)

    def test_a_bad_verdict_names_what_was_found(self):
        with self.subTest("a forbidden cipher"):
            audit = json.loads(self.reports["ssh-audit"])
            audit["enc"].append({"algorithm": "aes128-cbc", "notes": {}})
            self.reports["ssh-audit"] = json.dumps(audit)
            code, output = self.client()
            self.assertEqual(1, code)
            self.assertIn("ssh-audit", output)
            self.assertIn("aes128-cbc", output)

        with self.subTest("a Terrapin-vulnerable client"):
            self.reports["ssh-audit"] = fixture("ssh-audit-client.json")
            terrapin = json.loads(self.reports["terrapin-scanner"])
            terrapin.update(SupportsStrictKex=False, Vulnerable=True)
            self.reports["terrapin-scanner"] = json.dumps(terrapin)
            code, output = self.client()
            self.assertEqual(1, code)
            self.assertIn("terrapin-scanner", output)
            self.assertIn("vulnerable", output)


if __name__ == "__main__":
    unittest.main()
