#!/usr/bin/env python3
"""Writes the corpus of compressed sound: tests/assets/verification/conformance/audio (cases/audio.zip, source.json).

Short files of FLAC, MP3, MPEG layer II, Opus, Vorbis and uncompressed sound that FFmpeg writes from tones and noise it makes
itself, also in the containers that hold them, and what a reference decoder hears in them: for sound without loss the SHA-256 of
its samples with 24 bits, for the rest a FLAC file with 16 bits. Opus is decoded by libopus, everything else by FFmpeg.

Usage: python3 tools/conformance/audio_generate.py   (needs ffmpeg 7.1 with libopus, libvorbis and libmp3lame)
"""

import hashlib
import json
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "audio"

# A rising tone, a high one that comes and goes, and noise; the right channel is another.
LEFT = "0.3*sin(2*PI*(300+900*t)*t)+0.1*sin(2*PI*2500*t)*gt(sin(2*PI*4*t)\\,0)"
RIGHT = "0.25*sin(2*PI*(500+300*t)*t)+0.08*(2*random(0)-1)*gt(sin(2*PI*3*t)\\,0)"


def tones(channels: int, rate: int, seconds: float = 0.7) -> list[str]:
    parts = [LEFT, RIGHT, "0.2*sin(2*PI*700*t)", "0.2*sin(2*PI*60*t)", f"0.5*({LEFT})", f"0.5*({RIGHT})"][:channels]
    layout = {1: "mono", 2: "stereo", 6: "5.1"}[channels]
    return ["-f", "lavfi", "-i", f"aevalsrc={'|'.join(parts)}:s={rate}:d={seconds}:c={layout}"]


OPUS = ["-c:a", "libopus"]
MP3 = ["-c:a", "libmp3lame"]
VORBIS = ["-c:a", "libvorbis"]
FLAC = ["-c:a", "flac"]

# How far a sample may be from the reference, of which half a step of 16 bits is its rounding. SIMD makes libopus differ a little.
CLOSE, OPUS_CLOSE = 5e-5, 5e-4

# The name of a file, what makes it, and how close it has to be; None for sound without loss.
CASES = {
    "flac-16.flac": ([*tones(2, 44100), *FLAC, "-sample_fmt", "s16"], None),
    "flac-24.flac": ([*tones(2, 96000, 0.3), *FLAC, "-sample_fmt", "s32", "-compression_level", "12"], None),
    "flac-mono.flac": ([*tones(1, 8000), *FLAC, "-sample_fmt", "s16", "-compression_level", "0"], None),
    "flac-5.1.flac": ([*tones(6, 48000, 0.3), *FLAC, "-sample_fmt", "s16"], None),
    "pcm-s16.mkv": ([*tones(2, 44100, 0.3), "-c:a", "pcm_s16le"], None),
    "pcm-s16be.mov": ([*tones(2, 44100, 0.3), "-c:a", "pcm_s16be"], None),
    "pcm-s24.mov": ([*tones(1, 48000, 0.3), "-c:a", "pcm_s24le"], None),
    "pcm-u8.mkv": ([*tones(1, 8000, 0.3), "-c:a", "pcm_u8"], None),
    "mp3-cbr.mp3": ([*tones(2, 44100), *MP3, "-b:a", "128k"], CLOSE),
    "mp3-vbr.mp3": ([*tones(2, 48000), *MP3, "-q:a", "2"], CLOSE),
    "mp3-apart.mp3": ([*tones(2, 32000), *MP3, "-b:a", "96k", "-joint_stereo", "0"], CLOSE),
    "mp3-v2.mp3": ([*tones(1, 22050), *MP3, "-b:a", "40k"], CLOSE),
    "mp3-v25.mp3": ([*tones(1, 8000), *MP3, "-b:a", "16k"], CLOSE),
    "mp2.mp2": ([*tones(2, 48000), "-c:a", "mp2", "-b:a", "192k"], CLOSE),
    "mp2-v2.mp2": ([*tones(1, 24000), "-c:a", "mp2", "-b:a", "48k"], CLOSE),
    "opus-music.ogg": ([*tones(2, 48000), *OPUS, "-b:a", "96k"], OPUS_CLOSE),
    "opus-voice.ogg": ([*tones(1, 48000), *OPUS, "-b:a", "14k", "-application", "voip", "-frame_duration", "60"], OPUS_CLOSE),
    "opus-both.ogg": ([*tones(1, 48000), *OPUS, "-b:a", "32k", "-application", "voip"], OPUS_CLOSE),
    "opus-short.ogg": (
        [*tones(2, 48000), *OPUS, "-b:a", "128k", "-application", "lowdelay", "-frame_duration", "2.5"],
        OPUS_CLOSE,
    ),
    "opus-5.1.ogg": ([*tones(6, 48000), *OPUS, "-b:a", "256k", "-mapping_family", "1"], OPUS_CLOSE),
    "vorbis.ogg": ([*tones(2, 44100), *VORBIS, "-q:a", "4"], CLOSE),
}

# Copies in other containers: the file they are of, whether they are as long, and what else FFmpeg is told. Those that are not say
# in thousandths of a second how much of the last packet is heard, or not at all.
COPIES = {
    "opus-music.webm": ("opus-music.ogg", False, []),
    "opus-music.mp4": ("opus-music.ogg", True, []),
    "opus-music-fragments.mp4": ("opus-music.ogg", False, ["-movflags", "+frag_keyframe+empty_moov+default_base_moof"]),
    "opus-music.ts": ("opus-music.ogg", False, []),
    "opus-5.1.mkv": ("opus-5.1.ogg", False, []),
    "opus-voice.mp4": ("opus-voice.ogg", True, []),
    "mp3-cbr.mp4": ("mp3-cbr.mp3", False, []),
    "mp3-cbr.mkv": ("mp3-cbr.mp3", False, []),
    "mp3-vbr.mov": ("mp3-vbr.mp3", False, []),
    "mp2.ts": ("mp2.mp2", True, []),
    "vorbis.mp4": ("vorbis.ogg", True, []),
    "vorbis.webm": ("vorbis.ogg", False, []),
    "flac-16.ogg": ("flac-16.flac", True, []),
    "flac-16.mkv": ("flac-16.flac", True, []),
    "flac-16.mp4": ("flac-16.flac", True, []),
}

# Files behind each other, which are heard as one.
CHAINS = {
    "opus-chained.ogg": ["opus-music.ogg", "opus-short.ogg"],
    "vorbis-chained.ogg": ["vorbis.ogg", "vorbis.ogg"],
}


def ffmpeg(*arguments: str) -> bytes:
    run = subprocess.run(["ffmpeg", "-v", "error", "-nostdin", "-y", *arguments], capture_output=True, timeout=100, check=False)
    if run.returncode != 0:
        sys.exit(f"ffmpeg failed: {run.stderr.decode(errors='replace')}\n{arguments}")
    return run.stdout


def main() -> None:
    cases: dict[str, dict] = {}
    exact = ["-fflags", "+bitexact", "-flags", "+bitexact"]
    version = subprocess.run(["ffmpeg", "-version"], capture_output=True, text=True, check=True).stdout.split("\n")[0]
    with tempfile.TemporaryDirectory() as folder:
        place = Path(folder)
        for name, (command, close) in CASES.items():
            path = str(place / name)
            serial = ["-serial_offset", str(len(cases) + 1)] if name.endswith(".ogg") else []
            ffmpeg(*command, *exact, *serial, path)
            decoder = ["-c:a", "libopus"] if name.startswith("opus") else []
            if close is None:
                pcm = ffmpeg(*decoder, "-i", path, "-f", "s24le", "-c:a", "pcm_s24le", "-")
                cases[name] = {"sha256": hashlib.sha256(pcm).hexdigest()}
            else:
                # FFmpeg does not always cut the last packet of Vorbis where the file says.
                length = ["-t", "0.7"] if name.startswith("vorbis") else []
                ffmpeg(*decoder, "-i", path, *length, *FLAC, "-sample_fmt", "s16", "-compression_level", "12", *exact, path + ".flac")
                cases[name] = {"reference": name + ".flac", "tolerance": close}
        for name, (of, is_whole, options) in COPIES.items():
            # FFmpeg cannot copy Vorbis from Ogg to MP4, nor say in Matroska what is not heard of copied MP3. It makes the same
            # packets once more.
            source = CASES[of][0] if of.startswith("vorbis") or name == "mp3-cbr.mkv" else ["-i", str(place / of), "-c", "copy"]
            ffmpeg(*source, *options, *exact, str(place / name))
            cases[name] = {"of": [of], "isWhole": is_whole}
        for name, parts in CHAINS.items():
            (place / name).write_bytes(b"".join((place / part).read_bytes() for part in parts))
            cases[name] = {"of": parts, "isWhole": True}
        (place / "cases.json").write_text(json.dumps(cases, indent=1) + "\n")
        archive = ROOT / "cases" / "audio.zip"
        archive.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
            for path in sorted(place.iterdir()):
                out.writestr(zipfile.ZipInfo(path.name, (2026, 1, 1, 0, 0, 0)), path.read_bytes(), zipfile.ZIP_DEFLATED)
    source = {
        "generator": "tools/conformance/audio_generate.py",
        "ffmpeg": version.split()[2],
        "licence": "Made by the generator from tones and noise of its own",
        "sha256": {"cases/audio.zip": hashlib.sha256(archive.read_bytes()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n")
    print(f"{len(cases)} cases, {archive.stat().st_size} bytes")


if __name__ == "__main__":
    main()
