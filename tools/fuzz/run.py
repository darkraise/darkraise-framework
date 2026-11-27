#!/usr/bin/env python3
"""Runs one fuzz campaign of a darkraise-fuzz target under libFuzzer and writes its report.

run.py --tools
run.py --target <id> --minutes <n> --published <dir> --sharpfuzz <exe> [--seeds <dir>]... --out <dir>
       [--summary <file>] [--repo <dir>]

Exit codes: 0 no finding; 1 at least one finding; 2 a harness error.
"""
import argparse
import datetime
import hashlib
import json
import os
import platform
import re
import shutil
import socket
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DRIVER_SOURCE = ROOT / "tools" / "fuzz" / "libfuzzer-dotnet.cc"
STORE = Path("tests") / "assets" / "verification" / "fuzz"
TOOLS = ["clang", "python3", "git-lfs"]
HEAP_LIMIT = "0x40000000"
MAX_LEN = 1_048_576
TIMEOUT_SECONDS = 10
SELECTORS = (3, 4, 5)
SHARPFUZZ_VERSION = "2.3.0"


class HarnessError(Exception):
    pass


class Parser(argparse.ArgumentParser):
    def error(self, message):
        raise HarnessError(message)


def parse(argv):
    parser = Parser(prog="run.py")
    parser.add_argument("--tools", action="store_true")
    parser.add_argument("--target")
    parser.add_argument("--minutes")
    parser.add_argument("--published")
    parser.add_argument("--sharpfuzz")
    parser.add_argument("--seeds", action="append", default=[])
    parser.add_argument("--out")
    parser.add_argument("--summary")
    parser.add_argument("--repo", default=str(ROOT))
    args = parser.parse_args(argv)
    if not args.tools:
        missing = [name for name in ("target", "minutes", "published", "sharpfuzz", "out") if getattr(args, name) is None]
        if missing:
            raise HarnessError("missing " + ", ".join("--" + name for name in missing))
    return args


def clock():
    return time.monotonic()


def utc_now():
    return datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z")


def git(repo, *args):
    proc = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120)
    if proc.returncode != 0:
        raise HarnessError(f"git {' '.join(args)} failed: {proc.stderr.strip()}")
    return proc.stdout


def minutes_of(text):
    if not re.fullmatch(r"[0-9]+", text or "") or not 1 <= int(text) <= 300:
        raise HarnessError(f"--minutes must be an integer in 1-300, not {text!r}")
    return int(text)


def list_targets(published):
    executable = Path(published) / "darkraise-fuzz"
    try:
        proc = subprocess.run([str(executable), "list"], capture_output=True, text=True, timeout=120)
    except OSError as error:
        raise HarnessError(f"cannot run {executable}: {error}") from error
    if proc.returncode != 0:
        raise HarnessError(f"darkraise-fuzz list exited {proc.returncode}: {proc.stderr.strip()}")
    return json.loads(proc.stdout)


def code_hash(repo, source_paths):
    ids = [git(repo, "rev-parse", f"HEAD:{path}").strip() for path in source_paths]
    return hashlib.sha256("\n".join(ids).encode("utf-8")).hexdigest()


def sources_clean(repo, source_paths):
    return git(repo, "status", "--porcelain", "--", *source_paths).strip() == ""


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def first_line(argv):
    try:
        proc = subprocess.run(argv, capture_output=True, text=True, timeout=60)
    except OSError:
        return None
    lines = (proc.stdout or proc.stderr).strip().splitlines()
    return lines[0] if proc.returncode == 0 and lines else None


def cpu_model():
    try:
        with open("/proc/cpuinfo", encoding="utf-8") as handle:
            for line in handle:
                if line.startswith("model name"):
                    return line.split(":", 1)[1].strip()
    except OSError:
        pass
    return platform.processor() or platform.machine()


def build_driver(work):
    driver = work / "libfuzzer-dotnet"
    argv = ["clang", "-O2", "-fsanitize=fuzzer"]
    resource_dir = os.environ.get("FUZZ_RESOURCE_DIR", "")
    if resource_dir:
        argv += ["-resource-dir", resource_dir]
    argv += [str(DRIVER_SOURCE), "-o", str(driver)]
    try:
        proc = subprocess.run(argv, capture_output=True, text=True, timeout=600)
    except OSError as error:
        raise HarnessError(f"driver build failed: {error}") from error
    if proc.returncode != 0:
        raise HarnessError(f"driver build failed (clang exited {proc.returncode}): {proc.stderr.strip()[-2000:]}")
    return driver


def instrument(published, sharpfuzz, prefixes, work):
    copy = work / "instrumented"
    shutil.copytree(published, copy)
    dll = copy / "Darkraise.dll"
    before = sha256_of(dll)
    try:
        proc = subprocess.run([sharpfuzz, str(dll), *prefixes], capture_output=True, text=True, timeout=600)
    except OSError as error:
        raise HarnessError(f"sharpfuzz could not start: {error}") from error
    if proc.returncode != 0:
        raise HarnessError(f"sharpfuzz exited {proc.returncode}: {proc.stderr.strip()[-2000:]}")
    if sha256_of(dll) == before:
        raise HarnessError("sharpfuzz left Darkraise.dll byte-identical: nothing was instrumented")
    return copy


def visible_files(directory):
    if not directory.is_dir():
        return []
    return sorted(p for p in directory.iterdir() if p.is_file() and not p.name.startswith("."))


def write_seeds(seed_dirs, seeds):
    for seed_dir in seed_dirs:
        for source in visible_files(Path(seed_dir)):
            data = source.read_bytes()
            for selector in SELECTORS:
                (seeds / f"{selector}-{source.name}").write_bytes(bytes([selector]) + data)


def campaign_argv(driver, copy, target, minutes, work, dictionary, directories):
    argv = [
        str(driver),
        f"--target_path={copy / 'darkraise-fuzz'}",
        f"--target_arg=run={target}",
        f"-timeout={TIMEOUT_SECONDS}",
        f"-max_len={MAX_LEN}",
        f"-max_total_time={minutes * 60}",
        "-print_final_stats=1",
        f"-artifact_prefix={work / 'findings'}/",
    ]
    if dictionary is not None:
        argv.append(f"-dict={dictionary}")
    return argv + [str(d) for d in directories]


def run_campaign(argv, log_path):
    """Runs libFuzzer, copying its output to the log; returns (exit status, seconds from INITED to exit)."""
    environment = dict(os.environ, DOTNET_GCHeapHardLimit=HEAP_LIMIT)
    started = clock()
    inited = None
    with open(log_path, "w", encoding="utf-8", errors="replace") as log:
        proc = subprocess.Popen(argv, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace",
                                env=environment)
        for line in proc.stdout:
            log.write(line)
            if inited is None and re.search(r"\bINITED\b", line):
                inited = clock()
        status = proc.wait()
    ended = clock()
    return status, round(ended - (inited if inited is not None else started), 3)


def parse_log(text):
    def last_int(pattern):
        found = re.findall(pattern, text)
        return int(found[-1]) if found else None

    inited = re.search(r"^#\d+\s+INITED\b.*?\bft: (\d+)", text, re.MULTILINE)
    done = re.search(r"^Done (\d+) runs in (\d+) second", text, re.MULTILINE)
    execs = int(done.group(1)) if done else last_int(r"stat::number_of_executed_units: (\d+)")
    if execs is None:
        execs = last_int(r"^#(\d+)\s")
    return {
        "featuresInit": int(inited.group(1)) if inited else None,
        "featuresFinal": last_int(r"\bft: (\d+)"),
        "corpusUnits": last_int(r"\bcorp: (\d+)/"),
        "execs": execs,
        "libFuzzerSeconds": int(done.group(2)) if done else None,
    }


def findings_of(work):
    findings = []
    for path in visible_files(work / "findings"):
        artifact = path.name.split("-", 1)[0] if not path.name.startswith("slow-unit-") else "slow-unit"
        findings.append({
            "kind": None,
            "artifactKind": artifact,
            "file": f"findings/{path.name}",
            "sha256": sha256_of(path),
            "message": None,
            "exceptionType": None,
            "stackTrace": None,
        })
    return findings


def ledger_line(report):
    return {
        "runId": report["runId"],
        "commit": report["commit"],
        "codeHash": report["codeHash"],
        "startedAt": report["startedAt"],
        "seconds": report["seconds"],
        "workers": report["workers"],
        "cpuSeconds": report["seconds"] * report["workers"],
        "execs": report["execs"],
        "featuresFinal": report["featuresFinal"],
        "findings": len(report["findings"]),
        "host": report["host"]["cpuModel"],
    }


def write_summary(path, report):
    lines = [
        f"### Fuzz campaign: {report['target']}",
        "",
        "| target | seconds | execs | features init | features final | findings |",
        "|---|---|---|---|---|---|",
        f"| {report['target']} | {report['seconds']} | {report['execs']} | {report['featuresInit']} "
        f"| {report['featuresFinal']} | {len(report['findings'])} |",
        "",
    ]
    for finding in report["findings"]:
        lines.append(f"- `{finding['file']}`: {finding['kind'] or finding['artifactKind']}")
    with open(path, "a", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")


def fresh(directory):
    shutil.rmtree(directory, ignore_errors=True)
    directory.mkdir(parents=True)
    return directory


def campaign(args):
    minutes = minutes_of(args.minutes)
    targets = {t["id"]: t for t in list_targets(args.published)}
    target = targets.get(args.target)
    if target is None:
        raise HarnessError(f"unknown target {args.target!r}; darkraise-fuzz list has {', '.join(sorted(targets))}")
    repo = Path(os.path.abspath(args.repo))
    work = Path(os.path.abspath(args.out))
    work.mkdir(parents=True, exist_ok=True)
    for stale in ("fuzz-report.json", "libfuzzer.log", "libfuzzer-dotnet"):
        (work / stale).unlink(missing_ok=True)
    self_test = bool(target["selfTest"])
    clean = sources_clean(repo, target["sourcePaths"])
    if not clean:
        print(f"run.py: uncommitted changes under {target['id']}'s source paths; no ledger line", file=sys.stderr)

    driver = build_driver(work)
    shutil.rmtree(work / "instrumented", ignore_errors=True)
    copy = instrument(args.published, args.sharpfuzz, target["instrumentPrefixes"], work)

    new = fresh(work / "new")
    fresh(work / "findings")
    directories = [new]
    dictionary = None
    corpus_in = 0
    if not self_test:
        store = repo / STORE / target["id"]
        committed = store / "corpus"
        seeds = fresh(work / "seeds")
        write_seeds(args.seeds, seeds)
        directories += [committed, seeds]
        corpus_in = len(visible_files(committed)) + len(visible_files(seeds))
        if target["dictionary"]:
            dictionary = store / target["dictionary"]

    started_at = utc_now()
    argv = campaign_argv(driver, copy, target["id"], minutes, work, dictionary, directories)
    status, seconds = run_campaign(argv, work / "libfuzzer.log")
    figures = parse_log((work / "libfuzzer.log").read_text(encoding="utf-8", errors="replace"))

    report = {
        "schemaVersion": 1,
        "target": target["id"],
        "runId": os.environ.get("GITHUB_RUN_ID") or f"local-{started_at}",
        "commit": git(repo, "rev-parse", "HEAD").strip(),
        "codeHash": code_hash(repo, target["sourcePaths"]),
        "host": {"hostname": socket.gethostname(), "cpuModel": cpu_model(), "logicalCpus": os.cpu_count()},
        "startedAt": started_at,
        "seconds": seconds,
        "libFuzzerSeconds": figures["libFuzzerSeconds"],
        "workers": 1,
        "execs": figures["execs"],
        "featuresInit": figures["featuresInit"],
        "featuresFinal": figures["featuresFinal"],
        "corpusUnits": figures["corpusUnits"],
        "corpusIn": corpus_in,
        "corpusOut": None,
        "findings": findings_of(work),
        "slowUnits": [],
        "versions": {
            "sharpfuzz": SHARPFUZZ_VERSION,
            "clang": first_line(["clang", "--version"]),
            "dotnet": first_line(["dotnet", "--version"]) if shutil.which("dotnet") else None,
        },
        "libFuzzerExit": status,
        "mergeError": None,
        "cancelled": False,
        "ledger": None,
    }
    if not self_test and clean:
        report["ledger"] = ledger_line(report)
    with open(work / "fuzz-report.json", "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
        handle.write("\n")
    if args.summary:
        write_summary(args.summary, report)
    return 1 if report["findings"] else 0


def main(argv):
    try:
        args = parse(argv)
        if args.tools:
            print(" ".join(TOOLS))
            return 0
        return campaign(args)
    except HarnessError as error:
        print(f"run.py: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
