#!/usr/bin/env python3
"""Runs the Remote module's sample app against the SSH test servers and checks what it reports. Linux only.

    sample.py --servers FILE --sample BINARY [--summary FILE]

FILE is the servers file of servers.py up; at a server of the legacy profile the sample is given --legacy, without which it
offers no algorithm that server knows. An ssh-agent of this script's own holds the client keys while the sample runs, once for
each server, all of them side by side: one that hangs costs the others nothing. What they wrote is printed one after another, in the order of
the file. Every program runs under timeout(1), so that it ends even when this script is gone.

Exit codes: 0 every run passed, 1 a run failed or the agent did not hold the key, 2 wrong arguments or no server.
"""

import argparse
import contextlib
import json
import os
import re
import signal
import socket
import subprocess
import sys
import tempfile
import time

# The scenarios of samples/Darkraise.Remote.Sample/Scenarios.cs in their order.
SCENARIOS = [
    "known-host",
    "new-host",
    "refused-host-key",
    "password",
    "keyboard-interactive",
    "agent",
    "command",
    "shell",
    "sftp",
    "forward",
    "jump",
    "ssh-config",
    "reconnect",
]
# What a server's software cannot do; every other scenario has to pass against it. Dropbear is built with its own password
# method, which excludes the one that asks.
MAY_SKIP = {"dropbear": ["keyboard-interactive"]}
PASSWORD_VARIABLE = "DARKRAISE_REMOTE_SAMPLE_PASSWORD"
# What the script reads of an entry of the servers file.
FIELDS = ("id", "software", "host", "port", "user", "password", "keyFile", "hostKeys")
# Seconds. The agent has to outlive every run of the sample, and a run the time that its scenarios may take.
AGENT_LIMIT = 300
ADD_LIMIT = 10
RUN_LIMIT = 150
SOCKET_TRIES = 100
TRY_PAUSE = 0.1
REPORT = re.compile(r"^(ok|skip|FAIL) ([a-z-]+)(?:: .*)?$")


class Failure(Exception):
    """Why the sample could not be run."""


def start(command, limit, **options):
    """A program in a session of its own under timeout(1), which kills it five seconds after a SIGTERM it ignores."""
    command = ["timeout", "-k", "5", str(limit), *command]
    return subprocess.Popen(command, stdin=subprocess.DEVNULL, start_new_session=True, **options)


def end(process):
    """Kills a program that still runs, timeout(1) with it."""
    if process.poll() is None:
        with contextlib.suppress(ProcessLookupError):
            os.killpg(process.pid, signal.SIGKILL)
        process.wait()


def run(command, limit, **variables):
    """A program from its start to its end, with these variables besides this process's own: its status and what it wrote."""
    process = start(command, limit, env=dict(os.environ, **variables), stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        output, _ = process.communicate()
    finally:
        end(process)
    return process.returncode, output.decode("utf-8", "replace")


def listens(path):
    with socket.socket(socket.AF_UNIX) as probe:
        try:
            probe.connect(path)
        except OSError:
            return False
        return True


@contextlib.contextmanager
def ssh_agent(directory, key_files):
    """An ssh-agent that holds the keys and ends with the block; the value is the path of its socket."""
    path = os.path.join(directory, "agent.sock")
    with open(os.path.join(directory, "agent.log"), "w+b") as log:
        agent = start(["ssh-agent", "-D", "-a", path], AGENT_LIMIT, stdout=log, stderr=log)
        try:
            for _ in range(SOCKET_TRIES):
                if agent.poll() is not None:
                    log.seek(0)
                    text = log.read().decode("utf-8", "replace").strip()
                    raise Failure(f"ssh-agent exited {agent.returncode}: {text}")
                if listens(path):
                    break
                time.sleep(TRY_PAUSE)
            else:
                raise Failure("ssh-agent did not listen on its socket")
            status, output = run(["ssh-add", "-q", *key_files], ADD_LIMIT, SSH_AUTH_SOCK=path)
            if status != 0:
                raise Failure(f"ssh-add exited {status}: {output.strip()}")
            yield path
        finally:
            end(agent)


def read_servers(path):
    """The servers of the file."""
    with open(path, encoding="utf-8") as file:
        entries = json.load(file)
    if not isinstance(entries, list):
        raise ValueError("it is not a list of servers")
    for entry in entries:
        missing = [name for name in FIELDS if not isinstance(entry, dict) or not entry.get(name)]
        if missing:
            raise ValueError(f"an entry has no {', '.join(missing)}")
    if not entries:
        raise ValueError("it names no server")
    return entries


def known_hosts(server):
    return "".join(f"[{server['host']}]:{server['port']} {key}\n" for key in server["hostKeys"])


def reports(output):
    """The lines of the output that report a scenario, as matches. Only a line feed ends a line: a server's text may hold
    the other characters that str.splitlines takes for one."""
    return [match for line in output.split("\n") if (match := REPORT.match(line))]


def problems(status, output, software, password):
    """What is wrong with one run of the sample, one text each."""
    found = []
    if status != 0:
        # The two statuses timeout(1) gives by itself: the limit was met, and the program had to be killed.
        found.append({124: f"it ran longer than {RUN_LIMIT} s", 137: "it was killed"}.get(status, f"it exited {status}"))
    reported = reports(output)
    names = [match[2] for match in reported]
    if names != SCENARIOS:
        found.append(f"it reported {', '.join(names) or 'no scenario'} instead of {', '.join(SCENARIOS)}")
    may_skip = MAY_SKIP.get(software, [])
    found += [match[0] for match in reported if match[1] == "FAIL" or (match[1] == "skip" and match[2] not in may_skip)]
    if password in output:
        found.append("it printed the password")
    if any(line.startswith("   at ") for line in output.split("\n")):
        found.append("it printed a stack trace")
    return found


def start_sample(binary, server, directory, agent, log):
    """The sample against one server, with a known_hosts file of its own in the directory; it writes into the log."""
    known = os.path.join(directory, "known_hosts")
    with open(known, "w", encoding="utf-8", newline="\n") as file:
        file.write(known_hosts(server))
    command = [binary, "check", "--host", server["host"], "--port", str(server["port"]), "--user", server["user"]]
    command += ["--key", server["keyFile"], "--known-hosts", known]
    if server.get("profile") == "legacy":
        command.append("--legacy")
    variables = dict(os.environ, SSH_AUTH_SOCK=agent, **{PASSWORD_VARIABLE: server["password"]})
    return start(command, RUN_LIMIT, env=variables, stdout=log, stderr=subprocess.STDOUT)


def run_samples(binary, servers, directory, agent):
    """Runs the sample against all servers at once: each server with the status and the output of its run, in their order."""
    with contextlib.ExitStack() as stack:
        started = []
        for index, server in enumerate(servers):
            own = os.path.join(directory, str(index))
            os.mkdir(own)
            log = stack.enter_context(open(os.path.join(own, "output"), "w+b"))
            process = start_sample(binary, server, own, agent, log)
            stack.callback(end, process)
            started.append((server, process, log))
        for server, process, log in started:
            status = process.wait()
            log.seek(0)
            yield server, status, log.read().decode("utf-8", "replace")


def report(server, status, output, summary):
    """Prints what the sample wrote against one server; True when nothing is wrong with it."""
    password = server["password"]

    def hidden(text):
        return text.replace(password, "***")

    print(f"== {server['id']}\n{hidden(output).rstrip()}", flush=True)
    if summary:
        lines = "".join(f"{hidden(match[0])}\n" for match in reports(output))
        with open(summary, "a", encoding="utf-8") as file:
            file.write(f"### Remote sample ({server['id']})\n\n```\n{lines}```\n\n")
    found = problems(status, output, server["software"], password)
    for problem in found:
        error(f"the Remote sample against {server['id']}: {hidden(problem)}")
    return not found


def error(message):
    """An annotation of the run; a percent sign starts an escape in one, and a line feed would end it."""
    print("::error::" + message.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A"), flush=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description="Runs the Remote sample against the servers of a servers file.")
    parser.add_argument("--servers", required=True, metavar="FILE", help="the servers file that servers.py up wrote")
    parser.add_argument("--sample", required=True, metavar="BINARY", help="the published darkraise-remote-sample")
    parser.add_argument("--summary", metavar="FILE", help="a file that the scenarios' lines are appended to")
    options = parser.parse_args(argv)
    try:
        servers = read_servers(options.servers)
    except (OSError, ValueError) as reason:
        print(f"sample.py: {options.servers}: {reason}", file=sys.stderr)
        return 2
    key_files = list(dict.fromkeys(server["keyFile"] for server in servers))
    try:
        with tempfile.TemporaryDirectory(prefix="darkraise-remote-sample-") as directory:
            with ssh_agent(directory, key_files) as agent:
                with contextlib.closing(run_samples(options.sample, servers, directory, agent)) as runs:
                    passed = [report(*done, options.summary) for done in runs]
    except (Failure, OSError) as reason:
        error(f"the Remote sample was not run: {reason}")
        return 1
    return 0 if all(passed) else 1


if __name__ == "__main__":
    # SystemExit runs every finally on its way out, so that the programs end with this process.
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(128 + signal.SIGTERM))
    sys.exit(main())
