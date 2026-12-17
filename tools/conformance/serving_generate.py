#!/usr/bin/env python3
"""Generates the serving corpus conformance/serving: the sources and the cases ImageServer is checked on.

    serving_generate.py --out <dir>
    serving_generate.py --inputs

--out writes source.json, cases.json and sources/ into <dir>, which must not exist. The references (references/) are
not written here: ServingConformanceTests writes them when DARKRAISE_WRITE_SERVING_REFERENCES=1 is set, after checking
that Serving's bytes equal the composition's, so generate.py's --verify leaves references/ out of its comparison.

--inputs prints, one per line, the repository path of each committed file of another corpus the generator reads: the
ICC profiles of conformance/icc it embeds.

The sources are built from libjpeg-turbo's testorig.ppm photograph (pinned as in conformance/png-encode) and fixed
patterns, encoded by Pillow. Pillow's encoders (libjpeg-turbo, libwebp, zlib) decide the bytes, so a regeneration
matches the committed corpus byte for byte only with the versions source.json records; a different version is reported
as a notice, the corpus is still written, and its source.json records the versions found, so --verify names it.

Orientation sources hold an upright image with four solid corner blocks of known colours, stored transformed by the
inverse of their EXIF orientation; Pillow's own exif_transpose must give the corners back, or the run stops.
"""
import argparse
import hashlib
import io
import json
import os
import shutil
import sys
import tempfile

from generate import DEFAULT_ROOT, GenerateError, REPO_ROOT, extract_members, fetch, write_json

try:
    from PIL import Image, ImageChops, ImageDraw, ImageOps, features
    import PIL
except ImportError:  # pragma: no cover - reported at run time
    Image = None

PHOTO = {
    "name": "photo",
    "url": "https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.1.4.1/libjpeg-turbo-3.1.4.1.tar.gz",
    "sha256": "ecae8008e2cc9ade2f2c1bb9d5e6d4fb73e7c433866a056bd82980741571a022",
    "size": 2528617,
    "version": "3.1.4.1",
    "origin": "libjpeg-turbo 3.1.4.1 release source archive, testimages/testorig.ppm (227x149 colour photograph)",
    "licence": "IJG License and Modified (3-clause) BSD License (libjpeg-turbo LICENSE.md)",
    "member": "*/testimages/testorig.ppm",
}
# The ICC profiles of conformance/icc the sources embed.
PROFILES = {
    "display-p3": "builtin-display-p3.icc",
    "cmyk": "cmyk-lut8.icc",
}
PINNED = {"pillow": "12.3.0", "libjpeg": "6.2", "libwebp": "1.6.0", "zlib": "1.3.1"}
MAX_TOTAL_BYTES = 48 * 1024 * 1024
# The largest full-canvas animated case of serving-memory.json: its canvas, frames and tier.
SERVING_MEMORY = os.path.join(os.path.dirname(DEFAULT_ROOT), "serving-memory.json")
# Upright corner colours, top left, top right, bottom left, bottom right; the blocks are BLOCK pixels square.
CORNERS = ((220, 30, 30), (30, 200, 40), (30, 40, 220), (230, 210, 30))
BLOCK = 32
ORIENTED = (192, 128)
# The display transform of each EXIF orientation (Pillow's exif_transpose) and its inverse, which stores the image.
DISPLAY = {
    2: "FLIP_LEFT_RIGHT", 3: "ROTATE_180", 4: "FLIP_TOP_BOTTOM", 5: "TRANSPOSE",
    6: "ROTATE_270", 7: "TRANSVERSE", 8: "ROTATE_90",
}
INVERSE = {2: "FLIP_LEFT_RIGHT", 3: "ROTATE_180", 4: "FLIP_TOP_BOTTOM", 5: "TRANSPOSE",
           6: "ROTATE_90", 7: "TRANSVERSE", 8: "ROTATE_270"}
# Per source codec: the largest channel difference an upright corner may show after Serving (a PNG output).
CORNER_TOLERANCE = {"jpeg": 10, "png": 2, "webp": 16}


def main(argv):
    parser = argparse.ArgumentParser(prog="serving_generate.py")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out")
    mode.add_argument("--inputs", action="store_true")
    args = parser.parse_args(argv)
    if args.inputs:
        for name in PROFILES.values():
            print(profile_path(name, relative=True))
        return 0
    if Image is None:
        print("::error::serving_generate.py needs Pillow (python3-pil)", file=sys.stderr)
        return 1
    try:
        generate(os.path.abspath(args.out))
    except (GenerateError, OSError, ValueError) as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1
    return 0


def profile_path(name, relative=False):
    path = os.path.join(DEFAULT_ROOT, "icc", "cases", "profiles", name)
    return os.path.relpath(path, REPO_ROOT).replace(os.sep, "/") if relative else path


def versions():
    return {
        "pillow": PIL.__version__,
        "libjpeg": features.version("jpg"),
        "libwebp": features.version("webp"),
        "zlib": features.version("zlib"),
    }


def generate(out):
    if os.path.lexists(out):
        raise GenerateError(f"out-dir exists: {out}")
    found = versions()
    for name, want in PINNED.items():
        if found[name] != want:
            print(f"::notice::{name} {found[name]} differs from the pinned {want}: the sources' bytes may differ "
                  "from the committed corpus", file=sys.stderr)
    profiles = {}
    for key, name in PROFILES.items():
        with open(profile_path(name), "rb") as f:
            data = f.read()
        if data.startswith(b"version https://git-lfs"):
            raise GenerateError(f"{profile_path(name, relative=True)} is a Git LFS pointer: fetch conformance/icc first")
        profiles[key] = data

    with tempfile.TemporaryDirectory(prefix="serving-generate-") as work:
        members = {}
        extract_members(fetch(PHOTO), PHOTO["member"], work, members)
        if len(members) != 1:
            raise GenerateError(f"{PHOTO['member']} matches {len(members)} members")
        with Image.open(next(iter(members.values()))) as image:
            photo = image.convert("RGB")
            photo.load()

    stage = out + ".partial"
    if os.path.lexists(stage):
        shutil.rmtree(stage)
    os.makedirs(os.path.join(stage, "sources"))
    cases, sources = [], []
    for case in build_cases(photo, profiles):
        path = os.path.join(stage, case["source"])
        with open(path, "wb") as f:
            f.write(case.pop("bytes"))
        digest = sha256(path)
        sources.append({"file": case["source"], "sha256": digest, "size": os.path.getsize(path)})
        case["sha256"] = digest
        cases.append(case)

    total = sum(s["size"] for s in sources)
    if total > MAX_TOTAL_BYTES:
        raise GenerateError(f"the sources hold {total} bytes, above the corpus's {MAX_TOTAL_BYTES}")
    cases.sort(key=lambda c: c["id"])
    sources.sort(key=lambda s: s["file"])
    write_json(os.path.join(stage, "cases.json"), {"schemaVersion": 1, "cases": cases})
    write_json(os.path.join(stage, "source.json"), {
        "schemaVersion": 1,
        "photo": PHOTO,
        "profiles": {key: {"file": profile_path(name, relative=True), "sha256": hashlib.sha256(profiles[key]).hexdigest()}
                     for key, name in PROFILES.items()},
        # The versions found, so a regeneration under other encoders differs in source.json and names its cause.
        "encoders": found,
        "sources": sources,
    })
    os.replace(stage, out)


def build_cases(photo, profiles):
    """Yields every case with its source's bytes under "bytes"."""
    def scaled(width, height):
        return photo.resize((width, height), Image.Resampling.LANCZOS)

    def out(fmt, size, mode="fit", **extra):
        entry = {"format": fmt, "size": list(size) if isinstance(size, tuple) else [size, size], "mode": mode}
        entry.update(extra)
        return entry

    def case(case_id, ext, data, outputs, **extra):
        entry = {"id": case_id, "source": f"sources/{case_id}.{ext}", "outputs": outputs}
        entry.update(extra)
        entry["bytes"] = data
        return entry

    base = scaled(640, 420)
    exif = Image.Exif()
    exif[0x0112] = 1
    exif[0x010F] = "Darkraise"
    exif[0x0110] = "serving corpus"
    xmp = (b'<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">'
           b'<rdf:Description rdf:about="" xmlns:tiff="http://ns.adobe.com/tiff/1.0/" tiff:Orientation="1"/>'
           b'</rdf:RDF></x:xmpmeta>')
    yield case("jpeg-baseline", "jpg", encode(base, "JPEG", quality=90, subsampling=2, exif=exif.tobytes(), xmp=xmp), [
        out("webp", 256),
        out("jpeg", (200, 200), "cover", metadata="all"),
        out("png", (300, 100), "exact", metadata="all"),
    ])
    yield case("jpeg-progressive", "jpg", encode(base, "JPEG", quality=85, progressive=True), [
        out("webp", 320, linearLight=True),
        out("jpeg", 160),
    ])
    # A 1/8 decode: the box is at most an eighth of the stored size, so the decoder delivers 256x168.
    yield case("jpeg-scaled", "jpg", encode(scaled(2048, 1344), "JPEG", quality=90), [out("webp", 200)],
               decodedSize=[256, 168])
    cmyk = scaled(320, 210).convert("CMYK")
    yield case("jpeg-cmyk-icc", "jpg", encode(cmyk, "JPEG", quality=90, icc_profile=profiles["cmyk"]), [
        out("webp", 200),
        out("jpeg", 100),
    ])
    yield case("jpeg-cmyk", "jpg", encode(cmyk, "JPEG", quality=90), [out("png", 160, linearLight=True)])
    gray = scaled(320, 210).convert("L")
    yield case("jpeg-gray", "jpg", encode(gray, "JPEG", quality=90), [out("png", 160), out("jpeg", 120)])
    yield case("jpeg-display-p3", "jpg", encode(scaled(320, 210), "JPEG", quality=90,
                                                icc_profile=profiles["display-p3"]), [
        out("webp", 200),
        out("png", 200, profile="display-p3"),
    ])

    rgba = with_alpha(scaled(320, 210))
    yield case("png-rgba", "png", encode(rgba, "PNG"), [
        out("webp", 200),
        out("jpeg", 200),
        out("png", (128, 128), "cover"),
    ])
    yield case("png-gray", "png", encode(gray, "PNG"), [out("png", 100), out("webp", 100)])
    yield case("webp-lossy", "webp", encode(scaled(320, 210), "WEBP", quality=80, method=4), [
        out("jpeg", 200),
        out("png", (400, 300), "cover", allowUpscale=True),
    ])
    yield case("webp-lossless", "webp", encode(rgba, "WEBP", lossless=True, quality=100, method=4), [
        out("png", 160),
        out("webp", 160),
    ])

    small = scaled(160, 105)
    yield case("bmp", "bmp", encode(small, "BMP"), [out("webp", 100)])
    yield case("tga", "tga", encode(with_alpha(small), "TGA"), [out("png", 100)])
    yield case("pnm", "ppm", encode(small, "PPM"), [out("jpeg", 100)])
    yield case("qoi", "qoi", encode(with_alpha(small), "QOI"), [out("webp", 100)])
    yield case("ico", "ico", encode(with_alpha(scaled(64, 64)), "ICO", sizes=[(64, 64), (32, 32)],
                                    bitmap_format="bmp"), [out("png", 48)])

    apng = [with_alpha(shifted(small, k * 9)) for k in range(6)]
    yield case("apng", "png", animate(apng, "PNG", [40, 80, 120, 40, 80, 120], loop=3), [
        out("webp", 128, animate=True),
        out("gif", 100, animate=True),
        out("png", 64),
    ])
    frames = [shifted(scaled(200, 131), k * 11) for k in range(8)]
    yield case("gif-animated", "gif", animate(frames, "GIF", [100, 50, 100, 50, 100, 50, 100, 200], loop=0), [
        out("webp", 160, animate=True),
        out("png", 100, animate=True),
        out("jpeg", 100),
    ])
    yield case("webp-animated", "webp", animate(frames[:6], "WEBP", [70, 70, 140, 70, 70, 140], loop=2, quality=75,
                                                method=4), [
        out("gif", 128, animate=True),
        out("png", 100, animate=True),
        out("webp", 128, animate=True),
    ])

    with open(SERVING_MEMORY, encoding="utf-8") as f:
        largest = json.load(f)["largestAnimated"]
    if largest["format"] != "gif":
        raise GenerateError(f"serving-memory.json's largestAnimated is {largest['format']}; the generator writes GIF")
    width, height, count, tier = largest["width"], largest["height"], largest["frames"], largest["tier"]
    yield case("largest-animated", "gif", largest_gif(width, height, count), [out("webp", tier, animate=True)])

    upright = corner_image()
    for codec, ext in (("jpeg", "jpg"), ("png", "png"), ("webp", "webp")):
        for orientation in range(1, 9):
            stored = upright if orientation == 1 else upright.transpose(getattr(Image.Transpose, INVERSE[orientation]))
            tag = Image.Exif()
            tag[0x0112] = orientation
            options = {"JPEG": {"quality": 95, "subsampling": 0}, "WEBP": {"quality": 95, "method": 4},
                       "PNG": {}}[codec.upper()]
            data = encode(stored, codec.upper(), exif=tag.tobytes(), **options)
            check_upright(data, codec, orientation)
            yield case(f"orient-{codec}-{orientation}", ext, data,
                       [out("png", 120, metadata="all" if codec == "jpeg" else "none")],
                       orientation=orientation, uprightSize=list(ORIENTED),
                       corners={"tolerance": CORNER_TOLERANCE[codec], "colours": [list(c) for c in CORNERS]})


def encode(image, fmt, **options):
    buffer = io.BytesIO()
    image.save(buffer, fmt, **options)
    return buffer.getvalue()


def animate(frames, fmt, durations, loop, **options):
    buffer = io.BytesIO()
    frames[0].save(buffer, fmt, save_all=True, append_images=frames[1:], duration=durations, loop=loop, **options)
    return buffer.getvalue()


def with_alpha(image):
    """The image with a horizontal alpha ramp and a fully transparent ellipse."""
    width, height = image.size
    alpha = Image.linear_gradient("L").rotate(90).resize((width, height), Image.Resampling.BILINEAR)
    alpha = alpha.point(lambda v: 64 + (v * 191) // 255)
    ImageDraw.Draw(alpha).ellipse((width // 3, height // 3, width // 2, height // 2), fill=0)
    result = image.convert("RGBA")
    result.putalpha(alpha)
    return result


def shifted(image, offset):
    return ImageChops.offset(image, offset, offset // 2)


def largest_gif(width, height, count):
    """count full-canvas frames: every pixel changes from one frame to the next, so no frame is a sub-rectangle."""
    rows = bytearray()
    for y in range(height):
        rows.extend(((x >> 5) + (y >> 3)) & 0xFF for x in range(width))
    base = Image.frombytes("L", (width, height), bytes(rows))
    palette = []
    for i in range(256):
        palette += [i, (i * 3) & 0xFF, 255 - i]
    frames = []
    for k in range(count):
        frame = Image.frombytes("P", (width, height), base.point(lambda v, k=k: (v + k) & 0xFF).tobytes())
        frame.putpalette(palette)
        frames.append(frame)
    return animate(frames, "GIF", 40, loop=0, optimize=False)


def corner_image():
    width, height = ORIENTED
    image = Image.new("RGB", ORIENTED)
    draw = ImageDraw.Draw(image)
    for y in range(0, height, 8):
        for x in range(0, width, 8):
            draw.rectangle((x, y, x + 7, y + 7), fill=(96 + (x % 64), 96 + (y % 64), 128))
    origins = ((0, 0), (width - BLOCK, 0), (0, height - BLOCK), (width - BLOCK, height - BLOCK))
    for (x, y), colour in zip(origins, CORNERS):
        draw.rectangle((x, y, x + BLOCK - 1, y + BLOCK - 1), fill=colour)
    return image


def check_upright(data, codec, orientation):
    """Stops unless Pillow's own exif_transpose gives the upright corner colours back."""
    with Image.open(io.BytesIO(data)) as image:
        upright = ImageOps.exif_transpose(image).convert("RGB")
    if upright.size != ORIENTED:
        raise GenerateError(f"orient-{codec}-{orientation}: Pillow shows it {upright.size}, not {ORIENTED}")
    width, height = ORIENTED
    for (x, y), colour in zip(((0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1)), CORNERS):
        got = upright.getpixel((x, y))
        if max(abs(a - b) for a, b in zip(got, colour)) > CORNER_TOLERANCE[codec]:
            raise GenerateError(f"orient-{codec}-{orientation}: Pillow reads corner ({x},{y}) as {got}, not {colour}")


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
