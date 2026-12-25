#!/usr/bin/env python3
"""The published test data of the Remote module, under tests/assets/verification/remote-vectors.

  python3 tools/remote/vectors.py           download the pinned originals, check each against its SHA-256 and write
                                            the extracts
  python3 tools/remote/vectors.py --check   exit 1 naming each committed extract that differs from its recorded
                                            SHA-256; needs no network

The originals are files of public repositories, each source at one commit. There are two kinds of extracts. Those of
Project Wycheproof and of NIST's ACVP server hold the cases that the cryptography kernels are tested with: every case
of the parameter sets the kernels implement, one case per line, with the fields a test reads and hex in lower case. The
run prints how many cases of each original it took, and how many it left out and why. The others hold small files as
they are, one per line in base64: key files that PuTTYgen wrote, from SSH.NET, and signatures of security keys, from
OpenSSH.

To move a pin, change its commit and SHA-256 and the date in CHANGES, run the script, and record in EXTRACTS or
WHOLE_FILES the SHA-256 it names for each extract; it exits 1 until they are recorded.
"""

import argparse
import base64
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
SSH_NET = {
    "repository": "https://github.com/sshnet/SSH.NET",
    "commit": "395519167fa0f1a4cc17b0e9d35a92e50e07de24",
    "licence": "MIT",
}
# The commit of the tag V_10_6_P2. The files have no notice of their own, so the licence is the one that OpenSSH's
# LICENCE gives for what it does not name.
OPENSSH = {
    "repository": "https://github.com/openssh/openssh-portable",
    "commit": "d449e662b6b8b8cb20e852d8084c269af1c5e8f1",
    "licence": "BSD-2-Clause",
}
# The licences of the first two ask a changed file to say that it was changed, NIST's also when and how.
CHANGES = (
    "2026-12-22, by tools/remote/vectors.py: the cases of the parameter sets the module implements, each with the "
    "fields a test reads, some renamed, in lower-case hex"
)
UNCHANGED = "none: tools/remote/vectors.py holds each file whole, in base64"

X25519 = "testvectors_v1/x25519_test.json"
ED25519 = "testvectors_v1/ed25519_test.json"
CHACHA20_POLY1305 = "testvectors_v1/chacha20_poly1305_test.json"
MLKEM = "testvectors_v1/mlkem_768_test.json"
MLKEM_ENCAPSULATION = "testvectors_v1/mlkem_768_encaps_test.json"
MLKEM_KEY_GENERATION = "testvectors_v1/mlkem_768_keygen_seed_test.json"
MLKEM_EXPANDED = "testvectors_v1/mlkem_768_semi_expanded_decaps_test.json"
ACVP_KEY_GENERATION = "gen-val/json-files/ML-KEM-keyGen-FIPS203/internalProjection.json"
ACVP_ENCAPSULATION = "gen-val/json-files/ML-KEM-encapDecap-FIPS203/internalProjection.json"
PUTTY_KEYS = "test/Data/"
SECURITY_KEYS = "regress/unittests/sshsig/testdata/"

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
    PUTTY_KEYS + "Key.PuTTY2.Ed25519.Encrypted.12345.ppk": (
        SSH_NET,
        "d0cb7ff7a2aa06f8e026752c04e09aa7d36aae1ee4d4ec578525b4d4c7ff51a1",
    ),
    PUTTY_KEYS + "Key.PuTTY2.Ed25519.ppk": (
        SSH_NET,
        "b0074f31799883a58236dc224f0b00eb56f05e5804799e8430c9decc792a5617",
    ),
    PUTTY_KEYS + "Key.PuTTY2.RSA.Encrypted.12345.ppk": (
        SSH_NET,
        "125b07915a1b489046033c5a4c486fc87234a1bf77ca5601ff127f269c1850ec",
    ),
    PUTTY_KEYS + "Key.PuTTY2.RSA.ppk": (
        SSH_NET,
        "ffca38e05ddf759e29af3a43fd43b8e7328da8efb86649d1870f6deaa0df9513",
    ),
    PUTTY_KEYS + "Key.PuTTY3.ECDSA.Encrypted.Argon2id.12345.ppk": (
        SSH_NET,
        "0bca31604ef177634b27ce8e738a7b0fb913b49278f0042d4210c1ae69373ac5",
    ),
    PUTTY_KEYS + "Key.PuTTY3.ECDSA.LeadingZero.ppk": (
        SSH_NET,
        "707beaab02339384ffb78e717d229874461b31c7632b87132db7e206ac3dd1f0",
    ),
    PUTTY_KEYS + "Key.PuTTY3.ECDSA.ppk": (
        SSH_NET,
        "1449e7e95e9a54196f015f02a910b4f0ebcb061d637f370c3d6de07ef10384f7",
    ),
    PUTTY_KEYS + "Key.PuTTY3.Ed25519.Encrypted.Argon2d.12345.ppk": (
        SSH_NET,
        "16dcf7317580f32e1f2e7a17802ee165fe0bb041fe7e8d3e61ab3660daeb71ea",
    ),
    PUTTY_KEYS + "Key.PuTTY3.Ed25519.Encrypted.Argon2i.12345.ppk": (
        SSH_NET,
        "44ab7aa71c20a9317641a46506b6ee1a282b9bee0680d5d7e6da26f440036d0b",
    ),
    PUTTY_KEYS + "Key.PuTTY3.Ed25519.Encrypted.Argon2id.12345.ppk": (
        SSH_NET,
        "951418fc9fe5f17ef645477610679c7bcf3c8819173491423146ac6597fd8c8c",
    ),
    PUTTY_KEYS + "Key.PuTTY3.Ed25519.ppk": (
        SSH_NET,
        "97fdd3756379bd7b640587c0b7952710511e61f2ab40e34099e4dcecc2d10e77",
    ),
    PUTTY_KEYS + "Key.PuTTY3.RSA.Encrypted.Argon2id.12345.ppk": (
        SSH_NET,
        "8544961b697c2d40f93f2e8a64058c9f907b134a2248de05bd95b5bbe1b735e0",
    ),
    PUTTY_KEYS + "Key.PuTTY3.RSA.ppk": (
        SSH_NET,
        "6a4ff79774ee2702fca0e4f887653d8404f639ee003ad96b5e2a4a0385288391",
    ),
    SECURITY_KEYS + "ed25519_sk.pub": (OPENSSH, "fd23f56957d5f5c223dd626622d765f6cd772b07eb9820df20ed2d0c54846d68"),
    SECURITY_KEYS + "ed25519_sk.sig": (OPENSSH, "7493ac6f4492828783623d892ae4b25230b59a0b2e07d070a26357c2bd66ef59"),
    SECURITY_KEYS + "ecdsa_sk.pub": (OPENSSH, "4908d92f3b401e145f711c3de437ec6b502442acf2900ebc0844556bddf5ae3a"),
    SECURITY_KEYS + "ecdsa_sk.sig": (OPENSSH, "2d1314ac6fab8fa56b82414f72f819ee2db48d9d34aec4ddd263768df803229e"),
    SECURITY_KEYS + "signed-data": (OPENSSH, "3d69dd3e7115cb2f5e44836852a8a8dcf0c3642a15faee1b34bbf1bf9f9980f6"),
    SECURITY_KEYS + "namespace": (OPENSSH, "df08227309c92f2f3f030b423009e697445371283d89352a26d064d39fb73c36"),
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

# The extracts of cases: each one's SHA-256, with LF line ends as it is committed, and its arrays.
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

# The extracts of whole files: each one's SHA-256, as above, and its originals, which make the array "files" of name and
# content.
WHOLE_FILES = {
    "ppk.json": (
        "d7a07f1c2ccb1e0838dcf2476095038d347b046eb5a4c5d43cbad4f129026601",
        [path for path in ORIGINALS if path.startswith(PUTTY_KEYS)],
    ),
    "security-keys.json": (
        "1cbf4403e024f8c9b1ff29a21e3347d95e299226d267675dc7e9ed99c53c38cd",
        [path for path in ORIGINALS if path.startswith(SECURITY_KEYS)],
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
    """One original's bytes, downloaded into directory; raises VectorError when their SHA-256 is not the pinned one."""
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
    return data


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


def origin(paths, changes):
    """What an extract says of its originals."""
    source, _ = ORIGINALS[paths[0]]
    return {**source, "changes": changes, "files": [{"path": path, "sha256": ORIGINALS[path][1]} for path in paths]}


def origins():
    """The origin of each extract, by its name."""
    of_cases = {
        name: origin(list(dict.fromkeys(array.original for array in arrays)), CHANGES)
        for name, (_, arrays) in EXTRACTS.items()
    }
    return of_cases | {name: origin(paths, UNCHANGED) for name, (_, paths) in WHOLE_FILES.items()}


def render(members):
    """An extract's text, one case or file per line."""
    parts = []
    for name, value in members.items():
        if isinstance(value, list):
            lines = ",\n".join(json.dumps(item, separators=(",", ":")) for item in value)
            parts.append(f'"{name}": [\n{lines}\n]')
        else:
            parts.append(f'"{name}": {json.dumps(value, indent=2)}')
    return "{\n" + ",\n".join(parts) + "\n}\n"


def _take_cases(originals, extracts):
    """Adds the arrays of cases to extracts; returns the lines of the report."""
    parsed = {
        array.original: json.loads(originals[array.original]) for _, arrays in EXTRACTS.values() for array in arrays
    }
    taken = collections.Counter()
    left_out = collections.defaultdict(collections.Counter)
    for name, (_, arrays) in EXTRACTS.items():
        for array in arrays:
            cases = _cases(array, parsed[array.original], left_out[array.original])
            extracts[name][array.name] = cases
            taken[array.original] += len(cases)
    return [_report(path, original, taken[path], left_out[path]) for path, original in parsed.items()]


def _take_files(originals, extracts):
    """Adds the arrays of whole files to extracts; returns the lines of the report."""
    lines = []
    for name, (_, paths) in WHOLE_FILES.items():
        extracts[name]["files"] = [
            {"name": path.rsplit("/", 1)[-1], "content": base64.b64encode(originals[path]).decode("ascii")}
            for path in paths
        ]
        lines += [f"{path}: took all {len(originals[path])} bytes" for path in paths]
    return lines


def write():
    """Writes every extract, or raises VectorError and writes none."""
    with tempfile.TemporaryDirectory(prefix="remote-vectors-") as directory:
        originals = {path: _fetch(path, directory) for path in ORIGINALS}
    extracts = {name: {"origin": members} for name, members in origins().items()}
    lines = _take_cases(originals, extracts) + _take_files(originals, extracts)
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
    extracts = EXTRACTS | WHOLE_FILES
    for name, (recorded, _) in extracts.items():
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
        print(f"vectors.py: the {len(extracts)} extracts are the recorded ones")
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
