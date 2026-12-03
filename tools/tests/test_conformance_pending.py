import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "gates", "conformance_pending.py")
CONFORMANCE = os.path.join("tests", "assets", "verification", "conformance")
CODECS = os.path.join("src", "Darkraise", "Imaging", "Codecs")
GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "gates",
    "GIT_AUTHOR_EMAIL": "gates@example.invalid",
    "GIT_COMMITTER_NAME": "gates",
    "GIT_COMMITTER_EMAIL": "gates@example.invalid",
}


class PendingFixture:
    def __init__(self):
        self.repo = tempfile.mkdtemp(prefix="conformance-pending-")
        self.manifest("png", [{"id": "a", "pending": "reg#2"}, {"id": "b"}])
        self.manifest("gif", [{"id": "c"}])
        self.write(os.path.join(CODECS, "Png", "x.cs"), "// png\n")
        self.write(os.path.join(CODECS, "Gif", "x.cs"), "// gif\n")
        self.git("init", "-q", "-b", "master")
        self.commit()
        self.git("switch", "-q", "-c", "feat/x")

    def close(self):
        shutil.rmtree(self.repo, ignore_errors=True)

    def git(self, *args):
        return subprocess.run(["git", "-C", self.repo, *args], check=True, capture_output=True, text=True, timeout=60,
                              env={**os.environ, **GIT_ENV}).stdout

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", "fixture")

    def write(self, relative, text):
        path = os.path.join(self.repo, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)

    def manifest(self, fmt, cases):
        self.write(os.path.join(CONFORMANCE, fmt, "manifest.json"),
                   json.dumps({"schemaVersion": 1, "format": fmt, "cases": cases}))

    def run(self, *args, base=None):
        env = {key: value for key, value in os.environ.items() if key != "GATES_BASE"}
        if base is not None:
            env["GATES_BASE"] = base
        result = subprocess.run([sys.executable, SCRIPT, "--repo", self.repo, *args], capture_output=True, text=True,
                                timeout=60, env={**env, **GIT_ENV})
        return result.returncode, result.stdout.splitlines(), result.stderr


class ConformancePendingTests(unittest.TestCase):
    def fixture(self):
        fixture = PendingFixture()
        self.addCleanup(fixture.close)
        return fixture

    def test_touched_format_lists_pending_cases(self):
        f = self.fixture()
        f.write(os.path.join(CODECS, "Png", "x.cs"), "// png changed\n")
        f.commit()
        code, out, err = f.run()
        self.assertEqual(1, code, err)
        self.assertEqual(["png/a: reg#2"], out)

    def test_untouched_pending_does_not_count(self):
        f = self.fixture()
        f.write(os.path.join(CODECS, "Gif", "x.cs"), "// gif changed\n")
        f.commit()
        code, out, err = f.run()
        self.assertEqual(0, code, err)
        self.assertEqual(["conformance pending: none (gif)"], out)

    def test_a_change_only_under_the_conformance_directory_touches_the_format(self):
        f = self.fixture()
        f.write(os.path.join(CONFORMANCE, "png", "notes.txt"), "png notes\n")
        f.commit()
        code, out, err = f.run()
        self.assertEqual(1, code, err)
        self.assertEqual(["png/a: reg#2"], out)

    def test_a_named_base_replaces_the_merge_base(self):
        for name, use_flag in (("flag", True), ("variable", False)):
            with self.subTest(name):
                f = self.fixture()
                f.write(os.path.join(CODECS, "Png", "x.cs"), "// png changed\n")
                f.commit()
                after_png = f.git("rev-parse", "HEAD").strip()
                f.write(os.path.join(CODECS, "Gif", "x.cs"), "// gif changed\n")
                f.commit()
                for base, code_expected, out_expected in (
                    (after_png, 0, ["conformance pending: none (gif)"]),
                    ("master", 1, ["png/a: reg#2"]),
                ):
                    sha = f.git("rev-parse", base).strip()
                    if use_flag:
                        code, out, err = f.run("--base", sha, base=after_png if base == "master" else "master")
                    else:
                        code, out, err = f.run(base=sha)
                    self.assertEqual(code_expected, code, err)
                    self.assertEqual(out_expected, out)

    def test_every_format_checked(self):
        for name, args, base, change in [
            ("flag", ["--all"], None, True),
            ("variable", [], "all", True),
            ("head is master", [], None, False),
        ]:
            with self.subTest(name):
                f = self.fixture()
                if change:
                    f.write(os.path.join(CODECS, "Gif", "x.cs"), "// gif changed\n")
                    f.commit()
                code, out, err = f.run(*args, base=base)
                self.assertEqual(1, code, err)
                self.assertEqual(["png/a: reg#2"], out)

    def test_hyphenated_directory_maps_to_prefix(self):
        for name, full_cases, code_expected, out_expected in (
            ("no pending", [{"id": "e"}], 0, ["conformance pending: none (jpeg, jpeg-full)"]),
            ("pending", [{"id": "e", "pending": "reg#1"}], 1, ["jpeg-full/e: reg#1"]),
        ):
            with self.subTest(name):
                f = self.fixture()
                f.manifest("jpeg", [{"id": "d"}])
                f.manifest("jpeg-full", full_cases)
                f.write(os.path.join(CODECS, "Jpeg", "x.cs"), "// jpeg\n")
                f.commit()
                code, out, err = f.run()
                self.assertEqual(code_expected, code, err)
                self.assertEqual(out_expected, out)

    def test_own_folder_wins(self):
        f = self.fixture()
        f.manifest("jpeg", [{"id": "d"}])
        f.manifest("jpeg-xl", [{"id": "x", "pending": "reg#9"}])
        f.write(os.path.join(CODECS, "JpegXl", "x.cs"), "// jpeg xl\n")
        f.commit()
        f.write(os.path.join(CODECS, "Jpeg", "x.cs"), "// jpeg\n")
        f.commit()
        code, out, err = f.run("--base", f.git("rev-parse", "HEAD~1").strip())
        self.assertEqual(0, code, err)
        self.assertEqual(["conformance pending: none (jpeg)"], out)

    def test_unmapped_hyphenated_exits_2(self):
        f = self.fixture()
        f.manifest("foo-bar", [{"id": "z"}])
        code, out, err = f.run("--all")
        self.assertEqual(2, code, out)
        self.assertTrue(err.startswith("conformance_pending: "), err)
        self.assertIn("foo-bar", err)

    def test_encode_directory_ignored(self):
        f = self.fixture()
        f.manifest("jpeg", [{"id": "d"}])
        f.write(os.path.join(CODECS, "Jpeg", "x.cs"), "// jpeg\n")
        f.write(os.path.join(CONFORMANCE, "jpeg-encode", "encode.json"), "{not a decode manifest")
        f.commit()
        f.write(os.path.join(CONFORMANCE, "jpeg-encode", "encode.json"), "{still not one")
        f.commit()
        code, out, err = f.run("--base", f.git("rev-parse", "HEAD~1").strip())
        self.assertEqual(0, code, err)
        self.assertEqual(["conformance pending: none (no format touched)"], out)

    def test_bad_input_exits_2(self):
        def not_json(f):
            f.write(os.path.join(CONFORMANCE, "gif", "manifest.json"), "{not json")
            return os.path.join(CONFORMANCE, "gif", "manifest.json").replace(os.sep, "/")

        def no_codec_folder(f):
            f.manifest("jpeg", [{"id": "d"}])
            return "jpeg"

        for arrange in (not_json, no_codec_folder):
            with self.subTest(arrange.__name__):
                f = self.fixture()
                named = arrange(f)
                code, out, err = f.run("--all")
                self.assertEqual(2, code, out)
                self.assertTrue(err.startswith("conformance_pending: "), err)
                self.assertIn(named, err)


if __name__ == "__main__":
    unittest.main()
