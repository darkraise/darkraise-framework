# List (and with -Kill, stop) the processes that belong to this checkout: test executables, the demo, `dotnet`
# hosts building or running its projects, and the modder. A sibling worktree's processes (a parallel plan task)
# run from that worktree's own folders and are not listed, except from the main checkout, which also lists its
# nested worktrees' processes so the controller sees what a finished task left behind. Listing is always safe;
# -Kill is explicit because the owner may be running the same apps from an IDE.
param([switch]$Kill)
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path.TrimEnd('\')
$names = 'testhost|dotnet|Darkraise\.Win32UIDemo|DarkraiseModder|VBCSCompiler|MSBuild|Darkraise\.(Imaging\.Editor\.|Win32UI\.)?Tests\.exe'
$gitDir = git -C $root rev-parse --path-format=absolute --git-dir 2>$null
$commonDir = git -C $root rev-parse --path-format=absolute --git-common-dir 2>$null
$dirs = @('tests', 'samples', 'src')
if ($gitDir -and $gitDir -eq $commonDir) { $dirs += '.worktrees', '.claude\worktrees' }
function Test-Mine($p) {
  if ($p.Name -match 'DarkraiseModder') { return $true }
  $texts = @($p.ExecutablePath, ($p.CommandLine -replace '/', '\'))
  foreach ($dir in $dirs) {
    foreach ($t in $texts) { if ($t -and $t -like "*$root\$dir\*") { return $true } }
  }
  return $false
}
# pwsh installed as a dotnet tool runs as dotnet.exe with this repository's path on its command line: skip this
# script's own process and the one that launched it.
$self = @($PID, (Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId)
$procs = Get-CimInstance Win32_Process |
  Where-Object { $_.Name -match $names -and $_.ProcessId -notin $self -and (Test-Mine $_) } |
  Sort-Object CreationDate
if (-not $procs) { Write-Host 'no darkraise processes'; exit 0 }
foreach ($p in $procs) {
  $cmd = if ($p.CommandLine.Length -gt 110) { $p.CommandLine.Substring(0, 110) + '...' } else { $p.CommandLine }
  Write-Host ("{0,7}  {1,-28} {2:HH:mm:ss}  {3}" -f $p.ProcessId, $p.Name, $p.CreationDate, $cmd)
  if ($Kill) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
}
if ($Kill) { Write-Host ("killed {0}" -f @($procs).Count) }
