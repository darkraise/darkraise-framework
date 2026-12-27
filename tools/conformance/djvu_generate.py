#!/usr/bin/env python3
"""Writes the DjVu corpus: tests/assets/verification/conformance/djvu (cases/djvu.zip, cases.json).

Pages this tool draws and DjVuLibre packs, one for each part of the format: masks, shared shapes, wavelet pictures of odd
sizes, palettes, layers, fax masks, turned pages, documents in one file and in several. Two old printed pages add what those
tools do not write: refined shapes, and a decoder that starts anew in the middle. cases.json has the size, the picture and the
text of each page as DjVuLibre gives them.

Usage: python3 tools/conformance/djvu_generate.py FOLDER [--seeds DIR]
       (needs Docker with network, for DjVuLibre in debian:13, and numpy; FOLDER has rola.djvu and mirbeau.djvu, whose
       addresses are in source.json; --seeds writes the small files into DIR for the fuzz target djvu-read too)
"""

import hashlib
import json
import struct
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "djvu"
SETUP = "apt-get update -qq && apt-get install -y -qq djvulibre-bin minidjvu netpbm libtiff-tools >/dev/null 2>&1"
MOST_SEED = 6000

PACK = r"""
set -e
cd /w
trap 'echo "failed: $BASH_COMMAND"' ERR
for f in photo*.ppm; do c44 -dpi 100 $f out/${f%.ppm}.djvu; done
for c in full half none; do c44 -dpi 100 -crcb$c photo-17x31.ppm out/colours-$c.djvu; done
c44 -dpi 100 -slice 40 photo-65x33.ppm out/coarse.djvu
c44 -dpi 100 grey.pgm out/grey.djvu
cjb2 -dpi 100 text0.pbm out/text.djvu
cjb2 -dpi 100 noise.pbm out/noise.djvu
cpaldjvu -dpi 100 -colors 60 blocks.ppm out/palette.djvu
csepdjvu -d 100 both.sep out/both.djvu
for i in 0 1 2; do pnmtotiff text$i.pbm > t$i.tif; done
tiffcp t0.tif t1.tif t2.tif t.tif
minidjvu -d 100 -m -s t.tif out/shared.djvu > /dev/null
pnmtotiff -g4 -rowsperstrip 100000 text0.pbm > fax.tif
c44 -slice 100 ink.ppm ink.djvu
djvuextract ink.djvu BG44=ink.44
c44 ground.ppm ground.djvu
djvuextract ground.djvu BG44=ground.44
djvuextract out/text.djvu Sjbz=text.jb2
djvumake out/layers.djvu INFO=240,180,100 Sjbz=text.jb2 FG44=ink.44 BG44=ground.44 > /dev/null
djvused out/layers.djvu -e 'select 1; set-ant ant; set-txt txt' -s
for r in 1 2 3; do cp out/layers.djvu out/turned-$r.djvu; djvused out/turned-$r.djvu -e "select 1; set-rotation $r" -s; done
cp out/text.djvu one.djvu; cp out/photo-17x31.djvu two.djvu; cp out/palette.djvu three.djvu
djvused one.djvu -e 'select 1; set-ant ant; set-txt txt' -s
djvm -c out/document.djvu one.djvu two.djvu three.djvu
djvused out/document.djvu -e 'set-outline outline' -s
mkdir out/split; djvmcvt -i out/document.djvu out/split index.djvu
"""

SHOW = r"""
set -e
cd /w/out
for f in $(find . -name '*.djvu' | cut -c3-); do
  case $f in split/index.djvu) ;; split/*) continue ;; esac
  n=$(djvused $f -e n)
  for p in $(seq $n); do
    ddjvu -format=ppm -subsample=1 -page=$p $f /w/show/$(echo $f | tr / +)@$p.ppm
    djvutxt -page=$p $f > /w/show/$(echo $f | tr / +)@$p.txt
  done
done
"""


def ppm(path, pixels):
    pixels = np.clip(pixels, 0, 255).astype(np.uint8)
    kind = b"P6" if pixels.ndim == 3 else b"P5"
    path.write_bytes(kind + b"\n%d %d\n255\n" % (pixels.shape[1], pixels.shape[0]) + pixels.tobytes())


def pbm(path, mask):
    path.write_bytes(b"P4\n%d %d\n" % (mask.shape[1], mask.shape[0]) + np.packbits(mask, axis=1).tobytes())


def photo(random, width, height):
    y, x = np.mgrid[0:height, 0:width]
    planes = [128 + 100 * np.sin(x / (5 + k) + y / (9 - k)) for k in range(3)]
    return np.stack(planes, 2) + random.randint(-15, 16, (height, width, 3))


def text(random, letters, width=240, height=180):
    """Lines of made-up letters, of which each comes several times, some on the line and some under it."""
    page = np.zeros((height, width), bool)
    for top in range(6, height - 20, 18):
        left = 6
        while left < width - 16:
            letter = letters[random.randint(len(letters))]
            if random.rand() < 0.8:
                down = top + 13 - letter.shape[0] + (3 if letter.shape[0] == 9 else 0)
                page[down : down + letter.shape[0], left : left + letter.shape[1]] |= letter
            left += letter.shape[1] + 2
    return page


def separate(mask, ground):
    """A picture for csepdjvu: runs of colours, the ground at a third of the size, words and a link."""
    height, width = mask.shape
    out = bytearray(b"R6 %d %d 2\n" % (width, height) + bytes([200, 30, 30, 20, 40, 160]))
    for y, row in enumerate(mask):
        x = 0
        while x < width:
            end = x
            while end < width and row[end] == row[x]:
                end += 1
            out += struct.pack(">I", ((y // 40 % 2) if row[x] else 0xFFF) << 20 | end - x)
            x = end
    small = np.clip(ground[: -(-height // 3), : -(-width // 3)], 0, 255).astype(np.uint8)
    out += b"P6\n%d %d\n255\n" % (small.shape[1], small.shape[0]) + small.tobytes()
    out += b"# T 10:150 0:0 50x12+10+150 (Hello)\n# T 70:150 0:0 50x12+70+150 (w\\303\\266rld)\n"
    return bytes(out)


def chunk(name, data):
    return name + struct.pack(">I", len(data)) + data + b"\0" * (len(data) & 1)


def form(kind, *chunks):
    body = kind + b"".join(chunks)
    return b"AT&TFORM" + struct.pack(">I", len(body)) + body


def chunks_of(data, start=0):
    """The name, the data and the place of each part of the form at a place."""
    end = start + 8 + struct.unpack(">I", data[start + 4 : start + 8])[0]
    at = start + 12
    while at + 8 <= end:
        size = struct.unpack(">I", data[at + 4 : at + 8])[0]
        yield data[at : at + 4], data[at + 8 : at + 8 + size], at
        at += 8 + size + (size & 1)


def info(width, height, gamma=22):
    return chunk(b"INFO", struct.pack(">HHBB", width, height, 24, 0) + struct.pack("<H", 100) + bytes([gamma, 1]))


def build(folder):
    """The files DjVuLibre has no tool for."""
    out = folder / "out"
    tiff = (folder / "fax.tif").read_bytes()
    order = "<" if tiff[:2] == b"II" else ">"
    at = struct.unpack(order + "I", tiff[4:8])[0]
    tags = {}
    for i in range(struct.unpack(order + "H", tiff[at : at + 2])[0]):
        tag, kind, _, value = struct.unpack(order + "HHI4s", tiff[at + 2 + 12 * i : at + 14 + 12 * i])
        tags[tag] = struct.unpack(order + ("H2x" if kind == 3 else "I"), value)[0]
    lines = tiff[tags[273] : tags[273] + tags[279]]
    for name, flags in ("fax", 0), ("fax-inverted", 1):
        size = struct.pack(">HH", 240, 180)
        (out / f"{name}.djvu").write_bytes(form(b"DJVU", info(240, 180), chunk(b"Smmr", b"MMR" + bytes([flags]) + size + lines)))

    for source, name in ("photo-65x33", b"PM44"), ("grey", b"BM44"):
        parts = [data for one, data, _ in chunks_of((out / f"{source}.djvu").read_bytes(), 4) if one == b"BG44"]
        (out / f"old-{source}.djvu").write_bytes(form(name, *(chunk(name, part) for part in parts)))

    layers = [chunk(one, data) for one, data, _ in chunks_of((out / "layers.djvu").read_bytes(), 4) if one[2:] in (b"44", b"bz")]
    (out / "gamma.djvu").write_bytes(form(b"DJVU", info(240, 180, 14), *layers))


def first_mask(data):
    """The mask of a document's first page with the shapes it shares, as a page of its own."""
    places = [at for one, _, at in chunks_of(data, 4) if one == b"FORM"]
    shared = next(part for one, part, _ in chunks_of(data, places[0]) if one == b"Djbz")
    page = {one: part for one, part, _ in chunks_of(data, places[1])}
    return form(b"DJVU", chunk(b"INFO", page[b"INFO"]), chunk(b"Djbz", shared), chunk(b"Sjbz", page[b"Sjbz"]))


def draw(folder):
    random = np.random.RandomState(20261227)
    for width, height in (2, 1), (2, 9), (7, 2), (17, 31), (31, 9), (32, 32), (65, 33), (3, 100), (120, 90):
        ppm(folder / f"photo-{width}x{height}.ppm", photo(random, width, height))
    ppm(folder / "grey.pgm", photo(random, 61, 47).mean(axis=2))
    ppm(folder / "ground.ppm", photo(random, 40, 30))
    ppm(folder / "ink.ppm", photo(random, 20, 15) / 2)
    letters = [random.rand(size, random.randint(3, 10)) < 0.6 for size in (13, 9, 9, 9, 13, 9, 3, 9, 13, 9)]
    pages = [text(random, letters) for _ in range(3)]
    for i, page in enumerate(pages):
        pbm(folder / f"text{i}.pbm", page)
    pbm(folder / "noise.pbm", random.rand(41, 57) < 0.4)
    blocks = np.full((90, 130, 3), 255)
    for _ in range(40):
        x, y = random.randint(0, 115), random.randint(0, 78)
        blocks[y : y + random.randint(2, 12), x : x + random.randint(2, 15)] = random.randint(0, 200, 3)
    ppm(folder / "blocks.ppm", blocks)
    (folder / "both.sep").write_bytes(separate(pages[1], photo(random, 80, 60)))
    (folder / "ant").write_text(
        '(background #FFFFFF) (maparea "#+1" "Next \\"page\\"" (rect 10 20 100 50) (xor)) '
        '(maparea (url "http://example.com/x" "_blank") "" (poly 10 10 60 10 30 90) (none))\n'
    )
    (folder / "txt").write_text(
        '(page 0 0 240 180 (line 20 150 120 166 (word 20 150 60 166 "Hello") (word 66 150 120 166 "w\\303\\266rld")) '
        '(line 20 100 90 112 "Second line"))\n'
    )
    (folder / "outline").write_text(
        '(bookmarks ("First \\"part\\"" "#1" ("Inner w\\303\\266rd" "#two.djvu")) ("Web" "http://example.com/"))\n'
    )


def run(image, folder, script):
    command = ["docker", "run", "--rm", "--network", "none", "--memory", "2g", "-v", f"{folder}:/w", image, "bash", "-c", script]
    subprocess.run(command, check=True, timeout=600)


def main():
    given = Path(sys.argv[1])
    seeds = Path(sys.argv[sys.argv.index("--seeds") + 1]) if "--seeds" in sys.argv else None
    image = "darkraise-djvu-generate"
    subprocess.run(["docker", "build", "-q", "-t", image, "-"], input=f"FROM debian:13\nRUN {SETUP}\n".encode(), check=True, timeout=900)
    with tempfile.TemporaryDirectory() as name:
        folder = Path(name)
        (folder / "out").mkdir()
        (folder / "show").mkdir()
        draw(folder)
        run(image, folder, PACK)
        build(folder)
        (folder / "out" / "rola.djvu").write_bytes((given / "rola.djvu").read_bytes())
        (folder / "out" / "mirbeau.djvu").write_bytes(first_mask((given / "mirbeau.djvu").read_bytes()))
        run(image, folder, SHOW)
        samples = {}
        for shown in sorted((folder / "show").glob("*.ppm"), key=lambda one: (one.name.split("@")[0], int(one.stem.split("@")[1]))):
            _, size, _, pixels = shown.read_bytes().split(b"\n", 3)
            words = shown.with_suffix(".txt").read_bytes().decode("utf-8")
            pages = samples.setdefault(shown.name.split("@")[0].replace("+", "/"), [])
            pages.append({"size": size.decode(), "sha256": hashlib.sha256(pixels).hexdigest(), "text": words.translate({11: 10, 29: 10, 31: 10}).strip()})
        files = sorted(one for one in (folder / "out").rglob("*") if one.is_file())
        archive = ROOT / "cases" / "djvu.zip"
        archive.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as target:
            for one in files:
                entry = zipfile.ZipInfo(one.relative_to(folder / "out").as_posix(), (2026, 12, 27, 0, 0, 0))
                entry.compress_type = zipfile.ZIP_DEFLATED
                target.writestr(entry, one.read_bytes())
        (ROOT / "cases.json").write_text(json.dumps({"schemaVersion": 1, "samples": samples}, indent=2, ensure_ascii=False) + "\n")
        if seeds:
            seeds.mkdir(parents=True, exist_ok=True)
            for one in files:
                if one.parent.name == "out" and one.stat().st_size <= MOST_SEED:
                    (seeds / one.name).write_bytes(one.read_bytes())
    print(f"{len(samples)} files, {sum(map(len, samples.values()))} pages, {archive.stat().st_size} bytes")


if __name__ == "__main__":
    main()
