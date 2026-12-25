"""Holds flows.md, gaps.md, planted.md and controls.md of this plan to the code. About a second.

    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/work_check.py --phase N
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/work_check.py --trial     (phase 1, on the trial branch)

What --phase N and --trial demand stands in the head of part 8's work_check.py, whose rules these are, over the files of this folder. Four
things are this part's own:
  - the draft's server tests need their line in controls.md from phase SERVERS on;
  - no switch of planted.py is left in the module, neither in the files nor in the last commit, as after a run that was killed;
  - no time limit of a workflow, a job's or a step's, is higher than it was at BASE, is no plain number any more, is gone, or is new and not
    in MOVED (D9);
  - every rule of contract.md that carries "(amended)" or "(new)" has to stand beside a gap in gaps.md, so that none stays the draft's.
Exit 0 when all of it holds, 1 with one line for each thing that does not, 2 for bad arguments.
"""

import re
import subprocess
import sys

sys.dont_write_bytecode = True
from planted import HERE, load  # noqa: E402

WORK = HERE.parent
SERVERS = 9  # the phase that takes the draft's server tests in hand
BASE = "1926cbb6e"  # where this branch was cut: the time limits of its workflows are the highest that may stand
WORKFLOWS = ".github/workflows"
# A job or step that was split or renamed, as the messages below name it: the new places, each held to the old one's limit.
MOVED = {}  # {"portable-tests.yml: test-remote": ["portable-tests.yml: test-remote-core", "portable-tests.yml: test-remote-guards"]}

part_8 = load("work_check")
part_8.HERE, part_8.WORK = HERE, WORK


def controls_of_the_draft(phase):
    said = dict(re.findall(r"^- (\w+\.\w+): (.+)$", (HERE / "controls.md").read_text(encoding="utf-8"), re.M))
    for cells in part_8.rows(WORK / "flows.md", r"[A-Z]\d+"):
        for entry in part_8.entries(cells[3]) if len(cells) == 6 and SERVERS <= phase < 10 else []:
            if entry[0] == "server" and len(said.get(entry[-1], "")) < 20:
                yield f"controls.md does not say what is put right in the twin of {entry[-1]}"


def amended_rules():
    held = set()
    for cells in part_8.rows(WORK / "gaps.md", r"N\d+"):
        held.update(part.strip() for part in cells[1].split(","))
    contract = (WORK / "contract.md").read_text(encoding="utf-8")
    for number, text in re.findall(r"^(\d+[a-z]?)\. (.*?)(?=^\d+[a-z]?\. |^## |^```|\Z)", contract, re.M | re.S):
        if ("**(amended)**" in text or "**(new)**" in text) and number not in held:
            yield f"rule {number} is amended and stands beside no gap"


def switches_left():
    for where, place in (("the files hold", []), ("the last commit holds", ["HEAD"])):
        found = subprocess.run(
            ["git", "grep", "-l", *([] if place else ["--untracked"]), "-e", "Planted.On(", "-e", "class Planted", *place, "--", "src/Darkraise/Remote"],
            cwd=part_8.ROOT, capture_output=True, text=True,
        )
        if found.returncode > 1:
            yield f"git grep failed: {found.stderr.strip()}"
        for name in found.stdout.split():
            yield f"{where} a switch of planted.py: {name.removeprefix('HEAD:')}. Start planted.py once more, which puts its files back"


def limits(text):
    """The `timeout-minutes` of a workflow, each under its job and its step, or under its job alone. Same names are numbered."""
    found, job, step = {}, "", ""
    for line in text.splitlines():
        if named := re.match(r"  ([\w-]+):\s*$", line):
            job, step = named[1], ""
        elif named := re.match(r"      - (?:name|uses|run|id): *(.+?)\s*$", line):
            step = named[1]
        elif limit := re.match(r"(?:    |        )timeout-minutes: *(.+?)\s*(?:#.*)?$", line):
            place = f"{job}, {step}" if line.startswith("      ") else job
            number = sum(key.split(" #")[0] == place for key in found)
            found[f"{place} #{number + 1}" if number else place] = limit[1]
    return found


def limits_raised(read_now=lambda name: (part_8.ROOT / name).read_text(encoding="utf-8"), moved=MOVED):
    def git(*arguments):
        return subprocess.run(["git", *arguments], cwd=part_8.ROOT, capture_output=True, text=True, encoding="utf-8")

    names = git("ls-tree", "--name-only", BASE, f"{WORKFLOWS}/")
    if names.returncode or not names.stdout.split():
        yield f"the workflows of {BASE} cannot be read: {names.stderr.strip()}"
    before, now = {}, {}
    for name in names.stdout.split():
        for found, text in ((before, git("show", f"{BASE}:{name}").stdout), (now, read_now(name))):
            found.update({f"{name.rsplit('/', 1)[1]}: {place}": limit for place, limit in limits(text).items()})
    known = set(before)
    for old, limit in before.items():
        # The old place is held to its limit as long as it stands, whether its own list names it or not.
        for place in dict.fromkeys([*moved.get(old, [old]), *([old] if old in now else [])]):
            known.add(place)
            if place not in now:
                yield f"the time limit of {place} is gone; it was {limit}. Was it split or renamed: MOVED"
            elif now[place] != limit and not (now[place].isdigit() and limit.isdigit() and int(now[place]) < int(limit)):
                yield f"the time limit of {place} is {now[place]} and was {limit}. Make it faster or split it (D9)"
    for place in now.keys() - known:
        yield f"the time limit of {place} is new. Name in MOVED what it was split from; its limit is no higher than that one's"


def main():
    arguments = sys.argv[1:]
    if arguments == ["--trial"]:
        bad, said = part_8.trial()
    elif len(arguments) == 2 and arguments[0] == "--phase" and arguments[1].isdigit():
        phase = int(arguments[1])
        bad, said = part_8.check(phase, part_8.tree())
        bad += [*dict.fromkeys(controls_of_the_draft(phase)), *amended_rules(), *switches_left(), *limits_raised()]
    else:
        print(__doc__, file=sys.stderr)
        return 2
    print("\n".join(bad + [said]))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
