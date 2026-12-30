#!/usr/bin/env python3
"""Starts the Remote module's Windows sample, published natively, and checks what it does without a server. Windows only.

    windows_sample.py --sample BINARY

What needs a server, a device, Pageant or stored passwords is held by the tests of the half (tests/Darkraise.Win32UI.Tests/Remote):
nothing here reads or writes the Credential Manager or the user's own ssh_config and known_hosts files. Each start has its own time limit.

Exit codes: 0 every check passed, 1 one failed, 2 wrong arguments.
"""

import argparse
import os
import re
import socket
import subprocess
import sys
import tempfile

# Seconds for each start. The sample gives a connect 30 of its own, and one to a closed port ends within three.
LIMIT = 30
NO_PORT = "COM254"


def start(sample, *arguments):
    """The exit code, the output and the error output of one start, whose input is redirected and empty."""
    try:
        run = subprocess.run(
            [sample, *arguments], stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=LIMIT
        )
    except subprocess.TimeoutExpired:
        return None, "", f"it did not end within {LIMIT} s"
    return run.returncode, run.stdout, run.stderr


def usage(sample):
    code, output, error = start(sample, "secret-x")
    return code == 2 and not output and "usage: " in error and "serial [<port>]" in error and "secret-x" not in error, (code, output, error)


def serial_list(sample):
    code, output, error = start(sample, "serial")
    names = output.splitlines()
    right = all(re.fullmatch(r"[\w#-]{1,64}", name) for name in names) and bool(names) != ("no serial port" in error)
    print(f"serial ports: {', '.join(names) or 'none'}")
    return code == 0 and right, (code, output, error)


def serial_redirected(sample):
    code, output, error = start(sample, "serial", NO_PORT)
    return code == 255 and not output and "nobody could end a session" in error, (code, output, error)


def connect_refused(sample):
    with tempfile.TemporaryDirectory(prefix="darkraise-remote-windows-sample-") as folder, socket.socket() as closed:
        # Bound and not listening: nobody else gets the port, and every connect to it is refused.
        closed.bind(("127.0.0.1", 0))
        config = os.path.join(folder, "config")
        with open(config, "w", encoding="utf-8") as handle:
            handle.write("Host closed\n  HostName 127.0.0.1\n  User nobody\n  IdentityAgent none\n  IdentityFile none\n")
        port = str(closed.getsockname()[1])
        hosts = os.path.join(folder, "known_hosts")
        code, output, error = start(sample, "connect", "closed", "--port", port, "--config", config, "--known-hosts", hosts)
        right = code == 255 and not output and f"127.0.0.1:{port}" in error and "   at " not in error
        return right and not os.path.exists(hosts), (code, output, error)


CHECKS = {"usage": usage, "serial-list": serial_list, "serial-redirected": serial_redirected, "connect-refused": connect_refused}


def main():
    parser = argparse.ArgumentParser(description="Starts the native Windows sample and checks what it does without a server.")
    parser.add_argument("--sample", required=True, metavar="BINARY", help="the published darkraise-remote-windows-sample.exe")
    arguments = parser.parse_args()
    if not os.path.isfile(arguments.sample):
        print(f"{arguments.sample} is not there", file=sys.stderr)
        return 2
    failed = 0
    for name, check in CHECKS.items():
        passed, (code, output, error) = check(os.path.abspath(arguments.sample))
        print(f"{'ok' if passed else 'FAIL'} {name}")
        if not passed:
            failed += 1
            print(f"  exit code {code}\n  output: {output!r}\n  error output: {error!r}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
