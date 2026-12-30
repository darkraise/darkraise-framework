#!/usr/bin/env python3
"""Writes the corpus of compressed video: tests/assets/verification/conformance/video (cases/video.zip, source.json).

Short clips of VP8, VP9, AV1, H.264 and HEVC that FFmpeg writes with libvpx, libaom, SVT-AV1, x264 and x265 from pictures it makes itself, in every depth and layout of colours, and
the MD5 of each frame as FFmpeg decodes it. What its encoders cannot be asked for (frames of another size than those they are made
from, frames shown again, frames that need no other and are no key) comes from the test vectors of libvpx, with their own sums.

Usage: python3 tools/conformance/video_generate.py [--vectors DIR]   (needs ffmpeg 7.1 with these encoders and libdav1d; fetches the vectors when no
                                                                      folder has them)
"""

import argparse
import hashlib
import json
import subprocess
import tempfile
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "video"
VECTORS = "https://storage.googleapis.com/downloads.webmproject.org/test_data/libvpx/"


def pictures(size: str, frames: int = 12, noise: int = 8) -> list[str]:
    return ["-f", "lavfi", "-i", f"testsrc2=s={size}:r=25,noise=alls={noise}:allf=t:all_seed=7", "-frames:v", str(frames)]


VP8 = ["-c:v", "libvpx", "-deadline", "good", "-cpu-used", "1"]
VP9 = ["-c:v", "libvpx-vp9", "-deadline", "good", "-cpu-used", "2", "-row-mt", "0"]


def vp9(size: str, pixels: str, profile: int, *more: str) -> list[str]:
    quality = [] if "-lossless" in more else ["-b:v", "0", "-crf", "36"]
    return [*pictures(size), *VP9, "-pix_fmt", pixels, "-profile:v", str(profile), *quality, *more]


def av1(size: str, pixels: str = "yuv420p", *more: str, frames: int = 12, parameters: str = "") -> list[str]:
    own = ["-aom-params", parameters] if parameters else []
    how = ["-c:v", "libaom-av1", "-cpu-used", "3", "-row-mt", "0", "-b:v", "0", "-crf", "40", *more, *own]
    return [*pictures(size, frames), *how, "-pix_fmt", pixels]


def svt(size: str, parameters: str, frames: int = 24) -> list[str]:
    return [*pictures(size, frames), "-c:v", "libsvtav1", "-preset", "6", "-crf", "45", "-svtav1-params", f"lp=1:{parameters}"]


def h264(size: str, pixels: str = "yuv420p", parameters: str = "", *more: str, frames: int = 12) -> list[str]:
    own = ":".join(part for part in ("lookahead-threads=1", parameters) if part)
    return [*pictures(size, frames), "-pix_fmt", pixels, "-c:v", "libx264", "-crf", "30", *more, "-x264-params", own]


def hevc(size: str, pixels: str = "yuv420p", parameters: str = "", *more: str, frames: int = 12) -> list[str]:
    own = ":".join(part for part in ("log-level=none:pools=none:frame-threads=1", parameters) if part)
    return [*pictures(size, frames), "-pix_fmt", pixels, "-c:v", "libx265", "-crf", "30", "-tag:v", "hvc1", *more, "-x265-params", own]


# The name of a file and what makes it.
CASES = {
    "vp8.webm": [*pictures("98x66", 30), *VP8, "-b:v", "150k", "-auto-alt-ref", "1", "-lag-in-frames", "12"],
    "vp8-simple.webm": [*pictures("64x48"), *VP8, "-b:v", "90k", "-profile:v", "1"],
    "vp8-bilinear.webm": [*pictures("64x48"), *VP8, "-b:v", "90k", "-profile:v", "2"],
    "vp8-whole.webm": [*pictures("64x48"), *VP8, "-b:v", "90k", "-profile:v", "3"],
    "vp8-parts.webm": [*pictures("33x131"), *VP8, "-b:v", "200k", "-slices", "4", "-sharpness", "5"],
    "vp8-resilient.webm": [*pictures("64x48"), *VP8, "-b:v", "90k", "-error-resilient", "default+partitions"],
    "vp9.webm": [*pictures("130x98", 30), *VP9, "-pix_fmt", "yuv420p", "-b:v", "0", "-crf", "36", "-auto-alt-ref", "1"],
    "vp9.mp4": ["=vp9.webm"],
    "vp9.ivf": ["=vp9.webm"],
    "vp9-odd.webm": vp9("67x35", "yuv420p", 0, "-sharpness", "4"),
    "vp9-tiny.webm": vp9("5x3", "yuv420p", 0),
    "vp9-tiles.webm": vp9("514x66", "yuv420p", 0, "-tile-columns", "1", "-tile-rows", "1", "-crf", "50"),
    "vp9-segments.webm": vp9("130x98", "yuv420p", 0, "-aq-mode", "2", "-b:v", "90k"),
    "vp9-segments-cyclic.webm": vp9("130x98", "yuv420p", 0, "-aq-mode", "3", "-b:v", "90k", "-deadline", "realtime"),
    "vp9-parallel.webm": vp9("98x66", "yuv420p", 0, "-frame-parallel", "1"),
    "vp9-resilient.webm": vp9("98x66", "yuv420p", 0, "-error-resilient", "default"),
    "vp9-exact.webm": vp9("66x34", "yuv420p", 0, "-lossless", "1"),
    "vp9-422.webm": vp9("67x35", "yuv422p", 1),
    "vp9-440.webm": vp9("67x35", "yuv440p", 1),
    "vp9-444.webm": vp9("67x35", "yuv444p", 1),
    "vp9-rgb.webm": vp9("67x35", "gbrp", 1),
    "vp9-10.webm": vp9("98x66", "yuv420p10le", 2),
    "vp9-12.webm": vp9("67x35", "yuv420p12le", 2),
    "vp9-10-exact.webm": vp9("34x18", "yuv420p10le", 2, "-lossless", "1"),
    "vp9-422-10.webm": vp9("67x35", "yuv422p10le", 3),
    "vp9-440-12.webm": vp9("67x35", "yuv440p12le", 3),
    "vp9-444-12.webm": vp9("67x35", "yuv444p12le", 3),
    "av1.webm": av1("130x98", "yuv420p", "-lag-in-frames", "19", frames=30),
    "av1.mp4": ["=av1.webm"],
    "av1.ivf": ["=av1.webm"],
    # Order hints of seven bits: the first frames are 64 behind one of the later ones, which is as far before as after.
    "av1-long.webm": [
        *["-f", "lavfi", "-i", "testsrc=s=160x96:r=25,scroll=h=0.01:v=0.006", "-frames:v", "76", "-pix_fmt", "yuv420p"],
        *["-c:v", "libsvtav1", "-preset", "5", "-crf", "40", "-svtav1-params", "lp=1"],
    ],
    "av1-odd.webm": av1("67x35"),
    "av1-tiles.webm": av1("258x130", "yuv420p", "-tiles", "2x2", "-crf", "55"),
    "av1-exact.webm": av1("66x34", parameters="lossless=1"),
    "av1-parallel.webm": av1("98x66", parameters="frame-parallel=1:error-resilient=1"),
    "av1-screen.webm": av1("98x66", "yuv444p", parameters="tune-content=screen:enable-intrabc=1:enable-palette=1"),
    "av1-grain.webm": av1("98x66", parameters="film-grain-test=3"),
    "av1-segments.webm": av1("130x98", parameters="aq-mode=1:deltaq-mode=0"),
    "av1-realtime.webm": av1("130x98", "yuv420p", "-usage", "realtime", "-cpu-used", "7"),
    "av1-gray.webm": av1("67x35", "gray"),
    "av1-422.webm": av1("67x35", "yuv422p"),
    "av1-444.webm": av1("67x35", "yuv444p"),
    "av1-rgb.webm": av1("67x35", "gbrp"),
    "av1-10.webm": av1("98x66", "yuv420p10le"),
    "av1-12.webm": av1("67x35", "yuv420p12le"),
    "av1-444-12.webm": av1("67x35", "yuv444p12le"),
    "av1-svt.webm": svt("130x98", "tile-columns=1:film-grain=5"),
    "av1-superres.webm": svt("192x128", "superres-mode=3:superres-qthres=20"),
    "h264.mp4": h264("130x98", "yuv420p", "keyint=13:bframes=3:b-pyramid=normal:ref=5:partitions=all:8x8dct=1", frames=30),
    "h264.mkv": ["=h264.mp4"],
    "h264.ts": ["=h264.mp4"],
    "h264-baseline.mp4": h264("98x66", "yuv420p", "cabac=0:bframes=0:8x8dct=0:partitions=all", "-profile:v", "baseline"),
    "h264-codes.mp4": h264("98x66", "yuv420p", "cabac=0:bframes=2:8x8dct=1:partitions=all"),
    "h264-tiny.mp4": h264("6x2"),
    "h264-slices.mp4": h264("98x130", "yuv420p", "slices=4:constrained-intra=1:bframes=2"),
    "h264-open.mp4": h264("98x66", "yuv420p", "open-gop=1:keyint=8:min-keyint=1:bframes=3:b-adapt=0", frames=30),
    "h264-refresh.mp4": h264("98x66", "yuv420p", "intra-refresh=1:keyint=8:bframes=2", frames=40),
    "h264-temporal.mp4": h264("98x66", "yuv420p", "direct=temporal:bframes=3:b-adapt=0:weightb=1", frames=20),
    "h264-spatial.mp4": h264("98x66", "yuv420p", "direct=spatial:bframes=3:b-adapt=0:8x8dct=0", frames=20),
    "h264-fade.mp4": [
        *["-f", "lavfi", "-i", "testsrc2=s=98x66:r=25,fade=in:0:16", "-frames:v", "20", "-pix_fmt", "yuv420p"],
        *["-c:v", "libx264", "-crf", "30", "-x264-params", "lookahead-threads=1:weightp=2:bframes=2"],
    ],
    "h264-smooth.mp4": h264("98x66", "yuv420p", "deblock=6,6", "-crf", "42"),
    "h264-sharp.mp4": h264("98x66", "yuv420p", "no-deblock=1"),
    "h264-scales.mp4": h264("98x66", "yuv420p", "cqm=jvt:8x8dct=1"),
    "h264-offsets.mp4": h264("98x66", "yuv420p", "chroma-qp-offset=-9:aq-mode=2:aq-strength=2"),
    "h264-rows.mp4": h264("98x132", "yuv420p", "interlaced=1:bframes=3:ref=4:partitions=all:8x8dct=1:weightb=1", frames=30),
    "h264-rows-codes.mp4": h264("98x68", "yuv420p", "interlaced=1:cabac=0:bframes=2:partitions=all", frames=20),
    "h264-rows-temporal.mp4": h264("98x68", "yuv420p", "interlaced=1:direct=temporal:bframes=3:b-adapt=0", frames=20),
    "h264-rows-intra.mp4": h264("98x68", "yuv420p", "interlaced=1:constrained-intra=1:slices=2:keyint=4"),
    "h264-rows-422.mkv": h264("98x66", "yuv422p10le", "interlaced=1:bframes=2"),
    "h264-exact.mp4": h264("66x34", "yuv420p", "qp=0"),
    "h264-exact-444.mp4": h264("67x35", "yuv444p", "qp=0:cabac=0"),
    "h264-gray.mp4": h264("66x34", "gray"),
    "h264-422.mp4": h264("66x35", "yuv422p"),
    "h264-444.mp4": h264("67x35", "yuv444p", "partitions=all:8x8dct=1:cqm=jvt"),
    "h264-444-codes.mp4": h264("67x35", "yuv444p", "cabac=0:8x8dct=1"),
    "h264-rgb.mp4": [*pictures("67x35"), "-c:v", "libx264rgb", "-pix_fmt", "bgr24", "-crf", "30"],
    "h264-10.mp4": h264("98x66", "yuv420p10le", "bframes=2"),
    "h264-422-10.mp4": h264("66x35", "yuv422p10le", "cabac=0"),
    "h264-444-10.mp4": h264("67x35", "yuv444p10le", "qp=20"),
    "hevc.mp4": hevc("130x98", "yuv420p", "keyint=13:bframes=3:b-pyramid=1:ref=4:amp=1:rect=1:rd=5:ctu=32", frames=30),
    "hevc.mkv": ["=hevc.mp4"],
    "hevc.ts": hevc("130x98", "yuv420p", "keyint=8:bframes=2", "-tag:v", "0", frames=20),
    "hevc-sets.mp4": hevc("98x66", "yuv420p", "repeat-headers=1:keyint=5", "-tag:v", "hev1"),
    "hevc-tiny.mp4": hevc("16x16", "yuv420p", "ctu=16"),
    "hevc-blocks16.mp4": hevc("98x66", "yuv420p", "ctu=16:min-cu-size=8:bframes=2"),
    "hevc-blocks64.mp4": hevc("194x130", "yuv420p", "ctu=64:rect=1:amp=1:limit-modes=0:bframes=3", frames=20),
    "hevc-rows.mp4": hevc("258x194", "yuv420p", "pools=1:ctu=16:wpp=1:bframes=2", "-crf", "36"),
    "hevc-one-row.mp4": hevc("130x98", "yuv420p", "wpp=0:ctu=32:bframes=2"),
    "hevc-slices.mp4": hevc("130x130", "yuv420p", "pools=1:ctu=16:slices=4:bframes=2"),
    "hevc-open.mp4": hevc("98x66", "yuv420p", "open-gop=1:keyint=8:min-keyint=1:bframes=3:b-adapt=0", frames=30),
    "hevc-refresh.mp4": hevc("98x66", "yuv420p", "intra-refresh=1:keyint=8:bframes=2", frames=30),
    "hevc-before.mp4": hevc("98x66", "yuv420p", "bframes=0:ref=5", frames=20),
    "hevc-still.mp4": hevc("98x66", "yuv420p", "no-temporal-mvp=1:bframes=3", frames=20),
    "hevc-layers.mp4": hevc("98x66", "yuv420p", "temporal-layers=2:bframes=3:b-adapt=0", frames=20),
    "hevc-fade.mp4": [
        *["-f", "lavfi", "-i", "testsrc2=s=98x66:r=25,fade=in:0:16", "-frames:v", "20", "-pix_fmt", "yuv420p", "-c:v", "libx265"],
        *["-crf", "30", "-tag:v", "hvc1", "-x265-params", "log-level=none:pools=none:frame-threads=1:weightp=1:weightb=1:bframes=2"],
    ],
    "hevc-smooth.mp4": hevc("98x66", "yuv420p", "deblock=6,6", "-crf", "44"),
    "hevc-sharp.mp4": hevc("98x66", "yuv420p", "no-deblock=1:no-sao=1"),
    "hevc-scales.mp4": hevc("98x66", "yuv420p", "scaling-list=default:bframes=2"),
    "hevc-offsets.mp4": hevc("98x66", "yuv420p", "cbqpoffs=-9:crqpoffs=6:aq-mode=2:aq-strength=2:qg-size=16"),
    "hevc-intra.mp4": hevc("98x66", "yuv420p", "constrained-intra=1:tskip=1:bframes=2"),
    "hevc-merge.mp4": hevc("130x98", "yuv420p", "pmode=0:max-merge=5:rect=1:amp=1:rd=6:subme=5:me=star:tu-inter-depth=4", "-crf", "24"),
    "hevc-exact.mp4": hevc("66x34", "yuv420p", "lossless=1"),
    "hevc-mixed.mp4": hevc("66x34", "yuv420p", "cu-lossless=1:rd=4", "-crf", "14"),
    "hevc-gray.mp4": hevc("66x34", "gray"),
    "hevc-10.mp4": hevc("98x66", "yuv420p10le", "bframes=3:weightb=1"),
    "hevc-10-rows.mkv": hevc("194x130", "yuv420p10le", "pools=1:ctu=16:bframes=2:hdr10=1:colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc"),
}

# Test vectors of libvpx, with the SHA-256 of each.
OFFICIAL: dict[str, str] = {
    "vp80-00-comprehensive-004.ivf": "0550a581cf2c85e0bf82cdbed7c40ab1db9a7edd8e93ba79b7ec7685c3b94e73",
    "vp80-00-comprehensive-007.ivf": "7c8191908d724f446ddd3d415e4a487fa7c11eb94f69190bf2cab938c8b52ece",
    "vp80-00-comprehensive-008.ivf": "553fb67d473c8b21c06d144fae05e647190dafa8fb54a790c9cf085bee74bac0",
    "vp80-00-comprehensive-016.ivf": "f1864da217b83dda5d31cf6bce15b0e1ec58138825f461c0d5aa2b66b2c53320",
    "vp80-00-comprehensive-017.ivf": "1377f7be0851664f227d362b4aa09a05aff7320eda09cac75b4f1e8f573c1b53",
    "vp80-03-segmentation-1403.ivf": "ac4edc01bcb4deda3ca4ca775390d9bd06a596e855d775077c7ec17e8e1c6ef3",
    "vp90-2-03-deltaq.webm": "c1ef6ca3eea22a53a79c7f82bdf295f2bf4d5c6dce7bb9659e0ab0e14bd6a72b",
    "vp90-2-06-bilinear.webm": "33feb70122a51aec4f40f08fcf8b37688a1dd8348a663a3baa3e14b96ec41c78",
    "vp90-2-10-show-existing-frame2.webm": "2e2b13e0ba50f66758db83f6ee396019a9568b5acd7c01beeabe6e60d37c1945",
    "vp90-2-16-intra-only.webm": "328abd0bbb630f76ed5e6a5ed94e8065f8dda53c8f5ad120fba515a03438512b",
    "vp90-2-19-skip-01.webm": "c7b08efe2da0e5206ef34ea8f214331c0d0d3a010f0f5f24bf5986f939f51b3d",
    "vp90-2-21-resize_inter_320x180_5_1-2.webm": "56de7662174fc1e07960ffec74e7e43a1ab77a86e382239ff62aa698568fee51",
    "vp90-2-21-resize_inter_320x180_7_3-4.webm": "b4705c21a153dd51549c674c83013d6e0d3e0ceddd1cf1a79a2339bc1e29a932",
}


def run(*command: str) -> str:
    return subprocess.run(command, check=True, capture_output=True, text=True, timeout=300).stdout


def sums_of(path: Path) -> list[str]:
    # FFmpeg gives pictures of H.264 and HEVC without colours gray ones.
    how = ["-pix_fmt", "gray"] if path.name.startswith(("h264-gray", "hevc-gray")) else []
    lines = run("ffmpeg", "-v", "error", "-nostdin", "-i", str(path), *how, "-fps_mode", "passthrough", "-f", "framemd5", "-")
    return [line.split(",")[-1].strip() for line in lines.splitlines() if line and line[0] != "#"]


def fetch(name: str, folder: Path | None) -> bytes:
    if folder:
        found = next(iter(folder.rglob(name)), None)
        if found:
            return found.read_bytes()
    with urllib.request.urlopen(VECTORS + name, timeout=60) as answer:
        return answer.read(1 << 20)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--vectors", type=Path)
    vectors = parser.parse_args().vectors
    cases: dict[str, dict] = {}
    version = run("ffmpeg", "-version").split()[2]
    exact = ["-fflags", "+bitexact", "-flags", "+bitexact", "-threads", "1"]
    with tempfile.TemporaryDirectory() as folder:
        place = Path(folder)
        for name, how in CASES.items():
            source = ["-i", str(place / how[0][1:]), "-c", "copy"] if how[0][0] == "=" else how
            run("ffmpeg", "-v", "error", "-y", "-nostdin", *source, *exact, str(place / name))
            cases[name] = {"frames": sums_of(place / name)}
        for name, digest in OFFICIAL.items():
            data = fetch(name, vectors)
            if hashlib.sha256(data).hexdigest() != digest:
                raise SystemExit(f"{name} is another file: {hashlib.sha256(data).hexdigest()}")
            (place / name).write_bytes(data)
            sums = fetch(name + ".md5", vectors).decode()
            cases[name] = {"frames": [line.split()[0] for line in sums.splitlines() if line.strip()]}
        (place / "cases.json").write_text(json.dumps(cases, indent=1) + "\n")
        archive = ROOT / "cases" / "video.zip"
        archive.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
            for path in sorted(place.iterdir()):
                out.writestr(zipfile.ZipInfo(path.name, (2026, 1, 1, 0, 0, 0)), path.read_bytes(), zipfile.ZIP_DEFLATED)
    source = {
        "generator": "tools/conformance/video_generate.py",
        "ffmpeg": version,
        "vectors": VECTORS,
        "licence": "Made by the generator; the files named vp80-* and vp90-* are test vectors of libvpx (BSD-3-Clause)",
        "sha256": {"cases/video.zip": hashlib.sha256(archive.read_bytes()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n")
    print(f"{len(cases)} cases, {sum(len(one['frames']) for one in cases.values())} frames, {archive.stat().st_size} bytes")


if __name__ == "__main__":
    main()
