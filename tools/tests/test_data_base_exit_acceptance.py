"""Acceptance tests A1, A4, A12, A16, A18, A19 and A21 of the data-base-exit spec (tools side).

Written from the spec's text (docs/dforge/specs/2026-12-06-data-base-exit-design.md). Expected outcomes are literals
here. Statements that need a database server, a hosted runner or a GitHub dispatch (A2, A3, A5, A15, A17, A20 and
the win-x64 half of A1) are not tested here.

Run under the memory cap with a bound, as the repository's rules say; the NativeAOT publish takes a few minutes:
    systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 \
        python3 -m unittest discover -s tools/tests -p 'test_data_base_exit_acceptance.py' -v
"""

import glob
import hashlib
import json
import os
import re
import shutil
import socket
import stat
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SERVERS = os.path.join(ROOT, "tools", "data", "servers.py")
SAMPLE_PROJECT = os.path.join(ROOT, "samples", "Darkraise.Data.Sample", "Darkraise.Data.Sample.csproj")
INVENTORY_PROJECT = os.path.join(ROOT, "tools", "data", "efcore-inventory")
INVENTORY_FILE = os.path.join(ROOT, "tools", "data", "efcore-inventory.txt")
SECRET = "qa-Secret-pw-7731"
PG_VARIABLES = ("PGDATA", "PGHOST", "PGPORT", "PGUSER", "PGPASSWORD", "PGDATABASE", "PGSERVICE", "PGSSLMODE", "PGBIN")

_published = {}


def _tmp(prefix):
    return tempfile.mkdtemp(prefix=prefix, dir=os.environ.get("TMPDIR"))


def _git(*args):
    return subprocess.run(["git", "-C", ROOT, *args], capture_output=True, text=True, timeout=60)


def _require_dotnet():
    if not shutil.which("dotnet"):
        # CI's Tool tests step runs before setup-dotnet; its later steps publish the sample, build the core and run
        # the data suites, and the dev host runs these tests with dotnet.
        raise unittest.SkipTest("dotnet is needed")


def _publish_sample():
    """Publishes the sample once for linux-x64 with NativeAOT; returns (exit code, output, directory)."""
    _require_dotnet()
    if "linux-x64" not in _published:
        # A newer source timestamp makes MSBuild recompile and run the IL compiler again, so its warnings are printed
        # instead of skipped as up to date.
        os.utime(os.path.join(ROOT, "samples", "Darkraise.Data.Sample", "Program.cs"))
        out = _tmp("qa-sample-")
        result = subprocess.run(
            ["dotnet", "publish", SAMPLE_PROJECT, "-c", "Release", "-r", "linux-x64", "-o", out, "-m:2", "-nologo"],
            capture_output=True,
            text=True,
            timeout=1500,
            cwd=ROOT,
        )
        subprocess.run(["dotnet", "build-server", "shutdown"], capture_output=True, timeout=120, cwd=ROOT)
        _published["linux-x64"] = (result.returncode, result.stdout + result.stderr, out)
    return _published["linux-x64"]


def tearDownModule():
    for _, _, out in _published.values():
        shutil.rmtree(out, ignore_errors=True)


def _free_closed_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


class A1_PublishWithNativeAot(unittest.TestCase):
    def test_A1_publish_for_linux_x64_succeeds_with_no_trim_or_aot_warning(self):
        with open(SAMPLE_PROJECT, encoding="utf-8") as f:
            project = f.read()
        self.assertIn("<PublishAot>true</PublishAot>", project)
        self.assertIn("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", project)

        code, output, out = _publish_sample()

        self.assertEqual(code, 0, output[-4000:])
        self.assertIsNone(re.search(r"\bIL\d{4}\b", output), "a trim or AOT warning code is in the publish output")
        self.assertIsNone(re.search(r"(?i)warning\s+(IL|NETSDK)", output))
        binary = os.path.join(out, "darkraise-data-sample")
        self.assertTrue(os.path.isfile(binary), "no darkraise-data-sample executable was published")
        self.assertFalse(
            os.path.exists(os.path.join(out, "darkraise-data-sample.dll")), "a managed publish came out, not a native one"
        )
        with open(binary, "rb") as f:
            self.assertEqual(f.read(4), b"\x7fELF")


class A4_ArgumentsAndFailures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        code, output, out = _publish_sample()
        if code != 0:
            raise unittest.SkipTest("the sample did not publish: " + output[-500:])
        cls.binary = os.path.join(out, "darkraise-data-sample")

    def _env(self):
        env = {k: v for k, v in os.environ.items() if k != "DARKRAISE_SAMPLE_CONNECTION"}
        return env

    def test_A4_no_connection_string_exits_2_with_usage_on_stderr_and_opens_no_connection(self):
        trace = os.path.join(_tmp("qa-trace-"), "connect.txt")
        result = subprocess.run(
            ["strace", "-f", "-qq", "-e", "trace=connect", "-o", trace, self.binary],
            capture_output=True,
            text=True,
            timeout=60,
            env=self._env(),
        )
        self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
        self.assertIn("darkraise-data-sample", result.stderr)
        self.assertIn("--connection", result.stderr)
        self.assertNotIn("scenarios passed", result.stdout)
        with open(trace, encoding="utf-8", errors="replace") as f:
            connects = [line for line in f if "AF_INET" in line]
        self.assertEqual(connects, [], "the sample opened a network connection")
        shutil.rmtree(os.path.dirname(trace), ignore_errors=True)

    def test_A4_a_connection_string_to_a_closed_port_exits_1_with_a_schema_failure_and_no_stack_trace(self):
        port = _free_closed_port()
        connection = f"Host=127.0.0.1;Port={port};Username=qa_user;Password={SECRET};Database=qa_db;SSL Mode=Disable"
        for how in ("argument", "environment"):
            with self.subTest(how=how):
                env = self._env()
                args = [self.binary]
                if how == "argument":
                    args += ["--connection", connection]
                else:
                    env["DARKRAISE_SAMPLE_CONNECTION"] = connection
                result = subprocess.run(args, capture_output=True, text=True, timeout=60, env=env)
                combined = result.stdout + result.stderr
                self.assertEqual(result.returncode, 1, combined)
                self.assertRegex(combined, r"(?m)^FAIL schema:")
                self.assertIsNone(re.search(r"(?m)^\s+at \S", combined), "a stack trace was printed")
                self.assertNotIn("Unhandled exception", combined)
                self.assertNotIn(SECRET, combined)
                self.assertNotIn(connection, combined)
                self.assertNotIn("Password=", combined)
                self.assertNotIn("scenarios passed", combined)


def _tree_state(directory):
    state = {}
    for base, dirs, files in os.walk(directory):
        for name in dirs:
            state[os.path.relpath(os.path.join(base, name), directory)] = "dir"
        for name in files:
            path = os.path.join(base, name)
            with open(path, "rb") as f:
                state[os.path.relpath(path, directory)] = hashlib.sha256(f.read()).hexdigest()
    return state


def _stub(path, body):
    with open(path, "w", encoding="utf-8") as f:
        f.write("#!/bin/sh\n" + body)
    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)


def _fake_binaries(directory, log, missing=()):
    """Stand-ins for the PostgreSQL binaries; each appends its arguments and its PG* variables to `log`."""
    record = (
        f'printf "%s\\n" "$(basename "$0") $*" >> "{log}"\n'
        f'env | grep -E "^PG" | sed "s/^/ENV /" >> "{log}"\n'
    )
    bodies = {
        "postgres": record + 'echo "postgres (PostgreSQL) 17.12"\nexit 0\n',
        "initdb": record
        + 'dir=""\nwhile [ $# -gt 0 ]; do case "$1" in -D) dir="$2"; shift;; esac; shift; done\n'
        + 'mkdir -p "$dir"\necho 17 > "$dir/PG_VERSION"\necho "# stub" > "$dir/postgresql.conf"\nexit 0\n',
        "pg_ctl": record
        + 'log=""\nwhile [ $# -gt 0 ]; do case "$1" in -l) log="$2"; shift;; esac; shift; done\n'
        + '[ -n "$log" ] && echo started > "$log"\nexit 0\n',
        "pg_isready": record + "exit 0\n",
        "psql": record + 'case "$*" in *server_version*) echo 17.12;; esac\nexit 0\n',
    }
    os.makedirs(directory, exist_ok=True)
    for name, body in bodies.items():
        if name not in missing:
            _stub(os.path.join(directory, name), body)


def _servers(*args, env=None, timeout=120):
    environment = {k: v for k, v in os.environ.items() if k not in PG_VARIABLES}
    environment.update(env or {})
    return subprocess.run(
        [sys.executable, SERVERS, *args], capture_output=True, text=True, timeout=timeout, env=environment, cwd=ROOT
    )


class A16_NativeToolRefusals(unittest.TestCase):
    def setUp(self):
        self.work = _tmp("qa-native-")
        self.addCleanup(shutil.rmtree, self.work, True)
        self.sandbox = os.path.join(self.work, "sandbox")
        os.makedirs(self.sandbox)
        with open(os.path.join(self.sandbox, "bystander.txt"), "w", encoding="utf-8") as f:
            f.write("must stay\n")
        self.out = os.path.join(self.sandbox, "servers.json")
        self.log = os.path.join(self.work, "calls.log")
        open(self.log, "w").close()
        self.bin = os.path.join(self.work, "bin")

    def _calls(self):
        with open(self.log, encoding="utf-8") as f:
            return [line for line in f if not line.startswith("ENV ")]

    def test_A16_a_binaries_directory_missing_one_binary_exits_1_naming_it_and_writes_nothing(self):
        for missing in ("initdb", "pg_ctl", "pg_isready", "psql", "postgres"):
            with self.subTest(missing=missing):
                shutil.rmtree(self.bin, ignore_errors=True)
                _fake_binaries(self.bin, self.log, missing=(missing,))
                before = _tree_state(self.sandbox)
                result = _servers("native-up", "--out", self.out, "--bin", self.bin)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertIn(missing, result.stdout + result.stderr)
                self.assertEqual(_tree_state(self.sandbox), before)
                self.assertFalse(os.path.exists(self.out + ".cluster"))
                self.assertFalse(os.path.exists(self.out + ".certs"))
                self.assertEqual(
                    [c for c in self._calls() if not c.startswith("postgres ")], [], "a binary ran before the check"
                )

    def test_A16_no_openssl_exits_1_naming_it_and_writes_nothing(self):
        _fake_binaries(self.bin, self.log)
        empty_path = os.path.join(self.work, "empty-path")
        os.makedirs(empty_path)
        before = _tree_state(self.sandbox)
        result = _servers("native-up", "--out", self.out, "--bin", self.bin, env={"PATH": empty_path})
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn("openssl", result.stdout + result.stderr)
        self.assertEqual(_tree_state(self.sandbox), before)

    def test_A16_an_existing_cluster_directory_exits_1_and_changes_nothing(self):
        _fake_binaries(self.bin, self.log)
        cluster = self.out + ".cluster"
        os.makedirs(os.path.join(cluster, "base"))
        with open(os.path.join(cluster, "PG_VERSION"), "w", encoding="utf-8") as f:
            f.write("16\n")
        before = _tree_state(self.sandbox)

        result = _servers("native-up", "--out", self.out, "--bin", self.bin)

        output = result.stdout + result.stderr
        self.assertEqual(result.returncode, 1, output)
        self.assertIn("native-down", output)
        self.assertIn(".cluster", output)
        self.assertEqual(_tree_state(self.sandbox), before)
        self.assertFalse(os.path.exists(self.out))
        self.assertFalse(os.path.exists(self.out + ".certs"))
        self.assertEqual([c for c in self._calls() if not c.startswith("postgres ")], [])

    def test_A16_native_down_with_nothing_to_stop_exits_0_and_changes_nothing(self):
        before = _tree_state(self.sandbox)
        result = _servers("native-down", "--out", self.out)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(_tree_state(self.sandbox), before)

    def _write_servers(self, entries):
        with open(self.out, "w", encoding="utf-8") as f:
            json.dump(entries, f)

    def _entry(self, identifier, provider):
        return {
            "id": identifier,
            "provider": provider,
            "version": "1",
            "host": "127.0.0.1",
            "port": 5432,
            "user": "darkraise",
            "password": "pw",
            "database": "darkraise_test",
            "ca": "/ca.crt" if provider == "postgres" else None,
            "roles": {},
        }

    def test_A16_connection_exits_1_naming_the_id_for_a_missing_entry(self):
        self._write_servers([self._entry("postgres-14", "postgres")])
        result = _servers("connection", "--out", self.out, "postgres-99")
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn("postgres-99", result.stdout + result.stderr)
        self.assertEqual(result.stdout.strip(), "")

    def test_A16_connection_exits_1_naming_the_id_for_an_unsupported_entry(self):
        self._write_servers([self._entry("postgres-14", "postgres"), self._entry("sqlserver-2022", "sqlserver")])
        result = _servers("connection", "--out", self.out, "sqlserver-2022")
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn("sqlserver-2022", result.stdout + result.stderr)
        self.assertEqual(result.stdout.strip(), "")

    def test_A16_connection_prints_the_keyword_string_for_a_postgresql_entry(self):
        self._write_servers([self._entry("postgres-14", "postgres")])
        result = _servers("connection", "--out", self.out, "--database", "darkraise_sample", "postgres-14")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(
            result.stdout.strip(),
            "Host=127.0.0.1;Port=5432;Username=darkraise;Password=pw;Database=darkraise_sample;"
            "SSL Mode=VerifyFull;Root Certificate=/ca.crt",
        )


class A21_NativeUpChangesOnlyItsThreePaths(unittest.TestCase):
    """Rehearsal with stand-in binaries: the repository's round trip needs real PostgreSQL binaries, which this host
    does not have, so this checks what the script itself does around the binaries."""

    def test_A21_native_up_and_down_with_stand_in_binaries_touch_only_the_three_paths(self):
        work = _tmp("qa-roundtrip-")
        self.addCleanup(shutil.rmtree, work, True)
        sandbox = os.path.join(work, "sandbox")
        os.makedirs(sandbox)
        with open(os.path.join(sandbox, "bystander.txt"), "w", encoding="utf-8") as f:
            f.write("must stay\n")
        out = os.path.join(sandbox, "servers.json")
        log = os.path.join(work, "calls.log")
        open(log, "w").close()
        binaries = os.path.join(work, "bin")
        _fake_binaries(binaries, log)
        poison = {name: "qa-poison" for name in ("PGDATA", "PGHOST", "PGUSER", "PGPASSWORD", "PGDATABASE", "PGSERVICE")}
        poison["PGPORT"] = "1"
        before = _tree_state(sandbox)
        repository_before = _git("status", "--porcelain").stdout

        up = _servers("native-up", "--out", out, "--bin", binaries, "--timeout", "30", env=poison, timeout=180)

        self.assertEqual(up.returncode, 0, up.stdout + up.stderr)
        after = _tree_state(sandbox)
        names = set(after) - set(before)
        allowed = ("servers.json", "servers.json.cluster", "servers.json.certs")
        for name in names:
            self.assertTrue(name.split(os.sep)[0] in allowed, f"native-up wrote {name}")
        for name, digest in before.items():
            self.assertEqual(after.get(name), digest, f"native-up changed {name}")
        self.assertEqual(_git("status", "--porcelain").stdout, repository_before)
        with open(out, encoding="utf-8") as f:
            entries = json.load(f)
        self.assertEqual([e["id"] for e in entries], ["postgres-17"])
        self.assertEqual(entries[0]["provider"], "postgres")

        with open(log, encoding="utf-8") as f:
            lines = f.read().splitlines()
        for line in lines:
            if line.startswith("ENV "):
                self.assertFalse(
                    any(line[4:].startswith(v + "=") for v in PG_VARIABLES), f"a PG variable reached a binary: {line}"
                )
        cluster = out + ".cluster"
        calls = [line for line in lines if not line.startswith("ENV ")]
        for call in calls:
            words = call.split()
            tool, rest = words[0], words[1:]
            if tool == "postgres":
                continue
            by_directory = "-D" in rest and rest[rest.index("-D") + 1] == cluster
            by_flags = "-h" in rest and rest[rest.index("-h") + 1] == "127.0.0.1" and "-p" in rest and "-U" in rest
            by_conninfo = "host=127.0.0.1" in rest and "user=darkraise" in rest and any(w.startswith("port=") for w in rest)
            by_address = by_flags or by_conninfo
            self.assertTrue(by_directory or by_address, f"{tool} was not told which server to reach: {call}")

        down = _servers("native-down", "--out", out, env=poison)
        self.assertEqual(down.returncode, 0, down.stdout + down.stderr)
        for left in (out, out + ".cluster", out + ".certs"):
            self.assertFalse(os.path.exists(left), f"native-down left {left}")
        self.assertEqual(_tree_state(sandbox), before)


class A12_InventoryCheck(unittest.TestCase):
    def test_A12_the_inventory_check_exits_0(self):
        _require_dotnet()
        result = subprocess.run(
            ["dotnet", "run", "--project", INVENTORY_PROJECT, "--", "--check", INVENTORY_FILE],
            capture_output=True,
            text=True,
            timeout=900,
            cwd=ROOT,
        )
        subprocess.run(["dotnet", "build-server", "shutdown"], capture_output=True, timeout=120, cwd=ROOT)
        self.assertEqual(result.returncode, 0, result.stdout[-2000:] + result.stderr[-2000:])

    def test_A12_the_inventory_check_exits_1_for_a_file_that_differs(self):
        _require_dotnet()
        work = _tmp("qa-inventory-")
        self.addCleanup(shutil.rmtree, work, True)
        changed = os.path.join(work, "inventory.txt")
        with open(INVENTORY_FILE, encoding="utf-8") as f:
            lines = f.read().splitlines()
        with open(changed, "w", encoding="utf-8") as f:
            f.write("\n".join(lines[:-1]) + "\n")
        result = subprocess.run(
            ["dotnet", "run", "--project", INVENTORY_PROJECT, "--", "--check", changed],
            capture_output=True,
            text=True,
            timeout=900,
            cwd=ROOT,
        )
        subprocess.run(["dotnet", "build-server", "shutdown"], capture_output=True, timeout=120, cwd=ROOT)
        self.assertEqual(result.returncode, 1, result.stdout[-2000:] + result.stderr[-2000:])


# The epic's range, read with git show at both ends: comparing master with the working tree would count every later
# epic's ledger line and package as this one's. START is master just before 4d7466e9e (Merge branch
# 'feat/data-base-exit'), its first parent; END is c2c17802d (docs(plans): complete data-base-exit), the merged content.
START = "3779eee8d64bf41fc5d565d4a3795e5da207f046"
END = "c2c17802d12ba3166dd3375c99061bc1a20db135"


def _show(commit, path):
    result = _git("show", f"{commit}:{path}")
    if result.returncode != 0:
        raise AssertionError(f"git show {commit}:{path}: {result.stderr}")
    return result.stdout


class A18_BenchmarkLedger(unittest.TestCase):
    def test_A18_the_branch_adds_one_ledger_line_holding_the_data_postgres_rows(self):
        path = "tests/Darkraise.Benchmarks/results.jsonl"
        old = _show(START, path).splitlines()
        new = _show(END, path).splitlines()
        added = [line for line in new if line not in old]
        self.assertEqual(len(added), 1, "the branch must add exactly one ledger line")
        self.assertIn("data.postgres.", added[0])
        json.loads(added[0])


class A19_NoNewPackageReferences(unittest.TestCase):
    PACKAGE = re.compile(r'<PackageReference\s+[^>]*Include="([^"]+)"')

    def test_A19_core_project_gains_no_package_reference(self):
        path = "src/Darkraise/Darkraise.csproj"
        old = set(self.PACKAGE.findall(_show(START, path)))
        new = set(self.PACKAGE.findall(_show(END, path)))
        self.assertEqual(new - old, set())

    def test_A19_no_project_under_tests_or_samples_references_ef_core_or_npgsql_directly(self):
        offenders = []
        for folder in ("tests", "samples"):
            for path in glob.glob(os.path.join(ROOT, folder, "**", "*.csproj"), recursive=True):
                with open(path, encoding="utf-8") as f:
                    for name in self.PACKAGE.findall(f.read()):
                        if name.startswith(("Microsoft.EntityFrameworkCore", "Npgsql")):
                            offenders.append(f"{os.path.relpath(path, ROOT)}: {name}")
        self.assertEqual(offenders, [])

    def test_A19_the_core_build_has_no_warning(self):
        _require_dotnet()
        result = subprocess.run(
            ["dotnet", "build", os.path.join(ROOT, "src", "Darkraise", "Darkraise.csproj"), "-c", "Release", "-nologo",
             "-p:TreatWarningsAsErrors=false", "-m:2"],
            capture_output=True,
            text=True,
            timeout=900,
            cwd=ROOT,
        )
        subprocess.run(["dotnet", "build-server", "shutdown"], capture_output=True, timeout=120, cwd=ROOT)
        output = result.stdout + result.stderr
        self.assertEqual(result.returncode, 0, output[-3000:])
        self.assertRegex(output, r"(?m)^\s*0 Warning\(s\)")


if __name__ == "__main__":
    unittest.main()
