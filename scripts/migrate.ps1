<#
.SYNOPSIS
    Generates an idempotent SQL migration script for manual review and execution (runbooks section 10, D-061).
#>
[CmdletBinding()]
param(
    [string]$OutputPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$dataProject = Join-Path $repoRoot 'src\TrueTally.Data\TrueTally.Data.csproj'
$apiProject = Join-Path $repoRoot 'src\TrueTally.Api\TrueTally.Api.csproj'
if (-not (Test-Path $dataProject) -or -not (Test-Path $apiProject)) {
    throw 'Expected src/TrueTally.Data and src/TrueTally.Api projects under repository root.'
}

$artifactsDir = Join-Path $repoRoot 'artifacts'
New-Item -ItemType Directory -Path $artifactsDir -Force | Out-Null

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $timestamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssZ')
    $scriptPath = Join-Path $artifactsDir "migrate-$timestamp.sql"
}
else {
    $scriptPath = $OutputPath
    $parentDir = Split-Path -Parent $scriptPath
    if (-not [string]::IsNullOrWhiteSpace($parentDir)) {
        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
    }
}

$migrationsDir = Join-Path $repoRoot 'src\TrueTally.Data\Migrations'
$migrations = Get-ChildItem -Path $migrationsDir -Filter '*.cs' -File |
    Where-Object { $_.Name -notlike '*.Designer.cs' -and $_.Name -notlike '*ModelSnapshot.cs' } |
    Sort-Object Name |
    ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Name) }

if (-not $migrations -or $migrations.Count -eq 0) {
    throw 'No migrations found in src/TrueTally.Data/Migrations.'
}

Push-Location $repoRoot
try {
    & dotnet ef migrations script --idempotent --project 'src/TrueTally.Data' --startup-project 'src/TrueTally.Api' -o $scriptPath
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet ef migrations script failed with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path $scriptPath) -or (Get-Item $scriptPath).Length -eq 0) {
        throw "Expected generated SQL script at '$scriptPath' was missing or empty."
    }

    $rawSql = [System.IO.File]::ReadAllText($scriptPath)
    $newline = if ($rawSql.Contains("`r`n")) { "`r`n" } else { "`n" }

    # SQL Server requires CREATE [OR ALTER] TRIGGER/VIEW/PROC/FUNCTION to start its own batch,
    # while EF Core --idempotent wraps raw Sql() statements inside IF NOT EXISTS (...) BEGIN ... END.
    # Wrapping those DDL blocks in EXEC(N'...') preserves idempotency and batch/variable isolation.
    $ddlPattern = '(?ms)(^BEGIN\r?\n)([ \t]*CREATE\s+(?:OR\s+ALTER\s+)?(?:TRIGGER|VIEW|PROC(?:EDURE)?|FUNCTION)\b.*?)(^END;)'
    $normalizedSql = [System.Text.RegularExpressions.Regex]::Replace(
        $rawSql,
        $ddlPattern,
        [System.Text.RegularExpressions.MatchEvaluator] {
            param($m)
            $ddl = $m.Groups[2].Value.TrimEnd("`r", "`n")
            $escapedDdl = $ddl.Replace("'", "''")
            return "$($m.Groups[1].Value)    EXEC(N'$escapedDdl');$newline$($m.Groups[3].Value)"
        })

    if (-not $normalizedSql.TrimStart().StartsWith('SET QUOTED_IDENTIFIER ON', [System.StringComparison]::OrdinalIgnoreCase)) {
        $normalizedSql = "SET QUOTED_IDENTIFIER ON;$newline" + "GO$newline$newline$normalizedSql"
    }

    [System.IO.File]::WriteAllText($scriptPath, $normalizedSql, [System.Text.UTF8Encoding]::new($false))

    Write-Output 'Migrations in build:'
    foreach ($m in $migrations) {
        Write-Output "  - $m"
    }
    Write-Output "Newest migration: $($migrations[-1])"
    Write-Output "Generated script: $scriptPath"
}
finally {
    Pop-Location
}
