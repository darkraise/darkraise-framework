#!/usr/bin/env python3
"""The test vectors of the Remote module's cryptography kernels, under tests/assets/verification/remote-vectors.

  python3 tools/remote/vectors.py           download the pinned originals, check each against its SHA-256 and write
                                            the extracts
  python3 tools/remote/vectors.py --check   exit 1 naming each committed extract that differs from its recorded
                                            SHA-256; needs no network

The originals are files of Project Wycheproof and of NIST's ACVP server, each source at one commit. An extract keeps
every case of the parameter sets the kernels implement, one case per line, with the fields a test reads and hex in
lower case. The run prints how many cases of each original it took, and how many it left out and why.

To move a pin, change its commit and SHA-256 and the date in CHANGES, run the script, and record in EXTRACTS the
SHA-256 it names for each extract; it exits 1 until they are recorded.
"""

import argparse
import collections
import hashlib
import http.client
import json
import os
import sys
import tempfile
import time
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
VECTORS = os.path.join(ROOT, "tests", "assets", "verification", "remote-vectors")
DOWNLOAD_TRIES = 3
DOWNLOAD_SECONDS = 60
PARAMETER_SET = "ML-KEM-768"

WYCHEPROOF = {
    "repository": "https://github.com/C2SP/wycheproof",
    "commit": "cb2308fa39a7451e03405ef4796d62dc9924d82d",
    "licence": "Apache-2.0",
}
ACVP = {
    "repository": "https://github.com/usnistgov/ACVP-Server",
    "commit": "c719d09ba78c58c8a2083f0967c23fafb2e088bc",
    "licence": "NIST-Software",
}
# Both licences ask a changed file to say that it was changed, NIST's also when and how.
CHANGES = (
    "2026-12-22, by tools/remote/vectors.py: the cases of the parameter sets the module implements, each with the "
    "fields a test reads, some renamed, in lower-case hex"
)

X25519 = "testvectors_v1/x25519_test.json"
ED25519 = "testvectors_v1/ed25519_test.json"
CHACHA20_POLY1305 = "testvectors_v1/chacha20_poly1305_test.json"
MLKEM = "testvectors_v1/mlkem_768_test.json"
MLKEM_ENCAPSULATION = "testvectors_v1/mlkem_768_encaps_test.json"
MLKEM_KEY_GENERATION = "testvectors_v1/mlkem_768_keygen_seed_test.json"
MLKEM_EXPANDED = "testvectors_v1/mlkem_768_semi_expanded_decaps_test.json"
ACVP_KEY_GENERATION = "gen-val/json-files/ML-KEM-keyGen-FIPS203/internalProjection.json"
ACVP_ENCAPSULATION = "gen-val/json-files/ML-KEM-encapDecap-FIPS203/internalProjection.json"

# Each original's source and SHA-256.
ORIGINALS = {
    X25519: (WYCHEPROOF, "35c3f5231cf25cc640b524d403461deee9e49441d5d915a3a25b2c8ff5adbe7d"),
    ED25519: (WYCHEPROOF, "ea80ffebac085e21cb9d3e903e7fa2b448d96702da5b31f061d0b83b430b74b3"),
    CHACHA20_POLY1305: (WYCHEPROOF, "fe61d25f90e1bde4461d00eafe61049e5f29bd999f36b766df9cda90906ad53d"),
    MLKEM: (WYCHEPROOF, "c59c067ae794c343df575dd90f6f7458f51881b11a22d6e9d8677c8d9ee21e90"),
    MLKEM_ENCAPSULATION: (WYCHEPROOF, "9d4381f94c40853bba430245b94968b7390d9175aacd9f1ae4e250a71c78b713"),
    MLKEM_KEY_GENERATION: (WYCHEPROOF, "fde5abe284396f4cb3c4610b90d680f0b57782e94c3365c97aee59e24881ebe4"),
    MLKEM_EXPANDED: (WYCHEPROOF, "e4438ab7d4dd7b6ace7165e45aeed4403082f981f86300c8369f69d3d071060a"),
    ACVP_KEY_GENERATION: (ACVP, "1708c2d54d17a53577cd56694c002ef7a6687baaf05d567a077fee770a56d713"),
    ACVP_ENCAPSULATION: (ACVP, "42d4cf0816c9998fd43259ffd28773944be096a94dff2140346fa3f6de75f055"),
}

# An array of an extract: its original, the kind of groups it takes from it (Wycheproof's type, ACVP's function, None
# where the groups name neither) and the fields of a case, as the original names them.
Array = collections.namedtuple("Array", "name original kind fields")

# The fields an extract names otherwise than its original does.
RENAMED = {
    "pk": "publicKey",
    "msg": "message",
    "sig": "signature",
    "ct": "ciphertext",
    "K": "k",
    "testPassed": "passed",
}

# Each extract's SHA-256, with LF line ends as it is committed, and its arrays.
EXTRACTS = {
    "x25519.json": (
        "d22d414334ba8903caa4169ac66fcc295713c818da7bc8254d12ac1fde323a23",
        [Array("cases", X25519, "XdhComp", ("private", "public", "shared"))],
    ),
    "ed25519.json": (
        "68f687280a7cefe0003eec203af389c062ced9b4cbdec4c85ff906ce40a3dfe4",
        [Array("cases", ED25519, "EddsaVerify", ("pk", "msg", "sig"))],
    ),
    "chacha20-poly1305.json": (
        "90ac5ac104c4a83462b26fdfbc2182ea1467e18167841cf4af0a9e7fe36ec7ed",
        [Array("cases", CHACHA20_POLY1305, "AeadTest", ("key", "iv", "aad", "msg", "ct", "tag"))],
    ),
    "mlkem768-wycheproof.json": (
        "f30a3ec9219f980bcafca2303b95beba2feea53ec6d1b595cc1f33c31e51e0c8",
        [
            Array("decapsulation", MLKEM, "MLKEMTest", ("seed", "ek", "c", "K")),
            Array("encapsulation", MLKEM_ENCAPSULATION, "MLKEMEncapsTest", ("ek", "m", "c", "K")),
            Array("keyGeneration", MLKEM_KEY_GENERATION, "MLKEMKeyGen", ("seed", "ek", "dk")),
            Array("expandedDecapsulation", MLKEM_EXPANDED, "MLKEMDecapsValidationTest", ("dk", "c", "K")),
        ],
    ),
    "mlkem768-acvp.json": (
        "4e1bcb6ea3ae55b39676ef9f2a2d183e0a2d37a1820db76c675e1ce793148e9a",
        [
            Array("keyGeneration", ACVP_KEY_GENERATION, None, ("d", "z", "ek", "dk")),
            Array("encapsulation", ACVP_ENCAPSULATION, "encapsulation", ("ek", "m", "c", "k")),
            Array("decapsulation", ACVP_ENCAPSULATION, "decapsulation", ("dk", "c", "k")),
            Array("encapsulationKeyCheck", ACVP_ENCAPSULATION, "encapsulationKeyCheck", ("ek", "testPassed")),
            Array("decapsulationKeyCheck", ACVP_ENCAPSULATION, "decapsulationKeyCheck", ("dk", "testPassed")),
        ],
    ),
}


class VectorError(Exception):
    pass


def download(url, file, seconds):
    """Writes the bytes at url to file, all of them within seconds; tests replace it."""
    # The timeout of urlopen bounds one read, so a server that trickles would never reach it.
    deadline = time.monotonic() + seconds
    with urllib.request.urlopen(url, timeout=seconds) as response, open(file, "wb") as f:
        while part := response.read(64 * 1024):
            f.write(part)
            if time.monotonic() > deadline:
                raise TimeoutError(f"still downloading after {seconds} s")


def pause(seconds):
    time.sleep(seconds)


def _sha256(data):
    return hashlib.sha256(data).hexdigest()


def _fetch(path, directory):
    """One original's JSON, downloaded into directory; raises VectorError when its SHA-256 is not the pinned one."""
    source, pinned = ORIGINALS[path]
    repository = source["repository"].replace("//github.com/", "//raw.githubusercontent.com/")
    file = os.path.join(directory, path.replace("/", "-"))
    for attempt in range(1, DOWNLOAD_TRIES + 1):
        try:
            download(f"{repository}/{source['commit']}/{path}", file, DOWNLOAD_SECONDS)
            break
        except (OSError, http.client.HTTPException) as error:
            if attempt == DOWNLOAD_TRIES:
                raise VectorError(f"{path}: the download failed {DOWNLOAD_TRIES} times: {error}") from error
            pause(2 * attempt)
    with open(file, "rb") as f:
        data = f.read()
    actual = _sha256(data)
    if actual != pinned:
        raise VectorError(f"{path}: the download's SHA-256 is {actual}, not the pinned {pinned}")
    return json.loads(data)


def _case(group, test, fields):
    """One case; a field the original's test lacks is left out."""
    case = {"id": test["tcId"]}
    for field in ("result", "flags"):
        if field in test:
            case[field] = test[field]
    # Wycheproof's EdDSA file gives the public key once per group.
    values = {**group.get("publicKey", {}), **test}
    for field in fields:
        if field in values:
            value = values[field]
            case[RENAMED.get(field, field)] = value if isinstance(value, bool) else bytes.fromhex(value).hex()
    return case


def _cases(array, original, left_out):
    """The cases of one array; adds those of other parameter sets to left_out."""
    cases = []
    for group in original["testGroups"]:
        if group.get("type", group.get("function")) != array.kind:
            continue
        # A group without a parameter set is of an algorithm that has none.
        parameter_set = group.get("parameterSet", PARAMETER_SET)
        if parameter_set == PARAMETER_SET:
            cases.extend(_case(group, test, array.fields) for test in group["tests"])
        else:
            left_out[parameter_set] += len(group["tests"])
    for field in array.fields:
        # Leaving a field out is right for one case; an original that renamed it would lose it in every one.
        if not any(RENAMED.get(field, field) in case for case in cases):
            raise VectorError(f"{array.original}: no case of {array.name} has the field {field}")
    return cases


def _report(path, original, taken, left_out):
    total = sum(len(group["tests"]) for group in original["testGroups"])
    unknown = total - taken - left_out.total()
    if unknown:
        raise VectorError(f"{path}: {unknown} of its {total} cases are of a kind that no array takes")
    line = f"{path}: took {taken} of {total} cases"
    if left_out:
        sets = ", ".join(f"{count} of {name}" for name, count in sorted(left_out.items()))
        line += f"; left out other parameter sets: {sets}"
    return line


def origin(arrays):
    """What an extract says of its originals."""
    paths = list(dict.fromkeys(array.original for array in arrays))
    source, _ = ORIGINALS[paths[0]]
    return {**source, "changes": CHANGES, "files": [{"path": path, "sha256": ORIGINALS[path][1]} for path in paths]}


def render(members):
    """An extract's text, one case per line."""
    parts = []
    for name, value in members.items():
        if isinstance(value, list):
            lines = ",\n".join(json.dumps(case, separators=(",", ":")) for case in value)
            parts.append(f'"{name}": [\n{lines}\n]')
        else:
            parts.append(f'"{name}": {json.dumps(value, indent=2)}')
    return "{\n" + ",\n".join(parts) + "\n}\n"


def write():
    """Writes every extract, or raises VectorError and writes none."""
    with tempfile.TemporaryDirectory(prefix="remote-vectors-") as directory:
        originals = {path: _fetch(path, directory) for path in ORIGINALS}
    taken = collections.Counter()
    left_out = collections.defaultdict(collections.Counter)
    extracts = {}
    for name, (_, arrays) in EXTRACTS.items():
        extracts[name] = {"origin": origin(arrays)}
        for array in arrays:
            cases = _cases(array, originals[array.original], left_out[array.original])
            extracts[name][array.name] = cases
            taken[array.original] += len(cases)
    lines = [_report(path, original, taken[path], left_out[path]) for path, original in originals.items()]
    print("\n".join(lines))
    os.makedirs(VECTORS, exist_ok=True)
    for name, members in extracts.items():
        data = render(members).encode("utf-8")
        with open(os.path.join(VECTORS, name), "wb") as f:
            f.write(data)
        print(f"wrote {name}, {len(data)} bytes")


def check():
    """The exit code: 1 when an extract is missing or is not the one recorded."""
    problems = []
    for name, (recorded, _) in EXTRACTS.items():
        try:
            with open(os.path.join(VECTORS, name), "rb") as f:
                # A checkout may have written CRLF line ends.
                actual = _sha256(f.read().replace(b"\r\n", b"\n"))
        except FileNotFoundError:
            problems.append(f"{name}: missing")
            continue
        if actual != recorded:
            problems.append(f"{name}: its SHA-256 is {actual}, not the recorded {recorded}")
    for problem in problems:
        print(f"vectors.py: {problem}", file=sys.stderr)
    if not problems:
        print(f"vectors.py: the {len(EXTRACTS)} extracts are the recorded ones")
    return 1 if problems else 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="only compare the extracts with their recorded SHA-256")
    options = parser.parse_args(argv)
    if not options.check:
        try:
            write()
        except VectorError as error:
            print(f"vectors.py: {error}", file=sys.stderr)
            return 1
    return check()


if __name__ == "__main__":
    sys.exit(main())
