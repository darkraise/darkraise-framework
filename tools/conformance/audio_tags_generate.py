#!/usr/bin/env python3
"""Writes the corpus of audio tags: tests/assets/verification/conformance/audio-tags (cases/audio-tags.zip, source.json).

FFmpeg makes the files, each a tone of a second in one of the formats, and mutagen writes the forms of tags that FFmpeg does not
write. cases.json, in the archive, holds what mutagen and ffprobe read in each.

Usage: python3 tools/conformance/audio_tags_generate.py [--seeds DIR]
       (needs ffmpeg and ffprobe 7 and mutagen 1.48.1; --seeds writes the files into DIR for the fuzz target audio-tags too)
"""

import hashlib
import io
import json
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

import mutagen
from mutagen.flac import FLAC, Picture
from mutagen.id3 import APIC, CHAP, COMM, CTOC, ID3, TCON, TIT2, TPE1, TXXX, USLT, CTOCFlags, Encoding
from mutagen.mp4 import MP4, AtomDataType, MP4Cover, MP4FreeForm

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "audio-tags"
META = """;FFMETADATA1
title=Titel ü 日本
artist=Artist
album=Album
album_artist=All of them
composer=Composer
genre=Jazz
track=3/9
disc=1/2
date=2021-03-04
comment=Hello
copyright=Copyright
mood=calm
[CHAPTER]
TIMEBASE=1/1000
START=0
END=400
title=First
[CHAPTER]
TIMEBASE=1/1000
START=400
END=1000
title=Zweites ö
"""
AAC = ["-c:a", "aac", "-b:a", "32k"]
PIECES = ["-frag_duration", "250000"]
FILES = {
    "id3v23.mp3": ["-b:a", "32k", "-id3v2_version", "3", "-write_id3v1", "1"],
    "id3v24.mp3": ["-q:a", "9", "-id3v2_version", "4"],
    "no-frame-count.mp3": ["-q:a", "9", "-write_xing", "0"],
    "mpeg2.mp3": ["-ar", "22050", "-b:a", "24k"],
    "layer2.mp2": ["-c:a", "mp2", "-b:a", "64k"],
    "tables-last.m4a": AAC,
    "tables-first.m4a": [*AAC, "-movflags", "+faststart"],
    "alac.m4a": ["-c:a", "alac"],
    "pieces.m4a": [*AAC, "-movflags", "+frag_keyframe+empty_moov", *PIECES],
    "pieces-base.m4a": [*AAC, "-movflags", "+frag_keyframe+empty_moov+default_base_moof", *PIECES],
    "tone.flac": ["-c:a", "flac"],
    "tone.ogg": ["-c:a", "libvorbis", "-q:a", "-1"],
    "tone.opus": ["-c:a", "libopus", "-b:a", "12k"],
}


def run(*arguments: str) -> bytes:
    return subprocess.run(arguments, check=True, capture_output=True, timeout=120).stdout


def make(folder: Path) -> None:
    (folder / "meta.txt").write_text(META, encoding="utf-8")
    tone = ["-f", "lavfi", "-i", "sine=440:duration=1", "-i", str(folder / "meta.txt"), "-map_metadata", "1", "-map", "0:a"]
    exact = ["-fflags", "+bitexact", "-flags:a", "+bitexact"]
    for name, options in FILES.items():
        run("ffmpeg", "-v", "error", "-y", "-nostdin", *tone, "-ac", "1", *options, *exact, str(folder / name))
    picture = str(folder / "cover.png")
    run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "color=red:size=8x8", "-frames:v", "1", *exact, picture)
    (folder / "meta.txt").unlink()
    cover = (folder / "cover.png").read_bytes()
    (folder / "cover.png").unlink()

    def copy(source: str, name: str) -> str:
        (folder / name).write_bytes((folder / source).read_bytes())
        return str(folder / name)

    # Texts in all four alphabets, several of one kind, and chapters that a list within a list names.
    tags = ID3()
    tags.add(TIT2(encoding=Encoding.UTF16, text=["Дом"]))
    tags.add(TPE1(encoding=Encoding.UTF16BE, text=["Une", "Deux"]))
    tags.add(TCON(encoding=Encoding.LATIN1, text=["17", "Eigenes"]))
    tags.add(COMM(encoding=Encoding.UTF8, lang="eng", desc="iTunNORM", text=["0000"]))
    tags.add(COMM(encoding=Encoding.UTF16, lang="deu", desc="", text=["Zeile\nzwei"]))
    tags.add(USLT(encoding=Encoding.UTF16, lang="eng", desc="", text="La la"))
    tags.add(TXXX(encoding=Encoding.UTF16, desc="Größe", text=["groß"]))
    tags.add(APIC(encoding=Encoding.UTF16, mime="image/png", type=4, desc="Rückseite", data=cover))
    tags.add(CTOC(element_id="toc", flags=CTOCFlags.TOP_LEVEL, child_element_ids=["part"], sub_frames=[]))
    tags.add(CTOC(element_id="part", flags=CTOCFlags.ORDERED, child_element_ids=["b", "a"], sub_frames=[]))
    for name, start in (("b", 600), ("a", 100)):
        title = TIT2(encoding=Encoding.UTF16, text=[f"Kapitel {name}"])
        tags.add(CHAP(element_id=name, start_time=start, end_time=start + 300, sub_frames=[title]))
    path = copy("no-frame-count.mp3", "many-texts.mp3")
    mutagen.id3.delete(path)
    tags.save(path, v2_version=4)
    # The same as older programs write it.
    path = copy("no-frame-count.mp3", "many-texts-v23.mp3")
    mutagen.id3.delete(path)
    tags.update_to_v23()
    tags.save(path, v2_version=3, v23_sep="/")
    # Only the old tag, with a number instead of a genre.
    path = copy("no-frame-count.mp3", "id3v1.mp3")
    mutagen.id3.delete(path)
    old = b"TAG" + b"Old title".ljust(30, b"\0") + b"Old artist".ljust(30, b" ") + b"Old album".ljust(30, b"\0") + b"1999"
    Path(path).write_bytes(Path(path).read_bytes() + old + b"Old words".ljust(28, b"\0") + bytes([0, 7, 80]))

    path = copy("tables-first.m4a", "many-items.m4a")
    items = MP4(path)
    items["\xa9ART"] = ["Une", "Deux"]
    items["tmpo"], items["cpil"], items["stik"] = [128], True, [2]
    items["covr"] = [MP4Cover(cover, MP4Cover.FORMAT_PNG)]
    items["desc"], items["soar"] = ["Description"], ["Sorted"]
    items["----:com.apple.iTunes:NARRATOR"] = [MP4FreeForm("Erzähler".encode(), AtomDataType.UTF8)]
    items["----:org.example:Key"] = [MP4FreeForm(b"one", AtomDataType.UTF8), MP4FreeForm(b"two", AtomDataType.UTF8)]
    items.save()
    path = copy("tone.flac", "picture.flac")
    flac = FLAC(path)
    picture = Picture()
    picture.type, picture.mime, picture.desc, picture.data = 3, "image/png", "Bild", cover
    flac.add_picture(picture)
    flac["performer"] = ["A", "B"]
    flac.save()


def expect(path: Path) -> dict:
    """What a file says, by mutagen; chapters by ffprobe."""
    file = mutagen.File(path)
    tags = file.tags if file.tags is not None else {}
    chapters = json.loads(run("ffprobe", "-v", "error", "-show_chapters", "-of", "json", str(path)))["chapters"]
    found = {"duration": round(file.info.length, 4), "chapters": [], "pictures": []}
    # ffprobe says 0.6 s of such a list first; the order here is that of the time.
    for chapter in sorted(chapters, key=lambda one: float(one["start_time"])):
        found["chapters"].append([round(float(chapter["start_time"]) * 1000), chapter.get("tags", {}).get("title", "")])
    if isinstance(tags, ID3):
        names = {"TIT2": "title", "TALB": "album", "TPE1": "artists", "TPE2": "albumArtists", "TCOM": "composers", "TCOP": "copyright"}
        for frame, name in names.items():
            found[name] = [str(text) for text in tags[frame].text] if frame in tags else []
        found["genres"] = tags["TCON"].genres if "TCON" in tags else []
        found["track"] = str(tags.get("TRCK", ""))
        found["date"] = [str(text) for text in tags["TDRC"].text] if "TDRC" in tags else []
        found["comment"] = [one.text[0] for one in tags.getall("COMM") if one.desc in ("", "ID3v1 Comment")]
        found["lyrics"] = [one.text for one in tags.getall("USLT")]
        found["pictures"] = [[int(one.type), one.mime, one.desc, digest(one.data)] for one in tags.getall("APIC")]
        found["other"] = {one.desc: list(one.text) for one in tags.getall("TXXX")}
    elif isinstance(file, MP4):
        names = {"\xa9nam": "title", "\xa9alb": "album", "\xa9ART": "artists", "aART": "albumArtists", "\xa9wrt": "composers"}
        names |= {"cprt": "copyright", "\xa9gen": "genres", "\xa9day": "date", "\xa9cmt": "comment", "\xa9lyr": "lyrics"}
        for item, name in names.items():
            found[name] = list(tags.get(item, []))
        found["track"] = "/".join(str(number) for number in tags.get("trkn", [()])[0])
        kinds = {MP4Cover.FORMAT_PNG: "image/png", MP4Cover.FORMAT_JPEG: "image/jpeg"}
        found["pictures"] = [[3, kinds[one.imageformat], "", digest(bytes(one))] for one in tags.get("covr", [])]
        found["other"] = {}
        for key, value in tags.items():
            if key in names or key in ("trkn", "disk", "covr"):
                continue
            values = value if isinstance(value, list) else [int(value)]
            key = key.removeprefix("----:").removeprefix("com.apple.iTunes:")
            found["other"][key] = [one.decode() if isinstance(one, bytes) else str(one) for one in values]
    else:
        names = {"title": "title", "album": "album", "artist": "artists", "albumartist": "albumArtists", "composer": "composers"}
        names |= {"copyright": "copyright", "genre": "genres", "date": "date", "comment": "comment", "lyrics": "lyrics"}
        for field, name in names.items():
            found[name] = list(tags.get(field, []))
        found["comment"] = found["comment"] or list(tags.get("description", []))
        found["track"] = "/".join([*tags.get("tracknumber", []), *tags.get("tracktotal", [])])
        found["other"] = {"mood": list(tags.get("mood", []))}
        if "performer" in tags:
            found["other"]["performer"] = list(tags["performer"])
        if isinstance(file, FLAC):
            found["pictures"] = [[int(one.type), one.mime, one.desc, digest(one.data)] for one in file.pictures]
    return found


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()[:16]


def main() -> int:
    with tempfile.TemporaryDirectory() as temporary:
        folder = Path(temporary)
        make(folder)
        files = {path.name: path.read_bytes() for path in sorted(folder.iterdir())}
        cases = {path.name: expect(path) for path in sorted(folder.iterdir())}
    (ROOT / "cases").mkdir(parents=True, exist_ok=True)
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
        cases_text = json.dumps(cases, ensure_ascii=False, indent=1, sort_keys=True).encode()
        for name, data in [("cases.json", cases_text), *((f"files/{name}", data) for name, data in files.items())]:
            entry = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            archive.writestr(entry, data)
    (ROOT / "cases" / "audio-tags.zip").write_bytes(buffer.getvalue())
    version = run("ffmpeg", "-version").decode().split()[2]
    source = {
        "schemaVersion": 1,
        "set": "commit",
        "sources": [
            {"name": "ffmpeg", "url": "https://ffmpeg.org", "version": version, "licence": "none: it made the files"},
            {
                "name": "mutagen",
                "url": "https://github.com/quodlibet/mutagen",
                "version": mutagen.version_string,
                "licence": "none: it wrote tags into some of the files",
            },
        ],
        "origin": "tools/conformance/audio_tags_generate.py",
        "sha256": {"cases/audio-tags.zip": hashlib.sha256(buffer.getvalue()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n", encoding="utf-8")
    if "--seeds" in sys.argv:
        seeds = Path(sys.argv[sys.argv.index("--seeds") + 1])
        seeds.mkdir(parents=True, exist_ok=True)
        for name, data in files.items():
            if len(data) <= 32_768:
                (seeds / name).write_bytes(data)
    print(f"{len(files)} files, {len(buffer.getvalue())} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
