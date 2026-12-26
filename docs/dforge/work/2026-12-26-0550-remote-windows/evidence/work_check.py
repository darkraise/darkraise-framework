"""Holds flows.md, gaps.md and planted.py of this plan to the code. About a second.

    python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --phase N
    python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --trial     (phase 1, on the trial branch)

--phase N demands:
  - every rule of contract.md stands in a flow;
  - every test that flows.md names as the draft's is a test in the tree (from phase 2 on);
  - every `level phase` under "To write" with a phase up to N has a test of its own of that level under "Written", and every gap up to N has one;
    a test is a method under [Fact] or [Theory] of the class that is named, in the folder that belongs to its level;
  - every test of the level vault, runner or port that flows.md or gaps.md names has a line in controls.md, `- Class.Method: <what would turn it red, and the control it
    carries>`, of at least 20 characters and unlike any other: nobody sees such a test fail here;
  - no other test of the half reaches Windows' Credential Manager than those of CredentialManagerTests (level vault) and RunnerCredentialTests,
    and off GitHub's runner DARKRAISE_CREDENTIAL_TESTS is not set and each test of the two stands as skipped in windows-tests.log, with that name
    as its reason. They are printed as NOT RUN HERE, so that nobody takes them for passed;
  - no time limit is above what it was in the commits that evidence/bases.txt names, the last ones of the parts this one stands on: that of a job
    or a step in .github/workflows and the `--timeout` of a test program there, those of tools/remote-check.sh, tools/ci-wait.sh and job_times.py. A new job or step has 15 minutes at most,
    and none that was there is taken away;
  - no test of the half names core's own tests, but for the surface rules that are linked;
  - from phase 4 on, every fault of planted.md with a phase up to N has its entry in planted.py, for the same tests.
--trial demands that evidence/trial.md names every test that failed in the two logs of the check, tests.log and windows-tests.log.
Exit 0 when all of it holds, 1 with one line for each thing that does not, 2 for bad arguments.
"""

import ast
import collections
import os
import pathlib
import re
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
WORK = HERE.parent
ROOT = WORK.parents[3]
CORE = ROOT / "tests/Darkraise.Core.Tests/Remote"
HALF = ROOT / "tests/Darkraise.Win32UI.Tests/Remote"
LOGS = [ROOT / "artifacts/remote-check" / name for name in ("tests.log", "windows-tests.log")]
LEVELS = {"fake", "real", "vault", "core", "runner", "port", "device"}
SWITCH = "DARKRAISE_CREDENTIAL_TESTS"
REAL_VAULT = re.compile(
    r"(?<!Assert\.Same\()\bCredentialVault\.(?:Session|Computer)\b(?!\.Persistence)"
    r"|new WindowsSecretStore\((?:\w+|\"[^\"]*\")\)(?!\.Vault)|new CredentialVault\(|\bCred(?:Read|Write|Delete|Enumerate)W?\("
)
TIMES = "docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py"
SCRIPTS = {
    "tools/remote-check.sh": r"(?:timeout -k \d+|--limit) (?P<value>[^\s]+) (?P<name>\S+ \S+)",  # by what runs under it
    "tools/ci-wait.sh": r"(?m)^(?P<name>limit)=(?P<value>\S+)",
    TIMES: r"\"(?P<name>[^\"]+)\": (?P<value>\d+\.\d+)|LIMITS\.get\(name, (?P<other>\d+\.\d+)\)",
}
NEW_LIMITS = {"tools/remote-check.sh": 300, "tools/ci-wait.sh": 1800}  # in seconds, as the scripts count; everywhere else 15 minutes
CREDENTIALS = ("CredentialManagerTests", "RunnerCredentialTests")
METHOD = re.compile(r"^    (?:public|internal) (?:static |async |unsafe )*[\w<>\[\], .?]+ (\w+)\(")


def tests_of(text):
    """The Class.Method of each method under [Fact] or [Theory]."""
    found, name, attributes, inside = set(), None, "", False
    for line in text.replace("\r\n", "\n").split("\n"):
        kind = re.match(r"(?:public|internal) (?:[a-z]+ )*class (\w+)", line)
        if kind:
            name = kind.group(1)
        elif re.match(r"    \[", line):
            attributes += line
            inside = not line.rstrip().endswith("]")
        elif inside:
            inside = line.strip() not in (")]", "]")
        else:
            method = METHOD.match(line)
            if method and name and re.search(r"\[(Fact|Theory)\b", attributes):
                found.add(f"{name}.{method.group(1)}")
            if line.strip() and not line.strip().startswith("//"):
                attributes = ""
    return found


def tree():
    """Each test with the levels it can stand for. The class's name says it of a runner test and of one that writes credentials."""
    places = {}
    for path in CORE.rglob("*.cs"):
        for test in tests_of(path.read_text(encoding="utf-8-sig")):
            places[test] = {"core"}
    for path in HALF.rglob("*.cs") if HALF.exists() else []:
        for test in tests_of(path.read_text(encoding="utf-8-sig")):
            name = test.split(".")[0]
            level = (
                {"runner", "port"} if name.startswith("Runner")
                else {"vault"} if name == "CredentialManagerTests"
                else {"device"} if "Hardware" in name
                else {"fake", "real"}
            )
            places[test] = places.get(test, set()) | level
    return places


def rows(path, form):
    for line in path.read_text(encoding="utf-8").split("\n"):
        cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
        if re.fullmatch(form, cells[0]):
            yield cells


def entries(cell):
    return [tuple(part.split()) for part in cell.split(";") if part.strip() not in ("", "-")]


def planted_entries():
    """The tests of each Fault("F12", …, ["Class.Method", …]) of planted.py, however it is laid out."""
    script, held = HERE / "planted.py", {}
    if script.exists():
        for node in ast.walk(ast.parse(script.read_text(encoding="utf-8"))):
            if isinstance(node, ast.Call) and getattr(node.func, "id", "") == "Fault" and len(node.args) > 1:
                if isinstance(node.args[0], ast.Constant) and isinstance(node.args[-1], ast.List):
                    held[node.args[0].value] = {test.value for test in node.args[-1].elts if isinstance(test, ast.Constant)}
    return held


def limits_of(path, text):
    """The time limits of one file, by a name that stays the same when only the number changes."""
    found, seen = {}, collections.Counter()
    if path in SCRIPTS:
        for match in re.finditer(SCRIPTS[path], text):
            name, value = match.groupdict().get("name") or "any other", match.group("value") or match.group("other")
            seen[name] += 1
            found[path, name, seen[name]] = float(value) if re.fullmatch(r"[\d.]+", value) else value
        return found
    job, step, inside = "", "", False
    for line in text.replace("\r\n", "\n").split("\n"):
        if re.match(r"\S", line):
            inside = line.startswith("jobs:")
        elif inside and (match := re.match(r"  ([\w-]+):\s*$", line)):
            job, step, seen = match.group(1), "", collections.Counter()
        elif inside and (match := re.match(r"      - (.+)", line)):
            seen[match.group(1)] += 1
            step = f"{match.group(1)} #{seen[match.group(1)]}"
        if inside and (match := re.match(r"(?:    |        |      - )timeout-minutes: (.+?)\s*$", line)):
            where = "" if line.startswith("    t") else step
            value = match.group(1)
            found[path, job, where] = float(value) if value.isdigit() else value
        elif inside and (match := re.search(r"--timeout (\d+)s?\b", line)):  # what a step gives its test program
            seen[step, "--timeout"] += 1
            found[path, job, f"{step} --timeout #{seen[step, '--timeout']}"] = int(match.group(1)) / 60
        elif inside and line.startswith("  ") and job:
            found.setdefault((path, job, ""), None)  # a job without a limit of its own has GitHub's 360 minutes
    return found


def git(*arguments):
    run = subprocess.run(["git", "-C", str(ROOT), *arguments], capture_output=True, encoding="utf-8")
    return run.stdout if run.returncode == 0 else None


def check_limits():
    bad, new, before, counts = [], [], {}, collections.defaultdict(list)
    commits = [line.split()[0] for line in (HERE / "bases.txt").read_text(encoding="utf-8").split("\n") if line[:1].isalnum()]
    number = lambda value: 360.0 if value is None else value
    for commit in commits:
        names = git("ls-tree", "--name-only", commit, ".github/workflows/")
        if names is None:
            return [f"bases.txt: there is no commit {commit}"], ""
        for path in [*names.split(), *SCRIPTS]:
            old = limits_of(path, git("show", f"{commit}:{path}") or "")
            counts[path].append(len(old))
            for key, value in old.items():
                if key not in before or isinstance(value, str) or number(value) > number(before[key]):
                    before[key] = value
    files = [f".github/workflows/{path.name}" for path in sorted((ROOT / ".github/workflows").glob("*.yml"))]
    for path in [*files, *SCRIPTS]:
        text = (ROOT / path).read_text(encoding="utf-8")
        now = limits_of(path, text)
        most = NEW_LIMITS.get(path, 15)
        for key, value in now.items():
            where = " / ".join(str(part) for part in key if part != "")
            if key not in before:
                new.append(f"{where}: {value}")
                if isinstance(value, str) or number(value) > most:
                    bad.append(f"the new limit {where} is {number(value)}, above {most}: make it faster or split it")
            elif value != before[key] and (isinstance(value, str) or isinstance(before[key], str) or number(value) > number(before[key])):
                bad.append(f"the limit {where} was raised from {number(before[key])} to {number(value)}: make it faster or split it")
        if path in SCRIPTS and len(now) < min(counts[path], default=0):
            bad.append(f"{path} has fewer time limits than before")
        for key, value in before.items():
            step = re.sub(r" #\d+(?: --timeout #\d+)?$", "", str(key[2]))
            if key[0] == path and key not in now and path not in SCRIPTS and step and f"      - {step}\n" in text.replace("\r\n", "\n"):
                bad.append(f"the limit {' / '.join(key)}, {value}, was taken away")
    return bad, "".join(f"\nnew limit: {line}" for line in new)


def check_vault(places):
    """No other test reaches the Credential Manager, and on a PC that has not said yes none of these has run."""
    bad = []
    for path in sorted(HALF.rglob("*.cs")) if HALF.exists() else []:
        if path.stem not in CREDENTIALS:
            for match in REAL_VAULT.finditer(path.read_text(encoding="utf-8-sig")):
                bad.append(f"{path.name} reaches the real Credential Manager ('{match.group(0)}'): that is for {CREDENTIALS[0]}")
    vault = sorted(test for test in places if test.split(".")[0] in CREDENTIALS)
    if os.environ.get(SWITCH) and os.environ.get("GITHUB_ACTIONS") != "true":
        bad.append(f"{SWITCH} is set on this PC, and the owner has not said yes to that (question 4 of the plan): unset it")
    if not vault or os.environ.get("GITHUB_ACTIONS") == "true":
        return bad, ""
    log = LOGS[1].read_text(encoding="utf-8", errors="replace") if LOGS[1].exists() else ""
    skipped = {match.group(1) for match in re.finditer(rf"^skip \S*?(\w+\.\w+)(?=[(:]).*{SWITCH}", log, re.M)}
    for test in vault:
        if test not in skipped:
            bad.append(f"'{test}' is not skipped in {LOGS[1].name} for want of {SWITCH}: run the whole half with it unset")
    named = [test for test in vault if test in skipped]
    said = f"\nNOT RUN HERE, so not passed: {len(named)} of {len(vault)} tests of the Credential Manager skipped without {SWITCH}; CI's job remote-windows runs them"
    return bad, said + "".join(f"\n  skipped {test}" for test in named)


def check(phase, places):
    bad, rules = [], set()

    def judge(where, level, test):
        if level not in LEVELS:
            bad.append(f"{where}: no level '{level}'")
        elif test not in places:
            bad.append(f"{where}: there is no test '{test}'")
        elif level not in places[test]:
            bad.append(f"{where}: '{test}' is no {level} test")
        else:
            return True
        return False

    count, found, remote = 0, {}, set()
    for cells in rows(WORK / "flows.md", r"[A-Z]\d+"):
        if len(cells) != 6:
            bad.append(f"{cells[0]}: {len(cells)} cells in place of 6")
            continue
        flow, _, held, draft, wanted, written = cells
        rules.update(part.strip() for part in held.split(","))
        there = set()
        for entry in entries(draft) if phase >= 2 else []:
            judge(flow, *entry)
            there.add(entry[-1])
            if entry[0] == "vault":
                remote.add(entry[-1])
        have = {}
        for entry in entries(written):
            if len(entry) != 2:
                bad.append(f"{flow}: '{' '.join(entry)}' is not 'level Class.Method'")
            elif entry[1] in there:
                bad.append(f"{flow}: '{entry[1]}' is the draft's and proves nothing new")
            elif judge(flow, *entry):
                have.setdefault(entry[0], set()).add(entry[1])
                if entry[0] in ("runner", "port", "vault"):
                    remote.add(entry[1])
        found[flow] = [test for tests in have.values() for test in tests]
        needed = {}
        for level, at in (part.split() for part in wanted.split(",") if part.strip() not in ("", "-")):
            needed[level] = needed.get(level, 0) + (int(at) <= phase)
        for level, number in needed.items():
            count += number
            if len(have.get(level, ())) < number:
                bad.append(f"{flow}: {level} has {len(have.get(level, ()))} of {number} tests to write")
    for cells in rows(WORK / "gaps.md", r"N\d+"):
        gap, _, _, at, tests = cells
        named = [test.strip() for test in tests.split(";") if test.strip()]
        found[gap] = named
        for test in named:
            if test not in places:
                bad.append(f"{gap}: there is no test '{test}'")
            elif places[test] & {"runner", "vault"}:
                remote.add(test)
        if int(at) <= phase:
            count += 1
            if not named:
                bad.append(f"{gap}: no test")
    for rule in re.findall(r"^(\d+[a-z]?)\. ", (WORK / "contract.md").read_text(encoding="utf-8"), re.M):
        if rule not in rules:
            bad.append(f"rule {rule} stands in no flow")
    for path in HALF.rglob("*.cs") if HALF.exists() else []:
        for name in re.findall(r"\bDarkraise\.Tests(?:;|\.(?!Remote\.Guards\b)[A-Z][\w.]*)", path.read_text(encoding="utf-8-sig")):
            bad.append(f"{path.name} names {name}, which the real Darkraise.Win32UI.Tests does not have")
    controls = HERE / "controls.md"
    said = dict(re.findall(r"^- (\w+\.\w+): (.+)$", controls.read_text(encoding="utf-8") if controls.exists() else "", re.M))
    for test in sorted(remote):
        if len(said.get(test, "")) < 20:
            bad.append(f"controls.md does not say what would turn red {test}")
        elif list(said.values()).count(said[test]) > 1:
            bad.append(f"controls.md says the same of {test} and another test")
    try:
        planted, faults = planted_entries(), 0
    except SyntaxError as error:
        return bad + [f"planted.py is no Python: line {error.lineno}: {error.msg}"], "stopped there"
    for cells in rows(HERE / "planted.md", r"F\d+"):
        fault, _, _, tests, at = cells
        if int(at) > phase:
            continue
        named = re.findall(r"\w+\.\w+", tests)
        for row in re.findall(r"\b[A-Z]\d+\b", tests):
            named += [test for test in found[row] if not places.get(test, set()) & {"runner", "vault"}]  # those skip where planted.py runs
        faults += 1
        if fault not in planted:
            bad.append(f"{fault}: planted.py has no entry")
        for test in named:
            if fault in planted and test not in planted[fault]:
                bad.append(f"{fault}: planted.py does not name '{test}'")
            if test not in places:
                bad.append(f"{fault}: there is no test '{test}'")
        if not named:
            bad.append(f"{fault}: names no test")
    vault, not_run = check_vault(places) if phase >= 2 else ([], "")
    limits, new = check_limits()
    return bad + vault + limits, f"up to phase {phase}: {count} tests to write and {faults} planted faults looked at{new}{not_run}"


def trial():
    listed, failed = (HERE / "trial.md").read_text(encoding="utf-8"), set()
    for path in LOGS:
        log = path.read_text(encoding="utf-8", errors="replace")
        failed |= {match.group(1) for match in re.finditer(r"^FAIL \S*?(\w+\.\w+)(?=[( ])", log, re.M)}
    return [f"trial.md does not name '{test}'" for test in sorted(failed) if test not in listed], f"{len(failed)} failed tests"


def main():
    arguments = sys.argv[1:]
    if arguments == ["--trial"]:
        bad, said = trial()
    elif len(arguments) == 2 and arguments[0] == "--phase" and arguments[1].isdigit():
        bad, said = check(int(arguments[1]), tree())
    else:
        print(__doc__, file=sys.stderr)
        return 2
    print("\n".join(bad + [said]))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
