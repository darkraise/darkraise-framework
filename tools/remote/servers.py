#!/usr/bin/env python3
"""The SSH servers the Remote tests run against.

The servers are the services of compose.yml, the file beside this script. It is
JSON, which Docker Compose reads as YAML and this script reads with json.load.
Each image is built from a pinned upstream tarball on one pinned Debian base
(images/openssh, images/dropbear) and runs the release's defaults.

The pins were read without starting Docker, each download in its own new empty
directory outside the repository:

  Base image digest (the multi-platform index of debian:bookworm-slim, OpenSSL 3.0):
    TOKEN=$(curl -fsS "https://auth.docker.io/token?service=registry.docker.io&scope=repository:library/debian:pull" | jq -r .token)
    curl -fsSI -H "Authorization: Bearer $TOKEN" \
      -H "Accept: application/vnd.oci.image.index.v1+json" \
      -H "Accept: application/vnd.docker.distribution.manifest.list.v2+json" \
      https://registry-1.docker.io/v2/library/debian/manifests/bookworm-slim   # the docker-content-digest header

  Tarball hashes (SHA256 build argument of each service):
    curl -fsSL --retry 3 -O https://cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable/openssh-<version>.tar.gz
    curl -fsSL --retry 3 -O https://matt.ucc.asn.au/dropbear/releases/dropbear-<version>.tar.bz2
    sha256sum <file>
  compared with the hash upstream publishes: the base64 SHA256 line of
  https://www.openssh.org/releasenotes.html (sha256sum <file> | cut -d' ' -f1 | xxd -r -p | base64),
  and the line of https://matt.ucc.asn.au/dropbear/releases/SHA256SUM.asc.
"""

import argparse
import hashlib
import json
import os
import re
import signal
import subprocess
import sys

REMOTE_DIRECTORY = os.path.dirname(os.path.abspath(__file__))
COMPOSE_FILE = os.path.join(REMOTE_DIRECTORY, "compose.yml")
IMAGES_DIRECTORY = os.path.join(REMOTE_DIRECTORY, "images")
LABELS = ("darkraise.software", "darkraise.version", "darkraise.port")
# The host each software's tarball is fetched from.
UPSTREAM_HOSTS = {"openssh": "cdn.openbsd.org", "dropbear": "matt.ucc.asn.au"}
IMAGE = "darkraise-remote/{}:${{DARKRAISE_REMOTE_TAG}}"
MEMORY_LIMIT = "128m"
MINIMUM_START_PERIOD_SECONDS = 120
PASSWORD_VARIABLE = "DARKRAISE_PASSWORD"
SHA256 = re.compile(r"^[0-9a-f]{64}$")
PINNED_BASE = re.compile(r"^debian:[^@\s]+@sha256:[0-9a-f]{64}$")
DURATION = re.compile(r"^(\d+)([sm])$")
# Settings that would change an algorithm list or a connection limit from the release's defaults.
FORBIDDEN_SETTINGS = re.compile(
    r"\b(KexAlgorithms|Ciphers|MACs|HostKeyAlgorithms|MaxStartups|PerSourcePenalties|MAX_UNAUTH_PER_IP|MAX_UNAUTH_CLIENTS)\b"
)
UNPACK = re.compile(r"(?<![\w.])tar\s")
URL = re.compile(r"([a-z]+)://([^/\"'\s]+)/")


def load_compose():
    with open(COMPOSE_FILE, encoding="utf-8") as f:
        return json.load(f)


def check_compose(document, images_dir):
    """Every broken rule of the compose file and the image files, one string each, naming the service or file."""
    problems = []
    if document.get("volumes"):
        problems.append("compose.yml: declares a named volume")
    for service_id, service in document.get("services", {}).items():
        problems.extend(f"{service_id}: {problem}" for problem in _check_service(service_id, service, images_dir))
    problems.extend(_check_image_files(images_dir))
    return problems


def _check_service(service_id, service, images_dir):
    problems = []
    if service.get("image") != IMAGE.format(service_id):
        problems.append(f"image is not {IMAGE.format(service_id)}")

    labels = service.get("labels") or {}
    problems.extend(f"label {name} is missing" for name in LABELS if name not in labels)
    software = labels.get("darkraise.software")
    version = labels.get("darkraise.version")
    port = labels.get("darkraise.port")
    if software is not None and software not in UPSTREAM_HOSTS:
        problems.append(f"unknown software {software}")

    build = service.get("build") or {}
    args = build.get("args") or {}
    if software in UPSTREAM_HOSTS:
        context = f"images/{software}"
        if build.get("context") != context:
            problems.append(f"build context is not {context}")
        elif not os.path.isfile(os.path.join(images_dir, software, "Dockerfile")):
            problems.append(f"{context} has no Dockerfile")
    if version is not None and args.get("VERSION") != version:
        problems.append("build argument VERSION is not the darkraise.version label")
    if not SHA256.match(str(args.get("SHA256", ""))):
        problems.append("build argument SHA256 is not a SHA-256 digest")

    problems.extend(_check_ports(service.get("ports"), port))

    if service.get("mem_limit") != MEMORY_LIMIT:
        problems.append(f"memory limit is not {MEMORY_LIMIT}")
    if service.get("volumes"):
        problems.append("mounts a volume")

    environment = service.get("environment") or {}
    if isinstance(environment, list):
        environment = dict(entry.split("=", 1) for entry in environment if "=" in entry)
    if not environment.get(PASSWORD_VARIABLE):
        problems.append(f"environment has no {PASSWORD_VARIABLE}")

    healthcheck = service.get("healthcheck") or {}
    test = healthcheck.get("test")
    if not test:
        problems.append("has no health check")
    else:
        command = " ".join(test) if isinstance(test, list) else str(test)
        if "SSH-2.0-" not in command:
            problems.append("health check does not read an SSH-2.0- line")
        if "127.0.0.1" not in command:
            problems.append("health check does not connect to 127.0.0.1")
        if _seconds(healthcheck.get("start_period")) < MINIMUM_START_PERIOD_SECONDS:
            problems.append(f"health check start_period is under {MINIMUM_START_PERIOD_SECONDS} s")
    return problems


def _check_ports(ports, port):
    expected = f"127.0.0.1::{port or '<port>'}"
    if not isinstance(ports, list) or len(ports) != 1 or not isinstance(ports[0], str):
        return [f"ports is not [\"{expected}\"]"]
    parts = ports[0].split(":")
    if len(parts) != 3:
        return [f"port {ports[0]} is not {expected}"]
    problems = []
    address, host_port, container_port = parts
    if address != "127.0.0.1":
        problems.append(f"publishes a port on {address or 'every address'}, not 127.0.0.1")
    if host_port:
        problems.append(f"names host port {host_port}")
    if port is not None and container_port != port:
        problems.append(f"publishes container port {container_port}, not the darkraise.port label {port}")
    return problems


def _seconds(duration):
    match = DURATION.match(str(duration))
    if not match:
        return 0
    return int(match.group(1)) * (60 if match.group(2) == "m" else 1)


def _image_files(images_dir):
    for directory, _, files in os.walk(images_dir):
        for name in files:
            path = os.path.join(directory, name)
            yield os.path.relpath(path, images_dir).replace(os.sep, "/"), path


def _check_image_files(images_dir):
    problems = []
    bases = {}
    for relative, path in sorted(_image_files(images_dir)):
        with open(path, encoding="utf-8", errors="replace") as f:
            text = f.read()
        found = sorted(set(FORBIDDEN_SETTINGS.findall(text)))
        if found:
            problems.append(f"{relative}: sets {', '.join(found)}, which changes the release's defaults")
        if os.path.basename(relative) == "Dockerfile":
            software = relative.split("/")[0]
            file_problems, pinned = _check_dockerfile(software, text)
            problems.extend(f"{relative}: {problem}" for problem in file_problems)
            if pinned:
                bases[relative] = pinned
    if len(set().union(*bases.values()) if bases else set()) > 1:
        problems.append(f"{' and '.join(sorted(bases))} use different base images")
    return problems


def _check_dockerfile(software, text):
    problems = []
    stages = set()
    pinned = set()
    unpinned = False
    for line in text.splitlines():
        words = line.split()
        if not words or words[0].upper() != "FROM":
            continue
        words = [word for word in words[1:] if not word.startswith("--")]
        if not words:
            continue
        image = words[0]
        if image not in stages:
            if PINNED_BASE.match(image):
                pinned.add(image)
            else:
                unpinned = True
        if len(words) >= 3 and words[1].upper() == "AS":
            stages.add(words[2])
    if unpinned:
        problems.append("an external FROM is not debian:<tag> pinned by digest (@sha256:)")

    fetch = next((line for line in text.splitlines() if re.search(r"\bcurl\s+-", line)), None)
    if fetch is None:
        problems.append("fetches no tarball with curl")
        return problems, pinned
    if "-fsSL" not in fetch.split() or "--retry 3" not in fetch:
        problems.append("the curl fetch is not curl -fsSL --retry 3")
    url = URL.search(fetch)
    host = UPSTREAM_HOSTS.get(software)
    if url is None:
        problems.append("the curl fetch names no URL")
    elif url.group(1) != "https":
        problems.append("the tarball is not fetched over https://")
    elif host is None:
        problems.append(f"no upstream host is known for {software}")
    elif url.group(2) != host:
        problems.append(f"the tarball is fetched from {url.group(2)}, not {host}")

    fetched = text.index(fetch)
    checked = text.find("sha256sum -c")
    unpacked = UNPACK.search(text)
    if checked < 0:
        problems.append("the tarball is not checked with sha256sum -c")
    elif unpacked is None:
        problems.append("the tarball is not unpacked with tar")
    elif not fetched < checked < unpacked.start():
        problems.append("the tarball is unpacked before sha256sum -c checks it")
    return problems, pinned


def image_tag(root):
    """12 hex digits over every file of tools/remote/images and the compose file under root."""
    remote = os.path.join(root, "tools", "remote")
    files = [("compose.yml", os.path.join(remote, "compose.yml"))]
    files.extend((f"images/{relative}", path) for relative, path in _image_files(os.path.join(remote, "images")))
    digest = hashlib.sha256()
    for relative, path in sorted(files):
        with open(path, "rb") as f:
            data = f.read()
        digest.update(f"{relative}\0{len(data)}\0".encode("utf-8"))
        digest.update(data)
    return digest.hexdigest()[:12]


def list_services(document):
    for service_id, service in document["services"].items():
        software, version, port = (service["labels"][name] for name in LABELS)
        print(f"{service_id} {software} {version} {port}")
    return 0


def run(command, seconds, **options):
    """The only caller of subprocess: runs a command to completion within `seconds`; tests replace it."""
    # Docker runs Compose as a child process in a session of its own, so a timeout or an interrupt has to kill the group.
    process = subprocess.Popen(command, start_new_session=True, **options)
    try:
        stdout, stderr = process.communicate(timeout=seconds)
    except BaseException:
        try:
            os.killpg(process.pid, signal.SIGKILL)
        except (AttributeError, OSError):
            process.kill()
        process.communicate()
        raise
    return subprocess.CompletedProcess(command, process.returncode, stdout, stderr)


def main(argv=None):
    parser = argparse.ArgumentParser(description="The SSH servers the Remote tests run against.")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("list", help="print the services of compose.yml")
    parser.parse_args(argv)
    return list_services(load_compose())


if __name__ == "__main__":
    sys.exit(main())
