#!/usr/bin/env python3
"""Tests of verdicts.py: each builds two attempt directories, the Windows files and secret-rows.tsv.

Run: python spikes/remote-crypto/tools/test_verdicts.py
"""
import io
import json
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import verdicts  # noqa: E402

HEADER = "function\tcompiler\tos\tform\n"
FIELD51_ROW = "Field51:Mul\tjit\tlinux\tBigMul\n"
FIELD26_ROW = "Field26:Mul\taot\twindows\tBigMul\n"
VECTORS_OK = "x25519-51: 5 ok\nx25519-26: 5 ok\nmlkem768-keygen: 25 ok\nvectors: ok\n"

# Per candidate: keygen and agree. With sign 100 and verify 200, candidate 51 sums to 400 and candidate 26 to 500.
EXCHANGE = {"51": (50, 50), "26": (100, 100)}


def cost(exchange=None, verify=200):
    exchange = exchange or EXCHANGE
    ops = [("ed25519.sign", 100), ("ed25519.verify", verify)]
    for candidate, (keygen, agree) in exchange.items():
        ops += [(f"x25519-{candidate}.keygen", keygen), (f"x25519-{candidate}.agree", agree)]
    return {"ops": [{"op": name, "medianMicros": micros, "minMicros": micros, "maxMicros": micros} for name, micros in ops]}


def throughput(**combos):
    """`scalar_26=(seal, open)` is the combination scalar+26."""
    rows = [{"combo": name.replace("_", "+"), "sealMiBs": seal, "openMiBs": opened} for name, (seal, opened) in combos.items()]
    return {"rows": rows + [{"combo": "platform", "sealMiBs": 9999, "openMiBs": 9999}]}


def attempt(**changes):
    files = {
        "reference.json": {
            "sshMs": {"median": 2},
            "sftpDownloadMiBs": {"median": 100},
            "sftpUploadMiBs": {"median": 100},
        },
        "vectors-L-JIT.txt": VECTORS_OK,
        "vectors-L-AOT.txt": VECTORS_OK,
        "cost-L-JIT.json": cost(),
        "cost-L-AOT.json": cost(),
        "throughput-L-JIT.json": throughput(scalar_26=(150, 150)),
        "throughput-L-AOT.json": throughput(scalar_26=(150, 150)),
        "throughput-L-AOT-v3.json": throughput(scalar_26=(150, 150)),
    }
    files.update(changes)
    return files


def write(directory, files):
    os.makedirs(directory)
    for name, content in files.items():
        with open(os.path.join(directory, name), "w", encoding="utf-8", newline="\n") as handle:
            handle.write(content if isinstance(content, str) else json.dumps(content))


def run(first=None, second=None, secret="", form="BigMul", windows=None):
    """Runs verdicts.main on a fixture; returns its rows as {id: [verdict, number, bar]}."""
    first = first or attempt()
    with tempfile.TemporaryDirectory() as directory:
        write(os.path.join(directory, "1"), first)
        write(os.path.join(directory, "2"), second or first)
        write(
            os.path.join(directory, "windows"),
            {
                "decision.md": f"wide: {form}\nfield: 51\n",
                "vectors-W-JIT.txt": VECTORS_OK,
                "vectors-W-AOT.txt": VECTORS_OK,
                **(windows or {}),
            },
        )
        secret_rows = os.path.join(directory, "secret-rows.tsv")
        with open(secret_rows, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(HEADER + secret)
        out, err = io.StringIO(), io.StringIO()
        code = verdicts.main([os.path.join(directory, "1"), os.path.join(directory, "2"), secret_rows], out, err)
    assert code == 0, err.getvalue()
    lines = out.getvalue().splitlines()
    assert all(line.count("\t") == 3 for line in lines), lines
    assert [line.split("\t")[0] for line in lines] == [
        "measurement-1",
        "cost-1-2",
        "measurement-3",
        "measurement-3-L-JIT",
        "measurement-3-L-AOT",
        "measurement-3-L-AOT-v3",
        "measurement-4",
    ], lines
    return {line.split("\t")[0]: line.split("\t")[1:] for line in lines}


def test_cost_ratio():
    at_the_bar = attempt(**{"cost-L-JIT.json": cost(EXCHANGE | {"51": (100, 100)}), "cost-L-AOT.json": cost(EXCHANGE | {"51": (100, 100)})})
    assert run(at_the_bar)["cost-1-2"] == ["pass", "0.250", "0.25"]

    over = attempt(**{"cost-L-AOT.json": cost(EXCHANGE | {"51": (100, 100)}, verify=201)})
    assert run(over)["cost-1-2"][0] == "fail"

    # The number is the larger of the two environments: 400 in L-JIT, 450 in L-AOT.
    apart = attempt(**{"cost-L-AOT.json": cost(EXCHANGE | {"51": (50, 100)})})
    assert run(apart)["cost-1-2"] == ["pass", "0.225", "0.25"]


def test_throughput():
    rows = run()
    assert rows["measurement-3"] == ["pass", "1.500", "1.5"]
    assert rows["measurement-3-L-JIT"] == ["pass", "scalar+26", "1.5"]

    short = run(attempt(**{"throughput-L-AOT.json": throughput(scalar_26=(150, 149))}))
    assert short["measurement-3"][0] == "fail"
    assert short["measurement-3-L-AOT"] == ["fail", "-", "1.5"]
    assert short["measurement-3-L-JIT"][0] == "pass"

    # Best at opening, short at sealing: it does not pass, and no other combination does.
    lopsided = throughput(v256_64=(149, 400), scalar_26=(150, 149))
    assert run(attempt(**{"throughput-L-JIT.json": lopsided}))["measurement-3"][0] == "fail"

    # Only L-JIT and L-AOT count, and the cheapest combination that passes is named, not the fastest.
    several = throughput(v256_64=(400, 400), v128_64=(200, 200), v128_26=(200, 200), scalar_64=(140, 400))
    reported = run(attempt(**{"throughput-L-JIT.json": several, "throughput-L-AOT-v3.json": throughput(scalar_26=(1, 1))}))
    assert reported["measurement-3"][0] == "pass"
    assert reported["measurement-3-L-JIT"] == ["pass", "v128+26", "1.5"]
    assert reported["measurement-3-L-AOT-v3"] == ["fail", "-", "1.5"]

    last = throughput(scalar_vec=(300, 300), v256_64=(300, 300))
    assert run(attempt(**{"throughput-L-JIT.json": last}))["measurement-3-L-JIT"][1] == "v256+64"


def test_field_choice():
    assert run()["cost-1-2"] == ["pass", "0.200", "0.25"]

    with_26 = run(secret=FIELD51_ROW)
    assert with_26["cost-1-2"] == ["pass", "0.250", "0.25"]
    assert with_26["measurement-1"][0] == "pass"
    assert run(secret="X25519:LadderStep51\taot\tlinux\tBigMul\n")["cost-1-2"][1] == "0.250"

    # A row under a form the decision rejected does not count against candidate 51.
    rejected = run(secret="Field51:Mul\tjit\twindows\tUInt128\n" + FIELD26_ROW)
    assert rejected["cost-1-2"] == ["pass", "0.200", "0.25"]
    assert rejected["measurement-1"][0] == "pass"

    both = run(secret=FIELD51_ROW + FIELD26_ROW)
    assert both["measurement-1"][0] == "fail"
    assert both["cost-1-2"] == ["fail", "-", "0.25"]
    assert both["measurement-4"][0] == "pass"


def test_mlkem_secret_row():
    for function in ("Ntt:Forward", "Poly:Compress", "MlKem768:SelectSecret"):
        rows = run(secret=f"{function}\taot\tlinux\tBigMul\n")
        assert rows["measurement-4"][0] == "fail", function
        assert rows["measurement-1"][0] == "pass", function
        assert rows["cost-1-2"][1] == "0.200", function


def test_inconclusive():
    short = attempt(**{"throughput-L-AOT.json": throughput(scalar_26=(150, 149))})
    rows = run(attempt(), short)
    assert rows["measurement-3"][0] == "inconclusive"
    assert rows["measurement-3-L-AOT"] == ["inconclusive", "scalar+26/-", "1.5"]
    assert rows["measurement-3-L-JIT"][0] == "pass"
    assert rows["measurement-1"][0] == "pass"

    over = attempt(**{"cost-L-JIT.json": cost(verify=302)})
    assert run(attempt(), over)["cost-1-2"] == ["inconclusive", "0.251", "0.25"]


def test_vector_failure():
    failed = "x25519-51: FAIL rfc7748-1\nx25519-26: 5 ok\nmlkem768-keygen: 25 ok\nvectors: FAIL\n"
    rows = run(attempt(**{"vectors-L-AOT.txt": failed}))
    assert rows["measurement-1"][0] == "fail"
    assert rows["measurement-4"][0] == "pass"

    assert run(attempt(), attempt(**{"vectors-L-JIT.txt": failed}))["measurement-1"][0] == "inconclusive"
    assert run(windows={"vectors-W-AOT.txt": failed})["measurement-1"][0] == "fail"

    kem = "x25519-51: 5 ok\nmlkem768-decap: FAIL 12\nvectors: FAIL\n"
    rows = run(attempt(**{"vectors-L-JIT.txt": kem}))
    assert rows["measurement-4"][0] == "fail"
    assert rows["measurement-1"][0] == "pass"


if __name__ == "__main__":
    tests = [value for name, value in sorted(globals().items()) if name.startswith("test_") and callable(value)]
    failed = 0
    for test in tests:
        try:
            test()
            print(f"{test.__name__}: ok")
        except AssertionError as error:
            failed += 1
            print(f"{test.__name__}: FAIL {error}")
    print(f"{len(tests) - failed} of {len(tests)} tests pass")
    sys.exit(1 if failed else 0)
