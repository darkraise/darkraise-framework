#!/usr/bin/env python3
"""Generates the DDS conformance corpora: tests/assets/verification/conformance/dds and dds-rounding.

Every case is a seeded DDS file. Its reference is Pillow's decode, as 16-bit RGBA PAM (8-bit samples times 257), of
each sub-image written alone as an equivalent single-image file: the same block or pixel bytes under a header Pillow
reads. That checks the codec's sub-image walk (mips, cube faces, array items, volume slices) as well as its pixel
decode, which Pillow reads only for the first image of a file. A DXGI pixel format Pillow does not read is checked
through the legacy bit-mask header that names the same bytes.

`dds` holds the cases Pillow decodes exactly as the codec does; `dds-rounding` the ones where they round to 8 bits
differently: BC6H (Pillow truncates each half-float to 8 bits) and legacy masks narrower than 8 bits (Pillow floors,
the codec rounds). Its tolerance row allows one 8-bit step.

Usage: python3 tools/conformance/dds_generate.py [--check | --seeds]
--check regenerates into a temporary directory and compares every file byte for byte with the committed ones.
--seeds writes the dds-decode fuzz target's seeds (tests/assets/verification/fuzz/dds-decode/seeds) from their own seed:
the heaviest decodes and the longest sub-image walks its limits admit (MaxFrames 16, 1 MiB files).
"""

import hashlib
import io
import json
import platform
import random
import shutil
import struct
import sys
import tempfile
from pathlib import Path

import PIL
from PIL import Image

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance"
FUZZ_SEEDS = ROOT.parent / "fuzz" / "dds-decode" / "seeds"
SEED = 20261210
FUZZ_SEED = 20261211

DDSD = 0x1 | 0x2 | 0x4 | 0x1000  # caps, height, width, pixel format
DDSD_MIPMAPCOUNT = 0x20000
DDSD_DEPTH = 0x800000
DDPF_ALPHAPIXELS = 0x1
DDPF_FOURCC = 0x4
DDPF_RGB = 0x40
DDPF_LUMINANCE = 0x20000
CAPS2_CUBE = 0x200
CAPS2_VOLUME = 0x200000

BLOCK = {"BC1": 8, "BC2": 16, "BC3": 16, "BC4": 8, "BC5": 16, "BC6H": 16, "BC7": 16}
FOURCC = {
    "DXT1": b"DXT1", "DXT3": b"DXT3", "DXT5": b"DXT5", "ATI1": b"ATI1", "BC4U": b"BC4U",
    "ATI2": b"ATI2", "BC5U": b"BC5U", "BC5S": b"BC5S", "YUY2": b"YUY2",
}
FOURCC_BLOCK = {"DXT1": "BC1", "DXT3": "BC2", "DXT5": "BC3", "ATI1": "BC4", "BC4U": "BC4", "ATI2": "BC5", "BC5U": "BC5", "BC5S": "BC5"}
DXGI = {
    "R8G8B8A8_UNORM": 28, "R8G8B8A8_UNORM_SRGB": 29, "B8G8R8A8_UNORM": 87, "B8G8R8X8_UNORM": 88,
    "B5G6R5_UNORM": 85, "B5G5R5A1_UNORM": 86, "B4G4R4A4_UNORM": 115, "R10G10B10A2_UNORM": 24,
    "R8_UNORM": 61, "R8G8_UNORM": 49,
    "BC1_UNORM": 71, "BC1_UNORM_SRGB": 72, "BC2_UNORM": 74, "BC3_UNORM": 77, "BC4_UNORM": 80, "BC5_UNORM": 83,
    "BC5_SNORM": 84, "BC6H_UF16": 95, "BC6H_SF16": 96, "BC7_UNORM": 98, "BC7_UNORM_SRGB": 99,
    "R9G9B9E5_SHAREDEXP": 67,
}
DXGI_BLOCK = {71: "BC1", 72: "BC1", 74: "BC2", 77: "BC3", 80: "BC4", 83: "BC5", 84: "BC5", 95: "BC6H", 96: "BC6H", 98: "BC7", 99: "BC7"}
# sRGB block formats Pillow does not read, as the UNORM format with the same bytes: the codec does not convert sRGB.
DXGI_REFERENCE_ALIAS = {72: 71, 75: 74, 78: 77}
# The legacy bit-mask header naming the same bytes as a DXGI pixel format, for Pillow: flags, bits, R, G, B, A.
DXGI_AS_MASKS = {
    28: (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
    29: (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
    87: (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
    88: (DDPF_RGB, 32, 0xFF0000, 0xFF00, 0xFF, 0),
    85: (DDPF_RGB, 16, 0xF800, 0x7E0, 0x1F, 0),
    86: (DDPF_RGB | DDPF_ALPHAPIXELS, 16, 0x7C00, 0x3E0, 0x1F, 0x8000),
    115: (DDPF_RGB | DDPF_ALPHAPIXELS, 16, 0xF00, 0xF0, 0xF, 0xF000),
    24: (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0x3FF, 0xFFC00, 0x3FF00000, 0xC0000000),
    61: (DDPF_LUMINANCE, 8, 0xFF, 0, 0, 0),
    49: (DDPF_RGB, 16, 0xFF, 0xFF00, 0, 0),
}


class Texture:
    """A DDS file's layout and data: legacy (masks or FourCC) or DX10, with mips, faces, items and depth."""

    def __init__(self, rng, width, height, *, dxgi=None, fourcc=None, masks=None, mips=1, faces=None, items=1,
                 depth=1, cube=False, mode_bits=None):
        self.width, self.height, self.mips, self.items, self.depth = width, height, mips, items, depth
        self.dxgi, self.fourcc, self.masks, self.cube = dxgi, fourcc, masks, cube
        self.faces = faces if faces is not None else ([0, 1, 2, 3, 4, 5] if cube else [0])
        if dxgi is not None:
            self.block = DXGI_BLOCK.get(dxgi)
            self.bits = None if self.block else DXGI_AS_MASKS[dxgi][1] if dxgi in DXGI_AS_MASKS else 32
        elif fourcc is not None:
            self.block = FOURCC_BLOCK.get(fourcc)
            self.bits = None if self.block else 16
        else:
            self.block, self.bits = None, masks[1]
        self.subs = []  # (item, face, mip, slice, w, h, bytes)
        for item in range(items):
            for face in self.faces:
                for mip in range(mips):
                    w, h = max(1, width >> mip), max(1, height >> mip)
                    for _ in range(max(1, depth >> mip)):
                        self.subs.append((item, face, mip, w, h, self.fill(rng, w, h, mode_bits)))

    def size(self, w, h):
        if self.block:
            return max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * BLOCK[self.block]
        return h * ((w * self.bits + 7) // 8)

    def fill(self, rng, w, h, mode_bits):
        data = bytearray(rng.getrandbits(8) for _ in range(self.size(w, h)))
        if mode_bits is not None:
            for at in range(0, len(data), 16):
                mode_bits(rng, data, at)
        return bytes(data)

    def file(self):
        flags = DDSD | (DDSD_MIPMAPCOUNT if self.mips > 1 else 0) | (DDSD_DEPTH if self.depth > 1 else 0)
        caps2 = 0
        if self.cube and self.dxgi is None:
            caps2 = CAPS2_CUBE | sum(0x400 << f for f in self.faces)
        if self.depth > 1 and self.dxgi is None:
            caps2 |= CAPS2_VOLUME
        data = b"".join(sub[5] for sub in self.subs)
        return header(self.width, self.height, self.depth if self.depth > 1 else 0, self.mips, flags, caps2,
                      self.dxgi, self.fourcc, self.masks, self.items, self.cube, self.depth > 1) + data

    def alone(self, sub):
        """The sub-image as a single-image file Pillow reads."""
        _, _, _, w, h, data = sub
        if self.dxgi is not None and self.dxgi in DXGI_AS_MASKS:
            return header(w, h, 0, 1, DDSD, 0, None, None, DXGI_AS_MASKS[self.dxgi], 1, False, False) + data
        dxgi = DXGI_REFERENCE_ALIAS.get(self.dxgi, self.dxgi)
        return header(w, h, 0, 1, DDSD, 0, dxgi, self.fourcc, self.masks, 1, False, False) + data


def header(width, height, depth, mips, flags, caps2, dxgi, fourcc, masks, items, cube, volume):
    pf_flags, fcc, bits, r, g, b, a = 0, b"\0\0\0\0", 0, 0, 0, 0, 0
    if dxgi is not None:
        pf_flags, fcc = DDPF_FOURCC, b"DX10"
    elif fourcc is not None:
        pf_flags, fcc = DDPF_FOURCC, FOURCC[fourcc]
    else:
        pf_flags, bits, r, g, b, a = masks
    out = b"DDS " + struct.pack("<7I", 124, flags, height, width, 0, depth, mips) + b"\0" * 44
    out += struct.pack("<2I4s5I", 32, pf_flags, fcc, bits, r, g, b, a)
    out += struct.pack("<5I", 0x1000 | (0x400008 if mips > 1 else 0), caps2, 0, 0, 0)
    if dxgi is not None:
        resource = 4 if volume else 3
        out += struct.pack("<5I", dxgi, resource, 0x4 if cube else 0, items, 0)
    return out


def bc7_mode(mode):
    def apply(rng, data, at):
        if mode == 8:
            data[at] = 0
        else:
            data[at] = (data[at] & ~((1 << (mode + 1)) - 1) | (1 << mode)) & 0xFF
    return apply


def bc7_valid(rng, data, at):
    """Leaves a random block's mode alone unless it is the reserved mode 8, which Pillow decodes differently."""
    if data[at] == 0:
        data[at] = 0x80


def bc6_mode(value, width):
    def apply(rng, data, at):
        low = data[at] & ~((1 << width) - 1) & 0xFF
        data[at] = low | value
    return apply


def pam(image):
    rgba = image.convert("RGBA")
    out = io.BytesIO()
    out.write(f"P7\nWIDTH {rgba.width}\nHEIGHT {rgba.height}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode())
    samples = rgba.tobytes()
    out.write(struct.pack(f">{len(samples)}H", *(v * 257 for v in samples)))
    return out.getvalue()


def reference(data):
    with Image.open(io.BytesIO(data)) as image:
        image.load()
        return pam(image)


def masks(name):
    return {
        "A8R8G8B8": (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        "X8R8G8B8": (DDPF_RGB, 32, 0xFF0000, 0xFF00, 0xFF, 0),
        "A8B8G8R8": (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
        "R8G8B8": (DDPF_RGB, 24, 0xFF0000, 0xFF00, 0xFF, 0),
        "L8": (DDPF_LUMINANCE, 8, 0xFF, 0, 0, 0),
        "A8L8": (DDPF_LUMINANCE | DDPF_ALPHAPIXELS, 16, 0xFF, 0, 0, 0xFF00),
        "R5G6B5": (DDPF_RGB, 16, 0xF800, 0x7E0, 0x1F, 0),
        "X1R5G5B5": (DDPF_RGB, 16, 0x7C00, 0x3E0, 0x1F, 0),
        "A1R5G5B5": (DDPF_RGB | DDPF_ALPHAPIXELS, 16, 0x7C00, 0x3E0, 0x1F, 0x8000),
        "A4R4G4B4": (DDPF_RGB | DDPF_ALPHAPIXELS, 16, 0xF00, 0xF0, 0xF, 0xF000),
        "A2B10G10R10": (DDPF_RGB | DDPF_ALPHAPIXELS, 32, 0x3FF, 0xFFC00, 0x3FF00000, 0xC0000000),
    }[name]


# Cases Pillow 12.1.1 cannot be the reference for; the codec's own tests cover them (DdsCodecTests).
EXCLUDED_FORMATS = {"BC6H_SF16"}
EXCLUDED = [
    {
        "id": "bc6h-sf16",
        "reason": "Pillow 12.1.1 does not sign-extend a signed BC6H endpoint after adding its delta (BcnDecode.c "
        "decode_bc6_block), so a negative endpoint unquantizes as a large positive one; the codec follows the D3D11 "
        "specification and bcdec, which sign-extend",
    },
    {
        "id": "bc7-reserved",
        "reason": "Pillow 12.1.1 decodes a block with the reserved mode 8 as opaque black; the D3D11 specification, "
        "DirectXTex and bcdec return 0 in every channel, as the codec does",
    },
]


def cases(rng):
    """(directory, id, texture or raw bytes, refuse message or None)."""
    exact, rounding = "dds", "dds-rounding"
    out = []

    def add(directory, case_id, **kw):
        size = kw.pop("size", (16, 16))
        out.append((directory, case_id, Texture(rng, size[0], size[1], **kw), None))

    for fourcc in ["DXT1", "DXT3", "DXT5", "ATI1", "BC4U", "ATI2", "BC5U", "BC5S"]:
        add(exact, f"legacy-{fourcc.lower()}", fourcc=fourcc, size=(32, 32))
    for name in ["BC1_UNORM", "BC1_UNORM_SRGB", "BC2_UNORM", "BC3_UNORM", "BC4_UNORM", "BC5_UNORM", "BC5_SNORM",
                 "BC7_UNORM_SRGB"]:
        add(exact, f"dx10-{name.lower().replace('_', '-')}", dxgi=DXGI[name], size=(32, 32))
    for mode in range(8):
        add(exact, f"bc7-mode-{mode}", dxgi=DXGI["BC7_UNORM"], size=(32, 32), mode_bits=bc7_mode(mode))
    add(exact, "bc7-any-mode", dxgi=DXGI["BC7_UNORM"], size=(64, 64), mode_bits=bc7_valid)
    for name in ["A8R8G8B8", "X8R8G8B8", "A8B8G8R8", "R8G8B8", "L8", "A8L8"]:
        add(exact, f"legacy-{name.lower()}", masks=masks(name))
    for name in ["R8G8B8A8_UNORM", "B8G8R8A8_UNORM", "B8G8R8X8_UNORM", "R8_UNORM", "R8G8_UNORM"]:
        add(exact, f"dx10-{name.lower().replace('_', '-')}", dxgi=DXGI[name])

    # Sizes that are not multiples of 4, down to 1x1, and sub-image walks.
    add(exact, "dxt1-13x7", fourcc="DXT1", size=(13, 7))
    add(exact, "dxt5-5x3", fourcc="DXT5", size=(5, 3))
    add(exact, "bc7-1x1", dxgi=DXGI["BC7_UNORM"], size=(1, 1))
    add(exact, "dxt1-mips", fourcc="DXT1", size=(32, 32), mips=6)
    add(exact, "dxt5-mips-odd", fourcc="DXT5", size=(20, 12), mips=5)
    add(exact, "a8r8g8b8-mips", masks=masks("A8R8G8B8"), size=(16, 8), mips=5)
    add(exact, "a8l8-mips", masks=masks("A8L8"), size=(8, 8), mips=4)
    add(exact, "legacy-cube", fourcc="DXT1", size=(8, 8), mips=2, cube=True)
    add(exact, "legacy-cube-partial", masks=masks("L8"), size=(4, 4), cube=True, faces=[0, 3, 5])
    add(exact, "dx10-cube", dxgi=DXGI["R8G8B8A8_UNORM"], size=(4, 4), mips=3, cube=True)
    add(exact, "dx10-array", dxgi=DXGI["BC7_UNORM"], size=(8, 8), mips=2, items=3)
    add(exact, "dx10-cube-array", dxgi=DXGI["BC1_UNORM"], size=(4, 4), cube=True, items=2)
    add(exact, "legacy-volume", masks=masks("A8R8G8B8"), size=(8, 8), mips=4, depth=4)
    add(exact, "dx10-volume", dxgi=DXGI["BC3_UNORM"], size=(8, 4), mips=2, depth=3)

    # Refusals: a format neither reads, and a file cut short.
    out.append((exact, "refuse-yuy2", Texture(rng, 8, 8, fourcc="YUY2"), "YUY2 is not read"))
    out.append((exact, "refuse-r9g9b9e5", Texture(rng, 4, 4, dxgi=DXGI["R9G9B9E5_SHAREDEXP"]), "DXGI 67 is not read"))
    cut = Texture(rng, 16, 16, fourcc="DXT5").file()
    out.append((exact, "refuse-truncated", cut[: len(cut) - 40], "the pixel data is truncated"))

    for value, width in [(0, 2), (1, 2)] + [(v, 5) for v in (2, 6, 10, 14, 18, 22, 26, 30, 3, 7, 11, 15, 19)]:
        for name in ["BC6H_UF16", "BC6H_SF16"]:
            if name in EXCLUDED_FORMATS:
                continue
            add(rounding, f"bc6h-{'uf16' if name.endswith('UF16') else 'sf16'}-mode-{value}", dxgi=DXGI[name],
                size=(16, 16), mode_bits=bc6_mode(value, width))
    add(rounding, "bc6h-uf16-mips", dxgi=DXGI["BC6H_UF16"], size=(16, 8), mips=3)
    for name in ["R5G6B5", "X1R5G5B5", "A1R5G5B5", "A4R4G4B4", "A2B10G10R10"]:
        add(rounding, f"legacy-{name.lower()}", masks=masks(name))
    for name in ["B5G6R5_UNORM", "B5G5R5A1_UNORM", "B4G4R4A4_UNORM", "R10G10B10A2_UNORM"]:
        add(rounding, f"dx10-{name.lower().replace('_', '-')}", dxgi=DXGI[name])
    return out


def sha(data):
    return hashlib.sha256(data).hexdigest()


def generate(root):
    rng = random.Random(SEED)
    manifests = {}
    for directory, case_id, texture, refuse in cases(rng):
        target = root / directory
        (target / "cases").mkdir(parents=True, exist_ok=True)
        (target / "references").mkdir(parents=True, exist_ok=True)
        data = texture if isinstance(texture, bytes) else texture.file()
        (target / "cases" / f"{case_id}.dds").write_bytes(data)
        row = {"id": case_id, "input": f"cases/{case_id}.dds", "sha256": sha(data)}
        if refuse is not None:
            try:
                reference(data)
            except Exception as error:  # Pillow refuses: the case records why.
                row.update(outcome="refuse", referenceMessage=f"{refuse}; Pillow: {type(error).__name__}: {error}")
            else:
                raise SystemExit(f"{case_id}: Pillow decoded a case meant to be refused")
        else:
            refs = []
            for index, sub in enumerate(texture.subs):
                name = f"references/{case_id}-{index}.pam"
                (target / name).write_bytes(reference(texture.alone(sub)))
                refs.append(name)
            row["outcome"] = "decode"
            if len(refs) == 1:
                row["reference"] = refs[0]
                row["referenceSha256"] = sha((target / refs[0]).read_bytes())
            else:
                row["subImages"] = refs
        manifests.setdefault(directory, []).append(row)

    for directory in manifests:
        source = {
            "set": "commit",
            "origin": "tools/conformance/dds_generate.py, seed %d" % SEED,
            "licence": "generated for this repository",
            "excluded": EXCLUDED if directory == "dds" else [],
        }
        (root / directory / "source.json").write_text(json.dumps(source, indent=2) + "\n", encoding="utf-8", newline="\n")
    for directory, rows in manifests.items():
        manifest = {
            "schemaVersion": 1,
            "format": directory,
            "toleranceId": f"conformance/{directory}",
            "reference": {
                "library": "Pillow",
                "version": PIL.__version__,
                "compiler": f"CPython {platform.python_version()}",
                "os": platform.platform(terse=True),
                "canonical": "rgba16",
            },
            "cases": sorted(rows, key=lambda r: r["id"]),
        }
        (root / directory / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8", newline="\n")


def seeds(rng):
    """(file name, texture): random block modes, reserved ones included, since a seed has no reference."""
    return [
        ("fuzz-worst.dds", Texture(rng, 1020, 1020, dxgi=DXGI["BC7_UNORM"], mode_bits=bc7_valid)),
        ("bc6h-sf16.dds", Texture(rng, 256, 256, dxgi=DXGI["BC6H_SF16"])),
        ("array-16.dds", Texture(rng, 128, 128, dxgi=DXGI["BC1_UNORM"], items=16)),
        ("mips-15.dds", Texture(rng, 16384, 1, fourcc="DXT1", mips=15)),
        ("cube-mips.dds", Texture(rng, 16, 16, dxgi=DXGI["R8G8B8A8_UNORM"], mips=2, cube=True)),
        ("volume-15.dds", Texture(rng, 8, 8, masks=masks("A8R8G8B8"), mips=4, depth=8)),
    ]


def write_seeds(directory):
    directory.mkdir(parents=True, exist_ok=True)
    for name, texture in seeds(random.Random(FUZZ_SEED)):
        (directory / name).write_bytes(texture.file())


def main(argv):
    if argv[1:] == ["--seeds"]:
        write_seeds(FUZZ_SEEDS)
        return 0
    if argv[1:] == ["--check"]:
        with tempfile.TemporaryDirectory() as temp:
            generate(Path(temp))
            bad = []
            for directory in ("dds", "dds-rounding"):
                for path in sorted((Path(temp) / directory).rglob("*")):
                    # The manifest names the host's Python and OS, so only cases and references are compared.
                    if path.is_file() and path.name != "manifest.json":
                        committed = ROOT / directory / path.relative_to(Path(temp) / directory)
                        if not committed.is_file() or committed.read_bytes() != path.read_bytes():
                            bad.append(str(committed))
            for line in bad:
                print(f"differs: {line}")
            return 1 if bad else 0
    if argv[1:]:
        print(__doc__)
        return 2
    for directory in ("dds", "dds-rounding"):
        for sub in ("cases", "references"):
            shutil.rmtree(ROOT / directory / sub, ignore_errors=True)
    generate(ROOT)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
