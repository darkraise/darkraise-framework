#!/usr/bin/env bash
#
# Checks that the commands and pkg-config modules a job needs are on the runner host, installing a missing one
# with apt when the job can sudo.
#
#   tools/ci-tool-check.sh <spec>...
#
# A spec is <command> (apt package of the same name), <command>=<apt package> or pkg:<module>=<apt package>.
# Every spec is checked before the script exits, so one run names every missing tool.
# Exit: 0 all present; 1 something is missing and could not be installed; 2 bad usage.
set -euo pipefail

usage() {
    echo "usage: tools/ci-tool-check.sh <command>[=<apt package>] | pkg:<module>=<apt package> ..." >&2
    exit 2
}

# Callers pass specs through an unquoted $(...), which globs, and apt-get and pkg-config read a leading - as an
# option: every part must be a plain name.
part_ok() {
    local LC_ALL=C
    [[ $1 =~ ^[A-Za-z0-9][A-Za-z0-9.+_-]*$ ]]
}

[ $# -gt 0 ] || usage
for spec in "$@"; do
    case $spec in
        pkg:*=*)
            module=${spec#pkg:}
            parts=("${module%%=*}" "${module#*=}")
            ;;
        pkg:*) usage ;;
        *=*) parts=("${spec%%=*}" "${spec#*=}") ;;
        *) parts=("$spec") ;;
    esac
    for part in "${parts[@]}"; do
        part_ok "$part" || usage
    done
done

present() {
    case $1 in
        pkg:*) command -v pkg-config > /dev/null && pkg-config --exists "${1#pkg:}" ;;
        *) command -v "$1" > /dev/null ;;
    esac
}

can_sudo=
updated=
status=0
for spec in "$@"; do
    name=${spec%%=*}
    package=${spec#*=}
    label=${name#pkg:}
    if present "$name"; then
        echo "present: $label"
        continue
    fi
    if [ -z "$can_sudo" ]; then
        if sudo -n true > /dev/null 2>&1; then can_sudo=yes; else can_sudo=no; fi
    fi
    if [ "$can_sudo" = no ]; then
        echo "::error::$label is not installed on the runner host and the job cannot sudo; install it there once."
        status=1
        continue
    fi
    if [ -z "$updated" ]; then
        sudo apt-get update || true
        updated=yes
    fi
    sudo apt-get install -y --no-install-recommends "$package" || true
    if present "$name"; then
        echo "installed: $label ($package)"
    else
        echo "::error::$label is still missing after apt-get install $package."
        status=1
    fi
done
exit "$status"
