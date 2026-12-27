import base64
import contextlib
import hashlib
import http.client
import importlib.util
import io
import json
import os
import re
import shutil
import tempfile
import types
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "remote", "vectors.py")
VERIFICATION = os.path.join(ROOT, "tests", "assets", "verification")
COMMITTED = os.path.join(VERIFICATION, "remote-vectors")
HEX = re.compile(r"([0-9a-f]{2})*")

# The committed arrays: how many cases each holds, the fields of a case, and how many cases lack a field that their
# original lacks too.
ARRAYS = {
    ("x25519.json", "cases"): (518, "id result flags private public shared", {}),
    ("ed25519.json", "cases"): (210, "id result flags publicKey message signature", {}),
    ("chacha20-poly1305.json", "cases"): (325, "id result flags key iv aad message ciphertext tag", {}),
    ("mlkem768-wycheproof.json", "decapsulation"): (201, "id result flags seed ek c k", {"ek": 20}),
    ("mlkem768-wycheproof.json", "encapsulation"): (265, "id result flags ek m c k", {}),
    ("mlkem768-wycheproof.json", "keyGeneration"): (100, "id result flags seed ek dk", {"flags": 100}),
    ("mlkem768-wycheproof.json", "expandedDecapsulation"): (9, "id result flags dk c k", {"k": 6}),
    ("mlkem768-acvp.json", "keyGeneration"): (25, "id d z ek dk", {}),
    ("mlkem768-acvp.json", "encapsulation"): (25, "id ek m c k", {}),
    ("mlkem768-acvp.json", "decapsulation"): (10, "id dk c k", {}),
    ("mlkem768-acvp.json", "encapsulationKeyCheck"): (10, "id ek passed", {}),
    ("mlkem768-acvp.json", "decapsulationKeyCheck"): (10, "id dk passed", {}),
}

# The committed extracts of whole files, with the names in their array "files".
FILES = {
    "ppk.json": [
        "Key.PuTTY2.Ed25519.Encrypted.12345.ppk",
        "Key.PuTTY2.Ed25519.ppk",
        "Key.PuTTY2.RSA.Encrypted.12345.ppk",
        "Key.PuTTY2.RSA.ppk",
        "Key.PuTTY3.ECDSA.Encrypted.Argon2id.12345.ppk",
        "Key.PuTTY3.ECDSA.LeadingZero.ppk",
        "Key.PuTTY3.ECDSA.ppk",
        "Key.PuTTY3.Ed25519.Encrypted.Argon2d.12345.ppk",
        "Key.PuTTY3.Ed25519.Encrypted.Argon2i.12345.ppk",
        "Key.PuTTY3.Ed25519.Encrypted.Argon2id.12345.ppk",
        "Key.PuTTY3.Ed25519.ppk",
        "Key.PuTTY3.RSA.Encrypted.Argon2id.12345.ppk",
        "Key.PuTTY3.RSA.ppk",
    ],
    "security-keys.json": [
        "ed25519_sk.pub",
        "ed25519_sk.sig",
        "ecdsa_sk.pub",
        "ecdsa_sk.sig",
        "signed-data",
        "namespace",
    ],
}


def load_script():
    spec = importlib.util.spec_from_file_location("remote_vectors", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def test_of(number, result="valid", flags=(), **fields):
    return {"tcId": number, "comment": "a comment", "flags": list(flags), **fields, "result": result}


def group_of(kind, *tests, **fields):
    return {"type": kind, "source": {"name": "a source"}, **fields, "tests": list(tests)}


def acvp(number, parameter_set="ML-KEM-768", function=None, **fields):
    group = {"tgId": number, "testType": "AFT", "parameterSet": parameter_set}
    if function:
        group["function"] = function
    return {**group, "tests": [{"tcId": number, "deferred": False, "reason": "a reason", **fields}]}


def small_file(path):
    """The bytes of a whole file in small_originals, with what base64 has to carry: line ends, zeros and no line end."""
    return b"a\r\n\0\xff\n" + path.encode("ascii")


def small_originals(vectors):
    """What each pinned original holds here: cases with what the real files have beside the fields taken, or bytes."""
    key = {"type": "EDDSAPublicKey", "curve": "edwards25519", "keySize": 255}
    decapsulation = [
        test_of(1, seed="01", ek="02", c="03", K="04"),
        test_of(2, "invalid", ["Short"], seed="05", c="06", K=""),
    ]
    generation = test_of(1, seed="01", ek="02", dk="03")
    del generation["flags"]
    agreement = test_of(1, "acceptable", ["Twist"], public="02", private="01", shared="03")
    groups = {
        vectors.X25519: [group_of("XdhComp", agreement)],
        vectors.ED25519: [
            group_of("EddsaVerify", test_of(1, msg="", sig="b1"), publicKey={**key, "pk": "a1"}, publicKeyDer="30"),
            group_of("EddsaVerify", test_of(2, "invalid", msg="c2", sig=""), publicKey={**key, "pk": "a2"}),
        ],
        vectors.CHACHA20_POLY1305: [
            group_of("AeadTest", test_of(1, key="01", iv="02", aad="03", msg="04", ct="05", tag="06"), ivSize=96),
            group_of("AeadTest", test_of(2, "invalid", key="01", iv="", aad="", msg="", ct="", tag=""), ivSize=0),
        ],
        vectors.MLKEM: [group_of("MLKEMTest", *decapsulation, parameterSet="ML-KEM-768")],
        vectors.MLKEM_ENCAPSULATION: [
            group_of("MLKEMEncapsTest", test_of(7, m="01", ek="02", c="03", K="04"), parameterSet="ML-KEM-768")
        ],
        vectors.MLKEM_KEY_GENERATION: [group_of("MLKEMKeyGen", generation, parameterSet="ML-KEM-768")],
        vectors.MLKEM_EXPANDED: [
            group_of(
                "MLKEMDecapsValidationTest", test_of(1, dk="01", c="02", ek="03", K="04"), parameterSet="ML-KEM-768"
            )
        ],
        vectors.ACVP_KEY_GENERATION: [
            acvp(1, "ML-KEM-512", z="01", d="02", ek="03", dk="04"),
            acvp(2, z="A1", d="A2", ek="A3", dk="A4"),
            acvp(3, "ML-KEM-1024", z="01", d="02", ek="03", dk="04"),
        ],
        vectors.ACVP_ENCAPSULATION: [
            acvp(1, "ML-KEM-512", "encapsulation", ek="01", dk="02", c="03", k="04", m="05"),
            acvp(2, function="encapsulation", ek="B1", dk="B2", c="B3", k="B4", m="B5"),
            acvp(3, function="decapsulation", testPassed=False, ek="C1", dk="C2", c="C3", k="C4"),
            acvp(4, function="decapsulationKeyCheck", testPassed=False, ek="D1", dk="D2"),
            acvp(5, function="encapsulationKeyCheck", testPassed=True, ek="E1", dk="E2"),
        ],
    }
    whole = [path for _, paths in vectors.WHOLE_FILES.values() for path in paths]
    return {path: {"testGroups": value} for path, value in groups.items()} | {path: small_file(path) for path in whole}


SMALL_EXTRACTS = {
    "x25519.json": {
        "cases": [
            {"id": 1, "result": "acceptable", "flags": ["Twist"], "private": "01", "public": "02", "shared": "03"},
        ]
    },
    "ed25519.json": {
        "cases": [
            {"id": 1, "result": "valid", "flags": [], "publicKey": "a1", "message": "", "signature": "b1"},
            {"id": 2, "result": "invalid", "flags": [], "publicKey": "a2", "message": "c2", "signature": ""},
        ]
    },
    "chacha20-poly1305.json": {
        "cases": [
            {
                "id": 1, "result": "valid", "flags": [],
                "key": "01", "iv": "02", "aad": "03", "message": "04", "ciphertext": "05", "tag": "06",
            },
            {
                "id": 2, "result": "invalid", "flags": [],
                "key": "01", "iv": "", "aad": "", "message": "", "ciphertext": "", "tag": "",
            },
        ]
    },
    "mlkem768-wycheproof.json": {
        "decapsulation": [
            {"id": 1, "result": "valid", "flags": [], "seed": "01", "ek": "02", "c": "03", "k": "04"},
            {"id": 2, "result": "invalid", "flags": ["Short"], "seed": "05", "c": "06", "k": ""},
        ],
        "encapsulation": [{"id": 7, "result": "valid", "flags": [], "ek": "02", "m": "01", "c": "03", "k": "04"}],
        "keyGeneration": [{"id": 1, "result": "valid", "seed": "01", "ek": "02", "dk": "03"}],
        "expandedDecapsulation": [{"id": 1, "result": "valid", "flags": [], "dk": "01", "c": "02", "k": "04"}],
    },
    "mlkem768-acvp.json": {
        "keyGeneration": [{"id": 2, "d": "a2", "z": "a1", "ek": "a3", "dk": "a4"}],
        "encapsulation": [{"id": 2, "ek": "b1", "m": "b5", "c": "b3", "k": "b4"}],
        "decapsulation": [{"id": 3, "dk": "c2", "c": "c3", "k": "c4"}],
        "encapsulationKeyCheck": [{"id": 5, "ek": "e1", "passed": True}],
        "decapsulationKeyCheck": [{"id": 4, "dk": "d2", "passed": False}],
    },
}


class VectorsTest(unittest.TestCase):
    def setUp(self):
        self.vectors = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)
        self.vectors.VECTORS = os.path.join(self.directory, "remote-vectors")
        self.vectors.download = self.no_download
        self.vectors.pause = lambda seconds: None

    def no_download(self, url, file, seconds):
        raise AssertionError(f"downloaded {url}")

    def main(self, *arguments):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = self.vectors.main(list(arguments))
        return code, output.getvalue()

    def written(self):
        return sorted(os.listdir(self.vectors.VECTORS)) if os.path.isdir(self.vectors.VECTORS) else []


class WriteTests(VectorsTest):
    def setUp(self):
        super().setUp()
        self.originals = small_originals(self.vectors)
        self.failures = []
        self.downloads = []
        self.vectors.download = self.fake_download

    def fake_download(self, url, file, seconds):
        self.downloads.append(url)
        if self.failures:
            raise self.failures.pop()
        path = next(path for path in self.originals if url.endswith("/" + path))
        source, _ = self.vectors.ORIGINALS[path]
        repository = source["repository"].replace("https://github.com/", "https://raw.githubusercontent.com/")
        self.assertEqual(f"{repository}/{source['commit']}/{path}", url)
        with open(file, "wb") as f:
            f.write(self.bytes_of(path))

    def bytes_of(self, path):
        original = self.originals[path]
        return original if isinstance(original, bytes) else json.dumps(original).encode("utf-8")

    def pin(self):
        for path in self.originals:
            source, _ = self.vectors.ORIGINALS[path]
            self.vectors.ORIGINALS[path] = (source, hashlib.sha256(self.bytes_of(path)).hexdigest())

    def record(self):
        for extracts in (self.vectors.EXTRACTS, self.vectors.WHOLE_FILES):
            for name, (_, content) in extracts.items():
                with open(os.path.join(self.vectors.VECTORS, name), "rb") as f:
                    extracts[name] = (hashlib.sha256(f.read()).hexdigest(), content)

    def assert_refused(self, *messages):
        code, output = self.main()
        self.assertEqual(1, code, output)
        for message in messages:
            self.assertIn(message, output)
        self.assertEqual([], self.written())

    def test_the_extracts_hold_every_case_with_the_fields_of_the_contract(self):
        self.pin()
        self.main()
        self.assertEqual(sorted([*SMALL_EXTRACTS, *FILES]), self.written())
        for name, arrays in SMALL_EXTRACTS.items():
            text = read(os.path.join(self.vectors.VECTORS, name))
            extract = json.loads(text)
            self.assertEqual(self.vectors.origins()[name], extract.pop("origin"), name)
            self.assertEqual(arrays, extract, name)
            lines = sum(line.startswith('{"id":') for line in text.splitlines())
            self.assertEqual(sum(len(cases) for cases in arrays.values()), lines, f"{name}: one case per line")

    def test_an_extract_of_whole_files_holds_every_byte_of_each(self):
        self.pin()
        self.main()
        for name, (_, paths) in self.vectors.WHOLE_FILES.items():
            text = read(os.path.join(self.vectors.VECTORS, name))
            extract = json.loads(text)
            self.assertEqual(self.vectors.origins()[name], extract.pop("origin"), name)
            self.assertEqual(["files"], list(extract), name)
            files = [(file["name"], base64.b64decode(file["content"], validate=True)) for file in extract["files"]]
            self.assertEqual([(os.path.basename(path), small_file(path)) for path in paths], files, name)
            lines = sum(line.startswith('{"name":') for line in text.splitlines())
            self.assertEqual(len(paths), lines, f"{name}: one file per line")

    def test_the_run_prints_what_it_took_of_each_original_and_what_it_left_out(self):
        self.pin()
        _, output = self.main()
        lines = output.splitlines()
        left_out = "left out other parameter sets"
        self.assertIn(f"{self.vectors.X25519}: took 1 of 1 cases", lines)
        self.assertIn(
            f"{self.vectors.ACVP_KEY_GENERATION}: took 1 of 3 cases; {left_out}: 1 of ML-KEM-1024, 1 of ML-KEM-512", lines
        )
        self.assertIn(f"{self.vectors.ACVP_ENCAPSULATION}: took 4 of 5 cases; {left_out}: 1 of ML-KEM-512", lines)
        namespace = self.vectors.SECURITY_KEYS + "namespace"
        self.assertIn(f"{namespace}: took all {len(small_file(namespace))} bytes", lines)
        for path in self.vectors.ORIGINALS:
            self.assertEqual(1, sum(line.startswith(f"{path}: took ") for line in lines), path)

    def test_an_original_with_another_hash_writes_nothing(self):
        self.pin()
        path = self.vectors.MLKEM_EXPANDED
        self.originals[path]["testGroups"][0]["tests"][0]["K"] = "05"
        self.assert_refused(path, "SHA-256", self.vectors.ORIGINALS[path][1])

    def test_a_whole_file_with_another_hash_writes_nothing(self):
        self.pin()
        path = self.vectors.PUTTY_KEYS + "Key.PuTTY3.RSA.ppk"
        self.originals[path] += b"\n"
        self.assert_refused(path, "SHA-256", self.vectors.ORIGINALS[path][1])

    def test_a_download_is_tried_three_times(self):
        self.pin()
        for error in (OSError("connection reset"), http.client.IncompleteRead(b"")):
            with self.subTest(error=error):
                self.downloads.clear()
                self.failures = [error] * 3
                self.assert_refused(self.vectors.X25519, "failed 3 times", str(error))
                self.assertEqual(3, len(self.downloads))
        self.failures = [OSError("connection reset")] * 2
        self.main()
        self.assertEqual(sorted([*SMALL_EXTRACTS, *FILES]), self.written())

    def test_a_group_of_an_unknown_kind_writes_nothing(self):
        for path, group in (
            (self.vectors.X25519, group_of("XdhPemComp", test_of(9, private="01", public="02", shared="03"))),
            (self.vectors.ACVP_ENCAPSULATION, acvp(9, function="reencapsulation", dk="01", c="02", k="03")),
        ):
            with self.subTest(path=path):
                self.originals = small_originals(self.vectors)
                self.originals[path]["testGroups"].append(group)
                self.pin()
                self.assert_refused(path, "cases are of a kind that no array takes")

    def test_a_field_that_no_case_has_writes_nothing(self):
        for group in self.originals[self.vectors.ACVP_ENCAPSULATION]["testGroups"]:
            for test in group["tests"]:
                if "testPassed" in test:
                    test["passed"] = test.pop("testPassed")
        self.pin()
        self.assert_refused(self.vectors.ACVP_ENCAPSULATION, "encapsulationKeyCheck", "testPassed")

    def test_the_run_exits_1_until_the_extracts_hashes_are_recorded(self):
        self.pin()
        code, output = self.main()
        self.assertEqual(1, code)
        self.record()
        for name, (recorded, _) in (self.vectors.EXTRACTS | self.vectors.WHOLE_FILES).items():
            self.assertIn(f"{name}: its SHA-256 is {recorded}, not the recorded ", output)
        code, output = self.main()
        self.assertEqual(0, code, output)


class DownloadTests(unittest.TestCase):
    def setUp(self):
        self.vectors = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)
        self.file = os.path.join(self.directory, "original")
        self.now = 1000.0
        self.vectors.time = types.SimpleNamespace(monotonic=lambda: self.now)

    def download(self, parts, seconds_per_part):
        """Downloads parts under a limit of 60 seconds from a server that takes seconds_per_part for each."""
        remaining = iter(parts)

        def read_part(size):
            self.now += seconds_per_part
            return next(remaining, b"")

        response = mock.MagicMock()
        response.__enter__.return_value = response
        response.read.side_effect = read_part
        with mock.patch.object(self.vectors.urllib.request, "urlopen", return_value=response) as urlopen:
            try:
                self.vectors.download("https://example.test/file", self.file, 60)
            finally:
                self.assertEqual(60, urlopen.call_args.kwargs["timeout"])

    def test_the_file_holds_every_byte(self):
        self.download([b"one ", b"two ", b"three"], 1)
        self.assertEqual("one two three", read(self.file))

    def test_a_server_that_trickles_is_given_up_at_the_limit(self):
        with self.assertRaises(TimeoutError):
            self.download([b"."] * 100, 7)
        self.assertLessEqual(self.now, 1000 + 60 + 7)


class CheckTests(VectorsTest):
    def setUp(self):
        super().setUp()
        shutil.copytree(COMMITTED, self.vectors.VECTORS)

    def change(self, name, change):
        path = os.path.join(self.vectors.VECTORS, name)
        with open(path, "rb") as f:
            data = f.read()
        with open(path, "wb") as f:
            f.write(change(data))

    def test_the_committed_extracts_are_the_recorded_ones(self):
        code, output = self.main("--check")
        self.assertEqual(0, code, output)

    def test_it_names_the_extracts_that_differ_and_are_missing(self):
        self.change("ed25519.json", lambda data: data.replace(b'"result":"invalid"', b'"result":"valid"', 1))
        self.change("ppk.json", lambda data: data.replace(b'"name":"Key', b'"name":"key', 1))
        os.remove(os.path.join(self.vectors.VECTORS, "mlkem768-acvp.json"))
        os.remove(os.path.join(self.vectors.VECTORS, "security-keys.json"))
        code, output = self.main("--check")
        self.assertEqual(1, code)
        problems = [line.split(":")[1].strip() for line in output.splitlines()]
        self.assertEqual(["ed25519.json", "mlkem768-acvp.json", "ppk.json", "security-keys.json"], problems, output)

    def test_a_checkout_with_crlf_line_ends_passes(self):
        for name in self.vectors.EXTRACTS | self.vectors.WHOLE_FILES:
            self.change(name, lambda data: data.replace(b"\n", b"\r\n"))
        code, output = self.main("--check")
        self.assertEqual(0, code, output)


class CommittedTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.vectors = load_script()
        names = sorted(name for name in os.listdir(COMMITTED) if name.endswith(".json"))
        cls.extracts = {name: json.loads(read(os.path.join(COMMITTED, name))) for name in names}

    def test_every_array_holds_its_cases_with_the_fields_of_the_contract(self):
        arrays = {(name, array) for name, extract in self.extracts.items() for array in extract if array != "origin"}
        self.assertEqual(set(ARRAYS) | {(name, "files") for name in FILES}, arrays)
        for (name, array), (count, fields, absent) in ARRAYS.items():
            cases = self.extracts[name][array]
            with self.subTest(extract=name, array=array):
                self.assertEqual(count, len(cases))
                self.assertEqual(count, len({case["id"] for case in cases}))
                self.assertEqual(set(), {field for case in cases for field in case} - set(fields.split()))
                lacking = {field: sum(field not in case for case in cases) for field in fields.split()}
                self.assertEqual(absent, {field: number for field, number in lacking.items() if number})

    def test_every_value_is_lower_case_hex(self):
        for name, array in ARRAYS:
            for case in self.extracts[name][array]:
                for field, value in case.items():
                    if field == "result":
                        self.assertIn(value, ("valid", "acceptable", "invalid"))
                    elif field not in ("id", "flags", "passed"):
                        self.assertIsNotNone(HEX.fullmatch(value), f"{name} {array} {case['id']} {field}")

    def test_every_whole_file_has_the_sha_256_of_its_original(self):
        for name, names in FILES.items():
            extract = self.extracts[name]
            self.assertEqual(names, [file["name"] for file in extract["files"]])
            self.assertEqual(names, [os.path.basename(original["path"]) for original in extract["origin"]["files"]])
            for file, original in zip(extract["files"], extract["origin"]["files"], strict=True):
                self.assertEqual({"name", "content"}, set(file))
                content = base64.b64decode(file["content"], validate=True)
                self.assertEqual(original["sha256"], hashlib.sha256(content).hexdigest(), original["path"])

    def test_every_extract_names_the_pins_of_the_script(self):
        origins = self.vectors.origins()
        self.assertEqual(set(self.extracts), set(origins))
        for name, origin in origins.items():
            self.assertEqual(origin, self.extracts[name]["origin"], name)

    def test_the_folder_is_registered_and_its_document_counts_the_cases(self):
        register = json.loads(read(os.path.join(VERIFICATION, "register.json")))
        entry = next(asset for asset in register["assets"] if asset["id"] == "verification.remote-vectors")
        self.assertEqual(
            ("golden", "remote-vectors/**", "git", "commit"),
            (entry["kind"], entry["pathGlob"], entry["storage"], entry["gate"]),
        )
        for source in (self.vectors.WYCHEPROOF, self.vectors.ACVP, self.vectors.SSH_NET, self.vectors.OPENSSH):
            self.assertIn(source["commit"], entry["provenance"])
        document = read(os.path.join(VERIFICATION, entry["owningDoc"]))
        counts = {key: count for key, (count, _, _) in ARRAYS.items()}
        counts |= {(name, "files"): len(names) for name, names in FILES.items()}
        for (name, array), count in counts.items():
            self.assertRegex(document, rf"(?m)^\| `{re.escape(name)}` \| `{array}` \| {count} \| ")

    def test_the_notices_name_every_source_and_the_licences_are_beside_the_extracts(self):
        notices = read(os.path.join(ROOT, "THIRD-PARTY-NOTICES.md"))
        folder = "tests/assets/verification/remote-vectors/licences"
        licences = {
            "apache-2.0.txt": "Version 2.0, January 2004",
            "ssh-net.txt": "Copyright (c) Renci, Oleg Kapeljushnik, Gert Driesen and contributors",
            "openssh.txt": "Redistributions in binary form must reproduce the above copyright",
        }
        sources = (self.vectors.WYCHEPROOF, self.vectors.ACVP, self.vectors.SSH_NET, self.vectors.OPENSSH)
        expected = [
            *(source[key] for source in sources for key in ("repository", "commit")),
            "NIST-developed software is provided by NIST as a public service.",
            *(f"`{folder}/{licence}`" for licence in licences),
        ]
        self.assertEqual([], [text for text in expected if text not in notices])
        for licence, text in licences.items():
            self.assertIn(text, read(os.path.join(ROOT, folder, licence)))


if __name__ == "__main__":
    unittest.main()
