#!/usr/bin/env bash
# Measure darkunel's launch lag under its worst-case fixture: the time from the fixture's last log line
# ([Fixture] Long entry:) to the sync line (Server returned 50 tunnel(s)). Appends one row per run to runs.tsv.
#
#   measure-lag.sh --label <before|after|probe|control> --theme <dark|light> --runs <n> [--timing]
#
# --timing sets DARKRAISE_FRAME_TIMING and sums the probe's layout and paint lines inside the lag window.
# It needs the uncommitted Window.cs timing probe the note describes; without it every --timing run fails.
# Exit: 0 when every run found both lines, 1 when a run timed out or a line was missing, 2 on bad arguments.
set -uo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DARKUNEL=D:/Repositories/Personal/darkunel
BIN="$DARKUNEL/darkunel-client/bin/Debug/net10.0-windows"
EXE="$BIN/DarkunelClient.exe"
RUNS_FILE="$HERE/runs.tsv"
TIMEOUT_S=120

LABEL=""; THEME=""; RUNS=""; TIMING=0
while [ $# -gt 0 ]; do
  case "$1" in
    --label) LABEL="${2:-}"; shift 2 ;;
    --theme) THEME="${2:-}"; shift 2 ;;
    --runs) RUNS="${2:-}"; shift 2 ;;
    --timing) TIMING=1; shift ;;
    *) echo "unknown argument '$1'" >&2; exit 2 ;;
  esac
done
case "$LABEL" in before|after|probe|control) ;; *) echo "--label must be before, after, probe or control" >&2; exit 2 ;; esac
case "$THEME" in dark|light) ;; *) echo "--theme must be dark or light" >&2; exit 2 ;; esac
case "$RUNS" in ''|*[!0-9]*|0) echo "--runs must be a positive integer" >&2; exit 2 ;; esac
[ -f "$EXE" ] || { echo "missing $EXE: build darkunel-client in Debug first" >&2; exit 2; }

DARKUNEL_COMMIT=$(git -C "$DARKUNEL" rev-parse --short HEAD)
FRAMEWORK_COMMIT=$(git -C "$HERE" rev-parse --short HEAD)
[ -f "$RUNS_FILE" ] || printf 'label\ttheme\trun\tlag_ms\tlayout_ms\tpaint_ms\tdarkunel_commit\tframework_commit\n' > "$RUNS_FILE"

# HH:mm:ss.fff -> milliseconds since midnight
to_ms() { awk -v t="$1" 'BEGIN { split(t, a, /[:.]/); printf "%d", ((a[1] * 60 + a[2]) * 60 + a[3]) * 1000 + a[4] }'; }

FAILED=0
LAGS=()
for run in $(seq 1 "$RUNS"); do
  rm -rf "$BIN/theme.json" "$BIN/settings.json" "$BIN/logs"
  TIMING_FILE=""
  if [ $TIMING -eq 1 ]; then
    TIMING_FILE=$(mktemp)
    export DARKRAISE_FRAME_TIMING="$(cygpath -w "$TIMING_FILE")"
  else
    unset DARKRAISE_FRAME_TIMING
  fi
  export DARKUNEL_FIXTURE=worst-case DARKUNEL_THEME="$THEME"
  PID=$(powershell -NoProfile -Command "(Start-Process -FilePath '$(cygpath -w "$EXE")' -WorkingDirectory '$(cygpath -w "$BIN")' -PassThru).Id" | tr -d '\r')
  if [ -z "$PID" ]; then
    echo "run $run: the client did not start" >&2
    FAILED=1
    [ -n "$TIMING_FILE" ] && rm -f "$TIMING_FILE"
    continue
  fi

  LOG=""; FOUND=0; WAITED=0
  while [ $WAITED -lt $((TIMEOUT_S * 2)) ]; do
    LOG=$(ls -t "$BIN"/logs/*.log 2>/dev/null | head -1)
    if [ -n "$LOG" ] && grep -q 'Server returned 50 tunnel(s)' "$LOG"; then FOUND=1; break; fi
    sleep 0.5
    WAITED=$((WAITED + 1))
  done
  if ! taskkill //F //T //PID "$PID" > /dev/null 2>&1; then
    if tasklist //FI "PID eq $PID" //FO CSV //NH 2>/dev/null | grep -q "\"$PID\""; then
      echo "run $run: could not kill client PID $PID; stopping so a live client cannot feed the next run's log" >&2
      exit 1
    fi
    echo "run $run: client PID $PID had already exited; parsing its log" >&2
  fi

  START=""; END=""
  if [ $FOUND -eq 1 ]; then
    # The fixture's last line, then the first sync line after it.
    read -r START END < <(awk '
      /\[Fixture\] Long entry:/ { start = substr($1, 2, 12); end = ""; next }
      start != "" && end == "" && /Server returned 50 tunnel\(s\)/ { end = substr($1, 2, 12) }
      END { print start, end }' "$LOG")
  fi
  if [ -z "$START" ] || [ -z "$END" ]; then
    echo "run $run: timed out or a log line was missing (log: ${LOG:-none})" >&2
    FAILED=1
    [ -n "$TIMING_FILE" ] && rm -f "$TIMING_FILE"
    continue
  fi

  START_MS=$(to_ms "$START"); END_MS=$(to_ms "$END")
  [ "$END_MS" -lt "$START_MS" ] && END_MS=$((END_MS + 86400000))
  LAG=$((END_MS - START_MS))
  LAYOUT="-"; PAINT="-"
  if [ -n "$TIMING_FILE" ]; then
    read -r LAYOUT PAINT < <(tr -d '\r' < "$TIMING_FILE" | awk -v s="$START_MS" -v e="$END_MS" '
      function ms(t, a) { split(t, a, /[:.]/); return ((a[1] * 60 + a[2]) * 60 + a[3]) * 1000 + a[4] }
      { t = ms($1); if (t < s - 43200000) t += 86400000 }
      t >= s && t <= e && $2 == "layout" { layout += $3; n++ }
      t >= s && t <= e && $2 == "paint" { paint += $3; p++ }
      END { if (n && p) printf "%.3f %.3f\n", layout, paint; else print "- -" }')
    rm -f "$TIMING_FILE"
    if [ "$LAYOUT" = "-" ]; then
      echo "run $run: --timing found no layout or paint line in the lag window; is the probe built in?" >&2
      FAILED=1
      continue
    fi
  fi
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$LABEL" "$THEME" "$run" "$LAG" "$LAYOUT" "$PAINT" \
    "$DARKUNEL_COMMIT" "$FRAMEWORK_COMMIT" >> "$RUNS_FILE"
  echo "run $run: lag ${LAG} ms, layout ${LAYOUT} ms, paint ${PAINT} ms"
  LAGS+=("$LAG")
done

if [ ${#LAGS[@]} -gt 0 ]; then
  MEDIAN=$(printf '%s\n' "${LAGS[@]}" | sort -n | awk '{ v[NR] = $1 } END { if (NR % 2) print v[(NR + 1) / 2]; else print int((v[NR / 2] + v[NR / 2 + 1]) / 2) }')
else
  MEDIAN="-"
fi
echo "median $LABEL $THEME $MEDIAN"
exit $FAILED
