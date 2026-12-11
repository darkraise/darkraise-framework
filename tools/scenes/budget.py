"""Judge a fixed-scenes report (win32ui-scenes --json) against the committed budgets.

    python3 tools/scenes/budget.py check <report.json> [--budgets FILE]
    python3 tools/scenes/budget.py propose <results.jsonl> --machine NAME [--from-line N]

check judges a whole default NativeAOT run (the report keep.py would keep) against the ceilings of its machine and
processor, or the machine's fallback, in tests/Darkraise.Win32UI.Scenes/budgets.json unless --budgets names another
file. It prints one line per budgeted counter, the goals' verdict and the budget's verdict. Exit 0 when no counter is
over its ceiling, 1 when one or more are, 2 for bad usage or a refusal (`budget refused: <reason>` on standard error,
nothing on standard output). judge(report_path, budgets_path) does the same judging and returns the lines and the
exit code instead of printing them.

propose reads the kept lines of one machine from line N (default 1) of a results file and prints, as JSON, a ceiling
for every budgeted counter: per processor with at least two lines read, and a fallback over every line read. Each
ceiling is the highest median plus 20%, rounded up to 0.1 ms. A line that cannot be read is skipped with
`skipped line <n>: <reason>` on standard error. Exit 0; 2 for bad usage, an unreadable file or no line read.
"""

import json
import math
from decimal import ROUND_CEILING, Decimal
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import keep  # noqa: E402

BUDGETED = {
    "cards-50": ("frame", "action"),
    "list-scroll": ("frame",),
    "animation": ("frame",),
    "code-edit-10mb": ("frame", "action"),
    "grid-sort-100k": ("frame", "action"),
}
DEFAULT_BUDGETS = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "Darkraise.Win32UI.Scenes", "budgets.json")
USAGE = (
    "usage: budget.py check <report.json> [--budgets FILE]"
    " | budget.py propose <results.jsonl> --machine NAME [--from-line N]"
)


class Refused(Exception):
    pass


def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def check_report(report):
    try:
        keep.check(report)
    except keep.Refused as error:
        raise Refused(str(error)) from error
    processor = report.get("processor")
    if not isinstance(processor, str) or not processor.strip():
        raise Refused("the report names no processor")
    scenes = {scene["id"]: scene for scene in report["scenes"]}
    for scene_id, counters in BUDGETED.items():
        for counter in counters:
            summary = scenes[scene_id].get(counter)
            median = summary.get("median") if isinstance(summary, dict) else None
            if not is_number(median) or median < 0:
                raise Refused(f"scene {scene_id} {counter} median is {median!r}, not a number >= 0")


def require_object(value, where):
    if not isinstance(value, dict):
        raise Refused(f"{where}: not an object")


def exact_keys(value, where, required, optional=()):
    require_object(value, where)
    missing = [key for key in required if key not in value]
    if missing:
        raise Refused(f"{where}: missing {', '.join(missing)}")
    extra = [key for key in value if key not in required and key not in optional]
    if extra:
        raise Refused(f"{where}: unexpected {', '.join(extra)}")


def check_values(values, where):
    exact_keys(values, where, BUDGETED)
    for scene_id, counters in BUDGETED.items():
        exact_keys(values[scene_id], f"{where}.{scene_id}", counters)
        for counter in counters:
            value = values[scene_id][counter]
            if not is_number(value) or value <= 0:
                raise Refused(f"{where}.{scene_id}.{counter}: not a positive number")


def check_entry(entry, where):
    exact_keys(entry, where, ("lines", "ceilings"))
    lines = entry["lines"]
    if (
        not isinstance(lines, list)
        or not lines
        or not all(isinstance(n, int) and not isinstance(n, bool) and n >= 1 for n in lines)
        or any(a >= b for a, b in zip(lines, lines[1:]))
    ):
        raise Refused(f"{where}.lines: not a non-empty, strictly ascending list of line numbers")
    check_values(entry["ceilings"], f"{where}.ceilings")


def read_budgets(path):
    try:
        with open(path, encoding="utf-8") as f:
            budgets = json.load(f)
    except OSError as error:
        raise Refused(f"cannot read {path}: {error.strerror or error}") from error
    except ValueError as error:
        raise Refused(f"{path} is not JSON: {error}") from error
    exact_keys(budgets, path, ("schema", "machines"))
    if type(budgets["schema"]) is not int or budgets["schema"] != 1:
        raise Refused(f"{path}: schema is {budgets['schema']!r}, not 1")
    require_object(budgets["machines"], "machines")
    for machine, budget_set in budgets["machines"].items():
        where = f"machines.{machine}"
        exact_keys(budget_set, where, ("goals", "processors"), ("fallback",))
        check_values(budget_set["goals"], f"{where}.goals")
        require_object(budget_set["processors"], f"{where}.processors")
        for processor, entry in budget_set["processors"].items():
            check_entry(entry, f"{where}.processors.{processor}")
        if "fallback" in budget_set:
            check_entry(budget_set["fallback"], f"{where}.fallback")
    return budgets


def judge(report_path, budgets_path):
    try:
        report = keep.read_report(report_path)
    except keep.Refused as error:
        raise Refused(str(error)) from error
    check_report(report)
    budgets = read_budgets(budgets_path)
    machine = report["machine"]
    budget_set = budgets["machines"].get(machine)
    if budget_set is None:
        raise Refused(f"{budgets_path} has no budgets for machine {machine}")
    processor = report["processor"]
    if processor in budget_set["processors"]:
        ceilings = budget_set["processors"][processor]["ceilings"]
        heading, fallback = f"ceilings: {processor}", False
    elif "fallback" in budget_set:
        ceilings = budget_set["fallback"]["ceilings"]
        heading, fallback = f"ceilings: fallback (no set for {processor})", True
    else:
        raise Refused(f"machine {machine} has no ceilings for processor {processor} and no fallback")

    scenes = {scene["id"]: scene for scene in report["scenes"]}
    lines = [heading]
    over = missed = 0
    for scene_id, counters in BUDGETED.items():
        for counter in counters:
            median = scenes[scene_id][counter]["median"]
            ceiling = ceilings[scene_id][counter]
            goal = budget_set["goals"][scene_id][counter]
            within = median <= ceiling
            met = median <= goal
            over += not within
            missed += not met
            lines.append(
                f"{scene_id} {counter} median {median:.3f} ceiling {ceiling:.1f} {'within' if within else 'over'}"
                f" goal {goal:.1f} {'met' if met else 'missed'}"
            )
    lines.append("goals: met" if missed == 0 else f"goals: missed {missed}")
    lines.append(("budget: within" if over == 0 else f"budget: over {over}") + (" (fallback)" if fallback else ""))
    return lines, 1 if over else 0


def check(report_path, budgets_path):
    lines, code = judge(report_path, budgets_path)
    print("\n".join(lines))
    return code


def ceiling(median):
    return float((Decimal(str(median)) * Decimal("1.2")).quantize(Decimal("0.1"), rounding=ROUND_CEILING))


def ceilings(reports):
    highest = {}
    for report in reports:
        scenes = {scene["id"]: scene for scene in report["scenes"]}
        for scene_id, counters in BUDGETED.items():
            for counter in counters:
                median = scenes[scene_id][counter]["median"]
                key = (scene_id, counter)
                highest[key] = max(highest.get(key, median), median)
    return {
        scene_id: {counter: ceiling(highest[(scene_id, counter)]) for counter in counters}
        for scene_id, counters in BUDGETED.items()
    }


def read_line(text, machine):
    if not text.strip():
        raise Refused("blank")
    try:
        report = json.loads(text)
    except ValueError as error:
        raise Refused(f"not JSON: {error}") from error
    if not isinstance(report, dict):
        raise Refused("not a JSON object")
    check_report(report)
    if report["machine"] != machine:
        raise Refused(f"machine {report['machine']}")
    return report


def propose(results_path, machine, from_line):
    try:
        with open(results_path, encoding="utf-8") as f:
            texts = f.read().splitlines()
    except OSError as error:
        raise Refused(f"cannot read {results_path}: {error.strerror or error}") from error
    read = []
    for number, text in enumerate(texts, start=1):
        if number < from_line:
            continue
        try:
            read.append((number, read_line(text, machine)))
        except Refused as error:
            print(f"skipped line {number}: {error}", file=sys.stderr)
    if not read:
        raise Refused(f"{results_path} has no line for machine {machine} from line {from_line}")
    by_processor = {}
    for number, report in read:
        by_processor.setdefault(report["processor"], []).append((number, report))
    processors = {
        name: {"lines": [n for n, _ in entries], "ceilings": ceilings([r for _, r in entries])}
        for name, entries in sorted(by_processor.items())
        if len(entries) >= 2
    }
    fallback = {"lines": [n for n, _ in read], "ceilings": ceilings([r for _, r in read])}
    print(json.dumps({"processors": processors, "fallback": fallback}, indent=2))
    return 0


def parse_propose(argv):
    results_path, machine, from_line = None, None, 1
    i = 0
    while i < len(argv):
        if argv[i] in ("--machine", "--from-line"):
            if i + 1 >= len(argv):
                return None
            if argv[i] == "--machine":
                machine = argv[i + 1]
            else:
                try:
                    from_line = int(argv[i + 1])
                except ValueError:
                    return None
                if from_line < 1:
                    return None
            i += 2
        elif results_path is None and not argv[i].startswith("--"):
            results_path = argv[i]
            i += 1
        else:
            return None
    return None if results_path is None or machine is None else (results_path, machine, from_line)


def parse_check(argv):
    report_path, budgets_path = None, DEFAULT_BUDGETS
    i = 0
    while i < len(argv):
        if argv[i] == "--budgets":
            if i + 1 >= len(argv):
                return None
            budgets_path = argv[i + 1]
            i += 2
        elif report_path is None and not argv[i].startswith("--"):
            report_path = argv[i]
            i += 1
        else:
            return None
    return None if report_path is None else (report_path, budgets_path)


def main(argv):
    try:
        if argv[:1] == ["check"]:
            arguments = parse_check(argv[1:])
            if arguments is not None:
                return check(*arguments)
        elif argv[:1] == ["propose"]:
            arguments = parse_propose(argv[1:])
            if arguments is not None:
                return propose(*arguments)
        print(USAGE, file=sys.stderr)
        return 2
    except Refused as error:
        print(f"budget refused: {error}", file=sys.stderr)
        return 2
    except Exception as error:
        print(f"budget refused: {type(error).__name__}: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
