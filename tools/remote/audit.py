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

audit.py client runs both tools as listeners (ssh-audit -c, Terrapin-Scanner -listen) and points the client at each.
With --expect it also compares what the client offers with a file, name by name and in order; modern.json holds the
module's default profile. Of the ciphers, MACs and compression ssh-audit reports the way to the client only.
"""

import argparse
import hashlib
import json
import os
import shutil
import socket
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
LISTEN_SECONDS = 10
# How long ssh-audit's listener waits for the client. Its own five seconds can be over before a .NET test host connects.
ACCEPT_SECONDS = 30
CLIENT_SECONDS = 60
REPORT_SECONDS = 60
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


class _Process:
    def __init__(self, command):
        self.process = subprocess.Popen(
            command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace"
        )

    def alive(self):
        return self.process.poll() is None

    def wait(self, seconds):
        try:
            stdout, stderr = self.process.communicate(timeout=seconds)
        except subprocess.TimeoutExpired as error:
            raise TimeoutError(f"still running after {seconds} s") from error
        return self.process.returncode, stdout, stderr

    def stop(self):
        if self.alive():
            self.process.kill()
        self.process.communicate()


def start(command):
    """Starts a listener in the background; the only other caller of subprocess, which tests replace."""
    return _Process(command)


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


def _offer(audit):
    """The identification and the four lists of an ssh-audit JSON report; raises KeyError or TypeError."""
    lists = {key: [item["algorithm"] for item in audit[field]] for key, field in SSH_AUDIT_LISTS.items()}
    identification = audit["banner"]["raw"]
    if not isinstance(identification, str) or not identification:
        raise TypeError("banner.raw string")
    for key, names in lists.items():
        # An empty list or a name that is not text would pass the never-offered rule while saying nothing.
        if not names or not all(isinstance(name, str) and name for name in names):
            raise TypeError(f"non-empty {SSH_AUDIT_LISTS[key]} list of algorithm names")
    return identification, lists


def _protocol(identification):
    if not identification.startswith("SSH-"):
        return None
    return identification[len("SSH-") :].split("-", 1)[0]


def never_offered(identification, lists):
    """What an SSH peer offers that no peer may offer (spec 3.6); compression is not checked."""
    found = []
    protocol = _protocol(identification)
    if protocol != "2.0":
        what = f"protocol {protocol} in " if protocol else ""
        found.append(f"identification: {what}{identification!r}")
    rules = {
        "kex": lambda name: name.startswith("gss-"),
        "hostKeys": lambda name: name.startswith("ssh-dss"),
        "ciphers": lambda name: name == "none" or name.endswith("-cbc") or name.startswith(("arcfour", "3des")),
        "macs": lambda name: name == "none" or "md5" in name,
    }
    for key, forbidden in rules.items():
        # A vendor suffix (rijndael-cbc@lysator.liu.se) names the same algorithm as the bare name.
        found.extend(f"{key}: {name}" for name in lists.get(key, []) if forbidden(name.split("@", 1)[0]))
    return found


def terrapin_good(report):
    """Whether Terrapin-Scanner's report says the peer is not vulnerable to prefix truncation."""
    return isinstance(report, dict) and report.get("Vulnerable") is False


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
            output, errors, code = result.stdout or "", result.stderr or "", result.returncode
        except subprocess.TimeoutExpired as error:
            output, errors, code = _text(error.stdout), _text(error.stderr), None
        if out:
            with open(f"{out}.{server['id']}.{name}.txt", "w", encoding="utf-8", newline="\n") as f:
                f.write(output)
                if errors:
                    f.write(f"\n--- standard error ---\n{errors}")
        try:
            reports[name] = json.loads(output)
        except ValueError:
            problems.append(f"{server['id']}: {name} exited {code} and its output is not JSON")
    if problems:
        return None, problems
    audit, terrapin = reports["ssh-audit"], reports["terrapin-scanner"]
    try:
        identification, lists = _offer(audit)
        entry = {"identification": identification, **lists}
    except (KeyError, TypeError) as error:
        return None, [f"{server['id']}: ssh-audit's JSON has no {error}"]
    if not isinstance(terrapin, dict) or not isinstance(terrapin.get("SupportsStrictKex"), bool):
        return None, [f"{server['id']}: terrapin-scanner's JSON has no boolean SupportsStrictKex"]
    entry["strictKex"] = terrapin["SupportsStrictKex"]
    return entry, []


def _text(value):
    if isinstance(value, bytes):
        return value.decode("utf-8", "replace")
    return value or ""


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
    if out and os.path.normcase(out) == os.path.normcase(os.path.abspath(RECORD)):
        print(f"audit.py: --scanned names the record {RECORD}; only --write replaces it", file=sys.stderr)
        return 2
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


def _free_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.bind(("127.0.0.1", 0))
        return probe.getsockname()[1]


def _port_taken(port):
    # Both tools accept exactly one connection, so readiness is read from the port being bound, never by connecting.
    # Both set SO_REUSEADDR; on POSIX the probe sets it too, so it cannot make the tool's own bind fail, and a listening
    # socket still refuses it. On Windows the option would let the probe share a listening port, so it is left off.
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        if os.name != "nt":
            probe.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            probe.bind(("127.0.0.1", port))
        except OSError:
            return True
        return False


def _listening(handle, port):
    deadline = time.monotonic() + LISTEN_SECONDS
    while True:
        if _port_taken(port):
            return True
        if not handle.alive() or time.monotonic() >= deadline:
            return False
        pause(0.1)


def _listen_command(name, tools, directory, port):
    command = tool_command(_tool(tools, name), directory)
    if name == "ssh-audit":
        return command + ["-c", "-j", "-p", str(port), "-t", str(ACCEPT_SECONDS)]
    return command + ["-listen", f"127.0.0.1:{port}", "-json"]


def _run_client(client, port):
    """Points the client at the port and tells how it ended. The listener's report decides, never the exit code."""
    try:
        result = run([argument.replace("{port}", str(port)) for argument in client], CLIENT_SECONDS)
        ended, output = f"exited {result.returncode}", f"{result.stdout or ''}\n{result.stderr or ''}"
    except subprocess.TimeoutExpired as error:
        ended, output = f"was stopped after {CLIENT_SECONDS} s", f"{_text(error.stdout)}\n{_text(error.stderr)}"
    return f"the client {ended}: {output.strip()[-2000:]}"


def _audit_client(name, tools, directory, client, expected):
    """Runs the client against one tool's listener; returns the tool's raw output and the problems met."""
    port = _free_port()
    handle = start(_listen_command(name, tools, directory, port))
    try:
        if not _listening(handle, port):
            if handle.alive():
                return "", [f"{name}: not listening on 127.0.0.1:{port} after {LISTEN_SECONDS} s"]
            code, stdout, stderr = handle.wait(LISTEN_SECONDS)
            return stdout or "", [f"{name}: exited {code} before it listened: {(stderr or '').strip()[-500:]}"]
        ended = _run_client(client, port)
        try:
            code, stdout, _ = handle.wait(REPORT_SECONDS)
        except TimeoutError:
            return "", [f"{name}: no client reached its listener on 127.0.0.1:{port} within {REPORT_SECONDS} s; {ended}"]
    finally:
        if handle.alive():
            handle.stop()
    stdout = stdout or ""
    try:
        report = json.loads(stdout)
    except ValueError:
        return stdout, [f"{name}: exited {code} and its output is not JSON; {ended}"]
    if name == "ssh-audit":
        try:
            identification, lists = _offer(report)
        except (KeyError, TypeError) as error:
            return stdout, [f"{name}: its JSON has no {error}"]
        found = never_offered(identification, lists)
        problems = [f"{name}: the client offers what no peer may offer: {item}" for item in found]
        if expected is not None:
            offered = dict(lists, compression=report.get("compression"))  # plain names, unlike the four other lists
            problems += [
                f"{name}: the client's {key} is {json.dumps(offered[key])}, not {json.dumps(expected.get(key))}"
                for key in (*LISTS, "compression")
                if offered[key] != expected.get(key)
            ]
        return stdout, problems
    if not isinstance(report, dict) or not isinstance(report.get("Vulnerable"), bool):
        return stdout, [f"{name}: its JSON has no boolean Vulnerable"]
    if not terrapin_good(report):
        flags = ", ".join(f"{key} {report.get(key)}" for key in ("SupportsChaCha20", "SupportsCbcEtm", "SupportsStrictKex"))
        return stdout, [f"{name}: the client is vulnerable to Terrapin ({flags})"]
    return stdout, []


def client_command(options):
    directory = os.path.abspath(options.tools)
    client = list(options.client)
    if client and client[0] == "--":
        client = client[1:]
    if not client:
        print("audit.py: client needs a command after --", file=sys.stderr)
        return 2
    expected = None
    if options.expect:
        with open(options.expect, encoding="utf-8") as f:
            expected = json.load(f)
    tools = load_tools()
    outputs = {}
    problems = []
    for name in ("ssh-audit", "terrapin-scanner"):
        outputs[name], found = _audit_client(name, tools, directory, client, expected)
        problems.extend(found)
    if options.report:
        _write_json(options.report, outputs)
    for problem in problems:
        print(f"audit.py: {problem}", file=sys.stderr)
    if not problems:
        print("audit.py: the client offers nothing forbidden and is not vulnerable to Terrapin")
        if options.expect:
            print(f"audit.py: the client offers exactly what {options.expect} lists")
    return 1 if problems else 0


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
    client = commands.add_parser("client", help="audit an SSH client with both tools; {port} in COMMAND is the listener's")
    client.add_argument("--tools", required=True)
    client.add_argument("--report")
    client.add_argument("--expect", metavar="FILE", help="the lists the client must offer, name by name, compression included")
    client.add_argument("client", nargs=argparse.REMAINDER, metavar="-- COMMAND")
    options = parser.parse_args(argv)
    if options.command == "tools":
        return tools_command(options)
    if options.command == "client":
        return client_command(options)
    return offers_command(options)


if __name__ == "__main__":
    sys.exit(main())
