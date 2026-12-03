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

    def check(self, default_map, none_map, default_size, none_size):
        result = subprocess.run(
            [
                sys.executable,
                SCRIPT,
                "--default",
                self.write("default.map.xml", default_map),
                "--none",
                self.write("none.map.xml", none_map),
                "--default-binary",
                self.write("default.bin", b"\0" * default_size),
                "--none-binary",
                self.write("none.bin", b"\0" * none_size),
            ],
            capture_output=True,
            text=True,
            timeout=60,
        )
        return result.returncode, result.stdout + result.stderr

    def test_passes_when_postgres_only_in_default(self):
        code, output = self.check(
            map_text(SUITE, CONTRACT, DRIVER, PROTOCOL, PROVIDER, MAPPING), map_text(SUITE, CONTRACT), 2000, 1000
        )
        self.assertEqual(0, code, output)
        self.assertIn("driver selection: postgres removed", output)

    def test_fails_vacuously_matching_maps(self):
        code, output = self.check(map_text(SUITE, PROTOCOL), map_text(SUITE), 2000, 1000)
        self.assertEqual(1, code, output)
        self.assertIn("matcher found PostgresSource in neither map", output)
        self.assertNotIn("driver selection: postgres removed", output)

    def test_fails_when_none_holds_the_driver(self):
        code, output = self.check(map_text(SUITE, DRIVER), map_text(SUITE, PROTOCOL), 2000, 1000)
        self.assertEqual(1, code, output)
        self.assertIn("the none build holds 1 Darkraise_Data_Drivers_Postgres symbol", output)
        self.assertIn("Darkraise_Data_Drivers_Postgres_Protocol_MessageReader__ReadAsync", output)

    def test_fails_when_none_holds_the_provider(self):
        code, output = self.check(map_text(SUITE, DRIVER, PROVIDER), map_text(SUITE, PROVIDER), 2000, 1000)
        self.assertEqual(1, code, output)
        self.assertIn(
            "::error::driver selection: the none build holds 1 Darkraise_Data_Providers_Postgres symbol", output
        )
        self.assertNotIn("Darkraise_Data_Drivers_Postgres symbol", output)

    def test_fails_without_the_provider_control(self):
        code, output = self.check(map_text(SUITE, DRIVER, MAPPING), map_text(SUITE), 2000, 1000)
        self.assertEqual(1, code, output)
        self.assertIn("matcher found PostgresProvider in neither map", output)
        self.assertNotIn("driver selection: postgres removed", output)

    def test_fails_when_default_not_larger(self):
        code, output = self.check(map_text(SUITE, DRIVER), map_text(SUITE), 1000, 1000)
        self.assertEqual(1, code, output)
        self.assertIn("the default binary (1000 bytes) is not larger than the none binary (1000 bytes)", output)

    def test_a_missing_file_is_a_usage_error(self):
        result = subprocess.run(
            [sys.executable, SCRIPT, "--default", os.path.join(self.temp.name, "absent.map.xml")],
            capture_output=True,
            text=True,
            timeout=60,
        )
        self.assertEqual(2, result.returncode, result.stderr)


if __name__ == "__main__":
    unittest.main()
