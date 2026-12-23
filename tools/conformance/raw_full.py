"""The nightly DNG corpus, conformance/raw-dng-full: whole files of raw.pixls.us (CC0) and the DNG SDK's samples.

    python3 tools/conformance/raw_full.py --materialize DIR    fetch the files source.json pins into DIR/cases
    python3 tools/conformance/raw_full.py --write [DIR]        run both references over them and write DIR/cases.json
    python3 tools/conformance/raw_full.py --out DIR            the same over files it fetches aside: DIR gets what is committed

cases.json holds no picture. Per case: `samples` (the stored samples of the whole raw image: header line and the SHA-256
of its little-endian samples, and `probes`), `linear` (`probes` after linearisation and OpcodeList2, active area, black at
0, white at 65535, U16 for float files too) and `facts` (LibRaw's colour facts), each with its `tolerance`. A probe is a
grid of 8 columns and 6 rows: the sample of every channel at column (2 i + 1) width / 16 and row (2 j + 1) height / 12, row
by row. The files of INEXACT are lossy: they have no hash. The `camMul` of a file that states no white balance is zeros.
LibRaw puts a file's linearisation table into the samples, which --write takes out again."""

import argparse
import array
import hashlib
import json
import os
import shutil
import struct
import sys
import tempfile
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import raw_build  # noqa: E402
import raw_generate  # noqa: E402

TARGET = os.path.join(os.path.dirname(raw_generate.TARGET), "raw-dng-full")
MAX_SAMPLE_BYTES = 256 * 1024 * 1024
# The lossy files: how far the engine's JPEG and JPEG XL codecs are from the reference at the probes, in stored units.
INEXACT = {
    "adobe-converter-canon-eos-5d-mark-iii": 0,
    "adobe-converter-canon-eos-5d-mark-iii-2": 0,
    "blackmagic-micro-cinema-camera": 1,
    "sdk-01-jxl-linear-raw-integer": 0,
    "sdk-02-jxl-linear-raw-float": 0.004,
    "sdk-03-jxl-bayer-raw-integer": 0,
}


# What LibRaw gives a file that states no white balance. The develop pipeline divides red and blue by the green gain and
# takes a green gain of 0 for "not stated": with LibRaw's numbers it would render such a file without red and blue.
NO_BALANCE = [0, 1, 0, 0]


def load():
    with open(os.path.join(TARGET, "source.json"), encoding="utf-8") as f:
        return json.load(f)


def names(source):
    return [entry["id"] for entry in source["files"]] + ["sdk-" + name[:-4].lower().replace("_", "-") for name in source["sdkSamples"]]


def materialize(source, folder):
    cases = os.path.join(folder, "cases")
    os.makedirs(cases, exist_ok=True)
    for entry in source["files"]:
        shutil.copyfile(generate.fetch(entry), os.path.join(cases, entry["id"] + ".dng"))
    with zipfile.ZipFile(generate.fetch(raw_build.load_pins()["dng-sdk"])) as sdk:
        members = {os.path.basename(info.filename): info for info in sdk.infolist() if "/sample_files/" in info.filename}
        for name, sample in zip(names(source)[len(source["files"]):], source["sdkSamples"]):
            if members[sample].file_size > MAX_SAMPLE_BYTES:
                raise raw_generate.RawError(f"{sample}: {members[sample].file_size} bytes")
            with open(os.path.join(cases, name + ".dng"), "wb") as f:
                f.write(sdk.read(members[sample]))


def probes(stage):
    body = stage.index(b"\n") + 1
    kind, width, height, channels = stage[:body].decode().split()
    width, height, channels = int(width), int(height), int(channels)
    code, size = ("f", 4) if kind == "F32" else ("H", 2)
    out = []
    for j in range(6):
        for i in range(8):
            at = ((2 * j + 1) * height // 12 * width + (2 * i + 1) * width // 16) * channels * size
            out += struct.unpack_from(f"<{channels}{code}", stage, body + at)
    return {"kind": kind, "width": width, "height": height, "channels": channels, "probes": out}


def without_table(path, stage):
    """The samples of a LibRaw stage before the linearisation table of the file's first directory, when it has one: the
    first index of each value."""
    with open(path, "rb") as f:
        table = raw_generate.read_tags(f.read())[1].get(50712)
    if not table:
        return stage
    if any(a > b for a, b in zip(table, table[1:])):
        raise raw_generate.RawError(f"{path}: a table that falls cannot be undone")
    head, body = stage.split(b"\n", 1)
    stored = {table[index]: index for index in reversed(range(len(table)))}
    samples = array.array("H", body)
    return head + b"\n" + array.array("H", (stored[value] for value in samples)).tobytes()


def facts(text):
    """LibRaw's facts of a file, a missing white balance as the engine states it."""
    values = json.loads(text)
    if values["camMul"] == NO_BALANCE:
        values["camMul"] = [0, 0, 0, 0]
    return {"tolerance": 1e-5, **values}


def write(source, folder, target):
    tools = os.path.join(raw_build.build(raw_build.load_pins()), "bin")
    listing = []
    with tempfile.TemporaryDirectory() as work:
        references = raw_generate.References(tools, work)
        for name in names(source):
            path = os.path.join(folder, "cases", name + ".dng")
            entry = {"id": name, "file": f"cases/{name}.dng"}
            tool = "dng_validate"
            try:
                samples = references.dng_validate(path, "samples", {})
            except raw_generate.RawError:
                tool, samples = "libraw", without_table(path, references.libraw(path, "samples", {}))
            entry["samples"] = {"tool": tool, "tolerance": INEXACT.get(name, 0), **probes(samples)}
            if name not in INEXACT:
                entry["samples"]["sha256"] = hashlib.sha256(memoryview(samples)[samples.index(b"\n") + 1:]).hexdigest()
            del samples
            if tool == "dng_validate":
                entry["linear"] = {"tool": tool, "tolerance": 1, **probes(references.dng_validate(path, "linear", {}))}
            try:
                entry["facts"] = facts(references.libraw(path, "facts", {}))
            except raw_generate.RawError:
                pass
            listing.append(entry)
            print(name, entry["samples"]["kind"], entry["samples"]["width"], entry["samples"]["height"], tool,
                  "facts" in entry, flush=True)
    with open(os.path.join(target, "cases.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write('{\n  "schemaVersion": 1,\n  "generator": "tools/conformance/raw_full.py",\n  "cases": [\n')
        f.write(",\n".join("    " + json.dumps(entry) for entry in listing))
        f.write("\n  ]\n}\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--materialize", metavar="DIR")
    parser.add_argument("--write", nargs="?", const=TARGET, metavar="DIR")
    parser.add_argument("--out", metavar="DIR")
    args = parser.parse_args()
    if not (args.materialize or args.write or args.out):
        parser.error("give --materialize, --write or --out")
    try:
        if args.materialize:
            materialize(load(), args.materialize)
        if args.write:
            write(load(), args.write, args.write)
        if args.out:
            os.makedirs(args.out)
            shutil.copyfile(os.path.join(TARGET, "source.json"), os.path.join(args.out, "source.json"))
            with tempfile.TemporaryDirectory() as files:
                materialize(load(), files)
                write(load(), files, args.out)
    except (raw_generate.RawError, generate.GenerateError) as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
