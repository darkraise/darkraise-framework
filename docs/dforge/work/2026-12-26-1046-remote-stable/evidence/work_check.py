"""Holds flows.md, gaps.md, planted.md and controls.md of this plan to the code. A few seconds.

    python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --phase N
    python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --trial     (phase 1, on the trial branch)

What --phase N and --trial demand stands in the head of part 8's work_check.py, whose rules these are, over the files of this folder; from
part 9's come the switches that are left and the time limits. This part's own:
  - the level `py`, `file.Class.test_name` below tools/tests, and the level `job`, `<job>: <scenario, option or row>`, of which only the form
    is held, and that the name stands in the sources of the samples, in tools/remote/sample.py or in rows.json;
  - `ci` is also a test of the benchmark rows and one of the Windows half;
  - every `server` and `linux` test that flows.md names has its line in controls.md, from the first phase on;
  - no switch of planted.py is left in the samples either, and no run of it was killed;
  - the working papers of rule 15 are there, and each type with a changed line is named in the plan's table or in section A of contract.md;
  - the time limits of the workflows are those of BASE or lower; the places of NEW are new, each within its number (rule 22, D9).
Exit 0 when all of it holds, 1 with one line for each thing that does not, 2 for bad arguments.
"""

import re
import subprocess
import sys

sys.dont_write_bytecode = True
from planted import HERE, PART_9, load, machinery  # noqa: E402

WORK = HERE.parent
# The highest time limits that may stand are those of this commit. Phase 1 sets it to the commit that it merged.
BASE = "108f7fd20"
# A job or step that was split or renamed, as part 9's work_check.py says.
MOVED = {}
# Decision 5 of the plan. On a no phase 15 sets it to False and strikes V1 to V4 and the gap of rule 23: nothing asks for that rule then.
SECOND_SAMPLE = True
# The places that this part brings, from the phase on, with the highest limit each may have (rules 22 and 23).
NEW = {
    "portable-tests.yml: remote-sample": (2, 15),
    "portable-tests.yml: remote-sample, Publish the Remote sample": (2, 7),
    "portable-tests.yml: remote-sample, Remote sample (linux-x64)": (2, 4),
    "portable-tests.yml: remote-sample-windows": (15, 15),
    "portable-tests.yml: remote-sample-windows, Publish the Windows sample": (15, 7),
    "portable-tests.yml: remote-sample-windows, Windows sample (win-x64)": (15, 3),
}
if not SECOND_SAMPLE:
    NEW = {place: limit for place, limit in NEW.items() if "remote-sample-windows" not in place}
# The working papers of rule 15, from the phase on that writes them, and the types that the table names in other words, with their row.
PAPERS = {"public-api": 4, "public-api-windows": 15}
IN_OTHER_WORDS = {"Socks5Route": 17, "HttpConnectRoute": 17}
# Where the name of a `job` entry has to stand, in quotes: files or patterns below the root.
SAMPLES = ["samples/Darkraise.Remote.*/**/*.cs", "tools/remote/sample.py"]
JOBS = {"remote-sample": SAMPLES, "remote-sample-windows": ["tools/remote/windows_sample.py"], "bench": ["tests/Darkraise.Benchmarks/rows.json"]}

part_9 = load("work_check", PART_9)  # it takes HERE and load from the planted.py beside this file, so it looks at this folder
part_9.BASE = BASE
part_8 = part_9.part_8
ROOT = part_8.ROOT


def entries(cell):
    """`level test` as two parts, whatever stands in the second one."""
    return [tuple(part.strip().partition(" ")[::2]) for part in cell.split(";") if part.strip() not in ("", "-")]


def flows():
    return [cells for cells in part_8.rows(WORK / "flows.md", r"[A-Z]\d+") if len(cells) == 6]


def python_tests():
    for path in sorted((ROOT / "tools/tests").glob("test_*.py")):
        name = None
        for line in path.read_text(encoding="utf-8").splitlines():
            if kind := re.match(r"class (\w+)", line):
                name = kind[1]
            elif name and (method := re.match(r"    (?:async )?def (test_\w+)\(", line)):
                yield f"{path.stem}.{name}.{method[1]}"


def places():
    """Part 8's tree, and what it does not look at: benchmark rows, the Windows half, Python tests, the names that a job has."""
    found = part_8.tree()
    folders = [ROOT / "tests/Darkraise.Tests/Benchmarks", ROOT / "tests/Darkraise.Acceptance.Tests"]
    files = [path for folder in folders for path in folder.rglob("*.cs") if not {"bin", "obj"} & set(path.parts)]
    files += [path for path in (ROOT / "tests/Darkraise.Win32UI.Tests").rglob("*.cs") if "Remote" in str(path)]
    for path in files:
        for test in part_8.tests_of(path.read_text(encoding="utf-8-sig")):
            found.setdefault(test, {"ci"})
    found.update(dict.fromkeys(python_tests(), {"py"}))
    texts = {}
    for cells in flows():
        for level, named in entries(cells[3]) + entries(cells[5]):
            job, _, name = named.partition(": ")
            if level == "job" and job in JOBS and name:
                if job not in texts:
                    sources = [path for pattern in JOBS[job] for path in sorted(ROOT.glob(pattern))]
                    texts[job] = "\n".join(path.read_text(encoding="utf-8-sig") for path in sources)
                if f'"{name}"' in texts[job]:
                    found[named] = {"job"}
    return found


def forms():
    """What is wrong in the cells whatever the phase: an unknown level, or a job that has none of its forms."""
    levels = part_8.LEVELS
    for cells in flows():
        for level, named in entries(cells[3]) + entries(cells[5]):
            if level not in levels:
                yield f"{cells[0]}: no level '{level}'"
            elif level == "job" and not re.fullmatch(rf"(?:{'|'.join(JOBS)}): \S+", named):
                yield f"{cells[0]}: '{named}' is not '<job>: <name>', the job one of {', '.join(JOBS)}"
        for part in cells[4].split(","):
            if part.strip() not in ("", "-") and not re.fullmatch(rf"(?:{'|'.join(sorted(levels))}) \d+", part.strip()):
                yield f"{cells[0]}: '{part.strip()}' under To write is not 'level phase'"


def controls():
    said = dict(re.findall(r"^- (\w+\.\w+): (.+)$", (HERE / "controls.md").read_text(encoding="utf-8"), re.M))
    for cells in flows():
        for level, test in entries(cells[3]) + entries(cells[5]):
            if level in ("server", "linux") and len(said.get(test, "")) < 20:
                yield f"controls.md does not say what is put right in the twin of {test}"


def switches_left():
    yield from part_9.switches_left()
    for where, place in (("the files hold", []), ("the last commit holds", ["HEAD"])):
        command = ["git", "grep", "-l", *([] if place else ["--untracked"]), "-e", "Planted.On(", *place, "--", "samples"]
        for name in subprocess.run(command, cwd=ROOT, capture_output=True, text=True).stdout.splitlines():
            yield f"{where} a switch of planted.py: {name.removeprefix('HEAD:')}. Start planted.py once more, which puts its files back"
    if machinery.KEPT.exists():
        yield f"a run of planted.py was killed: {machinery.KEPT.relative_to(ROOT).as_posix()} is there. Start it once more"


def limits(phase, **reading):
    """Part 9's guard, but for the places of NEW, and those held to their own numbers."""
    for line in part_9.limits_raised(moved=MOVED, **reading):
        if not any(line.startswith(f"the time limit of {place} is new.") for place in NEW):
            yield line
    read_now = reading.get("read_now", lambda name: (ROOT / name).read_text(encoding="utf-8"))
    for place, (since, most) in NEW.items():
        name, _, inside = place.partition(": ")
        limit = part_9.limits(read_now(f"{part_9.WORKFLOWS}/{name}")).get(inside)
        if limit is None and phase >= since:
            yield f"{place} has no time limit, or is not there; it may have {most} minutes"
        elif limit is not None and not (limit.isdigit() and int(limit) <= most):
            yield f"the time limit of {place} is {limit} and may be {most} at most. Make it faster (D9)"


def papers(phase, here=HERE):
    """What changed since the first state of each working paper, held to the names that the owner ruled on."""
    plan, contract = ((WORK / name).read_text(encoding="utf-8") for name in ("plan.md", "contract.md"))
    ruled = plan.split("## Every public name that is ruled on")[1].split("## Design decisions")[0] + contract.split("## A. ")[1].split("## B. ")[0]
    known = set(re.findall(r"\w+", ruled)) | set(IN_OTHER_WORDS)
    for paper, since in PAPERS.items():
        files = [here / f"{paper}-before.txt", here / f"{paper}.txt"]
        if phase < since:
            continue
        if lost := [path.name for path in files if not path.exists() or not path.read_text(encoding="utf-8").strip()]:
            yield f"{' and '.join(lost)}: not there, or empty. Phase {since} and every one after it writes it (rule 15)"
            continue
        before, now = (set(path.read_text(encoding="utf-8").splitlines()) for path in files)
        for line in sorted(before ^ now):
            if re.split(r"[ `]", line)[0].rsplit(".", 1)[-1] not in known:
                yield f"{paper}.txt: {'gone' if line in before else 'new'}, and its type is in no row of the table: {line}"


def check(phase, **reading):
    found = places()
    part_8.LEVELS = part_8.LEVELS | {"py", "job"}
    part_8.entries = entries
    if wrong := [*forms()]:
        return wrong, "stopped there: mend the table first"
    bad, said = part_8.check(phase, found)
    bad = [line for line in bad if SECOND_SAMPLE or line != "rule 23 stands in no flow"]
    return [*dict.fromkeys([*bad, *controls(), *switches_left(), *papers(phase), *limits(phase, **reading)])], said


def trial():
    for needed in (ROOT / "artifacts/remote-check/tests.log", HERE / "trial.md"):
        if not needed.exists():
            return [f"{needed.relative_to(ROOT).as_posix()} is not there"], "nothing was looked at"
    return part_8.trial()


def main():
    arguments = sys.argv[1:]
    if arguments == ["--trial"]:
        bad, said = trial()
    elif len(arguments) == 2 and arguments[0] == "--phase" and arguments[1].isdigit():
        bad, said = check(int(arguments[1]))
    else:
        print(__doc__, file=sys.stderr)
        return 2
    print("\n".join(bad + [said]))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
