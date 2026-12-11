"""Pins the portable media stack spec's §8 dependency map (Waits for, Wave) to the imaging parallel tracks design §4.

Run: python3 -m unittest tools.tests.test_media_epic_dependencies -v
"""

import os
import re
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PROGRAMME_SPEC = os.path.join(ROOT, "docs", "dforge", "specs", "2026-11-24-portable-media-stack-design.md")
DESIGN_SPEC = os.path.join(ROOT, "docs", "dforge", "specs", "2026-11-30-imaging-parallel-tracks-design.md")

HEADER = "| Epic | Milestone | Requirements | Waits for | Wave |"
EPIC_MILESTONES = {f"M{n}" for n in range(2, 15)}
EXPECTED_EPICS = 66
NOT_A_NAME_PREFIXES = ("every", "tag ", "the ")
EVERY_OTHER = re.compile(r"^every other (M\d+)(?: and (M\d+))? epic$")
EVERY_RANGE = re.compile(r"^every M(\d+)(?:-M(\d+))? epic$")


def section_lines(path, start_heading, end_prefix):
    with open(path, encoding="utf-8") as f:
        lines = f.read().splitlines()
    start = next(i for i, line in enumerate(lines) if line.startswith(start_heading))
    end = next(i for i in range(start + 1, len(lines)) if lines[i].startswith(end_prefix))
    return lines[start + 1:end]


def table(lines):
    rows = [line for line in lines if line.startswith("|")]
    header = rows[0]
    body = [row for row in rows[1:] if not re.fullmatch(r"\|(\s*-+\s*\|)+", row)]
    columns = [cell.strip() for cell in header.strip("|").split("|")]
    records = []
    for row in body:
        cells = [cell.strip() for cell in row.strip("|").split("|")]
        records.append(dict(zip(columns, cells)))
    return header, columns, records


def programme_table():
    return table(section_lines(PROGRAMME_SPEC, "## 8. Epics", "## 9."))


def design_table():
    return table(section_lines(DESIGN_SPEC, "## 4. Epic dependencies", "## 5."))


def epic_rows(records):
    return [r for r in records if r.get("Milestone") in EPIC_MILESTONES]


def parse_waits_for(cell, names):
    """Return (named epics, every-other milestones, every-epic milestones, errors) for one Waits for cell."""
    if cell == "-":
        return [], [], [], []
    named, every_other, every_all, errors = [], [], [], []
    text = re.sub(r"\s*\([^)]*\)", "", cell)
    for part in (p.strip() for p in text.split(";")):
        match = EVERY_OTHER.match(part)
        if match:
            every_other.extend(m for m in match.groups() if m)
            continue
        match = EVERY_RANGE.match(part)
        if match:
            first, last = int(match.group(1)), int(match.group(2) or match.group(1))
            every_all.extend(f"M{n}" for n in range(first, last + 1))
            continue
        if part.startswith("every"):
            errors.append(f"cell {cell!r}: {part!r} is not an every-form this test understands")
            continue
        if not part or part.startswith(NOT_A_NAME_PREFIXES):
            continue
        rest = part
        while rest:
            name = max((n for n in names if rest.startswith(n) and (len(rest) == len(n) or rest[len(n):].startswith(", "))),
                       key=len, default=None)
            if name is None:
                errors.append(f"cell {cell!r}: {rest!r} is not an Epic name of the table")
                break
            named.append(name)
            rest = rest[len(name) + 2:] if len(rest) > len(name) else ""
    return named, every_other, every_all, errors


class MediaEpicDependenciesTest(unittest.TestCase):
    def test_remaining_epics_have_waits_for_and_wave(self):
        header, _, records = programme_table()
        self.assertEqual(HEADER, header)
        rows = epic_rows(records)
        self.assertEqual(EXPECTED_EPICS, len(rows))
        for row in rows:
            with self.subTest(epic=row["Epic"]):
                self.assertNotEqual("", row["Waits for"])
                self.assertRegex(row["Wave"], r"^([1-9]\d*|last)$")

    def test_waits_for_resolves_without_cycles(self):
        _, _, records = programme_table()
        rows = epic_rows(records)
        names = {row["Epic"] for row in rows}
        waves = {row["Epic"]: row["Wave"] for row in rows}
        milestone = {row["Epic"]: row["Milestone"] for row in rows}
        edges = {}
        for row in rows:
            epic = row["Epic"]
            named, every_other, every_all, errors = parse_waits_for(row["Waits for"], names)
            self.assertEqual([], errors)
            expanded = [n for n in names if n != epic and (milestone[n] in every_other or milestone[n] in every_all)]
            edges[epic] = set(named) | set(expanded)
            if waves[epic] == "last":
                continue
            upstream = named + expanded
            self.assertNotIn("last", [waves[n] for n in upstream], f"{epic} waits for an epic whose Wave is last")
            expected = 1 + max((int(waves[n]) for n in upstream), default=0)
            self.assertEqual(str(expected), waves[epic], f"Wave of {epic}")

        state = {}

        def visit(epic, path):
            if state.get(epic) == "done":
                return
            self.assertNotEqual("open", state.get(epic), f"cycle: {' -> '.join(path + [epic])}")
            state[epic] = "open"
            for upstream in sorted(edges[epic]):
                visit(upstream, path + [epic])
            state[epic] = "done"

        for epic in sorted(edges):
            visit(epic, [])

        numbered = {epic for epic, wave in waves.items() if wave != "last"}
        for epic in (e for e, wave in waves.items() if wave == "last"):
            reached, stack = set(), list(edges[epic])
            while stack:
                upstream = stack.pop()
                if upstream not in reached:
                    reached.add(upstream)
                    stack.extend(edges[upstream])
            self.assertEqual(set(), numbered - reached, f"{epic} (Wave last) does not wait for these epics")

    def test_cells_match_the_design_spec(self):
        _, _, programme = programme_table()
        _, _, design = design_table()
        programme_rows = {row["Epic"]: row for row in epic_rows(programme)}
        design_rows = {row["Epic"]: row for row in epic_rows(design)}
        self.assertEqual(EXPECTED_EPICS, len(design_rows))
        self.assertEqual(sorted(design_rows), sorted(programme_rows))
        for epic, expected in design_rows.items():
            with self.subTest(epic=epic):
                self.assertEqual(expected["Waits for"], programme_rows[epic]["Waits for"])
                self.assertEqual(expected["Wave"], programme_rows[epic]["Wave"])


if __name__ == "__main__":
    unittest.main()
