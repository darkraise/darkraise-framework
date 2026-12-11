"""Render a fixed-scenes report (win32ui-scenes --json) as a Markdown job summary.

    python tools/scenes/summary.py <report.json> [--budgets FILE] [--report-only]

Writes the run's header, one table row per scene and the budget verdict of budget.py's judging (against
tests/Darkraise.Win32UI.Scenes/budgets.json unless --budgets names another file) to standard output, and appends the
same text to the file GITHUB_STEP_SUMMARY names when it is set. --report-only adds a line saying the run does not
enforce the ceilings. Exit 0 whatever the report or the budgets hold; 2 for bad usage.
"""

import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import budget  # noqa: E402

USAGE = "usage: summary.py <report.json> [--budgets FILE] [--report-only]"
COUNTERS = ("layout", "record", "paint", "present", "frame", "action")
LINE_BREAK = re.compile(r"\r\n|\n|\r")


class NoReport(Exception):
    pass


def parse(argv):
    report_path, budgets_path, report_only = None, budget.DEFAULT_BUDGETS, False
    i = 0
    while i < len(argv):
        if argv[i] == "--budgets":
            if i + 1 >= len(argv):
                return None
            budgets_path = argv[i + 1]
            i += 2
        elif argv[i] == "--report-only":
            report_only = True
            i += 1
        elif report_path is None and not argv[i].startswith("--"):
            report_path = argv[i]
            i += 1
        else:
            return None
    return None if report_path is None else (report_path, budgets_path, report_only)


def read_report(path):
    try:
        with open(path, encoding="utf-8") as f:
            report = json.load(f)
    except OSError as error:
        raise NoReport(f"cannot read {path}: {error.strerror or error}") from error
    except ValueError as error:
        raise NoReport(f"{path} is not JSON: {error}") from error
    if not isinstance(report, dict) or not isinstance(report.get("scenes"), list):
        raise NoReport(f"{path} holds no scenes list")
    return report


def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def plain(value):
    if value is None:
        return "unknown"
    if isinstance(value, bool):
        return "true" if value else "false"
    return str(value)


def header(report):
    def quoted(key):
        return f"`{plain(report.get(key))}`"

    return (
        f"commit {quoted('commit')}, machine {quoted('machine')}, build {quoted('build')},"
        f" processor {quoted('processor')}, {plain(report.get('processorCount'))} processors, {quoted('windows')},"
        f" software render {plain(report.get('softwareRender'))}, scale {plain(report.get('scale'))}"
    )


def counter_cell(summary):
    if isinstance(summary, dict) and all(is_number(summary.get(key)) for key in ("median", "p10", "p90")):
        return f"{summary['median']:.3f} ({summary['p10']:.3f} to {summary['p90']:.3f})"
    return "unknown"


def row(scene):
    if not isinstance(scene, dict):
        return "| " + " | ".join(["unknown"] * 8) + " |"
    scene_id, frames = plain(scene.get("id")), plain(scene.get("frames"))
    if scene.get("failed") is True:
        error = LINE_BREAK.sub(" ", plain(scene.get("error")).replace("|", "\\|"))
        return f"| {scene_id} | {frames} | failed: {error} |  |  |  |  |  |"
    cells = [scene_id, frames, *(counter_cell(scene.get(counter)) for counter in COUNTERS)]
    return "| " + " | ".join(cells) + " |"


def budget_part(report_path, budgets_path):
    try:
        lines, _ = budget.judge(report_path, budgets_path)
    except budget.Refused as error:
        return [f"not judged: {LINE_BREAK.sub(' ', str(error))}"]
    except Exception as error:
        return [f"not judged: {type(error).__name__}: {LINE_BREAK.sub(' ', str(error))}"]
    return ["```", *lines, "```"]


def render(report_path, budgets_path, report_only):
    try:
        report = read_report(report_path)
    except NoReport as error:
        return ["### Fixed scenes", "", f"no report: {error}"]
    lines = [
        "### Fixed scenes",
        "",
        header(report),
        "",
        "| Scene | Frames | Layout | Record | Paint | Present | Frame | Action |",
        "|---|---|---|---|---|---|---|---|",
        *(row(scene) for scene in report["scenes"]),
        "",
        "### Scene budgets",
        "",
        *budget_part(report_path, budgets_path),
    ]
    if report_only:
        lines += ["", "report only: a push run does not enforce the ceilings"]
    return lines


def main(argv):
    arguments = parse(argv)
    if arguments is None:
        print(USAGE, file=sys.stderr)
        return 2
    text = "\n".join(render(*arguments)) + "\n"
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stdout.write(text)
    sys.stdout.flush()
    summary_path = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary_path:
        with open(summary_path, "a", encoding="utf-8") as f:
            f.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
