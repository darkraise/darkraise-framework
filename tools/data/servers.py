#!/usr/bin/env python3
"""The database servers the data tests run against.

The servers are the services of compose.yml, the file beside this script. It is
JSON, which Docker Compose reads as YAML and this script reads with json.load.

Every image is pinned by digest. To refresh one, take the `digest` field of

    docker buildx imagetools inspect <name>:<tag> --format '{{json .Manifest}}'

and write the image as <name>:<tag>@<digest>.
"""

import argparse
import json
import os
import re
import sys

COMPOSE_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "compose.yml")
LABELS = ("darkraise.provider", "darkraise.version", "darkraise.port")
PROVIDERS = ("postgres", "mysql", "sqlserver")
TMPFS_DATA_PROVIDERS = ("postgres", "mysql")
PINNED_IMAGE = re.compile(r"^[^@\s]+:[^@\s]+@sha256:[0-9a-f]{64}$")
MEMORY_LIMIT = re.compile(r"^\d+[mg]$")
DURATION = re.compile(r"^(\d+)([sm])$")
MINIMUM_START_PERIOD_SECONDS = 180


def load_compose():
    with open(COMPOSE_FILE, encoding="utf-8") as f:
        return json.load(f)


def check_compose(document):
    problems = []
    if document.get("volumes"):
        problems.append("compose.yml: declares named volumes")
    for service_id, service in document.get("services", {}).items():
        problems.extend(f"{service_id}: {problem}" for problem in _check_service(service))
    return problems


def _check_service(service):
    problems = []
    if not PINNED_IMAGE.match(str(service.get("image", ""))):
        problems.append("image is not pinned by digest")

    labels = service.get("labels") or {}
    problems.extend(f"label {name} is missing" for name in LABELS if name not in labels)
    provider = labels.get("darkraise.provider")
    if provider is not None and provider not in PROVIDERS:
        problems.append(f"unknown provider {provider}")

    ports = service.get("ports") or []
    long_form = [port for port in ports if isinstance(port, dict)]
    if not ports:
        problems.append("publishes no port")
    if len(long_form) < len(ports):
        problems.append("port is not in the long form")
    for port in long_form:
        host_ip = port.get("host_ip")
        if host_ip != "127.0.0.1":
            problems.append(f"publishes a port on {host_ip or 'every address'}, not 127.0.0.1")
    if any("published" in port for port in long_form):
        problems.append("names a host port")

    if not MEMORY_LIMIT.match(str(service.get("mem_limit", ""))):
        problems.append("has no memory limit")

    volumes = service.get("volumes") or []
    tmpfs = [volume for volume in volumes if isinstance(volume, dict) and volume.get("type") == "tmpfs"]
    if len(tmpfs) < len(volumes):
        problems.append("has a volume that is not a tmpfs mount")
    if provider in TMPFS_DATA_PROVIDERS and not any(_tmpfs_size(volume) > 0 for volume in tmpfs):
        problems.append("data directory is not a sized tmpfs mount")

    healthcheck = service.get("healthcheck") or {}
    test = healthcheck.get("test")
    if not test:
        problems.append("has no health check")
    else:
        command = " ".join(test) if isinstance(test, list) else str(test)
        if "127.0.0.1" not in command:
            problems.append("health check does not connect to 127.0.0.1")
        if _seconds(healthcheck.get("start_period")) < MINIMUM_START_PERIOD_SECONDS:
            problems.append("health check start_period is under 180 s")
    return problems


def _tmpfs_size(volume):
    size = (volume.get("tmpfs") or {}).get("size")
    return size if isinstance(size, int) else 0


def _seconds(duration):
    match = DURATION.match(str(duration))
    if not match:
        return 0
    return int(match.group(1)) * (60 if match.group(2) == "m" else 1)


def list_services(document):
    for service_id, service in document["services"].items():
        labels = service["labels"]
        provider, version, port = (labels[name] for name in LABELS)
        print(f"{service_id} provider={provider} version={version} port={port}")
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(description="The database servers the data tests run against.")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("list", help="print the services of compose.yml")
    parser.parse_args(argv)
    return list_services(load_compose())


if __name__ == "__main__":
    sys.exit(main())
