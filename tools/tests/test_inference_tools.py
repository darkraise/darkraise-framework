import array
import contextlib
import hashlib
import io
import json
import os
import re
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CORPUS = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "inference")
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "inference"))

import compare  # noqa: E402
import golden  # noqa: E402
import models  # noqa: E402

LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"
LARGEST_CORPUS = 12_000_000


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def load(name):
    with open(os.path.join(CORPUS, *name.split("/")), encoding="utf-8") as file:
        return json.load(file)


class ModelsTests(unittest.TestCase):
    FILES = {"config.json": b"{}", "model.bin": b"weights"}

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = folder.name
        pins = {name: (len(data), sha256(data)) for name, data in self.FILES.items()}
        model = models.Model("tiny", "someone/tiny", "0" * 40, "sub/", "MIT", pins)
        self.sent = dict(self.FILES)
        self.urls = []
        for patch in (mock.patch.dict(models.SETS, {"tiny": [model]}), mock.patch.object(models, "download", self.download)):
            patch.start()
            self.addCleanup(patch.stop)

    def download(self, url, path, size):
        self.urls.append(url)
        with open(path, "wb") as file:
            file.write(self.sent[url.rsplit("/", 1)[1]])

    def fetch(self):
        error = io.StringIO()
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(error):
            return models.main(["fetch", "tiny", "--to", self.root]), error.getvalue()

    def files(self):
        folder = os.path.join(self.root, "tiny")
        return sorted(os.listdir(folder)) if os.path.isdir(folder) else []

    def test_fetches_pinned_files_once(self):
        self.assertEqual((0, ""), self.fetch())
        self.assertEqual(["config.json", "model.bin"], self.files())
        prefix = f"https://huggingface.co/someone/tiny/resolve/{'0' * 40}/sub/"
        self.assertEqual([prefix + "config.json", prefix + "model.bin"], self.urls)

        self.assertEqual((0, ""), self.fetch())
        self.assertEqual(2, len(self.urls))

    def test_refuses_a_wrong_hash_and_a_wrong_size(self):
        for data, message in ((b"weightz", "sha256"), (b"weights and more", "16 bytes")):
            with self.subTest(message):
                self.sent["model.bin"] = data
                code, error = self.fetch()
                self.assertEqual(1, code)
                self.assertIn(message, error)
                self.assertEqual(["config.json"], self.files())

    def test_refuses_a_changed_file_that_is_there(self):
        self.fetch()
        with open(os.path.join(self.root, "tiny", "model.bin"), "wb") as file:
            file.write(b"weightz")
        code, error = self.fetch()
        self.assertEqual(1, code)
        self.assertIn("sha256", error)

    def test_refuses_too_small_a_disk(self):
        with mock.patch.object(models.shutil, "disk_usage", return_value=mock.Mock(free=models.FREE_MARGIN)):
            code, error = self.fetch()
        self.assertEqual(1, code)
        self.assertIn("MiB free", error)
        self.assertEqual([], self.urls)

    def test_fetches_one_model_of_a_set(self):
        other = models.SETS["tiny"][0]._replace(folder="other")
        models.SETS["tiny"].append(other)
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            self.assertEqual(0, models.main(["fetch", "tiny", "--only", "other", "--to", self.root]))
            with self.assertRaises(SystemExit):
                models.main(["fetch", "tiny", "--only", "none", "--to", self.root])
        self.assertEqual(["other"], os.listdir(self.root))

    def test_every_model_is_pinned(self):
        for name, entries in models.SETS.items():
            for model in entries:
                self.assertRegex(model.revision, r"^[0-9a-f]{40}$", name)
                for size, digest in model.files.values():
                    self.assertGreater(size, 0)
                    self.assertRegex(digest, r"^[0-9a-f]{64}$")


class GoldenTests(unittest.TestCase):
    """The committed corpus, read without the packages that wrote it."""

    @classmethod
    def setUpClass(cls):
        cls.families = load("cases.json")["families"]

    def require_fetched(self):
        with open(os.path.join(CORPUS, *self.families["marian"]["expected"].split("/")), "rb") as file:
            if file.read(len(LFS_POINTER)) == LFS_POINTER:
                self.skipTest("conformance.inference is not fetched")

    def test_the_index_names_every_file(self):
        self.assertEqual(set(golden.FAMILIES), set(self.families))
        listed = [entry["path"] for family in self.families.values() for entry in family["files"]]
        found = []
        for parent, _, names in os.walk(os.path.join(CORPUS, "cases")):
            found += [os.path.relpath(os.path.join(parent, name), CORPUS).replace(os.sep, "/") for name in names]
        self.assertEqual(sorted(found), sorted(listed))
        self.assertLessEqual(sum(entry["bytes"] for family in self.families.values() for entry in family["files"]), LARGEST_CORPUS)

    def test_the_files_have_their_hashes(self):
        self.require_fetched()
        for family in self.families.values():
            for entry in family["files"]:
                with open(os.path.join(CORPUS, *entry["path"].split("/")), "rb") as file:
                    data = file.read()
                self.assertEqual((entry["bytes"], entry["sha256"]), (len(data), sha256(data)), entry["path"])

    def test_every_text_is_neutral(self):
        self.require_fetched()
        neutral = load("neutral.json")
        self.assertEqual(len(neutral["english"]), len(set(neutral["english"])))
        expected = load(self.families["marian"]["expected"])
        for model in expected["models"]:
            for form in model["forms"]:
                for case in form["searches"]:
                    rest = re.sub("(^| )⦃[^⦄]*⦄", "", case["text"]).strip()
                    for line in neutral["russian"]:
                        rest = rest.replace(line, "")
                    self.assertEqual("", rest.strip())

    def test_marian_covers_what_an_engine_can_do_wrong(self):
        self.require_fetched()
        family = self.families["marian"]
        expected = load(family["expected"])
        floats = array.array("f")
        with open(os.path.join(CORPUS, *family["floats"].split("/")), "rb") as file:
            floats.frombytes(file.read())
        if sys.byteorder == "big":
            floats.byteswap()

        def row(place, index):
            self.assertLess(index, place["rows"])
            start = place["offset"] // 4 + index * place["columns"]
            return floats[start : start + place["columns"]]

        self.assertEqual({"base", "markers"}, {model["id"] for model in expected["models"]})
        for model in expected["models"]:
            self.assertEqual(["float32", "int8"], [form["form"] for form in model["forms"]])
            for form in model["forms"]:
                searches = form["searches"]
                self.assertEqual({1, 4}, {case["beams"] for case in searches})
                self.assertEqual({"whole", "target"}, {case["vocabulary"] for case in searches})
                # Long texts hang on rounding in int8, so their searches may all be left out there.
                self.assertEqual({"trained", "unseen"}, {case["group"] for case in searches} - {"long"})
                self.assertTrue(form["form"] == "int8" or any(case["group"] == "long" for case in searches))
                ends = {case["hypotheses"][0]["ids"][-1] == model["end"] for case in searches}
                self.assertEqual({True, False}, ends)
                for case in searches:
                    scores = [hypothesis["score"] for hypothesis in case["hypotheses"]]
                    self.assertEqual((case["beams"], sorted(scores, reverse=True)), (len(scores), scores))
                    for hypothesis in case["hypotheses"]:
                        self.assertFalse({model["unknown"], model["pad"]} & set(hypothesis["ids"]))
                for case in form["logits"]:
                    place = case["logits"]
                    self.assertEqual((len(case["target"]) + 1, model["outputSize"]), (place["rows"], place["columns"]))

            first = model["forms"][0]["logits"][0]
            controls = model["forms"][0]["controls"]
            self.assertEqual(9, len({control["term"] for control in controls}))
            for control in controls:
                self.assertEqual(first["source"], control["source"])
                differences = []
                for index in range(control["logits"]["rows"]):
                    right, wrong = row(first["logits"], index), row(control["logits"], index)
                    differences.append(max(abs(a - b) for a, b in zip(right, wrong)) / max(map(abs, right)))
                self.assertGreater(max(differences), 10 * family["logitsTolerance"], control["term"])
        for control in expected["models"][1]["forms"][0]["padNotBanned"]:
            self.assertIn(expected["models"][1]["pad"], control["ids"])

    def test_encoders_cover_every_network_and_label(self):
        self.require_fetched()
        neutral = load("neutral.json")
        family = self.families["encoders"]
        models = {model["id"]: model for model in load(family["expected"])["models"]}
        self.assertEqual({"bert-words", "bert-texts", "xlm-roberta-words", "xlm-roberta-texts", "gector"}, set(models))
        corrector = models.pop("gector")
        for name, model in models.items():
            self.assertEqual(4, len({control["term"] for control in model["controls"]}))
            for case in model["cases"]:
                self.assertIn(case["text"], [*neutral["russian"], *neutral["english"], "Я."])
                rows = 1 if name.endswith("texts") else len(case["tokens"])
                place = case["logits"]
                self.assertEqual((rows, len(model["labels"])), (place["rows"], place["columns"]))

        # One case for each label that changes a word, and one without an error.
        self.assertEqual(len(corrector["labels"]) - 1, len(corrector["cases"]))
        for case in corrector["corrections"]:
            self.assertIn(case["corrected"], neutral["russian"])
        self.assertTrue(any(case["text"] == case["corrected"] for case in corrector["corrections"]))

    def test_embedders_cover_every_pooling_and_prompt(self):
        self.require_fetched()
        family = self.families["embedders"]
        models = {model["id"]: model for model in load(family["expected"])["models"]}
        encoders = {"bert-mean", "xlm-roberta-first", "xlm-roberta-last", "xlm-roberta-mean"}
        self.assertEqual(encoders | {"qwen3-last", "gemma3-mean", "gemma3-last"}, set(models))
        for name in ("qwen3-last", "gemma3-mean"):
            self.assertIn(f"cases/embedders/{name}.gguf", {file["path"] for file in family["files"]})
        for name, model in models.items():
            columns = 24 if name == "gemma3-mean" else 32
            self.assertEqual({"qwen3-last": 5, "gemma3-mean": 8}.get(name, 7), len({control["term"] for control in model["controls"]}))
            has_prompts = f"cases/embedders/{name}/config_sentence_transformers.json" in {file["path"] for file in family["files"]}
            inputs = {"query"} if name == "gemma3-last" else {"query", "document"} if has_prompts else set()
            self.assertEqual({None} | inputs, {case["input"] for case in model["cases"]})
            self.assertIn("", [case["text"] for case in model["cases"]])
            for case in model["cases"]:
                self.assertEqual((1, columns), (case["vector"]["rows"], case["vector"]["columns"]))
                self.assertLess(case["shortened"]["columns"], columns)

    def test_decoders_cover_every_network_in_both_files(self):
        self.require_fetched()
        family = self.families["decoders"]
        paths = {entry["path"] for entry in family["files"]}
        models = {model["id"]: model for model in load(family["expected"])["models"]}
        terms = {"qwen2": 4, "qwen3": 5, "hunyuan": 5, "gemma3": 11, "gemma3-wrapped": 11, "qwen3_5": 5, "qwen3_5-wrapped": 15}
        self.assertEqual({"llama", "llama3", "mistral"} | set(terms), set(models))
        for name, model in models.items():
            is_recurrent = name.startswith("qwen3_5")
            files = [] if name == "gemma3" else [".gguf", "-merged.gguf"] if is_recurrent else [".gguf"]
            for file in ("/config.json", "/model.safetensors", *files):
                self.assertIn(f"cases/decoders/{name}{file}", paths)
            found = {control["term"] for control in model["controls"]}
            self.assertEqual(terms.get(name, 3), len(found))
            self.assertIn("the order of the queries and the gate" if is_recurrent else "the pairs of the rotary positions", found)
            self.assertEqual([24, 13, 1] if is_recurrent else [40, 17, 1], [len(case["tokens"]) for case in model["cases"]])
            width, rows = (32, 6) if is_recurrent else (48, 9 if name.startswith("gemma3") else 5)
            for case in model["cases"]:
                shapes = [(place["rows"], place["columns"]) for place in [*case["hidden"], case["logits"]]]
                self.assertEqual([(len(case["tokens"]), width)] * rows + [(len(case["tokens"]), 96)], shapes)

    def test_other_package_versions_are_refused(self):
        with mock.patch.dict(golden.PACKAGES, {"marian": {"ctranslate2": "0.0.0"}}):
            with self.assertRaisesRegex(SystemExit, "ctranslate2==0.0.0"):
                golden.main(["marian"])


class CompareTests(unittest.TestCase):
    def run_it(self, *arguments):
        """The result, and each command with the variables that switch something off for it."""
        commands = []

        def run(command, env, **_):
            commands.append((command, sorted(name for name in env if name.startswith("GGML_VK_DISABLE_"))))
            best = {
                "promptTokens": 250,
                "promptTokensPerSecond": 90.0,
                "answerTokensPerSecond": 30.0,
                "tokensPerSecond": 70.0,
            }
            rounds = [best, {**best, "promptTokensPerSecond": 80.0}]
            own = {"device": "a card", "loadSeconds": 1, "tokens": 800, "rounds": rounds}
            result = own if command[1] == "bench" else [{"samples_ts": [99.0, 100.0]}]
            return mock.Mock(returncode=0, stdout=json.dumps(result).encode())

        output = io.StringIO()
        programs = ["--darklm", "darklm", "--llama-bench", "bin/llama-bench", "--rounds", "2"]
        with (
            mock.patch.object(sys, "argv", ["compare.py", *arguments, *programs]),
            mock.patch.dict(os.environ, clear=True),
            mock.patch.object(compare.subprocess, "run", run),
            contextlib.redirect_stdout(output),
        ):
            compare.main()
        return json.loads(output.getvalue()), commands

    def test_reading_on_a_card_is_compared_without_what_only_llama_uses(self):
        result, commands = self.run_it("read", "a.gguf", "text.txt", "--tokens", "256", "--gpu")
        numbers = [[each[key] for key in ("llama.cpp", "darklm", "ratio", "tokens")] for each in result["rounds"]]
        self.assertEqual([[100.0, 90.0, 0.9, 250]] * 2, numbers)
        self.assertEqual(0.9, result["worst"])
        theirs, switched_off = commands[0]
        self.assertIn("-ngl 99 -p 256 -n 0", " ".join(theirs))
        self.assertEqual(3, len(switched_off))
        self.assertIn("--require-gpu", commands[1][0])

    def test_writing_keeps_what_the_card_can_do_and_starts_with_nothing(self):
        result, commands = self.run_it("write", "a.gguf", "text.txt", "--threads", "4")
        self.assertEqual(0.3, result["worst"])
        self.assertIn("-dev none -t 4 -p 0 -n 64", " ".join(commands[0][0]))
        self.assertEqual([], commands[0][1])
        self.assertEqual(["--threads", "4", "--max-tokens", "64"], commands[1][0][-4:])

    def test_vectors_are_compared_with_another_file_one_text_at_a_time(self):
        result, commands = self.run_it("embed", "bge", "texts.json", "--reference", "b.gguf", "--tokens", "128")
        self.assertEqual([800, 800], [r["tokens"] for r in result["rounds"]])
        self.assertEqual(0.7, result["worst"])
        self.assertIn("-m b.gguf", " ".join(commands[0][0]))
        self.assertIn("-p 128 -n 0 -embd 1 -b 128 -ub 128", " ".join(commands[0][0]))

    def test_a_missing_option_is_named(self):
        error = io.StringIO()
        with contextlib.redirect_stderr(error), self.assertRaises(SystemExit):
            self.run_it("read", "a.gguf", "text.txt")
        self.assertIn("read needs --tokens", error.getvalue())


if __name__ == "__main__":
    unittest.main()
