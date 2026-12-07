<#
.SYNOPSIS
    Publishes TrueTally and deploys it to the Windows service (runbooks section 9).
#>
[CmdletBinding()]
param(
    [switch]$FirstInstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'deploy.ps1 must run in an elevated Administrator window.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $repoRoot 'TrueTally.sln'))) {
    throw "Repository root not found from '$PSScriptRoot'."
}

Push-Location $repoRoot
try {
    $gitStatus = & git status --porcelain
    if ($LASTEXITCODE -ne 0) {
        throw 'Failed to query git status.'
    }
    if (-not [string]::IsNullOrWhiteSpace(($gitStatus -join "`n"))) {
        throw 'Working tree is not clean. Commit or clean changes before deploying.'
    }

    $commit = (& git rev-parse --short HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($commit)) {
        throw 'Failed to resolve current git commit.'
    }
    Write-Output "Preparing deploy for commit $commit"

    $publishDir = Join-Path $repoRoot 'artifacts\publish'
    & dotnet publish 'src/TrueTally.Api' -c Release -r win-x64 --self-contained false -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    & npm --prefix web ci
    if ($LASTEXITCODE -ne 0) {
        throw "npm --prefix web ci failed with exit code $LASTEXITCODE."
    }

    & npm --prefix web run build
    if ($LASTEXITCODE -ne 0) {
        throw "npm --prefix web run build failed with exit code $LASTEXITCODE."
    }

    $webDist = Join-Path $repoRoot 'web\dist'
    $publishWwwRoot = Join-Path $publishDir 'wwwroot'
    if (Test-Path $publishWwwRoot) {
        Remove-Item -Path $publishWwwRoot -Recurse -Force
    }
    New-Item -ItemType Directory -Path $publishWwwRoot -Force | Out-Null
    Copy-Item -Path (Join-Path $webDist '*') -Destination $publishWwwRoot -Recurse -Force

    $migrationsDir = Join-Path $repoRoot 'src\TrueTally.Data\Migrations'
    $migrationIds = Get-ChildItem -Path $migrationsDir -Filter '*.cs' -File |
        Where-Object { $_.Name -notlike '*.Designer.cs' -and $_.Name -notlike '*ModelSnapshot.cs' } |
        Sort-Object Name |
        ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Name) }

    if (-not $migrationIds -or $migrationIds.Count -eq 0) {
        throw 'No EF Core migrations were found in src/TrueTally.Data/Migrations.'
    }
    $newestMigration = $migrationIds[-1]

    $lastAppliedFile = Join-Path $repoRoot 'artifacts\last-applied-migration.txt'
    if (Test-Path $lastAppliedFile) {
        $lastApplied = (Get-Content -Path $lastAppliedFile -Raw).Trim()
        if ($lastApplied -ne $newestMigration) {
            throw "Database migration state '$lastApplied' does not match newest migration '$newestMigration'. Run section 10 first."
        }
    }
    elseif (-not $FirstInstall) {
        throw "Missing '$lastAppliedFile'. Apply migrations first per runbooks section 10 (newest build migration: $newestMigration)."
    }
    else {
        Write-Output "First install: apply initial migration ($newestMigration) per runbooks section 10 before starting TrueTally."
    }

    $existingService = Get-Service -Name 'TrueTally' -ErrorAction SilentlyContinue
    if ($FirstInstall) {
        if ($null -ne $existingService) {
            throw 'Service TrueTally already exists; omit -FirstInstall for normal upgrades.'
        }
    }
    else {
        if ($null -eq $existingService) {
            throw 'Service TrueTally is not installed; install it or pass -FirstInstall.'
        }

        if ($existingService.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
            Stop-Service -Name 'TrueTally' -ErrorAction Stop
            $existingService.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(30))
        }
    }

    $targetAppDir = 'C:\TrueTally\app'
    if (-not (Test-Path $targetAppDir)) {
        New-Item -ItemType Directory -Path $targetAppDir -Force | Out-Null
    }

    & robocopy $publishDir $targetAppDir /MIR /XD logs
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed with exit code $LASTEXITCODE."
    }

    if (-not $FirstInstall) {
        Start-Service -Name 'TrueTally' -ErrorAction Stop

        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        $liveOk = $false
        while ([DateTime]::UtcNow -lt $deadline) {
            try {
                $resp = Invoke-RestMethod -Uri 'http://127.0.0.1:7410/api/health/live' -TimeoutSec 2
                if ($null -ne $resp -and $resp.status -eq 'ok') {
                    $liveOk = $true
                    break
                }
            }
            catch {
                Start-Sleep -Milliseconds 500
            }
        }

        if (-not $liveOk) {
            throw 'TrueTally did not become healthy on http://127.0.0.1:7410/api/health/live within 30 seconds.'
        }
    }

    Write-Output "Deployed $commit"
}
finally {
    Pop-Location
}
