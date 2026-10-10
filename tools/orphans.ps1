# List (and with -Kill, stop) processes that reference this repository: test hosts, build servers,
# the demo and the modder. Listing is always safe; -Kill is explicit because the owner may be
# running the same apps from an IDE.
param([switch]$Kill)
$names = 'testhost|dotnet|Darkraise\.Win32UIDemo|DarkraiseModder|VBCSCompiler|MSBuild|Darkraise\.(Imaging\.(Editor\.)?|Win32UI\.)?Tests\.exe'
$procs = Get-CimInstance Win32_Process |
  Where-Object { $_.Name -match $names -and $_.CommandLine -like '*darkraise*' } |
  Sort-Object CreationDate
if (-not $procs) { Write-Host 'no darkraise processes'; exit 0 }
foreach ($p in $procs) {
  $cmd = if ($p.CommandLine.Length -gt 110) { $p.CommandLine.Substring(0, 110) + '...' } else { $p.CommandLine }
  Write-Host ("{0,7}  {1,-28} {2:HH:mm:ss}  {3}" -f $p.ProcessId, $p.Name, $p.CreationDate, $cmd)
  if ($Kill) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
}
if ($Kill) { Write-Host ("killed {0}" -f @($procs).Count) }
