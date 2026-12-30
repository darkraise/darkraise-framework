import hashlib
import importlib.util
import json
import os
import tempfile
import unittest
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "data", "sqlite_reference.py")

spec = importlib.util.spec_from_file_location("sqlite_reference", SCRIPT)
sqlite_reference = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sqlite_reference)


class SqliteReferenceTests(unittest.TestCase):
    """D15: the reference tool is the pinned build, checked by SHA3-256 before it is installed."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.zip = os.path.join(self.temp.name, "tools.zip")
        with zipfile.ZipFile(self.zip, "w") as archive:
            archive.writestr("sqlite3", b"#!/bin/sh\necho 3.55.0\n")
            archive.writestr("sqldiff", b"other")
        with open(self.zip, "rb") as handle:
            data = handle.read()
        self.pin = self.write_pin(len(data), hashlib.sha3_256(data).hexdigest())
        self.tools = os.path.join(self.temp.name, "tools")

    def write_pin(self, size, digest, name="pin.json"):
        path = os.path.join(self.temp.name, name)
        build = {"url": "https://example.invalid/tools.zip", "size": size, "sha3_256": digest, "executable": "sqlite3"}
        with open(path, "w", encoding="utf-8") as handle:
            json.dump({"version": "3.55.0", "builds": {"linux-x64": build}}, handle)
        return path

    def test_a_matching_zip_installs_only_the_executable(self):
        path = sqlite_reference.fetch("linux-x64", self.zip, self.pin, self.tools)

        self.assertEqual(os.path.join(self.tools, "3.55.0", "linux-x64", "sqlite3"), path)
        self.assertTrue(os.access(path, os.X_OK))
        self.assertEqual({"sqlite3", sqlite_reference.MARKER}, set(os.listdir(os.path.dirname(path))))

    def test_an_installed_build_is_reused_without_a_download(self):
        installed = sqlite_reference.fetch("linux-x64", self.zip, self.pin, self.tools)
        original = sqlite_reference.download
        self.addCleanup(setattr, sqlite_reference, "download", original)
        sqlite_reference.download = lambda url, target: self.fail("downloaded again")

        self.assertEqual(installed, sqlite_reference.fetch("linux-x64", None, self.pin, self.tools))

    def test_a_zip_with_another_hash_is_refused(self):
        pin = self.write_pin(os.path.getsize(self.zip), "0" * 64, "other.json")

        with self.assertRaisesRegex(sqlite_reference.FetchError, "SHA3-256"):
            sqlite_reference.fetch("linux-x64", self.zip, pin, self.tools)
        self.assertFalse(os.path.exists(self.tools))

    def test_a_zip_with_another_size_is_refused(self):
        pin = self.write_pin(1, "0" * 64, "other.json")

        with self.assertRaisesRegex(sqlite_reference.FetchError, "bytes"):
            sqlite_reference.fetch("linux-x64", self.zip, pin, self.tools)

    def test_a_platform_the_pin_lacks_is_refused(self):
        with self.assertRaisesRegex(sqlite_reference.FetchError, "win-x64"):
            sqlite_reference.fetch("win-x64", self.zip, self.pin, self.tools)

    def test_the_committed_pin_names_both_platforms(self):
        pin = sqlite_reference.read_pin()

        self.assertEqual({"linux-x64", "win-x64"}, set(pin["builds"]))
        for build in pin["builds"].values():
            self.assertTrue(build["url"].startswith("https://sqlite.org/"))
            self.assertRegex(build["sha3_256"], "^[0-9a-f]{64}$")


if __name__ == "__main__":
    unittest.main()
