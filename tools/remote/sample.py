#!/usr/bin/env python3
"""Runs the Remote module's sample app against the SSH test servers and checks what it reports. Linux only.

    sample.py --servers FILE --sample BINARY [--summary FILE]

FILE is the servers file of servers.py up; at a server of the legacy profile the sample is given --legacy, without which it
offers no algorithm that server knows. An ssh-agent of this script's own holds the client keys while `check` of the sample runs, once
for each server, all of them side by side: one that hangs costs the others nothing. Beside it `connect` opens a shell on each server: with
redirected input, by key, and twice on a pseudo terminal, by password. What they wrote is printed one after another, in the order of the
file. Every program runs under timeout(1), so that it ends even when this script is gone.

Exit codes: 0 every run passed, 1 a run failed or the agent did not hold the key, 2 wrong arguments or no server.
"""

import argparse
import contextlib
import json
import os
import re
import select
import signal
import socket
import subprocess
import sys
import tempfile
import threading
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
# What `connect` has to do at each server: with redirected input, in the first start on a terminal, and in the second.
REDIRECTED = "connect-redirected"
ON_TERMINAL = ["connect-password", "connect-ctrl-c", "connect-mode-end"]
SIGNALLED = "connect-mode-signal"
# What it shows of a question: behind one that nobody was asked, and in one that wants a yes. None is due at these servers.
QUESTIONS = ("(no: the input is not a terminal)", "Type yes")
# What the script reads of an entry of the servers file.
FIELDS = ("id", "software", "host", "port", "user", "password", "keyFile", "hostKeys")
# Seconds. The agent has to outlive every run of the sample, and a run the time that its scenarios may take.
AGENT_LIMIT = 300
ADD_LIMIT = 10
RUN_LIMIT = 150
CONNECT_LIMIT = 30
LOOK_LIMIT = 5
# For one answer on the terminal. The program that Ctrl+C has to end would run for longer.
ANSWER_LIMIT = 10
SLEEP = 25
SOCKET_TRIES = 100
TRY_PAUSE = 0.1
REPORT = re.compile(r"^(ok|skip|FAIL) ([a-z-]+)(?:: .*)?$")


class Failure(Exception):
    """Why the sample could not be run."""


def start(command, limit, stdin=subprocess.DEVNULL, **options):
    """A program in a session of its own under timeout(1), which kills it five seconds after a SIGTERM it ignores."""
    command = ["timeout", "-k", "5", str(limit), *command]
    return subprocess.Popen(command, stdin=stdin, start_new_session=True, **options)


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
    return found + leaks(output, password)


def leaks(output, password):
    """What no run may print, one text each."""
    found = ["it printed the password"] if password in output else []
    if any(line.startswith("   at ") for line in output.split("\n")):
        found.append("it printed a stack trace")
    return found


def connect_problems(output, password):
    """What is wrong with the output of one start of `connect`, one text each."""
    found = leaks(output, password)
    if any(question in output for question in QUESTIONS):
        found.append("it asked a question that nobody expects")
    return found


def check_redirected(status, output, password):
    """The start with redirected input, whose script prints said-42 and exits 7, as (name, what is wrong or None)."""
    found = connect_problems(output, password)
    if status != 7:
        found.append(f"it exited {status}, and the shell 7")
    if "said-42" not in output:
        found.append("the shell did not run its input")
    return [(REDIRECTED, "; ".join(found) or None)]


def log_in(terminal, password):
    """From the start of `connect` to its shell."""
    terminal.expect("assword")
    terminal.send(f"{password}\r")
    terminal.expect("login by")
    terminal.expect_raw_mode()


def drive_shell(terminal, password):
    """The first start on a terminal: each name of ON_TERMINAL with what is wrong, or None."""
    before, done = terminal.mode(), []
    try:
        log_in(terminal, password)
        terminal.send("printf 'size=%s\\n' \"$(stty size)\"\r")
        terminal.expect("size=40 120")
        done.append(None)
        # The echo of a line does not hold what the line prints. The program that Ctrl+C has to end says itself that it runs, because
        # it has the terminal by then. Were it the shell that says so, the key could come before the shell has started the program,
        # which would then run to its end.
        terminal.send(f"sh -c 'echo run-$((1+1)); exec sleep {SLEEP}'\r")
        terminal.expect("run-2")
        terminal.send("\x03")
        terminal.send("echo after-$((1+1))\r")
        terminal.expect("after-2")
        done.append(None)
        terminal.send("exit 5\r")
        status = terminal.finish()
        if status != 5:
            raise Failure(f"it exited {status}, and the shell 5")
        if terminal.mode() != before:
            raise Failure("the terminal has another mode than before")
        done.append(None)
    except Failure as reason:
        done.append(str(reason))
    done += ["not reached"] * (len(ON_TERMINAL) - len(done))
    if found := connect_problems(terminal.output, password):
        done[0] = "; ".join([*([done[0]] if done[0] else []), *found])
    return list(zip(ON_TERMINAL, done))


def drive_signal(terminal, password):
    """The second start on a terminal, which a SIGTERM ends in the shell."""
    before, found = terminal.mode(), []
    try:
        log_in(terminal, password)
        terminal.terminate()
        status = terminal.finish()
        if status != 255:
            found.append(f"it exited {status} and not 255")
        if terminal.mode() != before:
            found.append("the terminal has another mode than before")
    except Failure as reason:
        found.append(str(reason))
    found += connect_problems(terminal.output, password)
    return [(SIGNALLED, "; ".join(found) or None)]


def what_runs(terminal_echoes):
    """Where both sides of a `connect` stand that does not end, as lines. The servers run in containers, whose processes are this
    machine's too. A terminal that echoes again has its first mode back, so the program had seen the end of the shell."""
    _, threads = run(["ps", "-eLo", "pid,ppid,tid,stat,etimes,wchan:24,args"], LOOK_LIMIT)
    _, sockets = run(["ss", "-tn"], LOOK_LIMIT)
    sides = re.compile(r"dropbear|sshd|bash|sleep|darkraise-remote-sample")
    shown = [line[:200] for line in threads.split("\n") if sides.search(line)]
    shown += [line for line in sockets.split("\n") if "127.0.0.1" in line]
    return [f"its terminal {'echoes again' if terminal_echoes else 'is in the raw mode'}", *shown]


class PseudoTerminal:
    """A program on a terminal of 40 lines and 120 columns, which is its controlling one, and this script at the other end."""

    def __init__(self, command, **variables):
        import fcntl
        import pty
        import struct
        import termios

        self._get_mode, self._echo = termios.tcgetattr, termios.ECHO
        self._master, self._slave = pty.openpty()
        fcntl.ioctl(self._slave, termios.TIOCSWINSZ, struct.pack("HHHH", 40, 120, 0, 0))
        self._bytes, self._seen = b"", 0
        # What was found when the program did not end.
        self.findings = []
        # --foreground: timeout(1) hands a signal on once. Else it sends it to the whole group too, and a second one ends the
        # sample at once.
        command = ["setsid", "--ctty", "timeout", "--foreground", "-k", "5", str(CONNECT_LIMIT), *command]
        ends = dict.fromkeys(("stdin", "stdout", "stderr"), self._slave)
        self._process = subprocess.Popen(command, env=dict(os.environ, **variables), **ends)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        end(self._process)
        os.close(self._slave)
        os.close(self._master)

    @property
    def output(self):
        return self._bytes.decode("utf-8", "replace")

    def mode(self):
        return self._get_mode(self._slave)

    def send(self, text):
        os.write(self._master, text.encode())

    def terminate(self):
        os.kill(self._process.pid, signal.SIGTERM)

    def expect(self, text):
        """Waits until the program has written this behind what was expected before."""

        def is_there():
            found = self._bytes.find(text.encode(), self._seen)
            if found >= 0:
                self._seen = found + len(text)
            return found >= 0

        self._wait(is_there, f"'{text}' did not come")

    def expect_raw_mode(self):
        self._wait(lambda: not self.mode()[3] & self._echo, "the terminal did not enter the raw mode")

    def finish(self):
        """The status of the program, once it has ended."""
        try:
            self._wait(lambda: self._process.poll() is not None, "it did not end")
        except Failure:
            self.findings = what_runs(bool(self.mode()[3] & self._echo))
            raise
        while self._read(0):
            pass
        return self._process.returncode

    def _read(self, wait):
        """Takes what has come within that time; False when it is nothing."""
        if not select.select([self._master], [], [], wait)[0]:
            return False
        self._bytes += os.read(self._master, 65536)
        return True

    def _wait(self, is_done, reason):
        limit = time.monotonic() + ANSWER_LIMIT
        while not is_done():
            has_ended = self._process.poll() is not None
            if not self._read(0.05) and (has_ended or time.monotonic() > limit) and not is_done():
                raise Failure(f"{reason}: {f'it exited {self._process.returncode}' if has_ended else f'in {ANSWER_LIMIT} s'}")


def connect_config(server, known, key_file):
    """An ssh_config for one server, by which nothing of this machine's user takes part."""
    lines = [f"HostName {server['host']}", f"Port {server['port']}", f"User {server['user']}", f"IdentityFile {key_file}"]
    return "\n".join(["Host target", *lines, "IdentityAgent none", f"UserKnownHostsFile {known}", ""])


def run_connects(binary, server, directory):
    """The three starts of `connect`, one after another: each (name, what is wrong or None), and what is to be said of the bad ones:
    what they wrote, and what was found when one did not end."""
    known, results, texts = os.path.join(directory, "known_hosts"), [], []

    def command(key_file):
        path = os.path.join(directory, "by-password" if key_file == "none" else "by-key")
        with open(path, "w", encoding="utf-8", newline="\n") as file:
            file.write(connect_config(server, known, key_file))
        legacy = ["--legacy"] if server.get("profile") == "legacy" else []
        return [binary, "connect", "target", "--config", path, "--known-hosts", known, *legacy]

    def take(found, output):
        results.extend(found)
        if any(reason for _, reason in found):
            # As a literal, for it holds what drives a terminal.
            texts.append(f"one start of connect wrote {ascii(output)}")

    # A file, so that the script need not write while the program does.
    with open(os.path.join(directory, "script"), "w+b") as script:
        script.write(b"echo said-$((40+2))\nexit 7\n")
        script.seek(0)
        process = start(command(server["keyFile"]), CONNECT_LIMIT, stdin=script, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        try:
            output = process.communicate()[0].decode("utf-8", "replace")
        finally:
            end(process)
        take(check_redirected(process.returncode, output, server["password"]), output)
    for drive in (drive_shell, drive_signal):
        with PseudoTerminal(command("none"), TERM="xterm") as terminal:
            take(drive(terminal, server["password"]), terminal.output)
            texts.extend(terminal.findings)
    return results, texts


class Connects(threading.Thread):
    """run_connects beside the scenarios. A daemon, so that nobody waits for it when this script is stopped: its programs have
    limits of their own."""

    def __init__(self, *arguments):
        super().__init__(daemon=True)
        self._arguments = arguments
        self._done = [(name, "it was not run") for name in (REDIRECTED, *ON_TERMINAL, SIGNALLED)], []

    def run(self):
        try:
            self._done = run_connects(*self._arguments)
        except Exception as reason:  # The thread would lose it.
            self._done = self._done[0], [f"{type(reason).__name__}: {reason}"]

    def result(self):
        self.join()
        return self._done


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
    """Runs the sample against all servers at once: each server with the status and the output of `check`, and with what
    run_connects gives, in their order."""
    with contextlib.ExitStack() as stack:
        started = []
        for index, server in enumerate(servers):
            own = os.path.join(directory, str(index))
            os.mkdir(own)
            log = stack.enter_context(open(os.path.join(own, "output"), "w+b"))
            process = start_sample(binary, server, own, agent, log)
            stack.callback(end, process)
            connects = Connects(binary, server, own)
            connects.start()
            started.append((server, process, log, connects))
        for server, process, log, connects in started:
            status = process.wait()
            log.seek(0)
            yield server, status, log.read().decode("utf-8", "replace"), connects.result()


def report(server, status, output, connects, summary):
    """Prints what the sample wrote against one server; True when nothing is wrong with it."""
    password = server["password"]

    def hidden(text):
        return text.replace(password, "***")

    results, texts = connects
    lines = [f"FAIL {name}: {reason}" if reason else f"ok {name}" for name, reason in results]
    print("\n".join([f"== {server['id']}", hidden(output).rstrip(), *map(hidden, lines)]), flush=True)
    for text in texts:
        print(f"-- {hidden(text)}", flush=True)
    if summary:
        lines = "".join(f"{hidden(line)}\n" for line in [*(match[0] for match in reports(output)), *lines])
        with open(summary, "a", encoding="utf-8") as file:
            file.write(f"### Remote sample ({server['id']})\n\n```\n{lines}```\n\n")
    found = problems(status, output, server["software"], password)
    found += [f"{name}: {reason}" for name, reason in results if reason]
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
