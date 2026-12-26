#!/usr/bin/env python3
"""Packs the SVG corpus: tests/assets/verification/conformance/svg (cases/resvg.zip, cases.json, source.json).

resvg's crate archive on GitHub holds its tests: the documents, the pictures resvg draws of them and the fonts they use.
All go into cases/resvg.zip unchanged. A document the framework draws differently gets, beside resvg's picture, an approved one
of the framework's own, and cases.json the reason. An approved picture is looked at, against Chrome where the two
differ in more than the smoothing of edges, before it is committed.

Usage, after building tests/Darkraise.Tests:
  DARKRAISE_SVG_PICTURES=DIR <run SvgConformanceTests>   writes the pictures that differ from resvg's into DIR
  python3 tools/conformance/svg_generate.py ARCHIVE DIR  packs them; ARCHIVE is source.json's archive
  python3 tools/conformance/svg_generate.py ARCHIVE      packs with the pictures approved before
A picture no rule of RULES names fails the run.
"""

import collections
import hashlib
import json
import re
import sys
import tarfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "svg"
TESTS = "crates/resvg/tests/"

REASONS = {
    "edges": "The same shapes; resvg counts an edge's coverage from four samples a pixel each way, the canvas exactly.",
    "external": "The document links to another file, which resvg's tests load and the framework never does.",
    "sampling": "A picture or a pattern is enlarged: resvg interpolates cubically and the framework linearly, as Chrome does.",
    "no-size": "The document states no usable size, for which the two choose differently.",
    "generic-family": "resvg's tests name the fonts of the generic families; the corpus's collection knows none.",
    "turned-filter": "A filter in a turned or skewed space: the framework filters upright and turns the result, as Chrome does.",
    "filter": "resvg departs from the Filter Effects standard, and the picture agrees with Chrome.",
    "text": "resvg places or shapes the text differently, and the picture agrees with Chrome.",
    "glyph-pictures": "resvg takes another picture size or another smoothing for a colour glyph.",
    "blending": "The saturation blend differs by up to 31 levels where resvg rounds to 8 bits between its steps.",
    "recursion": "The document refers to itself, which the framework ignores as Chrome does.",
    "encoding": "The document is in Windows-1251, which the framework does not read, so its text is not legible.",
    "aliasing": "A line without smoothing lies between two rows, and resvg paints both.",
}

# The first rule that matches a name gives its reason.
RULES = [
    (r"structure/svg/(negative-size|zero-size|no-size)", "no-size"),
    (r"structure/svg/not-UTF-8-encoding", "encoding"),
    (r"structure/image/recursive|masking/mask/recursive", "recursion"),
    (r"structure/image/(external|no-|width-and-height-set|float-size|raster-image|url-to)", "external"),
    (r"painting/marker/with-an-image-child|filters/feImage/(simple-case|svg|with-subregion-5)", "external"),
    (r"structure/image|painting/image-rendering|structure/svg/preserveAspectRatio|masking/clip/simple", "sampling"),
    (r"paint-servers/pattern|painting/context/with-pattern", "sampling"),
    (r"filters/.*(complex-transform|transform-on-shape)", "turned-filter"),
    (r"filters/", "filter"),
    (r"painting/mix-blend-mode", "blending"),
    (r"painting/shape-rendering", "aliasing"),
    (r"text/font-family/", "generic-family"),
    (r"text/color-font/", "glyph-pictures"),
    (r"text/font-weight/650|text/font/simple-case|text/letter-spacing/|text/text/filter-bbox", "text"),
    (r"text/tspan/(mixed-font-size|text-shaping|bidi)|text/writing-mode/tb-(and|with-rotate)", "text"),
    (r"text/textPath/(complex|mixed-children)|text/textLength/", "text"),
    (r"(text|shapes|painting|masking/clipPath|structure/transform)", "edges"),
]


def main():
    archive = Path(sys.argv[1])
    source = json.loads((ROOT / "source.json").read_text())
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    if digest != source["sha256"]:
        sys.exit(f"{archive} has sha256 {digest}, source.json says {source['sha256']}")

    files = {}
    with tarfile.open(archive) as tar:
        for member in tar:
            _, _, name = member.name.partition("/")
            if not member.isfile() or not name.startswith((TESTS + "tests/", TESTS + "fonts/")):
                continue
            files[name[len(TESTS):]] = tar.extractfile(member).read()
    documents = {name[len("tests/"):-4] for name in files if name.endswith(".svg")}
    # A picture without its document is left out.
    files = {n: d for n, d in files.items() if not n.startswith("tests/") or n[len("tests/"):-4] in documents}

    approved = {}
    if len(sys.argv) > 2:
        drawn = Path(sys.argv[2])
        approved = {str(path.relative_to(drawn).with_suffix("")): path.read_bytes() for path in drawn.rglob("*.png")}
    else:
        with zipfile.ZipFile(ROOT / "cases" / "resvg.zip") as old:
            approved = {n[len("approved/"):-4]: old.read(n) for n in old.namelist() if n.startswith("approved/")}
    reasons = {}
    for name in sorted(approved):
        reasons[name] = next((reason for rule, reason in RULES if re.match(rule, name)), None)
        if reasons[name] is None:
            sys.exit(f"no reason for the difference of {name}")
        files[f"approved/{name}.png"] = approved[name]

    with zipfile.ZipFile(ROOT / "cases" / "resvg.zip", "w") as out:
        for name in sorted(files):
            entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            entry.external_attr = 0o644 << 16
            out.writestr(entry, files[name], compresslevel=9)
    cases = {
        "schemaVersion": 1,
        "folders": dict(sorted(collections.Counter(n.rpartition("/")[0] for n in documents).items())),
        "reasons": {key: text for key, text in REASONS.items() if key in reasons.values()},
        "approved": reasons,
    }
    (ROOT / "cases.json").write_text(json.dumps(cases, indent=2) + "\n")
    print(f"{len(documents)} documents, {len(approved)} approved: {dict(collections.Counter(reasons.values()))}")


main()
