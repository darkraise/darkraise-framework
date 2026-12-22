#!/usr/bin/env python3
"""Writes the distinct statement texts a PostgreSQL or MySQL server logged, the random scope names replaced by <scope>.

PostgreSQL logs every statement once `log_statement = 'all'` is set:
    docker exec <container> psql -U postgres -c "ALTER SYSTEM SET log_statement = 'all'" -c "SELECT pg_reload_conf()"
MySQL writes its general log to a file (--server mysql reads GENERAL_LOG in the container):
    docker exec <container> mysql -uroot -p<password> -e "SET GLOBAL general_log_file = '/tmp/general.log'; SET GLOBAL general_log = ON"
Two captures taken before and after a change compare the SQL the change sends.
"""

import argparse
import re
import subprocess
import sys

STATEMENT = re.compile(r"\bLOG:\s+(?:statement|execute [^:]+):\s(.*)$")
# The general log's Execute lines hold the parameter values, so the text is taken from the Prepare line.
MYSQL_LINE = re.compile(r"^\d{4}-\d\d-\d\dT\S+\s+\d+ (\w+(?: \w+)*)\t?(.*)$")
MYSQL_TEXTS = ("Prepare", "Query")
GENERAL_LOG = "/tmp/general.log"
SCOPE = re.compile(r"\b(?:s|drt|darkraise_test)_[0-9a-f]+\b")
# A server session a test watches or kills.
SESSION = re.compile(r"(?<=\bpid = )\d+|(?<=\bID = )\d+|(?<=\bKILL )\d+|(?<=\bKILL QUERY )\d+|\d+(?= = ANY\(pg_blocking_pids)")
# The random part of any other name a test makes up.
RANDOM = re.compile(r"[0-9a-f]{12,}")


def normalised(texts):
    return sorted({SESSION.sub("<session>", RANDOM.sub("<random>", SCOPE.sub("<scope>", text))) for text in texts})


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
    return normalised(found)


def mysql_statements(log_text):
    """The texts of the general log's Prepare and Query lines; a line that starts no entry continues the one before."""
    found = []
    current = None
    for line in log_text.splitlines():
        match = MYSQL_LINE.match(line)
        if match is None:
            if current is not None:
                current.append(line.strip())
            continue
        current = None
        if match.group(1) in MYSQL_TEXTS:
            current = [match.group(2).strip()]
            found.append(current)
    return normalised(" ".join(part for part in parts if part) for parts in found)


def read_container_log(container, server):
    command = ["docker", "logs", container] if server == "postgres" else ["docker", "exec", container, "cat", GENERAL_LOG]
    result = subprocess.run(
        command,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        check=True,
        timeout=300,
    )
    return result.stdout.decode("utf-8", errors="replace")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--container", help="the container whose log is read")
    source.add_argument("--log", help="a saved server log to read instead")
    parser.add_argument("--server", choices=["postgres", "mysql"], default="postgres", help="the server that wrote the log")
    parser.add_argument("--out", required=True, help="the file the sorted distinct statements are written to")
    arguments = parser.parse_args(argv)

    if arguments.log:
        with open(arguments.log, encoding="utf-8", errors="replace") as handle:
            text = handle.read()
    else:
        text = read_container_log(arguments.container, arguments.server)
    lines = statements(text) if arguments.server == "postgres" else mysql_statements(text)
    if not lines:
        setting = (
            "set log_statement to 'all' first (ALTER SYSTEM SET log_statement = 'all'; SELECT pg_reload_conf())"
            if arguments.server == "postgres"
            else f"turn the general log on first (SET GLOBAL general_log_file = '{GENERAL_LOG}'; SET GLOBAL general_log = ON)"
        )
        print(f"no statement in the log: {setting} and check the container", file=sys.stderr)
        return 1
    with open(arguments.out, "w", encoding="utf-8", newline="\n") as handle:
        handle.writelines(line + "\n" for line in lines)
    print(f"{len(lines)} statements written to {arguments.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
