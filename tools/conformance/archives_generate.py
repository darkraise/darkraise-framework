#!/usr/bin/env python3
"""Packs the archive corpus: tests/assets/verification/conformance/archives (cases/archives.zip, cases.json).

The samples are test files of libarchive and SharpCompress up to 64 KB. cases.json holds what bsdtar, 7-Zip or unar unpacks from
each: the length and the MD5 of every file. A sample that none of them unpacks is left out, so none that is damaged on purpose is
in the corpus; REFUSED names the ones ArchiveFile does not read by design.

The differences of cases.json are written by hand: a sample whose files are not the same, and why. They are kept when the tool
runs again.

Usage: python3 tools/conformance/archives_generate.py LIBARCHIVE SHARPCOMPRESS TOOLS
       (the two source archives source.json names, and a folder with usr/bin/bsdtar, usr/bin/unar and usr/lib/7zip/7z)
"""

import hashlib
import json
import os
import re
import subprocess
import sys
import tarfile
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "archives"
LARGE = 65_536
PASSWORDS = {
    "7Zip.LZMA.Aes.7z": "testpassword",
    "7Zip.LZMA2.Aes.7z": "testpassword",
    "test_read_format_7zip_encryption_header.7z": "12345678",
}
NAMES = {"Zip.deflate64.zip": "cp866", "Zip.deflate.split.001": "cp866", "test_read_format_zip_filename_cp932.zip": "cp932"}
# Damaged on purpose, with nothing that is right, or a name that the other programs change.
SKIPPED = re.compile(
    r"overflow|exceeds|_oom|unbound|off_by_4gib|extra_padding|window_grow|toosmall|underflow|crypt_exfld|map_invalid"
    r"|pax_filename_encoding"
)
REFUSED = [
    # RAR and ZIP with a password, RAR before 2.9, and methods nothing in use writes.
    r"[Ee]ncrypt", r"^Rar15", r"^Rar2\.", r"\.(implode|shrink|reduce1|ppmd)\.", r"^WinZip27", r"ppmd8|_xz_|comment\.filesOnly",
]
LATER_VOLUME = re.compile(r"\.part0*(?!1\.)\d+\.rar$|\.part0*[2-9]\.rar$|\.r\d\d$|\.0(?!01)\d\d$|\.part[2-9]", re.I)


def decode(text):
    out, on = bytearray(), False
    for line in text.split(b"\n"):
        if line.startswith(b"begin "):
            on = True
        elif line.strip() == b"end":
            break
        elif on and line:
            # binascii refuses the padding of some of the files.
            length = (line[0] - 32) & 63
            letters = line[1:].rstrip(b"\r").ljust((length + 2) // 3 * 4)
            bits = 0
            for letter in letters[: (length + 2) // 3 * 4]:
                bits = bits << 6 | (letter - 32) & 63
            out += bits.to_bytes((length + 2) // 3 * 3, "big")[:length]
    return bytes(out)


def collect(libarchive, sharpcompress):
    files = {}
    with tarfile.open(libarchive) as tar:
        for member in tar:
            name = member.name.rpartition("/")[2]
            if name.endswith(".uu") and "/libarchive/test/" in member.name:
                files[name[:-3]] = decode(tar.extractfile(member).read())
    with tarfile.open(sharpcompress) as tar:
        for member in tar:
            if member.isfile() and "/TestArchives/Archives/" in member.name:
                files.setdefault(member.name.rpartition("/")[2], tar.extractfile(member).read())
    # Zstandard is in no format that is read here, and one of the four levels of an old method is enough.
    files = {name: data for name, data in files.items() if not re.search(r"7Zip.*ZSTD|_zstd|reduce[2-4]", name)}
    wanted = re.compile(r"^(7Zip|Rar|Tar|Zip|WinZip)[.\d]|7zip|_rar|_tar|_gtar|_zip|compat_|pax", re.I)
    kind = re.compile(r"\.(7z|rar|zip|zipx|tar|exe|r\d\d|\d\d\d)$", re.I)
    return {name: data for name, data in files.items() if wanted.search(name) and kind.search(name) and data}


def volumes(name, files):
    """The parts of a sample, or none when it is a later part itself."""
    if LATER_VOLUME.search(name):
        return []
    for pattern in (r"^(.*\.part)0*1(\.rar)$", r"^(.*\.)001()$"):
        if first := re.match(pattern, name):
            rest = re.compile(re.escape(first[1]) + r"\d+" + re.escape(first[2]) + "$")
            return sorted(n for n in files if rest.match(n))
    if name.endswith(".rar") and name[:-4] + ".r00" in files:
        return [name, *sorted(n for n in files if re.match(re.escape(name[:-4]) + r"\.r\d\d$", n))]
    return [name]


def unpack(tools, folder, name):
    """What one of the other programs unpacks: path to length and MD5; None when none does without an error."""
    environment = {"PATH": "/usr/bin:/bin", "LC_ALL": "C.UTF-8", "LD_LIBRARY_PATH": f"{tools}/usr/lib/x86_64-linux-gnu"}
    password = PASSWORDS.get(name)
    seven = [f"{tools}/usr/lib/7zip/7z", "x", "-y", "-snl", f"-p{password or ''}", "-oOUT", name]
    bsdtar = [f"{tools}/usr/bin/bsdtar", "-xf", name, "-C", "OUT", "--no-same-permissions", "--no-same-owner"]
    unar = [f"{tools}/usr/bin/unar", "-q", "-D", "-f", "-o", "OUT", name]
    order = [seven, bsdtar] if re.search(r"\.7z", name) else [bsdtar, unar, seven]
    if ".part" in name or re.search(r"\.001$", name):
        order = [unar, seven]
    for command in order:
        with tempfile.TemporaryDirectory(dir=folder) as out:
            command = [part.replace("OUT", out) if "OUT" in part else part for part in command]
            try:
                run = subprocess.run(command, cwd=folder, env=environment, timeout=10, capture_output=True)
            except subprocess.TimeoutExpired:
                continue
            subprocess.run(["chmod", "-R", "u+rwX", out], check=False, capture_output=True)
            if run.returncode != 0:
                continue
            found = {}
            for parent, _, names in os.walk(out):
                for one in names:
                    path = Path(parent, one)
                    if path.is_file() and not path.is_symlink():
                        data = path.read_bytes()
                        raw = os.fsencode(path.relative_to(out))
                        try:
                            told = raw.decode("utf-8")
                        except UnicodeDecodeError:
                            told = raw.decode(NAMES.get(name, "cp437"))
                        found[told] = [len(data), hashlib.md5(data).hexdigest()]
            return Path(command[0]).name, dict(sorted(found.items()))
    return None


def main():
    archives, tools = [Path(sys.argv[1]), Path(sys.argv[2])], Path(sys.argv[3]).resolve()
    source = json.loads((ROOT / "source.json").read_text())
    for archive, told in zip(archives, source["sources"], strict=True):
        digest = hashlib.sha256(archive.read_bytes()).hexdigest()
        if digest != told["sha256"]:
            sys.exit(f"{archive} has sha256 {digest}, source.json says {told['sha256']}")

    files = collect(*archives)
    cases, kept = {}, {}
    with tempfile.TemporaryDirectory() as folder:
        for name, data in files.items():
            Path(folder, name).write_bytes(data)
        for name in sorted(files):
            parts = volumes(name, files)
            if not parts or SKIPPED.search(name) or sum(len(files[part]) for part in parts) > LARGE:
                continue
            case = {"volumes": parts} if len(parts) > 1 else {}
            if name in NAMES:
                case["encoding"] = NAMES[name]
            if name in PASSWORDS:
                case["password"] = PASSWORDS[name]
            elif any(re.search(one, name) for one in REFUSED):
                cases[name] = case | {"isRefused": True}
                kept.update((part, files[part]) for part in parts)
                continue
            if (found := unpack(tools, folder, name)) is None or not found[1]:
                continue
            cases[name] = case | {"by": found[0], "files": found[1]}
            kept.update((part, files[part]) for part in parts)

    with zipfile.ZipFile(ROOT / "cases" / "archives.zip", "w") as out:
        for name in sorted(kept):
            entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            entry.external_attr = 0o644 << 16
            out.writestr(entry, kept[name], compresslevel=9)

    old = json.loads((ROOT / "cases.json").read_text()) if (ROOT / "cases.json").exists() else {"differences": {}}
    lines = ",\n".join(f"    {json.dumps(n)}: {json.dumps(c, ensure_ascii=False)}" for n, c in cases.items())
    differences = json.dumps(old["differences"], indent=2, ensure_ascii=False).replace("\n", "\n  ")
    (ROOT / "cases.json").write_text(
        f'{{\n  "schemaVersion": 1,\n  "differences": {differences},\n  "samples": {{\n{lines}\n  }}\n}}\n', encoding="utf-8"
    )
    print(f"{len(cases)} samples, {sum(map(len, kept.values()))} bytes")


main()
