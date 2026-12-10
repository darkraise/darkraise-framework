#!/usr/bin/env python3
"""The Ogg Vorbis conformance set under tests/assets/verification/conformance/vorbis: short files encoded here by
libvorbis (through libsndfile and the soundfile package) and libvorbis's own decode of each, which
VorbisConformanceTests checks the portable decoder against.

  tools/assets/vorbis_conformance.py           encode the cases, decode each into references/<case>.f32 and write
                                               source.json (versions, and per case its shape and SHA-256s)
  tools/assets/vorbis_conformance.py --check   exit 1 when a file differs from its SHA-256 in source.json, or when
                                               libvorbis here decodes a case differently from its reference

A reference is the case's samples as libvorbis returns them, interleaved little-endian 32-bit floats. The signals are
made here from a fixed seed (tones, sweeps, noise bursts and clicks, which make the encoder switch block sizes), so the
files carry no third-party content. The encoder's output depends on the libvorbis version, so regenerating can change
every file; --check needs only a decoder that agrees.
"""

import argparse
import hashlib
import io
import json
import os
import sys

import numpy as np
import soundfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SET = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "vorbis")

# (id, sample rate, channels, frames, compression level 0..1 (0 is the highest quality), signal)
CASES = [
    ("mono-8000-best", 8000, 1, 4000, 0.0, "tones"),
    ("mono-22050-default", 22050, 1, 11025, 0.5, "sweep"),
    ("mono-44100-odd-length", 44100, 1, 12345, 0.4, "tones"),
    ("stereo-44100-transients", 44100, 2, 22050, 0.4, "transients"),
    ("stereo-48000-lowest", 48000, 2, 14400, 1.0, "sweep"),
    ("stereo-32000-silence-gap", 32000, 2, 9600, 0.6, "gap"),
    ("three-44100", 44100, 3, 4410, 0.5, "transients"),
    ("six-48000", 48000, 6, 4800, 0.3, "tones"),
]


def signal(kind, rate, channels, frames):
    rng = np.random.default_rng(20261210)
    t = np.arange(frames) / rate
    out = np.zeros((frames, channels))
    for c in range(channels):
        if kind == "tones":
            out[:, c] = 0.3 * np.sin(2 * np.pi * (220 * (c + 1)) * t) + 0.1 * np.sin(2 * np.pi * 1375.5 * t)
        elif kind == "sweep":
            f = 50 + (rate / 2.5 - 50) * t / t[-1]
            out[:, c] = 0.5 * np.sin(2 * np.pi * np.cumsum(f) / rate + c)
        elif kind == "transients":
            out[:, c] = 0.05 * rng.standard_normal(frames)
            for start in range(rate // 20 + c * 97, frames, rate // 7):
                burst = min(64, frames - start)
                out[start : start + burst, c] += 0.9 * np.sign(rng.standard_normal(burst))
        elif kind == "gap":
            out[:, c] = 0.4 * np.sin(2 * np.pi * 440 * t + c)
            out[frames // 3 : 2 * frames // 3, c] = 0
    return np.clip(out, -1, 1).astype(np.float32)


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def decode(ogg):
    samples, rate = soundfile.read(io.BytesIO(ogg), dtype="float32", always_2d=True)
    return samples, rate


def write():
    os.makedirs(os.path.join(SET, "cases"), exist_ok=True)
    os.makedirs(os.path.join(SET, "references"), exist_ok=True)
    cases = {}
    for case, rate, channels, frames, level, kind in CASES:
        buffer = io.BytesIO()
        soundfile.write(buffer, signal(kind, rate, channels, frames), rate, format="OGG", subtype="VORBIS", compression_level=level)
        ogg = buffer.getvalue()
        samples, decoded_rate = decode(ogg)
        reference = samples.astype("<f4").tobytes()
        with open(os.path.join(SET, "cases", f"{case}.ogg"), "wb") as f:
            f.write(ogg)
        with open(os.path.join(SET, "references", f"{case}.f32"), "wb") as f:
            f.write(reference)
        cases[case] = {
            "sampleRate": decoded_rate,
            "channels": samples.shape[1],
            "frames": samples.shape[0],
            "case": sha256(ogg),
            "reference": sha256(reference),
        }
    source = {
        "schemaVersion": 1,
        "note": "Encoded and decoded by tools/assets/vorbis_conformance.py from signals it makes; no third-party content.",
        "licence": "the repository's own",
        "reference": {"libsndfile": soundfile.__libsndfile_version__, "soundfile": soundfile.__version__},
        "tolerance": "every sample within 2^-15 of the reference, and the frame count equal",
        "cases": cases,
    }
    with open(os.path.join(SET, "source.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(source, f, indent=2)
        f.write("\n")


def check():
    with open(os.path.join(SET, "source.json"), encoding="utf-8") as f:
        source = json.load(f)
    failures = []
    for case, entry in source["cases"].items():
        with open(os.path.join(SET, "cases", f"{case}.ogg"), "rb") as f:
            ogg = f.read()
        with open(os.path.join(SET, "references", f"{case}.f32"), "rb") as f:
            reference = f.read()
        if sha256(ogg) != entry["case"]:
            failures.append(f"{case}.ogg differs from its SHA-256")
        if sha256(reference) != entry["reference"]:
            failures.append(f"{case}.f32 differs from its SHA-256")
        samples, _ = decode(ogg)
        expected = np.frombuffer(reference, dtype="<f4").reshape(-1, entry["channels"])
        if samples.shape != expected.shape or np.abs(samples - expected).max() > 2**-15:
            failures.append(f"{case}: libvorbis here decodes it differently from its reference")
    for failure in failures:
        print(failure, file=sys.stderr)
    return 1 if failures else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    if args.check:
        return check()
    write()
    return 0


if __name__ == "__main__":
    sys.exit(main())
