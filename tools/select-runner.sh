#!/usr/bin/env bash
#
# Picks where the Linux portable leg runs: the self-hosted homelab pool when it can take it, a GitHub-hosted VM when it
# cannot. Writes labels=<runs-on JSON> to $GITHUB_OUTPUT.
#
#   tools/select-runner.sh <branch the probe is dispatched on>     (the `runner` job of ci.yml)
#
# The pool's runners are created per job, so an idle pool lists no runner and the runners API cannot tell idle from
# gone. Instead: a homelab job already in progress in this repository means the pool is up, so this run queues behind
# it. Otherwise runner-probe.yml is dispatched to the pool, and the pool is chosen only if a runner picks the probe up
# within DARKRAISE_PROBE_WAIT_S and finds the host fit. Every other outcome, an API failure
# included, chooses the hosted VM.
set -euo pipefail

readonly HOMELAB='["self-hosted","homelab","darkraise-linux"]'
readonly HOSTED='"ubuntu-latest"'
readonly PROBE=runner-probe.yml
repo=${GITHUB_REPOSITORY:?not in a GitHub Actions job}
ref=${1:?usage: tools/select-runner.sh <branch or tag>}
wait_s=${DARKRAISE_PROBE_WAIT_S:-180}
# A probe that has started finishes in well under this; past it the host is treated as hung.
finish_s=${DARKRAISE_PROBE_FINISH_S:-180}
poll_s=${DARKRAISE_PROBE_POLL_S:-10}

choose() {
    echo "labels=$1" >> "${GITHUB_OUTPUT:?not in a GitHub Actions job}"
    echo "$2"
    exit 0
}

# Probe runs are left out: a probe in progress may be about to report the host unfit.
homelab_job_in_progress() {
    local id
    for id in $(gh api "repos/$repo/actions/runs?status=in_progress&per_page=100" \
        --jq ".workflow_runs[] | select(.path | endswith(\"/$PROBE\") | not) | .id" 2> /dev/null || true); do
        [ "$id" != "${GITHUB_RUN_ID:-}" ] || continue
        [ -z "$(gh api "repos/$repo/actions/runs/$id/jobs?filter=latest&per_page=100" \
            --jq '.jobs[] | select(.status == "in_progress" and (.labels | index("homelab"))) | .id' 2> /dev/null || true)" ] \
            || return 0
    done
    return 1
}

if homelab_job_in_progress; then
    choose "$HOMELAB" "Homelab: the pool is running another job, so this run queues behind it."
fi

token="${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-1}-$RANDOM$RANDOM"
gh workflow run "$PROBE" --repo "$repo" --ref "$ref" -f token="$token" > /dev/null \
    || choose "$HOSTED" "Hosted: the runner probe could not be dispatched on $ref."

deadline=$(($(date +%s) + wait_s))
probe=
while [ -z "$probe" ]; do
    probe=$(gh run list --repo "$repo" --workflow "$PROBE" --event workflow_dispatch --limit 20 \
        --json databaseId,displayTitle --jq ".[] | select(.displayTitle == \"runner probe $token\") | .databaseId" \
        2> /dev/null || true)
    [ -n "$probe" ] && break
    [ "$(date +%s)" -lt "$deadline" ] || choose "$HOSTED" "Hosted: the dispatched runner probe never appeared."
    sleep "$poll_s"
done
echo "Runner probe: https://github.com/$repo/actions/runs/$probe"

started=
while :; do
    state=$(gh api "repos/$repo/actions/runs/$probe/jobs" --jq '.jobs[0] | "\(.status) \(.conclusion)"' \
        2> /dev/null || true)
    case "$state" in
        "completed success") choose "$HOMELAB" "Homelab: a pool runner took the probe and the host is fit." ;;
        completed*) choose "$HOSTED" "Hosted: the pool took the probe but the host is unfit ($state); see the probe run." ;;
        in_progress*)
            if [ -z "$started" ]; then
                started=1
                deadline=$(($(date +%s) + finish_s))
            fi
            ;;
    esac
    if [ "$(date +%s)" -ge "$deadline" ]; then
        gh run cancel "$probe" --repo "$repo" > /dev/null 2>&1 || true
        if [ -n "$started" ]; then
            choose "$HOSTED" "Hosted: the probe started on the pool but did not finish within ${finish_s}s."
        fi
        choose "$HOSTED" "Hosted: no pool runner took the probe within ${wait_s}s."
    fi
    sleep "$poll_s"
done
