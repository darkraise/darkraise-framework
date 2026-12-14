#!/usr/bin/env python3
"""Judges a metadata rewrite against its source with the pinned ExifTool (and, with --pixels, the pinned decoders).

metadata_judge.py --source S --output O --edit EDIT.json [--tags LIST] [--pixels heif|avif|jxl|none]
metadata_judge.py --exiftool-version

EDIT.json holds {"set": {"<group:tag>": value, ...}, "remove": ["<group or group:tag>", ...]}. The judge prints one JSON
object {"ok": bool, "failures": [...]} and exits 0 when ok, 1 otherwise (2 on bad usage). It fails when:

- a set tag is missing from the output or holds another value (compared with ExifTool's printed, numeric and stored
  rational forms, so "1/200", 0.005 and "Rotate 90 CW" each match their tag);
- a removed group or tag is still present, or a removed value's stored bytes (8 or more) are still in the output file
  ("removed-bytes-present");
- an untouched tag differs from the source, appears or disappears: every tag of --tags (a comma-separated group:tag
  list), or without it every tag outside the System, File, ExifTool and Composite groups whose name does not end in
  Offset or Offsets, nor QuickTime:MediaDataSize (a block's offsets and mdat's size move with its layout; the data they point at is read with -b and compared);
- exiftool -validate -warning reports a warning for the output that it does not report for the source;
- with --pixels, the output's decoded samples differ from the source's (heif-dec, avifdec or djxl).
"""

import argparse
import base64
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from generate import GenerateError, metadata_pins, metadata_tools  # noqa: E402

IGNORED_GROUPS = ("System", "File", "ExifTool", "Composite")
# Container layout that moves when a block grows, like an offset.
LAYOUT_TAGS = ("QuickTime:MediaDataSize",)
REMOVED_BYTES_MINIMUM = 8
TOOL_TIMEOUT_SECONDS = 300
DECODERS = {"heif": ("libheif", "heif-dec", ".y4m"), "avif": ("libavif", "avifdec", ".y4m"),
            "jxl": ("libjxl", "djxl", ".pam")}


class JudgeError(Exception):
    pass


def read_tags(exiftool, options, path):
    result = subprocess.run([*exiftool, *options, path], capture_output=True, timeout=TOOL_TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise JudgeError(f"exiftool could not read {path}: {result.stderr.decode(errors='replace').strip()}")
    documents = json.loads(result.stdout.decode("utf-8"))
    tags = documents[0] if documents else {}
    tags.pop("SourceFile", None)
    return tags


def validation_warnings(exiftool, path):
    result = subprocess.run([*exiftool, "-validate", "-warning", "-a", "-s3", path], capture_output=True,
                            timeout=TOOL_TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise JudgeError(f"exiftool could not validate {path}: {result.stderr.decode(errors='replace').strip()}")
    return {line.strip() for line in result.stdout.decode("utf-8", errors="replace").splitlines() if line.strip()}


def group_of(key):
    return key.split(":", 1)[0] if ":" in key else ""


def name_of(key):
    return key.split(":", 1)[1] if ":" in key else key


def matches(selector, key):
    """A remove entry names a group ("GPS") or one tag ("IFD0:Artist")."""
    return key == selector if ":" in selector else group_of(key) == selector


def canonical(value):
    """The comparable part of one -D -l tag object: the printed value and, for a rational, the stored fraction."""
    if isinstance(value, dict) and "val" in value:
        return {"val": value["val"], "rat": value.get("rat")}
    return {"val": value, "rat": None}


def forms(value):
    if isinstance(value, dict) and "val" in value:
        return [value["val"], value.get("num"), value.get("rat")]
    return [value]


def same_value(expected, actual):
    if isinstance(expected, list) or isinstance(actual, list):
        expected_items = expected if isinstance(expected, list) else [expected]
        actual_items = actual if isinstance(actual, list) else [actual]
        return len(expected_items) == len(actual_items) and all(
            same_value(e, a) for e, a in zip(expected_items, actual_items))
    if isinstance(expected, (int, float)) and not isinstance(expected, bool):
        try:
            return abs(float(actual) - float(expected)) <= 1e-9 * max(1.0, abs(float(expected)))
        except (TypeError, ValueError):
            return False
    return actual is not None and str(actual) == str(expected)


def stored_bytes(value):
    """The bytes a tag's value is stored as: ExifTool's hex for EXIF, else the printed value (base64 data decoded)."""
    if isinstance(value, dict):
        if value.get("hex"):
            return bytes.fromhex(value["hex"].replace("[...]", "").replace(" ", ""))
        value = value.get("val")
    if isinstance(value, str):
        if value.startswith("base64:"):
            return base64.b64decode(value[len("base64:"):])
        return value.encode("utf-8")
    if isinstance(value, (int, float)) and not isinstance(value, bool):
        return b""
    return json.dumps(value, sort_keys=True).encode("utf-8") if value is not None else b""


def compared_keys(source, output, tags, edited):
    if tags:
        return [key for key in tags if key not in edited]
    keys = set(source) | set(output)
    return sorted(key for key in keys if key not in edited and group_of(key) not in IGNORED_GROUPS
                  and key not in LAYOUT_TAGS and not name_of(key).endswith(("Offset", "Offsets")))


def judge_pixels(kind, source, output, work):
    recipe, tool, extension = DECODERS[kind]
    command = metadata_tools(recipe)[tool]
    decoded = []
    for label, path in (("source", source), ("output", output)):
        target = os.path.join(work, label + extension)
        result = subprocess.run([*command, path, target], capture_output=True, timeout=TOOL_TIMEOUT_SECONDS)
        if result.returncode != 0 or not os.path.isfile(target):
            return [f"pixels: {tool} cannot decode the {label}: {result.stderr.decode(errors='replace').strip()}"]
        with open(target, "rb") as f:
            decoded.append(f.read())
    return [] if decoded[0] == decoded[1] else [f"pixels: {tool} decodes the output to other samples than the source"]


def judge(source, output, edit, tags, pixels):
    exiftool = metadata_tools("exiftool")["exiftool"]
    options = metadata_pins()["exiftoolOptions"]
    source_tags = read_tags(exiftool, options, source)
    try:
        output_tags = read_tags(exiftool, options, output)
    except JudgeError as error:
        return [f"exiftool-read: {error}"]
    failures = []
    sets = edit.get("set", {})
    removes = edit.get("remove", [])
    edited = set(sets) | {key for key in set(source_tags) | set(output_tags)
                          if any(matches(selector, key) for selector in removes)}

    for key, expected in sets.items():
        if key not in output_tags:
            failures.append(f"{key}: missing from the output, expected {json.dumps(expected)}")
        elif not any(same_value(expected, form) for form in forms(output_tags[key])):
            failures.append(f"{key}: the output holds {json.dumps(canonical(output_tags[key])['val'])}, "
                            f"expected {json.dumps(expected)}")

    with open(output, "rb") as f:
        output_bytes = f.read()
    for selector in removes:
        present = sorted(key for key in output_tags if matches(selector, key))
        if present:
            failures.append(f"removed-tags-present {selector}: {', '.join(present)}")
        for key in sorted(key for key in source_tags if matches(selector, key)):
            data = stored_bytes(source_tags[key])
            if len(data) >= REMOVED_BYTES_MINIMUM and data in output_bytes:
                failures.append(f"removed-bytes-present {key}: its {len(data)} stored bytes are at offset "
                                f"{output_bytes.index(data)} of the output")

    for key in compared_keys(source_tags, output_tags, tags, edited):
        if key not in output_tags and key in source_tags:
            failures.append(f"{key}: missing from the output")
        elif key in output_tags and key not in source_tags:
            failures.append(f"{key}: added by the output ({json.dumps(canonical(output_tags[key])['val'])})")
        elif key in output_tags and canonical(source_tags[key]) != canonical(output_tags[key]):
            failures.append(f"{key}: changed from {json.dumps(canonical(source_tags[key])['val'])} to "
                            f"{json.dumps(canonical(output_tags[key])['val'])}")

    for warning in sorted(validation_warnings(exiftool, output) - validation_warnings(exiftool, source)):
        failures.append(f"validate: {warning}")

    if pixels and pixels != "none":
        with tempfile.TemporaryDirectory(prefix="metadata-judge-") as work:
            failures.extend(judge_pixels(pixels, source, output, work))
    return failures


def main(argv):
    parser = argparse.ArgumentParser(prog="metadata_judge.py")
    parser.add_argument("--source")
    parser.add_argument("--output")
    parser.add_argument("--edit")
    parser.add_argument("--tags")
    parser.add_argument("--pixels", choices=("heif", "avif", "jxl", "none"), default="none")
    parser.add_argument("--exiftool-version", action="store_true")
    try:
        args = parser.parse_args(argv)
    except SystemExit as stop:
        return stop.code if isinstance(stop.code, int) else 2
    if args.exiftool_version:
        print(metadata_pins()["exiftool"]["version"])
        return 0
    if not (args.source and args.output and args.edit):
        print("metadata_judge.py: --source, --output and --edit are required", file=sys.stderr)
        return 2
    try:
        with open(args.edit, encoding="utf-8") as f:
            edit = json.load(f)
        tags = [tag.strip() for tag in args.tags.split(",") if tag.strip()] if args.tags else None
        failures = judge(args.source, args.output, edit, tags, args.pixels)
    except (JudgeError, GenerateError, OSError, ValueError, subprocess.TimeoutExpired) as error:
        failures = [f"judge-error: {error}"]
    print(json.dumps({"ok": not failures, "failures": failures}))
    return 0 if not failures else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
