#!/usr/bin/env python3
"""Runs one fuzz campaign of a darkraise-fuzz target under libFuzzer and writes its report.

run.py --tools
run.py --target <id> --minutes <n> --published <dir> --sharpfuzz <exe> [--seeds <dir>]... --out <dir>
       [--summary <file>] [--repo <dir>]
run.py take <artifact dir> [--repros] [--store <store root>]

Exit codes: 0 no finding; 1 at least one finding; 2 a harness error, a merge failure or a cancellation.
"""
import argparse
import collections
import datetime
import hashlib
import json
import os
import platform
import re
import shutil
import signal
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
# A painted figure has a sheet of 512 x 512 texels at least, which alone takes instrumented code 2 s here and three times
# as long on a hosted runner.
SLOW_TARGETS = {"figure-read": 30}
SELECTORS = (3, 4, 5)
# The targets whose first input byte is a selector (PngDecodeTarget, GifDecodeTarget, DdsDecodeTarget, WebPDecodeTarget,
# IcoDecodeTarget, AvifDecodeTarget; Av1FrameTarget's and HevcStreamTarget's seeds carry their own); every other target
# reads the whole input as the file, so its seeds are written unchanged.
SELECTOR_TARGETS = ("png-decode", "gif-decode", "dds-decode", "webp-decode", "ico-decode", "avif-decode")
SHARPFUZZ_VERSION = "2.3.0"
REPLAY_TIMEOUT = 30
MERGE_TIMEOUT = 30 * 60
CAMPAIGN_GRACE = 15 * 60
STOP_GRACE = 5
CORPUS_CAP = 8 * 1024 * 1024
TARGET_ID = re.compile(r"[a-z0-9-]+")
FINDING_KINDS = ("crash", "hang", "overcap", "contract", "unconfirmed")
EXCEPTION_LINE = re.compile(r"exception|ERROR: libFuzzer|timeout after", re.IGNORECASE)
# The driver traps on every finding the managed side reports, so this line follows the one that names the cause.
TRAP_LINE = re.compile(r"ERROR: libFuzzer: deadly signal")
STACK_FRAME = re.compile(r"\s+at ")

Result = collections.namedtuple("Result", "status stdout stderr timed_out")
ACTIVE = set()


class HarnessError(Exception):
    pass


class Cancelled(BaseException):
    pass


def on_signal(signum, _frame):
    for sig in (signal.SIGTERM, signal.SIGINT):
        signal.signal(sig, signal.SIG_IGN)
    raise Cancelled(signal.Signals(signum).name)


def start(argv, **options):
    proc = subprocess.Popen(argv, start_new_session=True, stdin=subprocess.DEVNULL, **options)
    ACTIVE.add(proc)
    return proc


def stop_group(proc):
    """SIGTERM, then SIGKILL, to the child's whole process group, waiting for each member to be gone."""
    if not group_stopped(proc):
        print(f"run.py: process group {proc.pid} outlived SIGKILL", file=sys.stderr)
    # Discarded only once stopped, so a cancellation arriving mid-stop leaves it for stop_all.
    ACTIVE.discard(proc)


def group_stopped(proc):
    for sig in (signal.SIGTERM, signal.SIGKILL):
        try:
            os.killpg(proc.pid, sig)
        except ProcessLookupError:
            return True
        deadline = time.monotonic() + STOP_GRACE
        while time.monotonic() < deadline:
            proc.poll()
            try:
                os.killpg(proc.pid, 0)
            except ProcessLookupError:
                return True
            time.sleep(0.05)
    return False


def stop_all():
    for proc in list(ACTIVE):
        stop_group(proc)


def run_child(argv, timeout, env=None, stdout=subprocess.PIPE, stderr=subprocess.PIPE):
    text = {"text": True, "errors": "replace"} if stdout is subprocess.PIPE else {}
    proc = start(argv, stdout=stdout, stderr=stderr, env=env, **text)
    try:
        try:
            out, err = proc.communicate(timeout=timeout)
            return Result(proc.returncode, out, err, False)
        except subprocess.TimeoutExpired:
            stop_group(proc)
            out, err = proc.communicate()
            return Result(proc.returncode, out, err, True)
    finally:
        stop_group(proc)


def heap_env():
    return dict(os.environ, DOTNET_GCHeapHardLimit=HEAP_LIMIT)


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


def run_attempt():
    value = os.environ.get("GITHUB_RUN_ATTEMPT", "")
    if re.fullmatch(r"[0-9]+", value) and int(value) > 0:
        return int(value)
    return None


def valid_attempt(value):
    # type() rather than isinstance(): True and 1.0 are not attempts.
    return value is None or (type(value) is int and value > 0)


def attempt_of(line):
    return line.get("runAttempt") or 1


def utc_now():
    return datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z")


def git(repo, *args):
    result = run_child(["git", "-C", str(repo), *args], 120)
    if result.status != 0:
        raise HarnessError(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout


def minutes_of(text):
    if not re.fullmatch(r"[0-9]+", text or "") or not 1 <= int(text) <= 300:
        raise HarnessError(f"--minutes must be an integer in 1-300, not {text!r}")
    return int(text)


def list_targets(published):
    executable = Path(published) / "darkraise-fuzz"
    try:
        result = run_child([str(executable), "list"], 120)
    except OSError as error:
        raise HarnessError(f"cannot run {executable}: {error}") from error
    if result.status != 0:
        raise HarnessError(f"darkraise-fuzz list exited {result.status}: {result.stderr.strip()}")
    return json.loads(result.stdout)


def code_hash(repo, source_paths):
    return hash_of_ids(git(repo, "rev-parse", f"HEAD:{path}").strip() for path in source_paths)


def hash_of_ids(ids):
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
        result = run_child(argv, 60)
    except OSError:
        return None
    lines = (result.stdout or result.stderr).strip().splitlines()
    return lines[0] if result.status == 0 and lines else None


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
        result = run_child(argv, 600)
    except OSError as error:
        raise HarnessError(f"driver build failed: {error}") from error
    if result.status != 0:
        raise HarnessError(f"driver build failed (clang exited {result.status}): {result.stderr.strip()[-2000:]}")
    return driver


def instrument(published, sharpfuzz, prefixes, work):
    copy = work / "instrumented"
    shutil.copytree(published, copy)
    dll = copy / "Darkraise.dll"
    before = sha256_of(dll)
    try:
        result = run_child([sharpfuzz, str(dll), *prefixes], 600)
    except OSError as error:
        raise HarnessError(f"sharpfuzz could not start: {error}") from error
    if result.status != 0:
        raise HarnessError(f"sharpfuzz exited {result.status}: {result.stderr.strip()[-2000:]}")
    if sha256_of(dll) == before:
        raise HarnessError("sharpfuzz left Darkraise.dll byte-identical: nothing was instrumented")
    return copy


def visible_files(directory):
    if not directory.is_dir():
        return []
    return sorted(p for p in directory.iterdir() if p.is_file() and not p.name.startswith("."))


def antivirus_flags(data):
    """Whether the bytes have the shape of a published exploit, whose files antivirus software deletes from every
    checkout: MS04-028 in a JPEG, CVE-2017-11226 in a JPEG 2000 file."""
    return ms04_028(data) or cve_2017_11226(data)


def cve_2017_11226(data):
    """A JPEG 2000 image and tile size (SIZ) with a tile width of 2^31 or more, or an origin at or past the image's end."""
    if data[:4] == b"\xff\x4f\xff\x51":
        at = 0
    elif data[4:8] == b"jP  ":
        at = data.find(b"\xff\x4f\xff\x51")
    else:
        return False
    if at < 0 or at + 28 > len(data):
        return False
    width, origin, tile = (int.from_bytes(data[at + n:at + n + 4], "big") for n in (8, 16, 24))
    return tile >= 1 << 31 or origin >= width


def ms04_028(data):
    """A JPEG whose marker segments, read from the start, reach a comment, APP1, APP2 or APP13 of declared length 0 or 1.
    Up to 16 stray bytes before a marker are skipped, as ClamAV skips them."""
    if data[:2] != b"\xff\xd8":
        return False
    at, stray = 2, 0
    while at + 4 <= len(data):
        marker = data[at + 1]
        if data[at] != 0xFF or marker == 0x00:
            stray += 1
            if stray > 16:
                return False
            at += 1
        elif marker == 0xFF:
            at += 1
        elif marker == 0x01 or 0xD0 <= marker <= 0xD8:
            at, stray = at + 2, 0
        elif marker in (0xD9, 0xDA):
            return False
        else:
            length = int.from_bytes(data[at + 2:at + 4], "big")
            if length < 2:
                return marker in (0xFE, 0xE1, 0xE2, 0xED)
            at, stray = at + 2 + length, 0
    return False


def write_seeds(seed_dirs, seeds, target_id):
    for seed_dir in seed_dirs:
        for source in visible_files(Path(seed_dir)):
            data = source.read_bytes()
            if target_id not in SELECTOR_TARGETS:
                (seeds / source.name).write_bytes(data)
                continue
            for selector in SELECTORS:
                (seeds / f"{selector}-{source.name}").write_bytes(bytes([selector]) + data)


def unit_timeout(target_id):
    return SLOW_TARGETS.get(target_id, TIMEOUT_SECONDS)


def campaign_argv(driver, copy, target, minutes, work, dictionary, directories):
    argv = [
        str(driver),
        f"--target_path={copy / 'darkraise-fuzz'}",
        f"--target_arg=run={target}",
        f"-timeout={unit_timeout(target)}",
        f"-max_len={MAX_LEN}",
        f"-max_total_time={minutes * 60}",
        "-print_final_stats=1",
        f"-artifact_prefix={work / 'findings'}/",
    ]
    if dictionary is not None:
        argv.append(f"-dict={dictionary}")
    return argv + [str(d) for d in directories]


def run_campaign(argv, log_path, timeout):
    """Runs libFuzzer with its output in the log; returns (exit status, seconds from INITED to exit)."""
    started = clock()
    inited = None
    # The log is a file, not a pipe: a straggling child holding the pipe open would hide the driver's exit.
    with open(log_path, "wb") as log, open(log_path, "rb") as tail:
        proc = start(argv, stdout=log, stderr=subprocess.STDOUT, env=heap_env())
        try:
            seen = b""
            deadline = time.monotonic() + timeout
            while True:
                status = proc.poll()
                if inited is None:
                    seen = seen[-16:] + tail.read()
                    if re.search(rb"\bINITED\b", seen):
                        inited = clock()
                if status is not None:
                    break
                if time.monotonic() > deadline:
                    print(f"run.py: the campaign ran past {timeout} s; stopping it", file=sys.stderr)
                    stop_group(proc)
                    status = proc.wait()
                    break
                time.sleep(0.1)
            ended = clock()
        finally:
            stop_group(proc)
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


def last_exception_line(text):
    lines = [line.strip() for line in text.splitlines() if EXCEPTION_LINE.search(line) and not STACK_FRAME.match(line)]
    causes = [line for line in lines if not TRAP_LINE.search(line)]
    return (causes or lines or [None])[-1]


def status_text(status):
    if status < 0:
        try:
            return f"replay ended by signal {signal.Signals(-status).name}"
        except ValueError:
            return f"replay ended by signal {-status}"
    return f"replay exited {status}"


def classify(published, target_id, work, log_text, report):
    """Replays each libFuzzer artifact uninstrumented, adding each to the report's findings or slow units at once."""
    executable = str(Path(published) / "darkraise-fuzz")
    for path in visible_files(work / "findings"):
        artifact = "slow-unit" if path.name.startswith("slow-unit-") else path.name.split("-", 1)[0]
        finding = {
            "kind": None,
            "artifactKind": artifact,
            "file": f"findings/{path.name}",
            "sha256": sha256_of(path),
            "message": None,
            "exceptionType": None,
            "stackTrace": None,
        }
        try:
            result = run_child([executable, "replay", target_id, str(path)], REPLAY_TIMEOUT, env=heap_env())
        except OSError as error:
            raise HarnessError(f"cannot run {executable} replay: {error}") from error
        if result.timed_out:
            finding.update(kind="hang", message=f"replay did not finish within {REPLAY_TIMEOUT} s")
        elif result.status == 0:
            if artifact == "slow-unit":
                report["slowUnits"].append({"file": finding["file"], "sha256": finding["sha256"]})
                continue
            finding.update(kind="unconfirmed", message=last_exception_line(log_text) or "replay passed")
        elif result.status == 1:
            lines = [line for line in result.stdout.splitlines() if line.strip()]
            try:
                verdict = json.loads(lines[-1])
            except (IndexError, ValueError) as error:
                raise HarnessError(f"darkraise-fuzz replay of {path.name} exited 1 with no verdict line") from error
            finding.update(kind=verdict["kind"], message=verdict.get("message"),
                           exceptionType=verdict.get("exceptionType"), stackTrace=verdict.get("stackTrace"))
        elif result.status == 2:
            raise HarnessError(f"darkraise-fuzz replay refused {path.name}: {result.stderr.strip()}")
        else:
            finding.update(kind="crash", message=status_text(result.status),
                           stackTrace="\n".join(result.stderr.splitlines()[-40:]))
        report["findings"].append(finding)


def merge(driver, copy, target_id, work, directories):
    """Minimises every input directory into an empty corpus/; returns (corpus file count, error)."""
    corpus = fresh(work / "corpus")
    argv = [str(driver), f"--target_path={copy / 'darkraise-fuzz'}", f"--target_arg=run={target_id}",
            f"-timeout={unit_timeout(target_id)}", "-merge=1", str(corpus), *(str(d) for d in directories)]
    with open(work / "libfuzzer.log", "ab") as log:
        log.write(b"\n--- merge ---\n")
        log.flush()
        try:
            result = run_child(argv, MERGE_TIMEOUT, env=heap_env(), stdout=log, stderr=subprocess.STDOUT)
        except OSError as error:
            raise HarnessError(f"the merge could not start: {error}") from error
    if result.timed_out:
        error = f"merge did not finish within {MERGE_TIMEOUT // 60} minutes"
    elif result.status != 0:
        error = f"merge exited {result.status}"
    else:
        return len(visible_files(corpus)), None
    shutil.rmtree(corpus, ignore_errors=True)
    return None, error


def ledger_line(report):
    return {
        "runId": report["runId"],
        "runAttempt": report["runAttempt"],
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
        "sourcePaths": report["sourcePaths"],
    }


def write_summary(path, report, notes=()):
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
    lines.extend(notes)
    with open(path, "a", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")


def fresh(directory):
    shutil.rmtree(directory, ignore_errors=True)
    directory.mkdir(parents=True)
    return directory


def write_report(work, report):
    with open(work / "fuzz-report.json", "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
        handle.write("\n")


def new_report(target, repo):
    return {
        "schemaVersion": 1,
        "target": target["id"],
        "runId": None,
        "runAttempt": None,
        "commit": git(repo, "rev-parse", "HEAD").strip(),
        "codeHash": code_hash(repo, target["sourcePaths"]),
        "sourcePaths": list(target["sourcePaths"]),
        "host": {"hostname": socket.gethostname(), "cpuModel": cpu_model(), "logicalCpus": os.cpu_count()},
        "startedAt": None,
        "seconds": None,
        "libFuzzerSeconds": None,
        "workers": 1,
        "execs": None,
        "featuresInit": None,
        "featuresFinal": None,
        "corpusUnits": None,
        "corpusIn": None,
        "corpusOut": None,
        "findings": [],
        "slowUnits": [],
        "versions": {
            "sharpfuzz": SHARPFUZZ_VERSION,
            "clang": first_line(["clang", "--version"]),
            "dotnet": first_line(["dotnet", "--version"]) if shutil.which("dotnet") else None,
        },
        "libFuzzerExit": None,
        "mergeError": None,
        "harnessError": None,
        "cancelled": False,
        "ledger": None,
    }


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
    shutil.rmtree(work / "corpus", ignore_errors=True)
    clean = sources_clean(repo, target["sourcePaths"])
    if not clean:
        print(f"run.py: uncommitted changes under {target['id']}'s source paths; no ledger line", file=sys.stderr)
    report = new_report(target, repo)
    try:
        return run_steps(args, target, minutes, repo, work, clean, report)
    except Cancelled as cancel:
        stop_all()
        report["cancelled"] = True
        report["ledger"] = None
        write_report(work, report)
        print(f"run.py: cancelled by {cancel}; partial report written", file=sys.stderr)
        return 2
    except Exception as error:
        stop_all()
        report["harnessError"] = str(error) if isinstance(error, HarnessError) else repr(error)
        try:
            write_report(work, report)
        except OSError as write_error:
            print(f"run.py: cannot write the report: {write_error}", file=sys.stderr)
        raise


def run_steps(args, target, minutes, repo, work, clean, report):
    self_test = bool(target["selfTest"])
    driver = build_driver(work)
    shutil.rmtree(work / "instrumented", ignore_errors=True)
    copy = instrument(args.published, args.sharpfuzz, target["instrumentPrefixes"], work)

    new = fresh(work / "new")
    fresh(work / "findings")
    directories = [new]
    dictionary = None
    report["corpusIn"] = 0
    if not self_test:
        store = repo / STORE / target["id"]
        committed = store / "corpus"
        seeds = fresh(work / "seeds")
        write_seeds(args.seeds, seeds, target["id"])
        directories += [committed, seeds]
        report["corpusIn"] = len(visible_files(committed)) + len(visible_files(seeds))
        if target["dictionary"]:
            dictionary = store / target["dictionary"]

    report["startedAt"] = utc_now()
    report["runId"] = os.environ.get("GITHUB_RUN_ID") or f"local-{report['startedAt']}"
    report["runAttempt"] = run_attempt()
    argv = campaign_argv(driver, copy, target["id"], minutes, work, dictionary, directories)
    status, seconds = run_campaign(argv, work / "libfuzzer.log", minutes * 60 + CAMPAIGN_GRACE)
    log_text = (work / "libfuzzer.log").read_text(encoding="utf-8", errors="replace")
    figures = parse_log(log_text)
    report.update(figures, seconds=seconds, libFuzzerExit=status)
    classify(args.published, target["id"], work, log_text, report)

    found = bool(report["findings"])
    ended = figures["libFuzzerSeconds"] is not None or found
    # A finding is evidence the instrumented code ran, whatever the log's figures say. Without one, time with no
    # executions or no features is not fuzzing. Flat features are kept: a corpus can already reach every feature.
    fed = found or (bool(figures["execs"]) and bool(figures["featuresFinal"]))
    notes = []
    if ended and not fed:
        print(f"run.py: no coverage feedback (execs {figures['execs']}, ft {figures['featuresInit']} -> "
              f"{figures['featuresFinal']}); no ledger line", file=sys.stderr)
    if ended and fed and not found and figures["featuresFinal"] == figures["featuresInit"]:
        notes.append(f"::warning::run.py: no new coverage (ft {figures['featuresFinal']})")
        print(notes[-1], file=sys.stderr)
    if ended and fed and not self_test and clean:
        report["ledger"] = ledger_line(report)
    write_report(work, report)
    if args.summary:
        write_summary(args.summary, report, notes)
    if not ended:
        raise HarnessError(f"libFuzzer exited {status} with no finding and no Done line")

    report["corpusOut"], report["mergeError"] = merge(driver, copy, target["id"], work, directories)
    write_report(work, report)
    if report["mergeError"]:
        print(f"run.py: {report['mergeError']}; corpusOut is null", file=sys.stderr)
        return 2
    return 1 if report["findings"] else 0


def parse_take(argv):
    parser = Parser(prog="run.py take")
    parser.add_argument("artifact")
    parser.add_argument("--repros", action="store_true")
    parser.add_argument("--store", default=str(ROOT / STORE))
    return parser.parse_args(argv)


def take(args):
    artifact = Path(args.artifact)
    try:
        with open(artifact / "fuzz-report.json", encoding="utf-8") as handle:
            report = json.load(handle)
    except (OSError, ValueError) as error:
        raise HarnessError(f"cannot read {artifact / 'fuzz-report.json'}: {error}") from error
    target = report.get("target") or ""
    if not TARGET_ID.fullmatch(target):
        raise HarnessError(f"the report's target {target!r} is not a target id")
    if report.get("cancelled"):
        raise HarnessError("the report is of a cancelled campaign")
    if target.startswith("self-test-"):
        raise HarnessError(f"{target} is a self-test target; its campaigns are not kept")
    ledger = report.get("ledger")
    if ledger is None:
        error = report.get("harnessError")
        raise HarnessError("the report has no ledger line" + (f" (harness error: {error})" if error else ""))
    if not valid_attempt(ledger.get("runAttempt")):
        raise HarnessError(f"runAttempt {ledger.get('runAttempt')!r} is not a positive integer")
    store = Path(args.store) / target
    campaigns = store / "campaigns.jsonl"
    if not campaigns.is_file():
        raise HarnessError(f"no store for {target!r}: {campaigns} does not exist")
    with open(campaigns, encoding="utf-8") as handle:
        numbered = [(number, json.loads(text)) for number, text in enumerate(handle, 1) if text.strip()]
    for number, line in numbered:
        if not valid_attempt(line.get("runAttempt")):
            raise HarnessError(f"{campaigns} line {number}: runAttempt {line.get('runAttempt')!r} is not a positive integer")
    lines = [line for _, line in numbered]
    taken = {(line.get("runId"), attempt_of(line)) for line in lines}
    if (ledger["runId"], attempt_of(ledger)) in taken:
        raise HarnessError(f"runId {ledger['runId']} attempt {attempt_of(ledger)} is already in {campaigns}")
    findings_dir = (artifact / "findings").resolve()
    sources = []
    for finding in report["findings"] if args.repros else []:
        if finding.get("kind") not in FINDING_KINDS:
            raise HarnessError(f"the finding kind {finding.get('kind')!r} is not one of {', '.join(FINDING_KINDS)}")
        source = (artifact / str(finding.get("file"))).resolve()
        if source.parent != findings_dir or not source.is_file():
            raise HarnessError(f"the finding {finding.get('file')!r} is not a file in the artifact's findings/")
        sources.append(source)
    corpus = artifact / "corpus"
    units = sorted(corpus.iterdir()) if corpus.is_dir() else []
    linked = [unit.name for unit in units if unit.is_symlink() or not unit.is_file()]
    if linked:
        raise HarnessError(f"the artifact's corpus/ holds entries that are not plain files: {', '.join(linked[:5])}")

    with open(campaigns, "a", encoding="utf-8") as handle:
        handle.write(json.dumps(ledger, separators=(",", ":")) + "\n")
    attempt = f" attempt {ledger['runAttempt']}" if ledger.get("runAttempt") is not None else ""
    print(f"run.py: appended {ledger['runId']}{attempt} to {campaigns}", file=sys.stderr)
    for finding, source in zip(report["findings"], sources):
        if antivirus_flags(source.read_bytes()):
            print(f"run.py: left {finding['file']} out: antivirus software deletes a file of its shape; "
                  "build its bytes in a test instead", file=sys.stderr)
            continue
        repro = store / "repros" / f"{finding['kind']}-{sha256_of(source)[:12]}"
        shutil.copyfile(source, repro)
        print(f"run.py: copied {finding['file']} to {repro}", file=sys.stderr)

    if not corpus.is_dir():
        print("run.py: the artifact has no corpus/; the store's corpus is unchanged", file=sys.stderr)
        return 0
    flagged = [unit for unit in units if antivirus_flags(unit.read_bytes())]
    if flagged:
        units = [unit for unit in units if unit not in flagged]
        print(f"run.py: left {len(flagged)} units out of the corpus: antivirus software deletes files of their "
              f"shape: {', '.join(unit.name for unit in flagged)}", file=sys.stderr)
    size = sum(p.stat().st_size for p in units)
    if size > CORPUS_CAP:
        print(f"run.py: the artifact's corpus/ holds {size} bytes, over the 8 MiB cap; the store's corpus is unchanged",
              file=sys.stderr)
        return 0
    for old in visible_files(store / "corpus"):
        old.unlink()
    for unit in units:
        shutil.copyfile(unit, store / "corpus" / unit.name)
    print(f"run.py: replaced {store / 'corpus'} with {len(units)} units ({size} bytes)", file=sys.stderr)
    return 0


def main(argv):
    previous = {sig: signal.signal(sig, on_signal) for sig in (signal.SIGTERM, signal.SIGINT)}
    try:
        if argv[:1] == ["take"]:
            return take(parse_take(argv[1:]))
        args = parse(argv)
        if args.tools:
            print(" ".join(TOOLS))
            return 0
        return campaign(args)
    except HarnessError as error:
        print(f"run.py: {error}", file=sys.stderr)
        return 2
    except Cancelled as cancel:
        stop_all()
        print(f"run.py: cancelled by {cancel}", file=sys.stderr)
        return 2
    except Exception as error:  # exit 1 means a finding, so any other failure is a harness error
        stop_all()
        print(f"run.py: harness error: {error!r}", file=sys.stderr)
        return 2
    finally:
        for sig, handler in previous.items():
            signal.signal(sig, handler)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
