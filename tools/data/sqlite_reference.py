#!/usr/bin/env python3
"""The reference sqlite3 tool of the SQLite engine's tests: the official sqlite-tools build that
tools/data/sqlite/reference.json pins, checked against its SHA3-256 as sqlite.org publishes it.

  python3 tools/data/sqlite_reference.py fetch [--platform linux-x64|win-x64] [--zip FILE]

fetch installs the build into artifacts/tools/sqlite3/<version>/<platform> (git-ignored), downloading it unless
--zip names a copy already on disk, and prints the executable's path; an installed build whose pin still matches is
reused. Exit 0 with the path, 1 with the reason on standard error.
"""

import argparse
import hashlib
import json
import os
import platform
import shutil
import sys
import tempfile
import urllib.request
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PIN = os.path.join(ROOT, "tools", "data", "sqlite", "reference.json")
TOOLS = os.path.join(ROOT, "artifacts", "tools", "sqlite3")
MARKER = "installed.sha3"
DOWNLOAD_TIMEOUT = 120


class FetchError(Exception):
    pass


def host_platform():
    machine = platform.machine().lower()
    if machine not in ("x86_64", "amd64"):
        raise FetchError(f"no pinned sqlite-tools build for machine {machine}")
    if sys.platform.startswith("linux"):
        return "linux-x64"
    if sys.platform == "win32":
        return "win-x64"
    raise FetchError(f"no pinned sqlite-tools build for {sys.platform}")


def read_pin(path=PIN):
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


def sha3(path):
    digest = hashlib.sha3_256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def download(url, target):
    request = urllib.request.Request(url, headers={"User-Agent": "darkraise-sqlite-reference"})
    with urllib.request.urlopen(request, timeout=DOWNLOAD_TIMEOUT) as response, open(target, "wb") as out:
        shutil.copyfileobj(response, out)


def check_zip(path, build):
    size = os.path.getsize(path)
    if size != build["size"]:
        raise FetchError(f"{path} has {size} bytes; the pin says {build['size']}")
    actual = sha3(path)
    if actual != build["sha3_256"]:
        raise FetchError(f"{path} has SHA3-256 {actual}; the pin says {build['sha3_256']}")


def install(build, zip_path, folder):
    os.makedirs(folder, exist_ok=True)
    executable = os.path.join(folder, build["executable"])
    with zipfile.ZipFile(zip_path) as archive:
        try:
            member = archive.getinfo(build["executable"])
        except KeyError:
            raise FetchError(f"{zip_path} holds no {build['executable']}") from None
        with archive.open(member) as source, open(executable, "wb") as out:
            shutil.copyfileobj(source, out)
    os.chmod(executable, 0o755)
    with open(os.path.join(folder, MARKER), "w", encoding="utf-8") as handle:
        handle.write(build["sha3_256"])
    return executable


def fetch(platform_name=None, zip_path=None, pin_path=PIN, tools=TOOLS):
    pin = read_pin(pin_path)
    platform_name = platform_name or host_platform()
    build = pin["builds"].get(platform_name)
    if build is None:
        raise FetchError(f"{pin_path} pins no build for {platform_name}")
    folder = os.path.join(tools, pin["version"], platform_name)
    executable = os.path.join(folder, build["executable"])
    marker = os.path.join(folder, MARKER)
    if zip_path is None and os.path.isfile(executable) and os.path.isfile(marker):
        with open(marker, encoding="utf-8") as handle:
            if handle.read().strip() == build["sha3_256"]:
                return executable
    if zip_path is not None:
        check_zip(zip_path, build)
        return install(build, zip_path, folder)
    with tempfile.TemporaryDirectory() as scratch:
        downloaded = os.path.join(scratch, "sqlite-tools.zip")
        try:
            download(build["url"], downloaded)
        except OSError as error:
            raise FetchError(f"downloading {build['url']} failed: {error}") from error
        check_zip(downloaded, build)
        return install(build, downloaded, folder)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    fetch_parser = commands.add_parser("fetch", help="install the pinned build and print the executable's path")
    fetch_parser.add_argument("--platform", choices=["linux-x64", "win-x64"])
    fetch_parser.add_argument("--zip", help="a copy of the pinned zip already on disk")
    args = parser.parse_args(argv)
    try:
        print(fetch(args.platform, args.zip))
    except (FetchError, OSError, zipfile.BadZipFile, KeyError, ValueError) as error:
        print(f"sqlite_reference: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
