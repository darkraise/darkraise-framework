"""Writes HEVC test vectors: for each named kernel, runs hevc_vectors (HM's own functions on seeded inputs, built by
hevc_build.py) and writes <kernel>.json, one case per line, into the output directory.

    python3 tools/conformance/hevc_vectors.py <kernel>... [--out DIR]
    python3 tools/conformance/hevc_vectors.py --all [--out DIR]

DIR defaults to tests/assets/verification/hevc-vectors. The kernels are transform, dequant, intra, deblock-luma,
deblock-chroma, sao, cabac-init, cabac, binarization and syntax-trace; --all writes every one. A file is refused above
2 MiB, or when its kernel or HM version is not the requested one and the pinned one.

The kernel syntax-trace runs HM's patched decoder (patch 1) on each case of the conformance/hevc corpus whose
cases.json row carries "trace": N, and keeps the "@ <name> <x> <y> <values>" lines of its first N CTUs: every line up
to the N+1th "ctu" line, slice segment lines included. Each record carries the case's SHA-256, so a test can tell a
stale trace from a changed case."""

import argparse
import hashlib
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import hevc_build  # noqa: E402

DEFAULT_OUT = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "assets", "verification", "hevc-vectors")
TRACE_KERNEL = "syntax-trace"
TRACE_SOURCE = "conformance/hevc"
TRACE_CORPUS = os.path.join(os.path.dirname(DEFAULT_OUT), *TRACE_SOURCE.split("/"))
HARNESS_KERNELS = ("transform", "dequant", "intra", "deblock-luma", "deblock-chroma", "sao", "cabac-init", "cabac",
                   "binarization")
KERNELS = (*HARNESS_KERNELS, TRACE_KERNEL)
MAX_BYTES = 2 * 1024 * 1024
TIMEOUT_SECONDS = 3600


class VectorError(Exception):
    pass


def first_ctus(trace_text, ctus):
    """The "@" lines of a patched-HM trace up to the ctus+1th "ctu" line, without the "@ " prefix."""
    lines = []
    seen = 0
    for line in trace_text.splitlines():
        if not line.startswith("@ "):
            continue
        body = line[2:].rstrip()
        if body.split(" ", 1)[0] == "ctu":
            seen += 1
            if seen > ctus:
                return lines
        lines.append(body)
    if seen < ctus:
        raise VectorError(f"the trace holds {seen} CTUs, fewer than the {ctus} asked")
    return lines


def trace_records(corpus, pins):
    """The syntax-trace vectors: the first CTUs of each case of a conformance corpus directory marked "trace"."""
    listing = os.path.join(corpus, "cases.json")
    if not os.path.isfile(listing):
        raise VectorError(f"{listing} does not exist (hevc_generate.py writes the corpus)")
    with open(listing, encoding="utf-8") as f:
        cases = [case for case in json.load(f)["cases"] if "trace" in case]
    if not cases:
        raise VectorError(f"no case of {listing} carries \"trace\"")
    decoder = hevc_build.tool_path("TAppDecoder", pins)
    out = []
    with tempfile.TemporaryDirectory() as work:
        trace_path = os.path.join(work, "trace.txt")
        for case in cases:
            ctus = case["trace"]
            if not isinstance(ctus, int) or isinstance(ctus, bool) or ctus < 1:
                raise VectorError(f"{case['id']}: \"trace\" is {ctus!r}, not a positive CTU count")
            path = os.path.join(corpus, case["file"])
            with open(path, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
            if digest != case["sha256"]:
                raise VectorError(f"{path} does not have the SHA-256 cases.json gives (an LFS pointer? git lfs pull)")
            env = dict(os.environ, DARKRAISE_HM_TRACE=trace_path)
            env.pop("DARKRAISE_HM_COUNTS", None)
            result = subprocess.run([decoder, "-b", path], env=env, capture_output=True, text=True,
                                    timeout=TIMEOUT_SECONDS)
            if result.returncode != 0:
                raise VectorError(f"TAppDecoder exited {result.returncode} on {case['id']}: "
                                  f"{result.stderr.strip()[-400:]}")
            with open(trace_path, encoding="utf-8") as f:
                try:
                    lines = first_ctus(f.read(), ctus)
                except VectorError as error:
                    raise VectorError(f"{case['id']}: {error}") from None
            out.append({"id": case["id"], "sha256": case["sha256"], "ctus": ctus, "trace": lines})
    return {"kernel": TRACE_KERNEL, "source": TRACE_SOURCE, "hm": pins["hm"]["version"], "cases": out}


def render(vectors):
    trace = vectors["kernel"] == TRACE_KERNEL
    lines = [json.dumps(case, separators=(", ", ": "), sort_keys=trace) for case in vectors["cases"]]
    head = {"kernel": vectors["kernel"]}
    if trace:
        head["source"] = vectors["source"]
    head["hm"] = vectors["hm"]
    return json.dumps(head)[:-1] + ', "cases": [\n' + ",\n".join(lines) + "\n]}\n"


def ready(pins):
    problems = hevc_build.check(pins)
    if problems:
        raise VectorError("; ".join(problems) + " (run python3 tools/conformance/hevc_build.py)")


def generate(kernel, out_dir, pins=None, corpus=TRACE_CORPUS):
    """Runs one kernel and writes its file; returns the path."""
    if kernel not in KERNELS:
        raise VectorError(f"unknown kernel {kernel!r}; the kernels are {', '.join(KERNELS)}")
    pins = pins or hevc_build.load_pins()
    ready(pins)
    if kernel == TRACE_KERNEL:
        return write(kernel, trace_records(corpus, pins), out_dir)
    result = subprocess.run([hevc_build.tool_path("hevc_vectors", pins), kernel], capture_output=True, text=True,
                            timeout=TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise VectorError(f"hevc_vectors {kernel} exited {result.returncode}: {result.stderr.strip()}")
    vectors = json.loads(result.stdout)
    if vectors.get("kernel") != kernel:
        raise VectorError(f"hevc_vectors printed kernel {vectors.get('kernel')!r} for {kernel!r}")
    if vectors.get("hm") != pins["hm"]["version"]:
        raise VectorError(f"hevc_vectors reports {vectors.get('hm')!r}, not the pinned {pins['hm']['version']}")
    if not vectors.get("cases"):
        raise VectorError(f"hevc_vectors {kernel} printed no cases")
    return write(kernel, vectors, out_dir)


def write(kernel, vectors, out_dir):
    text = render(vectors)
    if len(text.encode()) > MAX_BYTES:
        raise VectorError(f"{kernel}.json would be {len(text.encode())} bytes, above {MAX_BYTES}")
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, f"{kernel}.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    return path


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("kernels", nargs="*")
    parser.add_argument("--all", action="store_true", help="write every kernel")
    parser.add_argument("--out", default=DEFAULT_OUT)
    args = parser.parse_args(argv)
    if args.all == bool(args.kernels):
        parser.error("name the kernels or pass --all, not both")
    try:
        for kernel in KERNELS if args.all else args.kernels:
            print(generate(kernel, args.out))
    except (VectorError, subprocess.TimeoutExpired, json.JSONDecodeError) as error:
        print(f"hevc_vectors: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
