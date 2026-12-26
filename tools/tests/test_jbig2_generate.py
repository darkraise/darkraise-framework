"""tools/conformance/jbig2_generate.py: generate.py's lines for the two JBIG2 corpora, the committed rows and files, and
a row the materializer refuses."""

import contextlib
import hashlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
sys.path.insert(0, CONFORMANCE)

import generate  # noqa: E402
import jbig2_build  # noqa: E402
import jbig2_generate as g  # noqa: E402

COMMIT = os.path.join(generate.DEFAULT_ROOT, "jbig2")
NIGHTLY = os.path.join(generate.DEFAULT_ROOT, "jbig2-full")
LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"
WITNESSES = {"source", "pdfium", "jbig2dec", "poppler"}


def read(*parts):
    with open(os.path.join(*parts), encoding="utf-8") as f:
        return json.load(f)


class EntryTests(unittest.TestCase):
    """generate.py jbig2 and jbig2-full: the lines the references job reads and the nightly job's --materialize."""

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_tools_line_names_the_builds_and_poppler(self):
        for name in ("jbig2", "jbig2-full"):
            code, out, err = self.run_main(name, "--tools")
            self.assertEqual((code, out), (0, "cc=gcc python3 curl git-lfs c++ make pdfimages=poppler-utils\n"), err)

    def test_only_the_commit_corpus_reads_committed_files(self):
        self.assertIn("conformance/jbig2/cases/**", self.run_main("jbig2", "--inputs")[1])
        self.assertEqual(self.run_main("jbig2-full", "--inputs")[1], "\n")

    def test_materialize_runs_the_generator_with_the_target(self):
        with mock.patch.object(generate, "run", return_value=mock.Mock(stdout="")) as run:
            code, out, err = self.run_main("jbig2-full", "--materialize", "/x/jbig2-full")
        self.assertEqual(code, 0, out + err)
        self.assertEqual(run.call_args.args[0][1:],
                         [os.path.join(CONFORMANCE, "jbig2_generate.py"), "--full", "--materialize", "/x/jbig2-full"])

    def test_the_commit_corpus_is_not_materialized(self):
        self.assertEqual(self.run_main("jbig2", "--materialize", "/x/jbig2")[0], 2)

    def test_a_file_other_than_the_committed_hash_is_refused(self):
        with tempfile.TemporaryDirectory() as target:
            with self.assertRaisesRegex(g.CorpusError, "cases.json says"):
                g.materialize(target, {})
            self.assertEqual(os.listdir(target), [])


class CommittedTests(unittest.TestCase):
    def check_rows(self, rows):
        self.assertEqual(len(rows), len({row["id"] for row in rows}))
        for row in rows:
            self.assertRegex(row["fileSha256"], "^[0-9a-f]{64}$", row["id"])
            if "refuse" in row:
                self.assertIn(row["refuse"], ("malformed", "unsupported", "limit"), row["id"])
                self.assertNotIn("pages", row, row["id"])
                continue
            self.assertTrue(row["pages"], row["id"])
            witnesses = set(row["witnesses"])
            self.assertLessEqual(witnesses, WITNESSES, row["id"])
            self.assertGreaterEqual(len(witnesses), 2, row["id"])
            # Where PDFium departs from T.88 the row says so, and poppler and the source stand in for it.
            if "pdfium" not in witnesses:
                self.assertLessEqual({"source", "poppler"}, witnesses, row["id"])
                self.assertTrue(row["note"], row["id"])

    def test_the_commit_rows(self):
        rows, source = read(COMMIT, "cases.json")["cases"], read(COMMIT, "source.json")
        self.check_rows(rows)
        self.assertEqual((source["set"], source["cases"]), ("commit", len(rows)))
        named = {os.path.basename(row[key]) for row in rows for key in ("file", "globals") if row.get(key)}
        self.assertEqual(named, set(os.listdir(os.path.join(COMMIT, "cases"))))

    def test_the_commit_files_have_their_hashes(self):
        size = 0
        for row in read(COMMIT, "cases.json")["cases"]:
            with open(os.path.join(COMMIT, "cases", os.path.basename(row["file"])), "rb") as f:
                data = f.read()
            if data.startswith(LFS_POINTER):
                self.skipTest("conformance/jbig2 is Git LFS pointers here")
            self.assertEqual(hashlib.sha256(data).hexdigest(), row["fileSha256"], row["id"])
            size += len(data)
        self.assertLess(size, 5 << 20)

    def test_the_nightly_corpus_commits_its_lists_alone(self):
        self.assertEqual({name for name in os.listdir(NIGHTLY) if name != "cases"}, {"source.json", "cases.json"})
        rows, source = read(NIGHTLY, "cases.json")["cases"], read(NIGHTLY, "source.json")
        self.check_rows(rows)
        self.assertEqual((source["set"], source["cases"]), ("nightly", len(rows)))

    def test_the_corpora_name_the_pins_that_made_them(self):
        pins = jbig2_build.load_pins()
        for corpus in (COMMIT, NIGHTLY):
            for name, tool in read(corpus, "source.json")["tools"].items():
                self.assertEqual(tool, {key: pins[name][key] for key in tool}, f"{corpus}: {name}")


if __name__ == "__main__":
    unittest.main()
