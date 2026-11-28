<#
.SYNOPSIS
  Run Wavee CPU + memory benchmarks and write JSON results.

.DESCRIPTION
  Launches Wavee with --fake --perf-bench --probe-out <dir> (offline, deterministic; Screens/Diagnostics.Probe.cs's
  probe arm). Samples process CPU% and working set (Task-Manager-style) plus per-frame engine work time across
  idle, home, artist-detail, and nav-burst scenarios.

.EXAMPLE
  ops\build\bench-wavee.cmd
  pwsh ops/build/bench-wavee.ps1 -Exe src\apps\Wavee\bin\Release\net11.0\win-arm64\publish\Wavee.exe
#>
[CmdletBinding()]
param(
  [string]$Exe = '',
  [ValidateSet('arm64', 'x64')]
  [string]$Arch = $(if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'arm64' } else { 'x64' }),
  [string]$Configuration = 'Release',
  [string]$OutputDir = '',
  [switch]$PublishFirst
)
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $Exe) {
  $Exe = Join-Path $root "src\apps\Wavee\bin\$Configuration\net11.0\win-$Arch\publish\Wavee.exe"
}
if (-not $OutputDir) { $OutputDir = Join-Path $root 'artifacts\bench' }

function Step($m) { Write-Host "==> $m" -ForegroundColor Cyan }

if ($PublishFirst) {
  # -FakeCatalog: the bench runs --fake, and a Release publish leaves the fake catalog out by default (Wavee.csproj WaveeFakeCatalog).
  & (Join-Path $PSScriptRoot 'publish-wavee-aot.ps1') -Arch $Arch -Configuration $Configuration -FakeCatalog
}
if (-not (Test-Path $Exe)) {
  throw "Wavee.exe not found at $Exe. Run publish-wavee-aot.ps1 -FakeCatalog first or pass -PublishFirst."
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

Step "Running perf bench: $Exe"
$log = Join-Path $OutputDir 'wavee-perf-run.log'
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
  # No env-var switch (CLAUDE.md): the output directory is an explicit CLI arg to the probe arm, same as every
  # other Diagnostics.Probe arm (Screens/Diagnostics.Probe.cs).
  & $Exe --fake --perf-bench --probe-out $OutputDir *>&1 | Tee-Object -FilePath $log | Out-Host
} finally {
  $ErrorActionPreference = $prevEap
}

$jsonPath = Join-Path $OutputDir 'wavee-perf-latest.json'
if (-not (Test-Path $jsonPath)) { throw "Perf bench did not write $jsonPath (see $log)." }
$txtPath = Join-Path $OutputDir 'wavee-perf-latest.txt'
if (Test-Path $txtPath) {
  Write-Host ''
  Get-Content $txtPath
}
if (Test-Path $jsonPath) {
  Write-Host ''
  Write-Host "JSON: $jsonPath" -ForegroundColor Green
}
