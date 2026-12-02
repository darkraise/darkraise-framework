#!/usr/bin/env python3
"""The database servers the data tests run against.

The servers are the services of compose.yml, the file beside this script. It is
JSON, which Docker Compose reads as YAML and this script reads with json.load.

Every image is pinned by digest. To refresh one, take the `digest` field of

    docker buildx imagetools inspect <name>:<tag> --format '{{json .Manifest}}'

and write the image as <name>:<tag>@<digest>.
"""

import argparse
import hashlib
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time

COMPOSE_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "compose.yml")
REPOSITORY_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_SERVERS_FILE = os.path.join(REPOSITORY_ROOT, "artifacts", "data-servers.json")
LABELS = ("darkraise.provider", "darkraise.version", "darkraise.port")
PROVIDERS = ("postgres", "mysql", "sqlserver")
TMPFS_DATA_PROVIDERS = ("postgres", "mysql")
PINNED_IMAGE = re.compile(r"^[^@\s]+:[^@\s]+@sha256:[0-9a-f]{64}$")
MEMORY_LIMIT = re.compile(r"^\d+[mg]$")
DURATION = re.compile(r"^(\d+)([sm])$")
MINIMUM_START_PERIOD_SECONDS = 180
PROJECT_NAME = re.compile(r"^[a-z0-9][a-z0-9_-]*$")
CREDENTIALS = {
    "postgres": ("POSTGRES_USER", "POSTGRES_PASSWORD", "POSTGRES_DB"),
    "mysql": ("MYSQL_USER", "MYSQL_PASSWORD", "MYSQL_DATABASE"),
    "sqlserver": ("DARKRAISE_USER", "DARKRAISE_PASSWORD", "DARKRAISE_DATABASE"),
}
SQLSERVER_MAJOR_VERSIONS = {"2022": 16, "2019": 15}
SQLCMD = "/opt/mssql-tools18/bin/sqlcmd"
HEADROOM_MEGABYTES = 512
COMMAND_SECONDS = 60
DOWN_SECONDS = 180
CONNECT_SECONDS = 5
POSTGRES_FILES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "postgres")
CERTIFICATE_FILES = ("ca.crt", "server.crt", "server.key")
CERTIFICATE_DAYS = "30"
OPENSSL_SECONDS = 60
# The roles darkraise-roles.sql creates; each postgres entry of the servers file announces them.
ROLES = {
    "scram": {"user": "darkraise_scram", "password": "Darkraise_scram_1"},
    "password": {"user": "darkraise_password", "password": "Darkraise_password_1"},
    "md5": {"user": "darkraise_md5", "password": "Darkraise_md5_1"},
    "scram_nfkc": {"user": "darkraise_scram_nfkc", "password": "P\u00e4ssw\u00f6rt_1"},
}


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


class Failure(Exception):
    """A failure of `up`: the error line and, once servers were started, the service to describe."""

    def __init__(self, message, service=None):
        super().__init__(message)
        self.service = service


def default_project(environ, root):
    if environ.get("GITHUB_ACTIONS") == "true":
        if environ.get("COMPOSE_PROJECT_NAME"):
            return environ["COMPOSE_PROJECT_NAME"]
        name = "darkraise-data-{}-{}-{}".format(
            environ.get("GITHUB_RUN_ID", ""), environ.get("GITHUB_RUN_ATTEMPT", ""), environ.get("GITHUB_JOB", "")
        )
        return re.sub(r"[^a-z0-9_-]", "-", name.lower())
    digest = hashlib.sha256(os.path.realpath(root).encode("utf-8")).hexdigest()
    return f"darkraise-data-{digest[:8]}"


def version_matches(provider, label, reported):
    leading_digits = re.match(r"\d*", reported).group()
    if provider == "postgres":
        return leading_digits == label
    if provider == "mysql":
        return reported.startswith(f"{label}.")
    return leading_digits == str(SQLSERVER_MAJOR_VERSIONS.get(label))


def _run(command, seconds, **options):
    # Docker runs Compose as a child process in a session of its own, so a timeout or an interrupt has to kill the group.
    process = subprocess.Popen(command, start_new_session=True, **options)
    try:
        stdout, stderr = process.communicate(timeout=seconds)
    except BaseException:
        try:
            os.killpg(process.pid, signal.SIGKILL)
        except (AttributeError, OSError):
            process.kill()
        process.communicate()
        raise
    return subprocess.CompletedProcess(command, process.returncode, stdout, stderr)


def _compose(project, *args):
    return ["docker", "compose", "-p", project, "-f", COMPOSE_FILE, *args]


def _capture(command, seconds=COMMAND_SECONDS):
    """The command's exit code, stdout and stderr; a command that outlives its time counts as failed."""
    try:
        result = _run(command, seconds, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    except subprocess.TimeoutExpired:
        return 1, "", f"no answer within {seconds} s\n"
    return result.returncode, result.stdout, result.stderr


def pull_images(project, services, bound_seconds=600):
    try:
        result = _run(_compose(project, "pull", "--policy", "missing", *services), bound_seconds, stdout=2)
    except subprocess.TimeoutExpired:
        return f"servers: image pull timed out after {bound_seconds} s"
    return None if result.returncode == 0 else "servers: image pull failed"


def _running_services(project):
    code, output, errors = _capture(_compose(project, "ps", "--services", "--status", "running"))
    if code != 0:
        raise Failure(f"docker compose cannot list the services of {project}: {errors.strip()}")
    return output.split()


def _megabytes(limit):
    return int(limit[:-1]) * (1024 if limit.endswith("g") else 1)


def _available_megabytes(path):
    """MemAvailable of the meminfo file in MB, or None when the file does not say."""
    try:
        with open(path, encoding="utf-8") as f:
            for line in f:
                if line.startswith("MemAvailable:"):
                    return int(line.split()[1]) // 1024
    except OSError:
        pass
    return None


def _check_memory(services, selected, running):
    starting = [service_id for service_id in selected if service_id not in running]
    needed = sum(_megabytes(services[service_id]["mem_limit"]) for service_id in starting)
    needed += HEADROOM_MEGABYTES if starting else 0
    path = os.environ.get("DARKRAISE_DATA_MEMINFO") or "/proc/meminfo"
    available = _available_megabytes(path)
    if available is None:
        print(f"memory check skipped: {path} not found", flush=True)
        return
    print(f"host {socket.gethostname()}: {available} MB available, {needed} MB needed", flush=True)
    if available < needed:
        raise Failure(f"not enough memory: {available} MB available, {needed} MB needed")


def _credentials(service):
    user, password, database = CREDENTIALS[service["labels"]["darkraise.provider"]]
    environment = service["environment"]
    return environment[user], environment[password], environment[database]


def _sqlserver_setup(service):
    user, password, database = _credentials(service)
    in_database = (
        f"if not exists (select 1 from sys.database_principals where name = N'{user}') "
        f"begin create user [{user}] for login [{user}]; alter role db_owner add member [{user}]; end"
    )
    # `use` is resolved when the batch is compiled, before the database exists, so it runs in a batch of its own.
    return (
        f"if not exists (select 1 from sys.databases where name = N'{database}') create database [{database}]; "
        f"if not exists (select 1 from sys.server_principals where name = N'{user}') "
        f"create login [{user}] with password = N'{password}', check_policy = off, default_database = [{database}]; "
        "exec(N'use [{}]; {}');".format(database, in_database.replace("'", "''"))
    )


def _version_query(service):
    user, password, database = _credentials(service)
    provider = service["labels"]["darkraise.provider"]
    if provider == "postgres":
        return ["psql", "-h", "127.0.0.1", "-U", user, "-d", database, "-Atc", "show server_version"]
    if provider == "mysql":
        return ["mysql", "-h", "127.0.0.1", "--protocol=TCP", f"-u{user}", f"-p{password}", database, "-N", "-e", "select version()"]
    query = "set nocount on; select serverproperty('ProductMajorVersion')"
    return [SQLCMD, "-S", "127.0.0.1", "-U", user, "-P", password, "-d", database, "-C", "-b", "-h", "-1", "-W", "-Q", query]


def _start(project, service_id, service, deadline, timeout):
    started = time.monotonic()
    left = max(1, int(deadline - started))
    try:
        result = _run(_compose(project, "up", "-d", "--wait", "--wait-timeout", str(left), service_id), left + COMMAND_SECONDS, stdout=2)
        healthy = result.returncode == 0
    except subprocess.TimeoutExpired:
        healthy = False
    if not healthy:
        raise Failure(f"{service_id} is not healthy after {timeout} s", service_id)
    if service["labels"]["darkraise.provider"] == "sqlserver":
        password = service["environment"]["MSSQL_SA_PASSWORD"]
        setup = [SQLCMD, "-S", "127.0.0.1", "-U", "sa", "-P", password, "-C", "-b", "-Q", _sqlserver_setup(service)]
        code, output, errors = _capture(_compose(project, "exec", "-T", service_id, *setup))
        if code != 0:
            print(output + errors, file=sys.stderr, end="")
            raise Failure(f"{service_id}: setup failed", service_id)
    return time.monotonic() - started


def _reported_version(project, service_id, service):
    labels = service["labels"]
    code, output, errors = _capture(_compose(project, "exec", "-T", service_id, *_version_query(service)))
    reported = output.strip() if code == 0 else ""
    if not version_matches(labels["darkraise.provider"], labels["darkraise.version"], reported):
        if code != 0:
            print(output + errors, file=sys.stderr, end="")
        raise Failure(f"{service_id} reports version {reported or 'unknown'}, expected {labels['darkraise.version']}", service_id)
    return reported


def _host_port(project, service_id, service):
    code, output, errors = _capture(_compose(project, "port", service_id, service["labels"]["darkraise.port"]))
    match = re.match(r"^127\.0\.0\.1:(\d+)$", output.strip())
    if code != 0 or not match:
        raise Failure(f"{service_id} publishes no port on 127.0.0.1: {(output + errors).strip()}", service_id)
    port = int(match.group(1))
    try:
        socket.create_connection(("127.0.0.1", port), timeout=CONNECT_SECONDS).close()
    except OSError:
        raise Failure(f"{service_id} refuses a connection from the host on 127.0.0.1:{port}", service_id) from None
    return port


def _describe(project, service_id):
    """Prints what a failed service left behind: its last log lines, its state and its last health probe."""
    _, output, errors = _capture(_compose(project, "logs", "--tail", "40", service_id))
    print(output + errors, file=sys.stderr, end="")
    _, output, _ = _capture(_compose(project, "ps", "-a", "-q", service_id))
    containers = output.split()
    if not containers:
        print("state: no container", file=sys.stderr)
        return
    code, output, _ = _capture(["docker", "inspect", containers[0]])
    try:
        state = json.loads(output)[0]["State"]
    except (ValueError, LookupError, TypeError):
        print(f"state: unknown (docker inspect exit {code})", file=sys.stderr)
        return
    oom_killed = str(bool(state.get("OOMKilled"))).lower()
    print(f"state: Status={state.get('Status')} ExitCode={state.get('ExitCode')} OOMKilled={oom_killed}", file=sys.stderr)
    probes = (state.get("Health") or {}).get("Log") or []
    if probes:
        print(f"last health probe: exit {probes[-1].get('ExitCode')}: {str(probes[-1].get('Output', '')).strip()}", file=sys.stderr)
    else:
        print("last health probe: none", file=sys.stderr)


def certificate_directory(out):
    return out + ".certs"


def _openssl(*args):
    code, output, errors = _capture(["openssl", *args], OPENSSL_SECONDS)
    if code != 0:
        print(output + errors, file=sys.stderr, end="")
        raise Failure(f"openssl cannot create the test certificates (exit {code})")


def _certificates(out, reuse):
    """The certificate directory: a test CA and a server certificate for IP 127.0.0.1 only, which a running server holds."""
    directory = certificate_directory(out)
    if reuse and all(os.path.exists(os.path.join(directory, name)) for name in CERTIFICATE_FILES):
        return directory
    shutil.rmtree(directory, ignore_errors=True)
    os.makedirs(directory)
    with tempfile.TemporaryDirectory(dir=directory) as work:
        ca_key = os.path.join(work, "ca.key")
        csr = os.path.join(work, "server.csr")
        extensions = os.path.join(work, "server.ext")
        with open(extensions, "w", encoding="utf-8") as f:
            f.write("subjectAltName=IP:127.0.0.1\nbasicConstraints=critical,CA:FALSE\n")
            f.write("keyUsage=critical,digitalSignature\nextendedKeyUsage=serverAuth\n")
        ec = ("-newkey", "ec", "-pkeyopt", "ec_paramgen_curve:prime256v1", "-nodes")
        _openssl("req", "-x509", *ec, "-keyout", ca_key, "-out", os.path.join(directory, "ca.crt"), "-days", CERTIFICATE_DAYS,
                 "-subj", "/CN=Darkraise test CA", "-addext", "basicConstraints=critical,CA:TRUE",
                 "-addext", "keyUsage=critical,keyCertSign,cRLSign")
        _openssl("req", "-new", *ec, "-keyout", os.path.join(directory, "server.key"), "-out", csr, "-subj", "/CN=127.0.0.1")
        _openssl("x509", "-req", "-in", csr, "-CA", os.path.join(directory, "ca.crt"), "-CAkey", ca_key,
                 "-set_serial", "0x" + os.urandom(8).hex(), "-days", CERTIFICATE_DAYS, "-extfile", extensions,
                 "-out", os.path.join(directory, "server.crt"))
    os.chmod(os.path.join(directory, "server.key"), 0o600)
    os.chmod(os.path.join(directory, "server.crt"), 0o644)
    os.chmod(os.path.join(directory, "ca.crt"), 0o644)
    return directory


def _copy(project, service_id, source, destination):
    """Copies into a created container; a Compose without `cp` for a container that is not running falls back to docker cp."""
    code, _, errors = _capture(_compose(project, "cp", source, f"{service_id}:{destination}"))
    if code == 0:
        return
    _, output, _ = _capture(_compose(project, "ps", "-a", "-q", service_id))
    containers = output.split()
    if containers:
        code, _, errors = _capture(["docker", "cp", source, f"{containers[0]}:{destination}"])
        if code == 0:
            return
    print(errors, file=sys.stderr, end="")
    raise Failure(f"{service_id}: cannot copy {os.path.basename(source.rstrip('/.'))} to {destination}", service_id)


def _prepare_postgres(project, service_id, certificates):
    """Creates the container and copies in the certificate, its key, pg_hba.conf and the roles script before its first start."""
    code, output, errors = _capture(_compose(project, "create", service_id))
    if code != 0:
        print(output + errors, file=sys.stderr, end="")
        raise Failure(f"{service_id}: create failed", service_id)
    staged = os.path.join(certificates, "etc-darkraise")
    shutil.rmtree(staged, ignore_errors=True)
    os.makedirs(staged)
    for name in ("server.crt", "server.key"):
        shutil.copy2(os.path.join(certificates, name), staged)
    shutil.copy(os.path.join(POSTGRES_FILES, "pg_hba.conf"), staged)
    os.chmod(os.path.join(staged, "pg_hba.conf"), 0o644)
    # /etc/darkraise does not exist in the image, and docker cp creates a missing directory only from a directory.
    _copy(project, service_id, staged + "/.", "/etc/darkraise")
    _copy(project, service_id, os.path.join(POSTGRES_FILES, "darkraise-roles.sql"), "/docker-entrypoint-initdb.d/darkraise-roles.sql")


def _remove(project, out):
    code, output, errors = _capture(_compose(project, "down", "-v"), DOWN_SECONDS)
    if os.path.exists(out):
        os.remove(out)
    shutil.rmtree(certificate_directory(out), ignore_errors=True)
    if code != 0:
        print(output + errors, file=sys.stderr, end="")
        print(f"servers: docker compose down failed for {project}", file=sys.stderr)
    return code


def _refusals(document, selected, project):
    """The reasons `up` starts nothing, first kind only."""
    problems = check_compose(document)
    if problems:
        return [problem if problem.startswith("compose.yml: ") else f"compose.yml: {problem}" for problem in problems]
    unknown = [f"unknown service {name}" for name in selected if name not in document["services"]]
    if unknown:
        return unknown
    if not PROJECT_NAME.match(project):
        return [f"invalid project name {project}"]
    if shutil.which("docker") is None:
        return ["docker is not installed"]
    return []


def up(args):
    document = load_compose()
    services = document.get("services", {})
    project = args.project or default_project(os.environ, REPOSITORY_ROOT)
    refusals = _refusals(document, args.services, project)
    if refusals:
        for refusal in refusals:
            print(f"servers: {refusal}", file=sys.stderr)
        return 2
    selected = [service_id for service_id in services if not args.services or service_id in args.services]
    out = os.path.abspath(args.out)
    postgres = [service_id for service_id in selected if services[service_id]["labels"]["darkraise.provider"] == "postgres"]
    if postgres and shutil.which("openssl") is None:
        print("servers: openssl is not installed", file=sys.stderr)
        return 2

    try:
        already = _running_services(project)
        directory = certificate_directory(out)
        running_postgres = [service_id for service_id in already if service_id in services
                            and services[service_id]["labels"]["darkraise.provider"] == "postgres"]
        if running_postgres and not all(os.path.exists(os.path.join(directory, name)) for name in CERTIFICATE_FILES):
            raise Failure(f"a postgres server of project {project} is running with certificates not found in {directory}; "
                          "run servers.py down with the same --out, or use the original --out")
        _check_memory(services, selected, already)
    except Failure as failure:
        print(f"servers: {failure}", file=sys.stderr)
        return 1
    problem = pull_images(project, selected, args.pull_timeout)
    if problem:
        print(problem, file=sys.stderr)
        return 1

    try:
        certificates = None
        if postgres:
            certificates = _certificates(out, reuse=bool(running_postgres))
            for service_id in postgres:
                if service_id not in already:
                    _prepare_postgres(project, service_id, certificates)
        deadline = time.monotonic() + args.timeout
        seconds = {service_id: _start(project, service_id, services[service_id], deadline, args.timeout) for service_id in selected}
        running = _running_services(project)
        servers = []
        results = []
        for service_id in (service_id for service_id in services if service_id in running):
            service = services[service_id]
            reported = _reported_version(project, service_id, service)
            port = _host_port(project, service_id, service)
            user, password, database = _credentials(service)
            is_postgres = service["labels"]["darkraise.provider"] == "postgres"
            servers.append(
                {
                    "id": service_id,
                    "provider": service["labels"]["darkraise.provider"],
                    "version": service["labels"]["darkraise.version"],
                    "host": "127.0.0.1",
                    "port": port,
                    "user": user,
                    "password": password,
                    "database": database,
                    "ca": os.path.join(certificate_directory(out), "ca.crt") if is_postgres else None,
                    "roles": ROLES if is_postgres else {},
                }
            )
            start = f"started in {seconds[service_id]:.1f} s" if service_id in seconds else "already running"
            results.append(f"{service_id} 127.0.0.1:{port} version {reported} {start}")
    except Failure as failure:
        print(f"servers: {failure}", file=sys.stderr)
        if failure.service:
            _describe(project, failure.service)
        _remove(project, out)
        return 1
    except KeyboardInterrupt:
        _remove(project, out)
        raise

    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(servers, f, indent=2)
        f.write("\n")
    print(out)
    for result in results:
        print(result)
    return 0


def down(args):
    project = args.project or default_project(os.environ, REPOSITORY_ROOT)
    if not PROJECT_NAME.match(project):
        print(f"servers: invalid project name {project}", file=sys.stderr)
        return 2
    out = os.path.abspath(args.out)
    if shutil.which("docker") is None:
        if os.path.exists(out):
            os.remove(out)
        shutil.rmtree(certificate_directory(out), ignore_errors=True)
        print("servers: docker is not installed; nothing to stop")
        return 0
    return 0 if _remove(project, out) == 0 else 1


def _interrupt(signum, frame):
    raise KeyboardInterrupt


def main(argv=None):
    parser = argparse.ArgumentParser(description="The database servers the data tests run against.")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("list", help="print the services of compose.yml")
    up_parser = commands.add_parser("up", help="start servers and write the servers file")
    down_parser = commands.add_parser("down", help="remove the project's servers and the servers file")
    for command in (up_parser, down_parser):
        command.add_argument("--project", help="the Compose project (default: one per run in CI, one per checkout elsewhere)")
        command.add_argument("--out", default=DEFAULT_SERVERS_FILE, help="the servers file (default: %(default)s)")
    up_parser.add_argument("--timeout", type=int, default=180, help="seconds all servers have to become healthy (default: 180)")
    up_parser.add_argument("--pull-timeout", type=int, default=600, help="seconds the image pull may take (default: 600)")
    up_parser.add_argument("services", nargs="*", metavar="SERVICE", help="the services to start (default: all)")
    args = parser.parse_args(argv)
    try:
        if args.command == "up":
            # Only up: a terminated down leaves Compose, in its own session, to finish removing the project.
            signal.signal(signal.SIGTERM, _interrupt)
            return up(args)
        if args.command == "down":
            return down(args)
        return list_services(load_compose())
    except KeyboardInterrupt:
        print("servers: interrupted", file=sys.stderr)
        return 130


if __name__ == "__main__":
    sys.exit(main())
