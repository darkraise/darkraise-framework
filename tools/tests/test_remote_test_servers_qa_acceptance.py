"""Acceptance tests of docs/dforge/specs/2026-12-09-remote-test-servers-design.md, written from its text.

The scripts are reached through their command lines and their seams only: `run` and `which` of tools/remote/servers.py,
and `run`, `start`, `download` and `pause` of tools/remote/audit.py. The CI statements (A7, A11, A17) read the recorded
push runs in fixtures/remote/qa-run-<id>.json, captured with gh on 2026-12-09.

Two of the spec's sections were amended on 2026-12-22, when the module landed on a master whose Linux job had become
many: the steps of §3.7 are the job `remote`, and "Remote review" of §3.9 is gate 19. A16 and A18 state the amended text;
the recorded runs keep the old job's name, since that is what ran.

A fourth server, the old release dropbear-2013.60 with the label darkraise.profile=legacy, joined with the module's Legacy
profile (R20 of the programme spec). It has one host key and one kind of client key, both RSA, and nothing of Modern but the
counter mode; A1, A2 and A10 state that. The recorded runs hold the three servers of their time.
"""

import contextlib
import copy
import hashlib
import importlib.util
import io
import json
import os
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import unittest
import xml.etree.ElementTree as ElementTree
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
REMOTE = os.path.join(ROOT, "tools", "remote")
FIXTURES = os.path.join(ROOT, "tools", "tests", "fixtures", "remote")
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")

SERVICES = {
    "openssh-10.6": ("openssh", "10.6p2"),
    "openssh-8.9": ("openssh", "8.9p1"),
    "dropbear-2026.94": ("dropbear", "2026.94"),
    "dropbear-2013.60": ("dropbear", "2013.60"),
}
LEGACY = ("dropbear-2013.60",)
# The servers of the recorded runs.
RECORDED = ("openssh-10.6", "openssh-8.9", "dropbear-2026.94")
UPSTREAM = {
    "openssh": "https://cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable/",
    "dropbear": "https://matt.ucc.asn.au/dropbear/releases/",
}
HOST_KEY_TYPES = ("ssh-ed25519", "ecdsa-sha2-nistp256", "ssh-rsa")
# What OpenSSH's client is told on top of its defaults to reach a legacy release.
LEGACY_OPTIONS = {"KexAlgorithms=+diffie-hellman-group14-sha1", "HostKeyAlgorithms=+ssh-rsa", "PubkeyAcceptedAlgorithms=+ssh-rsa"}
FIRST_PUSH_RUN = 48244738848
LAST_PUSH_RUN = 48264318298

# Modern, as the programme spec's §4.4 lists it (docs/dforge/specs/2026-12-07-remote-module-design.md).
MODERN_KEX = {
    "mlkem768x25519-sha256",
    "curve25519-sha256",
    "curve25519-sha256@libssh.org",
    "ecdh-sha2-nistp256",
    "ecdh-sha2-nistp384",
    "ecdh-sha2-nistp521",
}
MODERN_HOST_KEYS = {
    "ssh-ed25519",
    "ecdsa-sha2-nistp256",
    "ecdsa-sha2-nistp384",
    "ecdsa-sha2-nistp521",
    "rsa-sha2-512",
    "rsa-sha2-256",
    "sk-ssh-ed25519@openssh.com",
    "sk-ecdsa-sha2-nistp256@openssh.com",
    "ssh-ed25519-cert-v01@openssh.com",
    "ecdsa-sha2-nistp256-cert-v01@openssh.com",
    "ecdsa-sha2-nistp384-cert-v01@openssh.com",
    "ecdsa-sha2-nistp521-cert-v01@openssh.com",
    "rsa-sha2-512-cert-v01@openssh.com",
    "rsa-sha2-256-cert-v01@openssh.com",
    "sk-ssh-ed25519-cert-v01@openssh.com",
    "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
}
MODERN_AEAD = {"aes256-gcm@openssh.com", "aes128-gcm@openssh.com", "chacha20-poly1305@openssh.com"}
MODERN_CTR = {"aes256-ctr", "aes128-ctr"}
MODERN_MACS = {"hmac-sha2-512-etm@openssh.com", "hmac-sha2-256-etm@openssh.com"}
STRICT_KEX_SERVER = "kex-strict-s-v00@openssh.com"


def host_key_types(service):
    return ("ssh-rsa",) if service in LEGACY else HOST_KEY_TYPES


def client_key(service):
    """The type of the client key that a server takes, as ssh-keygen -t names it."""
    return "rsa" if service in LEGACY else "ed25519"


def load(path, name):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def read_text(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def copy_remote(root):
    """A checkout at root holding a copy of tools/remote; returns the copy's servers.py path."""
    shutil.copytree(REMOTE, os.path.join(root, "tools", "remote"), ignore=shutil.ignore_patterns("__pycache__"))
    return os.path.join(root, "tools", "remote", "servers.py")


def capture(function, *arguments):
    output = io.StringIO()
    with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
        code = function(*arguments)
    return code, output.getvalue()


def without_github(environment=None):
    values = dict(environment if environment is not None else os.environ)
    for name in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "GITHUB_JOB", "GITHUB_ACTIONS"):
        values.pop(name, None)
    return values


class IdentificationPeer:
    """A loopback listener that sends one line to every connection and closes it."""

    def __init__(self, line):
        self.line = line
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self.socket.bind(("127.0.0.1", 0))
        self.socket.listen(8)
        self.port = self.socket.getsockname()[1]
        self.closed = False
        self.thread = threading.Thread(target=self.serve, daemon=True)
        self.thread.start()

    def serve(self):
        while True:
            try:
                connection, _ = self.socket.accept()
            except OSError:
                return
            if self.closed:
                connection.close()
                return
            with connection:
                try:
                    connection.sendall(self.line.encode("ascii") + b"\r\n")
                except OSError:
                    pass

    def close(self):
        # Closing a listening socket does not wake a blocked accept() on Linux; a connection of our own does.
        self.closed = True
        try:
            socket.create_connection(("127.0.0.1", self.port), timeout=1).close()
        except OSError:
            pass
        self.thread.join(5)
        self.socket.close()


class FakeHost:
    """Stands in for docker, ssh and ssh-keygen behind servers.py's `run` and `which` seams; records every call."""

    def __init__(self, test, module):
        self.module = module
        self.calls = []
        self.missing = set()
        self.images_present = False
        self.load_code = 0
        self.load_restores = True
        self.build_code = 0
        self.build_output = "built\n"
        self.up_code = 0
        self.up_raises = False
        self.proof_codes = {}
        self.status = {service: ("running", "healthy") for service in SERVICES}
        self.peers = {}
        for service, (software, version) in SERVICES.items():
            name = "OpenSSH_" + version if software == "openssh" else "dropbear_" + version
            self.peers[service] = IdentificationPeer("SSH-2.0-" + name)
        test.addCleanup(self.close_peers)
        module.run = self.run_command
        module.which = lambda tool: None if tool in self.missing else os.path.join("/usr/bin", tool)

    def close_peers(self):
        for peer in self.peers.values():
            peer.close()

    def set_identification(self, service, line):
        self.peers[service].close()
        self.peers[service] = IdentificationPeer(line)

    def run_command(self, command, seconds, **options):
        command = list(command)
        self.calls.append((command, seconds, options))
        code, output = self.answer(command, options)
        return subprocess.CompletedProcess(command, code, output, None)

    def answer(self, command, options):
        if command[:3] == ["docker", "compose", "-p"]:
            return self.compose(command[6], command[7:], options)
        if command[:3] == ["docker", "image", "inspect"]:
            return (0 if self.images_present else 1), ""
        if command[:2] == ["docker", "load"]:
            if self.load_code == 0 and self.load_restores:
                self.images_present = True
            return self.load_code, "load output\n"
        if command[:2] == ["docker", "save"]:
            path = command[command.index("-o") + 1]
            with open(path, "wb") as f:
                f.write(b"saved images")
            return 0, ""
        if command[:2] == ["docker", "inspect"]:
            lines = []
            for name in command[4:]:
                service = name[len("qa-container-") :]
                state, health = self.status[service]
                probe = {"Start": "2026-12-09T10:00:01Z", "End": "2026-12-09T10:00:02Z", "ExitCode": 0 if health == "healthy" else 1,
                         "Output": f"qa-probe-output-{service}"}  # fmt: skip
                lines.append(json.dumps({"Status": state, "StartedAt": "2026-12-09T10:00:00Z", "Health": {"Status": health, "Log": [probe]}}))
            return 0, "\n".join(lines) + "\n"
        if command[0] == "ssh-keygen":
            key = command[command.index("-f") + 1]
            with open(key, "w", encoding="utf-8") as f:
                f.write("qa private key\n")
            with open(key + ".pub", "w", encoding="utf-8") as f:
                f.write(f"ssh-{command[command.index('-t') + 1]} AAAAqaclientkey darkraise-remote\n")
            return 0, ""
        if command == ["ssh", "-V"]:
            return 0, "OpenSSH_9.6p1, OpenSSL 3.0.13\n"
        if command[0] == "ssh":
            alias = next(o.split("=", 1)[1] for o in self.options(command) if o.startswith("HostKeyAlias="))
            kind = "publickey" if "PreferredAuthentications=publickey" in self.options(command) else "password"
            code = self.proof_codes.get((alias, kind), 0)
            return code, (f"qa-client-output {alias} {kind}: Permission denied\n" if code else "")
        raise AssertionError(f"unexpected command {command}")

    def compose(self, verb, arguments, options):
        if verb == "build":
            return self.build_code, self.build_output
        if verb == "up":
            if self.up_raises:
                raise subprocess.TimeoutExpired(["docker", "compose", "up"], 1)
            return self.up_code, ("container openssh-8.9 is unhealthy\n" if self.up_code else "")
        if verb == "exec":
            service = arguments[1]
            if options.get("input"):
                return 0, ""
            name = service.replace(".", "").replace("-", "")
            return 0, "".join(f"{kind} AAAA{kind.replace('-', '')}{name} root@qa\n" for kind in host_key_types(service))
        if verb == "port":
            return 0, f"127.0.0.1:{self.peers[arguments[0]].port}\n"
        if verb == "ps":
            return 0, "".join(json.dumps({"Service": s, "Name": "qa-container-" + s}) + "\n" for s in SERVICES)
        if verb == "logs":
            service = arguments[-1]
            return 0, "".join(f"qa-log-{service}-{n}\n" for n in range(60))
        if verb == "down":
            return 0, "Warning: No resource found to remove for project\n"
        raise AssertionError(f"unexpected compose verb {verb} {arguments}")

    @staticmethod
    def options(command):
        return [command[i + 1] for i, word in enumerate(command[:-1]) if word == "-o"]

    def commands(self):
        return [command for command, _, _ in self.calls]

    def compose_commands(self, verb):
        return [(c, s, o) for c, s, o in self.calls if c[:3] == ["docker", "compose", "-p"] and c[6] == verb]


class ServersCase(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory, True)
        self.out = os.path.join(self.directory, "servers.json")
        self.keys = self.out + ".keys"
        self.use(os.path.join(REMOTE, "servers.py"))

    def use(self, script):
        self.servers = load(script, "qa_remote_servers_" + hashlib.sha1(script.encode()).hexdigest()[:8])
        self.host = FakeHost(self, self.servers)

    def up(self, *arguments):
        with mock.patch.dict(os.environ, without_github(), clear=True):
            return capture(self.servers.main, ["up", "--out", self.out, *arguments])

    def project_of(self, command):
        return command[command.index("-p") + 1]

    def image_names(self):
        inspected = [c for c in self.host.commands() if c[:3] == ["docker", "image", "inspect"]]
        self.assertTrue(inspected, "up never asked docker for the images of the tag")
        return [w for w in inspected[0] if w.startswith("darkraise-remote/")]

    def tag(self):
        tags = {name.rsplit(":", 1)[1] for name in self.image_names()}
        self.assertEqual(1, len(tags), tags)
        return tags.pop()

    def assert_cleaned(self, code, output):
        self.assertEqual(1, code, output)
        downs = self.host.compose_commands("down")
        self.assertTrue(any(c[7:] == ["down", "-v"] or c[6:] == ["down", "-v"] for c, _, _ in downs), output)
        self.assertFalse(os.path.exists(self.out), "the servers file was left behind")
        self.assertFalse(os.path.exists(self.keys), "the material directory was left behind")

    def seed_outputs(self):
        with open(self.out, "w", encoding="utf-8") as f:
            f.write("[]\n")
        os.makedirs(self.keys)
        with open(os.path.join(self.keys, "stale"), "w", encoding="utf-8") as f:
            f.write("stale\n")


class A1ServerRules(ServersCase):
    def dockerfiles(self, images):
        found = {}
        for directory, _, names in os.walk(images):
            for name in names:
                if name == "Dockerfile":
                    found[os.path.basename(directory)] = read_text(os.path.join(directory, name))
        return found

    def test_a1_every_external_from_is_pinned_and_the_same_image(self):
        """A1: every external FROM is pinned by digest and is the same image for every service."""
        compose = read_json(os.path.join(REMOTE, "compose.yml"))
        bases = set()
        for name, text in self.dockerfiles(os.path.join(REMOTE, "images")).items():
            stages = set()
            for line in text.splitlines():
                words = [w for w in line.split() if not w.startswith("--")]
                if not words or words[0].upper() != "FROM":
                    continue
                if words[1] not in stages:
                    self.assertRegex(words[1], r"^[a-z0-9./-]+:[\w.-]+@sha256:[0-9a-f]{64}$", f"{name}: {line}")
                    bases.add(words[1])
                if len(words) >= 4 and words[2].upper() == "AS":
                    stages.add(words[3])
        self.assertEqual(1, len(bases), bases)
        contexts = {service["build"]["context"] for service in compose["services"].values()}
        for context in contexts:
            self.assertTrue(os.path.isfile(os.path.join(REMOTE, *context.split("/"), "Dockerfile")), context)

    def test_a1_each_tarball_is_fetched_over_https_three_tries_and_checked_before_unpacking(self):
        """A1: each source tarball is fetched over HTTPS from its upstream host, tried three times, checked against the compose SHA-256 before it is unpacked."""
        compose = read_json(os.path.join(REMOTE, "compose.yml"))
        for service, (software, version) in SERVICES.items():
            with self.subTest(service):
                entry = compose["services"][service]
                self.assertEqual(version, entry["build"]["args"]["VERSION"])
                self.assertRegex(entry["build"]["args"]["SHA256"], r"^[0-9a-f]{64}$")
                text = read_text(os.path.join(REMOTE, *entry["build"]["context"].split("/"), "Dockerfile"))
                fetch = re.search(r"\bcurl\s+-[^\n]*", text)
                self.assertIsNotNone(fetch, "no curl fetch")
                self.assertIn('"' + UPSTREAM[software], fetch.group(0))
                self.assertRegex(fetch.group(0), r"--retry[ =]3\b")
                check = re.search(r"\$\{?SHA256\}?[^\n]*sha256sum -c|sha256sum -c[^\n]*\$\{?SHA256", text)
                self.assertIsNotNone(check, "the download is not checked against the SHA256 build argument")
                unpack = re.search(r"(?<![\w.])tar -x", text)
                self.assertIsNotNone(unpack)
                self.assertLess(fetch.start(), check.start())
                self.assertLess(check.start(), unpack.start())
                self.assertIn("ARG SHA256", text)

    def test_a1_ports_memory_labels_health_and_volumes(self):
        """A1: loopback ports with no host port, 128 MB, the three labels and on a legacy release the profile, a TCP health check of the identification line with start_period >= 120 s, no named volume."""
        compose = read_json(os.path.join(REMOTE, "compose.yml"))
        self.assertEqual(set(SERVICES), set(compose["services"]))
        self.assertFalse(compose.get("volumes"), "a named volume is declared")
        for service, (software, version) in SERVICES.items():
            with self.subTest(service):
                entry = compose["services"][service]
                port = entry["labels"]["darkraise.port"]
                labels = {"darkraise.software": software, "darkraise.version": version, "darkraise.port": port}
                if service in LEGACY:
                    labels["darkraise.profile"] = "legacy"
                self.assertEqual(labels, entry["labels"])
                self.assertTrue(entry["ports"])
                for published in entry["ports"]:
                    self.assertIsInstance(published, str)
                    self.assertEqual(f"127.0.0.1::{port}", published)
                self.assertIn(str(entry.get("mem_limit", "")).lower(), ("128m", "128mb", str(128 * 1024 * 1024)))
                self.assertFalse(entry.get("volumes"))
                health = entry["healthcheck"]
                command = " ".join(health["test"]) if isinstance(health["test"], list) else health["test"]
                self.assertIn(f"/dev/tcp/127.0.0.1/{port}", command)
                self.assertIn("SSH-2.0-", command)
                period = re.fullmatch(r"(\d+)(s|m)", health["start_period"])
                self.assertIsNotNone(period)
                self.assertGreaterEqual(int(period.group(1)) * (60 if period.group(2) == "m" else 1), 120)

    def test_a1_no_image_file_sets_an_algorithm_list(self):
        """A1: no file under tools/remote/images sets a key exchange, host key, cipher or MAC list."""
        settings = re.compile(
            r"\b(KexAlgorithms|HostKeyAlgorithms|HostbasedAcceptedAlgorithms|PubkeyAcceptedAlgorithms|CASignatureAlgorithms|Ciphers|MACs)\b"
            r"|#\s*define\s+DROPBEAR_|localoptions"
        )
        for directory, _, names in os.walk(os.path.join(REMOTE, "images")):
            for name in names:
                with self.subTest(name):
                    self.assertIsNone(settings.search(read_text(os.path.join(directory, name))), os.path.join(directory, name))

    def broken_copy(self, alter):
        root = os.path.join(self.directory, "checkout")
        script = copy_remote(root)
        alter(os.path.join(root, "tools", "remote"))
        self.use(script)
        return script

    @staticmethod
    def edit_compose(change):
        def alter(remote):
            path = os.path.join(remote, "compose.yml")
            document = read_json(path)
            change(document)
            with open(path, "w", encoding="utf-8") as f:
                json.dump(document, f, indent=2)

        return alter

    @staticmethod
    def edit_file(relative, change):
        def alter(remote):
            path = os.path.join(remote, "images", *relative.split("/"))
            with open(path, encoding="utf-8", newline="") as f:
                text = f.read()
            changed = change(text)
            assert changed != text
            with open(path, "w", encoding="utf-8", newline="") as f:
                f.write(changed)

        return alter

    @staticmethod
    def add_file(relative, text):
        def alter(remote):
            with open(os.path.join(remote, "images", *relative.split("/")), "w", encoding="utf-8") as f:
                f.write(text)

        return alter

    def test_a1_up_exits_2_before_building_or_starting_when_a_rule_is_broken(self):
        """A1: servers.py up exits 2 before building or starting anything when a rule is broken."""
        cases = {
            "unpinned FROM": self.edit_file("openssh/Dockerfile", lambda t: re.sub(r"@sha256:[0-9a-f]{64}", "", t, count=1)),
            "two bases": self.edit_file("dropbear/Dockerfile", lambda t: re.sub(r"@sha256:[0-9a-f]{64}", "@sha256:" + "1" * 64, t)),
            "plain http": self.edit_file("dropbear/Dockerfile", lambda t: t.replace("https://matt", "http://matt")),
            "one try": self.edit_file("openssh/Dockerfile", lambda t: t.replace("--retry 3", "--retry 1")),
            "unpacked before the check": self.edit_file(
                "openssh/Dockerfile",
                lambda t: t.replace(' && echo "${SHA256}  openssh.tar.gz" | sha256sum -c - \\\n && tar -xzf openssh.tar.gz --strip-components=1 \\',
                                    ' && tar -xzf openssh.tar.gz --strip-components=1 \\\n && echo "${SHA256}  openssh.tar.gz" | sha256sum -c - \\'),
            ),  # fmt: skip
            "every address": self.edit_compose(lambda d: d["services"]["openssh-8.9"].update(ports=["0.0.0.0::22"])),
            "a host port": self.edit_compose(lambda d: d["services"]["openssh-10.6"].update(ports=["127.0.0.1:2222:22"])),
            "256 MB": self.edit_compose(lambda d: d["services"]["dropbear-2026.94"].update(mem_limit="256m")),
            "no label": self.edit_compose(lambda d: d["services"]["dropbear-2026.94"]["labels"].pop("darkraise.version")),
            "an unknown profile": self.edit_compose(lambda d: d["services"]["dropbear-2013.60"]["labels"].update({"darkraise.profile": "old"})),
            "health check on another host": self.edit_compose(
                lambda d: d["services"]["openssh-10.6"]["healthcheck"].update(
                    test=["CMD", "bash", "-c", "exec 3<>/dev/tcp/10.0.0.1/22 && head -c 8 <&3 | grep -q '^SSH-2.0-'"]
                )
            ),
            "start_period 60s": self.edit_compose(lambda d: d["services"]["openssh-8.9"]["healthcheck"].update(start_period="60s")),
            "a named volume": self.edit_compose(lambda d: d.update(volumes={"data": {}})),
            "a cipher list": self.add_file("openssh/sshd_config", "Ciphers aes128-ctr\n"),
            "a key exchange list": self.add_file("openssh/sshd_config", "KexAlgorithms curve25519-sha256\n"),
            "a MAC list": self.add_file("openssh/sshd_config", "MACs hmac-sha2-256\n"),
            "a host key list": self.add_file("openssh/sshd_config", "HostKeyAlgorithms ssh-ed25519\n"),
        }
        for name, alter in cases.items():
            with self.subTest(name):
                shutil.rmtree(os.path.join(self.directory, "checkout"), ignore_errors=True)
                self.broken_copy(alter)
                code, output = self.up()
                self.assertEqual(2, code, output)
                self.assertEqual([], self.host.calls, f"{name}: up ran {self.host.commands()}")
                self.assertFalse(os.path.exists(self.out))


class A2Up(ServersCase):
    def test_a2_up_builds_starts_installs_reads_proves_and_writes_the_servers_file(self):
        """A2: up loads or builds the tag's images, makes a client key for each profile, starts the project, installs each server's key, writes known_hosts, proves each server twice and writes F."""
        code, output = self.up()
        self.assertEqual(0, code, output)
        commands = self.host.commands()
        tag = self.tag()
        self.assertRegex(tag, r"^[0-9a-f]{12}$")
        self.assertEqual({f"darkraise-remote/{s}:{tag}" for s in SERVICES}, set(self.image_names()))
        builds = self.host.compose_commands("build")
        self.assertEqual(1, len(builds))
        for command, _, options in self.host.calls:
            if command[:2] == ["docker", "compose"]:
                self.assertEqual(tag, options["env"]["DARKRAISE_REMOTE_TAG"], command)

        project = "darkraise-remote-" + hashlib.sha256(os.path.abspath(ROOT).encode("utf-8")).hexdigest()[:8]
        compose = ["docker", "compose", "-p", project, "-f", "tools/remote/compose.yml"]
        start = commands.index(compose + ["up", "-d", "--wait"])
        self.assertEqual(120, self.host.calls[start][1])

        keygen = [c for c in commands if c[0] == "ssh-keygen"]
        self.assertEqual(2, len(keygen))
        key_files = {}
        for command in keygen:
            self.assertEqual("", command[command.index("-N") + 1])
            self.assertLess(commands.index(command), start)
            key_files[command[command.index("-t") + 1]] = command[command.index("-f") + 1]
        self.assertEqual({kind: os.path.join(os.path.abspath(self.keys), f"client_{kind}") for kind in ("ed25519", "rsa")}, key_files)
        rsa = next(c for c in keygen if "rsa" in c)
        self.assertEqual("2048", rsa[rsa.index("-b") + 1])

        known_hosts = os.path.join(self.keys, "known_hosts")
        entries = [line.split() for line in read_text(known_hosts).splitlines() if line.strip()]
        for service in SERVICES:
            with self.subTest(service):
                execs = [(c, o) for c, _, o in self.host.compose_commands("exec") if service in c]
                installs = [o["input"] for _, o in execs if o.get("input")]
                self.assertEqual([f"ssh-{client_key(service)} AAAAqaclientkey darkraise-remote\n"], installs)
                self.assertTrue(all(commands.index(c) > start for c, _ in execs))
                self.assertEqual(sorted(host_key_types(service)), sorted(e[1] for e in entries if e[0] == service))

        servers = read_json(self.out)
        self.assertEqual(list(SERVICES), [entry["id"] for entry in servers])
        for entry in servers:
            software, version = SERVICES[entry["id"]]
            with self.subTest(entry["id"]):
                self.assertEqual(software, entry["software"])
                self.assertEqual(version, entry["version"])
                self.assertEqual("legacy" if entry["id"] in LEGACY else "modern", entry["profile"])
                self.assertEqual("127.0.0.1", entry["host"])
                self.assertEqual(self.host.peers[entry["id"]].port, entry["port"])
                self.assertEqual("darkraise", entry["user"])
                self.assertEqual("Darkraise_remote_1", entry["password"])
                self.assertEqual(key_files[client_key(entry["id"])], os.path.abspath(entry["keyFile"]))
                self.assertEqual(sorted(host_key_types(entry["id"])), sorted(key.split()[0] for key in entry["hostKeys"]))
                for key in entry["hostKeys"]:
                    self.assertIn([entry["id"], *key.split()[:2]], [e[:3] for e in entries])

    def test_a2_each_server_is_proved_by_key_and_by_password_with_exactly_the_option_lists(self):
        """A2: two proofs per server under -F none, HostKeyAlias=<id> and StrictHostKeyChecking=yes, batch mode on for the key and off for the password; old algorithms for a legacy release alone."""
        code, output = self.up()
        self.assertEqual(0, code, output)
        known_hosts = os.path.join(os.path.abspath(self.keys), "known_hosts")
        key_list = {"BatchMode=yes", "PreferredAuthentications=publickey", "IdentitiesOnly=yes"}
        password_list = {"BatchMode=no", "PreferredAuthentications=password", "PubkeyAuthentication=no", "NumberOfPasswordPrompts=1"}
        authentication = {o.split("=")[0] for o in key_list | password_list} | {"PasswordAuthentication", "KbdInteractiveAuthentication"}
        proofs = [(c, o) for c, _, o in self.host.calls if c[0] == "ssh" and c != ["ssh", "-V"]]
        self.assertEqual(2 * len(SERVICES), len(proofs))
        for service in SERVICES:
            mine = [(c, o) for c, o in proofs if f"HostKeyAlias={service}" in FakeHost.options(c)]
            self.assertEqual(2, len(mine), service)
            by_kind = {}
            for command, options in mine:
                listed = FakeHost.options(command)
                self.assertEqual(["-F", "none"], command[command.index("-F") : command.index("-F") + 2])
                self.assertEqual(LEGACY_OPTIONS if service in LEGACY else set(), {o for o in listed if "Algorithms=" in o})
                self.assertIn("StrictHostKeyChecking=yes", listed)
                self.assertIn(f"UserKnownHostsFile={known_hosts}", [o.replace("\\\\", "\\") for o in listed])
                self.assertEqual("true", command[-1])
                self.assertEqual(f"darkraise@127.0.0.1", command[-2])
                self.assertIn(str(self.host.peers[service].port), command)
                self.assertEqual(subprocess.DEVNULL, options.get("stdin"))
                chosen = {o for o in listed if o.split("=")[0] in authentication}
                kind = "key" if "BatchMode=yes" in chosen else "password"
                by_kind[kind] = (command, options, chosen)
            self.assertEqual({"key", "password"}, set(by_kind))
            command, options, chosen = by_kind["key"]
            self.assertEqual(key_list, chosen)
            self.assertEqual(os.path.join(os.path.abspath(self.keys), f"client_{client_key(service)}"), command[command.index("-i") + 1])
            command, options, chosen = by_kind["password"]
            self.assertEqual(password_list, chosen)
            self.assertNotIn("-i", command)
            environment = options.get("env") or {}
            self.assertEqual("force", environment.get("SSH_ASKPASS_REQUIRE"))
            self.assertEqual(os.path.abspath(self.keys), os.path.dirname(os.path.abspath(environment.get("SSH_ASKPASS", ""))))


class A3UpFailures(ServersCase):
    def test_a3_a_failed_build_is_a_build_failure_with_the_tail_of_its_output(self):
        """A3: a failed image build is reported as a build failure with the tail of its output, and everything is removed."""
        self.seed_outputs()
        self.host.build_code = 1
        self.host.build_output = "".join(f"qa-build-line-{n}\n" for n in range(100)) + "E: sha256sum: WARNING: 1 computed checksum did NOT match\n"
        code, output = self.up()
        self.assert_cleaned(code, output)
        self.assertRegex(output.lower(), r"build fail")
        self.assertIn("computed checksum did NOT match", output)
        self.assertIn("qa-build-line-99", output)
        self.assertNotIn("healthy", output.lower())
        self.assertEqual([], self.host.compose_commands("up"))

    def assert_service_diagnosed(self, output, service):
        self.assertIn(f"qa-log-{service}-59", output)
        self.assertIn(f"qa-probe-output-{service}", output)
        state, health = self.host.status[service]
        self.assertIn(state, output)

    def test_a3_a_service_not_healthy_in_time_prints_its_log_probe_and_state(self):
        """A3: a service not healthy within the timeout makes up exit 1 after its log tail, last probe and state; everything is removed."""
        for name in ("up exits non-zero", "up runs past the timeout"):
            with self.subTest(name):
                self.setUp()
                self.seed_outputs()
                self.host.status["openssh-8.9"] = ("restarting", "unhealthy")
                if name == "up exits non-zero":
                    self.host.up_code = 1
                else:
                    self.host.up_raises = True
                code, output = self.up("--timeout", "30")
                self.assert_cleaned(code, output)
                self.assert_service_diagnosed(output, "openssh-8.9")
                self.assertEqual(30, self.host.compose_commands("up")[0][1])

    def test_a3_an_identification_that_does_not_match_its_labels_fails(self):
        """A3: an identification line that does not match its labels makes up exit 1 after that service's diagnosis; everything is removed."""
        for service, line in (("openssh-10.6", "SSH-2.0-OpenSSH_10.6p1"), ("dropbear-2026.94", "SSH-2.0-dropbear_2025.88"), ("openssh-8.9", "SSH-1.99-OpenSSH_8.9p1")):
            with self.subTest(service):
                self.setUp()
                self.seed_outputs()
                self.host.set_identification(service, line)
                code, output = self.up()
                self.assert_cleaned(code, output)
                self.assertIn(service, output)
                self.assert_service_diagnosed(output, service)

    def test_a3_a_failed_proof_prints_the_clients_output(self):
        """A3: a proof that fails by public key or by password makes up exit 1 after the client's output; everything is removed."""
        for service, kind in (("openssh-10.6", "publickey"), ("dropbear-2026.94", "password"), ("openssh-8.9", "password")):
            with self.subTest(f"{service} {kind}"):
                self.setUp()
                self.seed_outputs()
                self.host.proof_codes[(service, kind)] = 255
                code, output = self.up()
                self.assert_cleaned(code, output)
                self.assertIn(f"qa-client-output {service} {kind}: Permission denied", output)


class A4DownAndList(ServersCase):
    def test_a4_down_runs_down_v_and_deletes_the_file_and_the_material(self):
        """A4: down runs down -v with the project name and the compose file, deletes F and F.keys, and exits 0, also for a project that does not exist."""
        self.seed_outputs()
        code, output = capture(self.servers.main, ["down", "--project", "qa-remote-1", "--out", self.out])
        self.assertEqual(0, code, output)
        self.assertEqual(
            [["docker", "compose", "-p", "qa-remote-1", "-f", "tools/remote/compose.yml", "down", "-v"]],
            [c for c in self.host.commands() if c[:2] == ["docker", "compose"]],
        )
        self.assertFalse(os.path.exists(self.out))
        self.assertFalse(os.path.exists(self.keys))

    def cli(self, *arguments):
        empty = os.path.join(self.directory, "empty-path")
        os.makedirs(empty, exist_ok=True)
        environment = without_github()
        environment["PATH"] = empty
        return subprocess.run(
            [sys.executable, os.path.join(REMOTE, "servers.py"), *arguments],
            capture_output=True, text=True, timeout=120, env=environment, cwd=self.directory,
        )  # fmt: skip

    def test_a4_down_exits_0_with_no_docker_on_path(self):
        """A4: down exits 0 and deletes F and F.keys when docker is missing."""
        self.seed_outputs()
        result = self.cli("down", "--project", "qa-remote-2", "--out", self.out)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertFalse(os.path.exists(self.out))
        self.assertFalse(os.path.exists(self.keys))

    def test_a4_list_prints_the_services_and_labels_with_no_docker(self):
        """A4: list prints the services and their labels with no docker on PATH."""
        result = self.cli("list")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        lines = result.stdout.splitlines()
        compose = read_json(os.path.join(REMOTE, "compose.yml"))
        for service, (software, version) in SERVICES.items():
            port = compose["services"][service]["labels"]["darkraise.port"]
            with self.subTest(service):
                line = next((l for l in lines if l.split() and l.split()[0] == service), None)
                self.assertIsNotNone(line, result.stdout)
                for value in (software, version, port):
                    self.assertIn(value, line.split())


class A5Refusals(ServersCase):
    def assert_refused(self, code, output, *named):
        self.assertEqual(2, code, output)
        self.assertEqual(1, len([l for l in output.splitlines() if l.strip()]), output)
        for name in named:
            self.assertIn(name, output)
        self.assertEqual([], self.host.calls)

    def test_a5_a_missing_tool_exits_2_with_one_line(self):
        """A5: up exits 2 with one line before anything is built or started when docker, ssh or ssh-keygen is missing."""
        for tool in ("docker", "ssh", "ssh-keygen"):
            with self.subTest(tool):
                self.setUp()
                self.host.missing = {tool}
                code, output = self.up()
                self.assert_refused(code, output, tool)

    def test_a5_an_unknown_service_exits_2_with_one_line(self):
        """A5: up exits 2 with one line when a service name is unknown."""
        code, output = self.up("openssh-10.6", "openssh-7.4")
        self.assert_refused(code, output, "openssh-7.4")

    def test_a5_an_invalid_project_name_exits_2_with_one_line(self):
        """A5: up exits 2 with one line when --project is not a valid compose project name."""
        for name in ("Upper", "has space", "-leading-dash", "dot.ted", "slash/name"):
            with self.subTest(name):
                self.setUp()
                code, output = self.up("--project=" + name)
                self.assert_refused(code, output)

    def test_a5_up_never_passes_a_host_port(self):
        """A5: up never passes a host port."""
        code, output = self.up()
        self.assertEqual(0, code, output)
        mapping = re.compile(r"^(\[?[0-9a-fA-F.:]*\]?:)?\d+:\d+(/\w+)?$")
        for command in self.host.commands():
            for word in command:
                self.assertIsNone(mapping.match(word), f"{command} passes a port mapping")
            self.assertNotIn("--publish", command)

    def test_a5_the_default_project_in_a_github_job(self):
        """A5: with no --project the name is darkraise-remote-<run id>-<attempt>-<job> lower-cased in a GitHub job."""
        environment = without_github()
        environment.update(GITHUB_RUN_ID="4824473", GITHUB_RUN_ATTEMPT="3", GITHUB_JOB="Linux_Job", GITHUB_ACTIONS="true")
        with mock.patch.dict(os.environ, environment, clear=True):
            code, output = capture(self.servers.main, ["up", "--out", self.out])
        self.assertEqual(0, code, output)
        projects = {self.project_of(c) for c in self.host.commands() if c[:2] == ["docker", "compose"]}
        self.assertEqual({"darkraise-remote-4824473-3-linux_job"}, projects)

    def test_a5_the_default_project_elsewhere_differs_between_checkouts(self):
        """A5: elsewhere the name is darkraise-remote- and 8 hex digits derived from the checkout's path, different for two checkouts."""
        names = []
        for checkout in ("first", "second"):
            root = os.path.join(self.directory, checkout)
            self.use(copy_remote(root))
            code, output = self.up()
            self.assertEqual(0, code, output)
            projects = {self.project_of(c) for c in self.host.commands() if c[:2] == ["docker", "compose"]}
            self.assertEqual(1, len(projects))
            name = projects.pop()
            self.assertRegex(name, r"^darkraise-remote-[0-9a-f]{8}$")
            self.assertEqual("darkraise-remote-" + hashlib.sha256(os.path.abspath(root).encode("utf-8")).hexdigest()[:8], name)
            names.append(name)
        self.assertNotEqual(names[0], names[1])


class A6ImageTagAndCache(ServersCase):
    def observed_tag(self, root):
        self.use(os.path.join(root, "tools", "remote", "servers.py"))
        code, output = self.up()
        self.assertEqual(0, code, output)
        return self.tag()

    @staticmethod
    def change_byte(path, old, new):
        with open(path, "rb") as f:
            data = f.read()
        index = data.index(old)
        with open(path, "wb") as f:
            f.write(data[:index] + new + data[index + len(old) :])

    def test_a6_one_changed_byte_of_an_image_file_or_the_compose_file_changes_the_tag(self):
        """A6: the tag is derived from every file under tools/remote/images and the compose file."""
        root = os.path.join(self.directory, "checkout")
        copy_remote(root)
        remote = os.path.join(root, "tools", "remote")
        original = self.observed_tag(root)
        self.assertEqual(original, self.observed_tag(root))

        entrypoint = os.path.join(remote, "images", "dropbear", "entrypoint.sh")
        self.change_byte(entrypoint, b"set -eu", b"set -Eu")
        changed = self.observed_tag(root)
        self.assertNotEqual(original, changed)
        self.change_byte(entrypoint, b"set -Eu", b"set -eu")
        self.assertEqual(original, self.observed_tag(root))

        compose = os.path.join(remote, "compose.yml")
        self.change_byte(compose, b'"interval": "5s"', b'"interval": "6s"')
        self.assertNotEqual(original, self.observed_tag(root))
        self.change_byte(compose, b'"interval": "6s"', b'"interval": "5s"')
        self.assertEqual(original, self.observed_tag(root))

        with open(os.path.join(remote, "images", "openssh", "NOTES"), "w", encoding="utf-8") as f:
            f.write("x\n")
        self.assertNotEqual(original, self.observed_tag(root))

    def cache_run(self, *, archives=(), load_code=0, load_restores=True, cache=True):
        self.setUp()
        directory = os.path.join(self.directory, "image-cache")
        tag = self.servers.image_tag(ROOT) if hasattr(self.servers, "image_tag") else None
        os.makedirs(directory)
        self.host.load_code = load_code
        self.host.load_restores = load_restores
        code, output = self.up(*(["--image-cache", directory] if cache else []))
        self.assertEqual(0, code, output)
        return directory, self.tag(), output

    def seeded(self, names, **kwargs):
        # The tag is read from a first run; the archives are named after it and the run is repeated.
        directory, tag, _ = self.cache_run(cache=False)
        self.setUp()
        cache = os.path.join(self.directory, "image-cache")
        os.makedirs(cache)
        for name in names:
            with open(os.path.join(cache, name.format(tag=tag)), "wb") as f:
                f.write(b"archive")
        self.host.load_code = kwargs.get("load_code", 0)
        self.host.load_restores = kwargs.get("load_restores", True)
        code, output = self.up("--image-cache", cache)
        self.assertEqual(0, code, output)
        return cache, tag

    def loads(self):
        return [c for c in self.host.commands() if c[:2] == ["docker", "load"]]

    def saves(self):
        return [c for c in self.host.commands() if c[:2] == ["docker", "save"]]

    def test_a6_a_cached_archive_of_the_tag_is_loaded_and_nothing_is_built(self):
        """A6: with --image-cache DIR, up loads DIR/<tag>.tar when it is there and builds nothing."""
        cache, tag = self.seeded(["{tag}.tar"])
        self.assertEqual(1, len(self.loads()))
        self.assertIn(os.path.join(os.path.abspath(cache), f"{tag}.tar"), [os.path.abspath(w) for w in self.loads()[0][2:]])
        self.assertEqual([], self.host.compose_commands("build"))

    def assert_built_and_saved(self, cache, tag):
        self.assertEqual(1, len(self.host.compose_commands("build")))
        self.assertEqual(1, len(self.saves()))
        save = self.saves()[0]
        self.assertEqual(os.path.join(os.path.abspath(cache), f"{tag}.tar"), os.path.abspath(save[save.index("-o") + 1]))
        self.assertEqual({f"darkraise-remote/{s}:{tag}" for s in SERVICES}, {w for w in save if w.startswith("darkraise-remote/")})

    def test_a6_no_archive_builds_and_saves(self):
        """A6: up builds and saves DIR/<tag>.tar when it is not there."""
        cache, tag = self.seeded([])
        self.assertEqual([], self.loads())
        self.assert_built_and_saved(cache, tag)

    def test_a6_a_failed_load_builds_and_saves(self):
        """A6: up builds and saves when the load fails."""
        cache, tag = self.seeded(["{tag}.tar"], load_code=1)
        self.assertEqual(1, len(self.loads()))
        self.assert_built_and_saved(cache, tag)

    def test_a6_a_load_that_leaves_an_image_missing_builds_and_saves(self):
        """A6: up builds and saves when the load leaves an image missing."""
        cache, tag = self.seeded(["{tag}.tar"], load_restores=False)
        self.assertEqual(1, len(self.loads()))
        self.assert_built_and_saved(cache, tag)

    def test_a6_an_archive_of_another_tag_is_never_loaded(self):
        """A6: up never loads a file saved under another tag."""
        cache, tag = self.seeded(["0123456789ab.tar", "ffffffffffff.tar", "latest.tar"])
        self.assertNotIn(tag, ("0123456789ab", "ffffffffffff"))
        self.assertEqual([], self.loads())
        self.assert_built_and_saved(cache, tag)

    def test_a6_with_no_image_cache_nothing_is_loaded_or_saved(self):
        """A6: with no --image-cache up loads and saves nothing."""
        code, output = self.up()
        self.assertEqual(0, code, output)
        self.assertEqual([], self.loads())
        self.assertEqual([], self.saves())
        self.assertEqual(1, len(self.host.compose_commands("build")))


def push_run(run_id):
    return read_json(os.path.join(FIXTURES, f"qa-run-{run_id}.json"))


def linux_steps(run):
    job = next(j for j in run["jobs"] if j["name"] == "portable / linux")
    return {step["name"]: step["conclusion"] for step in job["steps"]}


class A7ServersOnThePushRuns(unittest.TestCase):
    def test_a7_the_run_that_missed_the_cache_built_and_started_the_three_servers(self):
        """A7: on the first push run, which missed the image cache, the servers were built from their tarballs and the start step is green."""
        run = push_run(FIRST_PUSH_RUN)
        self.assertEqual(("push", "feat/remote"), (run["event"], run["headBranch"]))
        steps = linux_steps(run)
        self.assertEqual("success", steps["Start remote servers"])
        # Save remote images runs only after a green start whose restore missed.
        self.assertEqual("success", steps["Save remote images"])
        self.assertTrue(any("Cache not found" in line and "remote-images-" in line for line in run["linuxLog"]))
        self.assertFalse(any("loaded the images" in line for line in run["linuxLog"]))
        for service in RECORDED:
            self.assertTrue(any(re.search(rf"\b{re.escape(service)} 127\.0\.0\.1:\d+ started in", line) for line in run["linuxLog"]), service)

    def test_a7_the_last_push_run_started_the_three_servers(self):
        """A7: on the last push run the Start remote servers step is green: identification lines and both proofs held for each server."""
        run = push_run(LAST_PUSH_RUN)
        self.assertEqual("push", run["event"])
        self.assertTrue(run["headSha"].startswith("34133ce"))
        self.assertEqual("success", linux_steps(run)["Start remote servers"])
        for service in RECORDED:
            self.assertTrue(any(re.search(rf"\b{re.escape(service)} 127\.0\.0\.1:\d+ started in", line) for line in run["linuxLog"]), service)


class A8ToolTestsPass(unittest.TestCase):
    ADDED = (
        "test_remote_audit.py",
        "test_remote_client_swap.py",
        "test_remote_gates_acceptance.py",
        "test_remote_offers_record.py",
        "test_remote_servers.py",
        "test_remote_support_project.py",
    )

    def test_a8_the_added_tool_tests_pass_under_this_python(self):
        """A8: the tool tests this epic adds pass under the Python running this test (Windows Python on the dev host)."""
        for name in self.ADDED:
            with self.subTest(name):
                result = subprocess.run(
                    [sys.executable, "-m", "unittest", "discover", "-s", os.path.join(ROOT, "tools", "tests"), "-p", name],
                    capture_output=True, text=True, timeout=600, cwd=ROOT, env=without_github(),
                )  # fmt: skip
                self.assertEqual(0, result.returncode, result.stderr[-3000:])
                self.assertRegex(result.stderr, r"Ran [1-9]\d* tests?")

    def test_a8_the_tool_tests_step_of_the_push_run_is_green(self):
        """A8: on the push run the Tool tests step, which runs every tool test with the runner's Python, is green."""
        self.assertEqual("success", linux_steps(push_run(LAST_PUSH_RUN))["Tool tests"])


class AuditCase(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory, True)
        self.audit = load(os.path.join(REMOTE, "audit.py"), "qa_remote_audit")
        self.runs = []
        self.audit.run = self.refuse_run
        self.audit.start = self.refuse_start
        self.audit.download = self.refuse_download
        self.audit.pause = lambda seconds: None

    def refuse_run(self, command, seconds, **options):
        raise AssertionError(f"run {command}")

    def refuse_start(self, command):
        raise AssertionError(f"start {command}")

    def refuse_download(self, url, seconds):
        raise AssertionError(f"download {url}")

    def main(self, *arguments):
        return capture(self.audit.main, list(arguments))


class A9Tools(AuditCase):
    def setUp(self):
        super().setUp()
        self.payloads = {"alpha": b"alpha tool 1.0\n", "beta": b"beta tool 2.0\n"}
        self.tools = [
            {"name": name, "version": version, "kind": "binary", "url": f"https://example.invalid/{name}", "file": f"{name}-bin",
             "sha256": hashlib.sha256(self.payloads[name]).hexdigest()}
            for name, version in (("alpha", "1.0"), ("beta", "2.0"))
        ]  # fmt: skip
        tools_file = os.path.join(self.directory, "tools.json")
        with open(tools_file, "w", encoding="utf-8") as f:
            json.dump(self.tools, f)
        self.audit.TOOLS_FILE = tools_file
        self.target = os.path.join(self.directory, "tools")
        self.downloads = []
        self.served = dict(self.payloads)
        self.audit.download = self.serve
        self.audit.run = self.version

    def serve(self, url, seconds):
        name = url.rsplit("/", 1)[1]
        self.downloads.append(name)
        value = self.served[name]
        if isinstance(value, Exception):
            raise value
        return value

    def version(self, command, seconds, **options):
        self.runs.append(list(command))
        name = os.path.basename(command[0]).replace("-bin", "")
        version = {"alpha": "1.0", "beta": "2.0"}[name]
        return subprocess.CompletedProcess(command, 0, f"{name} version {version}\n", "")

    def test_a9_a_download_that_does_not_match_its_pin_runs_nothing_and_exits_1(self):
        """A9: tools runs nothing of a tool whose download does not match its pinned SHA-256 and exits 1 naming it."""
        self.served["beta"] = b"tampered beta\n"
        code, output = self.main("tools", "--dir", self.target)
        self.assertEqual(1, code, output)
        self.assertIn("beta", output)
        self.assertFalse([c for c in self.runs if "beta" in " ".join(c)], self.runs)

    def test_a9_a_tool_already_present_with_the_pinned_hash_is_not_downloaded(self):
        """A9: tools downloads nothing for a tool already in the directory with the pinned hash."""
        os.makedirs(self.target)
        with open(os.path.join(self.target, "alpha-bin"), "wb") as f:
            f.write(self.payloads["alpha"])
        code, output = self.main("tools", "--dir", self.target)
        self.assertEqual(0, code, output)
        self.assertEqual(["beta"], self.downloads)
        self.assertIn("alpha version 1.0", output)
        self.assertIn("beta version 2.0", output)

    def test_a9_a_failing_download_is_tried_three_times(self):
        """A9: tools tries a failing download three times, then exits 1 naming the tool."""
        self.served["alpha"] = OSError("connection reset")
        code, output = self.main("tools", "--dir", self.target)
        self.assertEqual(1, code, output)
        self.assertEqual(3, self.downloads.count("alpha"))
        self.assertIn("alpha", output)
        self.assertFalse([c for c in self.runs if "alpha" in " ".join(c)])


def ssh_audit_report(entry):
    return {
        "banner": {"raw": entry["identification"], "protocol": entry["identification"].split("-")[1]},
        "kex": [{"algorithm": name} for name in entry["kex"]],
        "key": [{"algorithm": name} for name in entry["hostKeys"]],
        "enc": [{"algorithm": name} for name in entry["ciphers"]],
        "mac": [{"algorithm": name} for name in entry["macs"]],
    }


class A9Offers(AuditCase):
    def setUp(self):
        super().setUp()
        self.committed = read_json(os.path.join(REMOTE, "offers.json"))
        self.offers = copy.deepcopy(self.committed)
        self.record = os.path.join(self.directory, "offers.json")
        shutil.copyfile(os.path.join(REMOTE, "offers.json"), self.record)
        self.audit.RECORD = self.record
        self.servers_file = os.path.join(self.directory, "servers.json")
        ports = {service: 41000 + i for i, service in enumerate(SERVICES)}
        self.by_port = {str(port): service for service, port in ports.items()}
        servers = [
            {"id": s, "software": SERVICES[s][0], "version": SERVICES[s][1], "host": "127.0.0.1", "port": ports[s], "user": "darkraise",
             "password": "x", "keyFile": "k", "hostKeys": []}
            for s in SERVICES
        ]  # fmt: skip
        with open(self.servers_file, "w", encoding="utf-8") as f:
            json.dump(servers, f)
        self.scanned = os.path.join(self.directory, "scanned.json")
        self.audit.run = self.scan

    def scan(self, command, seconds, **options):
        joined = " ".join(command)
        service = next(s for p, s in self.by_port.items() if re.search(rf"(?<!\d){p}(?!\d)", joined))
        entry = self.offers[service]
        if "-connect" in command or "terrapin" in joined.lower():
            report = {"Banner": entry["identification"], "SupportsStrictKex": entry["strictKex"], "Vulnerable": False,
                      "SupportsChaCha20": True, "SupportsCbcEtm": False}  # fmt: skip
        else:
            report = ssh_audit_report(entry)
        return subprocess.CompletedProcess(command, 0, json.dumps(report), "")

    def offers_main(self, *extra):
        return self.main("offers", "--servers", self.servers_file, "--tools", self.directory, "--scanned", self.scanned, *extra)

    def record_bytes(self):
        with open(self.record, "rb") as f:
            return f.read()

    def test_a9_offers_exits_0_when_the_scan_equals_the_record(self):
        """A9: offers exits 0 when the lists, identification lines and strict-key-exchange flags equal the record, and writes --scanned."""
        before = self.record_bytes()
        code, output = self.offers_main()
        self.assertEqual(0, code, output)
        self.assertEqual(self.committed, read_json(self.scanned))
        self.assertEqual(before, self.record_bytes())

    def test_a9_offers_exits_1_naming_each_server_and_list_that_differs(self):
        """A9: offers exits 1 naming each server and list that differs, writes --scanned, and leaves the record alone."""
        before = self.record_bytes()
        self.offers["openssh-8.9"]["ciphers"] = self.offers["openssh-8.9"]["ciphers"][1:]
        self.offers["dropbear-2026.94"]["macs"] = self.offers["dropbear-2026.94"]["macs"] + ["hmac-sha2-512"]
        self.offers["openssh-10.6"]["strictKex"] = False
        code, output = self.offers_main()
        self.assertEqual(1, code, output)
        self.assertRegex(output, r"openssh-8\.9[^\n]*ciphers")
        self.assertRegex(output, r"dropbear-2026\.94[^\n]*macs")
        self.assertIn("openssh-10.6", output)
        self.assertNotRegex(output, r"openssh-8\.9[^\n]*\bmacs\b")
        self.assertEqual(self.offers["openssh-8.9"]["ciphers"], read_json(self.scanned)["openssh-8.9"]["ciphers"])
        self.assertEqual(before, self.record_bytes())

    def test_a9_offers_exits_1_on_a_missing_record_and_still_writes_the_scan(self):
        """A9: offers exits 1 naming a missing record and still writes --scanned."""
        os.remove(self.record)
        code, output = self.offers_main()
        self.assertEqual(1, code, output)
        self.assertIn("offers.json", output)
        self.assertEqual(set(SERVICES), set(read_json(self.scanned)))
        self.assertFalse(os.path.exists(self.record))

    def test_a9_only_write_replaces_the_record(self):
        """A9: offers replaces the record only with --write."""
        self.offers["openssh-8.9"]["kex"] = ["curve25519-sha256"]
        code, output = self.offers_main("--write")
        self.assertEqual(0, code, output)
        self.assertEqual(["curve25519-sha256"], read_json(self.record)["openssh-8.9"]["kex"])
        self.assertEqual(read_json(self.scanned), read_json(self.record))


def post_quantum(name):
    return name.startswith(("mlkem", "sntrup"))


def strict(entry):
    marker = STRICT_KEX_SERVER in entry["kex"]
    if "strictKex" in entry:
        assert entry["strictKex"] == marker, f"strictKex {entry['strictKex']} but the marker is {'' if marker else 'not '}offered"
    return marker


class A10Record(unittest.TestCase):
    def record(self):
        return read_json(os.path.join(REMOTE, "offers.json"))

    def test_a10_the_record_holds_exactly_the_compose_services(self):
        """A10: offers.json holds an entry for every service of the compose file and for no other id."""
        self.assertEqual(set(read_json(os.path.join(REMOTE, "compose.yml"))["services"]), set(self.record()))

    def test_a10_what_each_server_offers(self):
        """A10: 10.6 offers mlkem768x25519-sha256 and strict kex; 8.9 no strict kex, no ML-KEM, no post-quantum first; Dropbear strict kex, but not the legacy release."""
        record = self.record()
        newest = record["openssh-10.6"]
        self.assertIn("mlkem768x25519-sha256", newest["kex"])
        self.assertTrue(strict(newest))
        old = record["openssh-8.9"]
        self.assertFalse(strict(old))
        self.assertFalse([k for k in old["kex"] if "mlkem" in k.lower() or "ml-kem" in k.lower()])
        self.assertFalse(post_quantum(old["kex"][0]), old["kex"][0])
        self.assertTrue(strict(record["dropbear-2026.94"]))
        self.assertFalse(strict(record["dropbear-2013.60"]))

    def test_a10_a_legacy_release_shares_nothing_with_modern_but_the_counter_mode(self):
        """A10: a server of the legacy profile has no key exchange, no host key algorithm, no AEAD cipher and no MAC of Modern, and has its counter mode."""
        for service in LEGACY:
            with self.subTest(service):
                entry = self.record()[service]
                self.assertEqual(set(), MODERN_KEX & set(entry["kex"]))
                self.assertEqual(set(), MODERN_HOST_KEYS & set(entry["hostKeys"]))
                self.assertEqual(set(), MODERN_AEAD & set(entry["ciphers"]))
                self.assertEqual(set(), MODERN_MACS & set(entry["macs"]))
                self.assertTrue(MODERN_CTR & set(entry["ciphers"]))

    def test_a10_every_other_server_shares_a_kex_a_host_key_and_a_usable_cipher_with_modern(self):
        """A10: every server that is no legacy release shares with Modern at least one key exchange, one host key algorithm and one usable cipher."""
        for service, entry in self.record().items():
            if service in LEGACY:
                continue
            with self.subTest(service):
                self.assertTrue(MODERN_KEX & set(entry["kex"]), "no key exchange of Modern")
                self.assertTrue(MODERN_HOST_KEYS & set(entry["hostKeys"]), "no host key algorithm of Modern")
                aead = {c for c in entry["ciphers"] if c in MODERN_AEAD and (c != "chacha20-poly1305@openssh.com" or strict(entry))}
                counter = {c for c in entry["ciphers"] if c in MODERN_CTR} if MODERN_MACS & set(entry["macs"]) else set()
                self.assertTrue(aead | counter, "no usable cipher of Modern")


class A12ClientAudit(AuditCase):
    def setUp(self):
        super().setUp()
        self.stand_in = read_json(os.path.join(FIXTURES, "ssh-audit-client.json"))
        self.terrapin = read_json(os.path.join(FIXTURES, "terrapin-scanner-client.json"))
        self.reports = {"ssh-audit": json.dumps(self.stand_in), "terrapin": json.dumps(self.terrapin)}
        self.behaviour = {"ssh-audit": "report", "terrapin": "report"}
        self.client_code = 0
        self.client_runs = []
        self.audit.start = self.start_tool
        self.audit.run = self.run_client

    def start_tool(self, command):
        name = "terrapin" if "-listen" in command else "ssh-audit"
        port = next(int(m.group(1)) for w in command for m in [re.fullmatch(r"(?:127\.0\.0\.1:)?(\d{2,5})", w)] if m)
        handle = FakeListener(name, port, self.behaviour[name], self.reports[name])
        self.addCleanup(handle.close)
        return handle

    def run_client(self, command, seconds, **options):
        self.client_runs.append(list(command))
        return subprocess.CompletedProcess(command, self.client_code, "", "kex_exchange_identification: Connection closed")

    def client(self):
        report = os.path.join(self.directory, "client-report.txt")
        return self.main("client", "--tools", self.directory, "--report", report, "--",
                         "ssh", "-F", "none", "-p", "{port}", "-o", "BatchMode=yes", "127.0.0.1")  # fmt: skip

    def altered(self, change):
        report = copy.deepcopy(self.stand_in)
        change(report)
        self.reports["ssh-audit"] = json.dumps(report)

    def test_a12_the_stand_ins_recorded_offer_reports_nothing(self):
        """A12: the never-offered rule reports nothing for the stand-in's own recorded offer, and the client's exit code changes nothing."""
        for exit_code in (0, 255):
            with self.subTest(exit_code=exit_code):
                self.client_code = exit_code
                code, output = self.client()
                self.assertEqual(0, code, output)
        self.assertTrue(all("{port}" not in " ".join(c) for c in self.client_runs))

    def test_a12_each_forbidden_name_is_reported(self):
        """A12: none cipher, none MAC, CBC, arcfour, 3DES, ssh-dss and its certificate form, an MD5 MAC, a GSSAPI kex and protocol 1 are each reported."""
        cases = {
            "cipher none": ("enc", "none"),
            "MAC none": ("mac", "none"),
            "a CBC cipher": ("enc", "aes256-cbc"),
            "an arcfour cipher": ("enc", "arcfour256"),
            "a 3DES cipher": ("enc", "3des-ctr"),
            "ssh-dss": ("key", "ssh-dss"),
            "ssh-dss certificate": ("key", "ssh-dss-cert-v01@openssh.com"),
            "an MD5 MAC": ("mac", "hmac-md5-etm@openssh.com"),
            "a GSSAPI key exchange": ("kex", "gss-group14-sha256-toWM5Slw5Ew8Mqkay+al2g=="),
        }
        for name, (field, algorithm) in cases.items():
            for exit_code in (0, 255):
                with self.subTest(name, exit_code=exit_code):
                    self.client_code = exit_code
                    self.altered(lambda r: r[field].append({"algorithm": algorithm}))
                    code, output = self.client()
                    self.assertEqual(1, code, output)
                    self.assertIn(algorithm, output)
                    self.assertIn("ssh-audit", output)

        with self.subTest("protocol 1"):
            def protocol_1(report):
                report["banner"].update(raw="SSH-1.5-OpenSSH_9.6p1", protocol="1.5", software="OpenSSH_9.6p1")

            self.altered(protocol_1)
            code, output = self.client()
            self.assertEqual(1, code, output)
            self.assertIn("1.5", output)

    def test_a12_a_vulnerable_terrapin_report_is_bad(self):
        """A12: the Terrapin verdict is bad for a report that says vulnerable."""
        report = dict(self.terrapin, Vulnerable=True, SupportsStrictKex=False)
        self.reports["terrapin"] = json.dumps(report)
        code, output = self.client()
        self.assertEqual(1, code, output)
        self.assertRegex(output.lower(), r"terrapin")

    def test_a12_listener_failures_exit_1_naming_the_tool(self):
        """A12: client exits 1 naming the tool when no client reaches its listener in time, when it exits before listening, or when its output is not JSON."""
        for tool, label in (("ssh-audit", "ssh-audit"), ("terrapin", "terrapin")):
            for behaviour in ("never reached", "exits before listening", "not JSON"):
                with self.subTest(tool=tool, behaviour=behaviour):
                    self.behaviour = {"ssh-audit": "report", "terrapin": "report", tool: behaviour}
                    code, output = self.client()
                    self.assertEqual(1, code, output)
                    self.assertIn(label, output.lower())
                    other = "terrapin" if tool == "ssh-audit" else "ssh-audit"
                    self.assertNotRegex(output.lower(), rf"audit\.py: {other}", output)


class FakeListener:
    """A tool listener behind audit.py's `start` seam: binds its port unless it exits first, then reports."""

    def __init__(self, name, port, behaviour, report):
        self.behaviour = behaviour
        self.report = report
        self.socket = None
        self.running = behaviour != "exits before listening"
        if self.running:
            self.socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            self.socket.bind(("127.0.0.1", port))
            self.socket.listen(1)

    def alive(self):
        return self.running

    def wait(self, seconds):
        if self.behaviour == "never reached":
            raise TimeoutError(f"still running after {seconds} s")
        self.running = False
        self.close()
        if self.behaviour == "exits before listening":
            return 1, "", "panic: listen tcp: address already in use"
        if self.behaviour == "not JSON":
            return 0, "Waiting for connection...\nnot a JSON document\n", ""
        return 0, self.report, ""

    def stop(self):
        self.running = False
        self.close()

    def close(self):
        if self.socket is not None:
            self.socket.close()
            self.socket = None


class A11OffersOnThePushRun(unittest.TestCase):
    def test_a11_the_remote_offers_step_is_green_and_the_artifact_is_uploaded(self):
        """A11: on the push run the Remote offers step is green and remote-offers is uploaded."""
        run = push_run(LAST_PUSH_RUN)
        steps = linux_steps(run)
        self.assertEqual("success", steps["Remote offers"])
        self.assertEqual("success", steps["Upload remote offers"])
        self.assertIn("remote-offers", run["artifacts"])
        self.assertTrue(any("every server offers what" in line and "offers.json" in line for line in run["linuxLog"]))


class A13SupportProject(unittest.TestCase):
    PROJECT = os.path.join("tests", "Darkraise.Remote.Testing", "Darkraise.Remote.Testing.csproj")

    def test_a13_the_project_file_keeps_the_four_rules(self):
        """A13: no PackageReference, no project reference but Darkraise, IsAotCompatible and TreatWarningsAsErrors."""
        root = ElementTree.fromstring(read_text(os.path.join(ROOT, self.PROJECT)))
        self.assertEqual([], root.findall(".//PackageReference"))
        references = [e.get("Include", "").replace("\\", "/") for e in root.findall(".//ProjectReference")]
        self.assertEqual(1, len(references), references)
        self.assertTrue(references[0].endswith("src/Darkraise/Darkraise.csproj"), references)
        for name in ("IsAotCompatible", "TreatWarningsAsErrors"):
            self.assertEqual(["true"], [e.text.strip().lower() for e in root.findall(f".//{name}")], name)

    def run_tool_test(self, project_text):
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        os.makedirs(os.path.join(root, "tools", "tests"))
        shutil.copyfile(os.path.join(ROOT, "tools", "tests", "test_remote_support_project.py"), os.path.join(root, "tools", "tests", "test_remote_support_project.py"))
        target = os.path.join(root, self.PROJECT)
        os.makedirs(os.path.dirname(target))
        with open(target, "w", encoding="utf-8") as f:
            f.write(project_text)
        return subprocess.run(
            [sys.executable, "-m", "unittest", "discover", "-s", os.path.join(root, "tools", "tests"), "-p", "test_remote_support_project.py"],
            capture_output=True, text=True, timeout=120, cwd=root,
        )  # fmt: skip

    def test_a13_the_tool_test_reports_a_copy_that_breaks_each_rule(self):
        """A13: the tool test passes on the project file and reports a copy that breaks each of the four rules."""
        text = read_text(os.path.join(ROOT, self.PROJECT))
        passing = self.run_tool_test(text)
        self.assertEqual(0, passing.returncode, passing.stderr[-2000:])
        breaks = {
            "a PackageReference": text.replace("</Project>", '  <ItemGroup>\n    <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />\n  </ItemGroup>\n</Project>'),
            "a second project reference": text.replace("</Project>", '  <ItemGroup>\n    <ProjectReference Include="../Darkraise.Testing.Support/Darkraise.Testing.Support.csproj" />\n  </ItemGroup>\n</Project>'),
            "IsAotCompatible false": re.sub(r"<IsAotCompatible>\s*true\s*</IsAotCompatible>", "<IsAotCompatible>false</IsAotCompatible>", text),
            "no TreatWarningsAsErrors": re.sub(r"\s*<TreatWarningsAsErrors>\s*true\s*</TreatWarningsAsErrors>", "", text),
        }  # fmt: skip
        for name, broken in breaks.items():
            with self.subTest(name):
                self.assertNotEqual(text, broken)
                result = self.run_tool_test(broken)
                self.assertNotEqual(0, result.returncode, f"{name}: the tool test passed")
                self.assertRegex(result.stderr, r"FAILED \((failures|errors)=")


def workflow(name):
    return read_text(os.path.join(WORKFLOWS, name))


def job_text(text, job):
    match = re.search(rf"^  {re.escape(job)}:\n(.*?)(?=^  [\w-]+:\n|\Z)", text, re.M | re.S)
    assert match, f"no job {job}"
    return match.group(1)


def jobs_of(text):
    """The jobs of a workflow by name, in file order, each as its text."""
    return {name: job_text(text, name) for name in re.findall(r"^  ([\w-]+):$", text.partition("\njobs:\n")[2], re.M)}


def job_value(job, key):
    """The value of a job's own key, a list on the lines below it included, or None."""
    m = re.search(rf"^    {re.escape(key)}:(.*(?:\n      .*)*)", job, re.M)
    return m.group(1).strip() if m else None


def steps_of(text):
    """Each step of a job as a dict: name, id, if, run, uses, env (raw block), text."""
    blocks = re.split(r"^      - ", text, flags=re.M)[1:]
    steps = []
    for block in blocks:
        block = "      - " + block
        step = {"text": block}
        for key in ("name", "id", "if", "uses"):
            m = re.search(rf"^      (?:- )?  ?{key}: (.+)$", block, re.M) or re.search(rf"^(?:      - |        ){key}: (.+)$", block, re.M)
            step[key] = m.group(1).strip() if m else None
        run = re.search(r"^        run: ?(.*)$", block, re.M)
        if run:
            rest = block[run.end() :]
            step["run"] = run.group(1) + "\n" + "\n".join(l for l in rest.splitlines() if l.startswith("          "))
        else:
            step["run"] = ""
        env = re.search(r"^        env:\n((?:          .+\n)+)", block, re.M)
        step["env"] = dict(re.findall(r"^          ([A-Z_]+): (.+)$", env.group(1), re.M)) if env else {}
        steps.append(step)
    return steps


def conjuncts(condition):
    text = condition.strip()
    if text.startswith("${{") and text.endswith("}}"):
        text = text[3:-2]
    return {part.strip() for part in text.split("&&")}


class A16Workflows(unittest.TestCase):
    def setUp(self):
        self.portable = workflow("portable-tests.yml")
        self.jobs = jobs_of(self.portable)
        self.remote = steps_of(self.jobs["remote"])
        self.ci = workflow("ci.yml")
        self.publish = workflow("publish.yml")

    def step(self, name):
        found = [s for s in self.remote if s["name"] == name]
        self.assertEqual(1, len(found), name)
        return found[0]

    def index(self, step):
        return self.remote.index(step)

    def test_a16_ci_passes_remote_and_publish_does_not(self):
        """A16: ci.yml passes remote: ${{ startsWith(github.ref_name, 'feat/remote') }} and publish.yml does not pass remote."""
        self.assertRegex(self.ci, r"(?m)^      remote: \$\{\{ startsWith\(github\.ref_name, 'feat/remote'\) \}\}$")
        self.assertIsNone(re.search(r"(?m)^\s+remote:", self.publish))

    def test_a16_tools_cache_and_start_follow_build_under_the_remote_condition(self):
        """A16: the job runs under inputs.remote; its tools, cache and start steps follow its build and publish under !cancelled() && steps.core-tests.outcome == 'success'."""
        self.assertEqual({"inputs.remote", "(inputs.only == '' || inputs.only == 'remote')"}, conjuncts(job_value(self.jobs["remote"], "if")))
        condition = {"!cancelled()", "steps.core-tests.outcome == 'success'"}
        build = self.step("Build the Remote tests")
        self.assertEqual("core-tests", build["id"])
        self.assertIsNone(build["if"])
        publish = self.step("Publish the Remote tests")
        self.assertEqual("core-tests-aot", publish["id"])
        self.assertGreater(self.index(publish), self.index(build))
        tools = next(s for s in self.remote if "audit.py tools" in s["run"])
        start = next(s for s in self.remote if "servers.py up" in s["run"])
        restores = [s for s in self.remote if (s["uses"] or "").startswith("actions/cache/restore") and "remote-" in s["text"]]
        self.assertEqual(2, len(restores))
        for s in [tools, start, *restores]:
            with self.subTest(s["name"]):
                self.assertGreater(self.index(s), self.index(publish))
                self.assertEqual(condition, conjuncts(s["if"]))

    def test_a16_each_cache_is_restored_before_and_saved_right_after_its_step(self):
        """A16: each cache is restored before the step that uses it and saved right after it under that step's success and a missed restore."""
        for marker, user in (("remote-tools", "audit.py tools"), ("remote-images", "servers.py up")):
            with self.subTest(marker):
                using = next(s for s in self.remote if user in s["run"])
                restore = next(s for s in self.remote if (s["uses"] or "").startswith("actions/cache/restore") and f"{marker}-" in s["text"])
                save = self.remote[self.index(using) + 1]
                self.assertTrue((save["uses"] or "").startswith("actions/cache/save"), save["name"])
                self.assertLess(self.index(restore), self.index(using))
                key = lambda s: re.search(r"key: (.+)", s["text"]).group(1).strip()
                path = lambda s: re.search(r"path: (.+)", s["text"]).group(1).strip()
                self.assertEqual(key(restore), key(save))
                self.assertEqual(path(restore), path(save))
                self.assertIn(marker, path(save))
                parts = conjuncts(save["if"])
                self.assertIn(f"steps.{using['id']}.outcome == 'success'", parts)
                self.assertIn(f"steps.{restore['id']}.outputs.cache-hit != 'true'", parts)

    def test_a16_no_job_waits_for_the_remote_job(self):
        """A16: a red Remote step skips no other suite, which since the split into jobs means that no job needs the remote job."""
        needs = {name: set(re.findall(r"[\w-]+", job_value(job, "needs") or "")) for name, job in self.jobs.items()}
        self.assertTrue(any(needs.values()), "no job of portable-tests.yml needs another, so this test reads nothing")
        self.assertEqual([], [name for name, needed in needs.items() if "remote" in needed])

    def test_a16_the_offers_audit_and_remote_tests_conditions(self):
        """A16: the offers step, the client audit and the two Remote tests steps run under the conditions of §3.7."""
        tools = next(s for s in self.remote if "audit.py tools" in s["run"])["id"]
        start = next(s for s in self.remote if "servers.py up" in s["run"])["id"]
        publish = next(s for s in self.remote if "dotnet publish tests/Darkraise.Core.Tests" in s["run"])["id"]
        self.assertEqual("core-tests-aot", publish)
        expected = {
            "audit.py offers": {"!cancelled()", f"steps.{start}.outcome == 'success'", f"steps.{tools}.outcome == 'success'"},
            "audit.py client": {"!cancelled()", f"steps.{tools}.outcome == 'success'"},
        }
        for marker, condition in expected.items():
            step = next(s for s in self.remote if marker in s["run"])
            self.assertEqual(condition, conjuncts(step["if"]), marker)
        self.assertEqual({"!cancelled()", f"steps.{start}.outcome == 'success'", "steps.core-tests.outcome == 'success'"},
                         conjuncts(self.step("Remote tests (JIT)")["if"]))  # fmt: skip
        self.assertEqual({"!cancelled()", f"steps.{start}.outcome == 'success'", f"steps.{publish}.outcome == 'success'"},
                         conjuncts(self.step("Remote tests (linux-x64)")["if"]))  # fmt: skip
        for name in ("Remote tests (JIT)", "Remote tests (linux-x64)"):
            self.assertGreater(self.index(self.step(name)), self.index(next(s for s in self.remote if "servers.py up" in s["run"])))
        self.assertEqual(1, len([s for s in self.remote if "--scanned" in s["run"] and "audit.py offers" in s["run"]]))
        upload = next(s for s in self.remote if "name: remote-offers" in s["text"])
        self.assertNotIn(f"steps.{tools}", upload["if"] or "")

    def test_a16_the_remote_tests_steps_and_the_two_variables(self):
        """A16: the Remote tests steps filter the trait with --minimum-expected-tests 248, own results directories, and alone set the two variables, equal, naming the compose services."""
        remote = [self.step("Remote tests (JIT)"), self.step("Remote tests (linux-x64)")]
        directories = []
        for s in remote:
            self.assertIn("--trait Category=RemoteServer", s["run"])
            self.assertRegex(s["run"], r"--minimum-expected-tests 248(?!\d)")
            directories.append(re.search(r'--results-directory "?([^"\s]+)', s["run"]).group(1))
        self.assertEqual(2, len(set(directories)))
        everywhere = [s for job in self.jobs.values() for s in steps_of(job)]
        others = [re.search(r'--results-directory "?([^"\s]+)', s["run"]).group(1) for s in everywhere if s not in remote and "--results-directory" in s["run"]]
        self.assertTrue(others)
        self.assertFalse(set(directories) & set(others))
        self.assertEqual(remote[0]["env"]["DARKRAISE_REMOTE_SERVERS"], remote[1]["env"]["DARKRAISE_REMOTE_SERVERS"])
        self.assertEqual(remote[0]["env"]["DARKRAISE_REMOTE_REQUIRE"], remote[1]["env"]["DARKRAISE_REMOTE_REQUIRE"])
        ids = remote[0]["env"]["DARKRAISE_REMOTE_REQUIRE"].split(",")
        self.assertEqual(sorted(read_json(os.path.join(REMOTE, "compose.yml"))["services"]), sorted(i.strip() for i in ids))
        self.assertEqual(len(ids), len(set(ids)))
        for name in ("DARKRAISE_REMOTE_SERVERS", "DARKRAISE_REMOTE_REQUIRE"):
            for file_name, text in (("portable-tests.yml", self.portable), ("ci.yml", self.ci), ("publish.yml", self.publish)):
                expected = 2 if file_name == "portable-tests.yml" else 0
                self.assertEqual(expected, len(re.findall(rf"\b{name}\b", text)), f"{name} in {file_name}")

    def test_a16_the_five_framework_steps_exclude_the_trait_and_print_the_platform_line(self):
        """A16: the five steps that run darkraise-core-tests with a minimum pass --not-trait Category=RemoteServer and one number; the four with a journal print the line of §3.8."""
        # A step that selects one category (the Remote tests, the webview job's) or one namespace (the inference-vulkan job's) has a floor of its own.
        found = {
            (job, s["name"]): s for text in (self.portable, self.ci) for job, body in jobs_of(text).items() for s in steps_of(body)
            if "--minimum-expected-tests" in s["run"] and ("darkraise-core-tests" in s["run"] or "Darkraise.Core.Tests" in s["run"] or "tests_exe" in s["run"])
            and "--trait Category=" not in s["run"] and "--filter " not in s["run"]
        }  # fmt: skip
        self.assertEqual(
            sorted([
                ("framework-jit", "Framework tests (JIT)"),
                ("framework-aot", "Framework tests (linux-x64)"),
                ("framework-coverage", "Framework coverage"),
                ("macos", "Framework tests (JIT)"),
                ("aot-tests", "Framework tests (${{ matrix.rid }})"),
            ]),
            sorted(found),
        )  # fmt: skip
        numbers = set()
        journals = 0
        for key, s in found.items():
            with self.subTest(key):
                self.assertIn("--not-trait Category=RemoteServer", s["run"])
                minimum = re.findall(r"--minimum-expected-tests (\d+|\$\{\{ matrix\.minimum \}\})", s["run"])
                self.assertEqual(1, len(minimum))
                if key[0] in ("framework-aot", "aot-tests"):
                    # Three builds share a native run, each with a floor of its own.
                    self.assertEqual(["${{ matrix.minimum }}"], minimum)
                else:
                    numbers.add(minimum[0])
                journal = re.search(r'--journal "?([^"\s]+)"?', s["run"])
                if journal:
                    journals += 1
                    self.assertRegex(s["run"], rf"grep[^\n]*MLKem\.IsSupported[^\n]*{re.escape(journal.group(1))}")
        self.assertEqual(1, len(numbers), numbers)
        self.assertEqual(4, journals)

    def test_a16_runs_agree_stop_and_summary(self):
        """A16: Remote runs agree compares remote and remote-aot under §3.7 step 9; stop runs under always(), the job's own condition being inputs.remote; Summary lists both suites when their directories exist."""
        start = next(s for s in self.remote if "servers.py up" in s["run"])["id"]
        agree = self.step("Remote runs agree")
        self.assertRegex(agree["run"], r"ci-summary\.py --same-counts remote=\S+ remote-aot=\S+")
        self.assertEqual(
            {"!cancelled()", f"steps.{start}.outcome == 'success'", "steps.core-tests.outcome == 'success'", "steps.core-tests-aot.outcome == 'success'"},
            conjuncts(agree["if"]),
        )
        stop = next(s for s in self.remote if "servers.py down" in s["run"])
        self.assertEqual({"always()"}, conjuncts(stop["if"]))
        summary = self.step("Summary")
        for suite, directory in (("remote", "test-results/remote"), ("remote-aot", "test-results/remote-aot")):
            self.assertRegex(summary["run"], rf'if \[ -d {re.escape(directory)} \]; then suites\+=\(--suite {re.escape(suite)}={re.escape(directory)}\); fi')
        dirs = {re.search(r'test-results/[\w-]+', re.search(r'--results-directory "?([^"\s]+)', self.step(n)["run"]).group(1)).group(0) for n in ("Remote tests (JIT)", "Remote tests (linux-x64)")}
        self.assertEqual({"test-results/remote", "test-results/remote-aot"}, dirs)


def gates():
    text = read_text(os.path.join(ROOT, "docs", "dforge", "gates.md"))
    preamble, _, rest = text.partition("\n## ")
    sections = []
    for chunk in ("## " + rest).split("\n## ")[0:]:
        chunk = chunk[3:] if chunk.startswith("## ") else chunk
        heading, _, body = chunk.partition("\n")
        number, _, title = heading.partition(". ")
        fields, key = {}, None
        for line in body.splitlines():
            m = re.match(r"^(Command|Green|Evidence|Applies|Why|Tier|Budget|Paths|CI): ?(.*)$", line)
            if m:
                key = m.group(1)
                fields[key] = m.group(2)
            elif key and line.startswith("  "):
                fields[key] += " " + line.strip()
        sections.append((number.strip(), title.strip(), {k: plain(v) for k, v in fields.items()}))
    return plain(preamble), sections


def plain(text):
    return re.sub(r"\s+", " ", text.replace("`", "")).strip()


class A18Gates(unittest.TestCase):
    def setUp(self):
        self.preamble, self.sections = gates()
        self.by_number = {number: (title, fields) for number, title, fields in self.sections}

    def test_a18_the_gates_in_order_the_nineteenth_remote_review(self):
        """A18: gates.md holds its gates in order, the nineteenth "Remote review" with the fields of §3.9 and its note."""
        self.assertEqual([str(n) for n in range(1, 21)], [number for number, _, _ in self.sections])
        title, fields = self.by_number["19"]
        self.assertEqual("Remote review", title)
        self.assertEqual("true", fields["Command"])
        self.assertEqual("review", fields["Evidence"])
        self.assertEqual("branch", fields["Tier"])
        self.assertEqual("1s", fields["Budget"])
        self.assertEqual("src/Darkraise/Remote/* src/Darkraise.Win32UI/Remote/* src/Darkraise.Win32UI/Platform/Windows/Remote/*", fields["Paths"])
        self.assertEqual("changes under src/Darkraise/Remote/, src/Darkraise.Win32UI/Remote/ or src/Darkraise.Win32UI/Platform/Windows/Remote/", fields["Applies"])
        self.assertEqual(plain(
            "the reviewer names, for each kernel of Darkraise.Remote.Cryptography the change touches, every line where a secret could reach a branch, "
            "a table index, a division or another variable-time instruction, or that there is none, the line that compares a tag or MAC with "
            "CryptographicOperations.FixedTimeEquals before a byte of the payload is used, and the line that clears each key and intermediate secret; "
            "for each public member the change adds that carries a password, a passphrase or a private key, its type, which is not string; for each log "
            "call and exception message the change adds that carries text a peer supplied, the call that escapes it, and that no payload byte and no "
            "secret is logged at any level; for each path the change adds that can complete a key exchange, the line where the host key verifier is "
            "called before the keys are used; for each hash, MAC or cipher the change names by value or by mode (HashAlgorithmName, CipherMode), that "
            "it is not MD5, that nothing a connection negotiates has CBC, and that SHA-1 is there only for an algorithm that SshAlgorithms.Legacy holds "
            "and Modern does not; and for each type the change adds under src/Darkraise.Win32UI/Remote/ or src/Darkraise.Win32UI/Platform/Windows/Remote/, "
            "the core namespace that declares the contract it implements, and that it references no other Remote namespace but the root; a clause with nothing to "
            "name in the change is satisfied by saying so"), fields["Green"])  # fmt: skip
        self.assertEqual(plain(
            "remote R5 and the constant-time rule of the programme spec's §4.5 are not machine-checked; guard RG6 sees types and not an algorithm named by "
            "value or a cipher's mode; and the guards scan Darkraise.dll only, so the Windows half's rules (§4.2) are seen only by a reviewer."), fields["Why"])  # fmt: skip

    def test_a18_gate_7_holds_the_remote_clauses_and_every_earlier_clause(self):
        """A18: gate 7 keeps title, Command and Evidence, holds every clause it held before and the Remote clauses of §3.9."""
        title, fields = self.by_number["7"]
        self.assertEqual("Untrusted-input contract", title)
        self.assertEqual("true", fields["Command"])
        self.assertEqual("review", fields["Evidence"])
        before_green = [
            "for each such parser or decoder, the reviewer names the line where each declared size is checked against a caller-settable cap before the "
            "allocation it sizes (for a decoder: dimensions, pixel count, frame count, decompressed size, nesting depth; for a database parser: packet, "
            "row and field lengths, and nesting depth or chain length where the format nests or chains, such as array and composite values or page chains",
            "the CancellationToken check in each row, block, object or message loop (a check once per bounded band of rows counts as the row loop's)",
            "for a database parser the line where the command timeout ends the read",
            "and that malformed input fails only with a FileFormatException subclass (a decoder) or a DatabaseException subclass of the data module (a database parser)",
            "and the registered fuzz target that reaches it, which gate 4 covered",
        ]
        remote_green = [
            "for a Remote parser: the identification line and the lines before it, packet, name-list and message lengths, channel, entry and request "
            "counts, key file size and line lengths, each against its RemoteLimits member",
            "packet, message, entry and line loops",
            "for a Remote parser of peer bytes the line where the phase deadline or the keep-alive deadline ends the read",
            "or a RemoteException subclass (a Remote parser)",
        ]
        for clause in before_green + remote_green:
            self.assertIn(plain(clause), fields["Green"])
        for clause in ("a parser or decoder of external input added or changed, a parser of bytes from a database server or a database file under src/Darkraise/Data/ included",
                       ", and a parser of bytes from a peer or a file under src/Darkraise/Remote/"):  # fmt: skip
            self.assertIn(plain(clause), fields["Applies"])
        self.assertIn("R2's three clauses and data R4's", fields["Why"])
        self.assertIn("and remote R4's", fields["Why"])
        self.assertTrue(fields["Why"].endswith("are not all machine-checked."))

    def test_a18_gate_8_holds_the_remote_clauses_and_every_earlier_clause(self):
        """A18: gate 8 keeps title, Command, Evidence and Applies, holds its earlier Green and Why and the Remote clauses of §3.9."""
        title, fields = self.by_number["8"]
        self.assertEqual("Documentation", title)
        self.assertEqual("true", fields["Command"])
        self.assertEqual("review", fields["Evidence"])
        self.assertEqual("a public type added under src/", fields["Applies"])
        self.assertIn(plain(
            "each new public type is in a folder whose .editorconfig makes CS1591 an error, and each new module has a section in its folder's README.md "
            "whose sample equals the test body between // README:<name> and // README:end, checked by a test as CodecDocumentationTests does for "
            "src/Darkraise/Imaging/README.md; for src/Darkraise/Data/ the README is src/Darkraise/Data/README.md: the change that adds the module's first "
            "public type adds its first sample section and the test that holds it, and each later change that adds a public entry point an application "
            "calls first (a driver's source, a provider's Use<Provider> method, the context) adds or extends a section"), fields["Green"])  # fmt: skip
        self.assertIn(plain(
            "; for src/Darkraise/Remote/ the README is src/Darkraise/Remote/README.md: each change that adds a public entry point an application calls "
            "first (a connection, a client, an endpoint, a forward, a store) adds or extends a section"), fields["Green"])  # fmt: skip
        self.assertIn("R7 and data R7", fields["Why"])
        self.assertIn("and remote R3", fields["Why"])

    def test_a18_gates_2_4_and_5_hold_their_remote_why_clauses(self):
        """A18: the Why of gates 2, 4 and 5 hold their Remote clauses."""
        clauses = {
            "2": "remote R1 puts the Remote module in core as well.",
            "4": "remote R4 gives every namespace that parses peer or file bytes a fuzz target (guard RG8); the epic that adds the parser registers it "
                 "as a fuzz. asset, which this gate then reads.",
            "5": "for the Remote module the run, which is the push run of a branch whose name starts with feat/remote (no other branch starts the "
                 "servers), also holds guard rules RG1 to RG8 of src/Darkraise/Remote/INTERNALS.md (remote R1 to R4) and, in its remote job, the "
                 "Category=RemoteServer tests under the JIT and as the NativeAOT binary against the same servers with matching counts and "
                 "the servers' offers equal to the committed record (remote R6 on linux-x64), and the client audit and the Terrapin scan (remote R5, remote R26), which run the module's "
                 "own client and compare what it offers with tools/remote/modern.json.",
        }  # fmt: skip
        for number, clause in clauses.items():
            with self.subTest(gate=number):
                self.assertIn(plain(clause).lower(), self.by_number[number][1]["Why"].lower())

    def test_a18_the_requirement_line_names_the_remote_prefix(self):
        """A18: the requirement line names the remote R<n> prefix."""
        self.assertIn("remote R<n>", self.preamble)
        self.assertIn("docs/dforge/specs/2026-12-07-remote-module-design.md", self.preamble)


class A17RemoteTestsOnThePushRun(unittest.TestCase):
    def test_a17_both_remote_tests_steps_ran_four_tests_and_passed_and_agree(self):
        """A17: Remote tests (JIT) and (linux-x64) each ran four tests against the three servers and passed; Remote runs agree is green."""
        run = push_run(LAST_PUSH_RUN)
        steps = linux_steps(run)
        for name in ("Remote tests (JIT)", "Remote tests (linux-x64)", "Remote runs agree"):
            self.assertEqual("success", steps[name], name)
        rows = {m.group(1): m.groups()[1:] for line in run["linuxLog"] for m in [re.search(r"\| (remote|remote-aot) \| (\d+) \| (\d+) \| (\d+) \| (\d+) \|", line)] if m}
        self.assertEqual(("4", "4", "0", "0"), rows.get("remote"), rows)
        self.assertEqual(("4", "4", "0", "0"), rows.get("remote-aot"), rows)
        required = [line for line in run["linuxLog"] if "DARKRAISE_REMOTE_REQUIRE:" in line]
        self.assertEqual(2, len(required))
        for line in required:
            self.assertEqual(sorted(RECORDED), sorted(line.split("DARKRAISE_REMOTE_REQUIRE:", 1)[1].strip().split(",")))

    def test_a17_the_client_audit_is_green_with_both_verdicts_good(self):
        """A17: the Remote client audit step is green with OpenSSH's client as the stand-in, both tools reached and both verdicts good."""
        run = push_run(LAST_PUSH_RUN)
        steps = linux_steps(run)
        self.assertEqual("success", steps["Remote client audit"])
        self.assertIn("remote-client-audit", run["artifacts"])
        command = [line for line in run["linuxLog"] if "audit.py client" in line]
        self.assertTrue(command and all(" -- ssh -F none " in line for line in command))
        self.assertTrue(any("offers nothing forbidden and is not vulnerable to Terrapin" in line for line in run["linuxLog"]))


class A22StandInSwap(unittest.TestCase):
    TOOL_TEST = os.path.join("tools", "tests", "test_remote_client_swap.py")

    def layout(self, cs_file=None, swap_command=False):
        root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, root, True)
        for relative in (self.TOOL_TEST, os.path.join(".github", "workflows", "portable-tests.yml")):
            os.makedirs(os.path.dirname(os.path.join(root, relative)), exist_ok=True)
            shutil.copyfile(os.path.join(ROOT, relative), os.path.join(root, relative))
        shutil.copytree(os.path.join(ROOT, "src", "Darkraise", "Remote"), os.path.join(root, "src", "Darkraise", "Remote"))
        # The layout states the Ssh folder itself, so the real tree's own state (before or after the swap) does not matter.
        shutil.rmtree(os.path.join(root, "src", "Darkraise", "Remote", "Ssh"), ignore_errors=True)
        if cs_file:
            path = os.path.join(root, "src", "Darkraise", "Remote", "Ssh", *cs_file.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8") as f:
                f.write("namespace Darkraise.Remote.Ssh;\n")
        path = os.path.join(root, ".github", "workflows", "portable-tests.yml")
        text = read_text(path)
        audit = next(s["run"] for s in steps_of(job_text(text, "remote")) if s["name"] == "Remote client audit")
        command = audit.strip().partition(" -- ")[2]
        self.assertTrue(command, "the Remote client audit step has no command after --")
        if not command.startswith("ssh "):
            self.skipTest("the stand-in client audit command is gone: the transport epic swapped it, which A22 allows")
        if swap_command:
            changed = text.replace(f" -- {command}", " -- dotnet tests/Remote.Client/bin/client.dll -p {port}")
            self.assertNotEqual(text, changed)
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                f.write(changed)
        return subprocess.run(
            [sys.executable, "-m", "unittest", "discover", "-s", os.path.join(root, "tools", "tests"), "-p", "test_remote_client_swap.py"],
            capture_output=True, text=True, timeout=120, cwd=root,
        )  # fmt: skip

    def test_a22_the_tool_test_passes_while_ssh_holds_no_cs_file(self):
        """A22: the tool test passes while src/Darkraise/Remote/Ssh holds no .cs file, sub-folders included."""
        result = self.layout()
        self.assertEqual(0, result.returncode, result.stderr[-2000:])

    def test_a22_the_tool_test_reports_the_client_audit_step_once_ssh_holds_a_cs_file(self):
        """A22: the tool test reports the client audit step when Ssh holds a .cs file, in a sub-folder too, and the command still starts with ssh."""
        for cs_file in ("Client.cs", "Transport/Packets/Packet.cs"):
            with self.subTest(cs_file):
                result = self.layout(cs_file)
                self.assertNotEqual(0, result.returncode, "the tool test passed")
                self.assertIn("Remote client audit", result.stderr)
        swapped = self.layout("Transport/Packet.cs", swap_command=True)
        self.assertEqual(0, swapped.returncode, swapped.stderr[-2000:])


if __name__ == "__main__":
    unittest.main()
