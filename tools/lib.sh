# Shared helpers for the tools/ scripts. Source, do not execute.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="$ROOT/.superpowers/run"
mkdir -p "$RUN_DIR"
DEMO_PROJ="$ROOT/samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj"
DEMO_EXE="$ROOT/samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe"
SHOWCASE_PROJ="$ROOT/samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj"
MODDER_ROOT="$(cd "$ROOT/.." && pwd)/darkraise-modder"
MODDER_PROJ="$MODDER_ROOT/src/DarkraiseModder/DarkraiseModder.csproj"
MODDER_EXE="$MODDER_ROOT/src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe"
MODDER_LOG="$LOCALAPPDATA/Temp/darkraise-modder.log"

winpath() { cygpath -w "$1" 2>/dev/null || printf '%s' "$1"; }

# taskkill /F is unusable from Git Bash (MSYS rewrites /F into a path); PowerShell is the reliable route.
kill_pid() { pwsh -NoProfile -Command "Stop-Process -Id $1 -Force -ErrorAction SilentlyContinue"; }
pid_alive() { pwsh -NoProfile -Command "if (Get-Process -Id $1 -ErrorAction SilentlyContinue) { exit 0 } else { exit 1 }"; }

# A linked worktree is a task of a parallel plan wave: sibling checkouts build and test at the same time, so it
# starts no persistent build server and never shuts the machine's shared ones down.
GIT_DIR_ABS=$(git -C "$ROOT" rev-parse --path-format=absolute --git-dir 2>/dev/null || true)
GIT_COMMON_ABS=$(git -C "$ROOT" rev-parse --path-format=absolute --git-common-dir 2>/dev/null || true)
if [ -n "$GIT_DIR_ABS" ] && [ "$GIT_DIR_ABS" != "$GIT_COMMON_ABS" ]; then
  LINKED_WORKTREE=1; BUILD_FLAGS=(--disable-build-servers)
else
  LINKED_WORKTREE=""; BUILD_FLAGS=()
fi

# Kill every process created after $2 (a `date +%s` stamp) whose image matches $1 (a PowerShell -match pattern)
# and whose executable lies under this checkout's tests\ or samples\ folder. The path, not the word darkraise,
# decides: a sibling worktree runs its own executables from its own folders, and they are never touched.
kill_spawned_since() {
  local win; win=$(winpath "$ROOT")
  pwsh -NoProfile -Command "
    \$since = [DateTimeOffset]::FromUnixTimeSeconds($2).LocalDateTime
    \$mine = @('$win\\tests\\*', '$win\\samples\\*')
    Get-CimInstance Win32_Process |
      Where-Object { \$exe = \$_.ExecutablePath; \$_.Name -match '$1' -and \$exe -and @(\$mine | Where-Object { \$exe -like \$_ }).Count -gt 0 -and \$_.CreationDate -gt \$since } |
      ForEach-Object { Write-Host \"killing leftover \$(\$_.Name) \$(\$_.ProcessId)\"; Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }"
}

build_server_shutdown() {
  [ -n "$LINKED_WORKTREE" ] && return 0
  dotnet build-server shutdown >/dev/null 2>&1 || true
}

# The test suites tools/test.sh drives. Sets SUITE_ASM (assembly, project and executable name), SUITE_TFM,
# SUITE_CONFIG (the default configuration) and SUITE_MODE: "whole" is one process, "sharded" one process per
# namespace. Returns 1 for a name that is not a suite.
suite_info() {
  case "$1" in
    core) SUITE_ASM=Darkraise.Tests; SUITE_TFM=net10.0; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    win32ui) SUITE_ASM=Darkraise.Win32UI.Tests; SUITE_TFM=net10.0-windows; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    editor) SUITE_ASM=Darkraise.Imaging.Editor.Tests; SUITE_TFM=net10.0-windows; SUITE_CONFIG=Release; SUITE_MODE=sharded ;;
    *) return 1 ;;
  esac
}
