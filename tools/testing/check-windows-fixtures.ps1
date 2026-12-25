# Run after building Darkraise.Tests. Never dismiss dialogs or kill unrelated fixture processes.
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'This check reads the Windows System event log.'
}

$hostDll = Join-Path $PSScriptRoot "../../tests/Darkraise.Tests/bin/$Configuration/net11.0/Darkraise.Tests.dll"
$filter = @(
    'FullyQualifiedName~Fail_fast_leaves_a_journal_that_rebuilds'
    'FullyQualifiedName~A_killed_run_rebuilds_its_report'
    'FullyQualifiedName~A8_a_journal_cut_by_fail_fast_rebuilds'
) -join '|'

$fixtures = 'darkraise-testing-fixture', 'darkraise-testing-platform-fixture'
$before = @(Get-Process -Name $fixtures -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
$lastEvent = (Get-WinEvent -LogName System -MaxEvents 1).RecordId
$failures = @()
foreach ($attempt in 1..2) {
    dotnet $hostDll --filter $filter --minimum-expected-tests 3
    if ($LASTEXITCODE -ne 0) {
        $failures += "Recovery tests exited with $LASTEXITCODE on run $attempt."
        break
    }
}

# Event 26 is logged even if somebody dismissed the warning and the tests passed.
$events = Get-WinEvent -LogName System -MaxEvents 1
if ($events.RecordId -gt $lastEvent) {
    $query = "*[System[EventRecordID > $lastEvent]]"
    $warnings = Get-WinEvent -LogName System -FilterXPath $query | Where-Object {
        $_.Id -eq 26 -and $_.Message -match 'darkraise-testing(-platform)?-fixture\.exe'
    }
    foreach ($warning in $warnings) {
        $failures += $warning.Message
    }
}
foreach ($process in Get-Process -Name $fixtures -ErrorAction SilentlyContinue) {
    if ($process.Id -notin $before) {
        $failures += "Fixture process $($process.Id) is still running."
    }
}
if ($failures.Count) {
    throw ($failures -join [Environment]::NewLine)
}
Write-Output 'Both runs completed without a fixture popup or a leftover fixture process.'
