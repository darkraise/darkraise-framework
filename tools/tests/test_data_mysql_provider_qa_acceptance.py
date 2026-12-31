"""Acceptance tests of docs/dforge/specs/2026-12-10-data-mysql-provider-design.md for the statements about tools, the
CI workflow, the benchmark register, the README and the store's diff, written by the QA seat from the spec's Acceptance
section."""

import json
import os
import re
import subprocess
import sys
import tempfile
import unittest
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BASE = "03df0f17738d3bfb8ab950d000d521a4e103b673"
# The MySQL provider epic's head (the second parent of its merge, 4ddef35a2): A31 judges that epic's own Jobs changes,
# and later epics change src/Darkraise/Jobs freely (owner 2026-12-12).
EPIC_HEAD = "40bf5e98953d541100cff3f98b7ccd6c397f9bd9"
MAP_CHECK = os.path.join(ROOT, "tools", "data", "map_check.py")


def read(*parts):
    with open(os.path.join(ROOT, *parts), encoding="utf-8") as handle:
        return handle.read()


def node(name):
    return f'<MethodWithGCInfo Name="{name}" Length="40" />'


PG = (
    node("Darkraise_Data_Drivers_Postgres_PostgresSource___ctor"),
    node("Darkraise_Data_Providers_Postgres_PostgresProvider___ctor"),
)
MY = (
    node("Darkraise_Data_Drivers_MySql_MySqlSource___ctor"),
    node("Darkraise_Data_Providers_MySql_MySqlProvider___ctor"),
)
COMMON = (node("Darkraise_Data_Drivers_DatabaseLimits___ctor"),)
SS = (
    node("Darkraise_Data_Drivers_SqlServer_SqlServerSource___ctor"),
    node("Darkraise_Data_Providers_SqlServer_SqlServerProvider___ctor"),
)

LITE = (node("Darkraise_Data_Drivers_Sqlite_SqliteEngine__CreateAsync"),)


class MapCheck(unittest.TestCase):
    """A32: the map check passes only for the right three builds."""

    def run_check(self, default, postgres, mysql, sizes=(300, 100, 100)):
        with tempfile.TemporaryDirectory() as folder:
            args = [sys.executable, MAP_CHECK]
            # map_check.py checks a SQL Server and a SQLite build too: every case gets clean ones, and their controls in
            # the default map, so it still tests only PostgreSQL and MySQL.
            builds = (
                ("default", default + SS + LITE, sizes[0]),
                ("postgres", postgres, sizes[1]),
                ("mysql", mysql, sizes[2]),
                ("sqlserver", COMMON + SS, 100),
                ("sqlite", COMMON + LITE, 100),
            )
            for name, nodes, size in builds:
                map_path = os.path.join(folder, name + ".map")
                binary = os.path.join(folder, name + ".bin")
                with open(map_path, "w", encoding="utf-8") as handle:
                    handle.write("<ObjectNodes>\n" + "\n".join(nodes) + "\n</ObjectNodes>\n")
                with open(binary, "wb") as handle:
                    handle.write(b"x" * size)
                args += [f"--{name}", map_path, f"--{name}-binary", binary]
            return subprocess.run(args, capture_output=True, text=True, timeout=60)

    def test_A32_passes_for_postgres_only_mysql_only_and_both_builds(self):
        result = self.run_check(COMMON + PG + MY, COMMON + PG, COMMON + MY)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_A32_fails_when_the_postgres_build_holds_a_mysql_symbol(self):
        for leaked in (MY[0], MY[1]):
            result = self.run_check(COMMON + PG + MY, COMMON + PG + (leaked,), COMMON + MY)
            self.assertEqual(result.returncode, 1, result.stdout + result.stderr)

    def test_A32_fails_when_the_mysql_build_holds_a_postgres_symbol(self):
        for leaked in (PG[0], PG[1]):
            result = self.run_check(COMMON + PG + MY, COMMON + PG, COMMON + MY + (leaked,))
            self.assertEqual(result.returncode, 1, result.stdout + result.stderr)

    def test_A32_fails_when_the_default_build_misses_a_provider(self):
        result = self.run_check(COMMON + PG, COMMON + PG, COMMON + MY)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        result = self.run_check(COMMON + MY, COMMON + PG, COMMON + MY)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)

    def test_A32_fails_when_the_default_binary_is_not_the_largest(self):
        result = self.run_check(COMMON + PG + MY, COMMON + PG, COMMON + MY, sizes=(100, 100, 100))
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)


class Benchmarks(unittest.TestCase):
    """A34: the data.mysql.orm rows, the record of the first seven, and the tools tests."""

    RECORDED = {
        "data.mysql.orm." + name for name in ("coldstart", "bykey", "list", "list-tracked", "page", "projection", "insert")
    }
    ROWS = RECORDED | {"data.mysql.orm." + name for name in ("update", "projection-wide", "blob")}

    def test_A34_the_register_holds_ten_mysql_orm_rows_without_a_managed_key(self):
        rows = json.loads(read("tests", "Darkraise.Benchmarks", "rows.json"))
        rows = rows["rows"] if isinstance(rows, dict) else rows
        mysql = {row["id"]: row for row in rows if row["id"].startswith("data.mysql.orm.")}
        self.assertEqual(set(mysql), self.ROWS)
        for row in mysql.values():
            self.assertNotIn("managed", row)
            self.assertEqual(row["native"], "efcore")
            self.assertEqual(row["provider"], "mysql")

    def test_A34_results_jsonl_records_the_seven_rows_from_a_dispatch(self):
        recorded = []
        with open(os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "results.jsonl"), encoding="utf-8") as handle:
            for line in handle:
                record = json.loads(line)
                ids = {row["id"] for row in record["rows"] if row["id"].startswith("data.mysql.orm.")}
                if ids == self.RECORDED:
                    recorded.append(record)
        self.assertTrue(recorded, "no record of the seven rows in results.jsonl")
        measured = [
            record
            for record in recorded
            if not any(row["pending"] for row in record["rows"] if row["id"] in self.RECORDED)
        ]
        self.assertTrue(measured, "the seven rows are recorded only as pending")
        for record in measured:
            self.assertTrue(record["runId"])
            for row in record["rows"]:
                if row["id"] in self.RECORDED:
                    self.assertNotIn("managed", row)
                    self.assertGreater(row["nativeMs"], 0)

    def test_A34_the_efcore_bench_has_a_mysql_reference(self):
        text = read("tools", "benchmarks", "efcore", "EfCoreBench.csproj") + read("tools", "benchmarks", "efcore", "BenchContext.cs")
        self.assertIn("MySql", text)


class Workflow(unittest.TestCase):
    """A35 (structure only: the Windows dispatch cannot run here)."""

    def test_A35_the_windows_dispatch_wires_the_pinned_mysql_zip_and_the_unchanged_check(self):
        workflow = read(".github", "workflows", "ci.yml")
        pin = json.loads(read("tools", "data", "mysql", "windows-8.4.json"))
        self.assertRegex(pin["sha256"], r"^[0-9a-f]{64}$")
        self.assertIn("native-up --provider mysql --version 8.4", workflow)
        self.assertIn("windows-8.4.json", workflow)
        self.assertIn("DARKRAISE_DATA_REQUIRE: postgres-17,mysql-8.4", workflow)
        self.assertIn("Installed server unchanged", workflow)
        self.assertIn("Data sample (win-x64)", workflow)
        self.assertIn("'postgres-17', 'mysql-8.4'", workflow)


class Readme(unittest.TestCase):
    """A36: the README's MySQL sample is the body of a test row."""

    @staticmethod
    def normalised(lines):
        return [line.strip() for line in lines if line.strip()]

    def test_A36_the_readme_sample_equals_the_row_body(self):
        readme = read("src", "Darkraise", "Data", "README.md")
        section = readme[readme.index("## MySQL provider") :]
        sample = re.search(r"```csharp\n(.*?)```", section, re.S).group(1)
        row = read("tests", "Darkraise.Data.Testing", "Behaviour", "MySql", "Readme.cs")
        body = re.search(r"// README:mysql-provider\n(.*?)// README:end", row, re.S).group(1)
        self.assertEqual(self.normalised(sample.splitlines()), self.normalised(body.splitlines()))

    def test_A36_the_row_is_registered_for_mysql(self):
        suite = read("tests", "Darkraise.Data.Testing", "BehaviourSuite.cs")
        self.assertRegex(suite, r"Test\(\s*Behaviour\.MySql\.Readme\.Mysql_readme_provider_sample,\s*\"mysql\"\s*\)")


class JobStore(unittest.TestCase):
    """A31 (the parts that are text): the store's diff, the four PostgreSQL-only rows."""

    def test_A31_the_store_changes_are_confined_to_error_code_checks_and_the_readme(self):
        diff = subprocess.run(
            ["git", "diff", "-U0", BASE, EPIC_HEAD, "--", "src/Darkraise/Jobs"],
            cwd=ROOT,
            capture_output=True,
            text=True,
            check=True,
        ).stdout
        files = re.findall(r"^diff --git a/(\S+)", diff, re.M)
        self.assertTrue(files)
        for name in files:
            self.assertTrue(
                name.endswith("README.md") or name.startswith("src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage"),
                name,
            )
        code = re.compile(r"42P01|42S02|42703|42S22|23505|23000|1062|SqlState|ErrorNumber|IsMissing|IsUniqueViolation|UniqueViolation|UndefinedColumn|UndefinedTable|DatabaseServerException")
        current = None
        for line in diff.splitlines():
            if line.startswith("diff --git"):
                current = line.split(" b/")[-1]
            elif line.startswith(("+", "-")) and not line.startswith(("+++", "---")) and current.endswith(".cs"):
                text = line[1:].strip()
                if text and not text.startswith("//"):
                    self.assertRegex(text, code, f"{current}: {line}")

    def test_A31_four_job_rows_stay_postgres_only_and_the_rest_run_on_mysql(self):
        suite = read("tests", "Darkraise.Data.Testing", "BehaviourSuite.cs")
        only = (
            "Jobs_statements_change_the_rows_their_predicates_name",
            "Jobs_bounded_reads_use_their_indexes",
            "Jobs_transactions_take_at_most_two_savepoints",
            "Jobs_a_purge_batch_is_one_read_committed_transaction",
        )
        for name in only:
            match = re.search(r"Test\(\s*[\w.]*\." + name + r",\s*\"postgres\"\s*\)", suite)
            self.assertIsNotNone(match, name)
        neutral = re.findall(r"Neutral\(\s*[\w.]*\.(Jobs_\w+)\s*\)", suite)
        self.assertGreater(len(neutral), 5)
        for name in neutral:
            self.assertNotIn(name, only)
        self.assertIn("Mysql_job_store_bounded_reads_use_indexes", suite)


class Transactions(unittest.TestCase):
    """A39: the driver's deadlock row runs the deadlock through a context's SaveChangesAsync."""

    def test_A39_the_deadlock_goes_through_a_contexts_save(self):
        source = read("tests", "Darkraise.Data.Testing", "Behaviour", "MySql", "Transactions.cs")
        start = source.index("private static async Task DeadlockAsync")
        body = source[start : source.index("\n    }\n", start)]
        self.assertIn("SaveChangesAsync", body)
        self.assertIn("DbContext", source[start - 3000 : start + len(body)] + source)
        suite = read("tests", "Darkraise.Data.Testing", "BehaviourSuite.cs")
        self.assertIn("Behaviour.MySql.Transactions.Mysql_transactions_deadlock_and_lost", suite)


class RowNames(unittest.TestCase):
    """A2 (the names part): the rows PostgreSQL ran at the merge base still run there, by name, plus only added rows."""

    @staticmethod
    def names(text):
        postgres = set()
        flat = re.sub(r"\s+", " ", re.sub(r"//[^\n]*", "", text))
        for match in re.finditer(r"\b(Test|Neutral)\(([^()]*)\)", flat):
            kind, arguments = match.groups()
            parts = [part.strip() for part in arguments.split(",")]
            if not parts or not re.fullmatch(r"[\w.\s]+", parts[0]) or parts[0] in ("name", "run", "method", "test"):
                continue
            name = parts[0].split(".")[-1].strip()
            listed = [part.strip('" ') for part in parts[1:] if part.startswith('"')]
            if kind == "Neutral" or not listed or "postgres" in listed:
                postgres.add(name)
        return postgres

    def test_A2_postgres_row_names_after_the_move_are_the_names_before_plus_added_rows(self):
        before_text = subprocess.run(
            ["git", "show", f"{BASE}:tests/Darkraise.Data.Testing/BehaviourSuite.cs"],
            cwd=ROOT,
            capture_output=True,
            text=True,
            check=True,
        ).stdout
        before = self.names(before_text)
        after = self.names(read("tests", "Darkraise.Data.Testing", "BehaviourSuite.cs"))
        self.assertGreater(len(before), 300)
        self.assertEqual(before - after, set(), "a row PostgreSQL ran at the merge base is gone or renamed")
        added = after - before
        self.assertTrue(added)
        # Every added name is a method of a row file the epic wrote or moved, and none of the old names was reused.
        for name in sorted(added):
            found = subprocess.run(
                ["git", "grep", "-l", "-E", rf"public static (async )?Task {name}\(", "HEAD", "--", "tests/Darkraise.Data.Testing"],
                cwd=ROOT,
                capture_output=True,
                text=True,
            )
            self.assertEqual(found.returncode, 0, f"{name} is registered but defined nowhere")
            earlier = subprocess.run(
                ["git", "grep", "-l", "-E", rf"public static (async )?Task {name}\(", BASE, "--", "tests/Darkraise.Data.Testing"],
                cwd=ROOT,
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(earlier.returncode, 0, f"{name} already existed at the merge base but was not a PostgreSQL row")


class ExpectedTexts(unittest.TestCase):
    """A4 (the diff check): no expected SQL text of an existing test was edited or removed since the merge base."""

    SQL = re.compile(r'"[^"]*\b(SELECT|INSERT|UPDATE|DELETE|CREATE|ALTER|DROP|FROM|WHERE|SET)\b[^"]*"')

    def test_A4_no_expected_sql_text_of_an_existing_test_was_changed(self):
        diff = subprocess.run(
            [
                "git",
                "diff",
                "-U0",
                "--find-renames",
                BASE,
                "HEAD",
                "--",
                "tests/Darkraise.Tests/Data",
                "tests/Darkraise.Acceptance.Tests/Data",
                ":!tests/Darkraise.Tests/Data/Acceptance",
                ":!tests/Darkraise.Acceptance.Tests/Data/Acceptance",
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            check=True,
        ).stdout
        # A text that only moved, because its line was wrapped anew, stands among the added lines of the same file.
        current, gone, new = None, Counter(), Counter()
        for line in diff.splitlines():
            if line.startswith("diff --git"):
                current = line.split(" b/")[-1]
            elif line.startswith("-") and not line.startswith("---"):
                gone.update((current, text.group()) for text in self.SQL.finditer(line))
            elif line.startswith("+") and not line.startswith("+++"):
                new.update((current, text.group()) for text in self.SQL.finditer(line))
        self.assertEqual([f"{file}: {text[:140]}" for file, text in gone - new], [])

    def test_A4_no_golden_text_file_of_the_data_tests_was_modified_or_deleted(self):
        names = subprocess.run(
            ["git", "diff", "--name-status", "--diff-filter=MD", BASE, "HEAD", "--", "tests/Darkraise.Tests/Data"],
            cwd=ROOT,
            capture_output=True,
            text=True,
            check=True,
        ).stdout.splitlines()
        goldens = [line for line in names if not line.endswith(".cs")]
        self.assertEqual(goldens, [])


if __name__ == "__main__":
    unittest.main()
