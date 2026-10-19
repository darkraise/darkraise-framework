# Shared helpers for the tools/ scripts. Source, do not execute.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="$ROOT/.superpowers/run"
mkdir -p "$RUN_DIR"
DEMO_PROJ="$ROOT/samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj"
DEMO_EXE="$ROOT/samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe"
MODDER_ROOT="$(cd "$ROOT/.." && pwd)/darkraise-modder"
MODDER_PROJ="$MODDER_ROOT/src/DarkraiseModder/DarkraiseModder.csproj"
MODDER_EXE="$MODDER_ROOT/src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe"
MODDER_LOG="$LOCALAPPDATA/Temp/darkraise-modder.log"

winpath() { cygpath -w "$1" 2>/dev/null || printf '%s' "$1"; }

# taskkill /F is unusable from Git Bash (MSYS rewrites /F into a path); PowerShell is the reliable route.
kill_pid() { pwsh -NoProfile -Command "Stop-Process -Id $1 -Force -ErrorAction SilentlyContinue"; }
pid_alive() { pwsh -NoProfile -Command "if (Get-Process -Id $1 -ErrorAction SilentlyContinue) { exit 0 } else { exit 1 }"; }

# Kill this script's own live descendants whose Windows image name matches $1 (a PowerShell -match pattern): the
# MSYS processes below $$ (/proc/<pid>/ppid) and every native process below one of them. A native process's own
# children are not MSYS processes, so those come from Win32_Process.ParentProcessId; that chain breaks inside $(…),
# so the walk cannot start from the script's own Windows PID. A process the owner started is never a descendant.
kill_own_descendants() {
  local pattern=$1 dir pid ppid winpid winpids="" i=0
  local -A children=()
  for dir in /proc/[0-9]*; do
    { read -r ppid <"$dir/ppid"; } 2>/dev/null || continue
    children[$ppid]+=" ${dir#/proc/}"
  done
  local -a queue=(${children[$$]:-})
  while [ $i -lt ${#queue[@]} ]; do
    pid=${queue[$i]}; i=$((i + 1))
    if { read -r winpid <"/proc/$pid/winpid"; } 2>/dev/null; then winpids+="${winpids:+,}$winpid"; fi
    queue+=(${children[$pid]:-})
  done
  [ -n "$winpids" ] || return 0
  pwsh -NoProfile -Command "
    \$all = @(Get-CimInstance Win32_Process)
    \$own = [System.Collections.Generic.HashSet[uint32]]::new([uint32[]]@($winpids))
    \$queue = [System.Collections.Generic.Queue[uint32]]::new(\$own)
    while (\$queue.Count) {
      \$parent = \$all | Where-Object ProcessId -eq \$queue.Dequeue() | Select-Object -First 1
      if (-not \$parent) { continue }
      foreach (\$child in \$all | Where-Object { \$_.ParentProcessId -eq \$parent.ProcessId -and \$_.CreationDate -ge \$parent.CreationDate }) {
        if (\$own.Add([uint32]\$child.ProcessId)) { \$queue.Enqueue([uint32]\$child.ProcessId) }
      }
    }
    \$all | Where-Object { \$own.Contains([uint32]\$_.ProcessId) -and \$_.ProcessId -ne \$PID -and \$_.Name -match '$pattern' } |
      ForEach-Object { Write-Host \"killing leftover \$(\$_.Name) \$(\$_.ProcessId)\"; Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }"
}

build_server_shutdown() { dotnet build-server shutdown >/dev/null 2>&1 || true; }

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
