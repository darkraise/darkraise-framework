#!/usr/bin/env python3
"""The pinned SSH audit tools and what the test servers offer.

tools.json pins each tool by version, URL and SHA-256. The pins were read without running either tool, each
download in its own new empty directory outside the repository:

  ssh-audit 3.9.0, the release's source archive (runs from its unpacked tree through ssh-audit.py; no dependency):
    curl -fsSL --retry 3 -O https://github.com/jtesta/ssh-audit/releases/download/v3.9.0/v3.9.0.tar.gz
    sha256sum v3.9.0.tar.gz       # equal to the digest GitHub publishes for the asset:
    gh release view v3.9.0 -R jtesta/ssh-audit --json assets
  Terrapin-Scanner 1.1.3, the Linux amd64 binary named on its release page:
    curl -fsSL --retry 3 -O https://github.com/RUB-NDS/Terrapin-Scanner/releases/download/v1.1.3/Terrapin_Scanner_Linux_amd64
    sha256sum Terrapin_Scanner_Linux_amd64

The JSON fields read below come from the pinned sources: ssh-audit's build_struct (src/ssh_audit/ssh_audit.py:
banner.raw, banner.protocol, and kex, key, enc, mac as lists of {"algorithm": ...} in the server's order) and
Terrapin-Scanner's Report (tscanner/tscanner.go: Banner, SupportsChaCha20, SupportsCbcEtm, SupportsStrictKex and
Vulnerable).
"""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tarfile
import time
import urllib.request

REMOTE_DIRECTORY = os.path.dirname(os.path.abspath(__file__))
TOOLS_FILE = os.path.join(REMOTE_DIRECTORY, "tools.json")
RECORD = os.path.join(REMOTE_DIRECTORY, "offers.json")
DOWNLOAD_TRIES = 3
DOWNLOAD_SECONDS = 120
VERSION_SECONDS = 60
SCAN_SECONDS = 300
LISTS = ("kex", "hostKeys", "ciphers", "macs")
# ssh-audit's JSON key for each list of the record.
SSH_AUDIT_LISTS = {"kex": "kex", "hostKeys": "key", "ciphers": "enc", "macs": "mac"}


def download(url, seconds):
    """The bytes at url; tests replace it."""
    with urllib.request.urlopen(url, timeout=seconds) as response:
        return response.read()


def pause(seconds):
    time.sleep(seconds)


def run(command, seconds, **options):
    """The only caller of subprocess for a tool that runs to completion; tests replace it."""
    return subprocess.run(command, timeout=seconds, capture_output=True, text=True, encoding="utf-8", errors="replace", **options)


def load_tools():
    with open(TOOLS_FILE, encoding="utf-8") as f:
        return json.load(f)


def _sha256(data):
    return hashlib.sha256(data).hexdigest()


def tool_command(tool, directory):
    """The argument list that starts a verified tool from directory."""
    if tool["kind"] == "archive":
        return [sys.executable, os.path.join(directory, tool["name"], *tool["entry"].split("/"))]
    return [os.path.join(directory, tool["file"])]


def _fetch(tool, directory):
    """Keeps or downloads one tool's file; returns a problem or None. Nothing is written unless its hash matches."""
    path = os.path.join(directory, tool["file"])
    if os.path.isfile(path):
        with open(path, "rb") as f:
            if _sha256(f.read()) == tool["sha256"]:
                return None
    error = None
    for attempt in range(1, DOWNLOAD_TRIES + 1):
        try:
            data = download(tool["url"], DOWNLOAD_SECONDS)
            break
        except Exception as caught:  # noqa: BLE001 - every failure of a try is retried, and the last one reported
            error = caught
            if attempt < DOWNLOAD_TRIES:
                pause(2 * attempt)
    else:
        return f"{tool['name']}: the download failed {DOWNLOAD_TRIES} times: {error}"
    actual = _sha256(data)
    if actual != tool["sha256"]:
        return f"{tool['name']}: the download's SHA-256 is {actual}, not the pinned {tool['sha256']}"
    with open(path, "wb") as f:
        f.write(data)
    return None


def _install(tool, directory):
    path = os.path.join(directory, tool["file"])
    if tool["kind"] == "archive":
        target = os.path.join(directory, tool["name"])
        shutil.rmtree(target, ignore_errors=True)
        with tarfile.open(path, "r:*") as archive:
            if hasattr(tarfile, "data_filter"):
                archive.extractall(target, filter="data")
            else:
                archive.extractall(target)
    else:
        os.chmod(path, 0o755)


def _version_line(tool, directory):
    flag = ["-h"] if tool["kind"] == "archive" else ["-version"]
    result = run(tool_command(tool, directory) + flag, VERSION_SECONDS)
    lines = [line.strip() for line in (result.stdout or "").splitlines() if tool["version"] in line]
    if result.returncode != 0 or not lines:
        return None, f"{tool['name']}: its version command exited {result.returncode} without naming {tool['version']}"
    return lines[0], None


def tools_command(options):
    directory = os.path.abspath(options.dir)
    os.makedirs(directory, exist_ok=True)
    tools = load_tools()
    problems = [problem for problem in (_fetch(tool, directory) for tool in tools) if problem]
    if problems:
        for problem in problems:
            print(f"audit.py: {problem}", file=sys.stderr)
        return 1
    for tool in tools:
        _install(tool, directory)
    code = 0
    for tool in tools:
        line, problem = _version_line(tool, directory)
        if problem:
            print(f"audit.py: {problem}", file=sys.stderr)
            code = 1
        else:
            print(line)
    return code


def _tool(tools, name):
    return next(tool for tool in tools if tool["name"] == name)


def _scan(server, tools, directory, out):
    """One server's record entry and the problems met; raw output is written beside out when out is given."""
    host, port = server["host"], server["port"]
    commands = {
        "ssh-audit": tool_command(_tool(tools, "ssh-audit"), directory)
        + ["-j", "--skip-rate-test", "-p", str(port), host],
        "terrapin-scanner": tool_command(_tool(tools, "terrapin-scanner"), directory)
        + ["-connect", f"{host}:{port}", "-json"],
    }
    reports = {}
    problems = []
    for name, command in commands.items():
        try:
            result = run(command, SCAN_SECONDS)
            output, code = result.stdout or "", result.returncode
        except subprocess.TimeoutExpired:
            output, code = "", None
        if out:
            with open(f"{out}.{server['id']}.{name}.txt", "w", encoding="utf-8", newline="\n") as f:
                f.write(output)
        try:
            reports[name] = json.loads(output)
        except ValueError:
            problems.append(f"{server['id']}: {name} exited {code} and its output is not JSON")
    if problems:
        return None, problems
    audit, terrapin = reports["ssh-audit"], reports["terrapin-scanner"]
    try:
        entry = {"identification": audit["banner"]["raw"]}
        for key, field in SSH_AUDIT_LISTS.items():
            entry[key] = [item["algorithm"] for item in audit[field]]
    except (KeyError, TypeError) as error:
        return None, [f"{server['id']}: ssh-audit's JSON has no {error}"]
    if not isinstance(terrapin, dict) or not isinstance(terrapin.get("SupportsStrictKex"), bool):
        return None, [f"{server['id']}: terrapin-scanner's JSON has no boolean SupportsStrictKex"]
    entry["strictKex"] = terrapin["SupportsStrictKex"]
    return entry, []


def _differences(record, scanned):
    lines = []
    for server_id in sorted(set(record) | set(scanned)):
        if server_id not in record:
            lines.append(f"{server_id}: scanned but not in the record")
            continue
        if server_id not in scanned:
            lines.append(f"{server_id}: in the record but not scanned")
            continue
        for key in ("identification", *LISTS, "strictKex"):
            if record[server_id].get(key) != scanned[server_id].get(key):
                lines.append(
                    f"{server_id}: {key} differs: record {json.dumps(record[server_id].get(key))},"
                    f" scanned {json.dumps(scanned[server_id].get(key))}"
                )
    return lines


def _write_json(path, value):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(value, f, indent=2)
        f.write("\n")


def offers_command(options):
    directory = os.path.abspath(options.tools)
    out = os.path.abspath(options.scanned) if options.scanned else None
    with open(options.servers, encoding="utf-8") as f:
        servers = json.load(f)
    tools = load_tools()
    scanned = {}
    problems = []
    for server in servers:
        entry, found = _scan(server, tools, directory, out)
        problems.extend(found)
        if entry is not None:
            scanned[server["id"]] = entry
    if out:
        _write_json(out, scanned)
    if problems:
        for problem in problems:
            print(f"audit.py: {problem}", file=sys.stderr)
        return 1
    if options.write:
        _write_json(RECORD, scanned)
        print(f"audit.py: wrote {RECORD}")
        return 0
    if not os.path.isfile(RECORD):
        print(f"audit.py: the record {RECORD} is missing; scanned {', '.join(scanned)}", file=sys.stderr)
        return 1
    with open(RECORD, encoding="utf-8") as f:
        record = json.load(f)
    differences = _differences(record, scanned)
    for line in differences:
        print(f"audit.py: {line}", file=sys.stderr)
    if not differences:
        print(f"audit.py: every server offers what {RECORD} records")
    return 1 if differences else 0


def main(argv=None):
    parser = argparse.ArgumentParser(description="The pinned SSH audit tools and what the test servers offer.")
    commands = parser.add_subparsers(dest="command", required=True)
    tools = commands.add_parser("tools", help="keep or download the pinned tools and print their versions")
    tools.add_argument("--dir", required=True)
    offers = commands.add_parser("offers", help="scan every announced server and compare with the record")
    offers.add_argument("--servers", required=True)
    offers.add_argument("--tools", required=True)
    offers.add_argument("--scanned")
    offers.add_argument("--write", action="store_true")
    options = parser.parse_args(argv)
    if options.command == "tools":
        return tools_command(options)
    return offers_command(options)


if __name__ == "__main__":
    sys.exit(main())
