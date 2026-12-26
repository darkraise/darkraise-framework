#!/usr/bin/env python3
"""The database servers the data tests run against.

The servers are the services of compose.yml, the file beside this script. It is
JSON, which Docker Compose reads as YAML and this script reads with json.load.

Every image is pinned by digest. To refresh one, take the `digest` field of

    docker buildx imagetools inspect <name>:<tag> --format '{{json .Manifest}}'

and write the image as <name>:<tag>@<digest>.
"""

import argparse
import getpass
import glob
import hashlib
import json
import os
import re
import secrets
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
import zipfile

COMPOSE_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "compose.yml")
REPOSITORY_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_SERVERS_FILE = os.path.join(REPOSITORY_ROOT, "artifacts", "data-servers.json")
LABELS = ("darkraise.provider", "darkraise.version", "darkraise.port")
PROVIDERS = ("postgres", "mysql", "sqlserver")
TMPFS_DATA_PROVIDERS = ("postgres", "mysql")
TLS_PROVIDERS = ("postgres", "mysql", "sqlserver")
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
SQLSERVER_MAJOR_VERSIONS = {"2025": 17, "2022": 16, "2019": 15}
SQLCMD = "/opt/mssql-tools18/bin/sqlcmd"
HEADROOM_MEGABYTES = 512
COMMAND_SECONDS = 60
DOWN_SECONDS = 180
CONNECT_SECONDS = 5
POSTGRES_FILES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "postgres")
MYSQL_FILES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mysql")
SQLSERVER_FILES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "sqlserver")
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
# The users init-<version>.sql creates; each mysql entry of the servers file announces them.
MYSQL_ROLES = {
    "sha2": {"user": "darkraise_sha2", "password": "Darkraise_sha2_1"},
    "sha2_plain": {"user": "darkraise_sha2_plain", "password": "Darkraise_sha2_plain_1"},
    "native": {"user": "darkraise_native", "password": "Darkraise_native_1"},
    "sha2_utf8": {"user": "darkraise_sha2_utf8", "password": "P\u00e4ssw\u00f6rt_1"},
    "admin": {"user": "darkraise_admin", "password": "Darkraise_admin_1"},
    "role_user": {"user": "darkraise_role_user", "password": "Darkraise_role_user_1"},
    "create_only": {"user": "darkraise_create_only", "password": "Darkraise_create_only_1"},
}


# The logins _sqlserver_setup creates; each sqlserver entry of the servers file announces them.
SQLSERVER_ROLES = {
    "admin": {"user": "darkraise_admin", "password": "Darkraise_admin_1"},
}
# The databases of the rows every provider runs, and their COLLATE clauses: one compares text as C# does, one as the
# server's default collation does. READ_COMMITTED_SNAPSHOT stays off in both, the server's default and the harder case.
SQLSERVER_ORM_DATABASES = {"darkraise_orm": " collate Latin1_General_100_BIN2", "darkraise_orm_ci": ""}
# mssql.conf reads tlsprotocols as a space-separated list: "1.2,1.3" is one unknown version, and every encrypted login then
# hangs. SQL Server 2022 on Linux hangs TDS 7 logins whose client offers TLS 1.3 inside pre-login, so it gets 1.2 alone.
SQLSERVER_TLS_PROTOCOLS = {"2025": "1.2 1.3"}


def mssql_conf(version):
    """Encryption is optional so that tests can reach every Encrypt mode."""
    return (
        "[network]\n"
        "tlscert = /etc/darkraise/server.crt\n"
        "tlskey = /etc/darkraise/server.key\n"
        f"tlsprotocols = {SQLSERVER_TLS_PROTOCOLS.get(version, '1.2')}\n"
        "forceencryption = 0\n"
    )


def mysql_roles(version):
    """The users of a MySQL version's init script: MySQL 9 removed mysql_native_password, so the native user is 8.x only."""
    native = int(version.split(".")[0]) < 9
    return {key: role for key, role in MYSQL_ROLES.items() if key != "native" or native}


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


def _run(command, seconds, input=None, **options):
    # Docker runs Compose as a child process in a session of its own, so a timeout or an interrupt has to kill the group.
    if input is not None:
        options["stdin"] = subprocess.PIPE
    process = subprocess.Popen(command, start_new_session=True, **options)
    try:
        stdout, stderr = process.communicate(input=input, timeout=seconds)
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
    admin = SQLSERVER_ROLES["admin"]
    orm_databases = "".join(
        f"if not exists (select 1 from sys.databases where name = N'{name}') create database [{name}]{collate}; "
        for name, collate in SQLSERVER_ORM_DATABASES.items()
    )
    # A scope of such a row creates its own schema and login there, and ends that login's sessions when it goes.
    orm_owner = "".join(
        f"exec(N'use [{name}]; if not exists (select 1 from sys.database_principals where name = N''{admin['user']}'') "
        f"begin create user [{admin['user']}] for login [{admin['user']}]; alter role db_owner add member [{admin['user']}]; end'); "
        for name in SQLSERVER_ORM_DATABASES
    )
    # `use` is resolved when the batch is compiled, before the database exists, so it runs in a batch of its own.
    return (
        f"if not exists (select 1 from sys.databases where name = N'{database}') create database [{database}]; "
        f"{orm_databases}"
        f"ALTER DATABASE [{database}] SET ALLOW_SNAPSHOT_ISOLATION ON; "
        f"if not exists (select 1 from sys.server_principals where name = N'{user}') "
        f"create login [{user}] with password = N'{password}', check_policy = off, default_database = [{database}]; "
        f"if not exists (select 1 from sys.server_principals where name = N'{admin['user']}') "
        f"CREATE LOGIN {admin['user']} with password = N'{admin['password']}', check_policy = off, default_database = [{database}]; "
        f"GRANT ALTER SETTINGS TO {admin['user']}; "
        f"GRANT VIEW SERVER STATE TO {admin['user']} with grant option; "
        f"GRANT ALTER ANY LOGIN TO {admin['user']}; "
        # For the rows whose context creates and drops its own database.
        f"GRANT CREATE ANY DATABASE TO {admin['user']}; "
        f"GRANT ALTER ANY CONNECTION TO {admin['user']}; "
        f"{orm_owner}"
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


def _create(project, service_id):
    code, output, errors = _capture(_compose(project, "create", service_id))
    if code != 0:
        print(output + errors, file=sys.stderr, end="")
        raise Failure(f"{service_id}: create failed", service_id)


def _stage(certificates, name, files):
    staged = os.path.join(certificates, name)
    shutil.rmtree(staged, ignore_errors=True)
    os.makedirs(staged)
    for file in files:
        shutil.copy2(os.path.join(certificates, file), staged)
    return staged


def _prepare_postgres(project, service_id, certificates):
    """Creates the container and copies in the certificate, its key, pg_hba.conf and the roles script before its first start."""
    _create(project, service_id)
    staged = _stage(certificates, "etc-darkraise", ("server.crt", "server.key"))
    shutil.copy(os.path.join(POSTGRES_FILES, "pg_hba.conf"), staged)
    os.chmod(os.path.join(staged, "pg_hba.conf"), 0o644)
    # /etc/darkraise does not exist in the image, and docker cp creates a missing directory only from a directory.
    _copy(project, service_id, staged + "/.", "/etc/darkraise")
    _copy(project, service_id, os.path.join(POSTGRES_FILES, "darkraise-roles.sql"), "/docker-entrypoint-initdb.d/darkraise-roles.sql")


def _prepare_mysql(project, service_id, version, certificates):
    """Creates the container and copies in the CA, the certificate, its key and the version's init script before its first start."""
    _create(project, service_id)
    staged = _stage(certificates, "etc-darkraise-mysql", ("ca.crt", "server.crt", "server.key"))
    _copy(project, service_id, staged + "/.", "/etc/darkraise")
    init = f"init-{version}.sql"
    _copy(project, service_id, os.path.join(MYSQL_FILES, init), f"/docker-entrypoint-initdb.d/{init}")


def _prepare_sqlserver(project, service_id, version, certificates):
    """Creates the container and copies in the certificate, its key and mssql.conf before its first start. The image runs as
    the unprivileged mssql user, which cannot chown, and docker cp keeps the mode with root as the owner, so the key is staged
    world-readable for the copy and made the owner's alone again on the host once it is in the container."""
    _create(project, service_id)
    staged = _stage(certificates, "etc-darkraise-sqlserver", ("server.crt", "server.key"))
    os.chmod(os.path.join(staged, "server.key"), 0o644)
    try:
        _copy(project, service_id, staged + "/.", "/etc/darkraise")
    finally:
        os.chmod(os.path.join(staged, "server.key"), 0o600)
    conf = os.path.join(certificates, f"mssql-{version}.conf")
    with open(conf, "w", encoding="utf-8") as f:
        f.write(mssql_conf(version))
    os.chmod(conf, 0o644)
    _copy(project, service_id, conf, "/var/opt/mssql/mssql.conf")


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
    secured = [service_id for service_id in selected if services[service_id]["labels"]["darkraise.provider"] in TLS_PROVIDERS]
    if secured and shutil.which("openssl") is None:
        print("servers: openssl is not installed", file=sys.stderr)
        return 2

    try:
        already = _running_services(project)
        directory = certificate_directory(out)
        running_secured = [service_id for service_id in already if service_id in services
                           and services[service_id]["labels"]["darkraise.provider"] in TLS_PROVIDERS]
        if running_secured and not all(os.path.exists(os.path.join(directory, name)) for name in CERTIFICATE_FILES):
            raise Failure(f"server {running_secured[0]} of project {project} is running with certificates not found in {directory}; "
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
        if secured:
            certificates = _certificates(out, reuse=bool(running_secured))
            for service_id in secured:
                if service_id in already:
                    continue
                labels = services[service_id]["labels"]
                if labels["darkraise.provider"] == "postgres":
                    _prepare_postgres(project, service_id, certificates)
                elif labels["darkraise.provider"] == "sqlserver":
                    _prepare_sqlserver(project, service_id, labels["darkraise.version"], certificates)
                else:
                    _prepare_mysql(project, service_id, labels["darkraise.version"], certificates)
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
            provider = service["labels"]["darkraise.provider"]
            roles = {"postgres": ROLES, "mysql": mysql_roles(service["labels"]["darkraise.version"]), "sqlserver": SQLSERVER_ROLES}[provider]
            entry = {
                "id": service_id,
                "provider": service["labels"]["darkraise.provider"],
                "version": service["labels"]["darkraise.version"],
                "host": "127.0.0.1",
                "port": port,
                "user": user,
                "password": password,
                "database": database,
                "ca": os.path.join(certificate_directory(out), "ca.crt"),
                "roles": roles,
            }
            if provider == "sqlserver":
                entry["certificate"] = os.path.join(certificate_directory(out), "server.crt")
            servers.append(entry)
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


NATIVE_TOOLS = ("initdb", "pg_ctl", "pg_isready", "psql", "postgres")
NATIVE_LOG_LINES = 50
NATIVE_POLL_SECONDS = 0.5
# native-down finds pg_ctl through this file, which native-up writes into the cluster it creates.
NATIVE_BIN_RECORD = "darkraise-bin.txt"


def cluster_directory(out):
    return out + ".cluster"


def _native_environment(psql=False):
    """os.environ without any PG* variable, so no call reaches an installed server through PGDATA, PGHOST, PGPORT or PGUSER."""
    environment = {name: value for name, value in os.environ.items() if not name.upper().startswith("PG")}
    if psql:
        environment["PGCLIENTENCODING"] = "UTF8"
    return environment


def _native_capture(command, seconds=COMMAND_SECONDS, psql=False):
    try:
        result = _run(command, seconds, stdout=subprocess.PIPE, stderr=subprocess.PIPE, stdin=subprocess.DEVNULL,
                      env=_native_environment(psql), encoding="utf-8", errors="replace")
    except subprocess.TimeoutExpired:
        return 1, "", f"no answer within {seconds} s\n"
    return result.returncode, result.stdout, result.stderr


def _native_tool(directory, name):
    return os.path.join(directory, name + (".exe" if os.name == "nt" else ""))


def _forward(path):
    return path.replace("\\", "/")


def _setting(path):
    return "'" + _forward(path).replace("'", "''") + "'"


def _conninfo_value(value):
    return value if re.match(r"^[^\s'\\]+$", value) else "'" + value.replace("\\", "\\\\").replace("'", "\\'") + "'"


def _postgres_service():
    services = load_compose()["services"]
    return next(service for service in services.values() if service["labels"]["darkraise.provider"] == "postgres")


def _wal_settings(service):
    """The WAL sizes compose.yml gives its PostgreSQL servers, so the throwaway cluster never differs from them."""
    return re.findall(r"-c ((?:max|min)_wal_size)=(\S+)", " ".join(service["command"]))


def _free_port():
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return listener.getsockname()[1]


def _log_tail(cluster):
    try:
        with open(os.path.join(cluster, "server.log"), encoding="utf-8", errors="replace") as f:
            lines = f.readlines()
    except OSError:
        return
    print("".join(lines[-NATIVE_LOG_LINES:]), file=sys.stderr, end="")


def _native_refusal(args, out):
    """Why native-up writes nothing, or None; the binary directory comes back with it."""
    directory = args.bin or os.environ.get("PGBIN")
    if not directory:
        return "no PostgreSQL binaries: pass --bin or set PGBIN", None
    for name in NATIVE_TOOLS:
        if not os.path.isfile(_native_tool(directory, name)):
            return f"{name} not found in {directory}", None
    if shutil.which("openssl") is None:
        return "openssl is not installed", None
    if os.path.lexists(cluster_directory(out)):
        return f"{args.out}.cluster exists; run servers.py native-down --out {args.out} first", None
    return None, directory


def _passfile_field(value):
    return value.replace("\\", "\\\\").replace(":", "\\:")


def _psql(directory, target, *args):
    code, output, errors = _native_capture([_native_tool(directory, "psql"), "-X", "-d", target, "-v", "ON_ERROR_STOP=1", *args],
                                           psql=True)
    if code != 0:
        print(output + errors, file=sys.stderr, end="")
    return code, output


def native_up(args):
    out = os.path.abspath(args.out)
    refusal, directory = _native_refusal(args, out)
    if refusal:
        print(f"servers: {refusal}", file=sys.stderr)
        return 1
    code, output, errors = _native_capture([_native_tool(directory, "postgres"), "--version"])
    version = re.search(r"\(PostgreSQL\) (\d+)", output)
    if code != 0 or not version:
        print(output + errors, file=sys.stderr, end="")
        print(f"servers: cannot read the version of {_native_tool(directory, 'postgres')}", file=sys.stderr)
        return 1
    major = version.group(1)
    service = _postgres_service()
    user, password, database = _credentials(service)
    cluster = cluster_directory(out)
    pg_ctl = _native_tool(directory, "pg_ctl")
    server_started = False
    started = time.monotonic()
    try:
        handle, password_file = tempfile.mkstemp(prefix="darkraise-pw-")
        try:
            with os.fdopen(handle, "w", encoding="utf-8") as f:
                f.write(password)
            code, output, errors = _native_capture(
                [_native_tool(directory, "initdb"), "-D", cluster, "-E", "UTF8", "--locale=C", "-U", user, "--pwfile", password_file],
                COMMAND_SECONDS * 3,
            )
        finally:
            os.remove(password_file)
        if code != 0:
            print(output + errors, file=sys.stderr, end="")
            raise Failure(f"initdb failed (exit {code})")
        with open(os.path.join(cluster, NATIVE_BIN_RECORD), "w", encoding="utf-8") as f:
            f.write(directory)

        certificates = _certificates(out, reuse=False)
        shutil.copy(os.path.join(POSTGRES_FILES, "pg_hba.native.conf"), os.path.join(certificates, "pg_hba.conf"))
        port = _free_port()
        settings = [f"{name} = {value}" for name, value in _wal_settings(service)]
        settings += [
            f"port = {port}",
            "listen_addresses = '127.0.0.1'",
            "ssl = on",
            f"ssl_cert_file = {_setting(os.path.join(certificates, 'server.crt'))}",
            f"ssl_key_file = {_setting(os.path.join(certificates, 'server.key'))}",
            f"hba_file = {_setting(os.path.join(certificates, 'pg_hba.conf'))}",
        ]
        if os.name != "nt":
            settings.append(f"unix_socket_directories = {_setting(cluster)}")
        with open(os.path.join(cluster, "postgresql.conf"), "a", encoding="utf-8") as f:
            f.write("\n# servers.py native-up\n" + "".join(setting + "\n" for setting in settings))

        log = os.path.join(cluster, "server.log")
        deadline = time.monotonic() + args.timeout
        server_started = True
        # No pipes: the server would inherit them, and pg_ctl would never return.
        try:
            code = subprocess.run([pg_ctl, "start", "-D", cluster, "-l", log, "-w", "-t", str(args.timeout)],
                                  stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                  env=_native_environment(), timeout=args.timeout + COMMAND_SECONDS).returncode
        except subprocess.TimeoutExpired:
            code = None
        if code != 0:
            _log_tail(cluster)
            raise Failure(f"pg_ctl start failed ({'no answer' if code is None else f'exit {code}'}); server.log ends above")
        ready = [_native_tool(directory, "pg_isready"), "-h", "127.0.0.1", "-p", str(port), "-U", user]
        while _native_capture(ready, CONNECT_SECONDS * 2)[0] != 0:
            if time.monotonic() >= deadline:
                _log_tail(cluster)
                raise Failure(f"postgres-{major} is not ready after {args.timeout} s; server.log ends above")
            time.sleep(NATIVE_POLL_SECONDS)

        # The cluster trusts no connection, and a PG* variable never reaches a tool: psql reads the password from a
        # passfile its connection string names, deleted once the cluster is set up.
        handle, passfile = tempfile.mkstemp(prefix="darkraise-pass-")
        try:
            with os.fdopen(handle, "w", encoding="utf-8") as f:
                f.write(f"127.0.0.1:{port}:*:{_passfile_field(user)}:{_passfile_field(password)}\n")

            def target(name):
                return (f"host=127.0.0.1 port={port} user={user} dbname={name} sslmode=verify-full"
                        f" sslrootcert={_conninfo_value(_forward(os.path.join(certificates, 'ca.crt')))}"
                        f" passfile={_conninfo_value(_forward(passfile))}")

            if _psql(directory, target("postgres"), "-c", f"CREATE DATABASE {database} ENCODING 'UTF8' TEMPLATE template0")[0] != 0:
                raise Failure(f"cannot create {database}")
            if _psql(directory, target(database), "-f", os.path.join(POSTGRES_FILES, "darkraise-roles.sql"))[0] != 0:
                raise Failure("darkraise-roles.sql failed")
            code, output = _psql(directory, target(database), "-Atc", "show server_version")
        finally:
            os.remove(passfile)
        reported = output.strip() if code == 0 else ""
        if not version_matches("postgres", major, reported):
            raise Failure(f"postgres-{major} reports version {reported or 'unknown'}, expected {major}")
        seconds = time.monotonic() - started
    except (Failure, OSError) as failure:
        print(f"servers: {failure}", file=sys.stderr)
        _native_remove(out, pg_ctl if server_started else None)
        return 1
    except BaseException:
        _native_remove(out, pg_ctl if server_started else None)
        raise

    servers = [
        {
            "id": f"postgres-{major}",
            "provider": "postgres",
            "version": major,
            "host": "127.0.0.1",
            "port": port,
            "user": user,
            "password": password,
            "database": database,
            "ca": os.path.join(certificates, "ca.crt"),
            "roles": ROLES,
        }
    ]
    with open(out, "w", encoding="utf-8") as f:
        json.dump(servers, f, indent=2)
        f.write("\n")
    print(out)
    print(f"postgres-{major} 127.0.0.1:{port} version {reported} started in {seconds:.1f} s")
    return 0


def _native_remove(out, pg_ctl):
    """Stops the cluster's server, then deletes exactly the cluster and certificate directories; returns the paths left.
    While the cluster's postmaster.pid says its server may still run, nothing is deleted."""
    cluster = cluster_directory(out)
    certificates = certificate_directory(out)
    pid = os.path.join(cluster, "postmaster.pid")
    if os.path.exists(pid):
        reason = f"{cluster} has a postmaster.pid"
        if pg_ctl:
            code, output, errors = _native_capture([pg_ctl, "stop", "-D", cluster, "-m", "fast"], DOWN_SECONDS)
            reason = None if code == 0 or not os.path.exists(pid) else f"pg_ctl stop failed for {cluster} (exit {code})"
            if reason:
                print(output + errors, file=sys.stderr, end="")
        if reason:
            left = [path for path in (cluster, certificates, out) if os.path.lexists(path)]
            print(f"servers: {reason}; kept {', '.join(left)}", file=sys.stderr)
            return left
    shutil.rmtree(cluster, ignore_errors=True)
    shutil.rmtree(certificates, ignore_errors=True)
    left = [path for path in (cluster, certificates) if os.path.lexists(path)]
    for path in left:
        print(f"servers: cannot delete {path}", file=sys.stderr)
    return left


# The record native-up --provider mysql keeps in its directory: the server's PID and the zip's bin directory.
MYSQL_RECORD = "darkraise-mysql.json"
MYSQL_TOOLS = ("mysqld", "mysql", "mysqladmin")


def mysql_directory(out):
    return out + ".mysql"


def _mysql_pin(version):
    with open(os.path.join(MYSQL_FILES, f"windows-{version}.json"), encoding="utf-8") as f:
        return json.load(f)


def _sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def _mysql_refusal(args, out):
    """Why native-up --provider mysql starts nothing, or None; the version's pin comes back with it."""
    if not args.version or not args.zip:
        return "native-up --provider mysql needs --version and --zip", None
    try:
        pin = _mysql_pin(args.version)
    except (OSError, ValueError) as error:
        return f"no pin for MySQL {args.version}: {error}", None
    if shutil.which("openssl") is None:
        return "openssl is not installed", None
    if os.path.lexists(mysql_directory(out)):
        return f"{args.out}.mysql exists; run servers.py native-down --out {args.out} first", None
    try:
        actual = _sha256(args.zip)
    except OSError as error:
        return f"cannot read {args.zip}: {error}", None
    if actual != pin["sha256"]:
        return f"{args.zip} has SHA-256 {actual}; windows-{args.version}.json pins {pin['sha256']}", None
    return None, pin


def _alive(pid):
    if os.name == "nt":
        code, output, _ = _native_capture(["tasklist", "/FI", f"PID eq {pid}", "/NH", "/FO", "CSV"])
        return code == 0 and f'"{pid}"' in output
    try:
        # A server this process started (native-up's own failure path) is its child: reap it once it ends.
        if os.waitpid(pid, os.WNOHANG)[0] == pid:
            return False
    except ChildProcessError:
        pass
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    return True


def _end_process_tree(pid):
    """Ends the server and anything it started; True once it is gone."""
    if os.name == "nt":
        _native_capture(["taskkill", "/F", "/T", "/PID", str(pid)], DOWN_SECONDS)
    else:
        for kill in (os.killpg, os.kill):
            try:
                kill(pid, signal.SIGKILL)
                break
            except ProcessLookupError:
                break
            except PermissionError:
                continue
    deadline = time.monotonic() + DOWN_SECONDS
    while _alive(pid):
        if time.monotonic() >= deadline:
            return False
        time.sleep(NATIVE_POLL_SECONDS)
    return True


def _is_directory_server(pid, directory):
    """Whether the process holding a recorded PID is still the mysqld of this directory: a PID is reused once it ends."""
    if os.name == "nt":
        code, output, _ = _native_capture(["tasklist", "/FI", f"PID eq {pid}", "/NH", "/FO", "CSV"])
        return code == 0 and output.lower().startswith('"mysqld.exe"')
    try:
        code, output, _ = _native_capture(["ps", "-o", "command=", "-p", str(pid)])
    except OSError:
        return False
    return code == 0 and directory in output


def _mysql_remove(out, started=None):
    """Ends the server, then deletes the MySQL directory; returns the paths left.

    started is the PID of a server native-up started itself; without it the record names the server, which is ended
    only while it is still this directory's mysqld."""
    directory = mysql_directory(out)
    if not os.path.lexists(directory):
        return []
    pid = started
    if pid is None:
        try:
            with open(os.path.join(directory, MYSQL_RECORD), encoding="utf-8") as f:
                pid = json.load(f).get("pid")
        except FileNotFoundError:
            pid = None
        except (OSError, ValueError, AttributeError):
            print(f"servers: cannot read {MYSQL_RECORD}; kept {directory}, whose mysqld may still run", file=sys.stderr)
            return [directory]
        if pid and _alive(pid) and not _is_directory_server(pid, directory):
            print(f"servers: PID {pid} is no longer the mysqld of {directory}; nothing ended", file=sys.stderr)
            pid = None
    if pid and not _end_process_tree(pid):
        print(f"servers: mysqld {pid} did not end; kept {directory}", file=sys.stderr)
        return [directory]
    # A server that just ended may hold its files for a moment on Windows.
    deadline = time.monotonic() + COMMAND_SECONDS
    while True:
        shutil.rmtree(directory, ignore_errors=True)
        if not os.path.lexists(directory) or time.monotonic() >= deadline:
            break
        time.sleep(NATIVE_POLL_SECONDS)
    if os.path.lexists(directory):
        print(f"servers: cannot delete {directory}", file=sys.stderr)
        return [directory]
    return []


def _mysql_client(bin_directory, entry_or_root, *args, stdin=None):
    """Runs the zip's mysql client against the native server; the password travels in MYSQL_PWD, never the command line."""
    environment = _native_environment()
    environment.pop("MYSQL_PWD", None)
    user, port = entry_or_root["user"], entry_or_root["port"]
    command = [_native_tool(bin_directory, "mysql"), "--no-defaults", "-h127.0.0.1", f"-P{port}", "--protocol=TCP", f"-u{user}",
               "--default-character-set=utf8mb4"]
    if entry_or_root.get("password"):
        environment["MYSQL_PWD"] = entry_or_root["password"]
        command += ["--ssl-mode=VERIFY_IDENTITY", f"--ssl-ca={entry_or_root['ca']}"]
    try:
        result = _run(command + list(args), COMMAND_SECONDS * 3, input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                      env=environment, encoding="utf-8", errors="replace")
    except subprocess.TimeoutExpired:
        return 1, "", f"no answer within {COMMAND_SECONDS * 3} s\n"
    return result.returncode, result.stdout, result.stderr


def _mysql_service(version):
    services = load_compose()["services"]
    return next(service for service in services.values()
                if service["labels"]["darkraise.provider"] == "mysql" and service["labels"]["darkraise.version"] == version)


def _mysql_log_tail(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            lines = f.readlines()
    except OSError:
        return
    print("".join(lines[-NATIVE_LOG_LINES:]), file=sys.stderr, end="")


def native_up_mysql(args):
    out = os.path.abspath(args.out)
    refusal, pin = _mysql_refusal(args, out)
    if refusal:
        print(f"servers: {refusal}", file=sys.stderr)
        return 1
    identifier = f"mysql-{args.version}"
    directory = mysql_directory(out)
    started = time.monotonic()
    process = None
    try:
        os.makedirs(directory)
        with zipfile.ZipFile(args.zip) as archive:
            archive.extractall(os.path.join(directory, "base"))
        tops = [name for name in os.listdir(os.path.join(directory, "base"))
                if os.path.isfile(_native_tool(os.path.join(directory, "base", name, "bin"), "mysqld"))]
        if len(tops) != 1:
            raise Failure(f"{args.zip} holds no single folder with bin/mysqld")
        base = os.path.join(directory, "base", tops[0])
        bin_directory = os.path.join(base, "bin")
        if os.name != "nt":
            for name in MYSQL_TOOLS:
                os.chmod(_native_tool(bin_directory, name), 0o755)
        data = os.path.join(directory, "data")
        mysqld = _native_tool(bin_directory, "mysqld")
        # --no-defaults: the runner image has its own MySQL and option files, which must not reach this server.
        common = ["--no-defaults", f"--basedir={base}", f"--datadir={data}"]
        init_log = os.path.join(directory, "initialize.log")
        code, output, errors = _native_capture([mysqld, *common, "--initialize-insecure", f"--log-error={init_log}"],
                                               COMMAND_SECONDS * 3)
        if code != 0:
            _mysql_log_tail(init_log)
            print(output + errors, file=sys.stderr, end="")
            raise Failure(f"mysqld --initialize-insecure failed (exit {code})")

        certificates = _certificates(out, reuse=True)
        port = _free_port()
        log = os.path.join(directory, "server.log")
        server = [mysqld, *common, f"--port={port}", "--bind-address=127.0.0.1", "--mysqlx=OFF",
                  f"--ssl-ca={_forward(os.path.join(certificates, 'ca.crt'))}",
                  f"--ssl-cert={_forward(os.path.join(certificates, 'server.crt'))}",
                  f"--ssl-key={_forward(os.path.join(certificates, 'server.key'))}", f"--log-error={log}", "--disable-log-bin"]
        if int(args.version.split(".")[0]) < 9:
            server.append("--mysql-native-password=ON")
        # A process of its own, never a service; lower_case_table_names stays at the platform's default (1 on Windows).
        detached = {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP | subprocess.DETACHED_PROCESS} if os.name == "nt" \
            else {"start_new_session": True}
        process = subprocess.Popen(server, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                   env=_native_environment(), **detached)
        with open(os.path.join(directory, MYSQL_RECORD), "w", encoding="utf-8") as f:
            json.dump({"pid": process.pid, "bin": bin_directory}, f)

        deadline = time.monotonic() + args.timeout
        ping = [_native_tool(bin_directory, "mysqladmin"), "--no-defaults", "-h127.0.0.1", f"-P{port}", "--protocol=TCP",
                "-uroot", "ping"]
        while _native_capture(ping, CONNECT_SECONDS * 2)[0] != 0:
            if process.poll() is not None or time.monotonic() >= deadline:
                _mysql_log_tail(log)
                state = f"ended (exit {process.returncode})" if process.returncode is not None else f"not ready after {args.timeout} s"
                raise Failure(f"{identifier} is {state}; server.log ends above")
            time.sleep(NATIVE_POLL_SECONDS)

        service = _mysql_service(args.version)
        user, password, database = _credentials(service)
        root_password = service["environment"]["MYSQL_ROOT_PASSWORD"]
        with open(os.path.join(MYSQL_FILES, f"init-{args.version}.sql"), encoding="utf-8") as f:
            init = f.read()
        # What the image's entrypoint does before it runs the init script, then the root password it sets.
        setup = (f"CREATE DATABASE {database};\n"
                 f"CREATE USER '{user}'@'%' IDENTIFIED BY '{password}';\n"
                 f"GRANT ALL PRIVILEGES ON {database}.* TO '{user}'@'%';\n"
                 f"{init}\n"
                 f"ALTER USER 'root'@'localhost' IDENTIFIED BY '{root_password}';\n")
        code, output, errors = _mysql_client(bin_directory, {"user": "root", "port": port}, stdin=setup)
        if code != 0:
            print(output + errors, file=sys.stderr, end="")
            raise Failure(f"{identifier}: the init script failed (exit {code})")
        entry = {
            "id": identifier,
            "provider": "mysql",
            "version": args.version,
            "host": "127.0.0.1",
            "port": port,
            "user": user,
            "password": password,
            "database": database,
            "ca": os.path.join(certificates, "ca.crt"),
            "roles": mysql_roles(args.version),
        }
        code, output, errors = _mysql_client(bin_directory, entry, "-N", "-B", "-e", "SELECT VERSION()")
        reported = output.strip() if code == 0 else ""
        if reported != pin["version"]:
            print(errors, file=sys.stderr, end="")
            raise Failure(f"{identifier} reports version {reported or 'unknown'}, expected {pin['version']}")
        seconds = time.monotonic() - started
    except (Failure, OSError, zipfile.BadZipFile) as failure:
        print(f"servers: {failure}", file=sys.stderr)
        _mysql_remove(out, process.pid if process is not None else None)
        return 1
    except BaseException:
        _mysql_remove(out, process.pid if process is not None else None)
        raise

    # The PostgreSQL cluster's native-up wrote this file first; the MySQL entry joins it.
    servers = []
    if os.path.exists(out):
        with open(out, encoding="utf-8") as f:
            servers = [server for server in json.load(f) if server.get("id") != identifier]
    with open(out, "w", encoding="utf-8") as f:
        json.dump(servers + [entry], f, indent=2)
        f.write("\n")
    print(out)
    print(f"{identifier} 127.0.0.1:{port} version {reported} started in {seconds:.1f} s")
    return 0


# native-up --provider sqlserver: SQL Server 2022 Express installed from the pinned offline media as the instance
# SQLEXPRESS on port 1433, beside the PostgreSQL cluster and the MySQL server. Unlike those it is a Windows service, so
# native-down uninstalls it; the record names the extracted setup that does.
SQLSERVER_RECORD = "darkraise-sqlserver.json"
SQLSERVER_EXPRESS_ID = "sqlserver-express"
SQLSERVER_INSTANCE = "SQLEXPRESS"
SQLSERVER_SERVICE = "MSSQL$" + SQLSERVER_INSTANCE
SQLSERVER_EXPRESS_PORT = 1433
# Setup takes minutes on a hosted runner; its exit 3010 is success with a restart pending, which no test needs.
SQLSERVER_SETUP_SECONDS = 1800
SQLSERVER_SETUP_SUCCESS = (0, 3010)


def sqlserver_directory(out):
    return out + ".sqlserver"


def _sqlserver_pin():
    with open(os.path.join(SQLSERVER_FILES, "windows-2022-express.json"), encoding="utf-8") as f:
        return json.load(f)


def _sqlserver_service():
    """The sqlserver-2022 service of compose.yml: the Express instance gets the same database, logins and grants."""
    return load_compose()["services"]["sqlserver-2022"]


def _runner_account():
    domain = os.environ.get("USERDOMAIN") or socket.gethostname()
    user = os.environ.get("USERNAME") or getpass.getuser()
    return f"{domain}\\{user}"


def _sqlcmd():
    """The sqlcmd setup installs with the engine, which is not on this process's PATH until a new shell starts."""
    found = shutil.which("sqlcmd")
    if found:
        return found
    program_files = os.environ.get("ProgramFiles", r"C:\Program Files")
    candidates = sorted(glob.glob(os.path.join(program_files, "Microsoft SQL Server", "Client SDK", "ODBC", "*", "Tools", "Binn",
                                               "SQLCMD.EXE")))
    return candidates[-1] if candidates else "sqlcmd"


def _sqlserver_query(query, seconds=COMMAND_SECONDS):
    """Runs a query as the runner's own Windows login (a sysadmin of the instance), so no password is on a command line."""
    return _native_capture([_sqlcmd(), "-S", f"tcp:127.0.0.1,{SQLSERVER_EXPRESS_PORT}", "-E", "-C", "-b", "-h", "-1", "-W",
                            "-Q", query], seconds)


def _sqlserver_refusal(args, out):
    """Why native-up --provider sqlserver installs nothing, or None; the pin comes back with it."""
    if not args.installer:
        return "native-up --provider sqlserver needs --installer", None
    try:
        pin = _sqlserver_pin()
    except (OSError, ValueError) as error:
        return f"no pin for SQL Server Express: {error}", None
    if os.path.lexists(sqlserver_directory(out)):
        return f"{args.out}.sqlserver exists; run servers.py native-down --out {args.out} first", None
    try:
        actual = _sha256(args.installer)
    except OSError as error:
        return f"cannot read {args.installer}: {error}", None
    if actual != pin["sha256"]:
        return f"{args.installer} has SHA-256 {actual}; windows-2022-express.json pins {pin['sha256']}", None
    return None, pin


def _setup_summary_tail():
    """The tail of setup's Summary.txt: setup itself prints nothing under /Q."""
    program_files = os.environ.get("ProgramFiles", r"C:\Program Files")
    path = os.path.join(program_files, "Microsoft SQL Server", "160", "Setup Bootstrap", "Log", "Summary.txt")
    try:
        with open(path, encoding="utf-8-sig", errors="replace") as f:
            lines = f.readlines()
    except OSError:
        return
    print("".join(lines[-NATIVE_LOG_LINES:]), file=sys.stderr, end="")


def _sqlserver_errorlog(major):
    program_files = os.environ.get("ProgramFiles", r"C:\Program Files")
    return os.path.join(program_files, "Microsoft SQL Server", f"MSSQL{major}.{SQLSERVER_INSTANCE}", "MSSQL", "Log", "ERRORLOG")


def _errorlog_tail(path):
    """The instance's ERRORLOG (UTF-16) ends here: the only record of why the server refused or closed a connection."""
    try:
        with open(path, encoding="utf-16", errors="replace") as f:
            lines = f.readlines()
    except (OSError, UnicodeError):
        return
    print(f"servers: {path} ends:", file=sys.stderr)
    print("".join(lines[-NATIVE_LOG_LINES:]), file=sys.stderr, end="")


def _sqlserver_remove(out):
    """Uninstalls the instance native-up installed, then deletes its directory; returns the paths left."""
    directory = sqlserver_directory(out)
    if not os.path.lexists(directory):
        return []
    try:
        with open(os.path.join(directory, SQLSERVER_RECORD), encoding="utf-8") as f:
            record = json.load(f)
        setup, errorlog = record.get("setup"), record.get("errorlog")
    except FileNotFoundError:
        setup, errorlog = None, None
    except (OSError, ValueError, AttributeError):
        print(f"servers: cannot read {SQLSERVER_RECORD}; kept {directory}, whose instance may still be installed", file=sys.stderr)
        return [directory]
    if errorlog:
        _errorlog_tail(errorlog)
    if setup:
        code, output, errors = _native_capture([setup, "/Q", "/ACTION=Uninstall", "/FEATURES=SQLEngine",
                                                f"/INSTANCENAME={SQLSERVER_INSTANCE}"], SQLSERVER_SETUP_SECONDS)
        if code not in SQLSERVER_SETUP_SUCCESS:
            print(output + errors, file=sys.stderr, end="")
            _setup_summary_tail()
            print(f"servers: SQL Server uninstall failed (exit {code}); kept {directory}", file=sys.stderr)
            return [directory]
    shutil.rmtree(directory, ignore_errors=True)
    if os.path.lexists(directory):
        print(f"servers: cannot delete {directory}", file=sys.stderr)
        return [directory]
    return []


def native_up_sqlserver(args):
    out = os.path.abspath(args.out)
    refusal, pin = _sqlserver_refusal(args, out)
    if refusal:
        print(f"servers: {refusal}", file=sys.stderr)
        return 1
    code, _, _ = _native_capture(["sc", "query", SQLSERVER_SERVICE])
    if code == 0:
        print(f"servers: the service {SQLSERVER_SERVICE} is already installed; native-up installs only its own", file=sys.stderr)
        return 1
    identifier = SQLSERVER_EXPRESS_ID
    directory = sqlserver_directory(out)
    account = _runner_account()
    started = time.monotonic()
    try:
        os.makedirs(directory)
        media = os.path.join(directory, "media")
        code, output, errors = _native_capture([os.path.abspath(args.installer), "/q", f"/x:{media}"], SQLSERVER_SETUP_SECONDS)
        setup = os.path.join(media, "SETUP.EXE")
        if code != 0 or not os.path.isfile(setup):
            print(output + errors, file=sys.stderr, end="")
            raise Failure(f"{args.installer} did not extract (exit {code})")
        password = "Dr1!" + secrets.token_urlsafe(24)
        with open(os.path.join(directory, "sa-password.txt"), "w", encoding="utf-8") as f:
            f.write(password)
        # Written before setup runs, so that a failed or interrupted install is still uninstalled.
        major = pin["version"].split(".")[0]
        with open(os.path.join(directory, SQLSERVER_RECORD), "w", encoding="utf-8") as f:
            json.dump({"setup": setup, "errorlog": _sqlserver_errorlog(major)}, f)
        code, output, errors = _native_capture(
            [setup, "/Q", "/IACCEPTSQLSERVERLICENSETERMS", "/ACTION=Install", "/FEATURES=SQLEngine",
             f"/INSTANCENAME={SQLSERVER_INSTANCE}", "/SECURITYMODE=SQL", f"/SAPWD={password}", "/TCPENABLED=1",
             f"/SQLSYSADMINACCOUNTS={account}", "/UPDATEENABLED=False"],
            SQLSERVER_SETUP_SECONDS)
        if code not in SQLSERVER_SETUP_SUCCESS:
            print((output + errors).replace(password, "***"), file=sys.stderr, end="")
            _setup_summary_tail()
            raise Failure(f"SQL Server setup failed (exit {code})")

        # Express listens on a dynamic port; the tests and the entry name 1433.
        key = (f"HKLM\\SOFTWARE\\Microsoft\\Microsoft SQL Server\\MSSQL{major}.{SQLSERVER_INSTANCE}\\MSSQLServer"
               "\\SuperSocketNetLib\\Tcp\\IPAll")
        for name, value in (("TcpPort", str(SQLSERVER_EXPRESS_PORT)), ("TcpDynamicPorts", "")):
            code, output, errors = _native_capture(["reg", "add", key, "/v", name, "/t", "REG_SZ", "/d", value, "/f"])
            if code != 0:
                print(output + errors, file=sys.stderr, end="")
                raise Failure(f"cannot set {name} of {SQLSERVER_INSTANCE} (exit {code})")
        for verb in ("stop", "start"):
            code, output, errors = _native_capture(["net", verb, SQLSERVER_SERVICE], COMMAND_SECONDS * 3)
            if code != 0:
                print(output + errors, file=sys.stderr, end="")
                raise Failure(f"net {verb} {SQLSERVER_SERVICE} failed (exit {code})")

        deadline = time.monotonic() + args.timeout
        while True:
            code, output, errors = _sqlserver_query("select 1", CONNECT_SECONDS * 2)
            if code == 0:
                break
            if time.monotonic() >= deadline:
                print(output + errors, file=sys.stderr, end="")
                raise Failure(f"{identifier} is not ready on port {SQLSERVER_EXPRESS_PORT} after {args.timeout} s")
            time.sleep(NATIVE_POLL_SECONDS)

        service = _sqlserver_service()
        code, output, errors = _sqlserver_query(_sqlserver_setup(service))
        if code != 0:
            print(output + errors, file=sys.stderr, end="")
            raise Failure(f"{identifier}: setup failed (exit {code})")
        code, output, errors = _sqlserver_query("set nocount on; select serverproperty('ProductVersion')")
        reported = output.strip() if code == 0 else ""
        if reported != pin["version"]:
            print(errors, file=sys.stderr, end="")
            raise Failure(f"{identifier} reports version {reported or 'unknown'}, expected {pin['version']}")
        user, password_of_user, database = _credentials(service)
        entry = {
            "id": identifier,
            "provider": "sqlserver",
            "version": "2022",
            "host": "127.0.0.1",
            "port": SQLSERVER_EXPRESS_PORT,
            "user": user,
            "password": password_of_user,
            "database": database,
            "integrated": True,
            "account": account,
            "roles": SQLSERVER_ROLES,
        }
        seconds = time.monotonic() - started
    except (Failure, OSError) as failure:
        print(f"servers: {failure}", file=sys.stderr)
        _sqlserver_remove(out)
        return 1
    except BaseException:
        _sqlserver_remove(out)
        raise

    servers = []
    if os.path.exists(out):
        with open(out, encoding="utf-8") as f:
            servers = [server for server in json.load(f) if server.get("id") != identifier]
    with open(out, "w", encoding="utf-8") as f:
        json.dump(servers + [entry], f, indent=2)
        f.write("\n")
    print(out)
    print(f"{identifier} 127.0.0.1:{SQLSERVER_EXPRESS_PORT} version {reported} started in {seconds:.1f} s")
    return 0


def native_down(args):
    out = os.path.abspath(args.out)
    sqlserver_left = _sqlserver_remove(out)
    mysql_left = _mysql_remove(out)
    cluster = cluster_directory(out)
    pg_ctl = None
    if os.path.isdir(cluster):
        try:
            with open(os.path.join(cluster, NATIVE_BIN_RECORD), encoding="utf-8") as f:
                directory = f.read().strip()
        except OSError:
            directory = os.environ.get("PGBIN")
        if directory and os.path.isfile(_native_tool(directory, "pg_ctl")):
            pg_ctl = _native_tool(directory, "pg_ctl")
        else:
            print(f"servers: no pg_ctl to stop {cluster} with: {NATIVE_BIN_RECORD} and PGBIN name none", file=sys.stderr)
    if _native_remove(out, pg_ctl) or mysql_left or sqlserver_left:
        return 1
    if os.path.exists(out):
        os.remove(out)
    return 0


def _server_entry(out, identifier):
    """The servers file's entry for the id, or None after naming why on stderr."""
    try:
        with open(out, encoding="utf-8") as f:
            servers = json.load(f)
    except (OSError, ValueError) as error:
        print(f"servers: cannot read {out}: {error}", file=sys.stderr)
        return None
    entry = next((server for server in servers if server.get("id") == identifier), None)
    if entry is None:
        print(f"servers: no server {identifier} in {out}", file=sys.stderr)
    return entry


def connection(args):
    entry = _server_entry(args.out, args.id)
    if entry is None:
        return 1
    database = args.database or entry["database"]
    if args.role is not None:
        role = entry["roles"].get(args.role)
        if role is None:
            print(f"servers: {args.id} has no role {args.role}", file=sys.stderr)
            return 1
        entry = {**entry, **role}
    if entry.get("provider") == "postgres":
        print(
            f"Host={entry['host']};Port={entry['port']};Username={entry['user']};Password={entry['password']};"
            f"Database={database};SSL Mode=VerifyFull;Root Certificate={entry['ca']}"
        )
        return 0
    if entry.get("provider") == "mysql":
        print(
            f"Server={entry['host']};Port={entry['port']};User ID={entry['user']};Password={entry['password']};"
            f"Database={database};SSL Mode=VerifyFull;SSL CA={entry['ca']}"
        )
        return 0
    if entry.get("provider") == "sqlserver":
        # The Express entry has no test CA: its certificate is the self-signed one SQL Server makes at start.
        trust = f"Root Certificate={entry['ca']}" if entry.get("ca") else "TrustServerCertificate=true"
        print(
            f"Data Source={entry['host']},{entry['port']};Initial Catalog={database};User ID={entry['user']};"
            f"Password={entry['password']};{trust}"
        )
        return 0
    print(f"servers: {args.id} is not a PostgreSQL, MySQL or SQL Server server", file=sys.stderr)
    return 1


# A database name the absence query embeds as a literal, so nothing in it can end the literal.
DATABASE_NAME = re.compile(r"^[A-Za-z0-9_]{1,64}$")


def database_absent(args):
    """Exit 0 when the MySQL or SQL Server server holds no database of the name. For a Compose server the query runs in
    the server's own container, because the runner may have no client; for native-up's server, through its own client."""
    if not DATABASE_NAME.match(args.database):
        print(f"servers: invalid database name {args.database!r}", file=sys.stderr)
        return 2
    project = args.project or default_project(os.environ, REPOSITORY_ROOT)
    if not PROJECT_NAME.match(project):
        print(f"servers: invalid project name {project}", file=sys.stderr)
        return 2
    entry = _server_entry(args.out, args.id)
    if entry is None:
        return 1
    if entry.get("provider") == "sqlserver":
        query = f"set nocount on; select count(*) from sys.databases where name = N'{args.database}'"
        if args.id == SQLSERVER_EXPRESS_ID:
            return _absence(args, *_sqlserver_query(query))
        # SQLCMDPASSWORD keeps the password off the client's command line, as MYSQL_PWD does below.
        command = _compose(project, "exec", "-T", "-e", f"SQLCMDPASSWORD={entry['password']}", args.id, SQLCMD, "-S", "127.0.0.1",
                           "-U", entry["user"], "-C", "-b", "-h", "-1", "-W", "-Q", query)
        return _absence(args, *_capture(command))
    if entry.get("provider") != "mysql":
        print(f"servers: {args.id} is not a MySQL or SQL Server server", file=sys.stderr)
        return 1
    query = f"select count(*) from information_schema.schemata where schema_name = '{args.database}'"
    record = os.path.join(mysql_directory(os.path.abspath(args.out)), MYSQL_RECORD)
    if os.path.exists(record):
        # native-up's server: the zip's own client asks it over TLS.
        with open(record, encoding="utf-8") as f:
            bin_directory = json.load(f)["bin"]
        code, output, errors = _mysql_client(bin_directory, entry, "-N", "-B", "-e", query)
        return _absence(args, code, output, errors)
    # MYSQL_PWD keeps the password off the client's command line, where it would print a warning.
    command = _compose(project, "exec", "-T", "-e", f"MYSQL_PWD={entry['password']}", args.id, "mysql", "-h", "127.0.0.1",
                       "--protocol=TCP", f"-u{entry['user']}", "-N", "-e", query)
    code, output, errors = _capture(command)
    return _absence(args, code, output, errors)


def _absence(args, code, output, errors):
    count = output.strip()
    if code != 0 or count not in ("0", "1"):
        print(output + errors, file=sys.stderr, end="")
        print(f"servers: cannot tell whether {args.id} holds the database {args.database}", file=sys.stderr)
        return 1
    if count == "1":
        print(f"servers: {args.id} still holds the database {args.database}", file=sys.stderr)
        return 1
    print(f"servers: {args.id} holds no database {args.database}")
    return 0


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
    native_up_parser = commands.add_parser("native-up", help="start a throwaway PostgreSQL cluster, MySQL or SQL Server")
    native_down_parser = commands.add_parser("native-down", help="stop and delete the throwaway servers and the servers file")
    connection_parser = commands.add_parser("connection", help="print a PostgreSQL, MySQL or SQL Server server's connection string")
    absent_parser = commands.add_parser("database-absent", help="exit 0 when a MySQL or SQL Server server holds no database of a name")
    for command in (native_up_parser, native_down_parser, connection_parser, absent_parser):
        command.add_argument("--out", default=DEFAULT_SERVERS_FILE, help="the servers file (default: %(default)s)")
    absent_parser.add_argument("--project", help="the Compose project (default: as up and down choose it)")
    absent_parser.add_argument("--database", required=True, help="the database that must be absent")
    absent_parser.add_argument("id", help="the server's id in the servers file")
    native_up_parser.add_argument("--provider", choices=("postgres", "mysql", "sqlserver"), default="postgres",
                                  help="postgres: a cluster from installed binaries; mysql: a server from a pinned zip; "
                                       "sqlserver: SQL Server Express from the pinned offline media (Windows)")
    native_up_parser.add_argument("--bin", help="the PostgreSQL binary directory (default: PGBIN)")
    native_up_parser.add_argument("--version", help="the MySQL version whose windows-<version>.json pins the zip")
    native_up_parser.add_argument("--zip", help="the MySQL noinstall zip")
    native_up_parser.add_argument("--installer", help="the SQL Server Express offline media SQLEXPR_x64_ENU.exe")
    native_up_parser.add_argument("--timeout", type=int, default=180, help="seconds the cluster has to become ready (default: 180)")
    connection_parser.add_argument("--database", help="the database to name (default: the server's)")
    connection_parser.add_argument("--role", help="the role of the servers file to log in as (default: the server's user)")
    connection_parser.add_argument("id", help="the server's id in the servers file")
    args = parser.parse_args(argv)
    try:
        if args.command in ("up", "native-up"):
            # Only the starts: a terminated down leaves Compose, in its own session, to finish removing the project.
            signal.signal(signal.SIGTERM, _interrupt)
            if args.command == "up":
                return up(args)
            if args.provider == "sqlserver":
                return native_up_sqlserver(args)
            return native_up_mysql(args) if args.provider == "mysql" else native_up(args)
        if args.command == "down":
            return down(args)
        if args.command == "native-down":
            return native_down(args)
        if args.command == "connection":
            return connection(args)
        if args.command == "database-absent":
            return database_absent(args)
        return list_services(load_compose())
    except KeyboardInterrupt:
        print("servers: interrupted", file=sys.stderr)
        return 130


if __name__ == "__main__":
    sys.exit(main())
