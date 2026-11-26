#!/usr/bin/env bash
#
# Prints the host a CI job landed on and refuses one without room for a build.
#
#   tools/ci-host-check.sh --min-free-gb <n>
#
# Free space is measured at $RUNNER_WORKSPACE, or the working directory outside Actions.
# Exit: 0 enough space; 1 less than <n> GB free; 2 bad usage.
set -uo pipefail

[ $# -eq 2 ] && [ "$1" = --min-free-gb ] && [[ "$2" =~ ^[0-9]+$ ]] \
    || { echo "usage: tools/ci-host-check.sh --min-free-gb <n>" >&2; exit 2; }
min=$2
dir=${RUNNER_WORKSPACE:-$PWD}

cgroup=/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup 2> /dev/null | head -n 1)
echo "host: $(hostname)"
echo "kernel: $(uname -r)"
echo "cpu.max: $(cat "$cgroup/cpu.max" 2> /dev/null || echo unknown)"
echo "memory.max: $(cat "$cgroup/memory.max" 2> /dev/null || echo unknown)"
echo "python: $(python3 --version 2>&1 || echo missing)"

free_kb=$(df -Pk "$dir" | awk 'NR == 2 { print $4 }')
free_gb=$((free_kb / 1024 / 1024))
echo "free: $free_gb GB at $dir"
if [ "$free_gb" -lt "$min" ]; then
    echo "::error::workspace has $free_gb GB free at $dir, needs $min GB"
    exit 1
fi
