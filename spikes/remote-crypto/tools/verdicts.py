#!/usr/bin/env python3
"""Prints the spike's verdict rows from the two attempts of the final run.

  verdicts.py <attempt 1 dir> <attempt 2 dir> <secret-rows.tsv>

writes tab-separated rows `<id>  <verdict>  <number>  <bar>`:

  measurement-1        X25519: vectors and emitted code
  cost-1-2             keygen + agree + sign + verify over the ssh median; the larger of L-AOT and L-JIT
  measurement-3        sealing and opening against the sftp rates; the lowest margin of L-JIT and L-AOT
  measurement-3-<env>  one row per build; the number column names the cheapest combination that passes
  measurement-4        ML-KEM-768: vectors and emitted code

A verdict is pass or fail, computed for each attempt, and inconclusive when the two attempts disagree. A number
is the worse of the two attempts' (`-` where a row has none).

The rules:

- A row of <secret-rows.tsv> belongs to field candidate 51 when its type is Field51 or its method ends in 51, to
  candidate 26 when its type is Field26 or its method ends in 26, and to ML-KEM when its type is Ntt, Poly or
  MlKem768. A candidate-51 row counts only under the chosen form of the wide product: the `wide:` line of
  decision.md in the directory `windows` beside <secret-rows.tsv>, which also holds the Windows vector files.
- measurement-1 fails when an x25519-* group failed in W-JIT, W-AOT, L-JIT or L-AOT, or when both candidates have a
  counted secret row.
- cost-1-2 takes, per environment, the candidate without a counted secret row whose keygen + agree is lower, and
  passes when both environments are at most 0.25. With no such candidate it fails with `-` as its number.
- A build passes measurement 3 when one combination opens at 1.5 times the sftp download median or more and seals
  at 1.5 times the upload median or more; the margin of a combination is the lower of its two ratios. The
  measurement passes when L-JIT and L-AOT both pass; L-AOT-v3 is reported. Cheapest first: scalar, v128, v256, and
  for one path the 26-bit Poly1305, the 64-bit one, then the vector one.
- measurement-4 fails when an mlkem768-* group failed in one of those four environments or an ML-KEM function has
  a secret row.

Exit 1 with `verdicts: <what>` when a file is missing or cannot be read as the rules need.
"""
import json
import os
import re
import sys

COST_BAR = 0.25
RATE_BAR = 1.5
MEASURED = ("L-JIT", "L-AOT")
REPORTED = ("L-AOT-v3",)
COST_ENVIRONMENTS = ("L-AOT", "L-JIT")
WINDOWS = ("W-JIT", "W-AOT")
ML_KEM_TYPES = ("Ntt", "Poly", "MlKem768")
PATHS = ("scalar", "v128", "v256")
POLYS = ("26", "64", "vec")
SECRET_HEADER = "function\tcompiler\tos\tform"


class Unreadable(Exception):
    pass


def read_text(path):
    try:
        with open(path, encoding="utf-8") as handle:
            return handle.read()
    except OSError:
        raise Unreadable(f"missing {path}") from None


def read_json(path):
    try:
        return json.loads(read_text(path))
    except ValueError:
        raise Unreadable(f"{path} is not JSON") from None


def chosen_form(windows):
    path = os.path.join(windows, "decision.md")
    lines = read_text(path).splitlines()
    match = re.fullmatch(r"wide: (BigMul|UInt128|Bmi2)", lines[0].strip()) if lines else None
    if not match:
        raise Unreadable(f"{path} does not begin with a `wide:` line")
    return match.group(1)


def secret_owners(path, form):
    """The owners that have a counted secret row: a subset of {"51", "26", "mlkem"}."""
    lines = read_text(path).splitlines()
    if not lines or lines[0] != SECRET_HEADER:
        raise Unreadable(f"{path} does not begin with its header line")
    owners = set()
    for line in filter(None, lines[1:]):
        columns = line.split("\t")
        if len(columns) != 4:
            raise Unreadable(f"{path}: not four columns: {line}")
        kind, _, method = columns[0].partition(":")
        if kind in ML_KEM_TYPES:
            owners.add("mlkem")
        elif kind == "Field51" or method.endswith("51"):
            if columns[3] == form:
                owners.add("51")
        elif kind == "Field26" or method.endswith("26"):
            owners.add("26")
        else:
            raise Unreadable(f"{path}: {columns[0]} belongs to no field candidate and is not ML-KEM")
    return owners


def failed_groups(path):
    lines = read_text(path).splitlines()
    if not lines or lines[-1].strip() not in ("vectors: ok", "vectors: FAIL"):
        raise Unreadable(f"{path} does not end in a `vectors:` line")
    return {match.group(1) for match in (re.match(r"(\S+): FAIL\b", line) for line in lines) if match}


def vectors_failed(directories, prefix):
    return any(
        group.startswith(prefix)
        for directory, environments in directories
        for environment in environments
        for group in failed_groups(os.path.join(directory, f"vectors-{environment}.txt"))
    )


def cost_ratio(attempt, environment, candidates):
    path = os.path.join(attempt, f"cost-{environment}.json")
    ops = {op["op"]: op["medianMicros"] for op in read_json(path)["ops"]}
    ssh_micros = read_json(os.path.join(attempt, "reference.json"))["sshMs"]["median"] * 1000
    try:
        exchange = min(ops[f"x25519-{candidate}.keygen"] + ops[f"x25519-{candidate}.agree"] for candidate in candidates)
        return (exchange + ops["ed25519.sign"] + ops["ed25519.verify"]) / ssh_micros
    except KeyError as missing:
        raise Unreadable(f"{path} has no op {missing.args[0]}") from None


def cheapness(combo):
    path, _, poly = combo.partition("+")
    return poly == "vec", PATHS.index(path), POLYS.index(poly)


def build(attempt, environment):
    """(the cheapest combination that passes or None, the best margin) of one build in one attempt."""
    reference = read_json(os.path.join(attempt, "reference.json"))
    download, upload = reference["sftpDownloadMiBs"]["median"], reference["sftpUploadMiBs"]["median"]
    path = os.path.join(attempt, f"throughput-{environment}.json")
    rows = {}
    for row in read_json(path)["rows"]:
        chacha, _, poly = row["combo"].partition("+")
        if chacha in PATHS and poly in POLYS:
            rows[row["combo"]] = row
    if not rows:
        raise Unreadable(f"{path} has no combination")
    passing = [
        combo
        for combo in sorted(rows, key=cheapness)
        if rows[combo]["openMiBs"] >= RATE_BAR * download and rows[combo]["sealMiBs"] >= RATE_BAR * upload
    ]
    margin = max(min(row["openMiBs"] / download, row["sealMiBs"] / upload) for row in rows.values())
    return (passing[0] if passing else None), margin


def verdict(per_attempt):
    if len(set(per_attempt)) > 1:
        return "inconclusive"
    return "pass" if per_attempt[0] else "fail"


def rows(attempts, secret_rows):
    windows = os.path.join(os.path.dirname(os.path.abspath(secret_rows)), "windows")
    owners = secret_owners(secret_rows, chosen_form(windows))
    clean = [candidate for candidate in ("51", "26") if candidate not in owners]

    def vectors(prefix):
        return [
            not vectors_failed(((windows, WINDOWS), (attempt, MEASURED)), prefix) for attempt in attempts
        ]

    yield "measurement-1", verdict([ok and bool(clean) for ok in vectors("x25519-")]), "-", "-"

    if clean:
        ratios = [[cost_ratio(attempt, environment, clean) for environment in COST_ENVIRONMENTS] for attempt in attempts]
        passed = [max(pair) <= COST_BAR for pair in ratios]
        yield "cost-1-2", verdict(passed), f"{max(map(max, ratios)):.3f}", f"{COST_BAR}"
    else:
        yield "cost-1-2", "fail", "-", f"{COST_BAR}"

    builds = {
        environment: [build(attempt, environment) for attempt in attempts] for environment in MEASURED + REPORTED
    }
    passed = [all(builds[environment][at][0] for environment in MEASURED) for at in range(len(attempts))]
    margin = min(margin for environment in MEASURED for _, margin in builds[environment])
    yield "measurement-3", verdict(passed), f"{margin:.3f}", f"{RATE_BAR}"
    for environment in MEASURED + REPORTED:
        cheapest = [combo for combo, _ in builds[environment]]
        named = "/".join(dict.fromkeys(combo or "-" for combo in cheapest))
        yield f"measurement-3-{environment}", verdict([bool(combo) for combo in cheapest]), named, f"{RATE_BAR}"

    yield "measurement-4", verdict([ok and "mlkem" not in owners for ok in vectors("mlkem768-")]), "-", "-"


def main(argv, out=sys.stdout, err=sys.stderr):
    if len(argv) != 3:
        print("usage: verdicts.py <attempt 1 dir> <attempt 2 dir> <secret-rows.tsv>", file=err)
        return 2
    try:
        for row in list(rows(argv[:2], argv[2])):
            print("\t".join(row), file=out)
    except Unreadable as problem:
        print(f"verdicts: {problem}", file=err)
        return 1
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    sys.exit(main(sys.argv[1:]))
