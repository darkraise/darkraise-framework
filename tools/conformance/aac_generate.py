#!/usr/bin/env python3
"""Writes the corpus of AAC: tests/assets/verification/conformance/aac (cases/aac.zip, source.json).

Short files that FFmpeg (low complexity) and fdkaac (high efficiency) write from tones and noise of audio_generate.py, also in the
containers that hold them, and what FFmpeg hears in them, as FLAC files with 16 bits. FFmpeg's encoder is told not to replace noise,
because every decoder makes noise of its own.

Usage: python3 tools/conformance/aac_generate.py   (needs ffmpeg 7.1, and docker for Debian's fdkaac)
"""

import hashlib
import json
import subprocess
import tempfile
import zipfile
from pathlib import Path

from audio_generate import FLAC, ffmpeg, tones

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "aac"
IMAGE = "darkraise-aac-generate"
SETUP = (
    "sed -i 's/^Components: main$/Components: main contrib non-free/' /etc/apt/sources.list.d/debian.sources"
    " && apt-get update -qq && apt-get install -y -qq fdkaac"
)

AAC = ["-c:a", "aac", "-aac_pns", "0"]
MANY = "aevalsrc=" + "|".join(f"0.1*sin(2*PI*{300 + 170 * i}*t)" for i in range(8)) + ":s=48000:d=0.7:c=7.1"

# How far a sample may be from the reference, of which half a step of 16 bits is its rounding.
CLOSE, HIGH_CLOSE = 5e-5, 2e-4

CASES = {
    "lc.aac": [*tones(2, 44100), *AAC, "-b:a", "128k"],
    "lc-48.mp4": [*tones(2, 48000), *AAC, "-b:a", "96k"],
    "lc-96.mp4": [*tones(2, 96000), *AAC, "-b:a", "256k"],
    "lc-8.aac": [*tones(1, 8000), *AAC, "-b:a", "16k"],
    "lc-mono.mp4": [*tones(1, 22050), *AAC, "-b:a", "32k"],
    "lc-low.aac": [*tones(2, 32000), *AAC, "-b:a", "40k"],
    "lc-5.1.mp4": [*tones(6, 48000), *AAC, "-b:a", "320k"],
    "lc-7.1.mp4": ["-f", "lavfi", "-i", MANY, *AAC, "-b:a", "384k"],
}

# What fdkaac makes: channels, sample rate, the profile (5 has high frequencies added, 29 a second channel too), bits a second, and
# seconds and more options where they matter. A seek needs a second before its place, which only the long ones have.
HIGH_CASES = {
    "he.aac": (2, 48000, 5, 48000),
    "he-44.mp4": (2, 44100, 5, 64000),
    "he-32.aac": (2, 32000, 5, 32000),
    "he-half.mp4": (2, 32000, 5, 64000, 0.7, "-s 1"),
    "he-long.aac": (1, 32000, 5, 24000, 4),
    "he-mono.aac": (1, 48000, 5, 24000),
    "he-5.1.mp4": (6, 48000, 5, 160000),
    "ps.aac": (2, 48000, 29, 24000),
    "ps-44.mp4": (2, 44100, 29, 32000),
    "ps-24.aac": (2, 24000, 29, 16000),
    "ps-long.aac": (2, 32000, 29, 24000, 4),
}

# Copies in other containers.
COPIES = {
    "lc.mp4": "lc.aac",
    "lc.mkv": "lc.aac",
    "lc.ts": "lc.aac",
    "he.ts": "he.aac",
    "he.mkv": "he.aac",
    "ps.ts": "ps.aac",
}


def encode_high(place: Path) -> str:
    subprocess.run(
        ["docker", "build", "-q", "-t", IMAGE, "-"],
        input=f"FROM debian:13\nRUN {SETUP}\n".encode(),
        check=True,
        timeout=900,
        stdout=subprocess.DEVNULL,
    )
    lines = ["set -e", "cd /w", "dpkg-query -W -f '${Version}' fdkaac"]
    for name, (channels, rate, profile, bits, *more) in HIGH_CASES.items():
        seconds, options = (*more, "", "")[:2] if more else (0.7, "")
        ffmpeg(*tones(channels, rate, seconds), "-c:a", "pcm_s16le", str(place / f"{name}.wav"))
        shape = "-f 2" if name.endswith(".aac") else ""
        made = name if shape else f"{name}.m4a"
        lines.append(f"fdkaac -S {shape} -p {profile} -b {bits} {options} {name}.wav -o {made} >&2 && rm {name}.wav")
    command = ["docker", "run", "--rm", "--network", "none", "--memory", "1g", "--ulimit", "fsize=50000000", "-v", f"{place}:/w"]
    run = subprocess.run([*command, IMAGE, "bash", "-c", "\n".join(lines)], capture_output=True, text=True, check=True, timeout=300)
    return run.stdout.strip()


def main() -> None:
    cases: dict[str, dict] = {}
    exact = ["-fflags", "+bitexact", "-flags", "+bitexact"]
    version = subprocess.run(["ffmpeg", "-version"], capture_output=True, text=True, check=True).stdout.split()[2]
    with tempfile.TemporaryDirectory() as folder:
        place = Path(folder)
        encoder = encode_high(place)
        for name, command in CASES.items():
            ffmpeg(*command, *exact, str(place / name))
        for name in HIGH_CASES:
            if name.endswith(".mp4"):
                # FFmpeg says in a way that all players know what is not to be heard at the start.
                made = place / f"{name}.m4a"
                ffmpeg("-i", str(made), "-c", "copy", *exact, str(place / name))
                made.unlink()
        for name in [*CASES, *HIGH_CASES]:
            # FFmpeg makes two equal channels of one that has high frequencies added.
            mono = ["-af", "pan=mono|c0=c0"] if name in ("he-mono.aac", "he-long.aac") else []
            path = str(place / name)
            ffmpeg("-i", path, *mono, *FLAC, "-sample_fmt", "s16", "-compression_level", "12", *exact, path + ".flac")
            cases[name] = {
                "reference": name + ".flac",
                "tolerance": HIGH_CLOSE if name in HIGH_CASES else CLOSE,
                # FFmpeg plays the last packet of an MP4 file to its end.
                "isWhole": name.endswith(".aac"),
            }
        for name, of in COPIES.items():
            ffmpeg("-i", str(place / of), "-c", "copy", *exact, str(place / name))
            cases[name] = {"of": [of], "isWhole": True}
        (place / "cases.json").write_text(json.dumps(cases, indent=1) + "\n")
        archive = ROOT / "cases" / "aac.zip"
        archive.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
            for path in sorted(place.iterdir()):
                out.writestr(zipfile.ZipInfo(path.name, (2026, 1, 1, 0, 0, 0)), path.read_bytes(), zipfile.ZIP_DEFLATED)
    source = {
        "generator": "tools/conformance/aac_generate.py",
        "ffmpeg": version,
        "fdkaac": encoder,
        "licence": "Made by the generator from tones and noise of its own",
        "sha256": {"cases/aac.zip": hashlib.sha256(archive.read_bytes()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n")
    print(f"{len(cases)} cases, {archive.stat().st_size} bytes")


if __name__ == "__main__":
    main()
