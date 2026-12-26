"""tools/benchmarks/openssh_bench.py beside scripts that stand for OpenSSH's programs and note their arguments.

The file starts at most 40 programs, at most five at once, and each of them under a timeout(1) of 20 s or less.
"""
import contextlib
import hashlib
import importlib.util
import io
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import tarfile
import tempfile
import textwrap
import time
import unittest
import warnings
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TOOL = os.path.join(ROOT, "tools", "benchmarks", "openssh_bench.py")
VERSION = "OpenSSH_10.6p2, OpenSSL 3.0.13 30 Jan 2024"
PAYLOAD = bytes(range(256)) * 4096
CURVE, MLKEM = "curve25519-sha256", "mlkem768x25519-sha256"
AES, CHACHA = "aes256-gcm@openssh.com", "chacha20-poly1305@openssh.com"

# Every program of OpenSSH in one script, which goes by the name it is started with.
STUB = textwrap.dedent(
    '''\
    #!/usr/bin/env python3
    import json, os, re, shutil, socket, subprocess, sys, time
    HOME = "%s"
    name, args = os.path.basename(sys.argv[0]), sys.argv[1:]
    with open(os.path.join(HOME, "calls.jsonl"), "a") as log:
        agent = [key for key in os.environ if key.startswith("SSH_")]
        log.write(json.dumps({"name": name, "args": args, "pid": os.getpid(), "agent": agent}) + "\\n")
    with open(os.path.join(HOME, "config.json")) as f:
        behaviour = json.load(f).get(name, {})

    def option(key):
        return next(arg.partition("=")[2] for arg in args if arg.startswith(key + "="))

    if behaviour.get("hang"):
        child = subprocess.Popen(["sleep", "20"])
        with open(os.path.join(HOME, "child"), "w") as f:
            f.write(str(child.pid))
        time.sleep(20)
    if "exit" in behaviour:
        print(behaviour["stderr"], file=sys.stderr)
        sys.exit(behaviour["exit"])
    if name == "ssh-keygen":
        path = args[args.index("-f") + 1]
        with open(path, "w") as f:
            f.write("private")
        with open(path + ".pub", "w") as f:
            f.write("ssh-ed25519 KEYOF" + os.path.basename(path) + " somebody@somewhere\\n")
    elif name == "sshd":
        with open(args[args.index("-f") + 1]) as f:
            port = int(re.search(r"^Port (\\d+)$", f.read(), re.M).group(1))
        print("Server listening", file=sys.stderr, flush=True)
        with socket.create_server(("127.0.0.1", port)) as server:
            server.settimeout(20)
            while True:
                server.accept()[0].close()
    elif name == "sftp":
        if "-b" in args:
            with open(args[args.index("-b") + 1]) as f:
                verb, source, target = f.read().split()
            assert verb == "put"
        else:
            source, target = args[-2].split(":", 1)[1], args[-1]
        shutil.copyfile(source, target)
        if behaviour.get("corrupt"):
            with open(target, "r+b") as f:
                f.write(b"?")
    elif args == ["-V"]:
        print("%s", file=sys.stderr)
    elif "-M" in args:
        open(args[args.index("-S") + 1], "w").close()
        time.sleep(20)
    elif "-v" in args and args[-1] == "true":
        for line in ("kex: algorithm: " + option("KexAlgorithms"), "kex: host key algorithm: " + option("HostKeyAlgorithms"),
                     "kex: server->client cipher: " + option("Ciphers") + " MAC: <implicit> compression: none",
                     "kex: client->server cipher: " + option("Ciphers") + " MAC: <implicit> compression: none"):
            print("debug1: " + line, end="\\r\\n", file=sys.stderr)
    elif args[-1] != "true":
        command = args[-1]
        sizes = [int(size) for size in re.findall(r"head -c (\\d+)", command)]
        output = sys.stdout.buffer
        if command.startswith("stty "):
            output.write(b"ready\\r\\n")
            output.flush()
            for number in range(sizes[0]):
                byte = sys.stdin.buffer.read(1)
                output.write(b"?" if number == behaviour.get("wrongByte") else byte)
                output.flush()
        else:
            with open(re.search(r"head -c \\d+ ([^;]+)", command).group(1), "rb") as f:
                content = f.read(sizes[0])
            if command.startswith("while read "):
                def tell():
                    if "-v" in args:
                        print("debug1: SSH2_MSG_NEWKEYS received", end="\\r\\n", file=sys.stderr, flush=True)
                tell()
                turns = 0
                while sys.stdin.buffer.readline():
                    output.write(content)
                    output.flush()
                    turns += 1
                    if turns != behaviour.get("keepsKeysIn"):
                        tell()
            else:
                output.write(content)
    '''
)


def forced(kex=CURVE, cipher=AES):
    return [
        "-F", "none", "-o", "BatchMode=yes", "-o", "IdentitiesOnly=yes", "-o", "GlobalKnownHostsFile=/dev/null",
        "-o", "StrictHostKeyChecking=yes", "-o", "PreferredAuthentications=publickey", "-o", "HostKeyAlgorithms=ssh-ed25519",
        "-o", f"KexAlgorithms={kex}", "-o", f"Ciphers={cipher}", "-o", "WarnWeakCrypto=no",
    ]


def digest(data):
    return hashlib.sha256(data).hexdigest()


def is_running(pid):
    try:
        with open(f"/proc/{pid}/stat", encoding="utf-8") as f:
            return f.read().rpartition(")")[2].split()[0] != "Z"
    except FileNotFoundError:
        return False


@unittest.skipUnless(os.path.isdir("/proc/self"), "needs Linux")
class OpenSshBenchTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.shared = self.folder("shared")
        self.server = self.folder("server")
        self.scratch = self.folder("scratch")
        self.payload = os.path.join(self.scratch, "payload")
        with open(self.payload, "wb") as f:
            f.write(PAYLOAD)
        self.configure({})
        self.tool = self.copy(os.path.join(self.folder("tools", "benchmarks"), "openssh_bench.py"))
        for directory, names in (("bin", ("ssh", "sftp", "ssh-keygen")), ("sbin", ("sshd",))):
            for name in names:
                path = os.path.join(self.folder("tools", "benchmarks", "openssh_bench.py.d", "openssh", directory), name)
                self.write(path, STUB % (self.dir, VERSION))
                os.chmod(path, 0o755)

    def folder(self, *names):
        path = os.path.join(self.dir, *names)
        os.makedirs(path, exist_ok=True)
        return path

    def copy(self, path):
        """The tool with the constants of a test: nothing leaves the test's folder and nothing runs for long."""
        with open(TOOL, encoding="utf-8") as f:
            text = f.read()
        constants = {
            "BASE": f"file://{self.dir}",
            "SHARED_MEMORY": self.shared,
            "PAYLOAD_BYTES": 1 << 20,
            "PROGRAM_LIMIT": 20,
            "SERVER_LIMIT": 20,
            "BUILD_LIMITS": {"curl": 20, "configure": 20, "make": 20, "install": 20},
        }
        for name, value in constants.items():
            text, count = re.subn(rf"^{name} = .*$", lambda _: f"{name} = {value!r}", text, flags=re.M)
            self.assertEqual(count, 1, name)
        self.write(path, text)
        return path

    @staticmethod
    def write(path, text):
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)

    def configure(self, config):
        self.write(os.path.join(self.dir, "config.json"), json.dumps(config))

    def load(self):
        spec = importlib.util.spec_from_file_location("openssh_bench_under_test", self.tool)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module

    def call(self, *args, module=None):
        """(exit code, stdout, stderr) of the tool's main in this process."""
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err), warnings.catch_warnings():
            # The server outlives serve by design, and Python says so when it drops the process.
            warnings.simplefilter("ignore", ResourceWarning)
            code = (module or self.load()).main(list(args))
        return code, out.getvalue(), err.getvalue()

    def calls(self, name=None):
        path = os.path.join(self.dir, "calls.jsonl")
        if not os.path.exists(path):
            return []
        with open(path, encoding="utf-8") as f:
            calls = [json.loads(line) for line in f]
        return [call for call in calls if name is None or call["name"] == name]

    def connection(self):
        path = os.path.join(self.server, "ssh-connection.json")
        self.write(path, json.dumps({
            "host": "127.0.0.1", "port": 40022, "user": "bench", "keyFile": "/keys/user", "knownHosts": "/keys/known_hosts",
            "payload": self.payload, "payloadSha256": digest(PAYLOAD), "scratch": self.scratch, "library": VERSION,
        }))
        return path

    def operation(self, name, options, warmup=0, passes=1, module=None):
        return self.call(name, "--warmup", str(warmup), "--passes", str(passes), "--options", json.dumps(options),
                         self.connection(), module=module)

    def result(self, name, options, warmup=0, passes=1):
        """What a run that has to succeed prints; it leaves nothing but the payload behind."""
        code, out, err = self.operation(name, options, warmup, passes)
        self.assertEqual((code, err), (0, ""))
        value = json.loads(out)
        self.assertEqual(list(value), ["row", "side", "library", "passesMs", "checksum", "settings", "cpuSecondsPerPass",
                                       "bytesPerPass"])
        # The programs here are Python scripts, whose start alone takes more than the clock's tick, and none takes a second.
        self.assertTrue(0 < value["cpuSecondsPerPass"] < 5, value)
        self.assertEqual((value["row"], value["side"], value["library"]), (f"openssh.{name}", "native", VERSION))
        self.assertEqual(len(value["passesMs"]), passes)
        self.assertTrue(all(ms > 0 for ms in value["passesMs"]), value)
        self.assertEqual(os.listdir(self.scratch), ["payload"])
        return value

    @staticmethod
    def client(*extra, kex=CURVE, cipher=AES, level=("-o", "LogLevel=ERROR"), port="-p"):
        return [*forced(kex, cipher), "-i", "/keys/user", "-o", "UserKnownHostsFile=/keys/known_hosts", *level, port, "40022",
                *extra]

    # The operations

    def test_connect(self):
        with mock.patch.dict(os.environ, {"SSH_AUTH_SOCK": "/an/agent"}):
            value = self.result("connect", {"kex": MLKEM, "connections": 2}, warmup=1)

        once = self.client("bench@127.0.0.1", "true", kex=MLKEM)
        verbose = self.client("bench@127.0.0.1", "true", kex=MLKEM, level=("-v",))
        self.assertEqual([call["args"] for call in self.calls("ssh")], [once] * 4 + [verbose])
        self.assertEqual([call["agent"] for call in self.calls()], [[]] * 5)
        names = f"{MLKEM}\nssh-ed25519\n{AES}\n{AES}\n"
        self.assertEqual(value["checksum"], digest(names.encode())[:16])
        self.assertEqual(value["settings"], " ".join(forced(kex=MLKEM)))

    def test_sftp(self):
        value = self.result("sftp-download", {"cipher": CHACHA}, warmup=1)
        self.assertEqual(value["checksum"], digest(PAYLOAD)[:16])
        self.assertEqual(value["settings"], " ".join(forced(cipher=CHACHA)))
        self.assertEqual(value["bytesPerPass"], len(PAYLOAD))
        common = ["-q", *self.client(cipher=CHACHA, port="-P")]
        self.assertEqual(
            [call["args"] for call in self.calls("sftp")],
            [[*common, f"bench@127.0.0.1:{self.payload}", os.path.join(self.scratch, f"native-{n}")] for n in range(2)],
        )

        value = self.result("sftp-upload", {"cipher": AES})
        self.assertEqual(value["checksum"], digest(PAYLOAD)[:16])
        batch = os.path.join(self.scratch, "native-batch")
        self.assertEqual(self.calls("sftp")[-1]["args"], ["-q", *self.client("-b", batch, "bench@127.0.0.1", port="-P")])

        self.configure({"sftp": {"corrupt": True}})
        code, out, err = self.operation("sftp-upload", {})
        self.assertEqual((code, out, err), (1, "", "openssh_bench: the file that arrived is not the payload\n"))

    def test_keystroke(self):
        value = self.result("keystroke", {"roundTrips": 30}, warmup=1, passes=2)
        self.assertEqual(value["checksum"], digest(b"abcdefghijklmnopqrstuvwxyzabcd")[:16])
        command = "stty -icanon; echo ready; exec head -c 90 >/dev/null"
        extra = ("-tt", "-o", "ObscureKeystrokeTiming=no", "bench@127.0.0.1", command)
        self.assertEqual([call["args"] for call in self.calls("ssh")], [self.client(*extra)])
        self.assertEqual(value["settings"], " ".join(["-tt", "-o", "ObscureKeystrokeTiming=no", *forced()]))

        self.configure({"ssh": {"wrongByte": 3}})
        code, out, err = self.operation("keystroke", {"roundTrips": 30})
        self.assertEqual((code, out, err), (1, "", "openssh_bench: byte 3 came back as another one\n"))

    def test_channels(self):
        value = self.result("channels", {"channels": 4, "bytes": 1000})
        self.assertEqual(value["checksum"], digest(PAYLOAD[:1000] * 4)[:16])
        self.assertEqual(value["bytesPerPass"], 4000)
        control = os.path.join(self.scratch, "native-master")
        master, *clients = self.calls("ssh")
        self.assertEqual(master["args"], self.client("-M", "-N", "-S", control, "bench@127.0.0.1"))
        command = f"head -c 1000 {self.payload}"
        self.assertEqual([call["args"] for call in clients], [self.client("-S", control, "bench@127.0.0.1", command)] * 4)
        self.assertFalse(is_running(master["pid"]))

    def test_rekey(self):
        value = self.result("rekey", {"kex": CURVE, "turns": 3, "turnBytes": 5000}, warmup=1)
        self.assertEqual(value["checksum"], digest(PAYLOAD[:5000])[:16])
        command = f"while read -r _; do head -c 5000 {self.payload}; done"
        limited = ("-o", "RekeyLimit=1M", "bench@127.0.0.1", command)
        self.assertEqual([call["args"] for call in self.calls("ssh")],
                         [self.client(*limited), self.client(*limited, level=("-v",))])
        self.assertEqual(value["settings"], " ".join(["-o", "RekeyLimit=1M", *forced()]))
        self.assertEqual(value["bytesPerPass"], 15000)

        self.configure({"ssh": {"keepsKeysIn": 2}})
        code, out, err = self.operation("rekey", {"kex": CURVE, "turns": 3, "turnBytes": 5000})
        self.assertEqual((code, out), (1, ""))
        self.assertEqual(err, "openssh_bench: 2 key exchanges in a pass of 3 turns\n")

    def test_a_program_that_fails(self):
        self.configure({"ssh": {"exit": 255, "stderr": "connection refused"}})
        code, out, err = self.operation("rekey", {"turns": 1, "turnBytes": 10})
        self.assertEqual((code, out, err), (1, "", "connection refused\nopenssh_bench: ssh exited 255\n"))
        code, out, err = self.operation("connect", {"connections": 1})
        self.assertEqual((code, out, err), (1, "", "connection refused\nopenssh_bench: ssh exited 255\n"))

    def test_a_program_that_hangs_is_ended_with_all_it_started(self):
        self.configure({"ssh": {"hang": True}})
        module = self.load()
        module.PROGRAM_LIMIT = 1
        code, out, err = self.operation("connect", {"connections": 1}, module=module)
        self.assertEqual((code, out, err), (1, "", "openssh_bench: ssh did not end within 1 s\n"))
        self.assertNothingRuns()

    def test_a_terminated_process_ends_its_program(self):
        self.configure({"ssh": {"hang": True}})
        command = [sys.executable, self.tool, "connect", "--warmup", "0", "--passes", "1", "--options", '{"connections":1}',
                   self.connection()]
        with subprocess.Popen(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as process:
            try:
                for _ in range(100):
                    if os.path.exists(os.path.join(self.dir, "child")):
                        break
                    time.sleep(0.1)
                process.send_signal(signal.SIGTERM)
                self.assertEqual(process.wait(10), 128 + signal.SIGTERM)
            finally:
                process.kill()
        self.assertNothingRuns()

    def assertNothingRuns(self):
        with open(os.path.join(self.dir, "child"), encoding="utf-8") as f:
            pids = [f.read(), *(call["pid"] for call in self.calls())]
        for _ in range(50):
            running = [pid for pid in pids if is_running(pid)]
            if not running:
                return
            time.sleep(0.1)
        self.fail(f"still running: {running}")

    def test_options_and_arguments(self):
        for name, options, missing in (("connect", {}, "connections"), ("connect", {"connections": True}, "connections"),
                                       ("keystroke", {"roundTrips": 0}, "roundTrips"), ("channels", {"channels": 4}, "bytes"),
                                       ("rekey", {"turnBytes": 1}, "turns")):
            with self.subTest(name, options=options):
                code, _, err = self.operation(name, options)
                self.assertEqual((code, err), (1, f"openssh_bench: option {missing} must be a positive integer\n"))
        for args in ((), ("fetch",), ("serve",), ("connect", "file"),
                     ("connect", "--warmup", "-1", "--passes", "1", "--options", "{}", "file"),
                     ("connect", "--warmup", "0", "--passes", "0", "--options", "{}", "file"),
                     ("connect", "--warmup", "0", "--passes", "1", "--options", "[]", "file")):
            with self.subTest(args), self.assertRaises(SystemExit) as raised:
                self.call(*args)
            self.assertEqual(raised.exception.code, 2)
        self.assertEqual(self.calls(), [])

    def test_the_number_of_programs_has_an_end(self):
        module = self.load()
        module.started = module.MOST_PROGRAMS
        code, _, err = self.operation("connect", {"connections": 1}, module=module)
        self.assertEqual((code, err), (1, "openssh_bench: more than 1000 programs\n"))
        self.assertEqual(self.calls(), [])

    # The server

    def test_serve_and_stop(self):
        module = self.load()
        self.addCleanup(module.stop, self.server)
        code, out, err = self.call("serve", self.server, module=module)
        self.assertEqual((code, err), (0, ""))
        printed = json.loads(out)
        self.assertEqual(list(printed), ["serverVersion", "address", "cpuset"])
        self.assertEqual(printed["serverVersion"], VERSION)
        self.assertEqual(printed["cpuset"], module.cpu_list(module.server_cpus(os.sched_getaffinity(0))))

        path = os.path.join(self.server, "ssh-connection.json")
        self.assertEqual(os.stat(path).st_mode & 0o777, 0o600)
        with open(path, encoding="utf-8") as f:
            connection = json.load(f)
        self.assertEqual(list(connection), ["host", "port", "user", "keyFile", "knownHosts", "payload", "payloadSha256",
                                            "scratch", "library"])
        port, scratch = connection["port"], connection["scratch"]
        self.assertEqual(printed["address"], f"127.0.0.1:{port}")
        self.assertEqual(os.path.dirname(scratch), self.shared)
        self.assertTrue(os.path.basename(scratch).startswith("darkraise-openssh-"), scratch)
        with open(connection["payload"], "rb") as f:
            payload = f.read()
        self.assertEqual((len(payload), digest(payload)), (1 << 20, connection["payloadSha256"]))
        with open(connection["knownHosts"], encoding="utf-8") as f:
            self.assertEqual(f.read(), f"[127.0.0.1]:{port} ssh-ed25519 KEYOFhost_key\n")

        keys = [os.path.join(scratch, name) for name in ("host_key", "user_key")]
        self.assertEqual(connection["keyFile"], keys[1])
        self.assertEqual([call["args"] for call in self.calls("ssh-keygen")],
                         [["-q", "-t", "ed25519", "-N", "", "-f", key] for key in keys])
        config = os.path.join(scratch, "sshd_config")
        (sshd,) = self.calls("sshd")
        self.assertEqual(sshd["args"], ["-D", "-e", "-f", config])
        with open(config, encoding="utf-8") as f:
            self.assertEqual(f.read().splitlines(), [
                f"Port {port}", "ListenAddress 127.0.0.1", f"HostKey {keys[0]}",
                f"AuthorizedKeysFile {os.path.join(scratch, 'authorized_keys')}", "PidFile none", "StrictModes no",
                "PasswordAuthentication no", "KbdInteractiveAuthentication no", "PerSourcePenalties no", "MaxStartups 100",
                "MaxSessions 128", "Subsystem sftp internal-sftp"])
        self.assertEqual([call["args"][-1] for call in self.calls("ssh")], ["-V", "true"])
        self.assertTrue(is_running(sshd["pid"]))
        self.assertEqual(self.call("check", self.server, module=module), (0, "", ""))

        # It dies between two rows.
        os.killpg(os.getpgid(sshd["pid"]), signal.SIGKILL)
        for _ in range(50):
            if not is_running(sshd["pid"]):
                break
            time.sleep(0.1)
        code, out, err = self.call("check", self.server, module=module)
        self.assertEqual((code, out, err), (1, "", "Server listening\nopenssh_bench: sshd has ended\n"))

        self.assertEqual(self.call("stop", self.server, module=module), (0, "", ""))
        self.assertFalse(is_running(sshd["pid"]))
        self.assertEqual((os.listdir(self.shared), os.listdir(self.server)), ([], []))
        self.assertEqual(self.call("stop", self.server, module=module), (0, "", ""))

    def test_a_server_that_does_not_start_leaves_nothing(self):
        self.configure({"sshd": {"exit": 255, "stderr": "\n".join(f"line {number}" for number in range(30))}})
        code, out, err = self.call("serve", self.server)
        self.assertEqual((code, out), (1, ""))
        self.assertEqual(err.splitlines(), [*(f"line {number}" for number in range(10, 30)), "openssh_bench: sshd exited 255"])
        self.assertEqual((os.listdir(self.shared), os.listdir(self.server)), ([], []))

    def test_stop_spares_a_process_that_only_has_the_id(self):
        module = self.load()
        scratch = tempfile.mkdtemp(dir=self.shared)
        state = {"scratch": scratch, "pid": os.getpid(), "startTime": "1"}
        self.write(os.path.join(self.server, "ssh-server.json"), json.dumps(state))
        self.assertEqual(self.call("stop", self.server, module=module), (0, "", ""))
        self.assertEqual((os.listdir(self.shared), os.listdir(self.server)), ([], []))

    def test_cpus_of_the_server(self):
        module = self.load()
        cases = [({0, 1, 2, 3}, "0-1"), ({0, 1, 2}, "0-1"), ({4, 7}, "4"), ({5}, "5"), ({0, 1, 3, 5, 6, 7, 8, 9}, "0-1,3,5-7")]
        for mask, expected in cases:
            with self.subTest(mask):
                self.assertEqual(module.cpu_list(module.server_cpus(mask)), expected)

    # The build

    def tarball(self, sha256=None):
        """A release whose configure notes its arguments and writes a makefile that notes its targets, and its pin."""
        source = self.folder("release", "openssh-0.1p1")
        log = os.path.join(self.dir, "build.log")
        configure = os.path.join(source, "configure")
        self.write(configure, textwrap.dedent(
            f"""\
            #!/bin/sh
            printf '%s\\n' "$@" > '{log}'
            printf 'all:\\n\\t@echo all >> {log}\\ninstall-nokeys:\\n\\t@echo install-nokeys >> {log}\\n' > Makefile
            """
        ))
        os.chmod(configure, 0o755)
        archive = os.path.join(self.dir, "openssh-0.1p1.tar.gz")
        with tarfile.open(archive, "w:gz") as tar:
            tar.add(source, "openssh-0.1p1")
        with open(archive, "rb") as f:
            actual = digest(f.read())
        pin = {"VERSION": "0.1p1", "SHA256": sha256 or actual}
        compose = {"services": {"openssh-10.6": {"build": {"args": pin}}}}
        self.write(os.path.join(self.folder("tools", "remote"), "compose.yml"), json.dumps(compose))
        return log, actual

    def test_build(self):
        log, _ = self.tarball()
        out = os.path.join(self.folder("out"), "openssh")
        self.assertEqual(self.call("build", out), (0, "", ""))
        with open(log, encoding="utf-8") as f:
            self.assertEqual(f.read().splitlines(), [f"--prefix={out}.d/openssh", f"--with-privsep-path={out}.d/empty", "all",
                                                     "install-nokeys"])
        with open(out, "rb") as copied, open(self.tool, "rb") as tool:
            self.assertEqual(copied.read(), tool.read())
        self.assertTrue(os.access(out, os.X_OK))

    def test_a_tarball_with_another_hash_is_not_unpacked(self):
        _, actual = self.tarball(sha256="0" * 64)
        out = os.path.join(self.folder("out"), "openssh")
        code, _, err = self.call("build", out)
        self.assertEqual(code, 1)
        self.assertEqual(err, f"openssh_bench: openssh-0.1p1.tar.gz has the SHA-256 {actual}, not the pinned {'0' * 64}\n")
        self.assertEqual(os.listdir(f"{out}.d"), ["openssh-0.1p1.tar.gz"])
        self.assertFalse(os.path.exists(out))


if __name__ == "__main__":
    unittest.main()
