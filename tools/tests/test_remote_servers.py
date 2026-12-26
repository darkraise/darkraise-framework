import base64
import contextlib
import copy
import importlib.util
import io
import json
import os
import re
import shutil
import socket
import subprocess
import tempfile
import threading
import time
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REMOTE = os.path.join(TOOLS, "remote")
SCRIPT = os.path.join(REMOTE, "servers.py")
IMAGES = os.path.join(REMOTE, "images")
SERVICES = {
    "openssh-10.6": {"darkraise.software": "openssh", "darkraise.version": "10.6p2", "darkraise.port": "22"},
    "openssh-8.9": {"darkraise.software": "openssh", "darkraise.version": "8.9p1", "darkraise.port": "22"},
    "dropbear-2026.94": {"darkraise.software": "dropbear", "darkraise.version": "2026.94", "darkraise.port": "22"},
    "dropbear-2013.60": {
        "darkraise.software": "dropbear",
        "darkraise.version": "2013.60",
        "darkraise.port": "22",
        "darkraise.profile": "legacy",
    },
}
# The old server: it has one host key, it takes one kind of client key, and OpenSSH's client offers it nothing by default.
OLD = "dropbear-2013.60"
OLD_OPTIONS = ["KexAlgorithms=+diffie-hellman-group14-sha1", "HostKeyAlgorithms=+ssh-rsa", "PubkeyAcceptedAlgorithms=+ssh-rsa"]
OTHER_DIGEST = "0" * 64


def load_script():
    spec = importlib.util.spec_from_file_location("remote_servers", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ComposeRulesTests(unittest.TestCase):
    def setUp(self):
        self.servers = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)

    def test_committed_files_break_no_rule(self):
        document = self.servers.load_compose()
        self.assertEqual([], self.servers.check_compose(document, IMAGES))
        self.assertEqual(set(SERVICES), set(document["services"]))
        for service_id, labels in SERVICES.items():
            self.assertEqual(labels, document["services"][service_id]["labels"])

    def test_each_broken_rule_is_named(self):
        cases = [
            ("unpinned base", self.edit_file("openssh/Dockerfile", self.unpin), "openssh/Dockerfile", "pinned by digest"),
            ("two bases", self.edit_file("dropbear/Dockerfile", self.other_digest), "Dockerfile", "different base"),
            ("http fetch", self.edit_file("openssh/Dockerfile", lambda t: t.replace("https://", "http://")), "openssh/Dockerfile", "https://"),
            ("other host", self.edit_file("openssh/Dockerfile", lambda t: t.replace("cdn.openbsd.org", "mirror.example.org")), "openssh/Dockerfile", "cdn.openbsd.org"),
            ("tar first", self.edit_file("openssh/Dockerfile", self.unpack_first), "openssh/Dockerfile", "before"),
            ("no retry", self.edit_file("dropbear/Dockerfile", lambda t: t.replace("--retry 3 ", "")), "dropbear/Dockerfile", "--retry 3"),
            ("every address", self.edit_service("openssh-10.6", ports=["0.0.0.0::22"]), "openssh-10.6", "127.0.0.1"),
            ("host port", self.edit_service("openssh-10.6", ports=["127.0.0.1:2222:22"]), "openssh-10.6", "host port"),
            ("no memory limit", self.edit_service("openssh-8.9", mem_limit=None), "openssh-8.9", "128m"),
            ("other memory limit", self.edit_service("openssh-8.9", mem_limit="256m"), "openssh-8.9", "128m"),
            ("missing label", self.drop_label("dropbear-2026.94", "darkraise.port"), "dropbear-2026.94", "darkraise.port"),
            ("unknown profile", self.set_label(OLD, "darkraise.profile", "ancient"), OLD, "darkraise.profile ancient"),
            ("empty profile", self.set_label("openssh-8.9", "darkraise.profile", ""), "openssh-8.9", "darkraise.profile"),
            ("health without SSH-2.0-", self.edit_health("openssh-10.6", "^SSH-2.0-", "SSH"), "openssh-10.6", "SSH-2.0-"),
            ("health without 127.0.0.1", self.edit_health("openssh-10.6", "127.0.0.1", "localhost"), "openssh-10.6", "127.0.0.1"),
            ("short start period", self.edit_start_period("openssh-10.6", "60s"), "openssh-10.6", "start_period"),
            ("service volume", self.edit_service("openssh-10.6", volumes=["data:/home/darkraise"]), "openssh-10.6", "volume"),
            ("named volume", self.add_named_volume, "compose.yml", "volume"),
            ("no password", self.edit_service("dropbear-2026.94", environment={}), "dropbear-2026.94", "DARKRAISE_PASSWORD"),
        ]
        for setting in ("KexAlgorithms", "Ciphers", "MACs", "HostKeyAlgorithms", "MaxStartups", "PerSourcePenalties"):
            cases.append((setting, self.add_file("openssh/sshd_config", f"{setting} anything\n"), "openssh/sshd_config", setting))
        for option in ("MAX_UNAUTH_PER_IP", "MAX_UNAUTH_CLIENTS"):
            cases.append((option, self.add_file("dropbear/localoptions.h", f"#define {option} 5\n"), "dropbear/localoptions.h", option))

        for name, alter, where, rule in cases:
            with self.subTest(name):
                problems = self.problems_after(alter)
                self.assertEqual(1, len(problems), problems)
                self.assertIn(where, problems[0])
                self.assertIn(rule, problems[0])

    def test_the_profile_may_be_named_or_left_out(self):
        for name, alter in (
            ("modern", self.set_label("openssh-8.9", "darkraise.profile", "modern")),
            ("legacy", self.set_label("openssh-8.9", "darkraise.profile", "legacy")),
            ("left out", self.drop_label(OLD, "darkraise.profile")),
        ):
            with self.subTest(name):
                self.assertEqual([], self.problems_after(alter))

    def problems_after(self, alter):
        images = os.path.join(self.directory, "images")
        shutil.rmtree(images, ignore_errors=True)
        shutil.copytree(IMAGES, images)
        document = copy.deepcopy(self.servers.load_compose())
        alter(document, images)
        return self.servers.check_compose(document, images)

    @staticmethod
    def unpin(text):
        return re.sub(r"@sha256:[0-9a-f]{64}", "", text)

    @staticmethod
    def other_digest(text):
        return re.sub(r"@sha256:[0-9a-f]{64}", "@sha256:" + OTHER_DIGEST, text)

    @staticmethod
    def unpack_first(text):
        lines = text.split("\n")
        check = next(i for i, line in enumerate(lines) if "sha256sum -c" in line)
        lines[check], lines[check + 1] = lines[check + 1], lines[check]
        return "\n".join(lines)

    @staticmethod
    def edit_file(relative, change):
        def alter(document, images):
            path = os.path.join(images, *relative.split("/"))
            with open(path, encoding="utf-8", newline="") as f:
                text = f.read()
            changed = change(text)
            assert changed != text, relative
            with open(path, "w", encoding="utf-8", newline="") as f:
                f.write(changed)

        return alter

    @staticmethod
    def add_file(relative, text):
        def alter(document, images):
            with open(os.path.join(images, *relative.split("/")), "w", encoding="utf-8") as f:
                f.write(text)

        return alter

    @staticmethod
    def edit_service(service_id, **values):
        def alter(document, images):
            service = document["services"][service_id]
            for key, value in values.items():
                if value is None:
                    service.pop(key, None)
                else:
                    service[key] = value

        return alter

    @staticmethod
    def drop_label(service_id, label):
        def alter(document, images):
            del document["services"][service_id]["labels"][label]

        return alter

    @staticmethod
    def set_label(service_id, label, value):
        def alter(document, images):
            document["services"][service_id]["labels"][label] = value

        return alter

    @staticmethod
    def edit_health(service_id, old, new):
        def alter(document, images):
            healthcheck = document["services"][service_id]["healthcheck"]
            healthcheck["test"] = [part.replace(old, new) for part in healthcheck["test"]]

        return alter

    @staticmethod
    def edit_start_period(service_id, value):
        def alter(document, images):
            document["services"][service_id]["healthcheck"]["start_period"] = value

        return alter

    @staticmethod
    def add_named_volume(document, images):
        document["volumes"] = {"data": {}}


class ImageTagTests(unittest.TestCase):
    def setUp(self):
        self.servers = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)

    def copy_tree(self, name):
        root = os.path.join(self.directory, name)
        remote = os.path.join(root, "tools", "remote")
        shutil.copytree(IMAGES, os.path.join(remote, "images"))
        shutil.copyfile(os.path.join(REMOTE, "compose.yml"), os.path.join(remote, "compose.yml"))
        return root

    @staticmethod
    def flip_last_byte(path):
        with open(path, "rb") as f:
            data = bytearray(f.read())
        data[-1] ^= 0x01
        with open(path, "wb") as f:
            f.write(bytes(data))

    def test_one_changed_byte_changes_the_tag(self):
        first, second = self.copy_tree("first"), self.copy_tree("second")
        tag = self.servers.image_tag(first)
        self.assertRegex(tag, r"^[0-9a-f]{12}$")
        self.assertEqual(tag, self.servers.image_tag(second))

        dockerfile = os.path.join(second, "tools", "remote", "images", "dropbear", "Dockerfile")
        self.flip_last_byte(dockerfile)
        self.assertNotEqual(tag, self.servers.image_tag(second))
        self.flip_last_byte(dockerfile)
        self.assertEqual(tag, self.servers.image_tag(second))

        self.flip_last_byte(os.path.join(second, "tools", "remote", "compose.yml"))
        self.assertNotEqual(tag, self.servers.image_tag(second))


class ListTests(unittest.TestCase):
    def test_list_prints_the_services_without_docker(self):
        servers = load_script()

        def refuse(command, seconds, **options):
            raise AssertionError(f"list ran {command}")

        servers.run = refuse
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            code = servers.main(["list"])
        self.assertEqual(0, code)
        expected = [
            f"{service_id} {labels['darkraise.software']} {labels['darkraise.version']} {labels['darkraise.port']}"
            for service_id, labels in SERVICES.items()
        ]
        self.assertEqual(expected, output.getvalue().splitlines())


ROOT = os.path.dirname(TOOLS)
PORTS = {"openssh-10.6": 49180, "openssh-8.9": 49181, "dropbear-2026.94": 49182, OLD: 49183}
HOST_KEY_NAMES = {"ed25519": "ssh-ed25519", "ecdsa": "ecdsa-sha2-nistp256", "rsa": "ssh-rsa"}
COMPOSE_PREFIX = ["docker", "compose", "-p"]
HOST_PORT = re.compile(r"^((\d{1,3}\.){3}\d{1,3}:)?\d+:\d+$")


def fake_host_key(service_id, kind):
    return base64.b64encode(f"{service_id} {kind}".encode("utf-8")).decode("ascii")


def fake_client_key(kind):
    return f"ssh-{kind} AAAAclient{kind} darkraise-remote\n"


def host_key_types(service_id):
    return ["ssh-rsa"] if service_id == OLD else ["ssh-ed25519", "ecdsa-sha2-nistp256", "ssh-rsa"]


def identification(service_id):
    labels = SERVICES[service_id]
    if labels["darkraise.software"] == "openssh":
        return f"SSH-2.0-OpenSSH_{labels['darkraise.version']}"
    return f"SSH-2.0-dropbear_{labels['darkraise.version']}"


class FakeHost:
    """Answers the seam `run` by command prefix and records (command, seconds, options) for every call."""

    def __init__(self, servers, images_present=False):
        self.servers = servers
        self.calls = []
        self.images_present = images_present
        self.load_code = 0
        self.load_restores = True
        self.build_code = 0
        self.build_output = "built\n"
        self.up_times_out = False
        self.up_raises = None
        self.save_code = 0
        self.down_output = ""
        self.password_proof_code = 0
        self.without_host_keys = set()
        self.identifications = {PORTS[service_id]: identification(service_id) for service_id in SERVICES}
        self.missing_tools = set()
        self.unhealthy = set()

    def install(self):
        self.servers.run = self.run
        self.servers.which = lambda tool: None if tool in self.missing_tools else f"/usr/bin/{tool}"
        self.servers.read_identification = lambda host, port, seconds: self.identifications[port]

    def run(self, command, seconds, **options):
        self.calls.append((list(command), seconds, options))
        code, output = self.answer(list(command), options)
        return subprocess.CompletedProcess(command, code, output, None)

    def answer(self, command, options):
        if command[:3] == ["docker", "image", "inspect"]:
            return (0 if self.images_present else 1), ""
        if command[:2] == ["docker", "load"]:
            if self.load_code == 0 and self.load_restores:
                self.images_present = True
            return self.load_code, ""
        if command[:2] == ["docker", "save"]:
            if self.save_code:
                with open(command[command.index("-o") + 1], "w", encoding="utf-8") as f:
                    f.write("partial")
            return self.save_code, ""
        if command[:2] == ["docker", "inspect"]:
            return 0, "".join(self.state(name) + "\n" for name in command[4:])
        if command[:3] == COMPOSE_PREFIX:
            return self.compose(command[6:], options)
        if command[0] == "ssh-keygen":
            key = command[command.index("-f") + 1]
            public = fake_client_key(command[command.index("-t") + 1])
            for path, text in ((key, "private\n"), (key + ".pub", public)):
                with open(path, "w", encoding="utf-8") as f:
                    f.write(text)
            return 0, ""
        if command == ["ssh", "-V"]:
            return 0, "OpenSSH_9.6p1 Ubuntu-3ubuntu13, OpenSSL 3.0.13 30 Jan 2024\n"
        if command[0] == "ssh":
            if "PreferredAuthentications=password" in command and self.password_proof_code:
                return self.password_proof_code, "darkraise@127.0.0.1: Permission denied (password).\n"
            return 0, ""
        raise AssertionError(f"unexpected command {command}")

    def compose(self, arguments, options):
        verb = arguments[0]
        if verb == "build":
            return self.build_code, self.build_output
        if verb == "up":
            if self.up_times_out:
                raise subprocess.TimeoutExpired(arguments, 1)
            if self.up_raises is not None:
                raise self.up_raises
            return 0, ""
        if verb == "exec":
            service_id = arguments[2]
            if "authorized_keys" in arguments[-1]:
                return 0, ""
            return self.host_keys(service_id, arguments[-1])
        if verb == "port":
            return 0, f"127.0.0.1:{PORTS[arguments[1]]}\n"
        if verb == "ps":
            return 0, "".join(
                json.dumps({"Service": service_id, "Name": f"container-{service_id}"}) + "\n" for service_id in SERVICES
            )
        if verb == "logs":
            return 0, "".join(f"log of {arguments[-1]} line {n}\n" for n in range(50))
        if verb == "down":
            return 0, self.down_output
        raise AssertionError(f"unexpected compose call {arguments}")

    def host_keys(self, service_id, command):
        """The keys that the command names, in the words of the software; one that the server has not got is an error."""
        is_openssh = SERVICES[service_id]["darkraise.software"] == "openssh"
        listed = re.findall(r"ssh_host_(\w+?)_key\.pub", command) if is_openssh else re.search(r"for t in ([\w ]+);", command)[1].split()
        code, lines = 0, []
        for kind in (HOST_KEY_NAMES[name] for name in listed):
            if kind not in host_key_types(service_id) or service_id in self.without_host_keys:
                code = 1
                lines.append("Failed reading the key")
                continue
            code = 0
            key = f"{kind} {fake_host_key(service_id, kind)} root@host"
            lines += [key] if is_openssh else ["Public key portion is:", key, "Fingerprint: sha256:xyz"]
        return code, "".join(line + "\n" for line in lines)

    def state(self, name):
        service_id = name[len("container-") :]
        healthy = service_id not in self.unhealthy
        probe = {
            "Start": "2026-12-09T10:00:05.1Z",
            "End": "2026-12-09T10:00:07.312345678Z",
            "ExitCode": 0 if healthy else 1,
            "Output": f"probe output for {service_id}",
        }
        return json.dumps(
            {
                "Status": "running",
                "StartedAt": "2026-12-09T10:00:00.000000000Z",
                "Health": {"Status": "healthy" if healthy else "starting", "Log": [probe]},
            }
        )

    def commands(self):
        return [command for command, _, _ in self.calls]

    def compose_calls(self, verb=None):
        return [
            (command, seconds, options)
            for command, seconds, options in self.calls
            if command[:3] == COMPOSE_PREFIX and (verb is None or command[6] == verb)
        ]

    def first(self, predicate):
        return next(index for index, command in enumerate(self.commands()) if predicate(command))


class ServersScriptTest(unittest.TestCase):
    def setUp(self):
        self.servers = load_script()
        self.host = FakeHost(self.servers)
        self.host.install()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)
        self.out = os.path.join(self.directory, "servers.json")
        self.keys = self.out + ".keys"
        self.tag = self.servers.image_tag(ROOT)

    def main(self, *arguments):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = self.servers.main(list(arguments))
        return code, output.getvalue()

    def up(self, *arguments):
        return self.main("up", "--out", self.out, *arguments)

    def assert_compose_calls_carry_the_tag(self):
        calls = self.host.compose_calls()
        self.assertTrue(calls)
        for command, _, options in calls:
            self.assertEqual(self.tag, (options.get("env") or {}).get("DARKRAISE_REMOTE_TAG"), command)

    def assert_cleaned_up(self, code):
        self.assertEqual(1, code)
        self.assertTrue(any(command[6:] == ["down", "-v"] for command, _, _ in self.host.compose_calls("down")))
        self.assertFalse(os.path.exists(self.out))
        self.assertFalse(os.path.exists(self.keys))


class UpTests(ServersScriptTest):
    def test_up_starts_proves_and_announces(self):
        code, output = self.up()
        self.assertEqual(0, code, output)
        self.assert_compose_calls_carry_the_tag()
        commands = self.host.commands()
        project = self.servers.default_project(os.environ, ROOT)
        compose = ["docker", "compose", "-p", project, "-f", "tools/remote/compose.yml"]

        lookup = self.host.first(lambda c: c[:3] == ["docker", "image", "inspect"])
        self.assertEqual({f"darkraise-remote/{s}:{self.tag}" for s in SERVICES}, set(commands[lookup][5:]))
        keygen = [c for c in commands if c[0] == "ssh-keygen"]
        end = ["-N", "", "-C", "darkraise-remote", "-f"]
        self.assertEqual(
            [
                ["ssh-keygen", "-q", "-t", "ed25519", *end, os.path.join(self.keys, "client_ed25519")],
                ["ssh-keygen", "-q", "-t", "rsa", "-b", "2048", *end, os.path.join(self.keys, "client_rsa")],
            ],
            keygen,
        )
        start = commands.index(compose + ["up", "-d", "--wait"])
        first_exec = self.host.first(lambda c: c[:3] == COMPOSE_PREFIX and c[6] == "exec")
        first_port = self.host.first(lambda c: c[:3] == COMPOSE_PREFIX and c[6] == "port")
        first_proof = self.host.first(lambda c: c[0] == "ssh" and c[-1] == "true")
        self.assertLess(lookup, commands.index(keygen[0]))
        self.assertLess(commands.index(keygen[-1]), start)
        self.assertLess(start, first_exec)
        self.assertLess(first_exec, first_port)
        self.assertLess(first_port, first_proof)

        known_hosts = os.path.join(self.keys, "known_hosts")
        with open(known_hosts, encoding="utf-8") as f:
            entries = f.read().splitlines()
        for service_id in SERVICES:
            client_key = "rsa" if service_id == OLD else "ed25519"
            execs = [c for c, _, o in self.host.compose_calls("exec") if c[8] == service_id]
            installs = [c for c, _, o in self.host.compose_calls("exec") if c[8] == service_id and "authorized_keys" in c[-1]]
            self.assertEqual(2, len(execs))
            self.assertEqual(1, len(installs))
            install_input = next(o["input"] for c, _, o in self.host.compose_calls("exec") if c == installs[0])
            self.assertEqual(fake_client_key(client_key), install_input)
            self.assertEqual(
                [f"{service_id} {kind} {fake_host_key(service_id, kind)}" for kind in host_key_types(service_id)],
                [e for e in entries if e.split()[0] == service_id],
            )
            self.assertEqual(1, len([c for c in commands if c[:3] == COMPOSE_PREFIX and c[6:8] == ["port", service_id]]))

            proofs = [(c, o) for c, _, o in self.host.calls if c[0] == "ssh" and c[-1] == "true" and f"HostKeyAlias={service_id}" in c]
            self.assertEqual(2, len(proofs))
            for command, options in proofs:
                for option in ("StrictHostKeyChecking=yes", f"UserKnownHostsFile={known_hosts}"):
                    self.assertIn(option, command)
                self.assertEqual(["-F", "none"], command[1:3])
                algorithms = [command[i + 1] for i, word in enumerate(command) if word == "-o" and "Algorithms=" in command[i + 1]]
                self.assertEqual(OLD_OPTIONS if service_id == OLD else [], algorithms)
                self.assertEqual(str(PORTS[service_id]), command[command.index("-p") + 1])
                self.assertEqual(subprocess.DEVNULL, options.get("stdin"))
            by_key = next(c for c, _ in proofs if "PreferredAuthentications=publickey" in c)
            for option in ("BatchMode=yes", "IdentitiesOnly=yes"):
                self.assertIn(option, by_key)
            self.assertEqual(os.path.join(self.keys, f"client_{client_key}"), by_key[by_key.index("-i") + 1])
            by_password, password_options = next((c, o) for c, o in proofs if "PreferredAuthentications=password" in c)
            for option in ("BatchMode=no", "PubkeyAuthentication=no", "NumberOfPasswordPrompts=1"):
                self.assertIn(option, by_password)
            self.assertEqual(os.path.join(self.keys, "askpass"), password_options["env"]["SSH_ASKPASS"])
            self.assertEqual("force", password_options["env"]["SSH_ASKPASS_REQUIRE"])

        with open(self.out, encoding="utf-8") as f:
            announced = json.load(f)
        self.assertEqual(list(SERVICES), [entry["id"] for entry in announced])
        for entry in announced:
            labels = SERVICES[entry["id"]]
            self.assertEqual(
                {"id", "software", "version", "profile", "host", "port", "user", "password", "keyFile", "hostKeys"}, set(entry)
            )
            self.assertEqual("legacy" if entry["id"] == OLD else "modern", entry["profile"])
            self.assertEqual(labels["darkraise.software"], entry["software"])
            self.assertEqual(labels["darkraise.version"], entry["version"])
            self.assertEqual(("127.0.0.1", PORTS[entry["id"]], "darkraise"), (entry["host"], entry["port"], entry["user"]))
            self.assertEqual("Darkraise_remote_1", entry["password"])
            self.assertEqual(os.path.join(self.keys, "client_rsa" if entry["id"] == OLD else "client_ed25519"), entry["keyFile"])
            self.assertEqual(
                [f"{kind} {fake_host_key(entry['id'], kind)}" for kind in host_key_types(entry["id"])], entry["hostKeys"]
            )
        with open(os.path.join(self.keys, "askpass"), encoding="utf-8") as f:
            self.assertIn("Darkraise_remote_1", f.read())

        for command in commands:
            for argument in command:
                self.assertIsNone(HOST_PORT.match(argument), command)
        self.assertIn(self.out, output.splitlines())
        self.assertIn("OpenSSH_9.6p1", output)
        for service_id in SERVICES:
            self.assertIn(f"{service_id} 127.0.0.1:{PORTS[service_id]} started in 7.3 s", output)

    def test_the_host_keys_are_asked_for_by_type(self):
        # An old Dropbear ends with an error at a type that it does not know, so it is not asked for one.
        self.up()
        asked = {c[8]: c[-1] for c, _, _ in self.host.compose_calls("exec") if "authorized_keys" not in c[-1]}
        openssh = "cat " + " ".join(f"/opt/openssh/etc/ssh_host_{name}_key.pub" for name in ("ed25519", "ecdsa", "rsa"))
        dropbear = "for t in {}; do /opt/dropbear/bin/dropbearkey -y -f /etc/dropbear/dropbear_${{t}}_host_key; done"
        self.assertEqual(
            {
                "openssh-10.6": openssh,
                "openssh-8.9": openssh,
                "dropbear-2026.94": dropbear.format("ed25519 ecdsa rsa"),
                OLD: dropbear.format("rsa"),
            },
            asked,
        )

    def test_up_makes_only_the_client_keys_that_the_started_services_take(self):
        for services, kinds in (
            (["dropbear-2026.94"], ["ed25519"]),
            ([OLD], ["rsa"]),
            (["openssh-8.9", OLD, "openssh-10.6"], ["ed25519", "rsa"]),
        ):
            with self.subTest(services=services):
                self.setUp()
                code, output = self.up(*services)
                self.assertEqual(0, code, output)
                self.assertEqual(kinds, [c[c.index("-t") + 1] for c in self.host.commands() if c[0] == "ssh-keygen"])
                self.assertEqual(
                    {f"client_{kind}{end}" for kind in kinds for end in ("", ".pub")},
                    {name for name in os.listdir(self.keys) if name.startswith("client_")},
                )

    def test_up_bounds_the_build_and_the_wait(self):
        self.up()
        build = self.host.compose_calls("build")
        self.assertEqual([900], [seconds for _, seconds, _ in build])
        self.assertEqual([120], [seconds for _, seconds, _ in self.host.compose_calls("up")])

        self.host.calls.clear()
        self.up("--timeout", "300")
        self.assertEqual([300], [seconds for _, seconds, _ in self.host.compose_calls("up")])

    def test_up_starts_only_the_named_services(self):
        code, output = self.up("dropbear-2026.94")
        self.assertEqual(0, code, output)
        self.assertEqual(["up", "-d", "--wait", "dropbear-2026.94"], self.host.compose_calls("up")[0][0][6:])
        with open(self.out, encoding="utf-8") as f:
            self.assertEqual(["dropbear-2026.94"], [entry["id"] for entry in json.load(f)])

    def test_a_repeated_service_is_started_once(self):
        code, output = self.up("dropbear-2026.94", "dropbear-2026.94")
        self.assertEqual(0, code, output)
        self.assertEqual(["up", "-d", "--wait", "dropbear-2026.94"], self.host.compose_calls("up")[0][0][6:])
        with open(self.out, encoding="utf-8") as f:
            self.assertEqual(["dropbear-2026.94"], [entry["id"] for entry in json.load(f)])

    def test_a_list_environment_is_read_like_a_mapping(self):
        document = self.servers.load_compose()
        for service in document["services"].values():
            service["environment"] = [f"{name}={value}" for name, value in service["environment"].items()]
        self.servers.load_compose = lambda: document
        code, output = self.up()
        self.assertEqual(0, code, output)

    def test_an_unexpected_error_cleans_up_and_is_raised(self):
        for error in (KeyboardInterrupt(), OSError("disk full")):
            with self.subTest(type(error).__name__):
                self.setUp()
                self.host.up_raises = error
                with self.assertRaises(type(error)):
                    self.up()
                self.assertTrue(any(command[6:] == ["down", "-v"] for command, _, _ in self.host.compose_calls("down")))
                self.assertFalse(os.path.exists(self.out))
                self.assertFalse(os.path.exists(self.keys))

    def test_failures_clean_up_and_exit_1(self):
        with self.subTest("build"):
            self.setUp()
            self.host.build_code = 1
            self.host.build_output = "".join(f"build line {n}\n" for n in range(60))
            code, output = self.up()
            self.assert_cleaned_up(code)
            self.assertIn("build failure", output)
            self.assertIn("build line 59", output)
            self.assertIn("build line 20", output)
            self.assertNotIn("build line 19\n", output)
            self.assertNotIn("health", output.lower())

        with self.subTest("unhealthy"):
            self.setUp()
            self.host.up_times_out = True
            self.host.unhealthy = {"openssh-8.9"}
            code, output = self.up()
            self.assert_cleaned_up(code)
            self.assertIn("log of openssh-8.9 line 49", output)
            self.assertIn("log of openssh-8.9 line 10", output)
            self.assertNotIn("log of openssh-8.9 line 9\n", output)
            self.assertIn("probe output for openssh-8.9", output)
            self.assertIn("state running, health starting", output)
            self.assertNotIn("log of openssh-10.6", output)

        with self.subTest("identification"):
            self.setUp()
            self.host.identifications[PORTS["openssh-8.9"]] = "SSH-2.0-OpenSSH_9.9"
            code, output = self.up()
            self.assert_cleaned_up(code)
            self.assertIn("openssh-8.9", output)
            self.assertIn("SSH-2.0-OpenSSH_9.9", output)

        for service_id in ("openssh-8.9", OLD):
            with self.subTest(f"host keys of {service_id}"):
                self.setUp()
                self.host.without_host_keys = {service_id}
                code, output = self.up()
                self.assert_cleaned_up(code)
                self.assertIn(f"{service_id}: its host keys ({', '.join(host_key_types(service_id))}) were not read", output)
                self.assertIn("Failed reading the key", output)

        with self.subTest("password proof"):
            self.setUp()
            self.host.password_proof_code = 255
            code, output = self.up()
            self.assert_cleaned_up(code)
            self.assertIn("Permission denied (password).", output)
            self.assertIn("password proof", output)
            self.assertNotIn("SHA-1", output)

        with self.subTest("proof of an old server"):
            self.setUp()
            self.host.password_proof_code = 255
            code, output = self.up(OLD)
            self.assert_cleaned_up(code)
            self.assertIn(f"{OLD}: the password proof failed", output)
            self.assertIn("this system may refuse SHA-1 signatures", output)
            self.assertIn(f"without it: up {' '.join(name for name in SERVICES if name != OLD)}\n", output)

    def test_refusals_exit_2_before_docker(self):
        broken = copy.deepcopy(self.servers.load_compose())
        broken["services"]["openssh-10.6"]["ports"] = ["0.0.0.0::22"]
        cases = [(f"no {tool}", {"missing_tools": {tool}}, []) for tool in ("docker", "ssh", "ssh-keygen")]
        cases += [
            ("unknown service", {}, ["putty-0.83"]),
            ("bad project", {}, ["--project", "Bad_Name!"]),
            ("broken rule", {"compose": broken}, []),
        ]
        for name, setup, arguments in cases:
            with self.subTest(name):
                self.setUp()
                self.host.missing_tools = setup.get("missing_tools", set())
                if "compose" in setup:
                    self.servers.load_compose = lambda: copy.deepcopy(broken)
                code, output = self.up(*arguments)
                self.assertEqual(2, code, output)
                self.assertEqual(1, len(output.splitlines()), output)
                self.assertEqual([], [c for c in self.host.commands() if c[0] == "docker"])
                self.assertFalse(os.path.exists(self.keys))

    def test_image_cache(self):
        cache = os.path.join(self.directory, "cache")
        archive = os.path.join(cache, f"{self.tag}.tar")
        images = {f"darkraise-remote/{s}:{self.tag}" for s in SERVICES}

        def loads():
            return [c for c in self.host.commands() if c[:2] == ["docker", "load"]]

        def saves():
            return [c for c in self.host.commands() if c[:2] == ["docker", "save"]]

        def prepare(tars, **host):
            self.setUp()
            shutil.rmtree(cache, ignore_errors=True)
            os.makedirs(cache)
            for name in tars:
                with open(os.path.join(cache, name), "w", encoding="utf-8") as f:
                    f.write("images")
            for key, value in host.items():
                setattr(self.host, key, value)

        with self.subTest("cached tar is loaded"):
            prepare([f"{self.tag}.tar"])
            self.assertEqual(0, self.up("--image-cache", cache)[0])
            self.assertEqual([["docker", "load", "-i", archive]], loads())
            self.assertEqual([], self.host.compose_calls("build"))
            self.assertEqual([], saves())
            self.assert_compose_calls_carry_the_tag()

        with self.subTest("no tar builds and saves"):
            prepare([])
            self.assertEqual(0, self.up("--image-cache", cache)[0])
            self.assertEqual([], loads())
            self.assertEqual(1, len(self.host.compose_calls("build")))
            self.assertEqual(1, len(saves()))
            self.assertEqual(["docker", "save", "-o", archive], saves()[0][:4])
            self.assertEqual(images, set(saves()[0][4:]))
            commands = self.host.commands()
            self.assertLess(commands.index(self.host.compose_calls("build")[0][0]), commands.index(saves()[0]))

        for name, host in (("failed load", {"load_code": 1}), ("load leaves an image missing", {"load_restores": False})):
            with self.subTest(name):
                prepare([f"{self.tag}.tar"], **host)
                self.assertEqual(0, self.up("--image-cache", cache)[0])
                self.assertEqual(1, len(loads()))
                self.assertEqual(1, len(self.host.compose_calls("build")))
                self.assertEqual(["docker", "save", "-o", archive], saves()[0][:4])

        with self.subTest("a failed save leaves no archive"):
            prepare([], save_code=1)
            code, output = self.up("--image-cache", cache)
            self.assertEqual(0, code, output)
            self.assertEqual(1, len(saves()))
            self.assertFalse(os.path.exists(archive))
            self.assertIn("not saved", output)

        with self.subTest("another tag is never loaded"):
            prepare(["000000000000.tar"])
            self.assertEqual(0, self.up("--image-cache", cache)[0])
            self.assertEqual([], loads())
            self.assertEqual(1, len(self.host.compose_calls("build")))

        with self.subTest("present images need nothing"):
            prepare([f"{self.tag}.tar"], images_present=True)
            self.assertEqual(0, self.up("--image-cache", cache)[0])
            self.assertEqual([], loads())
            self.assertEqual([], self.host.compose_calls("build"))
            self.assertEqual([], saves())

        with self.subTest("no cache directory"):
            self.setUp()
            self.assertEqual(0, self.up()[0])
            self.assertEqual([], loads())
            self.assertEqual([], saves())
            self.assertEqual(1, len(self.host.compose_calls("build")))


class DownTests(ServersScriptTest):
    def write_outputs(self):
        os.makedirs(self.keys)
        with open(self.out, "w", encoding="utf-8") as f:
            f.write("[]")

    def test_down_removes_everything(self):
        with self.subTest("running project"):
            self.write_outputs()
            code, output = self.main("down", "--out", self.out)
            self.assertEqual(0, code, output)
            project = self.servers.default_project(os.environ, ROOT)
            self.assertEqual(
                [["docker", "compose", "-p", project, "-f", "tools/remote/compose.yml", "down", "-v"]], self.host.commands()
            )
            self.assert_compose_calls_carry_the_tag()
            self.assertFalse(os.path.exists(self.out))
            self.assertFalse(os.path.exists(self.keys))

        with self.subTest("no such project"):
            self.setUp()
            self.host.down_output = "Warning: No resource found to remove for project \"x\".\n"
            self.assertEqual(0, self.main("down", "--project", "x", "--out", self.out)[0])

        with self.subTest("no docker"):
            self.setUp()
            self.write_outputs()
            self.host.missing_tools = {"docker"}
            code, output = self.main("down", "--out", self.out)
            self.assertEqual(0, code)
            self.assertIn("docker", output)
            self.assertEqual([], self.host.commands())
            self.assertFalse(os.path.exists(self.out))
            self.assertFalse(os.path.exists(self.keys))


class ProjectNameTests(unittest.TestCase):
    def test_default_project_names(self):
        servers = load_script()
        github = {"GITHUB_RUN_ID": "7", "GITHUB_RUN_ATTEMPT": "2", "GITHUB_JOB": "Linux"}
        self.assertEqual("darkraise-remote-7-2-linux", servers.default_project(github, "/any"))
        first = servers.default_project({}, os.path.join(ROOT, "a"))
        second = servers.default_project({}, os.path.join(ROOT, "b"))
        self.assertRegex(first, r"^darkraise-remote-[0-9a-f]{8}$")
        self.assertRegex(second, r"^darkraise-remote-[0-9a-f]{8}$")
        self.assertNotEqual(first, second)


class IdentificationTests(unittest.TestCase):
    def test_identification_matches_its_labels(self):
        servers = load_script()
        rows = [
            ("openssh", "10.6p2", "SSH-2.0-OpenSSH_10.6", True),
            ("openssh", "8.9p1", "SSH-2.0-OpenSSH_8.9", True),
            ("dropbear", "2026.94", "SSH-2.0-dropbear_2026.94", True),
            ("dropbear", "2013.60", "SSH-2.0-dropbear_2013.60", True),
            # Portable OpenSSH sends its full release; another portable release is another server.
            ("openssh", "10.6p2", "SSH-2.0-OpenSSH_10.6p2", True),
            ("openssh", "8.9p1", "SSH-2.0-OpenSSH_8.9p1 Debian-3", True),
            ("openssh", "10.6p2", "SSH-2.0-OpenSSH_10.6p1", False),
            ("openssh", "8.9p1", "SSH-1.99-OpenSSH_8.9", False),
            ("openssh", "8.9p1", "SSH-2.0-OpenSSH_9.9", False),
            ("dropbear", "2026.94", "SSH-2.0-OpenSSH_10.6", False),
            ("dropbear", "2013.60", "SSH-2.0-dropbear_2026.94", False),
        ]
        for software, version, line, expected in rows:
            with self.subTest(line=line, version=version):
                self.assertIs(expected, servers.identification_matches(software, version, line))

    def test_a_dripping_peer_cannot_hold_the_read_past_its_bound(self):
        servers = load_script()
        listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        listener.bind(("127.0.0.1", 0))
        listener.listen(1)
        stop = threading.Event()
        self.addCleanup(stop.set)
        self.addCleanup(listener.close)

        def drip():
            connection, _ = listener.accept()
            with connection:
                while not stop.is_set():
                    try:
                        connection.sendall(b"x")
                    except OSError:
                        return
                    stop.wait(0.2)

        threading.Thread(target=drip, daemon=True).start()
        started = time.monotonic()
        with self.assertRaises(OSError):
            servers.read_identification("127.0.0.1", listener.getsockname()[1], 1)
        self.assertLess(time.monotonic() - started, 3)


if __name__ == "__main__":
    unittest.main()
