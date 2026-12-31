#!/usr/bin/env bash
# Capture demo pages (or the showcase or the browser) on windows-latest through ci.yml's captures dispatch, download the PNGs and print
# their local paths, as tools/capture.sh does on Windows. HEAD must be pushed to a feat/** branch (CI_DISPATCH_BRANCH
# names it when the local branch has another name); this script never pushes.
#
#   tools/ci-capture.sh Card                             one page by label (case-insensitive) or index, dark and light
#   tools/ci-capture.sh --preset flat --size 1400x900 Card 12
#   tools/ci-capture.sh --showcase                       every Win32UI Showcase window
#   tools/ci-capture.sh --browser                        every state of the browser's window
#
# Options: --preset default|flat[,..]  --density compact|comfortable|spacious[,..]  --state <s>[,..]  --size <w>x<h>
#          --out DIR (absent or empty; default .superpowers/run/ci-capture-<stamp>)
# Exit: 0 when the run was green and every PNG its manifest lists was downloaded; 2 on a refused argument or when no run
# was dispatched; 1 otherwise.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
export LC_ALL=C

USAGE='usage: tools/ci-capture.sh [--preset P] [--density D] [--state S] [--size WxH] [--out DIR] <page label|index>... | [--out DIR] --showcase|--browser'
usage() { echo "$USAGE" >&2; exit 2; }
refuse() { printf 'ci-capture: %s: %s\n' "$1" "$(printf '%q' "$2")" >&2; exit 2; }

OPTIONS=(); OUT=""; WHOLE=""; PAGES=(); SEEN=" "
while [ $# -gt 0 ]; do
  case "$1" in
    --preset|--density|--state|--size|--out)
      [ $# -ge 2 ] || usage
      case "$SEEN" in *" $1 "*) refuse "an option is given twice" "$1" ;; esac
      SEEN="$SEEN$1 "
      case "$1" in
        --preset) pattern='^(default|flat)(,(default|flat))*$'; rule="--preset takes default or flat, comma-separated" ;;
        --density) pattern='^(compact|comfortable|spacious)(,(compact|comfortable|spacious))*$'
          rule="--density takes compact, comfortable or spacious, comma-separated" ;;
        --state) pattern='^[A-Za-z0-9][A-Za-z0-9_.-]*(,[A-Za-z0-9][A-Za-z0-9_.-]*)*$'
          rule="--state takes names of [A-Za-z0-9][A-Za-z0-9_.-]*, comma-separated" ;;
        --size) pattern='^[0-9]{1,4}x[0-9]{1,4}$'; rule="--size takes <width>x<height> of 1 to 4 digits each" ;;
        --out) pattern='.'; rule="--out takes a directory" ;;
      esac
      [[ "$2" =~ $pattern ]] || refuse "$rule" "$2"
      if [ "$1" = --out ]; then OUT=$2; else OPTIONS+=("$1" "$2"); fi
      shift 2 ;;
    --showcase|--browser)
      [ -z "$WHOLE" ] || usage
      WHOLE=$1; shift ;;
    -h|--help) sed -n '2,14p' "$0"; exit 0 ;;
    -*) usage ;;
    *) PAGES+=("$1"); shift ;;
  esac
done

printable='^[ -~]+$'
if [ -n "$WHOLE" ]; then
  if [ ${#PAGES[@]} -gt 0 ] || [ ${#OPTIONS[@]} -gt 0 ]; then usage; fi
  CAPTURES=$WHOLE
else
  [ ${#PAGES[@]} -gt 0 ] || usage
  for page in "${PAGES[@]}"; do
    case "$page" in *,*) refuse "a page holds a comma, which splits the list (use its index)" "$page" ;; esac
    trimmed=${page#"${page%%[! ]*}"}
    trimmed=${trimmed%"${trimmed##*[! ]}"}
    [ -n "$trimmed" ] || refuse "a page is empty" "$page"
    [[ "$trimmed" == -* ]] && refuse "a page starts with -" "$page"
    [[ "$trimmed" =~ $printable ]] || refuse "a page holds a character outside printable ASCII" "$page"
  done
  CAPTURES=$(IFS=,; printf '%s' "${PAGES[*]}")
fi

[ -n "$OUT" ] || OUT="$RUN_DIR/ci-capture-$(date +%Y%m%d-%H%M%S)"
# A directory holding only the run file is what a refused dispatch leaves, so it counts as empty.
if [ -e "$OUT" ] && [ -n "$(ls -A "$OUT" 2>/dev/null | grep -Fvx .ci-dispatch-run)" ]; then
  echo "ci-capture: $OUT exists and is not empty" >&2
  exit 2
fi
mkdir -p "$OUT" || exit 2
OUT=$(cd "$OUT" && pwd -P) || exit 2
RUN_FILE="$OUT/.ci-dispatch-run"
rm -f "$RUN_FILE"

INPUTS=("captures=$CAPTURES")
[ ${#OPTIONS[@]} -gt 0 ] && INPUTS+=("captures_args=${OPTIONS[*]}")
DISPATCH_RC=0
CI_DISPATCH_RUN_FILE="$RUN_FILE" "$ROOT/tools/ci-dispatch.sh" "${INPUTS[@]}" || DISPATCH_RC=$?
RUN_ID=""
[ -f "$RUN_FILE" ] && RUN_ID=$(tr -d '\r\n' <"$RUN_FILE")
rm -f "$RUN_FILE"
if [ -z "$RUN_ID" ]; then
  echo "no run was dispatched; if gh refused the dispatch, the branch's ci.yml may predate the captures input" >&2
  exit 2
fi

gh run download "$RUN_ID" -n captures -D "$OUT"

shopt -s nullglob
PNGS=("$OUT"/*.png)
MANIFEST="$OUT/manifest.tsv"
GOOD=0
MISSING=()
if [ -f "$MANIFEST" ]; then
  ROWS=$(tr -d '\r' <"$MANIFEST")
  ERRORS=()
  LISTING=()
  while IFS= read -r row; do
    [ -n "$row" ] || continue
    if [ -n "$WHOLE" ]; then
      IFS=$'\t' read -r target mode file _ <<<"$row"
      case "$file" in ERROR:*) ERRORS+=("$row"); continue ;; esac
      line=$(printf '  %s/%s' "$target" "$mode")
    else
      IFS=$'\t' read -r preset density mode idx label file _ <<<"$row"
      case "$file" in ERROR:*) ERRORS+=("$row"); continue ;; esac
      line=$(printf '  %s/%s/%s  #%s  %s' "$preset" "$density" "$mode" "$idx" "$label")
    fi
    if [ -f "$OUT/$file" ]; then LISTING+=("$line" "$OUT/$file"); else MISSING+=("$OUT/$file"); fi
  done <<<"$ROWS"
  GOOD=$((${#LISTING[@]} / 2))
  if [ ${#ERRORS[@]} -gt 0 ]; then echo "capture errors:"; printf '%s\n' "${ERRORS[@]}"; fi
  if [ ${#LISTING[@]} -eq 0 ] && [ ${#MISSING[@]} -eq 0 ]; then
    if [ -n "$WHOLE" ]; then echo "the ${WHOLE#--} captured nothing"; else echo "no page matched: $CAPTURES"; fi
  elif [ ${#LISTING[@]} -gt 0 ]; then
    echo "captured $GOOD page(s):"
    printf '%s\n' "${LISTING[@]}"
  fi
  if [ ${#MISSING[@]} -gt 0 ]; then echo "missing from the artifact:"; printf '%s\n' "${MISSING[@]}"; fi
elif [ ${#PNGS[@]} -gt 0 ]; then
  echo "no manifest in the artifact"
  printf '%s\n' "${PNGS[@]}"
fi
[ ${#PNGS[@]} -gt 0 ] || echo "no captures were downloaded from run $RUN_ID"

[ "$DISPATCH_RC" -eq 0 ] && [ "$GOOD" -gt 0 ] && [ ${#MISSING[@]} -eq 0 ] && exit 0
exit 1
