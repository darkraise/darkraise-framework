"""The nightly vendor raw corpus, conformance/raw-vendor-full: whole camera files of raw.pixls.us (CC0), one or two for
each way a maker stores its samples.

    python3 tools/conformance/raw_vendor_full.py --materialize DIR [ID...]   fetch the files source.json pins
                                                                          into DIR/cases (only those named)
    python3 tools/conformance/raw_vendor_full.py --write [ID...]          run the reference over them, one file at a time,
                                                                          and write cases.json (only the rows named)
    python3 tools/conformance/raw_vendor_full.py --out DIR                the same into a new folder

cases.json holds no picture. Per case: `facts` (LibRaw's layout, levels, colour and crop) and `samples` (the unprocessed
samples of the whole sensor area: the SHA-256 of the little-endian rows, and `probes`, the sample of every channel at
column (2 i + 1) width / 16 and row (2 j + 1) height / 12 for i in 0-7 and j in 0-5, row by row). A Phase One's row has
`corrected` too, the same of the samples less their black and with the sensor's corrections. A case whose source has
`refuse` holds a form the decoder names and does not read. LibRaw reads no GPR: its samples come from GoPro's own VC-5
decoder and its facts are the DNG tags. `expect` of a source is what makes the file the case of its form, the decoder LibRaw
takes and the bits it reports: --write stops when a file shows another. --write keeps no file: a camera's is deleted once
its row is written, unless the fetch cache already held it."""

import argparse
import array
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import raw_vendor_build  # noqa: E402
import raw_vendor_tiff  # noqa: E402

TARGET = os.path.join(os.path.dirname(os.path.dirname(raw_vendor_build.SOURCE)), "raw-vendor-full")
TIMEOUT = 600
ATTEMPTS = 3
CHUNK = 1 << 20


def load(name="source.json"):
    path = os.path.join(TARGET, name)
    if not os.path.isfile(path):
        return {"schemaVersion": 1, "generator": "tools/conformance/raw_vendor_full.py", "cases": []}
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def case_file(entry):
    return f"cases/{entry['id']}{os.path.splitext(entry['url'])[1].lower()}"


def cache_file(entry):
    """Where generate.fetch keeps a file that the cuts are made from."""
    return os.path.join(os.path.expanduser("~/.cache/darkraise-conformance"),
                        entry["sha256"] + os.path.splitext(entry["url"])[1])


def materialize(folder, ids=()):
    os.makedirs(os.path.join(folder, "cases"), exist_ok=True)
    for entry in load()["files"]:
        if ids and entry["id"] not in ids:
            continue
        path = os.path.join(folder, case_file(entry))
        if os.path.isfile(cache_file(entry)):
            shutil.copyfile(cache_file(entry), path)
        else:
            download_again(entry, path)


def download(entry, path):
    """Into path, without the cache of generate.fetch, which would keep every file."""
    digest = hashlib.sha256()
    request = urllib.request.Request(entry["url"], headers={"User-Agent": "darkraise-conformance"})
    with urllib.request.urlopen(request, timeout=120) as response, open(path, "wb") as out:
        while block := response.read(CHUNK):
            digest.update(block)
            out.write(block)
    if digest.hexdigest() != entry["sha256"]:
        raise generate.GenerateError(f"{entry['id']}: sha256 {digest.hexdigest()}, not the pinned one")
    return os.path.getsize(path)


def download_again(entry, path):
    for attempt in range(1, ATTEMPTS + 1):
        try:
            return download(entry, path)
        except (OSError, generate.GenerateError) as error:
            if attempt == ATTEMPTS:
                raise generate.GenerateError(f"{entry['id']}: {error}") from error
            time.sleep(10 * attempt)


def reference(*args):
    return subprocess.run(["prlimit", "--as=3221225472", raw_vendor_build.tool(), *map(str, args)], capture_output=True,
                          text=True, timeout=TIMEOUT)


def read_facts(path):
    result = reference("facts", path)
    if not result.stdout:
        return None, result.stderr.strip()
    return json.loads(result.stdout.replace("nan", "0").replace("inf", "0")), result.stderr.strip()


def read_stage(path):
    """The header, hash and probes of a stage file, read row by row."""
    with open(path, "rb") as f:
        kind, width, height, channels = f.readline().decode().split()
        width, height, channels = int(width), int(height), int(channels)
        size = 4 if kind == "F32" else 2
        rows = {(2 * j + 1) * height // 12 for j in range(6)}
        digest, probes = hashlib.sha256(), []
        for y in range(height):
            row = f.read(width * channels * size)
            digest.update(row)
            if y in rows:
                samples = array.array("f" if size == 4 else "H", row)
                for i in range(8):
                    x = (2 * i + 1) * width // 16
                    probes.extend(samples[x * channels:(x + 1) * channels])
        return {"kind": kind, "width": width, "height": height, "channels": channels, "sha256": digest.hexdigest(),
                "probes": probes}


def vc5(path, out):
    """The samples of a GPR by GoPro's own decoder, as `reference` gives the others."""
    tile = raw_vendor_tiff.vc5_tile(path)
    return reference("vc5", path, tile["offset"], tile["length"], tile["width"], tile["height"],
                     "rggb14" if tile["pattern"] == [0, 1, 1, 2] else "gbrg12", out)


def samples(path, entry, facts, folder):
    out = os.path.join(folder, "samples")
    if entry["kind"] == "GPR":
        result = vc5(path, out)
    else:
        result = reference("samples", path, out)
    if result.returncode != 0:
        return None
    return read_stage(out)


def corrected(path, folder):
    out = os.path.join(folder, "corrected")
    result = reference("corrected", path, out)
    if result.returncode != 0:
        raise generate.GenerateError(f"no corrected samples: {result.stderr.strip()}")
    return read_stage(out)


def check_expected(entry, facts):
    found = {key: (facts or {}).get(key) for key in ("decoder", "bits")}
    if found != entry["expect"]:
        raise generate.GenerateError(f"{entry['id']}: {found}, but source.json expects {entry['expect']}")


def record(entry):
    with tempfile.TemporaryDirectory(prefix="raw-vendor-") as folder:
        path = os.path.join(folder, "file" + os.path.splitext(entry["url"])[1])
        cached = cache_file(entry)
        if os.path.isfile(cached):
            os.symlink(cached, path)
            size = os.path.getsize(cached)
        else:
            size = download_again(entry, path)
        facts, error = read_facts(path)
        check_expected(entry, facts)
        row = {"id": entry["id"], "file": case_file(entry)}
        if entry.get("refuse"):
            row["outcome"] = "refuse"
        if facts is None:
            row["libraw"] = error
            return row, size
        row["facts"] = raw_vendor_tiff.gpr_facts(path) if entry["kind"] == "GPR" else facts
        stage = samples(path, entry, facts, folder)
        if stage is not None:
            row["samples"] = stage
        if "phaseOne" in facts:
            row["corrected"] = corrected(path, folder)
        return row, size


def write(ids, target=TARGET):
    source, cases = load(), load("cases.json")
    unknown = set(ids) - {entry["id"] for entry in source["files"]}
    if unknown:
        raise generate.GenerateError(f"not in source.json: {sorted(unknown)}")
    raw_vendor_build.build(raw_vendor_build.load_pins())
    rows = {row["id"]: row for row in cases["cases"]}
    for entry in source["files"]:
        if ids and entry["id"] not in ids:
            continue
        rows[entry["id"]], entry["size"] = record(entry)
        row = rows[entry["id"]]
        print(entry["id"], entry["size"], row.get("facts", {}).get("decoder"), "samples" in row, row.get("libraw", ""),
              flush=True)
        cases["cases"] = [rows[each["id"]] for each in source["files"] if each["id"] in rows]
        dump(target, "cases.json", cases, "cases")
        dump(target, "source.json", source, "files")


def dump(target, name, document, rows):
    """One line per row, so that a change of one case is one line of a diff."""
    head = {key: value for key, value in document.items() if key != rows}
    with open(os.path.join(target, name + ".new"), "w", encoding="utf-8") as f:
        f.write(json.dumps(head, indent=2)[:-2] + f',\n  "{rows}": [\n')
        f.write(",\n".join("    " + json.dumps(row) for row in document[rows]))
        f.write("\n  ]\n}\n")
    os.replace(os.path.join(target, name + ".new"), os.path.join(target, name))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--materialize", nargs="+", metavar=("DIR", "ID"))
    parser.add_argument("--write", nargs="*", metavar="ID")
    parser.add_argument("--out", metavar="DIR")
    args = parser.parse_args()
    if args.materialize is None and args.write is None and args.out is None:
        parser.error("give --materialize, --write or --out")
    if args.materialize:
        materialize(args.materialize[0], args.materialize[1:])
    if args.out:
        os.makedirs(args.out)
        write([], args.out)
    if args.write is not None:
        write(args.write)
    return 0


if __name__ == "__main__":
    sys.exit(main())
