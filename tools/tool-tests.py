#!/usr/bin/env python3
"""Run each tools/tests/test*.py as its own unittest process, several at a time.

Usage: python3 tools/tool-tests.py [--jobs N] [--part all|remote|rest] [FILE ...]
--part remote leaves out the files of REST, which the push run of a feat/remote* branch does not run, and rest runs them
alone; it is refused beside FILE.
Exit 0 when every file passed, 1 when any failed or errored, 2 on bad arguments.
"""

import argparse
import concurrent.futures
import glob
import os
import re
import signal
import subprocess
import sys
import threading
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TESTS = os.path.join(ROOT, "tools", "tests")
FILE_TIMEOUT = 1800
# unittest exits 5 when a file defines no test; discover over the whole folder never failed on such a file.
NO_TESTS_RAN = 5
# Files that build or run .NET projects share src/*/obj with each other, so they run one at a time in one lane.
SERIAL = {
    "test_avif_roundtrip.py",
    "test_avif_tools.py",
    "test_benchmark_corpus.py",
    "test_data_base_exit_acceptance.py",
    "test_jpeg_codec_acceptance.py",
    "test_metadata_riskiest.py",
    "test_testing_compare.py",
}
# The files about other areas than CI, the gates and the Remote module, which read neither a workflow nor gates.md:
# tools/tests/test_remote_ci_scope.py holds the list. A new file is in the push run until it is named here.
REST = {
    "test_assets_fixtures.py",
    "test_avif_decode_generate.py",
    "test_avif_generate.py",
    "test_avif_roundtrip.py",
    "test_avif_tools.py",
    "test_bench_openssh.py",
    "test_bench_rows.py",
    "test_bench_run.py",
    "test_capture_statements.py",
    "test_conformance_attributes.py",
    "test_conformance_generate.py",
    "test_conformance_pending.py",
    "test_conformance_values.py",
    "test_data_base_exit_acceptance.py",
    "test_data_bench_acceptance.py",
    "test_data_postgres_sweep_acceptance.py",
    "test_data_servers.py",
    "test_heic_generate.py",
    "test_icc_generate.py",
    "test_image_metadata_acceptance.py",
    "test_jpeg_codec_acceptance.py",
    "test_metadata_generate.py",
    "test_metadata_judge.py",
    "test_metadata_riskiest.py",
    "test_resample_generate.py",
    "test_resampling_colour_qa_acceptance.py",
    "test_scenes_summary.py",
    "test_webp_codec_qa_acceptance.py",
    "test_webp_encode_corpus.py",
    "test_webp_encode_reference.py",
    "test_webp_generate.py",
    "test_webp_ruling17.py",
    "test_webp_suite.py",
    "test_webview_assets.py",
}


def files_of(part):
    names = sorted(os.path.basename(p) for p in glob.glob(os.path.join(TESTS, "test*.py")))
    return [name for name in names if part == "all" or (name in REST) == (part == "rest")]


def positive(value):
    try:
        number = int(value)
    except ValueError:
        raise argparse.ArgumentTypeError(f"not a number: {value}")
    if number < 1:
        raise argparse.ArgumentTypeError(f"must be at least 1: {value}")
    return number


def run_file(name):
    started = time.monotonic()
    process = subprocess.Popen(
        [sys.executable, "-m", "unittest", "discover", "-s", "tools/tests", "-p", name],
        cwd=ROOT,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        stdin=subprocess.DEVNULL,
        text=True,
        encoding="utf-8",
        errors="replace",
        start_new_session=True,
    )
    try:
        output, _ = process.communicate(timeout=FILE_TIMEOUT)
        code = process.returncode
    except subprocess.TimeoutExpired:
        os.killpg(process.pid, signal.SIGKILL)
        output, _ = process.communicate()
        output += f"\ntool-tests: {name} timed out after {FILE_TIMEOUT} s and was killed\n"
        code = None
    ran = re.findall(r"^Ran (\d+) tests? in ", output, re.MULTILINE)
    tests = int(ran[-1]) if ran else 0
    passed = code == 0 or (code == NO_TESTS_RAN and tests == 0)
    return name, passed, tests, time.monotonic() - started, output


def main(argv):
    parser = argparse.ArgumentParser(prog="tools/tool-tests.py")
    parser.add_argument("--jobs", type=positive, default=min(os.cpu_count() or 1, 8))
    parser.add_argument("--part", choices=("all", "remote", "rest"), default="all")
    parser.add_argument("files", nargs="*")
    args = parser.parse_args(argv)
    if args.files and args.part != "all":
        parser.error("--part and FILE do not go together")

    if args.files:
        names = []
        for given in args.files:
            name = os.path.basename(given)
            if not os.path.isfile(os.path.join(TESTS, name)):
                print(f"tool-tests: no such file: tools/tests/{name}", file=sys.stderr)
                return 2
            names.append(name)
    else:
        names = files_of(args.part)

    started = time.monotonic()
    results = []
    lock = threading.Lock()

    def run_and_report(name):
        result = run_file(name)
        with lock:
            results.append(result)
            _, passed, tests, seconds, _ = result
            print(f"{name}: {'ok' if passed else 'FAIL'} {tests} tests {seconds:.1f}s", flush=True)

    def run_serial(serial_names):
        for name in serial_names:
            run_and_report(name)

    serial = [n for n in names if n in SERIAL]
    parallel = [n for n in names if n not in SERIAL]
    with concurrent.futures.ThreadPoolExecutor(max_workers=args.jobs) as pool:
        futures = [pool.submit(run_serial, serial)] if serial else []
        futures += [pool.submit(run_and_report, n) for n in parallel]
        for future in futures:
            future.result()

    failed = sorted((r for r in results if not r[1]), key=lambda r: r[0])
    for name, _, _, _, output in failed:
        print(f"\n===== {name} =====\n{output.rstrip()}")
    total = sum(r[2] for r in results)
    elapsed = time.monotonic() - started
    print(f"tool tests: {total} tests in {len(results)} files, {len(failed)} failed ({elapsed:.1f} s)")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
