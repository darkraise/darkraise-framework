"""Holds flows.md, gaps.md and planted.py of this plan to the code. About a second.

    python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/work_check.py --phase N
    python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/work_check.py --trial     (phase 1, on the trial branch)

--phase N demands:
  - every rule of contract.md stands in a flow;
  - every test that flows.md names as the draft's is a test in the tree (from phase 2 on);
  - every `level phase` under "To write" with a phase up to N has a test of its own of that level under "Written", and every gap up to N has one;
    a test is a method under [Fact] or [Theory] of the class that is named, in the folder that belongs to its level;
  - every test under "Written" of the level server or linux, and from phase 10 on the draft's server tests too, has a line in controls.md,
    `- Class.Method: <what is put right in the twin>`, of at least 20 characters and unlike any other;
  - from phase 4 on, every fault of planted.md with a phase up to N has its entry in planted.py, for the same tests.
--trial demands that evidence/trial.md names every test that failed in artifacts/remote-check/tests.log.
Exit 0 when all of it holds, 1 with one line for each thing that does not, 2 for bad arguments.
"""

import ast
import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
WORK = HERE.parent
ROOT = WORK.parents[3]
SUITE = ROOT / "tests/Darkraise.Core.Tests/Remote"
XUNIT = [ROOT / "tests/Darkraise.Tests", ROOT / "tests/Darkraise.Acceptance.Tests"]
LEVELS = {"unit", "peer", "tool", "linux", "server", "ci"}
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
    """Each test with the levels it can stand for."""
    places = {}
    for path in SUITE.rglob("*.cs"):
        level = {"server"} if "Behaviour" in path.parts else LEVELS - {"server", "ci"}
        for test in tests_of(path.read_text(encoding="utf-8-sig")):
            places[test] = level
    for folder in XUNIT:
        for path in folder.rglob("*.cs"):
            if not {"bin", "obj"} & set(path.parts) and ("Remote" in str(path) or "Fuzz" in str(path)):
                for test in tests_of(path.read_text(encoding="utf-8-sig")):
                    places.setdefault(test, {"ci"})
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
            if phase >= 10 and entry[0] == "server":
                remote.add(entry[-1])
        have = {}
        for entry in entries(written):
            if len(entry) != 2:
                bad.append(f"{flow}: '{' '.join(entry)}' is not 'level Class.Method'")
            elif entry[1] in there:
                bad.append(f"{flow}: '{entry[1]}' is the draft's and proves nothing new")
            elif judge(flow, *entry):
                have.setdefault(entry[0], set()).add(entry[1])
                if entry[0] in ("server", "linux"):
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
        if int(at) <= phase:
            count += 1
            if not named:
                bad.append(f"{gap}: no test")
    for rule in re.findall(r"^(\d+[a-z]?)\. ", (WORK / "contract.md").read_text(encoding="utf-8"), re.M):
        if rule not in rules:
            bad.append(f"rule {rule} stands in no flow")
    said = dict(re.findall(r"^- (\w+\.\w+): (.+)$", (HERE / "controls.md").read_text(encoding="utf-8"), re.M))
    for test in sorted(remote):
        if len(said.get(test, "")) < 20:
            bad.append(f"controls.md does not say what is put right in the twin of {test}")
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
            named += found[row]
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
    return bad, f"up to phase {phase}: {count} tests to write and {faults} planted faults looked at"


def trial():
    log = (ROOT / "artifacts/remote-check/tests.log").read_text(encoding="utf-8", errors="replace")
    listed = (HERE / "trial.md").read_text(encoding="utf-8")
    failed = {match.group(1) for match in re.finditer(r"^FAIL \S*?(\w+\.\w+)(?=[( ])", log, re.M)}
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
