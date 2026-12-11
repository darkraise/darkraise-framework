"""Writes AV1 test vectors: for each named kernel, runs av1_vectors (libaom's own functions on seeded inputs, built by
avif_build.py) and writes <kernel>.json, one case per line, into the output directory.

    python3 tools/conformance/av1_vectors.py <kernel>... [--out DIR]

DIR defaults to tests/assets/verification/av1-vectors. A file is refused above 2 MiB, or when its kernel or libaom
version is not the requested one and the pinned one."""

import argparse
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import avif_build  # noqa: E402

DEFAULT_OUT = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "assets", "verification", "av1-vectors")
MAX_BYTES = 2 * 1024 * 1024
TIMEOUT_SECONDS = 3600


class VectorError(Exception):
    pass


def render(vectors):
    lines = [json.dumps(case, separators=(", ", ": ")) for case in vectors["cases"]]
    head = json.dumps({"kernel": vectors["kernel"], "libaom": vectors["libaom"]})[:-1]
    return head + ', "cases": [\n' + ",\n".join(lines) + "\n]}\n"


def generate(kernel, out_dir, pins=None):
    """Runs one kernel and writes its file; returns the path."""
    pins = pins or avif_build.load_pins()
    problems = avif_build.check(pins)
    if problems:
        raise VectorError("; ".join(problems) + " (run python3 tools/conformance/avif_build.py)")
    result = subprocess.run([avif_build.tool_path("av1_vectors", pins), kernel], capture_output=True, text=True,
                            timeout=TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise VectorError(f"av1_vectors {kernel} exited {result.returncode}: {result.stderr.strip()}")
    vectors = json.loads(result.stdout)
    if vectors.get("kernel") != kernel:
        raise VectorError(f"av1_vectors printed kernel {vectors.get('kernel')!r} for {kernel!r}")
    if vectors.get("libaom") != pins["libaom"]["version"]:
        raise VectorError(f"av1_vectors reports libaom {vectors.get('libaom')!r}, not the pinned "
                          f"{pins['libaom']['version']}")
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
    parser.add_argument("kernels", nargs="+")
    parser.add_argument("--out", default=DEFAULT_OUT)
    args = parser.parse_args(argv)
    try:
        for kernel in args.kernels:
            print(generate(kernel, args.out))
    except (VectorError, subprocess.TimeoutExpired, json.JSONDecodeError) as error:
        print(f"av1_vectors: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
