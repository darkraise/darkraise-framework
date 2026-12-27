#!/usr/bin/env bash
#
# Waits for the CI workflow run of a pushed commit and prints where each of its jobs ran, how long it waited for its
# runner and how long it ran.
#
#   tools/ci-wait.sh [--until-started] [--event <push|workflow_dispatch>] [--run <id>] [<sha>]     (default sha: HEAD)
#
# --event reads only that event's newest run of the commit; --run waits for that run and skips the lookup.
#
# With --event push, the push run of a feat/remote* branch has 30 minutes from the push: then it is cancelled, and the
# part that made it slow is named. No other run is ever cancelled.
#
# Exit: 0 every job succeeded or was skipped; 1 a job concluded otherwise, the run has no jobs, or it took longer than
# its 30 minutes; 2 bad usage, no run
# appeared, or a job still had no conclusion 600 s after the watch ended. With
# --until-started it returns 0 as soon as a job of the run is in progress. A red run prints its failed steps' log.
set -euo pipefail

usage() { echo "usage: tools/ci-wait.sh [--until-started] [--event <push|workflow_dispatch>] [--run <id>] [<sha>]" >&2; exit 2; }
until_started=
event_filter=()
run=
while [ $# -gt 0 ]; do
    case "$1" in
        --until-started) until_started=1; shift ;;
        --event)
            case "${2:-}" in push | workflow_dispatch) event_filter=(--event "$2") ;; *) usage ;; esac
            shift 2 ;;
        --run)
            case "${2:-}" in '' | *[!0-9]*) usage ;; esac
            run=$2; shift 2 ;;
        -*) usage ;;
        *) break ;;
    esac
done
[ $# -le 1 ] || usage
sha=$(git rev-parse "${1:-HEAD}") || exit 2
repo=$(gh repo view --json nameWithOwner --jq .nameWithOwner) || exit 2

if [ -z "$run" ]; then
    for _ in $(seq 30); do
        run=$(gh run list --workflow ci.yml --commit "$sha" ${event_filter[@]+"${event_filter[@]}"} --limit 1 --json databaseId \
            --jq '.[0].databaseId // empty' || true)
        [ -n "$run" ] && break
        sleep 10
    done
    [ -n "$run" ] || { echo "no CI run for $sha within 300 s" >&2; exit 2; }
fi
url="https://github.com/$repo/actions/runs/$run"

if [ -n "$until_started" ]; then
    for _ in $(seq 180); do
        if [ -n "$(gh api "repos/$repo/actions/runs/$run/jobs" --jq '.jobs[] | select(.status == "in_progress") | .id' || true)" ]; then
            echo "started: $url"
            exit 0
        fi
        sleep 10
    done
    echo "run $url did not start within 1800 s" >&2
    exit 2
fi

limit=1800
started=
if [ "${event_filter[1]:-}" = push ]; then
    made=$(gh api "repos/$repo/actions/runs/$run" --jq '"\(.event) \(.head_branch) \(.run_started_at | fromdate)"') || exit 2
    case "$made" in "push feat/remote"*) started=${made##* } ;; esac
fi

cancelled=
if [ -z "$started" ]; then
    gh run watch "$run" --interval 30 > /dev/null 2>&1 || true
else
    while [ "$(gh api "repos/$repo/actions/runs/$run" --jq .status || true)" != completed ]; do
        left=$((started + limit - $(date +%s)))
        if [ "$left" -gt 0 ]; then
            timeout "$left" gh run watch "$run" --interval 30 > /dev/null 2>&1 || true
        elif gh run cancel "$run" >&2; then
            cancelled=1
            break
        elif [ "$left" -lt -300 ]; then
            break
        fi
        sleep 10
    done
fi
# The watch returns on a transient error too, and a run can read completed while a job's conclusion is still null.
settled=
for _ in $(seq 60); do
    pending=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
        --jq '[.jobs[] | select(.status != "completed" or .conclusion == null)] | length' || echo unknown)
    status=$(gh api "repos/$repo/actions/runs/$run" --jq .status || echo unknown)
    if [ "$status" = completed ] && [ "$pending" = 0 ]; then settled=1; break; fi
    sleep 10
done
[ -n "$settled" ] || { echo "run $url has jobs without a conclusion after 600 s" >&2; exit 2; }
times=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '.jobs[] | [.name, .conclusion, .runner_name // "", (.labels | join(",")), ((.created_at, .started_at, .completed_at) | if . then fromdate else "" end)] | @tsv') || exit 2
late=
awk -F '\t' -v started="$started" -v limit="$limit" -v cancelled="$cancelled" '
    function minutes(seconds) { return sprintf("%.1f", seconds / 60) }
    {
        line = $1 " | " $2 " | " ($3 == "" ? "-" : $3) " | " $4
        if ($2 != "skipped" && $5 != "" && $7 != "") {
            waited = ($3 == "" ? $7 : $6) - $5    # a job without a runner waited until the end
            ran = $3 == "" ? 0 : $7 - $6
            line = line " | waited " minutes(waited) " min | ran " minutes(ran) " min"
            if (waited > longest_wait) { longest_wait = waited; waiter = $1 }
            if (ran > longest_run) { longest_run = ran; runner = $1 }
            if ($7 > last) last = $7
        }
        print line
    }
    END {
        if (started == "" || !(cancelled || last - started > limit)) exit
        print "the push run " (cancelled ? "was cancelled after " : "took ") minutes(last - started) \
            " minutes, the limit is " limit / 60 > "/dev/stderr"
        print "slow part: " (longest_wait > longest_run ? "the queue, " waiter " waited " minutes(longest_wait) \
            : runner " ran " minutes(longest_run)) " min" > "/dev/stderr"
        exit 3
    }' <<< "$times" || late=1
echo "$url"

failed=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '[.jobs[] | select(.conclusion != "success" and .conclusion != "skipped")] | length')
jobs=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" --jq '.jobs | length')
[ "$jobs" -gt 0 ] || { echo "run $url has no jobs" >&2; exit 1; }
if [ "$failed" -ne 0 ]; then
    log=$(gh run view "$run" --log-failed || true)
    if [ -n "$log" ]; then
        printf '%s\n' "$log"
    else
        # gh 2.46 prints nothing for some runs' --log-failed while the jobs API serves the job log, so each failed
        # step's lines are cut from it by the step's start and end second.
        gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
            --jq '.jobs[] | .id as $id | .steps[]? | select(.conclusion == "failure") | "\($id)\t\(.started_at)\t\(.completed_at)\t\(.name)"' |
            while IFS=$'\t' read -r id start end name; do
                echo "--- failed step: $name (job $id)"
                gh api "repos/$repo/actions/jobs/$id/logs" | tr -d '\r' |
                    START=${start:0:19} END=${end:0:19} awk \
                        'substr($0, 1, 19) >= ENVIRON["START"] && substr($0, 1, 19) <= ENVIRON["END"]' | tail -n 200
            done || true
    fi
    exit 1
fi
[ -z "$late" ] || exit 1
