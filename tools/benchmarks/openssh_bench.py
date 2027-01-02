#!/usr/bin/env python3
"""OpenSSH as the server and as the reference of the ssh rows of tests/Darkraise.Benchmarks/rows.json. Linux only.

    openssh_bench.py build <out>    builds the version tools/remote/compose.yml pins into <out>.d/openssh and copies this
                                    file, executable, to <out>
    <out> serve <dir>               starts sshd on the loopback address and writes <dir>/ssh-connection.json, the input of
                                    both sides; prints {"serverVersion", "address", "cpuset"}
    <out> check <dir>               exit 1 with sshd's last lines when that server has ended
    <out> stop <dir>                ends that server and removes what serve wrote; exit 0 also when there is none
    <out> <operation> --warmup W --passes P --options <json> <dir>/ssh-connection.json
                                    times one side of a row and prints its result, as every native tool of the harness does

Every program runs under timeout(1), so that it ends even when this process is gone, and a process of this file starts at
most MOST_PROGRAMS of them. Exit 1 with the reason on stderr when a program failed, hung or gave something else than it had
to, 2 on bad arguments.
"""
import argparse
import contextlib
import hashlib
import json
import os
import shutil
import signal
import socket
import subprocess
import sys
import tarfile
import tempfile
import time

BASE = "https://cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable"
SHARED_MEMORY = "/dev/shm"
SCRATCH_PREFIX = "darkraise-openssh-"
PAYLOAD_BYTES = 1 << 30
MOST_PROGRAMS = 1000
# Seconds. A side has 300 of run.py, a build 600, the benchmark job 2,700.
PROGRAM_LIMIT = 280
LOGIN_LIMIT = 10
SERVER_LIMIT = 2700
BUILD_LIMITS = {"curl": 60, "configure": 120, "make": 300, "install": 60}
PORT_TRIES = 100
SOCKET_TRIES = 100
TRY_PAUSE = 0.1
STOP_TRIES = 50
KEPT_LINES = 20
# What both sides of every row force where its options name no other.
KEX = "curve25519-sha256"
CIPHER = "aes256-gcm@openssh.com"
HOST_KEY = "ssh-ed25519"
BLOCK = 1 << 20

started = 0


class Failure(Exception):
    """What ends the process with exit 1: a reason, and the last lines of the program that gave it."""

    def __init__(self, message, lines=()):
        super().__init__(message)
        self.lines = list(lines)[-KEPT_LINES:]


# Programs


def start(command, limit, **options):
    """A program in a session of its own under timeout(1)."""
    global started
    started += 1
    if started > MOST_PROGRAMS:
        raise Failure(f"more than {MOST_PROGRAMS} programs")
    # An agent or a prompt program of the caller must not take part.
    environment = {name: value for name, value in os.environ.items() if not name.startswith("SSH_")}
    options = {"stdin": subprocess.DEVNULL, "stdout": subprocess.DEVNULL, **options}
    return subprocess.Popen(
        ["timeout", "-k", "5", str(limit), *command], env=environment, start_new_session=True, bufsize=0, **options
    )


def end(process):
    """Kills what still runs of a program and of those it started."""
    with contextlib.suppress(ProcessLookupError, PermissionError):
        os.killpg(process.pid, signal.SIGKILL)
    process.wait()
    for stream in (process.stdin, process.stdout, process.stderr):
        if stream is not None:
            with contextlib.suppress(OSError):
                stream.close()


def check(command, status, limit, errors):
    """Raises Failure unless the program ended with 0; timeout(1) reports a limit it enforced as 124, or 137 after a KILL."""
    if status == 0:
        return
    name = os.path.basename(command[0])
    reason = f"did not end within {limit} s" if status in (124, 137) else f"exited {status}"
    raise Failure(f"{name} {reason}", errors.decode("utf-8", "replace").splitlines())


def finish(process, command, limit):
    """Reads stderr to its end and takes the status. A wait with a time limit would poll and so add to a timed pass."""
    _, errors = process.communicate()
    check(command, process.returncode, limit, errors or b"")
    return (errors or b"").decode("utf-8", "replace")


def run(command, limit=None, **options):
    """One program from its start to its end; returns what it wrote to stderr."""
    limit = limit or PROGRAM_LIMIT
    process = start(command, limit, stderr=subprocess.PIPE, **options)
    try:
        return finish(process, command, limit)
    finally:
        end(process)


class Dialogue:
    """A program that is written to and read from while it runs, as a context manager that ends it."""

    def __init__(self, command):
        self.command = command

    def __enter__(self):
        self.errors = tempfile.TemporaryFile()
        self.process = start(self.command, PROGRAM_LIMIT, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=self.errors)
        return self

    def __exit__(self, *_):
        end(self.process)
        self.errors.close()

    def send(self, data):
        try:
            self.process.stdin.write(data)
        except BrokenPipeError:
            self.fail()

    def read(self, view):
        """Fills the view."""
        at = 0
        while at < len(view):
            count = self.process.stdout.readinto(view[at:])
            if not count:
                self.fail()
            at += count

    def read_line(self):
        line = bytearray()
        byte = memoryview(bytearray(1))
        while not line.endswith(b"\n"):
            self.read(byte)
            line += byte
        return bytes(line)

    def close(self):
        """Ends the input; the program must then end by itself with status 0 and without another byte. Returns its stderr."""
        self.process.stdin.close()
        rest = self.process.stdout.read(1)
        errors = self.check()
        if rest:
            raise Failure(f"{os.path.basename(self.command[0])} wrote more than it had to")
        return errors

    def fail(self):
        """The program closed its output or its input too early: its own status says why, if it is not 0."""
        self.process.stdin.close()
        self.check()
        raise Failure(f"{os.path.basename(self.command[0])} ended before it had to")

    def check(self):
        self.process.stdout.close()
        status = self.process.wait()
        self.errors.seek(0)
        errors = self.errors.read()
        check(self.command, status, PROGRAM_LIMIT, errors)
        return errors.decode("utf-8", "replace")


# Files


def connection_path(directory):
    return os.path.join(directory, "ssh-connection.json")


def state_path(directory):
    return os.path.join(directory, "ssh-server.json")


def write_private(path, value):
    with open(os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as file:
        json.dump(value, file)


def installed(name):
    """A program of the build this copy of the file belongs to."""
    return os.path.join(f"{os.path.realpath(__file__)}.d", "openssh", "sbin" if name == "sshd" else "bin", name)


def file_digest(paths):
    digest = hashlib.sha256()
    for path in paths:
        with open(path, "rb") as file:
            while block := file.read(BLOCK):
                digest.update(block)
    return digest.hexdigest()


# build


def build(out):
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    with open(os.path.join(root, "tools", "remote", "compose.yml"), encoding="utf-8") as file:
        pin = json.load(file)["services"]["openssh-10.6"]["build"]["args"]
    name = f"openssh-{pin['VERSION']}"
    directory = f"{os.path.realpath(out)}.d"
    os.makedirs(directory)
    archive = os.path.join(directory, f"{name}.tar.gz")
    run(["curl", "-fsSL", "--retry", "3", "-o", archive, f"{BASE}/{name}.tar.gz"], BUILD_LIMITS["curl"])
    actual = file_digest([archive])
    if actual != pin["SHA256"]:
        raise Failure(f"{name}.tar.gz has the SHA-256 {actual}, not the pinned {pin['SHA256']}")
    with tarfile.open(archive) as tar:
        tar.extractall(directory, filter="data")
    source = os.path.join(directory, name)
    # Installed, because sshd starts the helpers of its prefix and sftp the ssh of it; without a folder of its own for
    # privilege separation the install would begin with /var/empty, which takes root.
    prefix, empty = os.path.join(directory, "openssh"), os.path.join(directory, "empty")
    run(["./configure", f"--prefix={prefix}", f"--with-privsep-path={empty}"], BUILD_LIMITS["configure"], cwd=source)
    run(["make", "-j4"], BUILD_LIMITS["make"], cwd=source)
    run(["make", "install-nokeys"], BUILD_LIMITS["install"], cwd=source)
    shutil.copyfile(os.path.abspath(__file__), out)
    os.chmod(out, 0o755)


# serve and stop


def server_cpus(mask):
    """The CPUs of the server: those below the two highest, which the rows use, as far as there are so many."""
    cpus = sorted(mask)
    if len(cpus) < 2:
        return cpus
    return cpus[:-2] if len(cpus) >= 4 else cpus[:-1]


def cpu_list(cpus):
    """The CPUs as taskset takes them, neighbours joined: 0-1,3."""
    ranges = []
    for cpu in cpus:
        if ranges and cpu == ranges[-1][1] + 1:
            ranges[-1][1] = cpu
        else:
            ranges.append([cpu, cpu])
    return ",".join(str(first) if first == last else f"{first}-{last}" for first, last in ranges)


def start_time(pid):
    """Field 22 of /proc/<pid>/stat, which tells a process from a later one with its id; None when it has ended."""
    try:
        with open(f"/proc/{pid}/stat", encoding="utf-8", errors="replace") as file:
            # The second field is the program's name in parentheses and may hold anything.
            fields = file.read().rpartition(")")[2].split()
    except OSError:
        return None
    return None if fields[0] in "ZX" else fields[19]


def free_port():
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        return probe.getsockname()[1]


def write_payload(path):
    digest = hashlib.sha256()
    with open(path, "wb") as file:
        left = PAYLOAD_BYTES
        while left > 0:
            block = os.urandom(min(left, BLOCK))
            file.write(block)
            digest.update(block)
            left -= len(block)
    return digest.hexdigest()


def write_text(path, text):
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write(text)


def last_lines(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as file:
            return file.read().splitlines()[-KEPT_LINES:]
    except FileNotFoundError:
        return []


def serve(directory):
    # The module that names the user exists on Unix alone; imported here, the rest of the file loads anywhere.
    import pwd

    version = run([installed("ssh"), "-V"], LOGIN_LIMIT).partition("\n")[0].strip()
    if not version:
        raise Failure("ssh -V printed nothing")
    scratch = tempfile.mkdtemp(prefix=SCRATCH_PREFIX, dir=SHARED_MEMORY)
    log = os.path.join(scratch, "log")
    # First of all, so that stop finds the folder and the server however this process ends.
    state = {"scratch": scratch}
    write_private(state_path(directory), state)
    try:
        host_key, key = os.path.join(scratch, "host_key"), os.path.join(scratch, "user_key")
        for path in (host_key, key):
            run([installed("ssh-keygen"), "-q", "-t", "ed25519", "-N", "", "-f", path], LOGIN_LIMIT)
        authorized, known, payload = (os.path.join(scratch, name) for name in ("authorized_keys", "known_hosts", "payload"))
        shutil.copyfile(f"{key}.pub", authorized)
        port = free_port()
        with open(f"{host_key}.pub", encoding="utf-8") as file:
            write_text(known, f"[127.0.0.1]:{port} {' '.join(file.read().split()[:2])}\n")
        connection = {
            "host": "127.0.0.1",
            "port": port,
            "user": pwd.getpwuid(os.getuid()).pw_name,
            "keyFile": key,
            "knownHosts": known,
            "payload": payload,
            "payloadSha256": write_payload(payload),
            "scratch": scratch,
            "library": version,
        }
        cpuset = cpu_list(server_cpus(os.sched_getaffinity(0)))
        start_server(directory, state, scratch, port, host_key, authorized, cpuset, log)
        run(ssh_command(connection, "true"), LOGIN_LIMIT)
        write_private(connection_path(directory), connection)
    except BaseException as error:
        lines = last_lines(log)
        stop(directory)
        if isinstance(error, Failure):
            raise Failure(str(error), [*lines, *error.lines]) from None
        raise
    print(json.dumps({"serverVersion": version, "address": f"127.0.0.1:{port}", "cpuset": cpuset}))


def start_server(directory, state, scratch, port, host_key, authorized, cpuset, log):
    config = os.path.join(scratch, "sshd_config")
    write_text(config, "\n".join([
        f"Port {port}",
        "ListenAddress 127.0.0.1",
        f"HostKey {host_key}",
        f"AuthorizedKeysFile {authorized}",
        "PidFile none",
        # Everyone may write to the folder above the key's.
        "StrictModes no",
        "PasswordAuthentication no",
        "KbdInteractiveAuthentication no",
        "PerSourcePenalties no",
        "MaxStartups 100",
        "MaxSessions 128",
        "Subsystem sftp internal-sftp",
        "",
    ]))
    with open(log, "wb") as output:
        command = ["taskset", "-c", cpuset, installed("sshd"), "-D", "-e", "-f", config]
        server = start(command, SERVER_LIMIT, stdout=output, stderr=output)
    state.update(pid=server.pid, startTime=start_time(server.pid))
    write_private(state_path(directory), state)
    for _ in range(PORT_TRIES):
        if server.poll() is not None:
            raise Failure(f"sshd exited {server.returncode}")
        with contextlib.suppress(OSError), socket.create_connection(("127.0.0.1", port), 1):
            return
        time.sleep(TRY_PAUSE)
    raise Failure(f"sshd did not listen on port {port}")


def look(directory):
    with open(state_path(directory), encoding="utf-8") as file:
        state = json.load(file)
    if start_time(state["pid"]) != state["startTime"]:
        raise Failure("sshd has ended", last_lines(os.path.join(state["scratch"], "log")))


def stop(directory):
    try:
        with open(state_path(directory), encoding="utf-8") as file:
            state = json.load(file)
    except FileNotFoundError:
        return
    pid, begun = state.get("pid"), state.get("startTime")
    if pid is not None and begun is not None:
        for number, tries in ((signal.SIGTERM, STOP_TRIES), (signal.SIGKILL, STOP_TRIES)):
            for attempt in range(tries):
                if start_time(pid) != begun:
                    break
                if attempt == 0:
                    with contextlib.suppress(ProcessLookupError):
                        os.killpg(pid, number)
                time.sleep(TRY_PAUSE)
    shutil.rmtree(state["scratch"], ignore_errors=True)
    for path in (connection_path(directory), state_path(directory)):
        with contextlib.suppress(FileNotFoundError):
            os.remove(path)


# The operations


def forced_options(kex, cipher):
    return [
        "-F", "none",
        "-o", "BatchMode=yes",
        "-o", "IdentitiesOnly=yes",
        "-o", "GlobalKnownHostsFile=/dev/null",
        "-o", "StrictHostKeyChecking=yes",
        "-o", "PreferredAuthentications=publickey",
        "-o", f"HostKeyAlgorithms={HOST_KEY}",
        "-o", f"KexAlgorithms={kex}",
        "-o", f"Ciphers={cipher}",
        "-o", "WarnWeakCrypto=no",
    ]


def client_options(connection, kex=KEX, cipher=CIPHER):
    files = ["-i", connection["keyFile"], "-o", f"UserKnownHostsFile={connection['knownHosts']}"]
    return [*forced_options(kex, cipher), *files]


def ssh_command(connection, command=None, extra=(), quiet=True, **algorithms):
    target = f"{connection['user']}@{connection['host']}"
    level = ["-o", "LogLevel=ERROR"] if quiet else ["-v"]
    options = [*client_options(connection, **algorithms), *level, "-p", str(connection["port"]), *extra]
    return [installed("ssh"), *options, target, *([command] if command is not None else [])]


def count(options, name):
    value = options.get(name)
    if type(value) is not int or value < 1:
        raise Failure(f"option {name} must be a positive integer")
    return value


def timed(warmup, passes, work, prepare=None):
    """The milliseconds of each pass behind the warm-up ones; prepare runs before a pass, outside its time."""
    times = []
    for number in range(warmup + passes):
        if prepare is not None:
            prepare(number)
        begun = time.perf_counter_ns()
        work(number)
        times.append((time.perf_counter_ns() - begun) / 1e6)
    return times[warmup:]


def children_seconds():
    """The CPU time of every program that has ended and been waited for, with what those had started themselves."""
    # The module exists on Unix alone; imported here, the rest of the file loads anywhere.
    import resource

    usage = resource.getrusage(resource.RUSAGE_CHILDREN)
    return usage.ru_utime + usage.ru_stime


def measured(times, digest, settings, cpu_seconds, bytes_per_pass=None):
    """What an operation found. The CPU time is that of a pass, of all passes alike: a program that serves them all has only
    ended behind the last one, so its login and the warm-up are in it."""
    return {
        "passesMs": times,
        "checksum": digest[:16],
        "settings": " ".join(settings),
        "cpuSecondsPerPass": cpu_seconds,
        "bytesPerPass": bytes_per_pass,
    }


def named(log, key):
    """The first word behind a key of ssh's debug log: the algorithm the connection negotiated."""
    for line in log.splitlines():
        words = line.partition(key)[2].split()
        if words:
            return words[0]
    raise Failure(f"ssh -v printed no {key.strip()}", log.splitlines())


def connect(connection, options, warmup, passes):
    connections, kex = count(options, "connections"), options.get("kex", KEX)
    command = ssh_command(connection, "true", kex=kex)

    def one_pass(_):
        for _ in range(connections):
            run(command)

    before = children_seconds()
    times = timed(warmup, passes, one_pass)
    cpu = (children_seconds() - before) / (warmup + passes)
    log = run(ssh_command(connection, "true", quiet=False, kex=kex))
    keys = ("kex: algorithm: ", "kex: host key algorithm: ", "kex: server->client cipher: ", "kex: client->server cipher: ")
    names = "".join(f"{named(log, key)}\n" for key in keys)
    return measured(times, hashlib.sha256(names.encode()).hexdigest(), forced_options(kex, CIPHER), cpu)


def output_path(connection, name):
    return os.path.join(connection["scratch"], f"native-{name}")


def remove_outputs(connection):
    """What the passes of this side wrote; two sides in five rounds would fill the memory."""
    for name in os.listdir(connection["scratch"]):
        if name.startswith("native-"):
            with contextlib.suppress(FileNotFoundError):
                os.remove(os.path.join(connection["scratch"], name))


def transfer(connection, options, warmup, passes, upload):
    cipher = options.get("cipher", CIPHER)
    target = f"{connection['user']}@{connection['host']}"
    options = [*client_options(connection, cipher=cipher), "-o", "LogLevel=ERROR", "-P", str(connection["port"])]
    common = [installed("sftp"), "-q", *options]
    commands = {}

    def prepare(number):
        remove_outputs(connection)
        arrived = output_path(connection, str(number))
        if upload:
            batch = output_path(connection, "batch")
            write_text(batch, f"put {connection['payload']} {arrived}\n")
            commands[number] = [*common, "-b", batch, target]
        else:
            commands[number] = [*common, f"{target}:{connection['payload']}", arrived]

    before = children_seconds()
    times = timed(warmup, passes, lambda number: run(commands[number]), prepare)
    cpu = (children_seconds() - before) / (warmup + passes)
    digest = file_digest([output_path(connection, str(warmup + passes - 1))])
    if digest != connection["payloadSha256"]:
        raise Failure("the file that arrived is not the payload")
    return measured(times, digest, forced_options(KEX, cipher), cpu, os.path.getsize(connection["payload"]))


def sftp_download(connection, options, warmup, passes):
    return transfer(connection, options, warmup, passes, upload=False)


def sftp_upload(connection, options, warmup, passes):
    return transfer(connection, options, warmup, passes, upload=True)


def keystroke(connection, options, warmup, passes):
    round_trips = count(options, "roundTrips")
    # Without the option the client sends a terminal's keystrokes on a clock of 20 ms, and the row would time the clock.
    extra = ["-tt", "-o", "ObscureKeystrokeTiming=no"]
    # A canonical line ends at 4,096 bytes and a terminal passes no end of input on: hence -icanon and a command that ends
    # by itself behind the last byte.
    total = (warmup + passes) * round_trips
    command = ssh_command(connection, f"stty -icanon; echo ready; exec head -c {total} >/dev/null", extra)
    sent = [bytes([ord("a") + number % 26]) for number in range(round_trips)]
    echoed = bytearray(round_trips)

    before = children_seconds()
    with Dialogue(command) as terminal:
        if terminal.read_line().strip() != b"ready":
            raise Failure("the terminal's first line is not ready")

        def one_pass(_):
            echo = memoryview(echoed)
            for number, byte in enumerate(sent):
                terminal.send(byte)
                terminal.read(echo[number:number + 1])
                if echo[number] != byte[0]:
                    raise Failure(f"byte {number} came back as another one")

        times = timed(warmup, passes, one_pass)
        terminal.close()
    cpu = (children_seconds() - before) / (warmup + passes)
    return measured(times, hashlib.sha256(echoed).hexdigest(), [*extra, *forced_options(KEX, CIPHER)], cpu)


def channels(connection, options, warmup, passes):
    width, size = count(options, "channels"), count(options, "bytes")
    control = output_path(connection, "master")
    command = ssh_command(connection, f"head -c {size} {connection['payload']}", ["-S", control])

    def paths(number):
        return [output_path(connection, f"{number}-{channel}") for channel in range(width)]

    def one_pass(number):
        running = []
        try:
            for path in paths(number):
                with open(path, "wb") as output:
                    running.append(start(command, PROGRAM_LIMIT, stdout=output, stderr=subprocess.PIPE))
            for process in running:
                finish(process, command, PROGRAM_LIMIT)
        finally:
            for process in running:
                end(process)

    def prepare(number):
        for path in paths(number - 1):
            with contextlib.suppress(FileNotFoundError):
                os.remove(path)

    before = children_seconds()
    master = start(ssh_command(connection, extra=["-M", "-N", "-S", control]), PROGRAM_LIMIT, stderr=subprocess.PIPE)
    try:
        for _ in range(SOCKET_TRIES):
            if os.path.exists(control) or master.poll() is not None:
                break
            time.sleep(TRY_PAUSE)
        if not os.path.exists(control):
            end_master(master)
            raise Failure("the master connection made no socket", master.stderr.read().decode("utf-8", "replace").splitlines())
        times = timed(warmup, passes, one_pass, prepare)
    finally:
        end_master(master)
        end(master)
    cpu = (children_seconds() - before) / (warmup + passes)
    last = paths(warmup + passes - 1)
    if any(os.path.getsize(path) != size for path in last):
        raise Failure(f"a command gave other than {size} bytes")
    return measured(times, file_digest(last), forced_options(KEX, CIPHER), cpu, width * size)


def end_master(master):
    """Asks the master to end; its own status does not count."""
    with contextlib.suppress(ProcessLookupError):
        os.killpg(master.pid, signal.SIGTERM)
    with contextlib.suppress(subprocess.TimeoutExpired):
        master.wait(5)


def rekey(connection, options, warmup, passes):
    turns, size, kex = count(options, "turns"), count(options, "turnBytes"), options.get("kex", KEX)
    extra = ["-o", "RekeyLimit=1M"]
    loop = f"while read -r _; do head -c {size} {connection['payload']}; done"
    arrived = bytearray(size)

    def take_turns(source):
        for _ in range(turns):
            source.send(b"\n")
            source.read(memoryview(arrived))

    before = children_seconds()
    with Dialogue(ssh_command(connection, loop, extra, kex=kex)) as source:
        times = timed(warmup, passes, lambda _: take_turns(source))
        source.close()
    cpu = (children_seconds() - before) / (warmup + passes)

    # One pass more, untimed and on a connection of its own, for ssh says there what it does: else a row whose keys stay the
    # same would time plain data and nobody would see it.
    with Dialogue(ssh_command(connection, loop, extra, quiet=False, kex=kex)) as source:
        take_turns(source)
        counted = later_exchanges(source.close())
    if counted < turns:
        raise Failure(f"{counted} key exchanges in a pass of {turns} turns")
    settings = [*extra, *forced_options(kex, CIPHER)]
    return measured(times, hashlib.sha256(arrived).hexdigest(), settings, cpu, turns * size)


def later_exchanges(log):
    """How often ssh -v tells of new keys behind the first ones, which every connection begins with."""
    return sum("SSH2_MSG_NEWKEYS received" in line for line in log.splitlines()) - 1


OPERATIONS = {
    "connect": connect,
    "sftp-download": sftp_download,
    "sftp-upload": sftp_upload,
    "keystroke": keystroke,
    "channels": channels,
    "rekey": rekey,
}


def operate(name, args):
    with open(args.connection, encoding="utf-8") as file:
        connection = json.load(file)
    try:
        result = OPERATIONS[name](connection, args.options, args.warmup, args.passes)
    finally:
        remove_outputs(connection)
    print(json.dumps({"row": f"openssh.{name}", "side": "native", "library": connection["library"], **result}))


def number_from(least):
    def number(text):
        value = int(text)
        if value < least:
            raise ValueError(text)
        return value

    return number


def options_object(text):
    value = json.loads(text)
    if not isinstance(value, dict):
        raise ValueError(text)
    return value


def main(argv):
    parser = argparse.ArgumentParser(description="OpenSSH as the server and as the reference of the ssh benchmark rows.")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("build").add_argument("out")
    commands.add_parser("serve").add_argument("directory")
    commands.add_parser("check").add_argument("directory")
    commands.add_parser("stop").add_argument("directory")
    for name in OPERATIONS:
        operation = commands.add_parser(name)
        operation.add_argument("--warmup", type=number_from(0), required=True)
        operation.add_argument("--passes", type=number_from(1), required=True)
        operation.add_argument("--options", type=options_object, required=True)
        operation.add_argument("connection")
    args = parser.parse_args(argv)
    try:
        if args.command == "build":
            build(args.out)
        elif args.command == "serve":
            serve(args.directory)
        elif args.command == "check":
            look(args.directory)
        elif args.command == "stop":
            stop(args.directory)
        else:
            operate(args.command, args)
    except Failure as failure:
        for line in failure.lines:
            print(line, file=sys.stderr)
        print(f"openssh_bench: {failure}", file=sys.stderr)
        return 1
    except OSError as error:
        print(f"openssh_bench: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    # SystemExit runs every finally on its way out, so that the programs end with this process.
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(128 + signal.SIGTERM))
    sys.exit(main(sys.argv[1:]))
