#!/usr/bin/env bash
# Render demo pages to PNG headlessly through the demo's CaptureHarness and print the file paths.
# This is how a visual change gets looked at before it is reported as done.
#
#   tools/capture.sh Card                        one page by label (case-insensitive) or index
#   tools/capture.sh Card "Node graph" 12        several pages
#   tools/capture.sh --mode light --preset glass Card
#   tools/capture.sh --all                       every page (slow)
#   tools/capture.sh --no-build Card             demo was built already
#   tools/capture.sh --state dialog-ImageSize "Image Editor: Surfaces"   some states of a page with states
# Options: --preset default|glass|scifi[,..]  --mode dark|light[,..]  --surface <SurfacePalette>  --radius <Radius>  --out DIR  --settle <ms>  --state <s>[,..]  --size <w>x<h>
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

PRESETS="default"; MODES="dark"; RADIUS=""; OUT=""; NOBUILD=""; PAGES=(); ALL=""; SETTLE=""; STATES=""; SIZE=""; SURFACE=""
while [ $# -gt 0 ]; do
  case "$1" in
    --preset) PRESETS="$2"; shift 2 ;;
    --mode) MODES="$2"; shift 2 ;;
    --radius) RADIUS="$2"; shift 2 ;;
    --out) OUT="$2"; shift 2 ;;
    --settle) SETTLE="$2"; shift 2 ;;
    --state) STATES="$2"; shift 2 ;;
    --size) SIZE="$2"; shift 2 ;;
    --surface) SURFACE="$2"; shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    --all) ALL=1; shift ;;
    -h|--help) sed -n '2,11p' "$0"; exit 0 ;;
    *) PAGES+=("$1"); shift ;;
  esac
done
if [ -z "$ALL" ] && [ ${#PAGES[@]} -eq 0 ]; then echo "usage: tools/capture.sh <page label|index>... (or --all)"; exit 2; fi

STAMP=$(date +%Y%m%d-%H%M%S)
[ -z "$OUT" ] && OUT="$RUN_DIR/capture-$STAMP"
mkdir -p "$OUT"

if [ -z "$NOBUILD" ]; then
  "$ROOT/tools/build.sh" "$DEMO_PROJ" >"$RUN_DIR/capture-build.log" 2>&1 || { tail -30 "$RUN_DIR/capture-build.log"; echo "demo build failed"; exit 1; }
fi

PAGE_CSV=""
if [ ${#PAGES[@]} -gt 0 ]; then PAGE_CSV=$(IFS=,; printf '%s' "${PAGES[*]}"); fi
START=$(date +%s)
DRUI_CAPTURE_DIR="$(winpath "$OUT")" DRUI_CAPTURE_PRESETS="$PRESETS" DRUI_CAPTURE_MODES="$MODES" \
DRUI_CAPTURE_PAGES="$PAGE_CSV" DRUI_RADIUS="$RADIUS" DRUI_CAPTURE_SETTLE_MS="$SETTLE" \
DRUI_CAPTURE_STATES="$STATES" DRUI_WINDOW_SIZE="$SIZE" DRUI_CAPTURE_SURFACE="$SURFACE" \
  timeout 300 dotnet run --project "$DEMO_PROJ" --no-build >"$RUN_DIR/capture-run.log" 2>&1
RC=$?
kill_spawned_since 'Darkraise.Win32UIDemo' "$START"

MANIFEST="$OUT/manifest.tsv"
if [ ! -f "$MANIFEST" ]; then
  echo "no manifest written (exit $RC); run log:"; tail -20 "$RUN_DIR/capture-run.log"; exit 1
fi
if grep -q "ERROR:" "$MANIFEST"; then echo "capture errors:"; grep "ERROR:" "$MANIFEST"; fi
N=$(grep -vc "ERROR:" "$MANIFEST")
if [ "$N" -eq 0 ]; then echo "no page matched: ${PAGE_CSV:-<all>} (labels are matched case-insensitively against the sidebar names)"; exit 1; fi
echo "captured $N page(s):"
WOUT=$(winpath "$OUT")
while IFS=$'\t' read -r preset mode idx label file _; do
  case "$file" in ERROR:*) continue ;; esac
  printf '  %s/%s  #%s  %s\n' "$preset" "$mode" "$idx" "$label"
  printf '%s\\%s\n' "$WOUT" "$file"
done <"$MANIFEST"
