#!/usr/bin/env python3
"""The webview's pixel comparison against Chrome (plan D15, D17).

  pixel_compare.py compare OURS.png CHROME.png [--regions FILE] [--diff OUT.png]
  pixel_compare.py run --viewer EXE --chrome DIR --out DIR [--page NAME.html]... [--real-fonts]
  pixel_compare.py pages

A variant passes when (a) at most 0.5 % of the frame differs by more than 32 levels in a channel, (b) every
data-check="exact" region matches exactly and every data-check="close" region within 2 levels, and (c) every probe is
within 2 levels of Chrome's value. A scripted or stepped variant has to show what its scripts or steps change: it fails when
Chrome's own capture of the variant it goes on from (the longest beginning of its steps, else the plain page) passes in its
place; such a variant names a point to look at in its "probes". Regions and probes come from reference.mjs --screenshots DIR --no-references, which
writes <page>.<variant>.png and <page>.<variant>.regions.json for each variant.

`pages` prints the compared pages' file names, one per line, for reference.mjs --page. `run` captures every variant of the
corpus and blind pages with the viewer (box font, the variant's size, colour scheme and steps, its scripts off for a
variant Chrome loads with scripts disabled) and compares each with Chrome's capture; --real-fonts captures them with the
system fonts instead and compares nothing (those are looked at by eye, gate 18). Exit 0 when everything passes, 1 on a
failure, 2 on bad arguments. Python's standard library only: the Windows runner has no Pillow.
"""

import argparse
import json
import math
import os
import struct
import subprocess
import sys
import zlib
from dataclasses import dataclass, field

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WEBVIEW = os.path.join(ROOT, "tests", "assets", "verification", "webview")
BOX_FONT = os.path.join(WEBVIEW, "WebBox.ttf")
FOLDERS = ("pages", "blind")

FRAME_LEVELS = 32
FRAME_SHARE = 0.005
CLOSE_LEVELS = 2
PROBE_LEVELS = 2
CAPTURE_TIMEOUT = 120


@dataclass
class Image:
    width: int
    height: int
    rgb: bytearray


@dataclass
class Verdict:
    failures: list = field(default_factory=list)

    @property
    def passed(self):
        return not self.failures


@dataclass
class Variant:
    folder: str
    page: str
    name: str
    width: int
    height: int
    color_scheme: str
    scripts: bool
    steps: list

    @property
    def stem(self):
        return f"{self.page}.{self.name}"

    @property
    def path(self):
        return os.path.join(WEBVIEW, self.folder, f"{self.page}.html")


# --- PNG ------------------------------------------------------------------------------------------------------------


def read_png(path):
    """An 8-bit RGB or RGBA PNG, not interlaced (what Chrome and the viewer write), as RGB; alpha is dropped."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"{path}: not a PNG")
    pos, idat, header = 8, bytearray(), None
    while pos + 8 <= len(data):
        length, kind = struct.unpack(">I4s", data[pos : pos + 8])
        body = data[pos + 8 : pos + 8 + length]
        if kind == b"IHDR":
            header = struct.unpack(">IIBBBBB", body)
        elif kind == b"IDAT":
            idat += body
        elif kind == b"IEND":
            break
        pos += 12 + length
    if header is None:
        raise ValueError(f"{path}: no IHDR")
    width, height, depth, colour, _, _, interlace = header
    if depth != 8 or colour not in (2, 6) or interlace != 0:
        raise ValueError(f"{path}: only 8-bit RGB or RGBA PNGs without interlacing are read")
    bpp = 3 if colour == 2 else 4
    stride = width * bpp
    raw = zlib.decompress(bytes(idat))
    out = bytearray(width * height * 3)
    previous = bytearray(stride)
    for y in range(height):
        start = y * (stride + 1)
        kind = raw[start]
        row = bytearray(raw[start + 1 : start + 1 + stride])
        unfilter(row, previous, kind, bpp)
        if bpp == 3:
            out[y * width * 3 : (y + 1) * width * 3] = row
        else:
            target = memoryview(out)[y * width * 3 : (y + 1) * width * 3]
            target[0::3] = row[0::4]
            target[1::3] = row[1::4]
            target[2::3] = row[2::4]
        previous = row
    return Image(width, height, out)


def unfilter(row, previous, kind, bpp):
    if kind == 0:
        return
    if kind == 1:
        for i in range(bpp, len(row)):
            row[i] = (row[i] + row[i - bpp]) & 0xFF
    elif kind == 2:
        for i in range(len(row)):
            row[i] = (row[i] + previous[i]) & 0xFF
    elif kind == 3:
        for i in range(len(row)):
            left = row[i - bpp] if i >= bpp else 0
            row[i] = (row[i] + ((left + previous[i]) >> 1)) & 0xFF
    elif kind == 4:
        for i in range(len(row)):
            a = row[i - bpp] if i >= bpp else 0
            b = previous[i]
            c = previous[i - bpp] if i >= bpp else 0
            p = a + b - c
            pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
            row[i] = (row[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 0xFF
    else:
        raise ValueError(f"unknown PNG filter {kind}")


def write_png(path, image):
    stride = image.width * 3
    raw = bytearray()
    for y in range(image.height):
        raw.append(0)
        raw += image.rgb[y * stride : (y + 1) * stride]

    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body) & 0xFFFFFFFF)

    header = struct.pack(">IIBBBBB", image.width, image.height, 8, 2, 0, 0, 0)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(raw), 6)) + chunk(b"IEND", b""))


# --- The rules ------------------------------------------------------------------------------------------------------


def compare(ours, chrome, regions, diff=None):
    """The verdict of D15's three rules; `diff`, when given, receives the pixels over the frame rule's threshold."""
    verdict = Verdict()
    if (ours.width, ours.height) != (chrome.width, chrome.height):
        verdict.failures.append(f"size {ours.width}x{ours.height}, Chrome {chrome.width}x{chrome.height}")
        return verdict
    width, height = ours.width, ours.height
    a, b = ours.rgb, chrome.rgb
    over = 0
    marks = bytearray(len(a)) if diff is not None else None
    for i in range(0, len(a), 3):
        if (
            abs(a[i] - b[i]) > FRAME_LEVELS
            or abs(a[i + 1] - b[i + 1]) > FRAME_LEVELS
            or abs(a[i + 2] - b[i + 2]) > FRAME_LEVELS
        ):
            over += 1
            if marks is not None:
                marks[i] = 255
    total = width * height
    if over > total * FRAME_SHARE:
        verdict.failures.append(
            f"frame: {over} pixels ({100 * over / total:.2f} %) differ by more than {FRAME_LEVELS} levels, "
            f"at most {FRAME_SHARE * 100:.1f} % may"
        )
    if marks is not None:
        diff.width, diff.height, diff.rgb = width, height, marks

    for check in regions.get("checks", []):
        mode = check["mode"]
        if mode not in ("exact", "close"):
            raise ValueError(f"unknown region mode {mode!r} for {check['path']}")
        limit = 0 if mode == "exact" else CLOSE_LEVELS
        x, y, w, h = check["box"]
        # Only the pixels wholly inside the box: an edge pixel is partly the background in both renderers.
        left, top = max(0, math.ceil(x)), max(0, math.ceil(y))
        right, bottom = min(width, math.floor(x + w)), min(height, math.floor(y + h))
        worst, at = 0, None
        for py in range(top, bottom):
            for px in range(left, right):
                i = (py * width + px) * 3
                d = max(abs(a[i] - b[i]), abs(a[i + 1] - b[i + 1]), abs(a[i + 2] - b[i + 2]))
                if d > worst:
                    worst, at = d, (px, py)
        if worst > limit:
            verdict.failures.append(f"{mode} region {check['path']}: {worst} levels at {at}, at most {limit}")

    for probe in regions.get("probes", []):
        px, py = math.floor(probe["x"]), math.floor(probe["y"])
        if not (0 <= px < width and 0 <= py < height):
            verdict.failures.append(f"probe {probe['path']}: ({px}, {py}) is outside the frame")
            continue
        i = (py * width + px) * 3
        got = list(a[i : i + 3])
        if max(abs(g - e) for g, e in zip(got, probe["rgb"])) > PROBE_LEVELS:
            verdict.failures.append(f"probe {probe['path']}: {got}, Chrome {probe['rgb']}, at most {PROBE_LEVELS} levels")
    return verdict


# --- Variants and the run -------------------------------------------------------------------------------------------


def all_variants(pages=None):
    """The variants of the corpus and blind pages, in folder, page and file order."""
    found, seen = [], set()
    for folder in FOLDERS:
        directory = os.path.join(WEBVIEW, folder)
        for name in sorted(os.listdir(directory)):
            if not name.endswith(".variants.json"):
                continue
            page = name[: -len(".variants.json")]
            seen.add(f"{page}.html")
            if pages and f"{page}.html" not in pages:
                continue
            with open(os.path.join(directory, name), encoding="utf-8") as f:
                for v in json.load(f)["variants"]:
                    found.append(
                        Variant(
                            folder,
                            page,
                            v["name"],
                            v["viewport"]["width"],
                            v["viewport"]["height"],
                            v.get("colorScheme", "light"),
                            v["scripts"],
                            v.get("steps", []),
                        )
                    )
    unknown = sorted(set(pages or []) - seen)
    if unknown:
        raise ValueError(f"no compared page named {', '.join(unknown)}")
    return found


def goes_on_from(variant, variants):
    """The variant whose state this one starts from: the same page, size and colours with the longest beginning of its steps."""
    earlier = [
        v
        for v in variants
        if v is not variant
        and (v.folder, v.page, v.width, v.height, v.color_scheme)
        == (variant.folder, variant.page, variant.width, variant.height, variant.color_scheme)
        and (len(v.steps), v.scripts) < (len(variant.steps), variant.scripts)
        and v.steps == variant.steps[: len(v.steps)]
    ]
    return max(earlier, key=lambda v: (len(v.steps), v.scripts), default=None)


def capture(viewer, variant, out, box_font, scenario_dir):
    args = [*viewer, "--capture", out, "--size", f"{variant.width}x{variant.height}", "--color-scheme", variant.color_scheme]
    if box_font:
        args += ["--font-override", BOX_FONT]
    if not variant.scripts:
        args.append("--no-scripts")
    if variant.steps:
        scenario = os.path.join(scenario_dir, f"{variant.stem}.json")
        with open(scenario, "w", encoding="utf-8") as f:
            json.dump({"steps": variant.steps}, f)
        args += ["--scenario", scenario]
    args.append(variant.path)
    result = subprocess.run(args, capture_output=True, text=True, timeout=CAPTURE_TIMEOUT)
    if result.returncode != 0 or not os.path.exists(out):
        return f"the viewer exited {result.returncode}: {(result.stderr or result.stdout).strip()[:500]}"
    return None


def run(viewer, chrome_dir, out_dir, pages=None, real_fonts=False):
    """Captures and compares every variant; returns the number that failed."""
    variants = all_variants(pages)
    ours_dir = os.path.join(out_dir, "real-fonts" if real_fonts else "ours")
    scenario_dir = os.path.join(out_dir, "scenarios")
    diff_dir = os.path.join(out_dir, "diff")
    for d in (ours_dir, scenario_dir, diff_dir):
        os.makedirs(d, exist_ok=True)
    lines, failed = [], 0
    for variant in variants:
        ours_path = os.path.join(ours_dir, f"{variant.stem}.png")
        problem = capture(viewer, variant, ours_path, not real_fonts, scenario_dir)
        if problem is None and not real_fonts:
            chrome_png = os.path.join(chrome_dir, f"{variant.stem}.png")
            regions_file = os.path.join(chrome_dir, f"{variant.stem}.regions.json")
            if not os.path.exists(chrome_png) or not os.path.exists(regions_file):
                problem = f"no Chrome capture {variant.stem}.png with its regions in {chrome_dir}"
            else:
                with open(regions_file, encoding="utf-8") as f:
                    regions = json.load(f)
                diff = Image(0, 0, bytearray())
                chrome = read_png(chrome_png)
                verdict = compare(read_png(ours_path), chrome, regions, diff)
                before = goes_on_from(variant, variants)
                before_png = os.path.join(chrome_dir, f"{before.stem}.png") if before else ""
                if os.path.exists(before_png) and compare(read_png(before_png), chrome, regions).passed:
                    verdict.failures.append(f"proves nothing: Chrome's own {before.name} passes in its place")
                if not verdict.passed:
                    if diff.width:
                        write_png(os.path.join(diff_dir, f"{variant.stem}.png"), diff)
                    problem = "; ".join(verdict.failures)
        where = f"{variant.folder}/{variant.stem}"
        if problem:
            failed += 1
            lines.append(f"FAIL {where}: {problem}")
        else:
            lines.append(f"ok   {where}")
    verb = "captured" if real_fonts else "pass"
    lines.append(f"{len(variants) - failed} of {len(variants)} variants {verb}")
    text = "\n".join(lines) + "\n"
    print(text, end="")
    with open(os.path.join(out_dir, "real-fonts.txt" if real_fonts else "summary.txt"), "w", encoding="utf-8") as f:
        f.write(text)
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        title = "WebView real-font captures" if real_fonts else "WebView pixel comparison"
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as f:
            f.write(f"### {title}\n\n```\n{text}```\n")
    return failed


def main(argv):
    parser = argparse.ArgumentParser(prog="pixel_compare.py", description="The webview's pixel comparison against Chrome.")
    commands = parser.add_subparsers(dest="command")
    one = commands.add_parser("compare", help="compare one capture with Chrome's")
    one.add_argument("ours")
    one.add_argument("chrome")
    one.add_argument("--regions")
    one.add_argument("--diff")
    every = commands.add_parser("run", help="capture and compare every variant")
    every.add_argument("--viewer", required=True)
    every.add_argument("--chrome", required=True)
    every.add_argument("--out", required=True)
    every.add_argument("--page", action="append", default=[])
    every.add_argument("--real-fonts", action="store_true")
    commands.add_parser("pages", help="print the compared pages' file names")
    if not argv:
        parser.print_usage(sys.stderr)
        return 2
    args = parser.parse_args(argv)
    if args.command == "pages":
        # Git Bash's `read` keeps a carriage return, so the list ends its lines with LF on Windows too.
        sys.stdout.reconfigure(newline="\n")
        for name in dict.fromkeys(f"{v.page}.html" for v in all_variants()):
            print(name)
        return 0
    if args.command == "compare":
        regions = {}
        if args.regions:
            with open(args.regions, encoding="utf-8") as f:
                regions = json.load(f)
        diff = Image(0, 0, bytearray()) if args.diff else None
        verdict = compare(read_png(args.ours), read_png(args.chrome), regions, diff)
        if args.diff and diff.width:
            write_png(args.diff, diff)
        print("pass" if verdict.passed else "\n".join(verdict.failures))
        return 0 if verdict.passed else 1
    try:
        failed = run([args.viewer], args.chrome, args.out, args.page, args.real_fonts)
    except ValueError as e:
        print(f"pixel_compare.py: {e}", file=sys.stderr)
        return 2
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
