#!/usr/bin/env bash
# Render demo pages to PNG headlessly through the demo's CaptureHarness and print the file paths.
# This is how a visual change gets looked at before it is reported as done.
#
#   tools/capture.sh Card                        one page by label (case-insensitive) or index
#   tools/capture.sh Card "Node graph" 12        several pages
#   tools/capture.sh --mode light --preset flat --density compact Card
#   tools/capture.sh --all                       every page (slow)
#   tools/capture.sh --all --timeout 1800        a longer limit than 300 s per preset x density x mode
#   tools/capture.sh --no-build Card             demo was built already
#   tools/capture.sh --state dialog-ImageSize "Image Editor: Surfaces"   some states of a page with states
#   tools/capture.sh --showcase                  every Win32UI Showcase window, dark and light (no pages, no --mode)
#   tools/capture.sh --browser                   every state of the browser's window, dark and light (no pages, no --mode)
# Options: --preset default|flat[,..]  --density compact|comfortable|spacious[,..]  --mode dark|light[,..]  --surface <SurfacePalette>  --radius <Radius>  --out DIR  --settle <ms>  --state <s>[,..]  --size <w>x<h>  --timeout <s>
# Two runs of the same pages write identical PNGs: both harnesses pin the animation clock and park the pointer.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

PRESETS="default"; DENSITY=""; MODES="dark"; RADIUS=""; OUT=""; NOBUILD=""; PAGES=(); ALL=""; SETTLE=""; STATES=""; SIZE=""; SURFACE=""; SHOWCASE=""; BROWSER=""; TIMEOUT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --preset) PRESETS="$2"; shift 2 ;;
    --density) DENSITY="$2"; shift 2 ;;
    --mode) MODES="$2"; shift 2 ;;
    --radius) RADIUS="$2"; shift 2 ;;
    --out) OUT="$2"; shift 2 ;;
    --settle) SETTLE="$2"; shift 2 ;;
    --state) STATES="$2"; shift 2 ;;
    --size) SIZE="$2"; shift 2 ;;
    --surface) SURFACE="$2"; shift 2 ;;
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --showcase) SHOWCASE=1; shift ;;
    --browser) BROWSER=1; shift ;;
    --no-build) NOBUILD=1; shift ;;
    --all) ALL=1; shift ;;
    -h|--help) sed -n '2,15p' "$0"; exit 0 ;;
    *) PAGES+=("$1"); shift ;;
  esac
done
if [ -z "$ON_WINDOWS" ]; then
  echo "tools/capture.sh runs the demo and needs Windows; from this host use tools/ci-capture.sh on a pushed feat/** branch"
  exit 2
fi
if [ -n "$BROWSER" ]; then
  if [ -n "$SHOWCASE" ] || [ -n "$ALL" ] || [ ${#PAGES[@]} -gt 0 ]; then echo "--browser captures the browser's window alone and takes no pages, --all or --showcase"; exit 2; fi
  PROJ="$BROWSER_PROJ"; IMAGE='darkraise-browser'
elif [ -n "$SHOWCASE" ]; then
  if [ -n "$ALL" ] || [ ${#PAGES[@]} -gt 0 ]; then echo "--showcase captures every showcase window and takes no pages or --all"; exit 2; fi
  PROJ="$SHOWCASE_PROJ"; IMAGE='Darkraise.Win32UIShowcase'
else
  if [ -z "$ALL" ] && [ ${#PAGES[@]} -eq 0 ]; then echo "usage: tools/capture.sh <page label|index>... (or --all, --showcase or --browser)"; exit 2; fi
  PROJ="$DEMO_PROJ"; IMAGE='Darkraise.Win32UIDemo'
fi

STAMP=$(date +%Y%m%d-%H%M%S)
[ -z "$OUT" ] && OUT="$RUN_DIR/capture-$STAMP"
mkdir -p "$OUT"

if [ -z "$NOBUILD" ]; then
  "$ROOT/tools/build.sh" "$PROJ" >"$RUN_DIR/capture-build.log" 2>&1 || { tail -30 "$RUN_DIR/capture-build.log"; echo "$IMAGE build failed"; exit 1; }
fi

PAGE_CSV=""
if [ ${#PAGES[@]} -gt 0 ]; then PAGE_CSV=$(IFS=,; printf '%s' "${PAGES[*]}"); fi
# Each preset x density x mode pass walks every page again, so the default limit grows with them.
count() { local IFS=,; set -- $1; echo $(($# > 0 ? $# : 1)); }
[ -z "$TIMEOUT" ] && TIMEOUT=$((300 * $(count "$PRESETS") * $(count "$DENSITY") * $(count "$MODES")))
START=$(date +%s)
ARGS=()
[ -n "$BROWSER" ] && ARGS=(-- --capture-states "$(winpath "$OUT")")
# From a trap, so an interrupted capture also leaves no demo running.
trap 'kill_spawned_since "$IMAGE" "$START"' EXIT
trap 'exit 130' INT TERM
DRUI_CAPTURE_DIR="$(winpath "$OUT")" DRUI_CAPTURE_PRESETS="$PRESETS" DRUI_CAPTURE_DENSITY="$DENSITY" DRUI_CAPTURE_MODES="$MODES" \
DRUI_CAPTURE_PAGES="$PAGE_CSV" DRUI_RADIUS="$RADIUS" DRUI_CAPTURE_SETTLE_MS="$SETTLE" \
DRUI_CAPTURE_STATES="$STATES" DRUI_WINDOW_SIZE="$SIZE" DRUI_CAPTURE_SURFACE="$SURFACE" \
  timeout "$TIMEOUT" dotnet run --project "$PROJ" --no-build "${ARGS[@]}" >"$RUN_DIR/capture-run.log" 2>&1
RC=$?
[ "$RC" -eq 124 ] && echo "the capture ran past ${TIMEOUT} s and was stopped; what it wrote is listed below (pass --timeout for more)"

MANIFEST="$OUT/manifest.tsv"
if [ ! -f "$MANIFEST" ]; then
  echo "no manifest written (exit $RC); run log:"; tail -20 "$RUN_DIR/capture-run.log"; exit 1
fi
if grep -q "ERROR:" "$MANIFEST"; then echo "capture errors:"; grep "ERROR:" "$MANIFEST"; fi
N=$(grep -vc "ERROR:" "$MANIFEST")
if [ "$N" -eq 0 ]; then
  if [ -n "$SHOWCASE" ]; then echo "the showcase captured nothing"; elif [ -n "$BROWSER" ]; then echo "the browser captured nothing"; else echo "no page matched: ${PAGE_CSV:-<all>} (labels are matched case-insensitively against the sidebar names)"; fi
  exit 1
fi
echo "captured $N page(s):"
WOUT=$(winpath "$OUT")
if [ -n "$SHOWCASE$BROWSER" ]; then
  while IFS=$'\t' read -r target mode file _; do
    case "$file" in ERROR:*) continue ;; esac
    printf '  %s/%s\n' "$target" "$mode"
    printf '%s\\%s\n' "$WOUT" "$file"
  done <"$MANIFEST"
else
  while IFS=$'\t' read -r preset density mode idx label file _; do
    case "$file" in ERROR:*) continue ;; esac
    printf '  %s/%s/%s  #%s  %s\n' "$preset" "$density" "$mode" "$idx" "$label"
    printf '%s\\%s\n' "$WOUT" "$file"
  done <"$MANIFEST"
fi
