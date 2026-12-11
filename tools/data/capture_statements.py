#!/usr/bin/env python3
"""Writes the distinct statement texts a PostgreSQL server logged, with the random scope names replaced by <scope>.

The server logs every statement once `log_statement = 'all'` is set:
    docker exec <container> psql -U postgres -c "ALTER SYSTEM SET log_statement = 'all'" -c "SELECT pg_reload_conf()"
Two captures taken before and after a change compare the SQL the change sends.
"""

import argparse
import re
import subprocess
import sys

STATEMENT = re.compile(r"\bLOG:\s+(?:statement|execute [^:]+):\s(.*)$")
SCOPE = re.compile(r"\b(?:s|drt|darkraise_test)_[0-9a-f]+\b")


def statements(log_text):
    """The texts of the log's statement and execute lines, each continuation line joined with one space."""
    found = []
    current = None
    for line in log_text.splitlines():
        if current is not None and line.startswith("\t"):
            current.append(line.strip())
            continue
        if current is not None:
            found.append(" ".join(part for part in current if part))
            current = None
        match = STATEMENT.search(line)
        if match:
            current = [match.group(1).strip()]
    if current is not None:
        found.append(" ".join(part for part in current if part))
    return sorted({SCOPE.sub("<scope>", text) for text in found})


def read_container_log(container):
    result = subprocess.run(
        ["docker", "logs", container],
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        check=True,
        timeout=300,
    )
    return result.stdout.decode("utf-8", errors="replace")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--container", help="the PostgreSQL container whose docker log is read")
    source.add_argument("--log", help="a saved server log to read instead")
    parser.add_argument("--out", required=True, help="the file the sorted distinct statements are written to")
    arguments = parser.parse_args(argv)

    if arguments.log:
        with open(arguments.log, encoding="utf-8", errors="replace") as handle:
            text = handle.read()
    else:
        text = read_container_log(arguments.container)
    lines = statements(text)
    if not lines:
        print(
            "no statement in the log: set log_statement to 'all' first (ALTER SYSTEM SET log_statement = 'all'; "
            "SELECT pg_reload_conf()) and check the container",
            file=sys.stderr,
        )
        return 1
    with open(arguments.out, "w", encoding="utf-8", newline="\n") as handle:
        handle.writelines(line + "\n" for line in lines)
    print(f"{len(lines)} statements written to {arguments.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
