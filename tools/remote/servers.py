#!/usr/bin/env python3
"""The SSH servers the Remote tests run against.

The servers are the services of compose.yml, the file beside this script. It is
JSON, which Docker Compose reads as YAML and this script reads with json.load.
Each image is built from a pinned upstream tarball on one pinned Debian base
(images/openssh, images/dropbear) and runs the release's defaults. A service with
the label darkraise.profile=legacy is an old release, which the module reaches
under SshAlgorithms.Legacy alone.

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
import datetime
import hashlib
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import time

REMOTE_DIRECTORY = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(REMOTE_DIRECTORY))
COMPOSE_FILE = os.path.join(REMOTE_DIRECTORY, "compose.yml")
COMPOSE_ARGUMENT = "tools/remote/compose.yml"
IMAGES_DIRECTORY = os.path.join(REMOTE_DIRECTORY, "images")
DEFAULT_OUT = os.path.join(ROOT, "artifacts", "remote-servers.json")
REQUIRED_TOOLS = ("docker", "ssh", "ssh-keygen")
BUILD_SECONDS = 900
DEFAULT_TIMEOUT_SECONDS = 120
STEP_SECONDS = 120
PROOF_SECONDS = 60
TAIL_LINES = 40
USER = "darkraise"
HOST = "127.0.0.1"
PROJECT_NAME = re.compile(r"^[a-z0-9][a-z0-9_-]*$")
HOST_KEY_TYPES = ("ssh-ed25519", "ecdsa-sha2-nistp256", "ssh-rsa")
HOST_KEY_LINE = re.compile(r"^(ssh-ed25519|ecdsa-sha2-nistp256|ssh-rsa) ([A-Za-z0-9+/=]+)")
# What the file of each host key type is called inside a container (images/*/entrypoint.sh writes the keys).
HOST_KEY_NAMES = {"ssh-ed25519": "ed25519", "ecdsa-sha2-nistp256": "ecdsa", "ssh-rsa": "rsa"}
PROFILE_LABEL = "darkraise.profile"
DEFAULT_PROFILE = "modern"
# Per value of the profile label: the client key and what makes it, the host keys, and what OpenSSH's client needs on top.
# An old server knows RSA alone, with SHA-1, which today's client offers only when it is told to.
PROFILES = {
    "modern": {"key": "client_ed25519", "keygen": ["-t", "ed25519"], "host_keys": HOST_KEY_TYPES, "options": []},
    "legacy": {
        "key": "client_rsa",
        "keygen": ["-t", "rsa", "-b", "2048"],
        "host_keys": ("ssh-rsa",),
        "options": [
            "-o", "KexAlgorithms=+diffie-hellman-group14-sha1",
            "-o", "HostKeyAlgorithms=+ssh-rsa",
            "-o", "PubkeyAcceptedAlgorithms=+ssh-rsa",
        ],
    },
}  # fmt: skip
INSTALL_CLIENT_KEY = (
    "umask 077 && cat > /home/darkraise/.ssh/authorized_keys"
    " && chown darkraise:darkraise /home/darkraise/.ssh/authorized_keys"
)
TIMESTAMP = re.compile(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d+))?(Z|[+-]\d\d:\d\d)$")
which = shutil.which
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
    if _profile(labels) not in PROFILES:
        problems.append(f"unknown {PROFILE_LABEL} {_profile(labels)}")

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

    environment = _environment(service)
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


def _profile(labels):
    return labels.get(PROFILE_LABEL, DEFAULT_PROFILE)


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


def default_project(environ, root):
    run_id = environ.get("GITHUB_RUN_ID")
    job = environ.get("GITHUB_JOB")
    if run_id and job:
        return f"darkraise-remote-{run_id}-{environ.get('GITHUB_RUN_ATTEMPT') or '1'}-{job}".lower()
    digest = hashlib.sha256(os.path.abspath(root).encode("utf-8")).hexdigest()
    return f"darkraise-remote-{digest[:8]}"


def _environment(service):
    """A service's environment as a mapping; Compose also takes a list of NAME=value entries."""
    environment = service.get("environment") or {}
    if isinstance(environment, list):
        environment = dict(entry.split("=", 1) for entry in environment if "=" in entry)
    return environment


def identification_matches(software, version, line):
    """Whether an identification line's software version is the one the labels name."""
    match = re.fullmatch(r"SSH-2\.0-(\S+)(?: .*)?", line.rstrip("\r\n"))
    if match is None:
        return False
    if software == "openssh":
        # Portable OpenSSH sends its full release (OpenSSH_8.9p1); the version without p<n> is accepted too.
        return match.group(1) in (f"OpenSSH_{re.sub(r'p[0-9]+$', '', version)}", f"OpenSSH_{version}")
    if software == "dropbear":
        return match.group(1) == f"dropbear_{version}"
    return False


def read_identification(host, port, seconds):
    """The first line starting SSH- that the server at host:port sends, without its line end; tests replace it."""
    received = b""
    deadline = time.monotonic() + seconds
    with socket.create_connection((host, port), timeout=seconds) as connection:
        while len(received) < 4096:
            # The socket's timeout bounds one read; the deadline bounds the exchange, so a dripping peer cannot hold it.
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise socket.timeout(f"no identification within {seconds} s")
            connection.settimeout(remaining)
            chunk = connection.recv(256)
            if not chunk:
                break
            received += chunk
            for line in received.split(b"\n")[:-1]:
                if line.startswith(b"SSH-"):
                    return line.rstrip(b"\r").decode("utf-8", "replace")
    raise OSError(f"no identification line in {received[:200]!r}")


class UpFailure(Exception):
    """A failed step of up: its message is the report printed before the cleanup."""


def run(command, seconds, **options):
    """The only caller of subprocess: runs a command to completion within `seconds`; tests replace it."""
    data = options.pop("input", None)
    if data is not None:
        options.setdefault("stdin", subprocess.PIPE)
    # Docker runs Compose as a child process in a session of its own, so a timeout or an interrupt has to kill the group.
    process = subprocess.Popen(command, start_new_session=True, **options)
    try:
        stdout, stderr = process.communicate(data, timeout=seconds)
    except BaseException:
        try:
            os.killpg(process.pid, signal.SIGKILL)
        except (AttributeError, OSError):
            process.kill()
        process.communicate()
        raise
    return subprocess.CompletedProcess(command, process.returncode, stdout, stderr)


def _call(command, seconds, **options):
    """Runs through the seam with the output captured; returns (exit code or None on a timeout, output)."""
    options.setdefault("stdout", subprocess.PIPE)
    options.setdefault("stderr", subprocess.STDOUT)
    try:
        result = run(command, seconds, text=True, encoding="utf-8", errors="replace", cwd=ROOT, **options)
    except subprocess.TimeoutExpired:
        return None, f"(no answer within {seconds} s)"
    return result.returncode, result.stdout or ""


def _tail(text, lines=TAIL_LINES):
    return "\n".join(text.rstrip("\n").split("\n")[-lines:])


def _refuse(message):
    print(f"servers.py: {message}", file=sys.stderr)
    return 2


class Session:
    """One project of compose.yml and the commands that reach it."""

    def __init__(self, project, tag):
        self.compose = ["docker", "compose", "-p", project, "-f", COMPOSE_ARGUMENT]
        self.environment = dict(os.environ, DARKRAISE_REMOTE_TAG=tag)

    def call(self, arguments, seconds, **options):
        return _call(self.compose + arguments, seconds, env=self.environment, **options)

    def down(self):
        return self.call(["down", "-v"], STEP_SECONDS)

    def containers(self):
        """Service id -> container name, from compose ps (one JSON object per line, or one array)."""
        code, output = self.call(["ps", "-a", "--format", "json"], STEP_SECONDS)
        if code != 0:
            return {}
        entries = []
        for line in output.splitlines():
            line = line.strip()
            if not line:
                continue
            try:
                value = json.loads(line)
            except ValueError:
                continue
            entries.extend(value if isinstance(value, list) else [value])
        return {entry["Service"]: entry["Name"] for entry in entries if isinstance(entry, dict) and "Service" in entry}

    def states(self, containers):
        """Container name -> its .State object as docker inspect gives it."""
        names = sorted(containers.values())
        if not names:
            return {}
        code, output = _call(["docker", "inspect", "--format", "{{json .State}}", *names], STEP_SECONDS)
        if code != 0:
            return {}
        states = {}
        for name, line in zip(names, [line for line in output.splitlines() if line.strip()]):
            try:
                states[name] = json.loads(line)
            except ValueError:
                pass
        return states

    def diagnose(self, service_ids):
        """Per service: the last lines of its log, its last health probe and its state."""
        containers = self.containers()
        states = self.states(containers)
        parts = []
        for service_id in service_ids:
            state = states.get(containers.get(service_id), {})
            health = state.get("Health") or {}
            probes = health.get("Log") or []
            last_probe = probes[-1].get("Output", "").strip() if probes else "(no probe ran)"
            _, log = self.call(["logs", "--no-color", "--tail", str(TAIL_LINES), service_id], STEP_SECONDS)
            parts.append(
                f"--- {service_id}: state {state.get('Status', 'unknown')}, health {health.get('Status', 'unknown')}\n"
                f"last health probe: {last_probe}\n"
                f"last {TAIL_LINES} lines of its log:\n{_tail(log)}"
            )
        return "\n".join(parts)


def _timestamp(text):
    match = TIMESTAMP.match(text or "")
    if match is None:
        return None
    fraction = (match.group(2) or "0")[:6].ljust(6, "0")
    zone = "+00:00" if match.group(3) == "Z" else match.group(3)
    return datetime.datetime.fromisoformat(f"{match.group(1)}.{fraction}{zone}")


def _startup_seconds(state):
    """Seconds from the container's start to its first passing health probe, or None."""
    started = _timestamp(state.get("StartedAt"))
    probes = (state.get("Health") or {}).get("Log") or []
    passed = next((_timestamp(probe.get("End")) for probe in probes if probe.get("ExitCode") == 0), None)
    if started is None or passed is None:
        return None
    return (passed - started).total_seconds()


def _image_names(document, tag):
    return [f"darkraise-remote/{service_id}:{tag}" for service_id in document["services"]]


def _images_present(images):
    code, _ = _call(["docker", "image", "inspect", "--format", "{{.Id}}", *images], STEP_SECONDS)
    return code == 0


def _ensure_images(session, document, tag, cache):
    images = _image_names(document, tag)
    if _images_present(images):
        return
    cache = os.path.abspath(cache) if cache else None
    archive = os.path.join(cache, f"{tag}.tar") if cache else None
    if archive and os.path.isfile(archive):
        code, output = _call(["docker", "load", "-i", archive], BUILD_SECONDS)
        if code == 0 and _images_present(images):
            print(f"servers.py: loaded the images from {archive}")
            return
        print(f"servers.py: the images of {archive} could not be used, building them:\n{_tail(output)}")
    code, output = session.call(["build"], BUILD_SECONDS)
    if code != 0:
        raise UpFailure(f"build failure (docker compose build exited {code}); last {TAIL_LINES} lines:\n{_tail(output)}")
    if archive:
        os.makedirs(cache, exist_ok=True)
        code, output = _call(["docker", "save", "-o", archive, *images], BUILD_SECONDS)
        if code != 0:
            # A failed save can leave a partial archive, which the cache would keep under the tag's name.
            if os.path.exists(archive):
                os.remove(archive)
            print(f"servers.py: the images were not saved to {archive}:\n{_tail(output)}")


def _host_key_command(software, kinds):
    """What prints the public host keys of these types inside a container of the software."""
    names = [HOST_KEY_NAMES[kind] for kind in kinds]
    if software == "openssh":
        return "cat " + " ".join(f"/opt/openssh/etc/ssh_host_{name}_key.pub" for name in names)
    return f"for t in {' '.join(names)}; do /opt/dropbear/bin/dropbearkey -y -f /etc/dropbear/dropbear_${{t}}_host_key; done"


def _host_keys(output, kinds):
    found = {}
    for line in output.splitlines():
        match = HOST_KEY_LINE.match(line.strip())
        if match:
            found.setdefault(match.group(1), f"{match.group(1)} {match.group(2)}")
    return [found[kind] for kind in kinds if kind in found]


def _write_askpass(path, password):
    quoted = "'" + password.replace("'", "'\\''") + "'"
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(f"#!/bin/sh\nprintf '%s\\n' {quoted}\n")
    os.chmod(path, 0o700)


def _remove_outputs(out):
    if os.path.isfile(out):
        os.remove(out)
    shutil.rmtree(out + ".keys", ignore_errors=True)


def _ssh_base(service_id, known_hosts, port):
    return [
        "ssh", "-F", "none", "-p", str(port),
        "-o", f"HostKeyAlias={service_id}",
        "-o", "StrictHostKeyChecking=yes",
        "-o", f"UserKnownHostsFile={known_hosts}",
        "-o", "ConnectTimeout=20",
    ]  # fmt: skip


def _old_server_hint(document):
    modern = [service_id for service_id, service in document["services"].items() if _profile(service["labels"]) != "legacy"]
    return (
        "\nIt is an old server, whose logins need SHA-1, and this system may refuse SHA-1 signatures, as RHEL 9 and Fedora do."
        f"\nThe servers that start without it: up {' '.join(modern)}"
    )


def up(options):
    options.services = list(dict.fromkeys(options.services))
    missing = [tool for tool in REQUIRED_TOOLS if which(tool) is None]
    if missing:
        return _refuse(f"{', '.join(missing)} not found on PATH")
    document = load_compose()
    problems = check_compose(document, IMAGES_DIRECTORY)
    if problems:
        return _refuse(f"compose.yml breaks a rule: {'; '.join(problems)}")
    unknown = [name for name in options.services if name not in document["services"]]
    if unknown:
        return _refuse(f"unknown service {', '.join(unknown)} (known: {', '.join(document['services'])})")
    project = options.project or default_project(os.environ, ROOT)
    if not PROJECT_NAME.match(project):
        return _refuse(f"--project {project} is not a compose project name (a-z, 0-9, - and _, from a letter or digit)")
    service_ids = options.services or list(document["services"])
    labels = {service_id: document["services"][service_id]["labels"] for service_id in service_ids}
    profiles = {service_id: _profile(labels[service_id]) for service_id in service_ids}
    passwords = {_environment(document["services"][service_id])[PASSWORD_VARIABLE] for service_id in service_ids}
    if len(passwords) != 1:
        return _refuse("the services do not share one DARKRAISE_PASSWORD, which the one askpass helper prints")
    password = passwords.pop()

    out = os.path.abspath(options.out)
    keys = out + ".keys"
    tag = image_tag(ROOT)
    session = Session(project, tag)
    try:
        _ensure_images(session, document, tag, options.image_cache)

        _remove_outputs(out)
        os.makedirs(keys)
        key_files = {}
        public_keys = {}
        for profile in dict.fromkeys(profiles.values()):
            key_file = os.path.join(keys, PROFILES[profile]["key"])
            command = ["ssh-keygen", "-q", *PROFILES[profile]["keygen"], "-N", "", "-C", "darkraise-remote", "-f", key_file]
            code, output = _call(command, STEP_SECONDS)
            if code != 0:
                raise UpFailure(f"ssh-keygen failed:\n{_tail(output)}")
            key_files[profile] = key_file
            with open(key_file + ".pub", encoding="utf-8") as f:
                public_keys[profile] = f.read()
        askpass = os.path.join(keys, "askpass")
        _write_askpass(askpass, password)

        code, output = session.call(["up", "-d", "--wait", *options.services], options.timeout)
        if code != 0:
            containers = session.containers()
            states = session.states(containers)
            unhealthy = [
                service_id
                for service_id in service_ids
                if (states.get(containers.get(service_id), {}).get("Health") or {}).get("Status") != "healthy"
            ]
            raise UpFailure(
                f"the servers were not healthy within {options.timeout} s:\n{_tail(output)}\n"
                + session.diagnose(unhealthy or service_ids)
            )
        containers = session.containers()
        states = session.states(containers)

        known_hosts = os.path.join(keys, "known_hosts")
        servers = []
        host_key_lines = []
        for service_id in service_ids:
            software = labels[service_id]["darkraise.software"]
            profile = profiles[service_id]
            code, output = session.call(["exec", "-T", service_id, "sh", "-c", INSTALL_CLIENT_KEY], STEP_SECONDS, input=public_keys[profile])
            if code != 0:
                raise UpFailure(f"{service_id}: the client key was not installed:\n{_tail(output)}\n" + session.diagnose([service_id]))
            kinds = PROFILES[profile]["host_keys"]
            code, output = session.call(["exec", "-T", service_id, "sh", "-c", _host_key_command(software, kinds)], STEP_SECONDS)
            host_keys = _host_keys(output, kinds)
            if code != 0 or len(host_keys) != len(kinds):
                raise UpFailure(
                    f"{service_id}: its host keys ({', '.join(kinds)}) were not read:\n{_tail(output)}\n" + session.diagnose([service_id])
                )
            host_key_lines.extend(f"{service_id} {key}" for key in host_keys)
            version = labels[service_id]["darkraise.version"]
            servers.append({"id": service_id, "software": software, "version": version, "profile": profile, "hostKeys": host_keys})
        with open(known_hosts, "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(host_key_lines) + "\n")

        for server in servers:
            service_id = server["id"]
            code, output = session.call(["port", service_id, labels[service_id]["darkraise.port"]], STEP_SECONDS)
            port = re.search(r":(\d+)\s*$", output) if code == 0 else None
            if port is None:
                raise UpFailure(f"{service_id}: its published port was not read:\n{_tail(output)}\n" + session.diagnose([service_id]))
            server["port"] = int(port.group(1))

        for server in servers:
            service_id = server["id"]
            try:
                line = read_identification(HOST, server["port"], 10)
            except OSError as error:
                raise UpFailure(f"{service_id}: no identification line from {HOST}:{server['port']}: {error}\n" + session.diagnose([service_id]))
            if not identification_matches(server["software"], server["version"], line):
                raise UpFailure(
                    f"{service_id}: the identification line {line!r} is not {server['software']} {server['version']}\n"
                    + session.diagnose([service_id])
                )

        for server in servers:
            service_id = server["id"]
            base = _ssh_base(service_id, known_hosts, server["port"]) + PROFILES[server["profile"]]["options"]
            key_file = key_files[server["profile"]]
            target = [f"{USER}@{HOST}", "true"]
            proofs = [
                ("public key", base + ["-o", "BatchMode=yes", "-o", "PreferredAuthentications=publickey", "-o", "IdentitiesOnly=yes", "-i", key_file] + target, None),
                (
                    "password",
                    base + ["-o", "BatchMode=no", "-o", "PreferredAuthentications=password", "-o", "PubkeyAuthentication=no", "-o", "NumberOfPasswordPrompts=1"] + target,
                    dict(os.environ, SSH_ASKPASS=askpass, SSH_ASKPASS_REQUIRE="force"),
                ),
            ]  # fmt: skip
            for name, command, environment in proofs:
                code, output = _call(command, PROOF_SECONDS, stdin=subprocess.DEVNULL, env=environment)
                if code != 0:
                    raise UpFailure(
                        f"{service_id}: the {name} proof failed (ssh exited {code}); the client's output:\n{_tail(output)}\n"
                        + session.diagnose([service_id])
                        + (_old_server_hint(document) if server["profile"] == "legacy" else "")
                    )

        entries = [
            {
                "id": server["id"],
                "software": server["software"],
                "version": server["version"],
                "profile": server["profile"],
                "host": HOST,
                "port": server["port"],
                "user": USER,
                "password": password,
                "keyFile": key_files[server["profile"]],
                "hostKeys": server["hostKeys"],
            }
            for server in servers
        ]
        with open(out, "w", encoding="utf-8", newline="\n") as f:
            json.dump(entries, f, indent=2)
            f.write("\n")
    except UpFailure as failure:
        print(f"servers.py: {failure}", file=sys.stderr)
        session.down()
        _remove_outputs(out)
        return 1
    except BaseException:
        # An interrupt or an unexpected error leaves nothing running and no key material behind either.
        session.down()
        _remove_outputs(out)
        raise

    _, version = _call(["ssh", "-V"], STEP_SECONDS)
    print(out)
    print(version.strip())
    for server in servers:
        seconds = _startup_seconds(states.get(containers.get(server["id"]), {}))
        took = "unknown" if seconds is None else f"{seconds:.1f} s"
        print(f"{server['id']} {HOST}:{server['port']} started in {took}")
    return 0


def down(options):
    project = options.project or default_project(os.environ, ROOT)
    if not PROJECT_NAME.match(project):
        return _refuse(f"--project {project} is not a compose project name (a-z, 0-9, - and _, from a letter or digit)")
    out = os.path.abspath(options.out)
    code = 0
    if which("docker") is None:
        print("servers.py: docker not found on PATH; nothing to stop")
    else:
        code, output = Session(project, image_tag(ROOT)).down()
        if code != 0:
            print(f"servers.py: docker compose down exited {code}:\n{_tail(output)}", file=sys.stderr)
    _remove_outputs(out)
    return 0 if code == 0 else 1


def main(argv=None):
    parser = argparse.ArgumentParser(description="The SSH servers the Remote tests run against.")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("list", help="print the services of compose.yml")
    start = commands.add_parser("up", help="build, start, prove and announce the servers")
    start.add_argument("--project")
    start.add_argument("--out", default=DEFAULT_OUT)
    start.add_argument("--timeout", type=int, default=DEFAULT_TIMEOUT_SECONDS)
    start.add_argument("--image-cache")
    start.add_argument("services", nargs="*", metavar="SERVICE")
    stop = commands.add_parser("down", help="stop the servers and delete the servers file and its material")
    stop.add_argument("--project")
    stop.add_argument("--out", default=DEFAULT_OUT)
    options = parser.parse_args(argv)
    if options.command == "up":
        return up(options)
    if options.command == "down":
        return down(options)
    return list_services(load_compose())


if __name__ == "__main__":
    sys.exit(main())
