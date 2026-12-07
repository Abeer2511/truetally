<#
.SYNOPSIS
    Runs the monthly backup restore test under the truetally-svc account (runbooks section 11).
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exePath = 'C:\TrueTally\app\TrueTally.Api.exe'
if (-not (Test-Path $exePath)) {
    throw "TrueTally executable was not found at '$exePath'. Deploy the application first."
}

$runasCmd = Get-Command 'runas.exe' -ErrorAction SilentlyContinue
if ($null -eq $runasCmd) {
    throw 'runas.exe is required to run restore-test as truetally-svc.'
}

& $runasCmd.Source '/user:truetally-svc' '/profile' "$exePath --task restore-test"
if ($LASTEXITCODE -ne 0) {
    throw "restore-test invocation failed with exit code $LASTEXITCODE."
}
