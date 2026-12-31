#!/usr/bin/env python3
"""Writes the corpus of media containers: tests/assets/verification/conformance/media (cases/media.zip, source.json).

Small files of every container that FFmpeg writes from its own test pictures and tones, and what ffprobe reads in them: the
tracks, and for each packet its times, whether it is a key, its size and the MD5 of its bytes. Where the reader of the framework
means to say something else, the case has null or the other value; `expect` below says why.

Usage: python3 tools/conformance/media_generate.py            (needs ffmpeg and ffprobe 7.1 with libx264, libx265, libvpx, libaom,
                                                               libopus, libvorbis and libmp3lame)
       python3 tools/conformance/media_generate.py --check DIR (compares the copies that the test writes into DIR, when
                                                               DARKRAISE_MEDIA_DIR names it, with the files that they are of: FFmpeg
                                                               decodes both to the same pictures and sound)
"""

import hashlib
import json
import subprocess
import sys
import tempfile
import zipfile
from fractions import Fraction
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "media"
VIDEO = ["-f", "lavfi", "-i", "testsrc2=s=64x48:r=25:d=2"]
SOUND = ["-f", "lavfi", "-i", "sine=f=440:r=48000:d=2"]
SUBTITLES = "1\n00:00:00,200 --> 00:00:00,900\nFirst <i>line</i>\n\n2\n00:00:01,000 --> 00:00:01,500\nSecond \u00fc\n"
H264 = ["-c:v", "libx264", "-x264-params", "bframes=2:keyint=15:info=0", "-pix_fmt", "yuv420p"]
HEVC = ["-c:v", "libx265", "-x265-params", "log-level=none:info=0:keyint=15", "-pix_fmt", "yuv420p"]
VP8 = ["-c:v", "libvpx", "-g", "15", "-b:v", "60k"]
VP9 = ["-c:v", "libvpx-vp9", "-g", "15", "-b:v", "60k"]
AV1 = ["-c:v", "libaom-av1", "-cpu-used", "8", "-g", "15", "-b:v", "60k"]
AAC = ["-c:a", "aac", "-b:a", "48k"]
OPUS = ["-c:a", "libopus", "-b:a", "24k"]
VORBIS = ["-c:a", "libvorbis", "-ac", "2", "-b:a", "48k"]
FLAC = ["-c:a", "flac"]
PCM = ["-f", "lavfi", "-i", "sine=f=440:r=8000:d=1"]

# The name of a file and what makes it. One that begins with "=" is copied from another.
CASES = {
    "h264-aac.mp4": [*VIDEO, *SOUND, *H264, *AAC, "-metadata:s:a:0", "language=vie"],
    "h264-aac-fast.mp4": ["=h264-aac.mp4", "-movflags", "+faststart"],
    "h264-aac-fragments.mp4": ["=h264-aac.mp4", "-movflags", "+frag_keyframe+empty_moov+default_base_moof"],
    "h264-aac-fragments-apart.mp4": ["=h264-aac.mp4", "-movflags", "+frag_keyframe+separate_moof+omit_tfhd_offset"],
    "h264-aac-cmaf.mp4": ["=h264-aac.mp4", "-movflags", "+cmaf"],
    "h264-aac-early.mp4": ["=h264-aac.mp4", "-movflags", "+negative_cts_offsets"],
    "h264-aac.mkv": ["=h264-aac.mp4"],
    "h264-aac.ts": ["=h264-aac.mp4"],
    "h264.m2ts": ["=h264-aac.mp4", "-an", "-mpegts_m2ts_mode", "1"],
    "hevc-ac3.mp4": [*VIDEO, *SOUND, *HEVC, "-c:a", "ac3", "-b:a", "64k", "-tag:v", "hvc1"],
    "hevc-ac3.mkv": ["=hevc-ac3.mp4"],
    "hevc-ac3.ts": ["=hevc-ac3.mp4"],
    "eac3.mp4": [*SOUND, "-c:a", "eac3", "-b:a", "64k"],
    "eac3.ts": ["=eac3.mp4"],
    "mpeg4-mp3.mp4": [*VIDEO, *SOUND, "-c:v", "mpeg4", "-g", "15", "-bf", "2", "-c:a", "libmp3lame", "-b:a", "48k"],
    "mpeg4-mp3.mkv": ["=mpeg4-mp3.mp4"],
    "mpeg2-mp2.ts": [*VIDEO, *SOUND, "-c:v", "mpeg2video", "-g", "15", "-bf", "2", "-c:a", "mp2", "-b:a", "64k"],
    "vp8-vorbis.webm": [*VIDEO, *SOUND, *VP8, *VORBIS],
    "vp8-live.webm": [*VIDEO, *VP8, "-live", "1"],
    "vp8.ivf": [*VIDEO, *VP8],
    "vp9-opus.webm": [*VIDEO, *SOUND, *VP9, *OPUS],
    "vp9-flac.mkv": [*VIDEO, *SOUND, *VP9, *FLAC],
    "vp9.ivf": [*VIDEO, *VP9],
    "av1-opus.mp4": [*VIDEO, *SOUND, *AV1, *OPUS],
    "av1-opus.mkv": ["=av1-opus.mp4"],
    "av1.ivf": ["=av1-opus.mp4", "-an"],
    "opus.ogg": [*SOUND, *OPUS],
    "opus-60ms.ogg": [*SOUND, *OPUS, "-frame_duration", "60", "-serial_offset", "5"],
    "opus.ts": ["=opus.ogg"],
    "vorbis.ogg": [*SOUND, *VORBIS],
    "flac.ogg": [*SOUND, *FLAC],
    "alac.mov": [*PCM, "-c:a", "alac"],
    "pcm.mov": [*PCM, "-c:a", "pcm_s16le"],
    "pcm-24.mov": [*PCM, "-c:a", "pcm_s24le"],
    "pcm-float.mov": [*PCM, "-c:a", "pcm_f32le"],
    "pcm-96k.mp4": [*PCM, "-ar", "96000", "-c:a", "pcm_s16le"],
    "pcm.mkv": [*PCM, "-c:a", "pcm_s24le"],
    "subrip.mkv": ["-i", "SUBTITLES", "-c:s", "srt"],
    "ass.mkv": ["-i", "SUBTITLES", "-c:s", "ass"],
    "webvtt.mkv": ["-i", "SUBTITLES", "-c:s", "webvtt"],
    "text.mp4": [*VIDEO, "-i", "SUBTITLES", *H264, "-c:s", "mov_text"],
}

NAMES = {"pcm_s16le": "pcm_le", "pcm_s24le": "pcm_le", "pcm_f32le": "pcm_float", "mp2": "mp3", "webvtt": "webvtt"}


def run(*command: str) -> bytes:
    return subprocess.run(command, check=True, capture_output=True).stdout


def make(folder: Path) -> None:
    (folder / "in.srt").write_text(SUBTITLES)
    for name, how in CASES.items():
        source = ["-i", str(folder / how[0][1:]), "-c", "copy", *how[1:]] if how[0][0] == "=" else how
        source = [str(folder / "in.srt") if part == "SUBTITLES" else part for part in source]
        run("ffmpeg", "-v", "error", "-y", "-nostdin", *source, "-bitexact", "-threads", "1", str(folder / name))
    # A picture that is turned, and a file that begins within a group of pictures.
    run(*f"ffmpeg -v error -y -display_rotation -90 -i {folder}/h264-aac.mp4 -c copy -an -bitexact {folder}/h264-turned.mp4".split())
    run(*f"ffmpeg -v error -y -ss 0.9 -i {folder}/h264-aac.mp4 -c copy -bitexact {folder}/h264-aac-cut.mp4".split())


def probe(file: Path) -> dict:
    parts = ["-show_packets", "-show_streams", "-show_format", "-show_data_hash", "SHA256", "-of", "json"]
    return json.loads(run("ffprobe", "-v", "error", *parts, str(file)))


def expect(name: str, folder: Path) -> dict:
    """What the reader says of a file, in ticks of a millionth of a second, from what ffprobe says."""
    data = probe(folder / name)
    kind = name.rsplit(".", 1)[1]
    # Transport streams begin at any time, which the reader calls 0.
    base = min(Fraction(stream["start_time"]) for stream in data["streams"]) if kind.endswith("ts") else Fraction(0)
    tracks = []
    for stream in data["streams"]:
        codec, unit = stream.get("codec_name", "?"), Fraction(stream["time_base"])
        packets = []
        for one in data["packets"]:
            if one["stream_index"] != stream["index"]:
                continue
            key, size, digest = "K" in one["flags"], int(one["size"]), one["data_hash"].split(":")[1]
            # An empty text only tells that none is shown.
            if codec == "mov_text" and size == 2:
                continue
            # The framework leaves out start codes and what stands before AAC, and the delimiters of AV1.
            if kind.endswith("ts") and codec in ("h264", "hevc", "aac") or kind == "ivf" and codec == "av1":
                size = digest = None
            packets.append([ticks(one.get("pts"), unit, base), ticks(one.get("dts"), unit, base), key, size, digest])
        # FFmpeg does not tell that the start of Opus in a transport stream is not heard, nor where a picture is in a file whose
        # edit list begins within a group: the list begins 4,864 of 12,800 after the first picture is decoded, which is shown after
        # 1,024.
        # Where pictures are shown before the file says they are decoded, it shows all of them later, and not only decodes earlier.
        late = {("opus.ts", "opus"): -6500, ("h264-aac-cut.mp4", "h264"): 20_000, ("h264-aac-cmaf.mp4", "h264"): -40_000}.get(
            (name, codec), 0
        )
        for packet in packets if late else []:
            packet[0], packet[1] = packet[0] + late, packet[1] + late
        # Nothing is heard of the first packet of Vorbis, which FFmpeg calls earlier than 0 in Ogg.
        if codec == "vorbis" and kind == "ogg":
            packets[0][0] = packets[0][1] = 0
        # FFmpeg finds other decode times where the file has none.
        if kind == "mkv" and stream["codec_type"] == "video" or name == "mpeg2-mp2.ts" and codec == "mpeg2video":
            for packet in packets:
                packet[1] = None
        tracks.append(
            {
                "codec": NAMES.get(codec, codec),
                "size": f'{stream["width"]}x{stream["height"]}' if stream["codec_type"] == "video" else "0x0",
                "sound": f'{stream.get("sample_rate", 0)} {stream.get("channels", 0)}',
                "language": stream.get("tags", {}).get("language", "und"),
                "packets": packets,
            }
        )
    duration = data["format"].get("duration")
    # FFmpeg takes the number of pictures in the head for a time.
    if kind == "ivf":
        shown = [packet[0] for packet in tracks[0]["packets"]]
        duration = (2 * shown[-1] - shown[-2]) / 1_000_000
    return {"duration": duration and float(duration), "tracks": tracks}


def ticks(time: int | None, unit: Fraction, base: Fraction) -> int | None:
    return None if time is None else round((time * unit - base) * 1_000_000)


def frames(file: Path, kind: str) -> list[str]:
    """The digests of what FFmpeg decodes."""
    parts = ["-map", f"0:{kind}", "-fps_mode", "passthrough", "-f", "framemd5", "-"]
    done = subprocess.run(["ffmpeg", "-v", "quiet", "-nostdin", "-i", str(file), *parts], capture_output=True)
    return [line.rsplit(",", 1)[1].strip() for line in done.stdout.decode().splitlines() if line and line[0] != "#"]


def is_same(one: list[str], other: list[str], kind: str) -> bool:
    """Containers cut other parts off the start and the end, or tell nothing of them, but what is between is the same."""
    if len(one) > len(other):
        one, other = other, one
    edge = 2 if kind == "a" else 0
    inner = one[edge : len(one) - edge]
    return any(other[at : at + len(inner)] == inner for at in range(len(other) - len(inner) + 1))


def check(copies: Path) -> int:
    wrong = compared = 0
    with tempfile.TemporaryDirectory() as name, zipfile.ZipFile(ROOT / "cases" / "media.zip") as archive:
        archive.extractall(name)
        for copy in sorted(copies.iterdir()):
            source = Path(name) / copy.name.rsplit("+", 1)[0]
            # A transport stream cannot tell that a picture is turned, and FFmpeg turns it.
            # MPEG audio of layer II it decodes in another way when the container calls it MPEG audio of any layer.
            if copy.name.startswith("h264-turned") and copy.suffix == ".ts" or copy.name == "mpeg2-mp2.ts+.mp4":
                continue
            for kind in "va":
                one, other = frames(source, kind), frames(copy, kind)
                compared += len(other) > 0
                if other and not is_same(one, other, kind):
                    wrong += 1
                    print(f"{copy.name}: {len(other)} of {kind} and not {len(one)}, or others")
    print(f"{compared} tracks of copies, {wrong} wrong")
    return 1 if wrong or not compared else 0


def main() -> int:
    if len(sys.argv) == 3 and sys.argv[1] == "--check":
        return check(Path(sys.argv[2]))
    if len(sys.argv) != 1:
        print(__doc__)
        return 2
    with tempfile.TemporaryDirectory() as name:
        folder = Path(name)
        make(folder)
        (folder / "in.srt").unlink()
        # Files one behind the other are one file of Ogg.
        first, second = (folder / "opus.ogg").read_bytes(), (folder / "opus-60ms.ogg").read_bytes()
        files = {file.name: file.read_bytes() for file in folder.iterdir()}
        cases = {file: expect(file, folder) for file in sorted(files)}
        files["opus-chained.ogg"] = first + second
    files["cases.json"] = json.dumps(cases, indent=0, separators=(",", ":")).encode()
    (ROOT / "cases").mkdir(parents=True, exist_ok=True)
    archive = ROOT / "cases" / "media.zip"
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
        for path, data in sorted(files.items()):
            entry = zipfile.ZipInfo(path, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            out.writestr(entry, data)
    source = {
        "generator": "tools/conformance/media_generate.py",
        "ffmpeg": run("ffmpeg", "-version").decode().split()[2],
        "licence": "Made by the generator from FFmpeg's own test pictures and tones",
        "sha256": {"cases/media.zip": hashlib.sha256(archive.read_bytes()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n")
    print(f"{len(cases)} files, {archive.stat().st_size} bytes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
