import contextlib
import copy
import hashlib
import io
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
import zipfile
from unittest import mock

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "data", "servers.py")
COMPOSE_FILE = os.path.join(TOOLS, "data", "compose.yml")
SERVICE = "postgres-18"
SERVICES = ["postgres-14", "postgres-18", "mysql-8.4", "mysql-9.7", "sqlserver-2022", "sqlserver-2025"]
SQLSERVER = ["sqlserver-2022", "sqlserver-2025"]
POSTGRES = ["postgres-14", "postgres-18"]
MYSQL = ["mysql-8.4", "mysql-9.7"]
REPORTED = {
    "postgres-14": "14.25 (Debian 14.25-1.pgdg13+1)",
    "postgres-18": "18.7 (Debian 18.7-1.pgdg13+5)",
    "mysql-8.4": "8.4.13",
    "mysql-9.7": "9.7.1",
    "sqlserver-2022": "16",
    "sqlserver-2025": "17",
}
POSTGRES_COMMAND = [
    "sh",
    "-c",
    "chown postgres:postgres /etc/darkraise/server.key && chmod 0600 /etc/darkraise/server.key"
    " && exec docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/etc/darkraise/server.crt"
    " -c ssl_key_file=/etc/darkraise/server.key -c hba_file=/etc/darkraise/pg_hba.conf -c max_wal_size=48MB -c min_wal_size=32MB",
]
ROLE_KEYS = ["scram", "password", "md5", "scram_nfkc"]
MYSQL_ROLE_KEYS = {
    "mysql-8.4": ["sha2", "sha2_plain", "native", "sha2_utf8", "admin", "role_user", "create_only"],
    "mysql-9.7": ["sha2", "sha2_plain", "sha2_utf8", "admin", "role_user", "create_only"],
}
MYSQL_START = (
    "chown mysql:mysql /etc/darkraise/server.key && chmod 0600 /etc/darkraise/server.key"
    " && exec docker-entrypoint.sh mysqld --ssl-ca=/etc/darkraise/ca.crt --ssl-cert=/etc/darkraise/server.crt"
    " --ssl-key=/etc/darkraise/server.key --disable-log-bin"
)
MYSQL_COMMANDS = {
    "mysql-8.4": ["sh", "-c", MYSQL_START + " --mysql-native-password=ON"],
    "mysql-9.7": ["sh", "-c", MYSQL_START],
}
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
                ("mysql-9.7", "mysql", "9.7", "3306"),
                ("sqlserver-2022", "sqlserver", "2022", "1433"),
                ("sqlserver-2025", "sqlserver", "2025", "1433"),
            ],
        )

    def test_servers_bound_their_log_growth(self):
        services = load_script().load_compose()["services"]

        for service_id in POSTGRES:
            self.assertEqual(services[service_id]["command"], POSTGRES_COMMAND, service_id)
        for service_id in MYSQL:
            self.assertEqual(services[service_id]["command"], MYSQL_COMMANDS[service_id], service_id)

    # The image, memory limit, volumes and commands are test_data_ci_services_acceptance.py's.
    def test_mysql_services_share_one_shape(self):
        services = load_script().load_compose()["services"]
        old, new = services["mysql-8.4"], services["mysql-9.7"]

        for key in ("ports", "environment", "healthcheck"):
            self.assertEqual(old[key], new[key], key)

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

    def test_the_mysql_init_scripts_create_the_announced_users(self):
        servers = load_script()

        for service_id in MYSQL:
            version = service_id.split("-")[1]
            with self.subTest(service_id):
                with open(os.path.join(TOOLS, "data", "mysql", f"init-{version}.sql"), encoding="utf-8") as f:
                    script = f.read()
                roles = servers.mysql_roles(version)
                self.assertEqual(list(roles), MYSQL_ROLE_KEYS[service_id])
                created = re.findall(r"^CREATE USER '([^']+)'@'%' IDENTIFIED (?:WITH (\w+) )?BY '([^']+)'", script, re.M)
                self.assertEqual({user: password for user, _, password in created},
                                 {role["user"]: role["password"] for role in roles.values()})
                plugins = {user: plugin for user, plugin, _ in created}
                self.assertEqual(plugins.pop("darkraise_native", None), "mysql_native_password" if version == "8.4" else None)
                self.assertEqual(set(plugins.values()), {"caching_sha2_password"})
                self.assertNotEqual(version == "9.7", "mysql_native_password" in script)
                self.assertRegex(script, r"CREATE USER 'darkraise_sha2'@'%' [^;]* REQUIRE SSL;")
                self.assertEqual(len(re.findall(r"REQUIRE SSL", script)), 1)
                self.assertIn("GRANT SYSTEM_VARIABLES_ADMIN, RELOAD, BACKUP_ADMIN ON *.* TO 'darkraise_admin'@'%';", script)
                self.assertNotIn("CONNECTION_ADMIN", script)
                self.assertIn("CREATE ROLE 'darkraise_extra';", script)
                self.assertIn("GRANT 'darkraise_extra' TO 'darkraise_role_user'@'%';", script)
                self.assertNotIn("DEFAULT ROLE", script)
                test_users = ["darkraise", *(role["user"] for role in roles.values())]
                self.assertIn(
                    "GRANT SELECT ON performance_schema.events_transactions_current TO "
                    + ", ".join(f"'{user}'@'%'" for user in test_users) + ";",
                    script,
                )
                self.assertEqual(roles["sha2_utf8"], {"user": "darkraise_sha2_utf8", "password": "P\u00e4ssw\u00f6rt_1"})

    def test_the_mysql_entries_announce_a_role_that_cannot_drop(self):
        servers = load_script()

        for service_id in MYSQL:
            version = service_id.split("-")[1]
            with self.subTest(service_id):
                with open(os.path.join(TOOLS, "data", "mysql", f"init-{version}.sql"), encoding="utf-8") as f:
                    script = f.read()
                self.assertEqual(servers.mysql_roles(version)["create_only"],
                                 {"user": "darkraise_create_only", "password": "Darkraise_create_only_1"})
                grants = re.findall(r"^GRANT (.*) ON (\S+) TO (.*);$", script, re.M)
                own = [(privileges, target) for privileges, target, users in grants if "'darkraise_create_only'@'%'" in users]
                self.assertIn(("SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, REFERENCES", "`drt\\_%`.*"), own)
                self.assertFalse([privileges for privileges, _ in own if "DROP" in privileges or "ALL" in privileges])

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
            "mysql-9.7 provider=mysql version=9.7 port=3306\n"
            "sqlserver-2022 provider=sqlserver version=2022 port=1433\n"
            "sqlserver-2025 provider=sqlserver version=2025 port=1433\n",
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
            "mysql-9.7": ("mysql", "9.7"),
            "sqlserver-2022": ("sqlserver", "2022"),
            "sqlserver-2025": ("sqlserver", "2025"),
        }
        script = load_script()
        roles = {"postgres": lambda version: script.ROLES, "mysql": script.mysql_roles, "sqlserver": lambda version: script.SQLSERVER_ROLES}
        servers = [
            {
                "id": service_id,
                "provider": provider,
                "version": version,
                "host": "127.0.0.1",
                "port": self.port,
                "user": "darkraise",
                "password": "Darkraise_test_1",
                "database": "darkraise_test",
                "ca": os.path.join(self.certificates(), "ca.crt"),
                "roles": roles[provider](version),
            }
            for service_id, (provider, version) in ports.items()
        ]
        for server in servers:
            if server["provider"] == "sqlserver":
                server["certificate"] = os.path.join(self.certificates(), "server.crt")
        return servers


class ServersUpTests(FakeDockerTestCase):
    def test_up_starts_checks_and_writes_the_file(self):
        self.scenario()
        self.available(16777216)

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
        self.assertEqual([len(executed[s]) for s in SERVICES], [1, 1, 1, 1, 2, 2])
        for service_id in SQLSERVER:
            setup, version = (calls[i] for i in executed[service_id])
            self.assertIn("sa", setup)
            self.assertIn("create database", setup[-1])
            self.assertIn("ProductMajorVersion", version[-1])
        self.assertGreater(min(indexes[-1] for indexes in executed.values()), max(ups))
        for service_id in SQLSERVER:
            own_up = next(i for i in ups if calls[i][-1] == service_id)
            self.assertEqual(executed[service_id][0], own_up + 1)
        self.assertEqual(
            [call for call in calls if call[0] == "port"],
            [["port", s, "5432" if s in POSTGRES else "3306" if s in MYSQL else "1433"] for s in SERVICES],
        )
        for call in calls:
            self.assertNotIn("--remove-orphans", call)
            self.assertFalse([arg for arg in call if str(self.port) in arg], call)

        printed = result.stdout.splitlines()
        self.assertIn(f"host {socket.gethostname()}: 16384 MB available, {self.needed()} MB needed", printed)
        path_line = printed.index(self.out)
        for service_id in SERVICES:
            pattern = re.compile(rf"^{re.escape(f'{service_id} 127.0.0.1:{self.port} version {REPORTED[service_id]}')} started in [\d.]+ s$")
            matching = [i for i, line in enumerate(printed) if pattern.match(line)]
            self.assertEqual(len(matching), 1, result.stdout)
            self.assertGreater(matching[0], path_line)
        self.assertEqual(self.servers_file(), self.expected_servers())

    def test_postgres_gets_certificates_and_files_before_start(self):
        self.scenario()
        self.available(16777216)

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
        self.assertEqual(
            sorted(os.listdir(self.certificates())),
            ["ca.crt", "etc-darkraise", "etc-darkraise-mysql", "etc-darkraise-sqlserver", "mssql-2022.conf", "mssql-2025.conf",
             "server.crt", "server.key"],
        )

    def test_mysql_services_copy_tls_files_and_version_init_script(self):
        self.scenario()
        self.available(16777216)

        result = self.up()

        self.assertEqual(result.returncode, 0, result.stderr)
        calls = self.calls()
        staged = os.path.join(self.certificates(), "etc-darkraise-mysql")
        for service_id in MYSQL:
            init = os.path.join(TOOLS, "data", "mysql", f"init-{service_id.split('-')[1]}.sql")
            with self.subTest(service_id):
                prepared = [
                    i
                    for i, call in enumerate(calls)
                    if call[0] in ("create", "cp", "up") and any(arg == service_id or arg.startswith(service_id + ":") for arg in call)
                ]
                self.assertEqual(
                    [calls[i] for i in prepared],
                    [
                        ["create", service_id],
                        ["cp", staged + "/.", f"{service_id}:/etc/darkraise"],
                        ["cp", init, f"{service_id}:/docker-entrypoint-initdb.d/{os.path.basename(init)}"],
                        calls[prepared[3]],
                    ],
                )
                self.assertEqual(calls[prepared[3]][0], "up")
        self.assertEqual(sorted(os.listdir(staged)), ["ca.crt", "server.crt", "server.key"])
        for name in ("ca.crt", "server.crt", "server.key"):
            with open(os.path.join(staged, name), "rb") as a, open(os.path.join(self.certificates(), name), "rb") as b:
                self.assertEqual(a.read(), b.read(), name)

    def test_sqlserver_services_copy_certificate_and_conf(self):
        self.scenario()
        self.available(16777216)

        result = self.up()

        self.assertEqual(result.returncode, 0, result.stderr)
        calls = self.calls()
        staged = os.path.join(self.certificates(), "etc-darkraise-sqlserver")
        for service_id in SQLSERVER:
            conf = os.path.join(self.certificates(), f"mssql-{service_id.split('-')[1]}.conf")
            with self.subTest(service_id):
                prepared = [
                    i
                    for i, call in enumerate(calls)
                    if call[0] in ("create", "cp", "up") and any(arg == service_id or arg.startswith(service_id + ":") for arg in call)
                ]
                self.assertEqual(
                    [calls[i] for i in prepared],
                    [
                        ["create", service_id],
                        ["cp", staged + "/.", f"{service_id}:/etc/darkraise"],
                        ["cp", conf, f"{service_id}:/var/opt/mssql/mssql.conf"],
                        calls[prepared[3]],
                    ],
                )
                self.assertEqual(calls[prepared[3]][0], "up")
        self.assertEqual(sorted(os.listdir(staged)), ["server.crt", "server.key"])
        # The container got a world-readable copy; the host copy is the owner's alone again.
        self.assertEqual(os.stat(os.path.join(staged, "server.key")).st_mode & 0o777, 0o600)
        for version, protocols in (("2022", "1.2"), ("2025", "1.2 1.3")):
            with open(os.path.join(self.certificates(), f"mssql-{version}.conf"), encoding="utf-8") as f:
                settings = f.read().splitlines()
            for line in ("[network]", "tlscert = /etc/darkraise/server.crt", "tlskey = /etc/darkraise/server.key",
                         f"tlsprotocols = {protocols}", "forceencryption = 0"):
                self.assertIn(line, settings, version)

    def test_sqlserver_key_stays_private_when_the_copy_fails(self):
        servers = load_script()
        certificates = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, certificates, True)
        for name in ("server.crt", "server.key"):
            with open(os.path.join(certificates, name), "w", encoding="utf-8") as f:
                f.write(name)
        os.chmod(os.path.join(certificates, "server.key"), 0o600)

        def refuse(project, service_id, source, destination):
            raise servers.Failure(f"{service_id}: cannot copy", service_id)

        with mock.patch.object(servers, "_create"), mock.patch.object(servers, "_copy", refuse):
            with self.assertRaises(servers.Failure):
                servers._prepare_sqlserver("p1", "sqlserver-2022", "2022", certificates)

        key = os.path.join(certificates, "etc-darkraise-sqlserver", "server.key")
        self.assertEqual(os.stat(key).st_mode & 0o777, 0o600)

    def test_mysql_entries_announce_ca_and_roles(self):
        self.scenario()
        self.available(16777216)

        result = self.up(*MYSQL)

        self.assertEqual(result.returncode, 0, result.stderr)
        entries = {entry["id"]: entry for entry in self.servers_file() if entry["provider"] == "mysql"}
        self.assertEqual(list(entries), MYSQL)
        for service_id, entry in entries.items():
            with self.subTest(service_id):
                self.assertEqual(entry["ca"], os.path.join(self.certificates(), "ca.crt"))
                self.assertTrue(os.path.isfile(entry["ca"]))
                self.assertEqual(list(entry["roles"]), MYSQL_ROLE_KEYS[service_id])
                self.assertEqual(entry["roles"]["sha2"], {"user": "darkraise_sha2", "password": "Darkraise_sha2_1"})
                self.assertEqual(entry["roles"]["sha2_utf8"]["password"], "P\u00e4ssw\u00f6rt_1")
                self.assertEqual(entry["user"], "darkraise")

    def test_servers_file_announces_ca_and_roles(self):
        self.scenario()
        self.available(16777216)

        result = self.up()

        self.assertEqual(result.returncode, 0, result.stderr)
        # MySQL entries are test_mysql_entries_announce_ca_and_roles'.
        for entry in (e for e in self.servers_file() if e["provider"] != "mysql"):
            with self.subTest(entry["id"]):
                if entry["provider"] == "postgres":
                    self.assertEqual(entry["ca"], os.path.join(self.certificates(), "ca.crt"))
                    self.assertTrue(os.path.isabs(entry["ca"]) and os.path.isfile(entry["ca"]))
                    self.assertEqual(list(entry["roles"]), ROLE_KEYS)
                    self.assertEqual(entry["roles"]["md5"], {"user": "darkraise_md5", "password": "Darkraise_md5_1"})
                else:
                    self.assertEqual(entry["ca"], os.path.join(self.certificates(), "ca.crt"))
                    self.assertEqual(entry["certificate"], os.path.join(self.certificates(), "server.crt"))
                    self.assertEqual(entry["roles"], {"admin": {"user": "darkraise_admin", "password": "Darkraise_admin_1"}})

    def test_cp_falls_back_to_docker_cp(self):
        self.scenario(cp={"postgres-18:/etc/darkraise": {"exit": 1, "stderr": "no such service\n"}})
        self.available(16777216)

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

    def test_up_without_openssl_refuses_for_every_provider(self):
        self.scenario()
        self.available(16777216)
        os.symlink(sys.executable, os.path.join(self.bin, "python3"))

        for service_id in ("postgres-18", "mysql-8.4", "sqlserver-2022"):
            with self.subTest(service_id):
                result = self.up(service_id, PATH=self.bin)
                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stderr.splitlines(), ["servers: openssl is not installed"])
                self.assertEqual(self.calls(), [])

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
        self.available(16777216)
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
            ("pull fails", 16777216, {"pull": {"default": {"exit": 1}}}, ["servers: image pull failed"], False),
            (
                "mysql never healthy",
                16777216,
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
                16777216,
                {"exec": {"mysql-8.4": {"stdout": "8.40.1\n"}}},
                ["servers: mysql-8.4 reports version 8.40.1, expected 8.4"],
                True,
            ),
            (
                "postgres port is closed",
                16777216,
                {"port": {"postgres-18": {"stdout": f"127.0.0.1:{closed_port}\n"}}},
                [f"servers: postgres-18 refuses a connection from the host on 127.0.0.1:{closed_port}"],
                True,
            ),
            (
                "sqlserver setup fails",
                16777216,
                {"exec": {"sqlserver-2022": {"exit": 1, "stderr": "Login failed\n"}}},
                ["servers: sqlserver-2022: setup failed"],
                True,
            ),
            (
                "docker cannot list the services",
                16777216,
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
        self.available(16777216)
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
                self.available(16777216)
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


# One script for every PostgreSQL tool native-up runs; it acts by its own name. Each call appends its argv, every PG*
# variable of its environment and, for initdb, the password file's text to the log.
FAKE_POSTGRES_TOOL = """#!{python}
import json
import os
import sys

name = os.path.basename(sys.argv[0])
args = sys.argv[1:]
entry = {{"tool": name, "args": args, "pg": {{key: value for key, value in os.environ.items() if key.upper().startswith("PG")}}}}
if name == "initdb":
    with open(args[args.index("--pwfile") + 1], encoding="utf-8") as f:
        entry["password"] = f.read()
if name == "psql":
    passfile = [word[len("passfile="):] for word in args[args.index("-d") + 1].split() if word.startswith("passfile=")]
    if passfile:
        with open(passfile[0], encoding="utf-8") as f:
            entry["passfile"] = f.read()
with open(os.environ["FAKE_PG_LOG"], "a", encoding="utf-8") as f:
    f.write(json.dumps(entry) + "\\n")


def data_directory():
    return args[args.index("-D") + 1]


if name == "postgres" and args == ["--version"]:
    print("postgres (PostgreSQL) 17.12")
elif name == "initdb":
    os.makedirs(data_directory())
    with open(os.path.join(data_directory(), "postgresql.conf"), "w", encoding="utf-8") as f:
        f.write("# the fake initdb's settings\\nshared_buffers = 128MB\\n")
elif name == "pg_ctl" and args[0] == "start":
    with open(os.path.join(data_directory(), "server.log"), "w", encoding="utf-8") as f:
        f.writelines(f"server log line {{number}}\\n" for number in range(1, 61))
    with open(os.path.join(data_directory(), "postmaster.pid"), "w", encoding="utf-8") as f:
        f.write("4242\\n")
elif name == "pg_ctl" and args[0] == "stop":
    # As pg_ctl: a server that is not running is a failed stop; FAKE_PG_CTL_STOP_EXIT is a server that would not stop.
    pid = os.path.join(data_directory(), "postmaster.pid")
    if not os.path.exists(pid):
        print("pg_ctl: PID file does not exist", file=sys.stderr)
        sys.exit(1)
    if os.environ.get("FAKE_PG_CTL_STOP_EXIT"):
        print("pg_ctl: server does not shut down", file=sys.stderr)
        sys.exit(int(os.environ["FAKE_PG_CTL_STOP_EXIT"]))
    os.remove(pid)
elif name == "pg_isready":
    sys.exit(int(os.environ.get("FAKE_PG_ISREADY_EXIT", "0")))
elif name == "psql" and "show server_version" in args:
    print(os.environ.get("FAKE_PG_SERVER_VERSION", "17.12"))
"""
NATIVE_TOOLS = ["initdb", "pg_ctl", "pg_isready", "psql", "postgres"]
INSTALLED_SERVER_VARIABLES = {"PGDATA": "/installed/data", "PGHOST": "installed.example", "PGPORT": "6543", "PGUSER": "installed"}


class NativeTestCase(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.bin = os.path.join(self.dir, "bin")
        os.mkdir(self.bin)
        self.log = os.path.join(self.dir, "calls.log")
        self.out = os.path.join(self.dir, "s.json")
        self.cluster = self.out + ".cluster"
        self.certificates = self.out + ".certs"
        self.script = load_script()

    def install(self, tools=NATIVE_TOOLS):
        for name in tools:
            path = os.path.join(self.bin, name)
            with open(path, "w", encoding="utf-8") as f:
                f.write(FAKE_POSTGRES_TOOL.format(python=sys.executable))
            os.chmod(path, 0o755)

    def main(self, *args, **values):
        environment = {**INSTALLED_SERVER_VARIABLES, "FAKE_PG_LOG": self.log, **values}
        stdout, stderr = io.StringIO(), io.StringIO()
        with mock.patch.dict(os.environ, environment), mock.patch("signal.signal"), contextlib.redirect_stdout(
            stdout
        ), contextlib.redirect_stderr(stderr):
            code = self.script.main(list(args))
        return code, stdout.getvalue(), stderr.getvalue()

    def native_up(self, *args, **values):
        return self.main("native-up", "--out", self.out, "--bin", self.bin, *args, **values)

    def calls(self, tool=None):
        if not os.path.exists(self.log):
            return []
        with open(self.log, encoding="utf-8") as f:
            calls = [json.loads(line) for line in f]
        return [call for call in calls if tool is None or call["tool"] == tool]

    def assert_nothing_left(self):
        for path in (self.out, self.cluster, self.certificates):
            self.assertFalse(os.path.exists(path), path)


class NativeServerTests(NativeTestCase):
    def test_missing_binary_is_named_and_nothing_is_written(self):
        self.install([name for name in NATIVE_TOOLS if name != "initdb"])

        code, _, errors = self.native_up()

        self.assertEqual(code, 1)
        self.assertIn(f"servers: initdb not found in {self.bin}", errors)
        self.assert_nothing_left()
        self.assertEqual(self.calls(), [])

    def test_existing_cluster_refuses_and_changes_nothing(self):
        self.install()
        os.makedirs(self.cluster)
        marker = os.path.join(self.cluster, "marker")
        with open(marker, "wb") as f:
            f.write(b"installed bytes\n")

        code, _, errors = self.native_up()

        self.assertEqual(code, 1)
        self.assertIn(f"servers: {self.out}.cluster exists; run servers.py native-down --out {self.out} first", errors)
        with open(marker, "rb") as f:
            self.assertEqual(f.read(), b"installed bytes\n")
        self.assertFalse(os.path.exists(self.out))
        self.assertFalse(os.path.exists(self.certificates))
        self.assertEqual(self.calls(), [])

    def test_native_down_with_nothing_is_success(self):
        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 0, errors)
        self.assert_nothing_left()

    def test_calls_name_their_target_and_carry_no_pg_variable(self):
        self.install()

        code, output, errors = self.native_up()

        self.assertEqual(code, 0, errors)
        calls = self.calls()
        self.assertEqual({call["tool"] for call in calls}, set(NATIVE_TOOLS))
        with open(self.out, encoding="utf-8") as f:
            (entry,) = json.load(f)
        port = entry["port"]
        for call in calls:
            args = call["args"]
            if call["tool"] in ("initdb", "pg_ctl"):
                self.assertEqual(args[args.index("-D") + 1], self.cluster, args)
            if call["tool"] == "pg_isready":
                for flag, value in (("-h", "127.0.0.1"), ("-p", str(port)), ("-U", "darkraise")):
                    self.assertEqual(args[args.index(flag) + 1], value, args)
            if call["tool"] == "psql":
                database = re.search(r"dbname=(\S+)", args[args.index("-d") + 1]).group(1)
                passfile = re.search(r" passfile=(\S+)$", args[args.index("-d") + 1]).group(1)
                self.assertEqual(
                    args[args.index("-d") + 1],
                    f"host=127.0.0.1 port={port} user=darkraise dbname={database} sslmode=verify-full"
                    f" sslrootcert={self.certificates}/ca.crt passfile={passfile}",
                )
                self.assertEqual(call["passfile"], f"127.0.0.1:{port}:*:darkraise:Darkraise_test_1\n")
                self.assertFalse(os.path.exists(passfile), passfile)
                self.assertEqual(call["pg"], {"PGCLIENTENCODING": "UTF8"})
            else:
                self.assertEqual(call["pg"], {}, call["tool"])

        (initdb,) = self.calls("initdb")
        args = initdb["args"]
        self.assertEqual(args[args.index("-E") + 1], "UTF8")
        self.assertIn("--locale=C", args)
        self.assertEqual(args[args.index("-U") + 1], "darkraise")
        self.assertEqual(initdb["password"], "Darkraise_test_1")
        self.assertFalse(os.path.exists(args[args.index("--pwfile") + 1]))

        psql = [" ".join(call["args"]) for call in self.calls("psql")]
        self.assertTrue(any("CREATE DATABASE darkraise_test ENCODING 'UTF8' TEMPLATE template0" in call for call in psql), psql)
        roles = os.path.join(os.path.dirname(SCRIPT), "postgres", "darkraise-roles.sql")
        self.assertTrue(any("dbname=darkraise_test" in call and f"-f {roles}" in call for call in psql), psql)

        with open(os.path.join(self.cluster, "postgresql.conf"), encoding="utf-8") as f:
            settings = [line.split("=", 1) for line in f.read().splitlines() if line and not line.startswith("#")]
        settings = {name.strip(): value.strip() for name, value in settings}
        expected = {
            "port": str(port),
            "listen_addresses": "'127.0.0.1'",
            "ssl": "on",
            "ssl_cert_file": f"'{self.certificates}/server.crt'",
            "ssl_key_file": f"'{self.certificates}/server.key'",
            "hba_file": f"'{self.certificates}/pg_hba.conf'",
            "max_wal_size": "48MB",
            "min_wal_size": "32MB",
            "unix_socket_directories": f"'{self.cluster}'",
        }
        self.assertEqual({name: settings.get(name) for name in expected}, expected)
        with open(os.path.join(self.cluster, "postgresql.conf"), encoding="utf-8") as f:
            last = [line.split("=", 1)[0].strip() for line in f.read().splitlines()[-7:]]
        self.assertEqual(last, ["port", "listen_addresses", "ssl", "ssl_cert_file", "ssl_key_file", "hba_file", "unix_socket_directories"])
        with open(os.path.join(self.certificates, "pg_hba.conf"), "rb") as copied, open(
            os.path.join(os.path.dirname(SCRIPT), "postgres", "pg_hba.native.conf"), "rb"
        ) as original:
            self.assertEqual(copied.read(), original.read())
        for name in ("ca.crt", "server.crt", "server.key"):
            self.assertTrue(os.path.isfile(os.path.join(self.certificates, name)), name)

        self.assertEqual(
            entry,
            {
                "id": "postgres-17",
                "provider": "postgres",
                "version": "17",
                "host": "127.0.0.1",
                "port": port,
                "user": "darkraise",
                "password": "Darkraise_test_1",
                "database": "darkraise_test",
                "ca": os.path.join(self.certificates, "ca.crt"),
                "roles": self.script.ROLES,
            },
        )
        lines = output.splitlines()
        self.assertEqual(lines[0], self.out)
        self.assertRegex(lines[1], rf"^postgres-17 127\.0\.0\.1:{port} version 17\.12 started in \d+\.\d s$")

        code, _, errors = self.main("native-down", "--out", self.out)
        self.assertEqual(code, 0, errors)
        stops = [call["args"] for call in self.calls("pg_ctl") if call["args"][0] == "stop"]
        self.assertEqual(stops, [["stop", "-D", self.cluster, "-m", "fast"]])
        self.assertTrue(all(call["pg"] == {} for call in self.calls("pg_ctl")))
        self.assert_nothing_left()

    def test_the_host_cluster_trusts_no_connection(self):
        def entries(name):
            with open(os.path.join(TOOLS, "data", "postgres", name), encoding="utf-8") as f:
                return [line.split() for line in f if line.strip() and not line.startswith("#")]

        native = entries("pg_hba.native.conf")
        roles = [entry for entry in entries("pg_hba.conf") if any(user.startswith("darkraise_") for user in entry[2].split(","))]

        self.assertEqual([entry for entry in native if entry[-1] not in ("scram-sha-256", "password", "md5")], [])
        self.assertEqual(native[: len(roles)], roles)
        self.assertEqual(native[len(roles) :], [["host", "all", "all", "127.0.0.1/32", "scram-sha-256"]])

    def test_a_stop_that_fails_keeps_the_cluster_and_fails(self):
        self.install()
        self.assertEqual(self.native_up()[0], 0)

        code, _, errors = self.main("native-down", "--out", self.out, FAKE_PG_CTL_STOP_EXIT="1")

        self.assertEqual(code, 1)
        self.assertIn(f"servers: pg_ctl stop failed for {self.cluster} (exit 1); kept {self.cluster}, {self.certificates}, {self.out}", errors)
        for path in (self.out, self.cluster, self.certificates):
            self.assertTrue(os.path.exists(path), path)

        code, _, errors = self.main("native-down", "--out", self.out)
        self.assertEqual(code, 0, errors)
        self.assert_nothing_left()

    def test_a_cluster_that_may_be_running_is_kept_without_pg_ctl(self):
        self.install()
        self.assertEqual(self.native_up()[0], 0)
        os.remove(os.path.join(self.bin, "pg_ctl"))

        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 1)
        self.assertIn(f"servers: no pg_ctl to stop {self.cluster} with", errors)
        self.assertIn(f"servers: {self.cluster} has a postmaster.pid; kept {self.cluster}, {self.certificates}, {self.out}", errors)
        for path in (self.out, self.cluster, self.certificates):
            self.assertTrue(os.path.exists(path), path)

        os.remove(os.path.join(self.cluster, "postmaster.pid"))
        code, _, errors = self.main("native-down", "--out", self.out)
        self.assertEqual(code, 0, errors)
        self.assert_nothing_left()

    def test_a_server_that_already_stopped_is_deleted(self):
        self.install()
        self.assertEqual(self.native_up()[0], 0)
        os.remove(os.path.join(self.cluster, "postmaster.pid"))

        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 0, errors)
        self.assertNotIn("pg_ctl stop failed", errors)
        self.assert_nothing_left()

    def test_a_failed_start_cleans_up_and_prints_the_log_tail(self):
        self.install()

        code, _, errors = self.native_up("--timeout", "1", FAKE_PG_ISREADY_EXIT="2")

        self.assertEqual(code, 1)
        self.assertIn("server log line 11\n", errors)
        self.assertIn("server log line 60\n", errors)
        self.assertNotIn("server log line 10\n", errors)
        self.assertTrue([call for call in self.calls("pg_ctl") if call["args"][0] == "stop"])
        self.assert_nothing_left()

    def test_a_wrong_server_version_fails(self):
        self.install()

        code, _, errors = self.native_up(FAKE_PG_SERVER_VERSION="16.4")

        self.assertEqual(code, 1)
        self.assertRegex(errors, r"servers: .*16\.4.*17")
        self.assertTrue([call for call in self.calls("pg_ctl") if call["args"][0] == "stop"])
        self.assert_nothing_left()


def installed_binaries():
    if os.environ.get("PGBIN"):
        return os.environ["PGBIN"]
    candidates = [os.path.join("/usr/lib/postgresql", name, "bin") for name in os.listdir("/usr/lib/postgresql")] if os.path.isdir(
        "/usr/lib/postgresql"
    ) else []
    candidates = [path for path in candidates if os.path.isfile(os.path.join(path, "initdb"))]
    return max(candidates, key=lambda path: int(re.sub(r"\D", "", path.split(os.sep)[-2]) or 0), default=None)


class NativeRoundTripTests(unittest.TestCase):
    def test_round_trip_changes_nothing_outside_its_paths(self):
        binaries = installed_binaries()
        in_ci = os.environ.get("GITHUB_ACTIONS") == "true"
        if binaries is None:
            if in_ci:
                self.fail("no PostgreSQL binaries: PGBIN is unset and /usr/lib/postgresql holds none")
            self.skipTest("no PostgreSQL binaries: PGBIN is unset and /usr/lib/postgresql holds none")
        if hasattr(os, "geteuid") and os.geteuid() == 0:
            if in_ci:
                self.fail("the tool tests run as root, which initdb refuses")
            self.skipTest("running as root, which initdb refuses")

        directory = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, directory, True)
        keep = os.path.join(directory, "keep.txt")
        with open(keep, "wb") as f:
            f.write(b"not the cluster's\n")
        kept = (os.stat(keep).st_mtime_ns, b"not the cluster's\n")
        out = os.path.join(directory, "s.json")
        script = load_script()
        environment = {name: value for name, value in os.environ.items() if not name.upper().startswith("PG")}

        stdout, stderr = io.StringIO(), io.StringIO()
        with mock.patch.dict(os.environ, environment, clear=True), mock.patch("signal.signal"), contextlib.redirect_stdout(
            stdout
        ), contextlib.redirect_stderr(stderr):
            code = script.main(["native-up", "--out", out, "--bin", binaries])
        self.addCleanup(script.main, ["native-down", "--out", out])
        self.assertEqual(code, 0, stderr.getvalue())

        with open(out, encoding="utf-8") as f:
            (entry,) = json.load(f)
        psql = os.path.join(binaries, "psql")

        target = (
            f"host={entry['host']} port={entry['port']} user={entry['user']} dbname={entry['database']}"
            f" sslmode=verify-full sslrootcert={entry['ca']}"
        )

        def query(sql):
            result = subprocess.run(
                [psql, "-X", "-d", target, "-Atc", sql],
                capture_output=True,
                text=True,
                timeout=60,
                env={**environment, "PGPASSWORD": entry["password"]},
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            return result.stdout.strip()

        refused = subprocess.run(
            [psql, "-X", "-w", "-d", target, "-Atc", "select 1"], capture_output=True, text=True, timeout=60, env=environment
        )
        self.assertNotEqual(refused.returncode, 0, "the cluster let a connection in without a password")
        self.assertEqual(query("show ssl"), "on")
        self.assertEqual(query("select 1 from pg_roles where rolname = 'darkraise_md5'"), "1")
        self.assertEqual(query("select 1 from pg_extension where extname = 'citext'"), "1")

        with mock.patch.dict(os.environ, environment, clear=True), contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(script.main(["native-down", "--out", out]), 0)
        self.assertEqual(os.listdir(directory), ["keep.txt"])
        with open(keep, "rb") as f:
            self.assertEqual((os.stat(keep).st_mtime_ns, f.read()), kept)


class ConnectionTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.out = os.path.join(self.dir, "s.json")
        self.ca = os.path.join(self.dir, "s.json.certs", "ca.crt")
        servers = [
            {"id": "postgres-18", "provider": "postgres", "version": "18", "host": "127.0.0.1", "port": 54018, "user": "darkraise",
             "password": "Darkraise_test_1", "database": "darkraise_test", "ca": self.ca, "roles": {}},
            {"id": "mysql-8.4", "provider": "mysql", "version": "8.4", "host": "127.0.0.1", "port": 33084, "user": "darkraise",
             "password": "Darkraise_test_1", "database": "darkraise_test", "ca": self.ca, "roles": {}},
            {"id": "oracle-23", "provider": "oracle", "version": "23", "host": "127.0.0.1", "port": 15210,
             "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test", "ca": None, "roles": {}},
        ]
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump(servers, f)

    def main(self, *args):
        stdout, stderr = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
            code = load_script().main(list(args))
        return code, stdout.getvalue(), stderr.getvalue()

    def test_prints_the_string_for_a_postgres_entry(self):
        code, output, errors = self.main("connection", "--out", self.out, "--database", "darkraise_sample", "postgres-18")

        self.assertEqual(code, 0, errors)
        self.assertEqual(
            output,
            "Host=127.0.0.1;Port=54018;Username=darkraise;Password=Darkraise_test_1;Database=darkraise_sample;"
            f"SSL Mode=VerifyFull;Root Certificate={self.ca}\n",
        )

        code, output, errors = self.main("connection", "--out", self.out, "postgres-18")

        self.assertEqual(code, 0, errors)
        self.assertIn(";Database=darkraise_test;", output)

    def test_prints_the_string_for_a_mysql_entry(self):
        code, output, errors = self.main("connection", "--out", self.out, "--database", "darkraise_sample", "mysql-8.4")

        self.assertEqual(code, 0, errors)
        self.assertEqual(
            output,
            "Server=127.0.0.1;Port=33084;User ID=darkraise;Password=Darkraise_test_1;Database=darkraise_sample;"
            f"SSL Mode=VerifyFull;SSL CA={self.ca}\n",
        )

    def test_missing_and_unsupported_entries_fail(self):
        code, output, errors = self.main("connection", "--out", self.out, "postgres-99")
        self.assertEqual(code, 1)
        self.assertEqual(output, "")
        self.assertIn(f"servers: no server postgres-99 in {self.out}", errors)

        code, output, errors = self.main("connection", "--out", self.out, "oracle-23")
        self.assertEqual(code, 1)
        self.assertEqual(output, "")
        self.assertIn("servers: oracle-23 is not a PostgreSQL, MySQL or SQL Server server", errors)


class SqlServerServicesTests(FakeDockerTestCase):
    def services(self):
        return load_script().load_compose()["services"]

    def test_sqlserver_2025_service_pinned(self):
        services = self.services()

        self.assertIn("sqlserver-2025", services)
        service = services["sqlserver-2025"]
        self.assertRegex(service["image"], r"^mcr\.microsoft\.com/mssql/server:2025-latest@sha256:[0-9a-f]{64}$")
        self.assertEqual(service["labels"]["darkraise.provider"], "sqlserver")
        self.assertEqual(service["labels"]["darkraise.version"], "2025")
        self.assertEqual(service["mem_limit"], "2560m")
        self.assertEqual(service["mem_limit"], services["sqlserver-2022"]["mem_limit"])

    def test_sqlserver_is_a_tls_provider(self):
        script = load_script()

        self.assertIn("sqlserver", script.TLS_PROVIDERS)
        self.assertEqual(script.SQLSERVER_MAJOR_VERSIONS["2025"], 17)

    def test_entry_carries_ca_certificate_and_admin(self):
        self.scenario()
        self.available(16777216)

        result = self.up("sqlserver-2022")

        self.assertEqual(result.returncode, 0, result.stderr)
        entry = next(entry for entry in self.servers_file() if entry["id"] == "sqlserver-2022")
        self.assertEqual(entry["ca"], os.path.join(self.certificates(), "ca.crt"))
        self.assertEqual(entry["certificate"], os.path.join(self.certificates(), "server.crt"))
        self.assertTrue(os.path.isfile(entry["ca"]) and os.path.isfile(entry["certificate"]))
        self.assertEqual(entry["roles"]["admin"]["user"], "darkraise_admin")

    def test_setup_sql_grants_and_snapshot(self):
        script = load_script()

        setup = script._sqlserver_setup(self.services()["sqlserver-2022"])

        self.assertIn("ALLOW_SNAPSHOT_ISOLATION ON", setup)
        self.assertIn("CREATE LOGIN darkraise_admin", setup)
        self.assertIn("GRANT ALTER SETTINGS TO darkraise_admin", setup)
        self.assertIn("GRANT VIEW SERVER STATE TO darkraise_admin", setup)

    def test_setup_sql_creates_the_orm_databases(self):
        script = load_script()

        setup = script._sqlserver_setup(self.services()["sqlserver-2022"])

        self.assertIn("create database [darkraise_orm] collate Latin1_General_100_BIN2; ", setup)
        self.assertIn("create database [darkraise_orm_ci]; ", setup)
        for database in script.SQLSERVER_ORM_DATABASES:
            self.assertIn(f"use [{database}]; if not exists (select 1 from sys.database_principals where name = N''darkraise_admin'')", setup)
        self.assertIn("GRANT ALTER ANY LOGIN TO darkraise_admin", setup)
        self.assertIn("GRANT ALTER ANY CONNECTION TO darkraise_admin", setup)
        self.assertNotIn("READ_COMMITTED_SNAPSHOT", setup)

    def test_connection_prints_sqlclient_string(self):
        ca = os.path.join(self.dir, "s.json.certs", "ca.crt")
        entry = {"id": "sqlserver-2022", "provider": "sqlserver", "version": "2022", "host": "127.0.0.1", "port": 14330,
                 "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test", "ca": ca,
                 "roles": {"admin": {"user": "darkraise_admin", "password": "Darkraise_admin_1"}}}
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump([entry], f)

        def connection(*args):
            stdout, stderr = io.StringIO(), io.StringIO()
            with contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
                code = load_script().main(["connection", "--out", self.out, *args, "sqlserver-2022"])
            return code, stdout.getvalue(), stderr.getvalue()

        code, output, errors = connection()
        self.assertEqual(code, 0, errors)
        self.assertEqual(
            output,
            f"Data Source=127.0.0.1,14330;Initial Catalog=darkraise_test;User ID=darkraise;Password=Darkraise_test_1;Root Certificate={ca}\n",
        )

        code, output, errors = connection("--role", "admin")
        self.assertEqual(code, 0, errors)
        self.assertIn(";User ID=darkraise_admin;Password=Darkraise_admin_1;", output)

        code, output, errors = connection("--role", "owner")
        self.assertEqual((code, output), (1, ""))
        self.assertIn("servers: sqlserver-2022 has no role owner", errors)


class DatabaseAbsentTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.out = os.path.join(self.dir, "s.json")
        servers = [
            {"id": "mysql-9.7", "provider": "mysql", "version": "9.7", "host": "127.0.0.1", "port": 33097, "user": "darkraise",
             "password": "Darkraise_test_1", "database": "darkraise_test", "ca": None, "roles": {}},
            {"id": "postgres-18", "provider": "postgres", "version": "18", "host": "127.0.0.1", "port": 54018, "user": "darkraise",
             "password": "Darkraise_test_1", "database": "darkraise_test", "ca": None, "roles": {}},
            {"id": "sqlserver-2022", "provider": "sqlserver", "version": "2022", "host": "127.0.0.1", "port": 14330,
             "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test", "ca": None, "roles": {}},
        ]
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump(servers, f)
        self.commands = []

    def main(self, answer, *args):
        module = load_script()

        def capture(command, seconds=module.COMMAND_SECONDS):
            self.commands.append(command)
            return answer

        stdout, stderr = io.StringIO(), io.StringIO()
        with mock.patch.object(module, "_capture", capture), contextlib.redirect_stdout(stdout), \
                contextlib.redirect_stderr(stderr):
            code = module.main(list(args))
        return code, stdout.getvalue(), stderr.getvalue()

    def absent(self, answer, identifier="mysql-9.7", database="darkraise_sample"):
        return self.main(answer, "database-absent", "--project", "drt-test", "--out", self.out, "--database", database, identifier)

    def test_queries_the_container_with_the_entry_user(self):
        code, output, errors = self.absent((0, "0\n", ""))

        self.assertEqual(code, 0, errors)
        self.assertIn("servers: mysql-9.7 holds no database darkraise_sample", output)
        [command] = self.commands
        self.assertEqual(
            command[:12],
            ["docker", "compose", "-p", "drt-test", "-f", load_script().COMPOSE_FILE, "exec", "-T", "-e",
             "MYSQL_PWD=Darkraise_test_1", "mysql-9.7", "mysql"],
        )
        self.assertIn("-udarkraise", command)
        self.assertNotIn("-pDarkraise_test_1", command)
        self.assertEqual(
            command[-1], "select count(*) from information_schema.schemata where schema_name = 'darkraise_sample'"
        )

    def test_queries_a_sql_server_container_with_the_entry_user(self):
        for answer, expected in ((0, "0\n", ""), 0), ((0, "1\n", ""), 1):
            with self.subTest(answer=answer):
                self.assertEqual(self.absent(answer, "sqlserver-2022")[0], expected)
        command = self.commands[0]
        script = load_script()
        self.assertEqual(
            command[:12],
            ["docker", "compose", "-p", "drt-test", "-f", script.COMPOSE_FILE, "exec", "-T", "-e",
             "SQLCMDPASSWORD=Darkraise_test_1", "sqlserver-2022", script.SQLCMD],
        )
        self.assertEqual(command[command.index("-U") + 1], "darkraise")
        self.assertNotIn("-P", command)
        self.assertEqual(
            command[-1], "set nocount on; select count(*) from sys.databases where name = N'darkraise_sample'"
        )

    def test_a_left_database_fails(self):
        code, output, errors = self.absent((0, "1\n", ""))

        self.assertEqual(code, 1)
        self.assertIn("servers: mysql-9.7 still holds the database darkraise_sample", errors)

    def test_a_failed_query_fails(self):
        for answer in ((1, "", "ERROR 2003 (HY000): Can't connect\n"), (0, "", "")):
            with self.subTest(answer=answer):
                code, output, errors = self.absent(answer)
                self.assertEqual(code, 1)
                self.assertIn("servers: cannot tell whether mysql-9.7 holds the database darkraise_sample", errors)

    def test_refuses_without_querying(self):
        for identifier, database, message, expected in (
            ("postgres-18", "darkraise_sample", "servers: postgres-18 is not a MySQL or SQL Server server", 1),
            ("mysql-1", "darkraise_sample", "servers: no server mysql-1 in", 1),
            ("mysql-9.7", "x'; drop database y; --", "servers: invalid database name", 2),
        ):
            with self.subTest(identifier=identifier, database=database):
                code, output, errors = self.absent((0, "0\n", ""), identifier, database)
                self.assertEqual(code, expected)
                self.assertIn(message, errors)
        self.assertEqual(self.commands, [])


FAKE_MYSQL_TOOL = """#!{python}
import json
import os
import sys
import time

name = os.path.basename(sys.argv[0])
args = sys.argv[1:]
entry = {{"tool": name, "args": args, "pwd": os.environ.get("MYSQL_PWD")}}
if name == "mysql" and "-e" not in args:
    entry["stdin"] = sys.stdin.read()
with open(os.environ["FAKE_MYSQL_LOG"], "a", encoding="utf-8") as f:
    f.write(json.dumps(entry) + "\\n")


def option(prefix):
    return next(arg[len(prefix):] for arg in args if arg.startswith(prefix))


if name == "mysqld" and "--initialize-insecure" in args:
    os.makedirs(option("--datadir="))
elif name == "mysqld":
    with open(option("--log-error="), "w", encoding="utf-8") as f:
        f.writelines(f"mysqld log line {{number}}\\n" for number in range(1, 61))
    while True:
        time.sleep(1)
elif name == "mysqladmin":
    sys.exit(int(os.environ.get("FAKE_MYSQLADMIN_EXIT", "0")))
elif name == "mysql" and "-e" in args:
    query = args[args.index("-e") + 1]
    print(os.environ.get("FAKE_MYSQL_VERSION", "8.4.13") if "VERSION()" in query else os.environ.get("FAKE_SCHEMATA", "0"))
"""
MYSQL_NATIVE_TOOLS = ["mysqld", "mysql", "mysqladmin"]
NATIVE_POSTGRES_ENTRY = {"id": "postgres-17", "provider": "postgres", "version": "17", "host": "127.0.0.1", "port": 54017,
                         "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test", "ca": None, "roles": {}}


def process_alive(pid):
    try:
        if os.waitpid(pid, os.WNOHANG)[0] == pid:
            return False
    except ChildProcessError:
        pass
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    return True


class NativeMySqlTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.log = os.path.join(self.dir, "calls.log")
        self.out = os.path.join(self.dir, "s.json")
        self.mysql = self.out + ".mysql"
        self.certificates = self.out + ".certs"
        self.zip = os.path.join(self.dir, "mysql-8.4.13-winx64.zip")
        with zipfile.ZipFile(self.zip, "w") as archive:
            for name in MYSQL_NATIVE_TOOLS:
                archive.writestr(f"mysql-8.4.13-winx64/bin/{name}", FAKE_MYSQL_TOOL.format(python=sys.executable))
        with open(self.zip, "rb") as f:
            digest = hashlib.sha256(f.read()).hexdigest()
        self.pins = os.path.join(self.dir, "pins")
        os.mkdir(self.pins)
        shutil.copy(os.path.join(TOOLS, "data", "mysql", "init-8.4.sql"), self.pins)
        self.pin({"version": "8.4.13", "url": "https://example.invalid/z.zip", "archive_url": "https://example.invalid/a.zip",
                  "sha256": digest})
        self.script = load_script()
        self.addCleanup(self.end_leftover_server)

    def pin(self, content):
        with open(os.path.join(self.pins, "windows-8.4.json"), "w", encoding="utf-8") as f:
            json.dump(content, f)

    def end_leftover_server(self):
        for call in self.calls("mysqld"):
            if "--initialize-insecure" not in call["args"] and os.path.exists(os.path.join(self.mysql, "darkraise-mysql.json")):
                with open(os.path.join(self.mysql, "darkraise-mysql.json"), encoding="utf-8") as f:
                    pid = json.load(f)["pid"]
                if process_alive(pid):
                    os.kill(pid, signal.SIGKILL)
                    os.waitpid(pid, 0)

    def main(self, *args, **values):
        stdout, stderr = io.StringIO(), io.StringIO()
        with mock.patch.dict(os.environ, {"FAKE_MYSQL_LOG": self.log, **values}), mock.patch("signal.signal"), \
                mock.patch.object(self.script, "MYSQL_FILES", self.pins), contextlib.redirect_stdout(stdout), \
                contextlib.redirect_stderr(stderr):
            code = self.script.main(list(args))
        return code, stdout.getvalue(), stderr.getvalue()

    def native_up(self, *args, **values):
        return self.main("native-up", "--provider", "mysql", "--version", "8.4", "--zip", self.zip, "--out", self.out, *args,
                         **values)

    def calls(self, tool=None):
        if not os.path.exists(self.log):
            return []
        with open(self.log, encoding="utf-8") as f:
            calls = [json.loads(line) for line in f]
        return [call for call in calls if tool is None or call["tool"] == tool]

    def test_native_up_mysql_arguments(self):
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump([NATIVE_POSTGRES_ENTRY], f)

        code, output, errors = self.native_up()

        self.assertEqual(code, 0, errors)
        with open(self.out, encoding="utf-8") as f:
            servers = json.load(f)
        self.assertEqual(servers[0], NATIVE_POSTGRES_ENTRY)
        entry = servers[1]
        port = entry["port"]
        self.assertEqual(entry, {
            "id": "mysql-8.4", "provider": "mysql", "version": "8.4", "host": "127.0.0.1", "port": port,
            "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test",
            "ca": os.path.join(self.certificates, "ca.crt"), "roles": self.script.mysql_roles("8.4")})
        lines = output.splitlines()
        self.assertEqual(lines[0], self.out)
        self.assertRegex(lines[1], rf"^mysql-8\.4 127\.0\.0\.1:{port} version 8\.4\.13 started in \d+\.\d s$")

        initialize, server = self.calls("mysqld")
        base = os.path.join(self.mysql, "base", "mysql-8.4.13-winx64")
        data = os.path.join(self.mysql, "data")
        self.assertEqual(initialize["args"][0], "--no-defaults")
        self.assertIn("--initialize-insecure", initialize["args"])
        self.assertIn(f"--basedir={base}", initialize["args"])
        self.assertIn(f"--datadir={data}", initialize["args"])
        self.assertEqual(server["args"][0], "--no-defaults")
        for option in (f"--basedir={base}", f"--datadir={data}", f"--port={port}", "--bind-address=127.0.0.1", "--mysqlx=OFF",
                       f"--ssl-ca={self.certificates}/ca.crt", f"--ssl-cert={self.certificates}/server.crt",
                       f"--ssl-key={self.certificates}/server.key", "--mysql-native-password=ON"):
            self.assertIn(option, server["args"])
        self.assertFalse([arg for arg in server["args"] + initialize["args"] if arg.startswith(("--install", "--remove"))])
        self.assertFalse([arg for arg in server["args"] if arg.startswith("--lower")])

        with open(os.path.join(self.mysql, "darkraise-mysql.json"), encoding="utf-8") as f:
            record = json.load(f)
        self.assertTrue(process_alive(record["pid"]))

        for call in self.calls("mysqladmin"):
            self.assertEqual(call["args"][0], "--no-defaults")
            for option in ("-h127.0.0.1", f"-P{port}", "--protocol=TCP", "-uroot", "ping"):
                self.assertIn(option, call["args"])
        setup, version = self.calls("mysql")
        self.assertEqual(setup["args"][0], "--no-defaults")
        self.assertIn("-uroot", setup["args"])
        self.assertIn("--default-character-set=utf8mb4", setup["args"])
        self.assertIn("CREATE DATABASE darkraise_test", setup["stdin"])
        self.assertIn("CREATE USER 'darkraise'@'%' IDENTIFIED BY 'Darkraise_test_1'", setup["stdin"])
        self.assertIn("GRANT ALL PRIVILEGES ON darkraise_test.* TO 'darkraise'@'%'", setup["stdin"])
        with open(os.path.join(TOOLS, "data", "mysql", "init-8.4.sql"), encoding="utf-8") as f:
            self.assertIn(f.read(), setup["stdin"])
        self.assertLess(setup["stdin"].index("CREATE USER 'darkraise'@'%'"), setup["stdin"].index("GRANT ALL PRIVILEGES ON `drt"))
        self.assertIn("-udarkraise", version["args"])
        self.assertEqual(version["pwd"], "Darkraise_test_1")
        self.assertIn("--ssl-mode=VERIFY_IDENTITY", version["args"])
        self.assertIn(f"--ssl-ca={self.certificates}/ca.crt", version["args"])

        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 0, errors)
        self.assertFalse(process_alive(record["pid"]))
        for path in (self.out, self.mysql, self.certificates):
            self.assertFalse(os.path.exists(path), path)

    def test_a_zip_whose_hash_differs_is_refused(self):
        self.pin({"version": "8.4.13", "url": "u", "archive_url": "a", "sha256": "0" * 64})

        code, _, errors = self.native_up()

        self.assertEqual(code, 1)
        self.assertIn(f"servers: {self.zip} has SHA-256", errors)
        self.assertIn("windows-8.4.json pins " + "0" * 64, errors)
        self.assertEqual(self.calls(), [])
        for path in (self.out, self.mysql, self.certificates):
            self.assertFalse(os.path.exists(path), path)

    def test_an_existing_directory_or_a_missing_option_is_refused(self):
        code, _, errors = self.main("native-up", "--provider", "mysql", "--zip", self.zip, "--out", self.out)
        self.assertEqual(code, 1)
        self.assertIn("servers: native-up --provider mysql needs --version and --zip", errors)

        os.makedirs(self.mysql)
        code, _, errors = self.native_up()
        self.assertEqual(code, 1)
        self.assertIn(f"servers: {self.out}.mysql exists; run servers.py native-down --out {self.out} first", errors)
        self.assertEqual(self.calls(), [])

    def test_a_server_that_never_answers_is_ended_and_removed(self):
        code, _, errors = self.native_up("--timeout", "1", FAKE_MYSQLADMIN_EXIT="1")

        self.assertEqual(code, 1)
        self.assertIn("mysqld log line 60\n", errors)
        self.assertIn("servers: mysql-8.4 is not ready after 1 s", errors)
        self.assertFalse(os.path.exists(self.mysql))
        self.assertFalse(os.path.exists(self.out))

    def test_a_wrong_server_version_fails(self):
        code, _, errors = self.native_up(FAKE_MYSQL_VERSION="8.4.12")

        self.assertEqual(code, 1)
        self.assertIn("servers: mysql-8.4 reports version 8.4.12, expected 8.4.13", errors)
        self.assertFalse(os.path.exists(self.mysql))

    def test_native_down_ends_no_process_that_reused_the_recorded_pid(self):
        os.makedirs(self.mysql)
        stranger = subprocess.Popen([sys.executable, "-c", "import time; time.sleep(60)"])
        self.addCleanup(stranger.wait)
        self.addCleanup(stranger.kill)
        with open(os.path.join(self.mysql, "darkraise-mysql.json"), "w", encoding="utf-8") as f:
            json.dump({"pid": stranger.pid, "bin": "unused"}, f)

        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 0, errors)
        self.assertIn(f"servers: PID {stranger.pid} is no longer the mysqld of {self.mysql}; nothing ended", errors)
        self.assertIsNone(stranger.poll())
        self.assertFalse(os.path.exists(self.mysql))

    def test_native_down_keeps_a_directory_whose_record_is_unreadable(self):
        os.makedirs(self.mysql)
        with open(os.path.join(self.mysql, "darkraise-mysql.json"), "w", encoding="utf-8") as f:
            f.write('{"pid": 12')

        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 1)
        self.assertIn(f"servers: cannot read darkraise-mysql.json; kept {self.mysql}, whose mysqld may still run", errors)
        self.assertTrue(os.path.exists(self.mysql))

    def test_database_absent_reads_a_native_server(self):
        self.assertEqual(self.native_up()[0], 0)
        self.addCleanup(self.main, "native-down", "--out", self.out)
        for schemata, expected in (("0", 0), ("1", 1)):
            with self.subTest(schemata=schemata):
                code, _, errors = self.main("database-absent", "--out", self.out, "--database", "darkraise_sample", "mysql-8.4",
                                            FAKE_SCHEMATA=schemata)
                self.assertEqual(code, expected, errors)
        query = self.calls("mysql")[-1]
        self.assertIn("-udarkraise", query["args"])
        self.assertEqual(query["pwd"], "Darkraise_test_1")
        self.assertIn("--ssl-mode=VERIFY_IDENTITY", query["args"])
        self.assertEqual(query["args"][-1],
                         "select count(*) from information_schema.schemata where schema_name = 'darkraise_sample'")

    def test_the_pin_names_the_linux_image_patch_version(self):
        with open(os.path.join(TOOLS, "data", "mysql", "windows-8.4.json"), encoding="utf-8") as f:
            pin = json.load(f)
        self.assertEqual(set(pin), {"version", "url", "archive_url", "sha256"})
        self.assertRegex(pin["sha256"], r"^[0-9a-f]{64}$")
        self.assertRegex(pin["version"], r"^8\.4\.\d+$")
        for key in ("url", "archive_url"):
            self.assertTrue(pin[key].startswith("https://") and pin[key].endswith(f"mysql-{pin['version']}-winx64.zip"), key)


class NativeSqlServerTests(unittest.TestCase):
    """native-up --provider sqlserver over a fake runner: every command it runs is recorded and answered here."""

    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.out = os.path.join(self.dir, "s.json")
        self.directory = self.out + ".sqlserver"
        self.installer = os.path.join(self.dir, "SQLEXPR_x64_ENU.exe")
        with open(self.installer, "wb") as f:
            f.write(b"offline media")
        self.pins = os.path.join(self.dir, "pins")
        os.mkdir(self.pins)
        self.pin({"version": "16.0.1000.6", "url": "https://example.invalid/SQLEXPR_x64_ENU.exe",
                  "sha256": hashlib.sha256(b"offline media").hexdigest()})
        self.script = load_script()
        self.commands = []
        self.answers = {}

    def pin(self, content):
        with open(os.path.join(self.pins, "windows-2022-express.json"), "w", encoding="utf-8") as f:
            json.dump(content, f)

    def run_command(self, command, seconds=60, psql=False):
        self.commands.append(list(command))
        name = os.path.basename(command[0]).lower()
        if command[0] == self.installer:
            media = next(arg[len("/x:"):] for arg in command if arg.lower().startswith("/x:"))
            os.makedirs(media)
            with open(os.path.join(media, "SETUP.EXE"), "w", encoding="utf-8") as f:
                f.write("setup")
            return 0, "", ""
        if name == "setup.exe":
            action = next(arg for arg in command if arg.startswith("/ACTION="))
            return self.answers.get(action, (0, "", ""))
        if name == "sc":
            return self.answers.get("sc", (1060, "The specified service does not exist as an installed service.\n", ""))
        if name == "sqlcmd" and "ProductVersion" in command[-1]:
            return self.answers.get("version", (0, "16.0.1000.6\n", ""))
        return 0, "", ""

    def main(self, *args):
        stdout, stderr = io.StringIO(), io.StringIO()
        environment = {"USERDOMAIN": "RUNNERHOST", "USERNAME": "runneradmin"}
        with mock.patch.dict(os.environ, environment), mock.patch("signal.signal"), \
                mock.patch.object(self.script, "SQLSERVER_FILES", self.pins), \
                mock.patch.object(self.script, "_native_capture", self.run_command), \
                mock.patch.object(self.script, "_sqlcmd", lambda: "sqlcmd"), \
                contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
            code = self.script.main(list(args))
        return code, stdout.getvalue(), stderr.getvalue()

    def native_up(self):
        return self.main("native-up", "--provider", "sqlserver", "--installer", self.installer, "--out", self.out)

    def named(self, name):
        return [command for command in self.commands if os.path.basename(command[0]).lower() == name]

    def test_express_entry(self):
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump([NATIVE_POSTGRES_ENTRY], f)

        code, output, errors = self.native_up()

        self.assertEqual(code, 0, errors)
        with open(self.out, encoding="utf-8") as f:
            servers = json.load(f)
        self.assertEqual(servers[0], NATIVE_POSTGRES_ENTRY)
        self.assertEqual(servers[1], {
            "id": "sqlserver-express", "provider": "sqlserver", "version": "2022", "host": "127.0.0.1", "port": 1433,
            "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test", "integrated": True,
            "account": "RUNNERHOST\\runneradmin", "roles": self.script.SQLSERVER_ROLES})
        self.assertIn("admin", servers[1]["roles"])
        self.assertNotIn("ca", servers[1])
        lines = output.splitlines()
        self.assertEqual(lines[0], self.out)
        self.assertRegex(lines[1], r"^sqlserver-express 127\.0\.0\.1:1433 version 16\.0\.1000\.6 started in \d+\.\d s$")

        extract = self.commands[1]
        self.assertEqual(extract[0], self.installer)
        self.assertIn("/q", extract)
        (install,) = self.named("setup.exe")
        for argument in ("/Q", "/IACCEPTSQLSERVERLICENSETERMS", "/ACTION=Install", "/FEATURES=SQLEngine",
                         "/INSTANCENAME=SQLEXPRESS", "/SECURITYMODE=SQL", "/TCPENABLED=1",
                         "/SQLSYSADMINACCOUNTS=RUNNERHOST\\runneradmin"):
            self.assertIn(argument, install)
        (sapwd,) = [arg[len("/SAPWD="):] for arg in install if arg.startswith("/SAPWD=")]
        self.assertGreaterEqual(len(sapwd), 16)
        with open(os.path.join(self.directory, "sa-password.txt"), encoding="utf-8") as f:
            self.assertEqual(f.read(), sapwd)
        self.assertNotIn(sapwd, output + errors)

        port = [command for command in self.named("reg") if "TcpPort" in command]
        self.assertEqual(len(port), 1)
        self.assertIn("HKLM\\SOFTWARE\\Microsoft\\Microsoft SQL Server\\MSSQL16.SQLEXPRESS\\MSSQLServer\\SuperSocketNetLib\\Tcp\\IPAll",
                      port[0])
        self.assertEqual(port[0][port[0].index("/d") + 1], "1433")
        self.assertTrue([command for command in self.named("reg") if "TcpDynamicPorts" in command])
        self.assertEqual([command[1:] for command in self.named("net")],
                         [["stop", "MSSQL$SQLEXPRESS"], ["start", "MSSQL$SQLEXPRESS"]])
        sqlcmd = self.named("sqlcmd")
        for command in sqlcmd:
            self.assertIn("-E", command)
            self.assertIn("tcp:127.0.0.1,1433", command)
            self.assertNotIn("-P", command)
        setup_sql = next(command[-1] for command in sqlcmd if "create login" in command[-1])
        self.assertIn("ALLOW_SNAPSHOT_ISOLATION ON", setup_sql)
        self.assertIn("GRANT ALTER SETTINGS TO darkraise_admin", setup_sql)
        self.assertIn("GRANT VIEW SERVER STATE TO darkraise_admin", setup_sql)
        self.assertEqual(setup_sql, self.script._sqlserver_setup(self.script._sqlserver_service()))

        code, output, errors = self.main("connection", "--out", self.out, "sqlserver-express")
        self.assertEqual(code, 0, errors)
        self.assertIn("Data Source=127.0.0.1,1433;", output)
        self.assertIn("TrustServerCertificate=true", output)
        self.assertNotIn("Root Certificate", output)

        self.commands.clear()
        code, _, _ = self.main("database-absent", "--out", self.out, "--database", "darkraise_sample", "sqlserver-express")
        (query,) = self.named("sqlcmd")
        self.assertEqual(code, 1, "the fake answers no count")
        self.assertIn("-E", query)
        self.assertEqual(query[-1], "set nocount on; select count(*) from sys.databases where name = N'darkraise_sample'")

        self.commands.clear()
        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 0, errors)
        (uninstall,) = self.named("setup.exe")
        for argument in ("/Q", "/ACTION=Uninstall", "/FEATURES=SQLEngine", "/INSTANCENAME=SQLEXPRESS"):
            self.assertIn(argument, uninstall)
        for path in (self.out, self.directory):
            self.assertFalse(os.path.exists(path), path)

    def test_media_whose_hash_differs_is_refused(self):
        self.pin({"version": "16.0.1000.6", "url": "u", "sha256": "0" * 64})

        code, _, errors = self.native_up()

        self.assertEqual(code, 1)
        self.assertIn(f"servers: {self.installer} has SHA-256", errors)
        self.assertIn("windows-2022-express.json pins " + "0" * 64, errors)
        self.assertEqual(self.commands, [])
        for path in (self.out, self.directory):
            self.assertFalse(os.path.exists(path), path)

    def test_an_installed_instance_or_a_missing_option_is_refused(self):
        code, _, errors = self.main("native-up", "--provider", "sqlserver", "--out", self.out)
        self.assertEqual(code, 1)
        self.assertIn("servers: native-up --provider sqlserver needs --installer", errors)

        self.answers["sc"] = (0, "SERVICE_NAME: MSSQL$SQLEXPRESS\n", "")
        code, _, errors = self.native_up()
        self.assertEqual(code, 1)
        self.assertIn("servers: the service MSSQL$SQLEXPRESS is already installed; native-up installs only its own", errors)
        self.assertEqual(self.named("setup.exe"), [])
        self.assertFalse(os.path.exists(self.directory))

    def test_a_failed_setup_is_uninstalled_and_removed(self):
        self.answers["/ACTION=Install"] = (2061893607, "", "")

        code, output, errors = self.native_up()

        self.assertEqual(code, 1)
        self.assertIn("servers: SQL Server setup failed (exit 2061893607)", errors)
        self.assertEqual([next(arg for arg in command if arg.startswith("/ACTION=")) for command in self.named("setup.exe")],
                         ["/ACTION=Install", "/ACTION=Uninstall"])
        for path in (self.out, self.directory):
            self.assertFalse(os.path.exists(path), path)

    def test_a_wrong_server_version_fails(self):
        self.answers["version"] = (0, "16.0.4135.4\n", "")

        code, _, errors = self.native_up()

        self.assertEqual(code, 1)
        self.assertIn("servers: sqlserver-express reports version 16.0.4135.4, expected 16.0.1000.6", errors)
        self.assertFalse(os.path.exists(self.directory))

    def test_native_down_prints_the_errorlog_tail_before_the_uninstall(self):
        program_files = os.path.join(self.dir, "Program Files")
        log = os.path.join(program_files, "Microsoft SQL Server", "MSSQL16.SQLEXPRESS", "MSSQL", "Log", "ERRORLOG")
        os.makedirs(os.path.dirname(log))
        with open(log, "w", encoding="utf-16") as f:
            f.writelines(f"errorlog line {number}\n" for number in range(1, 81))
        with mock.patch.dict(os.environ, {"ProgramFiles": program_files}):
            self.assertEqual(self.native_up()[0], 0)
            code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 0, errors)
        self.assertIn(f"servers: {log} ends:\nerrorlog line 31\n", errors)
        self.assertIn("errorlog line 80\n", errors)
        self.assertNotIn("errorlog line 30\n", errors)

    def test_native_down_keeps_the_directory_when_the_uninstall_fails(self):
        self.assertEqual(self.native_up()[0], 0)
        self.answers["/ACTION=Uninstall"] = (1, "", "")

        code, _, errors = self.main("native-down", "--out", self.out)

        self.assertEqual(code, 1)
        self.assertIn(f"servers: SQL Server uninstall failed (exit 1); kept {self.directory}", errors)
        self.assertTrue(os.path.exists(self.directory))

    def test_the_pin_names_the_offline_media(self):
        with open(os.path.join(TOOLS, "data", "sqlserver", "windows-2022-express.json"), encoding="utf-8") as f:
            pin = json.load(f)
        self.assertEqual(set(pin), {"version", "url", "sha256"})
        self.assertRegex(pin["sha256"], r"^[0-9a-f]{64}$")
        self.assertRegex(pin["version"], r"^16\.0\.\d+\.\d+$")
        self.assertTrue(pin["url"].startswith("https://download.microsoft.com/"))
        self.assertTrue(pin["url"].endswith("/SQLEXPR_x64_ENU.exe"))


if __name__ == "__main__":
    unittest.main()
