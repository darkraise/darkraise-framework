import copy
import importlib.util
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

SCRIPT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data", "servers.py")
SERVICE = "postgres-18"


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
                ("postgres-18", "postgres", "18", "5432"),
                ("mysql-8.4", "mysql", "8.4", "3306"),
                ("sqlserver-2022", "sqlserver", "2022", "1433"),
            ],
        )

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
            "postgres-18 provider=postgres version=18 port=5432\n"
            "mysql-8.4 provider=mysql version=8.4 port=3306\n"
            "sqlserver-2022 provider=sqlserver version=2022 port=1433\n",
        )


if __name__ == "__main__":
    unittest.main()
