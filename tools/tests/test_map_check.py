import os
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "data", "map_check.py")

DRIVER = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_Postgres_PostgresSource___ctor" Length="96" />'
PROTOCOL = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_Postgres_Protocol_MessageReader__ReadAsync" Length="40" />'
CONTRACT = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_DatabaseLimits___ctor" Length="24" />'
SUITE = '<MethodWithGCInfo Name="Darkraise_Data_Testing_BehaviourSuite__Test" Length="32" />'
PROVIDER = '<MethodWithGCInfo Name="Darkraise_Data_Providers_Postgres_PostgresProvider___ctor" Length="48" />'
MAPPING = (
    '<MethodWithGCInfo Name="Darkraise_Data_Providers_Postgres_PostgresStoreTypeMapping__StoreType" Length="64" />'
)
MYSQL = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_MySql_MySqlSource___ctor" Length="96" />'
MYSQL_PROTOCOL = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_MySql_Protocol_PacketReader__ReadAsync" Length="40" />'
MYSQL_PROVIDER = '<MethodWithGCInfo Name="Darkraise_Data_Providers_MySql_MySqlProvider___ctor" Length="48" />'
MYSQL_DIALECT = '<MethodWithGCInfo Name="Darkraise_Data_Providers_MySql_MySqlSqlDialect__Quote" Length="56" />'
SQLSERVER = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_SqlServer_SqlServerSource___ctor" Length="96" />'
SQLSERVER_PROTOCOL = (
    '<MethodWithGCInfo Name="Darkraise_Data_Drivers_SqlServer_Protocol_TokenReader__NextTokenAsync" Length="40" />'
)
SQLSERVER_PROVIDER = '<MethodWithGCInfo Name="Darkraise_Data_Providers_SqlServer_SqlServerProvider___ctor" Length="48" />'
SQLSERVER_DIALECT = '<MethodWithGCInfo Name="Darkraise_Data_Providers_SqlServer_SqlServerSqlDialect__Quote" Length="56" />'
SQLITE = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_Sqlite_SqliteEngine__CreateAsync" Length="96" />'
SQLITE_TREE = '<MethodWithGCInfo Name="Darkraise_Data_Drivers_Sqlite_BTree_BTreeCursor__NextAsync" Length="40" />'
POSTGRES_BUILD = (SUITE, CONTRACT, DRIVER, PROTOCOL, PROVIDER, MAPPING)
MYSQL_BUILD = (SUITE, CONTRACT, MYSQL, MYSQL_PROTOCOL, MYSQL_PROVIDER, MYSQL_DIALECT)
SQLSERVER_BUILD = (SUITE, CONTRACT, SQLSERVER, SQLSERVER_PROTOCOL, SQLSERVER_PROVIDER, SQLSERVER_DIALECT)
SQLITE_BUILD = (SUITE, CONTRACT, SQLITE, SQLITE_TREE)
DEFAULT_BUILD = POSTGRES_BUILD + MYSQL_BUILD[2:] + SQLSERVER_BUILD[2:] + SQLITE_BUILD[2:]


def map_text(*nodes):
    return "<ObjectNodes>\n" + "\n".join(nodes) + "\n</ObjectNodes>\n"


class MapCheckTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)

    def write(self, name, content):
        path = os.path.join(self.temp.name, name)
        with open(path, "w" if isinstance(content, str) else "wb") as handle:
            handle.write(content)
        return path

    def check(
        self,
        default=DEFAULT_BUILD,
        postgres=POSTGRES_BUILD,
        mysql=MYSQL_BUILD,
        sqlserver=SQLSERVER_BUILD,
        sqlite=SQLITE_BUILD,
        sizes=(3000, 2000, 1000, 1500, 500),
    ):
        arguments = [sys.executable, SCRIPT]
        builds = (("default", default), ("postgres", postgres), ("mysql", mysql), ("sqlserver", sqlserver), ("sqlite", sqlite))
        for (name, nodes), size in zip(builds, sizes):
            arguments += [f"--{name}", self.write(f"{name}.map.xml", map_text(*nodes))]
            arguments += [f"--{name}-binary", self.write(f"{name}.bin", b"\0" * size)]
        result = subprocess.run(arguments, capture_output=True, text=True, timeout=60)
        return result.returncode, result.stdout + result.stderr

    def test_passes_when_each_build_holds_only_its_driver(self):
        code, output = self.check()
        self.assertEqual(0, code, output)
        self.assertIn("driver selection: each build holds only its own driver", output)
        self.assertIn(
            "default: 2 PostgreSQL driver symbols, 2 PostgreSQL provider symbols, 2 MySQL driver symbols,"
            " 2 MySQL provider symbols, 2 SQL Server driver symbols, 2 SQL Server provider symbols, 2 SQLite driver symbols",
            output,
        )

    def test_fails_vacuously_matching_maps(self):
        code, output = self.check(default=(SUITE, PROTOCOL, MYSQL_PROTOCOL), postgres=(SUITE,), mysql=(SUITE,))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the default map holds no PostgresSource", output)
        self.assertIn("::error::driver selection: the default map holds no MySqlSource", output)
        self.assertNotIn("each build holds only its own driver", output)

    def test_fails_when_a_single_provider_map_lacks_its_own_driver(self):
        code, output = self.check(postgres=(SUITE, CONTRACT), mysql=(SUITE, CONTRACT))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the postgres map holds no PostgresSource", output)
        self.assertIn("::error::driver selection: the mysql map holds no MySqlSource", output)
        self.assertNotIn("each build holds only its own driver", output)

    def test_fails_without_the_provider_control(self):
        code, output = self.check(default=(SUITE, DRIVER, MAPPING, MYSQL, SQLSERVER))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the default map holds no PostgresProvider", output)

    def test_fails_when_the_default_build_holds_only_one_provider(self):
        for default, missing in (
            (POSTGRES_BUILD + (MYSQL, MYSQL_PROTOCOL) + SQLSERVER_BUILD, "MySqlProvider"),
            ((DRIVER, PROTOCOL) + MYSQL_BUILD + SQLSERVER_BUILD, "PostgresProvider"),
            (POSTGRES_BUILD + MYSQL_BUILD + (SQLSERVER, SQLSERVER_PROTOCOL), "SqlServerProvider"),
        ):
            with self.subTest(missing=missing):
                code, output = self.check(default=default)
                self.assertEqual(1, code, output)
                self.assertIn(f"::error::driver selection: the default map holds no {missing}", output)
                self.assertNotIn("each build holds only its own driver", output)

    def test_fails_when_the_postgres_build_holds_the_mysql_provider(self):
        code, output = self.check(postgres=POSTGRES_BUILD + (MYSQL_PROVIDER, MYSQL_DIALECT))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the postgres build holds 2 Darkraise_Data_Providers_MySql symbols", output)
        self.assertIn("Darkraise_Data_Providers_MySql_MySqlProvider___ctor", output)
        self.assertNotIn("Darkraise_Data_Drivers_MySql symbol", output)

    def test_fails_when_the_postgres_build_holds_the_mysql_driver(self):
        code, output = self.check(postgres=POSTGRES_BUILD + (MYSQL_PROTOCOL,))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the postgres build holds 1 Darkraise_Data_Drivers_MySql symbol", output)
        self.assertIn("Darkraise_Data_Drivers_MySql_Protocol_PacketReader__ReadAsync", output)

    def test_fails_when_the_mysql_build_holds_the_postgres_driver(self):
        code, output = self.check(mysql=MYSQL_BUILD + (PROTOCOL,))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the mysql build holds 1 Darkraise_Data_Drivers_Postgres symbol", output)
        self.assertNotIn("Darkraise_Data_Providers_Postgres symbol", output)

    def test_fails_when_the_mysql_build_holds_the_postgres_provider(self):
        code, output = self.check(mysql=MYSQL_BUILD + (PROVIDER, MAPPING))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the mysql build holds 2 Darkraise_Data_Providers_Postgres symbols", output)

    def test_the_postgres_build_may_keep_its_own_driver_and_the_mysql_build_its_own(self):
        code, output = self.check(postgres=POSTGRES_BUILD, mysql=MYSQL_BUILD)
        self.assertEqual(0, code, output)

    def test_fails_when_the_default_binary_is_not_larger_than_each_build(self):
        for sizes, build in (
            ((2000, 2000, 1000, 1000, 500), "postgres"),
            ((2000, 1000, 2500, 1000, 500), "mysql"),
            ((2000, 1000, 1000, 2000, 500), "sqlserver"),
            ((2000, 1000, 1000, 1000, 2000), "sqlite"),
        ):
            with self.subTest(build=build):
                code, output = self.check(sizes=sizes)
                self.assertEqual(1, code, output)
                self.assertIn(f"the default binary (2000 bytes) is not larger than the {build} binary", output)

    def test_three_drivers(self):
        code, output = self.check()
        self.assertEqual(0, code, output)

        code, output = self.check(default=POSTGRES_BUILD + MYSQL_BUILD)
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the default map holds no SqlServerSource", output)

        code, output = self.check(sqlserver=(SUITE, CONTRACT))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the sqlserver map holds no SqlServerSource", output)

        for nodes, prefix, symbol in (
            ((PROTOCOL,), "Darkraise_Data_Drivers_Postgres", "Darkraise_Data_Drivers_Postgres_Protocol_MessageReader__ReadAsync"),
            ((MAPPING,), "Darkraise_Data_Providers_Postgres", "Darkraise_Data_Providers_Postgres_PostgresStoreTypeMapping__StoreType"),
            ((MYSQL_PROTOCOL,), "Darkraise_Data_Drivers_MySql", "Darkraise_Data_Drivers_MySql_Protocol_PacketReader__ReadAsync"),
            ((MYSQL_DIALECT,), "Darkraise_Data_Providers_MySql", "Darkraise_Data_Providers_MySql_MySqlSqlDialect__Quote"),
        ):
            with self.subTest(prefix=prefix):
                code, output = self.check(sqlserver=SQLSERVER_BUILD + nodes)
                self.assertEqual(1, code, output)
                self.assertIn(f"::error::driver selection: the sqlserver build holds 1 {prefix} symbol: {symbol}", output)

        for build in ("postgres", "mysql"):
            own = POSTGRES_BUILD if build == "postgres" else MYSQL_BUILD
            for node, prefix in (
                (SQLSERVER_PROTOCOL, "Darkraise_Data_Drivers_SqlServer"),
                (SQLSERVER_DIALECT, "Darkraise_Data_Providers_SqlServer"),
            ):
                with self.subTest(build=build, prefix=prefix):
                    code, output = self.check(**{build: own + (node,)})
                    self.assertEqual(1, code, output)
                    self.assertIn(f"::error::driver selection: the {build} build holds 1 {prefix} symbol", output)

        code, output = self.check(sizes=(1500, 1000, 1000, 1500, 500))
        self.assertEqual(1, code, output)
        self.assertIn("the default binary (1500 bytes) is not larger than the sqlserver binary", output)

    def test_the_sqlite_engine_is_in_its_own_build_and_the_default_one_only(self):
        code, output = self.check(default=POSTGRES_BUILD + MYSQL_BUILD + SQLSERVER_BUILD)
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the default map holds no SqliteEngine", output)

        code, output = self.check(sqlite=(SUITE, CONTRACT, SQLITE_TREE))
        self.assertEqual(1, code, output)
        self.assertIn("::error::driver selection: the sqlite map holds no SqliteEngine", output)

        for build, own in (("postgres", POSTGRES_BUILD), ("mysql", MYSQL_BUILD), ("sqlserver", SQLSERVER_BUILD)):
            with self.subTest(build=build):
                code, output = self.check(**{build: own + (SQLITE_TREE,)})
                self.assertEqual(1, code, output)
                self.assertIn(f"::error::driver selection: the {build} build holds 1 Darkraise_Data_Drivers_Sqlite symbol", output)

        for node, prefix in (
            (PROTOCOL, "Darkraise_Data_Drivers_Postgres"),
            (MAPPING, "Darkraise_Data_Providers_Postgres"),
            (MYSQL_PROTOCOL, "Darkraise_Data_Drivers_MySql"),
            (MYSQL_DIALECT, "Darkraise_Data_Providers_MySql"),
            (SQLSERVER_PROTOCOL, "Darkraise_Data_Drivers_SqlServer"),
            (SQLSERVER_DIALECT, "Darkraise_Data_Providers_SqlServer"),
        ):
            with self.subTest(prefix=prefix):
                code, output = self.check(sqlite=SQLITE_BUILD + (node,))
                self.assertEqual(1, code, output)
                self.assertIn(f"::error::driver selection: the sqlite build holds 1 {prefix} symbol", output)

    def test_a_missing_file_is_a_usage_error(self):
        result = subprocess.run(
            [sys.executable, SCRIPT, "--default", os.path.join(self.temp.name, "absent.map.xml")],
            capture_output=True,
            text=True,
            timeout=60,
        )
        self.assertEqual(2, result.returncode, result.stderr)

    def test_the_none_build_is_no_longer_accepted(self):
        result = subprocess.run(
            [sys.executable, SCRIPT, "--none", os.path.join(self.temp.name, "none.map.xml")],
            capture_output=True,
            text=True,
            timeout=60,
        )
        self.assertEqual(2, result.returncode, result.stderr)


if __name__ == "__main__":
    unittest.main()
