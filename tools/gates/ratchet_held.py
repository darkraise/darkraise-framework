#!/usr/bin/env python3
"""Gate 12: no native-reference total, scene ceiling or scene goal rises against the base.

ratchet_held.py [--base <sha> | --all] [--repo <path>]   (GATES_BASE=<sha|all> when neither flag is given)
Exit 0 when nothing rose, 1 when something rose, 2 on a refusal (absent or malformed file, bad base, git failure).
"""

import argparse
import datetime
import json
import os
import re
import subprocess
import sys
from pathlib import Path

NATIVE = "tests/Darkraise.Tests/Portability/win32ui-native-references.json"
BUDGETS = "tests/Darkraise.Win32UI.Scenes/budgets.json"
RULINGS = "tools/gates/ratchet-rulings.txt"
RULE_FILES = (
    "tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs",
    "tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs",
    "tests/Darkraise.Tests/Portability/NativeReferenceBaseline.cs",
)
RULING_FIELDS = {"native": 5, "ceiling": 8, "goal": 7}
DATE = re.compile(r"^[0-9]{4}-[0-9]{2}-[0-9]{2}$")
KIND_ORDER = {"native": 0, "ceiling": 1, "goal": 2}


class GateError(Exception):
    pass


class Rise:
    def __init__(self, kind, subject, older, newer, commit=None):
        self.kind = kind
        self.subject = subject
        self.older = older
        self.newer = newer
        self.commit = commit

    def text(self):
        older = fmt(self.older)
        newer = fmt(self.newer)
        if self.kind == "native":
            body = f"native {self.subject[0]} {older} -> {newer}"
        elif self.kind == "ceiling":
            machine, set_name, scene, counter = self.subject
            body = f'ceiling {machine} "{set_name}" {scene} {counter} {older} -> {newer}'
        else:
            machine, scene, counter = self.subject
            body = f"goal {machine} {scene} {counter} {older} -> {newer}"
        return body + (f" at {self.commit[:7]}" if self.commit else "")


def fmt(value):
    return "none" if value is None else str(value)


def git(repo, *args):
    result = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120)
    if result.returncode != 0:
        raise GateError(f"git {' '.join(args)}: {result.stderr.strip()}")
    return result.stdout


def exists_at(repo, commit, path):
    result = subprocess.run(
        ["git", "-C", str(repo), "cat-file", "-e", f"{commit}:{path}"], capture_output=True, text=True, timeout=120
    )
    return result.returncode == 0


def read_at(repo, commit, path):
    """The parsed document at commit, or None when the file is absent there."""
    if not exists_at(repo, commit, path):
        return None
    text = git(repo, "show", f"{commit}:{path}")
    try:
        doc = json.loads(text)
    except json.JSONDecodeError as error:
        raise GateError(f"{path} at {commit[:7]}: not JSON ({error})") from error
    problem = (native_problem if path == NATIVE else budgets_problem)(doc)
    if problem:
        raise GateError(f"{path} at {commit[:7]}: {problem}")
    return doc


def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def native_problem(doc):
    if not isinstance(doc, dict) or not isinstance(doc.get("files"), dict):
        return "files is not an object"
    for name, entry in doc["files"].items():
        if not isinstance(entry, dict):
            return f"files.{name} is not an object"
        for kind, count in entry.items():
            if not isinstance(count, int) or isinstance(count, bool) or count < 0:
                return f"files.{name}.{kind} is not a non-negative integer"
    return None


def counters_problem(where, table):
    if not isinstance(table, dict):
        return f"{where} is not an object"
    for scene, counters in table.items():
        if not isinstance(counters, dict):
            return f"{where}.{scene} is not an object"
        for counter, value in counters.items():
            if not is_number(value) or value <= 0:
                return f"{where}.{scene}.{counter} is not a positive number"
    return None


def set_problem(where, value):
    if not isinstance(value, dict) or "ceilings" not in value:
        return f"{where} is not a set with ceilings"
    return counters_problem(f"{where}.ceilings", value["ceilings"])


def budgets_problem(doc):
    if not isinstance(doc, dict) or not isinstance(doc.get("machines"), dict):
        return "machines is not an object"
    for name, machine in doc["machines"].items():
        where = f"machines.{name}"
        if not isinstance(machine, dict):
            return f"{where} is not an object"
        if "goals" in machine:
            problem = counters_problem(f"{where}.goals", machine["goals"])
            if problem:
                return problem
        if "processors" in machine:
            if not isinstance(machine["processors"], dict):
                return f"{where}.processors is not an object"
            for processor, value in machine["processors"].items():
                problem = set_problem(f'{where}.processors."{processor}"', value)
                if problem:
                    return problem
        if "fallback" in machine:
            problem = set_problem(f"{where}.fallback", machine["fallback"])
            if problem:
                return problem
    return None


def native_rises(older, newer, commit, notes):
    def totals(doc):
        result = {}
        for entry in (doc or {}).get("files", {}).values():
            for kind, count in entry.items():
                result[kind] = result.get(kind, 0) + count
        return result

    old, new = totals(older), totals(newer)
    for kind in new:
        if kind not in old:
            notes.add(f"note: new kind {kind}")
    return [Rise("native", (kind,), old[kind], new.get(kind, 0), commit) for kind in old if new.get(kind, 0) > old[kind]]


def effective(machine, set_name):
    """A processor's own set, else the machine's fallback; None when the machine or both are absent."""
    if machine is None:
        return None
    if set_name == "fallback":
        return machine.get("fallback")
    return machine.get("processors", {}).get(set_name, machine.get("fallback"))


def budget_rises(older, newer, commit):
    rises = []
    new_machines = (newer or {}).get("machines", {})
    for name, machine in older["machines"].items():
        other = new_machines.get(name)
        names = set(machine.get("processors", {})) | set((other or {}).get("processors", {}))
        for set_name in sorted(names) + ["fallback"]:
            old_set, new_set = effective(machine, set_name), effective(other, set_name)
            if old_set is None:
                continue
            new_ceilings = (new_set or {}).get("ceilings", {})
            for scene, counters in old_set["ceilings"].items():
                for counter, value in counters.items():
                    newer_value = new_ceilings.get(scene, {}).get(counter)
                    if newer_value is None or newer_value > value:
                        rises.append(Rise("ceiling", (name, set_name, scene, counter), value, newer_value, commit))
        new_goals = (other or {}).get("goals", {})
        for scene, counters in machine.get("goals", {}).items():
            for counter, value in counters.items():
                newer_value = new_goals.get(scene, {}).get(counter)
                if newer_value is None or newer_value > value:
                    rises.append(Rise("goal", (name, scene, counter), value, newer_value, commit))
    return rises


def compare(path, older, newer, commit, notes):
    if older is None:
        return []
    if path == NATIVE:
        return native_rises(older, newer, commit, notes)
    return budget_rises(older, newer, commit)


def resolve_mode(repo, args):
    """('base', sha) or ('all', None)."""
    head = git(repo, "rev-parse", "HEAD").strip()
    base = args.base
    if base is None and not args.all:
        base = os.environ.get("GATES_BASE") or None
    if args.all or base == "all":
        return "all", None, head
    if base:
        result = subprocess.run(
            ["git", "-C", str(repo), "rev-parse", "--verify", "--quiet", f"{base}^{{commit}}"],
            capture_output=True,
            text=True,
            timeout=120,
        )
        if result.returncode != 0:
            raise GateError(f"unknown base {base}")
        sha = result.stdout.strip()
        if sha == head:
            raise GateError(f"base {sha[:7]} is HEAD")
        return "base", sha, head
    sha = git(repo, "merge-base", "master", "HEAD").strip()
    # An empty change set must not pass unchecked, so it compares every version instead.
    if sha == head:
        return "all", None, head
    return "base", sha, head


def collect(repo, args):
    """The notes, the rises, the rulings and the held verdict's text, or raise GateError."""
    mode, base, head = resolve_mode(repo, args)
    for path in (NATIVE, BUDGETS):
        if not exists_at(repo, head, path):
            raise GateError(f"{path} is absent at HEAD")
    rulings = read_rulings(repo)
    notes = set()
    rises = []
    if mode == "base":
        for path in (NATIVE, BUDGETS):
            rises += compare(path, read_at(repo, base, path), read_at(repo, head, path), None, notes)
        notes |= rule_notes(repo, base)
        return notes, rises, rulings, f"base {base[:7]}", {}
    order = {sha: i for i, sha in enumerate(reversed(git(repo, "rev-list", "--first-parent", "HEAD").split()))}
    steps = []
    for path in (NATIVE, BUDGETS):
        commits = git(repo, "log", "--first-parent", "--format=%H", "--", path).split()
        for commit in reversed(commits):
            steps.append(commit)
            parents = git(repo, "rev-list", "--parents", "-n", "1", commit).split()[1:]
            older = read_at(repo, parents[0], path) if parents else None
            rises += compare(path, older, read_at(repo, commit, path), commit, notes)
    oldest = min(steps, key=lambda sha: order.get(sha, -1))
    return notes, rises, rulings, f"{len(steps)} versions since {oldest[:7]}", order


def ruling_value(kind, text):
    if text == "none" and kind != "native":
        return None
    try:
        value = float(text)
    except ValueError:
        raise ValueError(f"value {text} is not a number" + ("" if kind == "native" else " or none")) from None
    if value != value or value in (float("inf"), float("-inf")):
        raise ValueError(f"value {text} is not a number")
    return value


def parse_ruling(line):
    """((kind, subject), value, date) for one rulings line, or raise ValueError with the reason."""
    kind = line.split("\t", 1)[0]
    if kind not in RULING_FIELDS:
        raise ValueError(f"unknown kind {kind}")
    count = RULING_FIELDS[kind]
    fields = line.split("\t", count - 1)
    if len(fields) != count:
        raise ValueError(f"{kind} needs {count} tab-separated fields, found {len(fields)}")
    subject = tuple(fields[1 : count - 3])
    value_text, date, words = fields[count - 3 :]
    if any(not part for part in subject):
        raise ValueError("an empty subject field")
    value = ruling_value(kind, value_text)
    if not DATE.match(date):
        raise ValueError(f"date {date} is not YYYY-MM-DD")
    try:
        datetime.date.fromisoformat(date)
    except ValueError:
        raise ValueError(f"date {date} is not a calendar date") from None
    if not words.strip():
        raise ValueError("the owner's words are empty")
    return (kind, subject), value, date


def read_rulings(repo):
    """{(kind, subject): [(value, date), ...]} from the rulings file at HEAD; empty when it is absent there."""
    if not exists_at(repo, "HEAD", RULINGS):
        return {}
    rulings = {}
    for number, line in enumerate(git(repo, "show", f"HEAD:{RULINGS}").split("\n"), 1):
        line = line.rstrip("\r")
        if not line.strip() or line.startswith("#"):
            continue
        try:
            key, value, date = parse_ruling(line)
        except ValueError as error:
            raise GateError(f"{RULINGS} line {number}: {error}") from None
        rulings.setdefault(key, []).append((value, date))
    return rulings


def ruling_date(rise, rulings):
    """The date of the ruling that covers the rise, or None."""
    for value, date in rulings.get((rise.kind, rise.subject), []):
        if value == rise.newer:
            return date
    return None


def rule_notes(repo, base):
    notes = set()
    for path in RULE_FILES:
        result = subprocess.run(
            ["git", "-C", str(repo), "diff", "--quiet", base, "HEAD", "--", path],
            capture_output=True,
            text=True,
            timeout=120,
        )
        if result.returncode == 1:
            notes.add(f"note: counting rules changed: {path}")
        elif result.returncode != 0:
            raise GateError(f"git diff --quiet {base} HEAD -- {path}: {result.stderr.strip()}")
    return notes


def sort_rises(rises, order):
    return sorted(rises, key=lambda r: (KIND_ORDER[r.kind], r.subject, order.get(r.commit, -1)))


def main(argv):
    parser = argparse.ArgumentParser(prog="ratchet_held.py")
    choice = parser.add_mutually_exclusive_group()
    choice.add_argument("--base")
    choice.add_argument("--all", action="store_true")
    parser.add_argument("--repo", default=".")
    args = parser.parse_args(argv)
    repo = Path(args.repo).resolve()
    try:
        notes, rises, rulings, held, order = collect(repo, args)
    except GateError as error:
        print(f"ratchet_held: {error}", file=sys.stderr)
        return 2
    for note in sorted(notes):
        print(note)
    uncovered = 0
    for rise in sort_rises(rises, order):
        date = ruling_date(rise, rulings)
        if date:
            print(f"ruled: {rise.text()} ({date})")
        else:
            print(f"raised: {rise.text()}")
            uncovered += 1
    if uncovered:
        print(f"ratchet: raised {uncovered}")
        return 1
    print(f"ratchet: held ({held})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
