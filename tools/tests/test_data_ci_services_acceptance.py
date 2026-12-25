"""Acceptance tests A1 to A4, A10, A11 and A14 of the data-ci-services spec.

Written from the spec's text. The expected outcomes are literals here; the only thing read from the repository is
what the spec tells a test to compare with (the compose file's own services and the workflow files).
"""

import json
import os
import re
import shutil
import socket
import stat
import subprocess
import sys
import tempfile
import textwrap
import threading
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SERVERS = os.path.join(ROOT, "tools", "data", "servers.py")
COMPOSE = os.path.join(ROOT, "tools", "data", "compose.yml")
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
SERVICES = ("postgres-14", "postgres-18", "mysql-8.4", "mysql-9.7", "sqlserver-2022", "sqlserver-2025")
ENTRY_KEYS = {"id", "provider", "version", "host", "port", "user", "password", "database", "ca", "roles"}
POSTGRES_START = (
    "chown postgres:postgres /etc/darkraise/server.key && chmod 0600 /etc/darkraise/server.key"
    " && exec docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/etc/darkraise/server.crt"
    " -c ssl_key_file=/etc/darkraise/server.key -c hba_file=/etc/darkraise/pg_hba.conf -c max_wal_size=48MB -c min_wal_size=32MB"
)
MYSQL_START = (
    "chown mysql:mysql /etc/darkraise/server.key && chmod 0600 /etc/darkraise/server.key"
    " && exec docker-entrypoint.sh mysqld --ssl-ca=/etc/darkraise/ca.crt --ssl-cert=/etc/darkraise/server.crt"
    " --ssl-key=/etc/darkraise/server.key --disable-log-bin"
)
DIGEST_IMAGE = re.compile(r"@sha256:[0-9a-f]{64}$")

FAKE_DOCKER = textwrap.dedent(
    '''\
    #!{python}
    import json, os, sys, time
    state = os.environ["FAKE_DOCKER_DIR"]
    argv = sys.argv[1:]
    with open(os.path.join(state, "calls.jsonl"), "a") as f:
        f.write(json.dumps(argv) + "\\n")
    with open(os.path.join(state, "config.json")) as f:
        config = json.load(f)
    running_path = os.path.join(state, "running.json")
    running = json.load(open(running_path)) if os.path.exists(running_path) else []

    def save(value):
        with open(running_path, "w") as f:
            json.dump(value, f)

    if argv[:1] == ["inspect"]:
        print(json.dumps([{"State": config["state"]}]))
        sys.exit(0)
    if argv[:1] != ["compose"]:
        sys.exit(64)
    sub = argv[5]
    rest = argv[6:]
    service = rest[-1] if rest else ""
    if sub == "ps" and "--services" in rest:
        print("\\n".join(running))
    elif sub == "ps":
        print("container-" + service)
    elif sub == "pull":
        time.sleep(config.get("pull_sleep", 0))
        sys.exit(config.get("pull_exit", 0))
    elif sub == "up":
        if service in config.get("unhealthy", []):
            sys.exit(1)
        if service not in running:
            save(running + [service])
    elif sub == "exec":
        command = rest[rest.index(service) + 1:] if service in rest else []
        service = rest[rest.index("-T") + 1]
        if command and command[0].endswith("sqlcmd") and "sa" in command:
            sys.exit(config.get("setup_exit", 0))
        print(config["reported"][service])
    elif sub == "port":
        service = rest[0]
        print(config["port_output"][service])
    elif sub == "logs":
        lines = config["log"].replace("SERVICE", service).split("\\n")
        tail = next((arg[len("--tail="):] for arg in rest if arg.startswith("--tail=")), None)
        if tail is None and "--tail" in rest:
            tail = rest[rest.index("--tail") + 1]
        print("\\n".join(lines[-int(tail):] if tail else lines))
    elif sub == "down":
        save([])
    elif sub in ("create", "cp"):
        pass
    else:
        sys.exit(65)
    '''
)

DEFAULT_REPORTED = {"postgres-14": "14.20 (Debian 14.20-1)", "postgres-18": "18.1 (Debian 18.1-1)", "mysql-8.4": "8.4.3", "mysql-9.7": "9.7.0", "sqlserver-2022": "16", "sqlserver-2025": "17"}


class Listener:
    """A TCP server on the loopback that accepts connections and counts them."""

    def __init__(self):
        self.socket = socket.socket()
        self.socket.bind(("127.0.0.1", 0))
        self.socket.listen(16)
        self.port = self.socket.getsockname()[1]
        self.accepted = 0
        self._thread = threading.Thread(target=self._loop, daemon=True)
        self._thread.start()

    def _loop(self):
        while True:
            try:
                connection, _ = self.socket.accept()
            except OSError:
                return
            self.accepted += 1
            connection.close()

    def close(self):
        self.socket.close()


def closed_port():
    probe = socket.socket()
    probe.bind(("127.0.0.1", 0))
    port = probe.getsockname()[1]
    probe.close()
    return port


class Harness:
    """A scratch directory, a fake `docker` on a PATH of its own, listeners for the published ports."""

    def __init__(self, test):
        self.dir = tempfile.mkdtemp(prefix="acceptance-data-")
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.bin = os.path.join(self.dir, "bin")
        self.state = os.path.join(self.dir, "state")
        os.makedirs(self.bin)
        os.makedirs(self.state)
        fake = os.path.join(self.bin, "docker")
        with open(fake, "w", encoding="utf-8") as f:
            f.write(FAKE_DOCKER.replace("{python}", sys.executable))
        os.chmod(fake, os.stat(fake).st_mode | stat.S_IXUSR)
        # The postgres services' test certificates come from the real openssl.
        if shutil.which("openssl"):
            os.symlink(shutil.which("openssl"), os.path.join(self.bin, "openssl"))
        self.empty_bin = os.path.join(self.dir, "empty-bin")
        os.makedirs(self.empty_bin)
        self.listeners = {}
        for service in SERVICES:
            listener = Listener()
            test.addCleanup(listener.close)
            self.listeners[service] = listener
        self.config = {
            "reported": dict(DEFAULT_REPORTED),
            "port_output": {service: f"127.0.0.1:{self.listeners[service].port}" for service in SERVICES},
            "log": "LOGTAIL-MARKER-SERVICE last line of the log",
            "state": {
                "Status": "exited",
                "ExitCode": 137,
                "OOMKilled": True,
                "Health": {"Log": [{"ExitCode": 2, "Output": "PROBE-OUTPUT-MARKER"}]},
            },
        }
        self.meminfo = os.path.join(self.dir, "meminfo")
        self.memory(16 * 1024 * 1024)
        self.out = os.path.join(self.dir, "out", "servers.json")

    def memory(self, kilobytes):
        with open(self.meminfo, "w", encoding="utf-8") as f:
            f.write(f"MemTotal:       99999999 kB\nMemAvailable:   {kilobytes} kB\n")

    def env(self, docker=True, **extra):
        env = {
            "PATH": self.bin if docker else self.empty_bin,
            "FAKE_DOCKER_DIR": self.state,
            "DARKRAISE_DATA_MEMINFO": self.meminfo,
            "HOME": self.dir,
        }
        env.update(extra)
        return env

    def run(self, *args, docker=True, script=SERVERS, env=None, timeout=90):
        with open(os.path.join(self.state, "config.json"), "w", encoding="utf-8") as f:
            json.dump(self.config, f)
        result = subprocess.run(
            [sys.executable, script, *args],
            env=env if env is not None else self.env(docker=docker),
            capture_output=True,
            text=True,
            timeout=timeout,
            cwd=self.dir,
        )
        return result

    def calls(self):
        path = os.path.join(self.state, "calls.jsonl")
        if not os.path.exists(path):
            return []
        with open(path, encoding="utf-8") as f:
            return [json.loads(line) for line in f if line.strip()]

    def compose_calls(self, sub):
        return [call for call in self.calls() if call[:1] == ["compose"] and len(call) > 5 and call[5] == sub]

    def servers_file(self):
        with open(self.out, encoding="utf-8") as f:
            return json.load(f)


def load_compose():
    with open(COMPOSE, encoding="utf-8") as f:
        return json.load(f)


class UpTests(unittest.TestCase):
    def test_A1_up_runs_every_step_and_writes_one_entry_per_service(self):
        h = Harness(self)
        compose = load_compose()

        result = h.run("up", "--project", "acc-a1", "--out", h.out)

        self.assertEqual(0, result.returncode, result.stderr)
        calls = h.calls()
        for call in calls:
            if call[0] == "compose":
                self.assertEqual(["-p", "acc-a1"], call[1:3], call)
                self.assertEqual("-f", call[3])
                self.assertEqual(os.path.realpath(COMPOSE), os.path.realpath(call[4]))
        pulls = h.compose_calls("pull")
        self.assertEqual(1, len(pulls))
        self.assertIn("--policy", pulls[0])
        self.assertEqual("missing", pulls[0][pulls[0].index("--policy") + 1])
        ups = h.compose_calls("up")
        self.assertEqual(set(SERVICES), {call[-1] for call in ups})
        for call in ups:
            self.assertEqual(["-d", "--wait"], call[6:8], call)
        execs = h.compose_calls("exec")
        setups = [call for call in execs if any(arg.endswith("sqlcmd") for arg in call) and "create database" in " ".join(call)]
        self.assertEqual(2, len(setups))
        self.assertEqual({"sqlserver-2022", "sqlserver-2025"}, {next(arg for arg in call if arg in SERVICES) for call in setups})
        versions = {next(arg for arg in call if arg in SERVICES) for call in execs if call not in setups}
        self.assertEqual(set(SERVICES), versions)
        order = [call[5] for call in calls if call[0] == "compose"]
        self.assertLess(order.index("pull"), order.index("up"))
        for service in SERVICES:
            self.assertGreaterEqual(h.listeners[service].accepted, 1, f"no TCP connection to {service}")

        entries = h.servers_file()
        self.assertEqual(list(SERVICES), [entry["id"] for entry in entries])
        by_id = {entry["id"]: entry for entry in entries}
        for service, provider, version in (
            ("postgres-14", "postgres", "14"),
            ("postgres-18", "postgres", "18"),
            ("mysql-8.4", "mysql", "8.4"),
            ("mysql-9.7", "mysql", "9.7"),
            ("sqlserver-2022", "sqlserver", "2022"),
            ("sqlserver-2025", "sqlserver", "2025"),
        ):
            entry = by_id[service]
            self.assertEqual(ENTRY_KEYS | ({"certificate"} if provider == "sqlserver" else set()), set(entry))
            self.assertEqual(provider, entry["provider"])
            self.assertEqual(version, entry["version"])
            self.assertEqual("127.0.0.1", entry["host"])
            self.assertEqual(h.listeners[service].port, entry["port"])
            self.assertEqual("darkraise", entry["user"])
            self.assertEqual("Darkraise_test_1", entry["password"])
            self.assertEqual("darkraise_test", entry["database"])
            if provider == "postgres":
                self.assertEqual(h.out + ".certs/ca.crt", entry["ca"])
                self.assertEqual(["scram", "password", "md5", "scram_nfkc"], list(entry["roles"]))
                self.assertEqual({"user", "password"}, set(entry["roles"]["scram"]))
            elif provider == "mysql":
                self.assertEqual(h.out + ".certs/ca.crt", entry["ca"])
                native = ["native"] if version == "8.4" else []
                self.assertEqual(["sha2", "sha2_plain", *native, "sha2_utf8", "admin", "role_user", "create_only"], list(entry["roles"]))
                self.assertEqual({"user", "password"}, set(entry["roles"]["sha2"]))
            else:
                self.assertEqual(h.out + ".certs/ca.crt", entry["ca"])
                self.assertEqual(h.out + ".certs/server.crt", entry["certificate"])
                self.assertEqual({"admin": {"user": "darkraise_admin", "password": "Darkraise_admin_1"}}, entry["roles"])
        for service in ("postgres-14", "postgres-18", "mysql-8.4", "mysql-9.7"):
            prepared = [call[5] for call in calls if call[0] == "compose" and call[5] != "pull" and any(a == service or a.startswith(service + ":") for a in call[6:])]
            self.assertEqual(["create", "cp", "cp", "up"], prepared[:4], service)
        self.assertEqual(set(SERVICES), set(compose["services"]))

    def test_A1_up_checks_the_available_memory_before_pulling_or_starting(self):
        h = Harness(self)
        h.memory(100 * 1024)

        result = h.run("up", "--project", "acc-a1-memory", "--out", h.out)

        self.assertEqual(1, result.returncode)
        self.assertRegex(result.stderr.lower(), r"memory")
        self.assertEqual([], h.compose_calls("pull"))
        self.assertEqual([], h.compose_calls("up"))
        self.assertFalse(os.path.exists(h.out))

    def test_A1_up_starts_only_the_services_it_is_given(self):
        h = Harness(self)

        result = h.run("up", "postgres-18", "--project", "acc-a1-one", "--out", h.out)

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual({"postgres-18"}, {call[-1] for call in h.compose_calls("up")})
        self.assertEqual(["postgres-18"], [entry["id"] for entry in h.servers_file()])

    def assert_failed_and_cleaned_up(self, h, result, project):
        self.assertEqual(1, result.returncode, result.stderr)
        downs = h.compose_calls("down")
        self.assertEqual(1, len(downs), downs)
        self.assertIn("-v", downs[0])
        self.assertEqual(project, downs[0][2])
        self.assertFalse(os.path.exists(h.out), "the servers file was left behind")

    def test_A2_a_service_that_is_not_healthy_prints_its_log_probe_and_state_and_is_removed(self):
        h = Harness(self)
        h.config["unhealthy"] = ["mysql-8.4"]
        h.config["log"] = "\n".join(f"LOGLINE-{number:02d}-SERVICE" for number in range(1, 61))

        result = h.run("up", "--project", "acc-a2-health", "--out", h.out, "--timeout", "5")

        self.assert_failed_and_cleaned_up(h, result, "acc-a2-health")
        self.assertIn("mysql-8.4", result.stderr)
        printed = re.findall(r"LOGLINE-(\d\d)-mysql-8\.4", result.stderr)
        self.assertEqual([f"{number:02d}" for number in range(21, 61)], printed)
        self.assertIn("PROBE-OUTPUT-MARKER", result.stderr)
        self.assertIn("exited", result.stderr)
        self.assertIn("137", result.stderr)
        self.assertRegex(result.stderr, r"OOMKilled\W{0,3}[Tt]rue")

    def test_A2_a_server_that_reports_another_version_fails_the_same_way(self):
        h = Harness(self)
        h.config["reported"]["postgres-18"] = "17.6 (Debian)"

        result = h.run("up", "--project", "acc-a2-version", "--out", h.out)

        self.assert_failed_and_cleaned_up(h, result, "acc-a2-version")
        self.assertIn("postgres-18", result.stderr)
        self.assertIn("17.6", result.stderr)

    def test_A2_a_published_port_that_refuses_the_host_fails_the_same_way(self):
        h = Harness(self)
        refused = closed_port()
        h.config["port_output"]["mysql-8.4"] = f"127.0.0.1:{refused}"

        result = h.run("up", "--project", "acc-a2-port", "--out", h.out)

        self.assert_failed_and_cleaned_up(h, result, "acc-a2-port")
        self.assertIn("mysql-8.4", result.stderr)
        self.assertIn(str(refused), result.stderr)

    def test_A2_a_failed_image_pull_is_reported_as_a_pull_failure_and_starts_nothing(self):
        h = Harness(self)
        h.config["pull_exit"] = 1

        result = h.run("up", "--project", "acc-a2-pull", "--out", h.out)

        self.assertEqual(1, result.returncode)
        self.assertRegex(result.stderr.lower(), r"pull")
        self.assertEqual([], h.compose_calls("up"))
        self.assertFalse(os.path.exists(h.out))

    def test_A2_a_slow_image_pull_is_reported_as_a_pull_failure(self):
        h = Harness(self)
        h.config["pull_sleep"] = 30

        result = h.run("up", "--project", "acc-a2-slow", "--out", h.out, "--pull-timeout", "1", timeout=20)

        self.assertEqual(1, result.returncode, result.stderr)
        self.assertRegex(result.stderr.lower(), r"pull")
        self.assertEqual([], h.compose_calls("up"))
        self.assertFalse(os.path.exists(h.out))

    def test_A2_too_little_memory_is_reported_as_that_before_anything_starts(self):
        h = Harness(self)
        h.memory(200 * 1024)

        result = h.run("up", "--project", "acc-a2-memory", "--out", h.out)

        self.assertEqual(1, result.returncode)
        self.assertRegex(result.stderr.lower(), r"memory")
        self.assertEqual([], h.compose_calls("pull"))
        self.assertEqual([], h.compose_calls("up"))


class DownTests(unittest.TestCase):
    def test_A3_down_removes_only_the_compose_project_and_deletes_the_servers_file(self):
        h = Harness(self)
        os.makedirs(os.path.dirname(h.out))
        with open(h.out, "w", encoding="utf-8") as f:
            f.write("[]")

        result = h.run("down", "--project", "acc-a3", "--out", h.out)

        self.assertEqual(0, result.returncode, result.stderr)
        downs = h.compose_calls("down")
        self.assertEqual(1, len(downs))
        self.assertEqual(["compose", "-p", "acc-a3", "-f"], downs[0][:4])
        self.assertEqual(os.path.realpath(COMPOSE), os.path.realpath(downs[0][4]))
        self.assertIn("-v", downs[0])
        self.assertNotIn("--remove-orphans", downs[0])
        self.assertFalse(os.path.exists(h.out))

    def test_A3_down_exits_zero_when_the_project_does_not_exist(self):
        h = Harness(self)

        result = h.run("down", "--project", "acc-a3-absent", "--out", h.out)

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertFalse(os.path.exists(h.out))

    def test_A3_down_exits_zero_and_deletes_the_file_when_docker_is_missing(self):
        h = Harness(self)
        os.makedirs(os.path.dirname(h.out))
        with open(h.out, "w", encoding="utf-8") as f:
            f.write("[]")

        result = h.run("down", "--project", "acc-a3-nodocker", "--out", h.out, docker=False)

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([], h.calls())
        self.assertFalse(os.path.exists(h.out))


def mutate(compose, change):
    document = json.loads(json.dumps(compose))
    change(document)
    return document


def drop_label(name):
    return lambda d: d["services"]["postgres-18"]["labels"].pop(name)


def set_in(path, value):
    def change(document):
        node = document
        for key in path[:-1]:
            node = node[key]
        node[path[-1]] = value

    return change


def delete_in(path):
    def change(document):
        node = document
        for key in path[:-1]:
            node = node[key]
        del node[path[-1]]

    return change


BROKEN_RULES = {
    "a port on 0.0.0.0": set_in(["services", "postgres-18", "ports", 0, "host_ip"], "0.0.0.0"),
    "a port with no address": delete_in(["services", "postgres-18", "ports", 0, "host_ip"]),
    "a port on another address": set_in(["services", "mysql-8.4", "ports", 0, "host_ip"], "192.168.1.5"),
    "a named host port": set_in(["services", "postgres-18", "ports", 0, "published"], 15432),
    "an image with a tag only": set_in(["services", "postgres-18", "image"], "postgres:18"),
    "an image with a short digest": set_in(["services", "mysql-8.4", "image"], "mysql:8.4@sha256:abc"),
    "no memory limit": delete_in(["services", "sqlserver-2022", "mem_limit"]),
    "no provider label": drop_label("darkraise.provider"),
    "no version label": drop_label("darkraise.version"),
    "no port label": drop_label("darkraise.port"),
    "no health check": delete_in(["services", "mysql-8.4", "healthcheck"]),
    "a health check that does not use 127.0.0.1": set_in(
        ["services", "postgres-18", "healthcheck", "test"], ["CMD-SHELL", "pg_isready -h localhost"]
    ),
    "a start_period of 179 s": set_in(["services", "postgres-18", "healthcheck", "start_period"], "179s"),
    "a start_period of 2 m": set_in(["services", "sqlserver-2022", "healthcheck", "start_period"], "2m"),
    "no start_period": delete_in(["services", "mysql-8.4", "healthcheck", "start_period"]),
    "a named volume": lambda d: d["services"]["sqlserver-2022"].update(
        {"volumes": [{"type": "volume", "source": "data", "target": "/var/opt/mssql"}]}
    ),
    "a top-level named volume": lambda d: d.update({"volumes": {"data": {}}}),
    "an unsized postgres tmpfs": lambda d: d["services"]["postgres-18"]["volumes"][0].pop("tmpfs"),
    "an unsized mysql tmpfs": lambda d: d["services"]["mysql-8.4"]["volumes"][0].update({"tmpfs": {}}),
    "a postgres data directory that is a bind mount": lambda d: d["services"]["postgres-18"].update(
        {"volumes": [{"type": "bind", "source": "/tmp", "target": "/var/lib/postgresql"}]}
    ),
    "no mysql data mount": delete_in(["services", "mysql-8.4", "volumes"]),
}


class ComposeRuleTests(unittest.TestCase):
    def checkout(self, h, document):
        data = os.path.join(h.dir, "checkout", "tools", "data")
        os.makedirs(data)
        script = os.path.join(data, "servers.py")
        shutil.copy(SERVERS, script)
        shutil.copytree(os.path.join(os.path.dirname(SERVERS), "postgres"), os.path.join(data, "postgres"))
        with open(os.path.join(data, "compose.yml"), "w", encoding="utf-8") as f:
            json.dump(document, f, indent=2)
        return script

    def test_A4_the_compose_file_follows_every_rule(self):
        document = load_compose()
        self.assertEqual(set(SERVICES), set(document["services"]))
        self.assertFalse(document.get("volumes"), "a named volume is declared")
        for service_id, service in document["services"].items():
            with self.subTest(service=service_id):
                for port in service["ports"]:
                    self.assertIsInstance(port, dict)
                    self.assertEqual("127.0.0.1", port.get("host_ip"))
                    self.assertNotIn("published", port)
                self.assertRegex(service["image"], DIGEST_IMAGE)
                self.assertRegex(service["mem_limit"], r"^\d+[mg]$")
                self.assertTrue({"darkraise.provider", "darkraise.version", "darkraise.port"} <= set(service["labels"]))
                test = service["healthcheck"]["test"]
                command = " ".join(test) if isinstance(test, list) else test
                self.assertIn("127.0.0.1", command)
                period = service["healthcheck"]["start_period"]
                seconds = int(period[:-1]) * (60 if period.endswith("m") else 1)
                self.assertGreaterEqual(seconds, 180)
                for volume in service.get("volumes", []):
                    self.assertEqual("tmpfs", volume["type"])
        for service_id in ("postgres-14", "postgres-18", "mysql-8.4", "mysql-9.7"):
            mounts = document["services"][service_id]["volumes"]
            self.assertTrue(any(m["type"] == "tmpfs" and m["tmpfs"]["size"] > 0 for m in mounts), service_id)
        postgres_14 = document["services"]["postgres-14"]
        self.assertEqual("14", postgres_14["labels"]["darkraise.version"])
        self.assertTrue(postgres_14["image"].startswith("postgres:14@sha256:"))
        self.assertEqual(["/var/lib/postgresql/data"], [m["target"] for m in postgres_14["volumes"] if m["type"] == "tmpfs"])
        for service_id in ("postgres-14", "postgres-18"):
            self.assertEqual(["sh", "-c", POSTGRES_START], document["services"][service_id]["command"], service_id)
        mysql_84, mysql_97 = document["services"]["mysql-8.4"], document["services"]["mysql-9.7"]
        self.assertTrue(mysql_97["image"].startswith("mysql:9.7@sha256:"))
        self.assertEqual(mysql_84["mem_limit"], mysql_97["mem_limit"])
        self.assertEqual(mysql_84["volumes"], mysql_97["volumes"])
        self.assertEqual(["sh", "-c", MYSQL_START + " --mysql-native-password=ON"], mysql_84["command"])
        self.assertEqual(["sh", "-c", MYSQL_START], mysql_97["command"])

    def test_A4_a_compose_file_that_follows_the_rules_is_accepted(self):
        h = Harness(self)
        script = self.checkout(h, load_compose())

        result = h.run("up", "--project", "acc-a4-control", "--out", h.out, script=script)

        self.assertEqual(0, result.returncode, result.stderr)

    def test_A4_every_broken_rule_exits_2_before_anything_starts(self):
        for name, change in BROKEN_RULES.items():
            with self.subTest(rule=name):
                h = Harness(self)
                script = self.checkout(h, mutate(load_compose(), change))

                result = h.run("up", "--project", "acc-a4", "--out", h.out, script=script)

                self.assertEqual(2, result.returncode, f"{name}: {result.stderr}")
                self.assertEqual([], h.compose_calls("pull"))
                self.assertEqual([], h.compose_calls("up"))
                self.assertFalse(os.path.exists(h.out))
                shutil.rmtree(h.dir, True)


class ProjectNameTests(unittest.TestCase):
    def project_of_calls(self, h):
        return {call[2] for call in h.calls() if call[0] == "compose"}

    def test_A11_an_explicit_project_is_passed_through_and_no_host_port_is_ever_passed(self):
        h = Harness(self)

        result = h.run("up", "--project", "acc-a11-given", "--out", h.out)

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual({"acc-a11-given"}, self.project_of_calls(h))
        for call in h.compose_calls("up") + h.compose_calls("pull"):
            for arg in call:
                self.assertNotRegex(arg, r"^(\d+:\d+|[\d.]+:\d*:\d+)$", call)
                self.assertNotIn("--publish", arg)
            self.assertNotIn("-P", call)
            self.assertNotIn("--service-ports", call)
        self.assertFalse(any("published" in port for s in load_compose()["services"].values() for port in s["ports"]))

    def test_A11_in_a_github_job_with_the_variable_set_the_variable_is_the_name(self):
        h = Harness(self)
        env = h.env(GITHUB_ACTIONS="true", COMPOSE_PROJECT_NAME="ghr-runner-7", GITHUB_RUN_ID="55", GITHUB_RUN_ATTEMPT="1", GITHUB_JOB="linux")

        h.run("down", "--out", h.out, env=env)

        self.assertEqual({"ghr-runner-7"}, self.project_of_calls(h))

    def test_A11_in_a_github_job_without_the_variable_the_name_is_built_from_the_run_and_lower_cased(self):
        h = Harness(self)
        env = h.env(GITHUB_ACTIONS="true", GITHUB_RUN_ID="46223459153", GITHUB_RUN_ATTEMPT="2", GITHUB_JOB="Portable_Linux")

        h.run("down", "--out", h.out, env=env)

        self.assertEqual({"darkraise-data-46223459153-2-portable_linux"}, self.project_of_calls(h))

    def test_A11_the_variable_is_ignored_outside_github_and_the_name_is_8_hex_digits_of_the_checkout(self):
        h = Harness(self)
        env = h.env(COMPOSE_PROJECT_NAME="ghr-runner-7")

        h.run("down", "--out", h.out, env=env)

        (name,) = self.project_of_calls(h)
        self.assertRegex(name, r"^darkraise-data-[0-9a-f]{8}$")

    def test_A11_github_actions_set_to_anything_but_true_is_not_a_github_job(self):
        h = Harness(self)
        env = h.env(GITHUB_ACTIONS="false", COMPOSE_PROJECT_NAME="ghr-runner-7", GITHUB_RUN_ID="1", GITHUB_RUN_ATTEMPT="1", GITHUB_JOB="x")

        h.run("down", "--out", h.out, env=env)

        (name,) = self.project_of_calls(h)
        self.assertRegex(name, r"^darkraise-data-[0-9a-f]{8}$")

    def test_A11_two_checkouts_get_different_names_and_one_checkout_always_the_same(self):
        names = []
        for label in ("one", "two", "one"):
            h = Harness(self)
            data = os.path.join(h.dir, label, "tools", "data")
            os.makedirs(data)
            script = os.path.join(data, "servers.py")
            shutil.copy(SERVERS, script)
            shutil.copy(COMPOSE, os.path.join(data, "compose.yml"))
            h.run("down", "--out", h.out, script=script)
            (name,) = self.project_of_calls(h)
            names.append((label, os.path.realpath(h.dir), name))
            shutil.rmtree(h.dir, True)
        # The scratch directory differs on every Harness, so the label alone cannot tell the checkouts apart: the
        # same path is needed for the "same name" half, which a fixed directory gives.
        fixed = tempfile.mkdtemp(prefix="acceptance-data-fixed-")
        self.addCleanup(shutil.rmtree, fixed, True)
        resulting = []
        for _ in range(2):
            h = Harness(self)
            data = os.path.join(fixed, "tools", "data")
            os.makedirs(data, exist_ok=True)
            script = os.path.join(data, "servers.py")
            shutil.copy(SERVERS, script)
            shutil.copy(COMPOSE, os.path.join(data, "compose.yml"))
            h.run("down", "--out", h.out, script=script)
            resulting.append(next(iter(self.project_of_calls(h))))
        self.assertEqual(resulting[0], resulting[1])
        self.assertNotEqual(names[0][2], names[1][2])
        self.assertNotEqual(resulting[0], names[0][2])


class RefusalTests(unittest.TestCase):
    def assert_refused_in_one_line(self, h, result):
        self.assertEqual(2, result.returncode, result.stderr)
        lines = [line for line in result.stderr.splitlines() if line.strip()]
        self.assertEqual(1, len(lines), result.stderr)
        self.assertEqual([], h.compose_calls("pull"))
        self.assertEqual([], h.compose_calls("up"))
        self.assertFalse(os.path.exists(h.out))

    def test_A14_a_missing_docker_exits_2_with_one_line(self):
        h = Harness(self)

        result = h.run("up", "--project", "acc-a14", "--out", h.out, docker=False)

        self.assert_refused_in_one_line(h, result)
        self.assertIn("docker", result.stderr.lower())

    def test_A14_an_unknown_service_exits_2_with_one_line(self):
        h = Harness(self)

        result = h.run("up", "oracle-23", "--project", "acc-a14", "--out", h.out)

        self.assert_refused_in_one_line(h, result)
        self.assertIn("oracle-23", result.stderr)

    def test_A14_an_invalid_project_name_exits_2_with_one_line(self):
        for name in ("Upper", "has space", "semi;colon", "-leading", "dot.name"):
            with self.subTest(project=name):
                h = Harness(self)
                result = h.run("up", f"--project={name}", "--out", h.out)
                self.assert_refused_in_one_line(h, result)

    def test_A14_list_prints_the_services_and_their_labels_without_docker(self):
        h = Harness(self)
        compose = load_compose()

        result = h.run("list", docker=False)

        self.assertEqual(0, result.returncode, result.stderr)
        for service_id, service in compose["services"].items():
            (line,) = [line for line in result.stdout.splitlines() if line.startswith(service_id)]
            for label in ("darkraise.provider", "darkraise.version", "darkraise.port"):
                self.assertIn(service["labels"][label], line)
        self.assertEqual(len(SERVICES), len([line for line in result.stdout.splitlines() if line.strip()]))
        self.assertEqual([], h.calls())


def read_lines(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return f.read().splitlines()


def jobs_calling(lines, workflow):
    """The body of each job of a workflow file that calls the reusable workflow, cut at the next job."""
    bodies, current = [], None
    for line in lines[lines.index("jobs:") + 1 :]:
        if re.match(r"^\S", line):
            break
        if re.match(r"^  [\w-]+:", line):
            current = []
            bodies.append(current)
        elif current is not None:
            current.append(line)
    uses = re.compile(rf"^    uses: \./\.github/workflows/{re.escape(workflow)}\s*$")
    return ["\n".join(body) for body in bodies if any(uses.match(line) for line in body)]


def job_lines(job):
    lines = read_lines("portable-tests.yml")
    start = lines.index(f"  {job}:")
    end = next((i for i in range(start + 1, len(lines)) if re.match(r"^  [a-z-]+:", lines[i])), len(lines))
    return lines[start:end]


def job_steps(job):
    steps = []
    for line in job_lines(job):
        if line.startswith("      - "):
            steps.append([])
        if steps:
            steps[-1].append(line)
    return ["\n".join(step) for step in steps]


def step_named(name, job="data-jit"):
    (step,) = [step for step in job_steps(job) if re.search(rf"^      - name: {re.escape(name)}$", step, re.M)]
    return step


def job_if(job):
    (value,) = [line[len("    if: ") :].strip() for line in job_lines(job) if line.startswith("    if: ")]
    return value


def step_if(step):
    (value,) = re.findall(r"^        if: (.+)$", step, re.M)
    return value.strip()


class WorkflowTests(unittest.TestCase):
    def test_A10_ci_and_publish_pass_database_true(self):
        callers = jobs_calling(read_lines("ci.yml"), "portable-tests.yml")

        self.assertTrue(callers, "no job of ci.yml calls portable-tests.yml")
        for body in callers:
            self.assertRegex(body, r"(?m)^    with:\n(?:      .*\n)*?      database: true\s*$")
        publish_callers = jobs_calling(read_lines("publish.yml"), "portable-tests.yml")
        self.assertTrue(publish_callers, "no job of publish.yml calls portable-tests.yml")
        for body in publish_callers:
            self.assertRegex(body, r"(?m)^    with:\n(?:      .*\n)*?      database: true\s*$")

    def test_A10_the_portable_workflow_declares_the_database_input(self):
        text = "\n".join(read_lines("portable-tests.yml"))

        self.assertRegex(text, r"workflow_call:\s+inputs:(?:.|\n)*?\n      database:\n(?:        .+\n)*?        type: boolean")

    def test_A10_the_core_test_step_excludes_the_database_category(self):
        step = step_named("Test (${{ matrix.shard }}/4)", "test")

        self.assertIn("Darkraise.Tests.dll", step)
        self.assertRegex(step, r'--filter-not-trait "Category=Database"')
        self.assertIn("inputs.database", step)

    def test_A10_the_start_step_follows_the_test_and_corpus_steps_under_its_condition(self):
        for job, build in (("data-jit", "Build"), ("data-aot", "Publish the data test app")):
            with self.subTest(job=job):
                names = [re.search(r"^      - (?:name: )?(.+)$", step, re.M).group(1) for step in job_steps(job)]
                start = step_named("Start database servers", job)

                self.assertGreater(names.index("Start database servers"), names.index(build))
                self.assertEqual("${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') }}", job_if(job))
                self.assertEqual("${{ !cancelled() }}", step_if(start))
                self.assertRegex(start, re.compile(r"^        id: \S+$", re.M))
                self.assertIn("tools/data/servers.py up", start)
                text = "\n".join(job_lines(job))
                ids = set(re.findall(r"^        id: (\S+)$", text, re.M))
                self.assertLessEqual(set(re.findall(r"steps\.([\w-]+)\.outcome", text)), ids)

    def test_A10_the_data_tests_step_runs_the_database_category_and_only_the_two_data_steps_set_the_variables(self):
        start = step_named("Start database servers")
        start_id = re.search(r"^        id: (\S+)$", start, re.M).group(1)
        data = step_named("Data tests")

        self.assertEqual("${{ !cancelled() && steps.%s.outcome == 'success' }}" % start_id, step_if(data))
        self.assertIn('--filter-trait "Category=Database"', data)
        self.assertIn("--minimum-expected-tests ${{ matrix.minimum }}", data)
        self.assertRegex(data, r"--timeout \d+s")
        self.assertRegex(data, r'--results-directory "\$GITHUB_WORKSPACE/test-results/[a-z]+"')
        data_directory = re.search(r"--results-directory \"\$GITHUB_WORKSPACE/(test-results/[a-z]+)\"", data).group(1)
        for other in (step_named("Test (${{ matrix.shard }}/4)", "test"), step_named("Corpus tests", "corpus")):
            self.assertNotIn(data_directory + '"', other)
        native = step_named("Data tests (NativeAOT)", "data-aot")
        for name in ("DARKRAISE_DATA_SERVERS", "DARKRAISE_DATA_REQUIRE"):
            holders = [step for job in ("data-jit", "data-aot") for step in job_steps(job) if name in step]
            self.assertEqual([data, native], holders, name)
        text = "\n".join(read_lines("portable-tests.yml"))
        self.assertEqual(2, len(re.findall(r"^\s+DARKRAISE_DATA_REQUIRE:", text, re.M)))
        self.assertEqual(2, len(re.findall(r"^\s+DARKRAISE_DATA_SERVERS:", text, re.M)))

    def test_A10_the_required_ids_are_exactly_the_services_of_the_compose_file(self):
        # Every leg starts its own servers; together their servers are the Compose file's.
        for job, step in (("data-jit", "Data tests"), ("data-aot", "Data tests (NativeAOT)")):
            with self.subTest(job=job):
                self.assertIn("DARKRAISE_DATA_REQUIRE: ${{ matrix.servers }}", step_named(step, job))
                legs = re.findall(r"servers: '([^']+)'", "\n".join(job_lines(job)))
                required = [server for leg in legs for server in leg.split(",")]
                self.assertEqual(set(load_compose()["services"]), set(required))
                self.assertEqual(len(SERVICES), len(required))

    def test_A10_the_stop_step_always_runs_for_the_database_input_and_the_summary_adds_data(self):
        for job in ("data-jit", "data-aot"):
            with self.subTest(job=job):
                stop = step_named("Stop database servers", job)

                self.assertEqual("${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') }}", job_if(job))
                self.assertEqual("always()", step_if(stop))
                self.assertIn("tools/data/servers.py down", stop)
        self.assertEqual("${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') && !cancelled() }}", job_if("data-agree"))
        self.assertRegex(step_named("Summary"), r"--suite data=")


if __name__ == "__main__":
    unittest.main()
