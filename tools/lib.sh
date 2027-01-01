# Shared helpers for the tools/ scripts. Source, do not execute.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="$ROOT/.superpowers/run"
mkdir -p "$RUN_DIR"
DEMO_PROJ="$ROOT/samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj"
DEMO_EXE="$ROOT/samples/Darkraise.Win32UIDemo/bin/Debug/net11.0-windows/Darkraise.Win32UIDemo.exe"
SHOWCASE_PROJ="$ROOT/samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj"
BROWSER_PROJ="$ROOT/samples/Darkraise.Browser/Darkraise.Browser.csproj"
MODDER_ROOT="$(cd "$ROOT/.." && pwd)/darkraise-modder"
MODDER_PROJ="$MODDER_ROOT/src/DarkraiseModder/DarkraiseModder.csproj"
MODDER_EXE="$MODDER_ROOT/src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe"
# The modder runs on Windows only; elsewhere LOCALAPPDATA is unset and nothing reads this path.
MODDER_LOG="${LOCALAPPDATA:-}/Temp/darkraise-modder.log"

# Off Windows a .NET apphost has no suffix, and the desktop suites (net11.0-windows) cannot run.
case "${OSTYPE:-}" in
  msys* | cygwin* | win32) ON_WINDOWS=1; EXE_SUFFIX=.exe ;;
  *) ON_WINDOWS=""; EXE_SUFFIX="" ;;
esac

winpath() { cygpath -w "$1" 2>/dev/null || printf '%s' "$1"; }

# taskkill /F is unusable from Git Bash (MSYS rewrites /F into a path); PowerShell is the reliable route.
kill_pid() { pwsh -NoProfile -Command "Stop-Process -Id $1 -Force -ErrorAction SilentlyContinue"; }
pid_alive() { pwsh -NoProfile -Command "if (Get-Process -Id $1 -ErrorAction SilentlyContinue) { exit 0 } else { exit 1 }"; }

# A linked worktree is a task of a parallel plan wave: sibling checkouts build at the same time and share the C#
# compiler server, but each keeps its own MSBuild nodes, and none shuts the machine's shared servers down.
GIT_DIR_ABS=$(git -C "$ROOT" rev-parse --path-format=absolute --git-dir 2>/dev/null || true)
GIT_COMMON_ABS=$(git -C "$ROOT" rev-parse --path-format=absolute --git-common-dir 2>/dev/null || true)
if [ -n "$GIT_DIR_ABS" ] && [ "$GIT_DIR_ABS" != "$GIT_COMMON_ABS" ]; then
  LINKED_WORKTREE=1; BUILD_FLAGS=(-nodeReuse:false)
else
  LINKED_WORKTREE=""; BUILD_FLAGS=()
fi

# The .NET 11 command line keeps an MSBuild server running after a build. A later build would run inside it, outside
# its own memory cap and with the first build's environment.
export DOTNET_CLI_USE_MSBUILD_SERVER=false

# Kill every process created after $2 (a `date +%s` stamp) whose image matches $1 (a PowerShell -match pattern)
# and whose executable lies under this checkout's tests\ or samples\ folder. The path, not the word darkraise,
# decides: a sibling worktree runs its own executables from its own folders, and they are never touched.
kill_spawned_since() {
  [ -n "$ON_WINDOWS" ] || { kill_spawned_since_linux "$@"; return; }
  local win; win=$(winpath "$ROOT")
  pwsh -NoProfile -Command "
    \$since = [DateTimeOffset]::FromUnixTimeSeconds($2).LocalDateTime
    \$mine = @('$win\\tests\\*', '$win\\samples\\*')
    Get-CimInstance Win32_Process |
      Where-Object { \$exe = \$_.ExecutablePath; \$_.Name -match '$1' -and \$exe -and @(\$mine | Where-Object { \$exe -like \$_ }).Count -gt 0 -and \$_.CreationDate -gt \$since } |
      ForEach-Object { Write-Host \"killing leftover \$(\$_.Name) \$(\$_.ProcessId)\"; Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }"
}

# The same on Linux, where /proc names each process's executable and $1 is a bash regular expression.
kill_spawned_since_linux() {
  local now pid elapsed exe
  now=$(date +%s)
  while read -r pid elapsed; do
    [ $((now - elapsed)) -ge "$2" ] || continue
    exe=$(readlink "/proc/$pid/exe" 2>/dev/null) || continue
    case "$exe" in "$ROOT/tests/"* | "$ROOT/samples/"*) ;; *) continue ;; esac
    [[ "${exe##*/}" =~ $1 ]] || continue
    echo "killing leftover ${exe##*/} $pid"
    kill -9 "$pid" 2>/dev/null || true
  done < <(ps -eo pid=,etimes=)
}

# The win32ui and editor suites drive the one desktop's real mouse, clipboard and topmost band, so two runs at once
# break each other's tests whichever worktree they come from. They take turns through a lock directory (mkdir is
# atomic) that names its holder by Windows process id and start time: a holder that died without releasing is seen
# to be gone instead of blocking every later run, and a reused process id does not pass for it.
LOCK_BASE="${LOCALAPPDATA:-${TEMP:-${TMPDIR:-/tmp}}}"
DESKTOP_LOCK="$(cygpath -u "$LOCK_BASE" 2>/dev/null || printf '%s' "$LOCK_BASE")/darkraise/desktop-tests.lock"
DESKTOP_LOCK_HELD=""

process_identity() {
  pwsh -NoProfile -Command "\$p = Get-Process -Id $1 -ErrorAction SilentlyContinue; if (\$p) { '$1 ' + \$p.StartTime.ToFileTimeUtc() }"
}

# $1: seconds to wait for another run's lock before giving up (default 3600).
acquire_desktop_lock() {
  [ -n "$DESKTOP_LOCK_HELD" ] && return 0
  local limit=${1:-3600} me owner told="" deadline
  deadline=$(($(date +%s) + limit))
  me=$(process_identity "$(cat /proc/$$/winpid)")
  [ -n "$me" ] || { echo "desktop test lock: cannot read this run's process identity"; return 1; }
  mkdir -p "$(dirname "$DESKTOP_LOCK")"
  until mkdir "$DESKTOP_LOCK" 2>/dev/null; do
    owner=$(cat "$DESKTOP_LOCK/owner" 2>/dev/null)
    if [ -n "$owner" ] && [ "$(process_identity "${owner%% *}")" != "$owner" ]; then
      echo "desktop test lock: its holder (process ${owner%% *}) is gone; taking it over"
      rm -rf "$DESKTOP_LOCK"; continue
    fi
    # A holder writes its name right after mkdir; a nameless lock a minute old lost its holder in between.
    if [ -z "$owner" ] && [ $(($(date +%s) - $(stat -c %Y "$DESKTOP_LOCK" 2>/dev/null || date +%s))) -gt 60 ]; then
      rm -rf "$DESKTOP_LOCK"; continue
    fi
    if [ "$(date +%s)" -ge "$deadline" ]; then
      echo "desktop test lock: still held by process ${owner%% *} after ${limit}s (lock: $(winpath "$DESKTOP_LOCK"))"
      return 1
    fi
    [ -n "$told" ] || { echo "waiting for the desktop test run in process ${owner%% *} to finish"; told=1; }
    sleep 5
  done
  echo "$me" >"$DESKTOP_LOCK/owner"
  DESKTOP_LOCK_HELD=1
}

release_desktop_lock() {
  [ -n "$DESKTOP_LOCK_HELD" ] && rm -rf "$DESKTOP_LOCK"
  DESKTOP_LOCK_HELD=""
}

# Only for the end of a session (tools/session-end.sh): a server shut down per run is started again by the next.
# In a linked worktree it shuts nothing down: siblings share the compiler server, which ends at its idle timeout.
build_server_shutdown() {
  [ -n "$LINKED_WORKTREE" ] && return 0
  dotnet build-server shutdown >/dev/null 2>&1 || true
}

# The test suites tools/test.sh drives. Sets SUITE_ASM (assembly, project and executable name), SUITE_TFM,
# SUITE_CONFIG (the default configuration) and SUITE_MODE: "whole" is one process, "sharded" one process per
# namespace. Returns 1 for a name that is not a suite.
suite_info() {
  case "$1" in
    core) SUITE_ASM=Darkraise.Tests; SUITE_TFM=net11.0; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    win32ui) SUITE_ASM=Darkraise.Win32UI.Tests; SUITE_TFM=net11.0-windows; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    editor) SUITE_ASM=Darkraise.Imaging.Editor.Tests; SUITE_TFM=net11.0-windows; SUITE_CONFIG=Release; SUITE_MODE=sharded ;;
    *) return 1 ;;
  esac
}
