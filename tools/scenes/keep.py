"""Append a fixed-scenes report (win32ui-scenes --json) to the kept baselines, one compact JSON line per report.

    python3 tools/scenes/keep.py <report.json> <results.jsonl>

Only a whole default run of a NativeAOT build on a named machine is kept: every scene of the catalog reported, each
with its own frame count and the default warm-up. Exit 0 when the line was appended; 1 with `keep refused: <reason>`
on standard error, the results file left as it was; 2 for bad usage.
"""

import json
import sys

DEFAULT_FRAMES = {
    "cards-50": 200,
    "list-scroll": 200,
    "animation": 200,
    "code-edit-10mb": 50,
    "grid-sort-100k": 50,
}
DEFAULT_WARMUP = 30


class Refused(Exception):
    pass


def read_report(path):
    try:
        with open(path, encoding="utf-8") as f:
            report = json.load(f)
    except OSError as error:
        raise Refused(f"cannot read {path}: {error.strerror or error}") from error
    except ValueError as error:
        raise Refused(f"{path} is not JSON: {error}") from error
    if not isinstance(report, dict):
        raise Refused(f"{path} is not a JSON object")
    return report


def check(report):
    if report.get("schema") != 1:
        raise Refused(f"schema is {report.get('schema')!r}, not 1")
    if report.get("build") != "nativeaot":
        raise Refused(f"build is {report.get('build')!r}: only a NativeAOT build is kept")
    machine = report.get("machine")
    if not isinstance(machine, str) or not machine.strip():
        raise Refused("the report names no machine (run with --machine NAME)")
    scenes = report.get("scenes")
    if not isinstance(scenes, list) or not all(isinstance(scene, dict) for scene in scenes):
        raise Refused("scenes is not a list of objects")
    ids = [scene.get("id") for scene in scenes]
    if sorted(ids, key=str) != sorted(DEFAULT_FRAMES):
        raise Refused(f"the scenes are {', '.join(map(str, ids))}; a kept report has {', '.join(DEFAULT_FRAMES)}")
    for scene in scenes:
        scene_id = scene["id"]
        if scene.get("failed") is not False:
            raise Refused(f"scene {scene_id} failed: {scene.get('error')}")
        if scene.get("frames") != DEFAULT_FRAMES[scene_id]:
            raise Refused(f"scene {scene_id} has {scene.get('frames')} frames, not {DEFAULT_FRAMES[scene_id]}")
        if scene.get("warmup") != DEFAULT_WARMUP:
            raise Refused(f"scene {scene_id} has {scene.get('warmup')} warm-up frames, not {DEFAULT_WARMUP}")


def main(argv):
    if len(argv) != 2:
        print("usage: keep.py <report.json> <results.jsonl>", file=sys.stderr)
        return 2
    report_path, results_path = argv
    try:
        report = read_report(report_path)
        check(report)
        line = json.dumps(report, separators=(",", ":")) + "\n"
        with open(results_path, "a", encoding="utf-8", newline="\n") as f:
            f.write(line)
    except Refused as error:
        print(f"keep refused: {error}", file=sys.stderr)
        return 1
    except OSError as error:
        print(f"keep refused: cannot write {results_path}: {error.strerror or error}", file=sys.stderr)
        return 1
    print(f"kept {report.get('commit')} on {report['machine']} in {results_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
