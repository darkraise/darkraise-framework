import copy
import hashlib
import importlib.util
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "data", "servers.py")
COMPOSE_FILE = os.path.join(TOOLS, "data", "compose.yml")
SERVICE = "postgres-18"
SERVICES = ["postgres-14", "postgres-18", "mysql-8.4", "sqlserver-2022"]
POSTGRES = ["postgres-14", "postgres-18"]
REPORTED = {
    "postgres-14": "14.25 (Debian 14.25-1.pgdg13+1)",
    "postgres-18": "18.7 (Debian 18.7-1.pgdg13+5)",
    "mysql-8.4": "8.4.13",
    "sqlserver-2022": "16",
}
POSTGRES_COMMAND = [
    "sh",
    "-c",
    "chown postgres:postgres /etc/darkraise/server.key && chmod 0600 /etc/darkraise/server.key"
    " && exec docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/etc/darkraise/server.crt"
    " -c ssl_key_file=/etc/darkraise/server.key -c hba_file=/etc/darkraise/pg_hba.conf -c max_wal_size=48MB -c min_wal_size=32MB",
]
ROLE_KEYS = ["scram", "password", "md5", "scram_nfkc"]
ISOLATED = (
    "GITHUB_ACTIONS",
    "GITHUB_RUN_ID",
    "GITHUB_RUN_ATTEMPT",
    "GITHUB_JOB",
    "COMPOSE_PROJECT_NAME",
    "DARKRAISE_DATA_MEMINFO",
)
STOPPED = {"State": {"Status": "exited", "ExitCode": 137, "OOMKilled": True, "Health": {"Log": [{"ExitCode": 1, "Output": "probe says no\n"}]}}}

# Logs every call, then answers from the scenario: <subcommand> -> <service or "default"> -> answer, where an answer
# is {"exit", "stdout", "stderr", "sleep"} or a list of them, one per call, the last one repeating.
FAKE_DOCKER = """#!{python}
import json
import os
import sys
import time


def key_of(args):
    if args[0] != "compose":
        return args[0], args
    rest = args[5:]
    return ("ps -q" if rest[0] == "ps" and "-q" in rest else rest[0]), rest


args = sys.argv[1:]
key, rest = key_of(args)
log = os.environ["FAKE_DOCKER_LOG"]
earlier = 0
if os.path.exists(log):
    with open(log, encoding="utf-8") as f:
        earlier = sum(1 for line in f if key_of(json.loads(line))[0] == key)
with open(log, "a", encoding="utf-8") as f:
    f.write(json.dumps(args) + "\\n")
with open(os.environ["FAKE_DOCKER_SCENARIO"], encoding="utf-8") as f:
    scenario = json.load(f)
entry = scenario.get(key, {{}})
service = next((arg for arg in rest if arg in entry), "default")
answer = entry.get(service, {{}})
if isinstance(answer, list):
    answer = answer[min(earlier, len(answer) - 1)]
time.sleep(answer.get("sleep", 0))
sys.stdout.write(answer.get("stdout", ""))
sys.stderr.write(answer.get("stderr", ""))
sys.exit(answer.get("exit", 0))
"""


def load_script():
    spec = importlib.util.spec_from_file_location("data_servers", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def remove_label(name):
    def change(service):
        del service["labels"][name]

    return change


def set_key(key, value):
    def change(service):
        service[key] = value

    return change


def remove_key(key):
    def change(service):
        del service[key]

    return change


def set_port(key, value):
    def change(service):
        service["ports"][0][key] = value

    return change


def remove_host_ip(service):
    del service["ports"][0]["host_ip"]


def set_provider(service):
    service["labels"]["darkraise.provider"] = "oracle"


def add_named_volume(service):
    service["volumes"].append({"type": "volume", "source": "pgdata", "target": "/var/lib/postgresql"})


def remove_tmpfs_size(service):
    del service["volumes"][0]["tmpfs"]["size"]


def probe_localhost(service):
    test = service["healthcheck"]["test"]
    service["healthcheck"]["test"] = [part.replace("127.0.0.1", "localhost") for part in test]


def short_start_period(service):
    service["healthcheck"]["start_period"] = "60s"


BROKEN_RULES = [
    ("image tag without a digest", set_key("image", "postgres:18"), "image is not pinned by digest"),
    ("provider label removed", remove_label("darkraise.provider"), "label darkraise.provider is missing"),
    ("version label removed", remove_label("darkraise.version"), "label darkraise.version is missing"),
    ("port label removed", remove_label("darkraise.port"), "label darkraise.port is missing"),
    ("provider oracle", set_provider, "unknown provider oracle"),
    ("ports emptied", set_key("ports", []), "publishes no port"),
    ("string port", set_key("ports", ["5432:5432"]), "port is not in the long form"),
    ("host_ip 0.0.0.0", set_port("host_ip", "0.0.0.0"), "publishes a port on 0.0.0.0, not 127.0.0.1"),
    ("host_ip removed", remove_host_ip, "publishes a port on every address, not 127.0.0.1"),
    ("published added", set_port("published", 5432), "names a host port"),
    ("mem_limit removed", remove_key("mem_limit"), "has no memory limit"),
    ("named volume added", add_named_volume, "has a volume that is not a tmpfs mount"),
    ("tmpfs size removed", remove_tmpfs_size, "data directory is not a sized tmpfs mount"),
    ("healthcheck removed", remove_key("healthcheck"), "has no health check"),
    ("probe on localhost", probe_localhost, "health check does not connect to 127.0.0.1"),
    ("start_period 60s", short_start_period, "health check start_period is under 180 s"),
]


class ComposeRulesTests(unittest.TestCase):
    def test_committed_file_breaks_no_rule(self):
        servers = load_script()
        document = servers.load_compose()

        self.assertEqual(servers.check_compose(document), [])
        labels = [
            (
                service_id,
                service["labels"]["darkraise.provider"],
                service["labels"]["darkraise.version"],
                service["labels"]["darkraise.port"],
            )
            for service_id, service in document["services"].items()
        ]
        self.assertEqual(
            labels,
            [
                ("postgres-14", "postgres", "14", "5432"),
                ("postgres-18", "postgres", "18", "5432"),
                ("mysql-8.4", "mysql", "8.4", "3306"),
                ("sqlserver-2022", "sqlserver", "2022", "1433"),
            ],
        )

    def test_servers_bound_their_log_growth(self):
        services = load_script().load_compose()["services"]

        for service_id in POSTGRES:
            self.assertEqual(services[service_id]["command"], POSTGRES_COMMAND, service_id)
        self.assertEqual(services["mysql-8.4"]["command"], ["--disable-log-bin"])

    def test_postgres_14_keeps_its_data_on_a_tmpfs(self):
        service = load_script().load_compose()["services"]["postgres-14"]

        self.assertRegex(service["image"], r"^postgres:14@sha256:[0-9a-f]{64}$")
        self.assertEqual([(v["type"], v["target"]) for v in service["volumes"]], [("tmpfs", "/var/lib/postgresql/data")])
        self.assertGreater(service["volumes"][0]["tmpfs"]["size"], 0)

    def test_role_lines_precede_every_trust_line(self):
        with open(os.path.join(TOOLS, "data", "postgres", "pg_hba.conf"), encoding="utf-8") as f:
            entries = [line.split() for line in f if line.strip() and not line.startswith("#")]
        roles = [i for i, entry in enumerate(entries) if any(user.startswith("darkraise_") for user in entry[2].split(","))]
        trusts = [i for i, entry in enumerate(entries) if entry[-1] == "trust"]

        self.assertEqual(
            [(entries[i][0], entries[i][2], entries[i][-1]) for i in roles],
            [
                ("hostssl", "darkraise_scram,darkraise_scram_nfkc", "scram-sha-256"),
                ("hostssl", "darkraise_password", "password"),
                ("host", "darkraise_md5", "md5"),
            ],
        )
        self.assertTrue(trusts)
        self.assertLess(max(roles), min(trusts))
        self.assertEqual([entry for entry in entries if entry[2] == "darkraise"][-2:], [
            ["host", "all", "darkraise", "0.0.0.0/0", "scram-sha-256"],
            ["host", "all", "darkraise", "::/0", "scram-sha-256"],
        ])

    def test_the_roles_script_creates_the_announced_roles(self):
        with open(os.path.join(TOOLS, "data", "postgres", "darkraise-roles.sql"), encoding="utf-8") as f:
            script = f.read()
        roles = load_script().ROLES

        self.assertEqual(list(roles), ROLE_KEYS)
        self.assertEqual(roles["scram_nfkc"], {"user": "darkraise_scram_nfkc", "password": "P\u00e4ssw\u00f6rt_1"})
        for role in roles.values():
            self.assertIn(f"CREATE ROLE {role['user']} LOGIN PASSWORD '{role['password']}';", script)
        md5 = script.index("CREATE ROLE darkraise_md5")
        self.assertLess(script.index("SET password_encryption = 'md5';"), md5)
        self.assertGreater(script.index("RESET password_encryption;"), md5)
        self.assertIn("GRANT ALL PRIVILEGES ON DATABASE darkraise_test TO", script)
        self.assertIn("CREATE EXTENSION IF NOT EXISTS citext SCHEMA public;", script)

    def test_each_broken_rule_is_reported(self):
        servers = load_script()
        committed = servers.load_compose()

        for name, change, problem in BROKEN_RULES:
            with self.subTest(name):
                document = copy.deepcopy(committed)
                change(document["services"][SERVICE])
                self.assertEqual(servers.check_compose(document), [f"{SERVICE}: {problem}"])

        with self.subTest("top-level volumes"):
            document = copy.deepcopy(committed)
            document["volumes"] = {"pgdata": {}}
            self.assertEqual(servers.check_compose(document), ["compose.yml: declares named volumes"])

    def test_list_prints_services_without_docker(self):
        empty = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, empty)

        result = subprocess.run(
            [sys.executable, SCRIPT, "list"],
            capture_output=True,
            text=True,
            timeout=60,
            env=dict(os.environ, PATH=empty),
        )

        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(
            result.stdout,
            "postgres-14 provider=postgres version=14 port=5432\n"
            "postgres-18 provider=postgres version=18 port=5432\n"
            "mysql-8.4 provider=mysql version=8.4 port=3306\n"
            "sqlserver-2022 provider=sqlserver version=2022 port=1433\n",
        )



def megabytes(limit):
    return int(limit[:-1]) * (1024 if limit.endswith("g") else 1)


def lines(values):
    return "".join(f"{value}\n" for value in values)


class FakeDockerTestCase(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.bin = os.path.join(self.dir, "bin")
        self.empty = os.path.join(self.dir, "empty")
        os.mkdir(self.bin)
        os.mkdir(self.empty)
        fake = os.path.join(self.bin, "docker")
        with open(fake, "w", encoding="utf-8") as f:
            f.write(FAKE_DOCKER.format(python=sys.executable))
        os.chmod(fake, 0o755)
        self.log = os.path.join(self.dir, "calls.log")
        self.scenario_path = os.path.join(self.dir, "scenario.json")
        self.meminfo = os.path.join(self.dir, "meminfo")
        self.out = os.path.join(self.dir, "s.json")
        listener = socket.socket()
        self.addCleanup(listener.close)
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        self.port = listener.getsockname()[1]
        self.limits = {
            service_id: megabytes(service["mem_limit"]) for service_id, service in load_script().load_compose()["services"].items()
        }

    def needed(self, running=()):
        return sum(limit for service_id, limit in self.limits.items() if service_id not in running) + 512

    def scenario(self, running=(), **changes):
        scenario = {
            "ps": {"default": [{"stdout": lines(running)}, {"stdout": lines(SERVICES)}]},
            "ps -q": {"default": {"stdout": "c0ffee\n"}},
            "exec": {
                service_id: {"stdout": f"{reported}\n", "stderr": "[Warning] Using a password on the command line.\n"}
                for service_id, reported in REPORTED.items()
            },
            "port": {service_id: {"stdout": f"127.0.0.1:{self.port}\n"} for service_id in SERVICES},
            "logs": {"default": {"stdout": "fake log tail\n"}},
            "inspect": {"default": {"stdout": json.dumps([STOPPED])}},
        }
        for key, entry in changes.items():
            scenario.setdefault(key, {}).update(entry)
        with open(self.scenario_path, "w", encoding="utf-8") as f:
            json.dump(scenario, f)
        if os.path.exists(self.log):
            os.remove(self.log)

    def available(self, kilobytes):
        with open(self.meminfo, "w", encoding="utf-8") as f:
            f.write(f"MemTotal:       16777216 kB\nMemAvailable:    {kilobytes} kB\n")

    def environment(self, docker=True, **values):
        environment = {name: value for name, value in os.environ.items() if name not in ISOLATED}
        environment["PATH"] = self.bin + os.pathsep + environment.get("PATH", "") if docker else self.empty
        environment["FAKE_DOCKER_LOG"] = self.log
        environment["FAKE_DOCKER_SCENARIO"] = self.scenario_path
        environment["DARKRAISE_DATA_MEMINFO"] = self.meminfo
        environment.update(values)
        return environment

    def run_script(self, *args, script=SCRIPT, docker=True, **values):
        return subprocess.run(
            [sys.executable, script, *args],
            capture_output=True,
            text=True,
            timeout=120,
            env=self.environment(docker, **values),
        )

    def up(self, *args, **options):
        return self.run_script("up", "--project", "p1", "--out", self.out, *args, **options)

    def calls(self, compose_file=COMPOSE_FILE, project="p1"):
        """The logged calls, each compose call without its `compose -p <project> -f <file>` start."""
        if not os.path.exists(self.log):
            return []
        calls = []
        with open(self.log, encoding="utf-8") as f:
            for line in f:
                args = json.loads(line)
                if args[0] == "compose":
                    self.assertEqual(args[:5], ["compose", "-p", project, "-f", compose_file])
                    args = args[5:]
                calls.append(args)
        return calls

    def copy_of_tools(self, name):
        root = os.path.join(self.dir, name)
        shutil.copytree(os.path.join(TOOLS, "data"), os.path.join(root, "tools", "data"))
        return root

    def servers_file(self):
        with open(self.out, encoding="utf-8") as f:
            return json.load(f)

    def certificates(self):
        return self.out + ".certs"

    def expected_servers(self):
        ports = {
            "postgres-14": ("postgres", "14"),
            "postgres-18": ("postgres", "18"),
            "mysql-8.4": ("mysql", "8.4"),
            "sqlserver-2022": ("sqlserver", "2022"),
        }
        roles = load_script().ROLES
        return [
            {
                "id": service_id,
                "provider": provider,
                "version": version,
                "host": "127.0.0.1",
                "port": self.port,
                "user": "darkraise",
                "password": "Darkraise_test_1",
                "database": "darkraise_test",
                "ca": os.path.join(self.certificates(), "ca.crt") if provider == "postgres" else None,
                "roles": roles if provider == "postgres" else {},
            }
            for service_id, (provider, version) in ports.items()
        ]


class ServersUpTests(FakeDockerTestCase):
    def test_up_starts_checks_and_writes_the_file(self):
        self.scenario()
        self.available(8388608)

        result = self.up()

        self.assertEqual(result.returncode, 0, result.stderr)
        calls = self.calls()
        self.assertEqual(calls[0], ["ps", "--services", "--status", "running"])
        self.assertEqual(calls[1], ["pull", "--policy", "missing", *SERVICES])
        ups = [i for i, call in enumerate(calls) if call[0] == "up"]
        self.assertEqual([calls[i][:4] + calls[i][5:] for i in ups], [["up", "-d", "--wait", "--wait-timeout", s] for s in SERVICES])
        for i in ups:
            self.assertTrue(1 <= int(calls[i][4]) <= 180, calls[i])
        self.assertEqual([call[0] for call in calls].count("pull"), 1)
        self.assertEqual([call[0] for call in calls].count("down"), 0)

        executed = {s: [i for i, call in enumerate(calls) if call[:3] == ["exec", "-T", s]] for s in SERVICES}
        self.assertEqual([len(executed[s]) for s in SERVICES], [1, 1, 1, 2])
        setup, version = (calls[i] for i in executed["sqlserver-2022"])
        self.assertIn("sa", setup)
        self.assertIn("create database", setup[-1])
        self.assertIn("ProductMajorVersion", version[-1])
        self.assertGreater(min(i for indexes in executed.values() for i in indexes), max(ups))
        self.assertEqual(
            [call for call in calls if call[0] == "port"],
            [["port", s, "5432" if s in POSTGRES else {"mysql-8.4": "3306", "sqlserver-2022": "1433"}[s]] for s in SERVICES],
        )
        for call in calls:
            self.assertNotIn("--remove-orphans", call)
            self.assertFalse([arg for arg in call if str(self.port) in arg], call)

        printed = result.stdout.splitlines()
        self.assertIn(f"host {socket.gethostname()}: 8192 MB available, {self.needed()} MB needed", printed)
        path_line = printed.index(self.out)
        for service_id in SERVICES:
            pattern = re.compile(rf"^{re.escape(f'{service_id} 127.0.0.1:{self.port} version {REPORTED[service_id]}')} started in [\d.]+ s$")
            matching = [i for i, line in enumerate(printed) if pattern.match(line)]
            self.assertEqual(len(matching), 1, result.stdout)
            self.assertGreater(matching[0], path_line)
        self.assertEqual(self.servers_file(), self.expected_servers())

    def test_postgres_gets_certificates_and_files_before_start(self):
        self.scenario()
        self.available(8388608)

        result = self.up()

        self.assertEqual(result.returncode, 0, result.stderr)
        calls = self.calls()
        staged = os.path.join(self.certificates(), "etc-darkraise")
        roles = os.path.join(TOOLS, "data", "postgres", "darkraise-roles.sql")
        for service_id in POSTGRES:
            prepared = [
                i
                for i, call in enumerate(calls)
                if call[0] in ("create", "cp", "up") and any(arg == service_id or arg.startswith(service_id + ":") for arg in call)
            ]
            self.assertEqual(
                [calls[i] for i in prepared][:3],
                [
                    ["create", service_id],
                    ["cp", staged + "/.", f"{service_id}:/etc/darkraise"],
                    ["cp", roles, f"{service_id}:/docker-entrypoint-initdb.d/darkraise-roles.sql"],
                ],
            )
            self.assertEqual(calls[prepared[3]][0], "up")
        self.assertLess(max(i for i, call in enumerate(calls) if call[0] in ("create", "cp")), min(i for i, c in enumerate(calls) if c[0] == "up"))
        for service_id in ("mysql-8.4", "sqlserver-2022"):
            self.assertFalse([call for call in calls if call[0] in ("create", "cp") and any(service_id in arg for arg in call)])

        self.assertEqual(sorted(os.listdir(staged)), ["pg_hba.conf", "server.crt", "server.key"])
        for name in ("server.crt", "server.key"):
            with open(os.path.join(staged, name), "rb") as a, open(os.path.join(self.certificates(), name), "rb") as b:
                self.assertEqual(a.read(), b.read(), name)
        self.assertEqual(os.stat(os.path.join(self.certificates(), "server.key")).st_mode & 0o777, 0o600)
        text = subprocess.run(
            ["openssl", "x509", "-in", os.path.join(self.certificates(), "server.crt"), "-noout", "-ext", "subjectAltName"],
            capture_output=True, text=True, timeout=60,
        )
        self.assertEqual(text.returncode, 0, text.stderr)
        self.assertEqual(text.stdout.split("\n")[1].strip(), "IP Address:127.0.0.1")
        verify = subprocess.run(
            ["openssl", "verify", "-CAfile", os.path.join(self.certificates(), "ca.crt"), os.path.join(self.certificates(), "server.crt")],
            capture_output=True, text=True, timeout=60,
        )
        self.assertEqual(verify.returncode, 0, verify.stdout + verify.stderr)
        self.assertEqual(sorted(os.listdir(self.certificates())), ["ca.crt", "etc-darkraise", "server.crt", "server.key"])

    def test_servers_file_announces_ca_and_roles(self):
        self.scenario()
        self.available(8388608)

        result = self.up()

        self.assertEqual(result.returncode, 0, result.stderr)
        for entry in self.servers_file():
            with self.subTest(entry["id"]):
                if entry["provider"] == "postgres":
                    self.assertEqual(entry["ca"], os.path.join(self.certificates(), "ca.crt"))
                    self.assertTrue(os.path.isabs(entry["ca"]) and os.path.isfile(entry["ca"]))
                    self.assertEqual(list(entry["roles"]), ROLE_KEYS)
                    self.assertEqual(entry["roles"]["md5"], {"user": "darkraise_md5", "password": "Darkraise_md5_1"})
                else:
                    self.assertIsNone(entry["ca"])
                    self.assertEqual(entry["roles"], {})

    def test_cp_falls_back_to_docker_cp(self):
        self.scenario(cp={"postgres-18:/etc/darkraise": {"exit": 1, "stderr": "no such service\n"}})
        self.available(8388608)

        result = self.up("postgres-18")

        self.assertEqual(result.returncode, 0, result.stderr)
        calls = self.calls()
        failed = calls.index(["cp", os.path.join(self.certificates(), "etc-darkraise") + "/.", "postgres-18:/etc/darkraise"])
        self.assertEqual(calls[failed + 1], ["ps", "-a", "-q", "postgres-18"])
        self.assertEqual(calls[failed + 2], ["cp", os.path.join(self.certificates(), "etc-darkraise") + "/.", "c0ffee:/etc/darkraise"])

        self.scenario(cp={"default": {"exit": 1}})
        result = self.up("postgres-18")
        self.assertEqual(result.returncode, 1)
        self.assertIn("servers: postgres-18: cannot copy etc-darkraise to /etc/darkraise", result.stderr.splitlines())
        self.assertEqual(self.calls().count(["down", "-v"]), 1)
        self.assertFalse(os.path.exists(self.certificates()))

    def test_up_without_openssl_refuses_for_postgres_only(self):
        self.scenario()
        self.available(8388608)
        os.symlink(sys.executable, os.path.join(self.bin, "python3"))

        result = self.up("postgres-18", PATH=self.bin)

        self.assertEqual(result.returncode, 2)
        self.assertEqual(result.stderr.splitlines(), ["servers: openssl is not installed"])
        self.assertEqual(self.calls(), [])
        result = self.up("mysql-8.4", PATH=self.bin)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_second_up_needs_no_memory_for_running_servers(self):
        self.available(1048576)
        os.makedirs(self.certificates())
        for name in load_script().CERTIFICATE_FILES:
            with open(os.path.join(self.certificates(), name), "w", encoding="utf-8") as f:
                f.write(name)

        self.scenario(running=SERVICES)
        result = self.up()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn(f"host {socket.gethostname()}: 1024 MB available, 0 MB needed", result.stdout.splitlines())
        self.assertEqual(self.servers_file(), self.expected_servers())
        self.assertFalse([call for call in self.calls() if call[0] in ("create", "cp")])

        os.remove(self.out)
        self.scenario(running=["postgres-18"])
        result = self.up()
        needed = self.needed(running=["postgres-18"])
        self.assertEqual(result.returncode, 1)
        self.assertIn(f"host {socket.gethostname()}: 1024 MB available, {needed} MB needed", result.stdout.splitlines())
        self.assertIn(f"servers: not enough memory: 1024 MB available, {needed} MB needed", result.stderr.splitlines())

    def test_second_up_with_other_out_refuses_without_certificates(self):
        self.available(8388608)
        self.scenario(running=SERVICES)
        second = os.path.join(self.dir, "second.json")

        result = self.run_script("up", "--project", "p1", "--out", second)

        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("is running with certificates not found in", result.stderr)
        self.assertFalse([call for call in self.calls() if call[0] == "down"])
        self.assertFalse(os.path.exists(second + ".certs"))

    def test_up_failures_clean_up(self):
        closed = socket.socket()
        closed.bind(("127.0.0.1", 0))
        closed_port = closed.getsockname()[1]
        closed.close()
        rows = [
            ("too little memory", 1048576, {}, [f"servers: not enough memory: 1024 MB available, {self.needed()} MB needed"], False),
            ("pull fails", 8388608, {"pull": {"default": {"exit": 1}}}, ["servers: image pull failed"], False),
            (
                "mysql never healthy",
                8388608,
                {"up": {"mysql-8.4": {"exit": 1}}},
                [
                    "servers: mysql-8.4 is not healthy after 180 s",
                    "fake log tail",
                    "state: Status=exited ExitCode=137 OOMKilled=true",
                    "last health probe: exit 1: probe says no",
                ],
                True,
            ),
            (
                "mysql is another version",
                8388608,
                {"exec": {"mysql-8.4": {"stdout": "8.40.1\n"}}},
                ["servers: mysql-8.4 reports version 8.40.1, expected 8.4"],
                True,
            ),
            (
                "postgres port is closed",
                8388608,
                {"port": {"postgres-18": {"stdout": f"127.0.0.1:{closed_port}\n"}}},
                [f"servers: postgres-18 refuses a connection from the host on 127.0.0.1:{closed_port}"],
                True,
            ),
            (
                "sqlserver setup fails",
                8388608,
                {"exec": {"sqlserver-2022": {"exit": 1, "stderr": "Login failed\n"}}},
                ["servers: sqlserver-2022: setup failed"],
                True,
            ),
            (
                "docker cannot list the services",
                8388608,
                {"ps": {"default": {"exit": 1, "stderr": "daemon down\n"}}},
                ["servers: docker compose cannot list the services of p1: daemon down"],
                False,
            ),
        ]
        for name, kilobytes, changes, expected, started in rows:
            with self.subTest(name):
                self.scenario(**changes)
                self.available(kilobytes)

                result = self.up()

                self.assertEqual(result.returncode, 1, result.stderr)
                errors = result.stderr.splitlines()
                positions = [errors.index(line) for line in expected]
                self.assertEqual(positions, sorted(positions), result.stderr)
                calls = self.calls()
                self.assertEqual(calls.count(["down", "-v"]), 1 if started else 0)
                self.assertFalse(os.path.exists(self.out))
                if name == "too little memory":
                    self.assertEqual([call[0] for call in calls], ["ps"])
                if name == "pull fails":
                    self.assertNotIn("up", [call[0] for call in calls])
                if name == "mysql never healthy":
                    self.assertIn(["logs", "--tail", "40", "mysql-8.4"], calls)

    def test_slow_pull_is_a_pull_failure(self):
        self.scenario(pull={"default": {"sleep": 5}})
        servers = load_script()

        with mock.patch.dict(os.environ, self.environment(), clear=True):
            started = time.monotonic()
            problem = servers.pull_images("p1", ["postgres-18"], bound_seconds=1)
            elapsed = time.monotonic() - started

        self.assertEqual(problem, "servers: image pull timed out after 1 s")
        self.assertLess(elapsed, 3)

    def test_up_refuses_before_starting(self):
        self.scenario()
        self.available(8388608)
        root = self.copy_of_tools("open")
        compose = os.path.join(root, "tools", "data", "compose.yml")
        with open(compose, encoding="utf-8") as f:
            document = json.load(f)
        document["services"]["postgres-18"]["ports"][0]["host_ip"] = "0.0.0.0"
        with open(compose, "w", encoding="utf-8") as f:
            json.dump(document, f)
        rows = [
            ("unknown service", self.up("oracle-23"), "servers: unknown service oracle-23"),
            ("project name", self.run_script("up", "--project", "Bad.Name", "--out", self.out), "servers: invalid project name Bad.Name"),
            ("no docker", self.up(docker=False), "servers: docker is not installed"),
            (
                "broken rule",
                self.up(script=os.path.join(root, "tools", "data", "servers.py")),
                "servers: compose.yml: postgres-18: publishes a port on 0.0.0.0, not 127.0.0.1",
            ),
        ]
        for name, result, expected in rows:
            with self.subTest(name):
                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stderr.splitlines(), [expected])
        self.assertFalse(os.path.exists(self.log))
        self.assertFalse(os.path.exists(self.out))

    def test_a_start_that_outlives_the_deadline_is_not_healthy(self):
        self.scenario(up={"mysql-8.4": {"sleep": 30}})
        servers = load_script()
        service = servers.load_compose()["services"]["mysql-8.4"]

        with mock.patch.dict(os.environ, self.environment(), clear=True), mock.patch.object(servers, "COMMAND_SECONDS", 0):
            started = time.monotonic()
            with self.assertRaises(servers.Failure) as raised:
                servers._start("p1", "mysql-8.4", service, started + 1, 1)
            elapsed = time.monotonic() - started

        self.assertEqual(str(raised.exception), "mysql-8.4 is not healthy after 1 s")
        self.assertEqual(raised.exception.service, "mysql-8.4")
        self.assertLess(elapsed, 5)

    def test_an_interrupted_up_stops_what_it_started(self):
        for interrupt in (signal.SIGINT, signal.SIGTERM):
            with self.subTest(interrupt.name):
                self.scenario(up={"postgres-18": {"sleep": 30}})
                self.available(8388608)
                process = subprocess.Popen(
                    [sys.executable, SCRIPT, "up", "--project", "p1", "--out", self.out],
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    text=True,
                    env=self.environment(),
                )
                self.addCleanup(process.kill)
                deadline = time.monotonic() + 20
                while time.monotonic() < deadline and not any(call[0] == "up" for call in self.calls()):
                    time.sleep(0.05)

                process.send_signal(interrupt)
                _, errors = process.communicate(timeout=10)

                self.assertEqual(process.returncode, 130, errors)
                self.assertIn("servers: interrupted", errors.splitlines())
                self.assertEqual(self.calls().count(["down", "-v"]), 1)
                self.assertFalse(os.path.exists(self.out))


class ServersDownTests(FakeDockerTestCase):
    def test_down_removes_only_this_file(self):
        self.scenario()
        other = os.path.join(self.dir, "other.json")
        for path in (self.out, other):
            with open(path, "w", encoding="utf-8") as f:
                f.write("[]")

        result = self.run_script("down", "--project", "p1", "--out", self.out)

        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.calls(), [["down", "-v"]])
        self.assertFalse(os.path.exists(self.out))
        self.assertTrue(os.path.exists(other))

        self.scenario(down={"default": {"stderr": "Warning: No resource found to remove for project \"p1\".\n"}})
        result = self.run_script("down", "--project", "p1", "--out", self.out)
        self.assertEqual(result.returncode, 0, result.stderr)

        self.scenario()
        result = self.run_script("down", "--project", "p1", "--out", self.out, docker=False)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout.splitlines(), ["servers: docker is not installed; nothing to stop"])
        self.assertEqual(self.calls(), [])

    def test_down_removes_the_certificate_directory(self):
        for docker in (True, False):
            with self.subTest(docker=docker):
                self.scenario()
                os.makedirs(os.path.join(self.certificates(), "etc-darkraise"))
                with open(os.path.join(self.certificates(), "ca.crt"), "w", encoding="utf-8") as f:
                    f.write("x")
                other = os.path.join(self.dir, "other.json.certs")
                os.makedirs(other, exist_ok=True)

                result = self.run_script("down", "--project", "p1", "--out", self.out, docker=docker)

                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertFalse(os.path.exists(self.certificates()))
                self.assertTrue(os.path.isdir(other))

    def test_a_terminated_down_leaves_compose_to_finish(self):
        self.scenario(down={"default": {"sleep": 3}})
        process = subprocess.Popen(
            [sys.executable, SCRIPT, "down", "--project", "p1", "--out", self.out],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            env=self.environment(),
        )
        self.addCleanup(process.kill)
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline and not self.calls():
            time.sleep(0.05)

        process.send_signal(signal.SIGTERM)
        _, errors = process.communicate(timeout=10)

        self.assertEqual(process.returncode, -signal.SIGTERM, errors)
        self.assertNotIn("servers: interrupted", errors)


class ProjectNameTests(FakeDockerTestCase):
    def project_of(self, script=SCRIPT, **values):
        self.scenario()
        result = self.run_script("down", "--out", self.out, script=script, **values)
        self.assertEqual(result.returncode, 0, result.stderr)
        with open(self.log, encoding="utf-8") as f:
            (call,) = [json.loads(line) for line in f]
        self.assertEqual(call[1], "-p")
        return call[2]

    def test_default_project_name(self):
        self.assertEqual(self.project_of(GITHUB_ACTIONS="true", COMPOSE_PROJECT_NAME="ghr-ab12"), "ghr-ab12")
        self.assertEqual(
            self.project_of(GITHUB_ACTIONS="true", GITHUB_RUN_ID="77", GITHUB_RUN_ATTEMPT="2", GITHUB_JOB="Linux"),
            "darkraise-data-77-2-linux",
        )

        checkout = os.path.realpath(os.path.dirname(TOOLS))
        digest = hashlib.sha256(checkout.encode("utf-8")).hexdigest()[:8]
        self.assertEqual(self.project_of(COMPOSE_PROJECT_NAME="mine"), f"darkraise-data-{digest}")

        names = {
            self.project_of(script=os.path.join(self.copy_of_tools(name), "tools", "data", "servers.py")) for name in ("one", "two")
        }
        self.assertEqual(len(names), 2)
        for name in names:
            self.assertRegex(name, r"^darkraise-data-[0-9a-f]{8}$")


if __name__ == "__main__":
    unittest.main()
