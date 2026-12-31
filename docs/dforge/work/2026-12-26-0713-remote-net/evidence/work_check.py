"""Holds contract.md, flows.md, gaps.md and planted.py of this plan to the code. About a second.

    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --phase N
    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --trial     (phase 1, on the trial branch)
    python docs/dforge/work/2026-12-26-0713-remote-net/evidence/work_check.py --plan      (the tables alone, before anything is built)

--phase N demands:
  - every rule of contract.md stands in a flow, and every rule that a flow or a gap names stands in contract.md;
  - every test that flows.md names under "There" is a test in the tree (from phase 2 on);
  - every `level phase` under "To write" with a phase up to N has a test of its own of that level under "Written", and every gap up to N has one;
    a test is a method under [Fact] or [Theory] of the class that is named; one of level `wire` stands in a file that uses a real server or
    the system's pipes (WIRE), and one of level `ci` in a file that starts a second process (CHILD) or among the fuzz tests;
  - every fault of planted.md with a phase up to N has its entry in planted.py, for the same tests (from phase 2 on);
  - every rule has words behind "Changelog:", which CHANGELOG.md has from its phase on, and a row in the plan's table of what a caller can
    notice, or it says that it is unseen and has neither.
--trial demands that evidence/trial.md names every test that failed in artifacts/net-check/trial.log, the copy of tests.log that phase 1
makes right after the whole run on the trial branch.
Exit 0 when all of it holds, 1 with one line for each thing that does not, 2 for bad arguments.
"""

import ast
import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
WORK = HERE.parent
ROOT = WORK.parents[3]
SUITE = ROOT / "tests/Darkraise.Core.Tests"
XUNIT = [ROOT / "tests/Darkraise.Tests", ROOT / "tests/Darkraise.Acceptance.Tests"]
LEVELS = {"unit", "wire", "ci"}
WIRE = re.compile(r"\b(LoopbackServer|HttpListener|HttpSite|AnonymousPipe\w*)\b")
CHILD = re.compile(r"\bChildPeer\b")
misplaced = []  # files that start a second process and are not named for it, so that the quick check would compile them
METHOD = re.compile(r"^    (?:public|internal) (?:static |async |unsafe )*[\w<>\[\], .?]+ (\w+)\(")
RULE = r"[A-Z]+\d+[a-z]?"


def tests_of(text):
    """The Class.Method of each method under [Fact] or [Theory]."""
    found, name, attributes, inside = set(), None, "", False
    for line in text.replace("\r\n", "\n").split("\n"):
        kind = re.match(r"(?:public|internal) (?:[a-z]+ )*class (\w+)", line)
        if kind:
            name = kind.group(1)
        elif re.match(r"    \[", line):
            attributes += line
            inside = not re.sub(r"\]\s*//.*", "]", line).rstrip().endswith("]")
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
    misplaced.clear()
    for area in ("Net", "Telegram", "Crawling"):
        for path in (SUITE / area).rglob("*.cs"):
            text = path.read_text(encoding="utf-8-sig")
            if CHILD.search(text) and path.name != "ChildPeer.cs" and not path.name.endswith("ProcessTests.cs"):
                misplaced.append(path.name)
            for test in tests_of(text):
                places[test] = {"ci"} if CHILD.search(text) else {"unit", "wire"} if WIRE.search(text) else {"unit"}
    for folder in XUNIT:
        for path in folder.rglob("*.cs"):
            if not {"bin", "obj"} & set(path.parts) and "Fuzz" in str(path):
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


def rules():
    """Each rule of contract.md: its phase, the words that the changelog has to have, and whether it says that nobody can notice it."""
    text = (WORK / "contract.md").read_text(encoding="utf-8")
    found = {}
    for rule, phase, body in re.findall(rf"(?ms)^- \*\*({RULE})\*\* \(phase (\d+)\)(.*?)(?=^- \*\*|^#|\Z)", text):
        said = re.search(r"Changelog: (\"[^\"]+\"(?:, \"[^\"]+\")*)", " ".join(body.split()))
        found[rule] = (int(phase), re.findall(r"\"([^\"]+)\"", said.group(1)) if said else [], "**Unseen." in body)
    return found


def planted_entries():
    """The tests of each Fault("F12", …, ["Class.Method", …]) of planted.py, however it is laid out."""
    script, held = HERE / "planted.py", {}
    for node in ast.walk(ast.parse(script.read_text(encoding="utf-8"))):
        if isinstance(node, ast.Call) and getattr(node.func, "id", "") == "Fault" and len(node.args) > 1:
            if isinstance(node.args[0], ast.Constant) and isinstance(node.args[-1], ast.List):
                held.setdefault(node.args[0].value, set()).update(t.value for t in node.args[-1].elts if isinstance(t, ast.Constant))
    return held


def check(phase, places):
    """phase 0: the tables alone."""
    bad, known, stands = [], rules(), set()
    bad += [f"{name} starts a second process, so its name has to end with ProcessTests.cs" for name in misplaced]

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

    count, found = 0, {}
    for cells in rows(WORK / "flows.md", r"[A-Z]\d+"):
        if len(cells) != 6:
            bad.append(f"{cells[0]}: {len(cells)} cells in place of 6")
            continue
        flow, _, held, draft, wanted, written = cells
        named = {part.strip() for part in held.split(",") if part.strip() not in ("", "-")}
        stands |= named
        bad += [f"{flow}: contract.md has no rule '{rule}'" for rule in sorted(named - set(known))]
        there = set()
        for entry in entries(draft):
            if len(entry) != 2 or entry[0] not in LEVELS:
                bad.append(f"{flow}: '{' '.join(entry)}' is not 'level Class.Method'")
                continue
            there.add(entry[1])
            if phase >= 2:
                judge(flow, *entry)
        have = {}
        for entry in entries(written):
            if len(entry) != 2:
                bad.append(f"{flow}: '{' '.join(entry)}' is not 'level Class.Method'")
            elif entry[1] in there:
                bad.append(f"{flow}: '{entry[1]}' stands under There and proves nothing new")
            elif judge(flow, *entry):
                have.setdefault(entry[0], set()).add(entry[1])
        found[flow] = [test for tests in have.values() for test in tests]
        needed = {}
        for level, at in (part.split() for part in wanted.split(",") if part.strip() not in ("", "-")):
            if level not in LEVELS:
                bad.append(f"{flow}: no level '{level}'")
            needed[level] = needed.get(level, 0) + (int(at) <= phase)
        if not there and not needed:
            bad.append(f"{flow}: no test proves it and none is to be written")
        for level, number in needed.items():
            count += number
            if len(have.get(level, ())) < number:
                bad.append(f"{flow}: {level} has {len(have.get(level, ()))} of {number} tests to write")
    for cells in rows(WORK / "gaps.md", r"N\d+"):
        if len(cells) != 5:
            bad.append(f"{cells[0]}: {len(cells)} cells in place of 5")
            continue
        gap, rule, _, at, tests = cells
        if rule != "-":
            bad += [f"{gap}: contract.md has no rule '{one.strip()}'" for one in rule.split(",") if one.strip() not in known]
        named = [test.strip() for test in tests.split(";") if test.strip()]
        found[gap] = named
        bad += [f"{gap}: there is no test '{test}'" for test in named if test not in places]
        if int(at) <= phase:
            count += 1
            if not named:
                bad.append(f"{gap}: no test")
    bad += [f"rule {rule} stands in no flow" for rule in sorted(set(known) - stands)]
    log = " ".join((ROOT / "CHANGELOG.md").read_text(encoding="utf-8-sig").split())
    for rule, (at, said, unseen) in known.items():
        if bool(said) == unseen:
            bad.append(f"rule {rule}: contract.md has to give it changelog words or call it unseen, one of the two")
        bad += [f"rule {rule}: CHANGELOG.md does not say '{words}'" for words in said if at <= phase and words not in log]
    noticed = (WORK / "plan.md").read_text(encoding="utf-8").split("**What a caller can notice.**")[-1].split("## Design decisions")[0]
    listed = {rule for row in noticed.split("\n") if row.startswith("| ") for rule in re.findall(rf"\b{RULE}\b", row.split("|")[1])}
    for rule, (_, _, unseen) in known.items():
        if (rule in listed) == unseen:
            bad.append(f"rule {rule}: {'unseen, but' if unseen else 'not'} in the table of what a caller can notice")
    try:
        planted, faults = planted_entries(), 0
    except SyntaxError as error:
        return bad + [f"planted.py is no Python: line {error.lineno}: {error.msg}"], "stopped there"
    for cells in rows(HERE / "planted.md", r"F\d+"):
        if len(cells) != 5:
            bad.append(f"{cells[0]}: {len(cells)} cells in place of 5")
            continue
        fault, rule, _, tests, at = cells
        bad += [f"{fault}: contract.md has no rule '{one.strip()}'" for one in rule.split(",") if one.strip() not in known]
        named = re.findall(r"\w+\.\w+", tests)
        for row in re.findall(r"\b[A-Z]\d+\b", re.sub(r"\w+\.\w+", "", tests)):
            if row not in found:
                bad.append(f"{fault}: there is no row {row}")
            elif int(at) <= phase:
                named += found[row]
        if int(at) > phase:
            continue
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
    return bad, f"up to phase {phase}: {len(known)} rules, {count} tests to write and {faults} planted faults looked at"


def trial():
    kept = ROOT / "artifacts/net-check/trial.log"
    log = kept.read_text(encoding="utf-8", errors="replace") if kept.exists() else ""
    if not re.search(r"\b\d+ passed\b|\bpassed: \d+|\btotal: \d+", log):
        return ["artifacts/net-check/trial.log is missing or is no whole run"], "nothing looked at"
    listed = (HERE / "trial.md").read_text(encoding="utf-8")
    failed = {match.group(1) for match in re.finditer(r"^FAIL \S*?(\w+\.\w+)(?=[( ])", log, re.M)}
    return [f"trial.md does not name '{test}'" for test in sorted(failed) if test not in listed], f"{len(failed)} failed tests"


def main():
    arguments = sys.argv[1:]
    if arguments == ["--trial"]:
        bad, said = trial()
    elif arguments == ["--plan"]:
        bad, said = check(0, tree())
    elif len(arguments) == 2 and arguments[0] == "--phase" and arguments[1].isdigit():
        bad, said = check(int(arguments[1]), tree())
    else:
        print(__doc__, file=sys.stderr)
        return 2
    print("\n".join(bad + [said]))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
